// ============================================================================
// ファイル名 : CertificateRevokeFallbackAndNonceTests.cs
// 機能概要   : 証明書失効時の自動フォールバック・再適用禁止・Replay-Nonce Base64Url 検証・リトライを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [CertificateRevokeFallbackAndNonceTests] SCR-041 証明書失効時の自動フォールバック・再適用禁止、および <see cref="AcmeV2Client"/> の Replay-Nonce 検証／自動リトライを検証します。
/// </summary>
public sealed class CertificateRevokeFallbackAndNonceTests
{
    /// <summary>
    /// [UT_REVOKE_001_ActiveCert_FallsBackToOtherValidNonSelfSignedCert_AndReloadsRuntime]
    /// アクティブな証明書（FTPS＋管理画面両方）を Revoke した際、自己署名よりも他の有効な CA 証明書を優先して自動フォールバックし、
    /// DB フラグ・FTPS/管理画面ランタイムファイル・動的証明書ホルダー・設定世代・監査ログが更新されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_REVOKE_001_ActiveCert_FallsBackToOtherValidNonSelfSignedCert_AndReloadsRuntime()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-rev-fb1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

        try
        {
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            using X509Certificate2 initialMgmtCert = CreateSignedCertPair("initial.local", "CN=Initial Issuer").Cert;
            var mgmtHolder = new ManagementCertificateHolder(X509CertificateLoader.LoadCertificate(initialMgmtCert.RawData));
            var notifier = new RecordingSettingsNotifier();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo, mgmtHolder, notifier);

            int revokePosts = 0;
            using var caHandler = new StubHttpMessageHandler((req, _) =>
            {
                string url = req.RequestUri!.AbsoluteUri;
                HttpResponseMessage resp;
                if (url.EndsWith("/directory", StringComparison.Ordinal))
                {
                    resp = JsonResponse(HttpStatusCode.OK, new
                    {
                        newNonce = "https://ca.test/nonce",
                        newAccount = "https://ca.test/acct",
                        newOrder = "https://ca.test/order",
                        revokeCert = "https://ca.test/revoke",
                    });
                }
                else if (url.EndsWith("/nonce", StringComparison.Ordinal))
                {
                    resp = new HttpResponseMessage(HttpStatusCode.OK);
                }
                else if (url.EndsWith("/revoke", StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref revokePosts);
                    resp = new HttpResponseMessage(HttpStatusCode.OK);
                }
                else
                {
                    resp = new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                resp.Headers.TryAddWithoutValidation("Replay-Nonce", "dGVzdC1ub25jZS0wMDE");
                return Task.FromResult(resp);
            });

            var orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(new HttpClient(caHandler)),
                new AcmeChallengeStore(),
                protector,
                runtimeService,
                TimeProvider.System);

            await using var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            (X509Certificate2 activeCert, string activeKeyPem) = CreateSignedCertPair("active.example.com", "CN=Example CA");
            (X509Certificate2 selfSignedCert, string selfSignedKeyPem) = CreateSignedCertPair("self.example.com", null);
            (X509Certificate2 caFallbackCert, string caFallbackKeyPem) = CreateSignedCertPair("fallback.example.com", "CN=Example CA");

            Guid activeId = Guid.CreateVersion7();
            Guid selfSignedId = Guid.CreateVersion7();
            Guid caFallbackId = Guid.CreateVersion7();

