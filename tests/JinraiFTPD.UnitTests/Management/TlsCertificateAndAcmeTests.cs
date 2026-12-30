// ============================================================================
// ファイル名 : TlsCertificateAndAcmeTests.cs
// 機能概要   : TLS 証明書解析・ACME バリデーション・失効理由コード・自動更新対象抽出・Desktop SCR-041 を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-30
// ============================================================================

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [TlsCertificateAndAcmeTests] TLS 証明書のメタデータ解析、ACME チャレンジ検証、失効理由コード、自動更新判定、および Desktop SCR-041 UI ロジックを検証します。
/// </summary>
public sealed class TlsCertificateAndAcmeTests
{
    /// <summary>
    /// [UT_CERT_001_PemParsingMetadataAndExpiryCalculation] PEM 解析による CN/SAN/有効期限/鍵整合性検証および秘密保護往復を検証します。
    /// </summary>
    [Fact]
    public void UT_CERT_001_PemParsingMetadataAndExpiryCalculation()
    {
        DateTimeOffset now = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);
        (string certPem, string keyPem) = CreateTestSelfSignedPem(
            ["ftp.example.com", "files.example.com"],
            now.AddDays(-1),
            now.AddDays(45));

        CertificateMetadataPreview? meta = TlsCertificateHelper.ParseCertificatePem(certPem);
        meta.Should().NotBeNull();
        meta!.CommonName.Should().Be("ftp.example.com");
        meta.Domains.Should().Contain(["ftp.example.com", "files.example.com"]);
        meta.Thumbprint.Should().NotBeNullOrWhiteSpace();
        meta.IsSelfSigned.Should().BeTrue();
        TlsCertificateHelper.CalculateRemainingDays(meta.NotAfterUtc, now).Should().Be(45);
        TlsCertificateHelper.CalculateRemainingDays(now.AddDays(10), now).Should().Be(10);
        TlsCertificateHelper.CalculateRemainingDays(now.AddDays(-3), now).Should().Be(-3);

        (bool ok, string? err, CertificateMetadataPreview? matchedMeta) =
            TlsCertificateHelper.VerifyCertificateAndKeyMatch(certPem, keyPem);
        ok.Should().BeTrue();
        err.Should().BeNull();
        matchedMeta.Should().NotBeNull();

        using var otherKey = RSA.Create(2048);
        string wrongKeyPem = otherKey.ExportPkcs8PrivateKeyPem();
        (bool badOk, string? badErr, _) = TlsCertificateHelper.VerifyCertificateAndKeyMatch(certPem, wrongKeyPem);
        badOk.Should().BeFalse();
        badErr.Should().NotBeNullOrWhiteSpace();