            db.Certificates.AddRange(
                new CertificateEntity
                {
                    Id = activeId,
                    Name = "Active ACME Cert",
                    Usage = "Both",
                    SourceType = "Acme",
                    AcmeProvider = "LetsEncrypt",
                    AcmeDirectoryUrl = "https://ca.test/directory",
                    AcmeAccountEmail = "admin@example.com",
                    AcmeAccountKeyPem = protector.Protect(AcmeV2Client.GenerateAccountKeyPem()),
                    AcmeAccountUrl = "https://ca.test/acct/1",
                    Subject = activeCert.Subject,
                    Issuer = activeCert.Issuer,
                    DomainsJson = "[\"active.example.com\"]",
                    CertPem = activeCert.ExportCertificatePem(),
                    PrivateKeyEnc = protector.Protect(activeKeyPem),
                    NotAfter = now.AddDays(60),
                    Thumbprint = activeCert.Thumbprint,
                    Status = "Active",
                    IsActive = true,
                    IsActiveForFtps = true,
                    IsActiveForManagement = true,
                    CreatedAtUtc = now.AddDays(-10),
                    UpdatedAtUtc = now.AddDays(-10),
                },
                new CertificateEntity
                {
                    Id = selfSignedId,
                    Name = "Registered Self-Signed",
                    Usage = "Both",
                    SourceType = "SelfSigned",
                    Subject = selfSignedCert.Subject,
                    Issuer = selfSignedCert.Issuer,
                    DomainsJson = "[\"self.example.com\"]",
                    CertPem = selfSignedCert.ExportCertificatePem(),
                    PrivateKeyEnc = protector.Protect(selfSignedKeyPem),
                    NotAfter = now.AddDays(90),
                    Thumbprint = selfSignedCert.Thumbprint,
                    Status = "Inactive",
                    CreatedAtUtc = now.AddDays(-1),
                    UpdatedAtUtc = now.AddDays(-1),
                },
                new CertificateEntity
                {
                    Id = caFallbackId,
                    Name = "Valid CA Fallback Cert",
                    Usage = "Both",
                    SourceType = "ManualUpload",
                    Subject = caFallbackCert.Subject,
                    Issuer = caFallbackCert.Issuer,
                    DomainsJson = "[\"fallback.example.com\"]",
                    CertPem = caFallbackCert.ExportCertificatePem(),
                    PrivateKeyEnc = protector.Protect(caFallbackKeyPem),
                    NotAfter = now.AddDays(80),
                    Thumbprint = caFallbackCert.Thumbprint,
                    Status = "Inactive",
                    CreatedAtUtc = now.AddDays(-5),
                    UpdatedAtUtc = now.AddDays(-5),
                });
            await db.SaveChangesAsync();

            activeCert.Dispose();
            selfSignedCert.Dispose();

            AcmeOperationOutcome<CertificateRevokeResponse> outcome = await orchestrator.RevokeAsync(
                activeId,
                new CertificateRevokeRequest("Superseded", ReissueAfterRevoke: false),
                db,
                audit,
                "superadmin",
                "127.0.0.1");

            revokePosts.Should().Be(1);
            outcome.IsSuccess.Should().BeTrue(outcome.ErrorMessage);
            outcome.Data.Should().NotBeNull();
            CertificateRevokeResponse res = outcome.Data!;

            res.RevokedCertificate.Status.Should().Be("Revoked");
            res.RevokedCertificate.IsActiveForFtps.Should().BeFalse();
            res.RevokedCertificate.IsActiveForManagement.Should().BeFalse();
            res.FallbackApplied.Should().BeTrue();
            res.FallbackFtpsCertificateId.Should().Be(caFallbackId);
            res.FallbackFtpsCertificateName.Should().Be("Valid CA Fallback Cert");
            res.FallbackManagementCertificateId.Should().Be(caFallbackId);
            res.FallbackManagementCertificateName.Should().Be("Valid CA Fallback Cert");
            res.ManagementCertSwitched.Should().BeTrue();

            CertificateEntity savedActive = await db.Certificates.AsNoTracking().FirstAsync(c => c.Id == activeId);
            savedActive.Status.Should().Be("Revoked");
            savedActive.IsActive.Should().BeFalse();
            savedActive.IsActiveForFtps.Should().BeFalse();
            savedActive.IsActiveForManagement.Should().BeFalse();

            CertificateEntity savedFallback = await db.Certificates.AsNoTracking().FirstAsync(c => c.Id == caFallbackId);
            savedFallback.IsActiveForFtps.Should().BeTrue();
            savedFallback.IsActiveForManagement.Should().BeTrue();
            savedFallback.Status.Should().Be("Active");

            // ランタイム DER / PFX / ホルダーおよび設定世代がフォールバック証明書へ更新されていること
            using X509Certificate2 runtimeFtps = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(tempDir, "ftps-cert.der"));
            runtimeFtps.Thumbprint.Should().Be(caFallbackCert.Thumbprint);
            File.Exists(Path.Combine(tempDir, "ftps-key.der")).Should().BeTrue();
            mgmtHolder.GetCertificate()!.Thumbprint.Should().Be(caFallbackCert.Thumbprint);
            notifier.LatestSnapshot.Generation.Should().BeGreaterThan(1);
            caFallbackCert.Dispose();

            List<string> auditActions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
            auditActions.Should().Contain("CERT_REVOKE");
            auditActions.Should().Contain("CERT_FALLBACK");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_REVOKE_002_ActiveCert_NoOtherValidCert_FallsBackToDefaultSelfSigned_AndReloadsRuntime]
    /// 他に有効な証明書が存在しない（期限切れ・PendingChallenge のみ存在する）状態でアクティブ証明書を Revoke した際、
    /// システム既定の自己署名証明書が自動再生成・適用・動的リロードされることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_REVOKE_002_ActiveCert_NoOtherValidCert_FallsBackToDefaultSelfSigned_AndReloadsRuntime()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-rev-fb2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

        try
        {
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            using X509Certificate2 initialMgmt = CreateSignedCertPair("active.example.com", "CN=Old Active").Cert;
            var mgmtHolder = new ManagementCertificateHolder(X509CertificateLoader.LoadCertificate(initialMgmt.RawData));
            var notifier = new RecordingSettingsNotifier();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo, mgmtHolder, notifier);

            using var caHandler = new StubHttpMessageHandler((req, _) =>
            {
                string url = req.RequestUri!.AbsoluteUri;
                HttpResponseMessage resp = url.EndsWith("/directory", StringComparison.Ordinal)
                    ? JsonResponse(HttpStatusCode.OK, new
                    {
                        newNonce = "https://ca.test/nonce",
                        newAccount = "https://ca.test/acct",
                        newOrder = "https://ca.test/order",
                        revokeCert = "https://ca.test/revoke",
                    })
                    : new HttpResponseMessage(HttpStatusCode.OK);
                resp.Headers.TryAddWithoutValidation("Replay-Nonce", "dGVzdC1ub25jZS0wMDI");
                return Task.FromResult(resp);
            });

            var orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(new HttpClient(caHandler)),
                new AcmeChallengeStore(),
                protector,
                runtimeService,
                TimeProvider.System);

            await using var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            (X509Certificate2 activeCert, string activeKeyPem) = CreateSignedCertPair("only-active.example.com", "CN=Example CA");
            (X509Certificate2 expiredCert, string expiredKeyPem) = CreateSignedCertPair("expired.example.com", "CN=Example CA");
            Guid activeId = Guid.CreateVersion7();

            db.Certificates.AddRange(
                new CertificateEntity
                {
                    Id = activeId,
                    Name = "Only Active ACME",
                    Usage = "Both",
                    SourceType = "Acme",
                    AcmeProvider = "LetsEncrypt",
                    AcmeDirectoryUrl = "https://ca.test/directory",
                    AcmeAccountEmail = "admin@example.com",
                    AcmeAccountKeyPem = protector.Protect(AcmeV2Client.GenerateAccountKeyPem()),
                    AcmeAccountUrl = "https://ca.test/acct/1",
                    Subject = activeCert.Subject,
                    Issuer = activeCert.Issuer,
                    DomainsJson = "[\"only-active.example.com\"]",
                    CertPem = activeCert.ExportCertificatePem(),
                    PrivateKeyEnc = protector.Protect(activeKeyPem),
                    NotAfter = now.AddDays(60),
                    Thumbprint = activeCert.Thumbprint,
                    Status = "Active",
                    IsActive = true,
                    IsActiveForFtps = true,
                    IsActiveForManagement = true,
                },
                new CertificateEntity
                {
                    Id = Guid.CreateVersion7(),
                    Name = "Expired Unused",
                    Usage = "Both",
                    SourceType = "ManualUpload",
                    Subject = expiredCert.Subject,
                    Issuer = expiredCert.Issuer,
                    DomainsJson = "[\"expired.example.com\"]",
                    CertPem = expiredCert.ExportCertificatePem(),
                    PrivateKeyEnc = protector.Protect(expiredKeyPem),
                    NotAfter = now.AddDays(-1),
                    Thumbprint = expiredCert.Thumbprint,
                    Status = "Expired",
                },
                new CertificateEntity
                {
                    Id = Guid.CreateVersion7(),
                    Name = "Pending Unused",
                    Usage = "Both",
                    SourceType = "Acme",
                    Status = "PendingChallenge",
                });
            await db.SaveChangesAsync();

            string oldThumbprint = activeCert.Thumbprint;
            activeCert.Dispose();
            expiredCert.Dispose();

            AcmeOperationOutcome<CertificateRevokeResponse> outcome = await orchestrator.RevokeAsync(
                activeId,
                new CertificateRevokeRequest("KeyCompromise", ReissueAfterRevoke: false),
                db,
                audit,
                "superadmin",
                "127.0.0.1");

            outcome.IsSuccess.Should().BeTrue(outcome.ErrorMessage);
            CertificateRevokeResponse res = outcome.Data!;
            res.FallbackApplied.Should().BeTrue();
            res.FallbackFtpsCertificateId.Should().BeNull();
            res.FallbackFtpsCertificateName.Should().Be(TlsCertificateRuntimeService.DefaultSelfSignedDisplayName);
            res.FallbackManagementCertificateId.Should().BeNull();
            res.FallbackManagementCertificateName.Should().Be(TlsCertificateRuntimeService.DefaultSelfSignedDisplayName);
            res.ManagementCertSwitched.Should().BeTrue();

            using X509Certificate2 runtimeFtps = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(tempDir, "ftps-cert.der"));
            runtimeFtps.Thumbprint.Should().NotBe(oldThumbprint);
            runtimeFtps.Subject.Should().Contain("CN=JinraiFTPD");
            File.Exists(Path.Combine(tempDir, "management-https.pfx")).Should().BeTrue();
            mgmtHolder.GetCertificate()!.Subject.Should().Contain("CN=JinraiFTPD Management");
            mgmtHolder.GetCertificate()!.Thumbprint.Should().NotBe(initialMgmt.Thumbprint);
            notifier.LatestSnapshot.Generation.Should().BeGreaterThan(1);

            List<string> auditActions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
            auditActions.Should().Contain("CERT_REVOKE");
            auditActions.Should().Contain("CERT_FALLBACK");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_REVOKE_003_ApplyCertificateAsync_RevokedCert_ReturnsHttp400]
    /// 失効済み（Revoked）状態の証明書を再適用しようとした場合に HTTP 400（適用禁止メッセージ）が返却されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_REVOKE_003_ApplyCertificateAsync_RevokedCert_ReturnsHttp400()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-rev-apply-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

        try
        {
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            var orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(),
                new AcmeChallengeStore(),
                protector,
                new TlsCertificateRuntimeService(runtimeInfo),
                TimeProvider.System);

            await using var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            (X509Certificate2 cert, string keyPem) = CreateSignedCertPair("revoked.example.com", "CN=Example CA");
            Guid certId = Guid.CreateVersion7();
            db.Certificates.Add(new CertificateEntity
            {
                Id = certId,
                Name = "Revoked Cert",
                Usage = "Both",
                SourceType = "Acme",
                Subject = cert.Subject,
                Issuer = cert.Issuer,
                DomainsJson = "[\"revoked.example.com\"]",
                CertPem = cert.ExportCertificatePem(),
                PrivateKeyEnc = protector.Protect(keyPem),
                NotAfter = DateTimeOffset.UtcNow.AddDays(60),
                Thumbprint = cert.Thumbprint,
                Status = "Revoked",
            });
            await db.SaveChangesAsync();
            cert.Dispose();

            AcmeOperationOutcome<CertificateDetailDto> ftpsOutcome = await orchestrator.ApplyCertificateAsync(
                certId, "Ftps", db, audit, "superadmin", "127.0.0.1");
            ftpsOutcome.IsSuccess.Should().BeFalse();
            ftpsOutcome.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
            ftpsOutcome.ErrorMessage.Should().Be("失効済みの証明書は適用できません。");

            AcmeOperationOutcome<CertificateDetailDto> mgmtOutcome = await orchestrator.ApplyCertificateAsync(
                certId, "ManagementHttps", db, audit, "superadmin", "127.0.0.1");
            mgmtOutcome.IsSuccess.Should().BeFalse();
            mgmtOutcome.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
            mgmtOutcome.ErrorMessage.Should().Be("失効済みの証明書は適用できません。");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_NONCE_001_IsValidBase64UrlNonce_And_TryExtractValidReplayNonce_ValidateProperly]
    /// <see cref="AcmeV2Client.IsValidBase64UrlNonce"/> および <see cref="AcmeV2Client.TryExtractValidReplayNonce"/> が
    /// 有効な Base64Url 文字列のみを受理し、空文字・空白・+・/・=・カンマ連結複数値・不正文字を拒否することを検証します。
    /// </summary>
    [Fact]
    public void UT_NONCE_001_IsValidBase64UrlNonce_And_TryExtractValidReplayNonce_ValidateProperly()
    {
        AcmeV2Client.IsValidBase64UrlNonce("dGVzdC1ub25jZV8xMjM").Should().BeTrue();
        AcmeV2Client.IsValidBase64UrlNonce("abcDEF0123_-").Should().BeTrue();

        AcmeV2Client.IsValidBase64UrlNonce(null).Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce(string.Empty).Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce("   ").Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce("abc def").Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce("abc+def").Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce("abc/def").Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce("abc=").Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce("abc, def").Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce("日本語").Should().BeFalse();
        AcmeV2Client.IsValidBase64UrlNonce("a").Should().BeFalse();

        using var validResp = new HttpResponseMessage(HttpStatusCode.OK);
        validResp.Headers.TryAddWithoutValidation("Replay-Nonce", "  dGVzdC1ub25jZV8xMjM  ");
        AcmeV2Client.TryExtractValidReplayNonce(validResp, out string extracted).Should().BeTrue();
        extracted.Should().Be("dGVzdC1ub25jZV8xMjM");

        using var missingResp = new HttpResponseMessage(HttpStatusCode.OK);
        AcmeV2Client.TryExtractValidReplayNonce(missingResp, out _).Should().BeFalse();

        using var duplicateHeaderResp = new HttpResponseMessage(HttpStatusCode.OK);
        duplicateHeaderResp.Headers.TryAddWithoutValidation("Replay-Nonce", "dGVzdDE");
        duplicateHeaderResp.Headers.TryAddWithoutValidation("Replay-Nonce", "dGVzdDI");
        AcmeV2Client.TryExtractValidReplayNonce(duplicateHeaderResp, out _).Should().BeFalse();

        using var commaJoinedResp = new HttpResponseMessage(HttpStatusCode.OK);
        commaJoinedResp.Headers.TryAddWithoutValidation("Replay-Nonce", "dGVzdDE, dGVzdDI");
        AcmeV2Client.TryExtractValidReplayNonce(commaJoinedResp, out _).Should().BeFalse();
    }

    /// <summary>
    /// [UT_NONCE_002_BadNonce_RetriesWithFreshHeadNonce_AndSucceeds]
    /// <c>urn:ietf:params:acme:error:badNonce</c> 応答時にキャッシュ済み Nonce を破棄し、HEAD newNonce で新規取得した Nonce で再署名リトライして成功することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_NONCE_002_BadNonce_RetriesWithFreshHeadNonce_AndSucceeds()
    {
        int nonceSeq = 0;
        var postNonces = new List<string>();
        var diagLogs = new List<string>();

        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith("/nonce", StringComparison.Ordinal))
            {
                int seq = Interlocked.Increment(ref nonceSeq);
                var nResp = new HttpResponseMessage(HttpStatusCode.NoContent);
                nResp.Headers.TryAddWithoutValidation("Replay-Nonce", EncodeNonce($"fresh-{seq}"));
                return nResp;
            }

            string body = await req.Content!.ReadAsStringAsync(ct);
            postNonces.Add(ExtractProtectedNonce(body));

            if (postNonces.Count == 1)
            {
                return JsonResponse(HttpStatusCode.BadRequest, new
                {
                    type = "urn:ietf:params:acme:error:badNonce",
                    detail = "JWS has an invalid anti-replay nonce",
                    status = 400,
                });
            }

            var okResp = JsonResponse(HttpStatusCode.Created, new { status = "valid" });
            okResp.Headers.Location = new Uri("https://ca.test/acct/1");
            okResp.Headers.TryAddWithoutValidation("Replay-Nonce", EncodeNonce("next-ok"));
            return okResp;
        });

        var client = new AcmeV2Client(new HttpClient(handler));
        var dir = new AcmeDirectoryInfo("https://ca.test/nonce", "https://ca.test/acct", "https://ca.test/order", "https://ca.test/revoke");
        string accountKeyPem = AcmeV2Client.GenerateAccountKeyPem();

        AcmeAccountState account = await client.EnsureAccountAsync(dir, "ops@example.com", accountKeyPem, diagnosticLog: diagLogs.Add);
        account.AccountUrl.Should().Be("https://ca.test/acct/1");
        postNonces.Should().HaveCount(2);
        postNonces[0].Should().Be(EncodeNonce("fresh-1"));
        postNonces[1].Should().Be(EncodeNonce("fresh-2"));
        nonceSeq.Should().Be(2);
        diagLogs.Should().Contain(l => l.Contains("リトライ", StringComparison.Ordinal));
    }

    /// <summary>
    /// [UT_NONCE_003_ZeroSslMalformedReplayNonce_WithInvalidHeader_RecoversViaHeadNewNonce]
    /// ZeroSSL 固有の <c>urn:ietf:params:acme:error:malformed</c>（<c>The Replay Nonce could not be base64url-decoded</c>）と不正な Replay-Nonce ヘッダーを受信した場合でも、
    /// 不正ヘッダーを採用せず HEAD newNonce で有効な Nonce を再取得し 2 回目で成功することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_NONCE_003_ZeroSslMalformedReplayNonce_WithInvalidHeader_RecoversViaHeadNewNonce()
    {
        int nonceSeq = 0;
        var postNonces = new List<string>();

        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith("/nonce", StringComparison.Ordinal))
            {
                int seq = Interlocked.Increment(ref nonceSeq);
                var nResp = new HttpResponseMessage(HttpStatusCode.NoContent);
                nResp.Headers.TryAddWithoutValidation("Replay-Nonce", EncodeNonce($"zssl-{seq}"));
                return nResp;
            }

            string body = await req.Content!.ReadAsStringAsync(ct);
            postNonces.Add(ExtractProtectedNonce(body));

            if (postNonces.Count == 1)
            {
                HttpResponseMessage errResp = JsonResponse(HttpStatusCode.BadRequest, new
                {
                    type = "urn:ietf:params:acme:error:malformed",
                    detail = "The Replay Nonce could not be base64url-decoded",
                    status = 400,
                });
                errResp.Headers.TryAddWithoutValidation("Replay-Nonce", "invalid+nonce, duplicate=");
                return errResp;
            }

            HttpResponseMessage okResp = JsonResponse(HttpStatusCode.Created, new { status = "valid" });
            okResp.Headers.Location = new Uri("https://ca.test/acct/zerossl");
            okResp.Headers.TryAddWithoutValidation("Replay-Nonce", EncodeNonce("zssl-final"));
            return okResp;
        });

        var client = new AcmeV2Client(new HttpClient(handler));
        var dir = new AcmeDirectoryInfo("https://ca.test/nonce", "https://ca.test/acct", "https://ca.test/order", "https://ca.test/revoke");

        AcmeAccountState account = await client.EnsureAccountAsync(dir, "ops@example.com");
        account.AccountUrl.Should().Be("https://ca.test/acct/zerossl");
        postNonces.Should().HaveCount(2);
        postNonces[0].Should().Be(EncodeNonce("zssl-1"));
        postNonces[1].Should().Be(EncodeNonce("zssl-2"));
        nonceSeq.Should().Be(2);
    }

    /// <summary>
    /// [UT_NONCE_004_NonceErrorExceedingMaxRetries_ThrowsAcmeProblemException]
    /// Replay-Nonce エラーがリトライ上限（3 回リトライ＝合計 4 回試行）を超えて継続した場合に <see cref="AcmeProblemException"/> が送出されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_NONCE_004_NonceErrorExceedingMaxRetries_ThrowsAcmeProblemException()
    {
        int postCount = 0;
        int nonceCount = 0;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsoluteUri.EndsWith("/nonce", StringComparison.Ordinal))
            {
                int seq = Interlocked.Increment(ref nonceCount);
                var nResp = new HttpResponseMessage(HttpStatusCode.NoContent);
                nResp.Headers.TryAddWithoutValidation("Replay-Nonce", EncodeNonce($"retry-{seq}"));
                return Task.FromResult(nResp);
            }

            Interlocked.Increment(ref postCount);
            return Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, new
            {
                type = "urn:ietf:params:acme:error:malformed",
                detail = "The Replay Nonce could not be base64url-decoded",
                status = 400,
            }));
        });

        var client = new AcmeV2Client(new HttpClient(handler));
        var dir = new AcmeDirectoryInfo("https://ca.test/nonce", "https://ca.test/acct", "https://ca.test/order", "https://ca.test/revoke");

        Func<Task> act = () => client.EnsureAccountAsync(dir, "ops@example.com");
        await act.Should().ThrowAsync<AcmeProblemException>()
            .Where(ex => ex.AcmeErrorDetail != null && ex.AcmeErrorDetail.Contains("base64url", StringComparison.OrdinalIgnoreCase));

        postCount.Should().Be(1 + AcmeV2Client.MaxNonceRetryCount);
        nonceCount.Should().Be(1 + AcmeV2Client.MaxNonceRetryCount);
    }

    private static (X509Certificate2 Cert, string KeyPem) CreateSignedCertPair(string dnsName, string? issuerDn)
    {
        using var rsa = RSA.Create(2048);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(dnsName);

        if (string.IsNullOrWhiteSpace(issuerDn))
        {
            var selfReq = new CertificateRequest($"CN={dnsName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            selfReq.CertificateExtensions.Add(san.Build());
            X509Certificate2 selfCert = selfReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(90));
            return (selfCert, rsa.ExportPkcs8PrivateKeyPem());
        }

        using var caKey = RSA.Create(2048);
        var caReq = new CertificateRequest(issuerDn, caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using X509Certificate2 caCert = caReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddYears(5));

        var leafReq = new CertificateRequest($"CN={dnsName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        leafReq.CertificateExtensions.Add(san.Build());
        byte[] serial = BitConverter.GetBytes(DateTimeOffset.UtcNow.Ticks);
        X509Certificate2 signed = leafReq.Create(caCert, DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(90), serial);
        return (signed, rsa.ExportPkcs8PrivateKeyPem());
    }

    private static string EncodeNonce(string raw)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(raw)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string ExtractProtectedNonce(string jwsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(jwsJson);
        string protectedB64 = doc.RootElement.GetProperty("protected").GetString()!;
        string s = protectedB64.Replace('-', '+').Replace('_', '/');
        int mod = s.Length % 4;
        if (mod == 2) s += "==";
        else if (mod == 3) s += "=";
        string decoded = Encoding.UTF8.GetString(Convert.FromBase64String(s));
        using JsonDocument hdr = JsonDocument.Parse(decoded);
        return hdr.RootElement.GetProperty("nonce").GetString()!;
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload)
        => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    private sealed class RecordingSettingsNotifier : IServerSettingsRuntimeNotifier
    {
        public ServerSettingsRuntimeSnapshot LatestSnapshot { get; private set; } = ServerSettingsRuntimeSnapshot.CreateDefault(1);

        public ServerSettingsRuntimeSnapshot? GetCurrentSnapshot() => LatestSnapshot;

        public Task NotifySettingsUpdatedAsync(ServerSettingsRuntimeSnapshot snapshot, CancellationToken ct = default)
        {
            LatestSnapshot = snapshot;
            return Task.CompletedTask;
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }
}