        // 秘密保護サービスの暗号化・復号ラウンドトリップと平文フォールバック検証
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-cert-prot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var protector = new CertificateSecretProtector(new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, now));
            string encrypted = protector.Protect(keyPem);
            encrypted.Should().StartWith("enc:v1:");
            encrypted.Should().NotContain("PRIVATE KEY");
            protector.Unprotect(encrypted).Should().Be(keyPem);
            protector.Unprotect("legacy-plaintext-key").Should().Be("legacy-plaintext-key");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// [UT_CERT_002_AcmeChallengeConfigValidation] CA URL 解決、ZeroSSL EAB 必須、ワイルドカード制限、4 チャレンジ方式別設定検証をテストします。
    /// </summary>
    [Fact]
    public void UT_CERT_002_AcmeChallengeConfigValidation()
    {
        TlsCertificateHelper.ResolveAcmeDirectoryUrl("LetsEncrypt").Should().Be(TlsCertificateHelper.LetsEncryptProductionDirectoryUrl);
        TlsCertificateHelper.ResolveAcmeDirectoryUrl("LetsEncryptStaging").Should().Be(TlsCertificateHelper.LetsEncryptStagingDirectoryUrl);
        TlsCertificateHelper.ResolveAcmeDirectoryUrl("ZeroSSL").Should().Be(TlsCertificateHelper.ZeroSslDirectoryUrl);
        TlsCertificateHelper.ResolveAcmeDirectoryUrl("Custom", " https://acme.internal/dir ").Should().Be("https://acme.internal/dir");

        // ZeroSSL で EAB 未指定はエラー
        AcmeValidationResult zeroSslMissing = TlsCertificateHelper.ValidateAcmeOrderRequest(
            "ZeroSSL", null, "admin@example.com", null, null, ["ftp.example.com"], "Ftps", "Http01BuiltIn", new AcmeChallengeConfigModel(), 30);
        zeroSslMissing.IsValid.Should().BeFalse();
        zeroSslMissing.Errors.Should().Contain(e => e.Contains("EAB KID"));

        AcmeValidationResult zeroSslOk = TlsCertificateHelper.ValidateAcmeOrderRequest(
            "ZeroSSL", null, "admin@example.com", "kid123", "hmac456", ["ftp.example.com"], "Ftps", "Http01BuiltIn", new AcmeChallengeConfigModel(HttpPort: 80), 30);
        zeroSslOk.IsValid.Should().BeTrue();

        // ワイルドカードは HTTP-01 不可、DNS-01 / ExternalHook(dns-01) は可
        AcmeValidationResult wildcardHttp = TlsCertificateHelper.ValidateAcmeOrderRequest(
            "LetsEncryptStaging", null, "admin@example.com", null, null, ["*.example.com"], "Both", "Http01BuiltIn", new AcmeChallengeConfigModel(), 30);
        wildcardHttp.IsValid.Should().BeFalse();

        AcmeValidationResult wildcardDns = TlsCertificateHelper.ValidateAcmeOrderRequest(
            "LetsEncryptStaging", null, "admin@example.com", null, null, ["*.example.com"], "Both", "Dns01Manual", null, 30);
        wildcardDns.IsValid.Should().BeTrue();

        // Http01Webroot は WebrootPath または UseReverseProxyOnly のいずれか必須
        AcmeValidationResult webrootMissing = TlsCertificateHelper.ValidateAcmeOrderRequest(
            "LetsEncrypt", null, "admin@example.com", null, null, ["ftp.example.com"], "Ftps", "Http01Webroot",
            new AcmeChallengeConfigModel(WebrootPath: null, UseReverseProxyOnly: false), 30);
        webrootMissing.IsValid.Should().BeFalse();

        AcmeValidationResult reverseProxyOk = TlsCertificateHelper.ValidateAcmeOrderRequest(
            "LetsEncrypt", null, "admin@example.com", null, null, ["ftp.example.com"], "Ftps", "Http01Webroot",
            new AcmeChallengeConfigModel(WebrootPath: null, UseReverseProxyOnly: true), 30);
        reverseProxyOk.IsValid.Should().BeTrue();

        // ExternalHook は CreateScriptPath 必須
        AcmeValidationResult hookMissing = TlsCertificateHelper.ValidateAcmeOrderRequest(
            "LetsEncrypt", null, "admin@example.com", null, null, ["*.example.com"], "Ftps", "ExternalHook",
            new AcmeChallengeConfigModel(CreateScriptPath: null, HookChallengeType: "dns-01"), 30);
        hookMissing.IsValid.Should().BeFalse();

        AcmeValidationResult hookOk = TlsCertificateHelper.ValidateAcmeOrderRequest(
            "LetsEncrypt", null, "admin@example.com", null, null, ["*.example.com"], "Ftps", "ExternalHook",
            new AcmeChallengeConfigModel(CreateScriptPath: @"C:\hooks\create.ps1", CleanupScriptPath: @"C:\hooks\cleanup.ps1", HookChallengeType: "dns-01"), 30);
        hookOk.IsValid.Should().BeTrue();
    }

    /// <summary>
    /// [UT_CERT_003_RevokeReasonCodeMappingAndStatusTransitions] RFC 5280 失効理由コード変換および実効ステータス遷移を検証します。
    /// </summary>
    [Fact]
    public void UT_CERT_003_RevokeReasonCodeMappingAndStatusTransitions()
    {
        TlsCertificateHelper.TryParseRevokeReason(null, out int defCode, out string defName).Should().BeTrue();
        defCode.Should().Be(0);
        defName.Should().Be("Unspecified");

        TlsCertificateHelper.TryParseRevokeReason("1", out int keyCompCode, out string keyCompName).Should().BeTrue();
        keyCompCode.Should().Be(1);
        keyCompName.Should().Be("KeyCompromise");

        TlsCertificateHelper.TryParseRevokeReason("Superseded", out int supCode, out string supName).Should().BeTrue();
        supCode.Should().Be(4);
        supName.Should().Be("Superseded");

        TlsCertificateHelper.TryParseRevokeReason("cessation_of_operation", out int cesCode, out string cesName).Should().BeTrue();
        cesCode.Should().Be(5);
        cesName.Should().Be("CessationOfOperation");

        TlsCertificateHelper.TryParseRevokeReason("99", out _, out _).Should().BeFalse();

        DateTimeOffset now = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);
        TlsCertificateHelper.ComputeEffectiveStatus("Revoked", now.AddDays(30), true, false, now).Should().Be("Revoked");
        TlsCertificateHelper.ComputeEffectiveStatus("PendingChallenge", now.AddDays(30), false, false, now).Should().Be("PendingChallenge");
        TlsCertificateHelper.ComputeEffectiveStatus("Active", now.AddSeconds(-1), true, false, now).Should().Be("Expired");
        TlsCertificateHelper.ComputeEffectiveStatus("Inactive", now.AddDays(30), true, false, now).Should().Be("Active");
        TlsCertificateHelper.ComputeEffectiveStatus("Inactive", now.AddDays(30), false, false, now).Should().Be("Inactive");
    }

    /// <summary>
    /// [UT_CERT_004_AutoRenewalCandidateSelection] バックグラウンド自動更新サービスが更新対象証明書のみを正確に抽出することを検証します。
    /// </summary>
    [Fact]
    public void UT_CERT_004_AutoRenewalCandidateSelection()
    {
        DateTimeOffset now = new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);
        Guid targetBuiltInId = Guid.CreateVersion7();
        Guid targetWebrootId = Guid.CreateVersion7();

        var certs = new List<CertificateEntity>
        {
            // 対象: 残り 15 日・Http01BuiltIn・AutoRenew=true
            new()
            {
                Id = targetBuiltInId,
                Name = "Due Http01BuiltIn",
                SourceType = "Acme",
                ChallengeType = "Http01BuiltIn",
                AutoRenewEnabled = true,
                RenewBeforeDays = 30,
                Status = "Active",
                NotAfter = now.AddDays(15),
            },
            // 対象: 残り 29 日・ExternalHook・AutoRenew=true
            new()
            {
                Id = targetWebrootId,
                Name = "Due ExternalHook",
                SourceType = "Acme",
                ChallengeType = "ExternalHook",
                AutoRenewEnabled = true,
                RenewBeforeDays = 30,
                Status = "Inactive",
                NotAfter = now.AddDays(29),
            },
            // 除外: 残り 60 日
            new()
            {
                Id = Guid.CreateVersion7(),
                Name = "Not Due Yet",
                SourceType = "Acme",
                ChallengeType = "Http01Webroot",
                AutoRenewEnabled = true,
                RenewBeforeDays = 30,
                Status = "Active",
                NotAfter = now.AddDays(60),
            },
            // 除外: 失効済 (Revoked)
            new()
            {
                Id = Guid.CreateVersion7(),
                Name = "Revoked Acme",
                SourceType = "Acme",
                ChallengeType = "Http01BuiltIn",
                AutoRenewEnabled = true,
                RenewBeforeDays = 30,
                Status = "Revoked",
                NotAfter = now.AddDays(5),
            },
            // 除外: 手動 DNS-01
            new()
            {
                Id = Guid.CreateVersion7(),
                Name = "Manual Dns",
                SourceType = "Acme",
                ChallengeType = "Dns01Manual",
                AutoRenewEnabled = true,
                RenewBeforeDays = 30,
                Status = "Active",
                NotAfter = now.AddDays(5),
            },
            // 除外: 手動インポート
            new()
            {
                Id = Guid.CreateVersion7(),
                Name = "Manual Cert",
                SourceType = "Manual",
                AutoRenewEnabled = true,
                RenewBeforeDays = 30,
                Status = "Active",
                NotAfter = now.AddDays(3),
            },
        };

        IReadOnlyList<CertificateEntity> candidates = AcmeAutoRenewalHostedService.FindRenewalCandidates(certs, now);
        candidates.Select(c => c.Id).Should().BeEquivalentTo([targetBuiltInId, targetWebrootId]);
    }

    /// <summary>
    /// [UT_CERT_005_DesktopViewModel_Scr041OverviewRevokeAndPemPreview] Desktop SCR-041 のアクティブカード表示・一覧構築・Revoke 実行・PEM プレビューを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_CERT_005_DesktopViewModel_Scr041OverviewRevokeAndPemPreview()
    {
        Guid certId = Guid.CreateVersion7();
        DateTimeOffset expUtc = DateTimeOffset.UtcNow.AddDays(20);
        bool revokedCalled = false;

        var detail = new DesktopCertificateDetail(
            Id: certId,
            Name: "Let's Encrypt Staging",
            Usage: "Ftps",
            SourceType: "Acme",
            AcmeProvider: "LetsEncryptStaging",
            AcmeDirectoryUrl: TlsCertificateHelper.LetsEncryptStagingDirectoryUrl,
            AcmeAccountEmail: "admin@example.com",
            Domains: ["ftp.example.com"],
            ChallengeType: "Http01BuiltIn",
            ChallengeConfigJson: "{}",
            AutoRenewEnabled: true,
            RenewBeforeDays: 30,
            Status: "Active",
            Issuer: "CN=(STAGING) Artificial Apricot R3",
            Subject: "CN=ftp.example.com",
            Thumbprint: "ABCDEF1234",
            NotBeforeUtc: DateTimeOffset.UtcNow.AddDays(-70),
            NotAfterUtc: expUtc,
            RemainingDays: 20,
            IsActive: true,
            IsActiveForFtps: true,
            IsActiveForManagement: false,
            RevokedAtUtc: null,
            RevokeReason: null,
            HasEabCredentials: false,
            PendingDnsChallenges: [],
            CreatedAtUtc: DateTimeOffset.UtcNow.AddDays(-70),
            UpdatedAtUtc: DateTimeOffset.UtcNow.AddDays(-70));

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new { displayTimeZone = "Asia/Tokyo" });
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/certificates/overview")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopCertificatesOverview(
                    ActiveFtps: new DesktopActiveCertificateCard(
                        certId,
                        detail.Name,
                        "Ftps",
                        "Acme",
                        detail.Subject,
                        detail.Issuer,
                        detail.Domains,
                        detail.NotBeforeUtc,
                        detail.NotAfterUtc,
                        20,
                        "Active",
                        detail.Thumbprint,
                        IsFallbackSelfSigned: false),
                    ActiveManagement: new DesktopActiveCertificateCard(
                        null,
                        "システム既定自己署名証明書",
                        "ManagementHttps",
                        "SelfSignedDefault",
                        "CN=JinraiFTPD Management",
                        "CN=JinraiFTPD Management",
                        ["localhost", "127.0.0.1"],
                        DateTimeOffset.UtcNow.AddDays(-1),
                        DateTimeOffset.UtcNow.AddDays(365),
                        365,
                        "Active",
                        "SELF001",
                        IsFallbackSelfSigned: true),
                    Items: [detail]));
            }

            if (req.RequestUri.AbsolutePath == $"/api/v1/certificates/{certId}/revoke")
            {
                revokedCalled = true;
                DesktopCertificateDetail revokedDetail = detail with
                {
                    Status = "Revoked",
                    IsActive = false,
                    IsActiveForFtps = false,
                    RevokeReason = "KeyCompromise",
                    RevokedAtUtc = DateTimeOffset.UtcNow,
                };
                return JsonResponse(HttpStatusCode.OK, new DesktopCertificateRevokeResult(
                    RevokedCertificate: revokedDetail,
                    ReissuedCertificate: null,
                    PendingDnsChallenges: [],
                    Message: "証明書を失効（理由: KeyCompromise）しました。"));
            }

            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        await vm.LoadSettingsAsync();
        await vm.LoadCertificatesCommand.ExecuteAsync(null);

        vm.FtpsActiveCertName.Should().Be("Let's Encrypt Staging");
        vm.FtpsActiveCertDomains.Should().Be("ftp.example.com");
        vm.FtpsActiveCertRemainingText.Should().Contain("残り 20 日");
        vm.FtpsActiveCertRemainingColor.Should().Be("#FDE68A");

        vm.MgmtActiveCertSourceLabel.Should().Be("自己署名 (既定)");
        vm.CertificateRows.Should().HaveCount(1);
        vm.CertificateRows[0].CanRevoke.Should().BeTrue();
        vm.CertificateRows[0].CanDelete.Should().BeFalse();

        // 失効モーダル操作の検証
        vm.OpenRevokeCertModalCommand.Execute(vm.CertificateRows[0]);
        vm.IsCertRevokeModalOpen.Should().BeTrue();
        vm.RevokeSelectedReason = "KeyCompromise";
        await vm.ConfirmRevokeCertModalCommand.ExecuteAsync(null);
        vm.IsCertRevokeModalOpen.Should().BeFalse();
        revokedCalled.Should().BeTrue();
        vm.CertStatusFeedback.Should().Contain("KeyCompromise");

        // 手動 PEM プレビュー検証
        (string pem, string key) = CreateTestSelfSignedPem(["preview.example.com"], DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(120));
        vm.CertPem = pem;
        vm.CertPrivateKeyPem = key;
        vm.PreviewManualCertificateCommand.Execute(null);
        vm.ManualCertPreviewSummary.Should().Contain("preview.example.com");
        vm.ManualCertPreviewSummary.Should().Contain("一致 (OK)");
        vm.ManualCertPreviewColor.Should().Be("#86EFAC");
    }

    /// <summary>
    /// [UT_CERT_CHAIN_001_ApplyToRuntime_ExportsFullChainPemAndPfxWithIntermediates] fullchain PEM 適用時に ftps-cert-chain.pem および管理 PFX へ中間証明書が含まれ、フォールバック時に古いチェーンが上書きされることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_CHAIN_001_ApplyToRuntime_ExportsFullChainPemAndPfxWithIntermediates()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-cert-chain-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            (string leafPem, string intermediatePem, string leafKeyPem, string leafSha256, string interSha256) =
                CreateTestLeafAndIntermediatePem("ftps.example.com");

            string fullChainPem = leafPem + "\n" + intermediatePem;
            var entity = new CertificateEntity
            {
                Id = Guid.NewGuid(),
                Name = "chain-test",
                Usage = "Both",
                SourceType = "Manual",
                CertPem = fullChainPem,
                PrivateKeyEnc = "unused",
                Subject = "CN=ftps.example.com",
                Issuer = "CN=Test Intermediate CA",
                DomainsJson = "[\"ftps.example.com\"]",
                NotBeforeUtc = DateTimeOffset.UtcNow.AddDays(-1),
                NotAfter = DateTimeOffset.UtcNow.AddDays(90),
                Thumbprint = leafSha256,
                Status = "Active",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            };

            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "1.9.0", tempDir, DateTimeOffset.UtcNow);
            var mgmtHolder = new ManagementCertificateHolder();
            var service = new TlsCertificateRuntimeService(runtimeInfo, mgmtHolder);

            await service.ApplyToRuntimeAsync(entity, "Both", leafKeyPem);

            string chainPemPath = Path.Combine(tempDir, "ftps-cert-chain.pem");
            File.Exists(chainPemPath).Should().BeTrue("ftps-cert-chain.pem must be written when applying FTPS certificate");
            var exportedChain = new X509Certificate2Collection();
            exportedChain.ImportFromPem(await File.ReadAllTextAsync(chainPemPath));
            exportedChain.Should().HaveCount(2);
            exportedChain[0].GetCertHashString(HashAlgorithmName.SHA256).Should().Be(leafSha256);
            exportedChain[1].GetCertHashString(HashAlgorithmName.SHA256).Should().Be(interSha256);

            string leafDerPath = Path.Combine(tempDir, "ftps-cert.der");
            File.Exists(leafDerPath).Should().BeTrue();
            using X509Certificate2 leafFromDer = X509CertificateLoader.LoadCertificateFromFile(leafDerPath);
            leafFromDer.GetCertHashString(HashAlgorithmName.SHA256).Should().Be(leafSha256);

            string pfxPath = Path.Combine(tempDir, "management-https.pfx");
            File.Exists(pfxPath).Should().BeTrue();
            X509Certificate2Collection pfxCollection = X509CertificateLoader.LoadPkcs12CollectionFromFile(pfxPath, password: null);
            pfxCollection.Should().HaveCount(2, "management-https.pfx must include intermediate certificates");
            pfxCollection.Cast<X509Certificate2>().Select(c => c.GetCertHashString(HashAlgorithmName.SHA256))
                .Should().Contain([leafSha256, interSha256]);
            pfxCollection.Cast<X509Certificate2>().Single(c => c.GetCertHashString(HashAlgorithmName.SHA256) == leafSha256)
                .HasPrivateKey.Should().BeTrue();

            // 既定自己署名フォールバック時に古い中間証明書チェーンが残らないことを検証
            await service.ApplyDefaultSelfSignedFallbackAsync("Ftps");
            var fallbackChain = new X509Certificate2Collection();
            fallbackChain.ImportFromPem(await File.ReadAllTextAsync(chainPemPath));
            fallbackChain.Should().HaveCount(1);
            fallbackChain[0].Subject.Should().Contain("CN=JinraiFTPD");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static (string LeafPem, string IntermediatePem, string LeafKeyPem, string LeafSha256, string InterSha256)
        CreateTestLeafAndIntermediatePem(string dnsName)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using var caKey = RSA.Create(2048);
        var caReq = new CertificateRequest("CN=Test Intermediate CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        using X509Certificate2 caCert = caReq.CreateSelfSigned(now.AddDays(-2), now.AddYears(2));

        using var leafKey = RSA.Create(2048);
        var leafReq = new CertificateRequest($"CN={dnsName}", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        leafReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(dnsName);
        leafReq.CertificateExtensions.Add(san.Build());
        using X509Certificate2 leafNoKey = leafReq.Create(caCert, now.AddDays(-1), now.AddDays(90), new byte[] { 1, 2, 3, 4 });

        return (
            leafNoKey.ExportCertificatePem(),
            caCert.ExportCertificatePem(),
            leafKey.ExportPkcs8PrivateKeyPem(),
            leafNoKey.GetCertHashString(HashAlgorithmName.SHA256),
            caCert.GetCertHashString(HashAlgorithmName.SHA256));
    }

    private static (string CertPem, string PrivateKeyPem) CreateTestSelfSignedPem(
        IReadOnlyList<string> dnsNames,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest($"CN={dnsNames[0]}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (string d in dnsNames) san.AddDnsName(d);
        req.CertificateExtensions.Add(san.Build());
        using X509Certificate2 cert = req.CreateSelfSigned(notBefore, notAfter);
        return (cert.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) =>
        new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}

