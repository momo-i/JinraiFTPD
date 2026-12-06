// ============================================================================
// ファイル名 : CertificateReconcileTests.cs
// 機能概要   : 起動時および SCR-041 再読込時のアクティブ証明書整合性チェック・自動フォールバック・動的リロードを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-07
// 更新日     : 2026-12-07
// ============================================================================

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Application.Settings;
using VirtualFTP.Desktop.Services;
using VirtualFTP.Desktop.ViewModels;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Services;

namespace VirtualFTP.UnitTests.Management;

/// <summary>
/// [CertificateReconcileTests] サーバー起動時および SCR-041 再読込時に無効なアクティブ証明書（削除・Revoked・PendingChallenge・孤立実ファイル等）を検知して自動フォールバックおよび動的リロードを行う処理を検証します。
/// </summary>
public sealed class CertificateReconcileTests
{
    /// <summary>
    /// [UT_RECONCILE_001_DeletedActiveCert_FallsBackToOtherValidCert_AndReloadsRuntime]
    /// アクティブ設定された証明書が DB から削除されていた場合に整合性チェックがそれを検知し、他の有効 CA 証明書へ優先フォールバックして
    /// FTPS / 管理画面ランタイム・設定世代・監査ログ（CERT_RECONCILE_FALLBACK）を更新することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RECONCILE_001_DeletedActiveCert_FallsBackToOtherValidCert_AndReloadsRuntime()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-rec1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "virtualftp.db");

        try
        {
            DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            using X509Certificate2 initialMgmtCert = CreateSignedCertPair("init.local", null).Cert;
            var mgmtHolder = new ManagementCertificateHolder(X509CertificateLoader.LoadCertificate(initialMgmtCert.RawData));
            var notifier = new RecordingSettingsNotifier();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo, mgmtHolder, notifier);
            var orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(),
                new AcmeChallengeStore(),
                protector,
                runtimeService,
                TimeProvider.System);

            await using var db = new VirtualFtpDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            (X509Certificate2 activeCert, string activeKeyPem) = CreateSignedCertPair("deleted-active.example.com", "CN=Example CA");
            (X509Certificate2 caBackupCert, string caBackupKeyPem) = CreateSignedCertPair("backup-ca.example.com", "CN=Example CA");
            (X509Certificate2 selfBackupCert, string selfBackupKeyPem) = CreateSignedCertPair("backup-self.example.com", null);

            Guid deletedId = Guid.CreateVersion7();
            Guid caBackupId = Guid.CreateVersion7();
            Guid selfBackupId = Guid.CreateVersion7();

            var deletedEntity = new CertificateEntity
            {
                Id = deletedId,
                Name = "Will Be Deleted",
                Usage = "Both",
                SourceType = "Manual",
                Subject = activeCert.Subject,
                Issuer = activeCert.Issuer,
                DomainsJson = "[\"deleted-active.example.com\"]",
                CertPem = activeCert.ExportCertificatePem(),
                PrivateKeyEnc = protector.Protect(activeKeyPem),
                NotAfter = now.AddDays(60),
                Thumbprint = activeCert.Thumbprint,
                Status = "Inactive",
            };

            await orchestrator.SetActiveFlagsExclusiveAsync(db, deletedEntity, "Both", activeKeyPem, CancellationToken.None);

            db.Certificates.AddRange(
                new CertificateEntity
                {
                    Id = caBackupId,
                    Name = "Valid CA Backup",
                    Usage = "Both",
                    SourceType = "Manual",
                    Subject = caBackupCert.Subject,
                    Issuer = caBackupCert.Issuer,
                    DomainsJson = "[\"backup-ca.example.com\"]",
                    CertPem = caBackupCert.ExportCertificatePem(),
                    PrivateKeyEnc = protector.Protect(caBackupKeyPem),
                    NotAfter = now.AddDays(90),
                    Thumbprint = caBackupCert.Thumbprint,
                    Status = "Inactive",
                    UpdatedAtUtc = now.AddMinutes(-5),
                },
                new CertificateEntity
                {
                    Id = selfBackupId,
                    Name = "Registered Self Backup",
                    Usage = "Both",
                    SourceType = "SelfSigned",
                    Subject = selfBackupCert.Subject,
                    Issuer = selfBackupCert.Issuer,
                    DomainsJson = "[\"backup-self.example.com\"]",
                    CertPem = selfBackupCert.ExportCertificatePem(),
                    PrivateKeyEnc = protector.Protect(selfBackupKeyPem),
                    NotAfter = now.AddDays(90),
                    Thumbprint = selfBackupCert.Thumbprint,
                    Status = "Inactive",
                    UpdatedAtUtc = now,
                });
            await db.SaveChangesAsync();

            // 適用中の証明書レコードを DB から直接削除（不整合状態をシミュレート）
            await db.Certificates.Where(c => c.Id == deletedId).ExecuteDeleteAsync();

            CertificatesOverviewResponse overview = await orchestrator.BuildOverviewWithReconcileAsync(
                db, audit, "system:startup", "127.0.0.1", "startup");

            overview.FallbackTriggered.Should().BeTrue();
            overview.ManagementCertSwitched.Should().BeTrue();
            overview.FallbackFtpsCertificateId.Should().Be(caBackupId);
            overview.FallbackFtpsCertificateName.Should().Be("Valid CA Backup");
            overview.FallbackManagementCertificateId.Should().Be(caBackupId);
            overview.FallbackManagementCertificateName.Should().Be("Valid CA Backup");
            overview.ActiveFtps?.CertificateId.Should().Be(caBackupId);
            overview.ActiveManagement?.CertificateId.Should().Be(caBackupId);

            using X509Certificate2 runtimeFtps = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(tempDir, "ftps-cert.der"));
            runtimeFtps.Thumbprint.Should().Be(caBackupCert.Thumbprint);
            mgmtHolder.GetCertificate()!.Thumbprint.Should().Be(caBackupCert.Thumbprint);
            notifier.LatestSnapshot.Generation.Should().BeGreaterThan(2);

            List<string> auditActions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
            auditActions.Should().Contain("CERT_RECONCILE_FALLBACK");

            activeCert.Dispose();
            caBackupCert.Dispose();
            selfBackupCert.Dispose();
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
    /// [UT_RECONCILE_002_RevokedOrPendingActiveCert_NoOtherValidCert_FallsBackToDefaultSelfSigned]
    /// アクティブフラグが残ったまま Revoked 状態や PendingChallenge 状態になっている証明書しかない場合、
    /// 無効フラグを解除しシステム既定自己署名証明書を生成・動的リロードして監査ログを記録することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RECONCILE_002_RevokedOrPendingActiveCert_NoOtherValidCert_FallsBackToDefaultSelfSigned()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-rec2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "virtualftp.db");

        try
        {
            DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            using X509Certificate2 oldMgmtCert = CreateSignedCertPair("revoked.example.com", "CN=Example CA").Cert;
            var mgmtHolder = new ManagementCertificateHolder(X509CertificateLoader.LoadCertificate(oldMgmtCert.RawData));
            var notifier = new RecordingSettingsNotifier();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo, mgmtHolder, notifier);
            var orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(),
                new AcmeChallengeStore(),
                protector,
                runtimeService,
                TimeProvider.System);

            await using var db = new VirtualFtpDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            (X509Certificate2 revCert, string revKeyPem) = CreateSignedCertPair("revoked.example.com", "CN=Example CA");
            Guid revId = Guid.CreateVersion7();
            Guid pendingId = Guid.CreateVersion7();

            db.Certificates.AddRange(
                new CertificateEntity
                {
                    Id = revId,
                    Name = "Stuck Revoked Active",
                    Usage = "Ftps",
                    SourceType = "Acme",
                    Subject = revCert.Subject,
                    Issuer = revCert.Issuer,
                    DomainsJson = "[\"revoked.example.com\"]",
                    CertPem = revCert.ExportCertificatePem(),
                    PrivateKeyEnc = protector.Protect(revKeyPem),
                    NotAfter = now.AddDays(30),
                    Thumbprint = revCert.Thumbprint,
                    Status = "Revoked",
                    IsActive = true,
                    IsActiveForFtps = true,
                    IsActiveForManagement = false,
                },
                new CertificateEntity
                {
                    Id = pendingId,
                    Name = "Stuck Pending Mgmt",
                    Usage = "ManagementHttps",
                    SourceType = "Acme",
                    DomainsJson = "[\"pending.example.com\"]",
                    Status = "PendingChallenge",
                    IsActive = true,
                    IsActiveForFtps = false,
                    IsActiveForManagement = true,
                    NotAfter = now.AddDays(30),
                });
            await db.SaveChangesAsync();
            revCert.Dispose();

            CertificatesOverviewResponse overview = await orchestrator.BuildOverviewWithReconcileAsync(
                db, audit, "superadmin", "127.0.0.1", "overview");

            overview.FallbackTriggered.Should().BeTrue();
            overview.ManagementCertSwitched.Should().BeTrue();
            overview.FallbackFtpsCertificateId.Should().BeNull();
            overview.FallbackFtpsCertificateName.Should().Be(TlsCertificateRuntimeService.DefaultSelfSignedDisplayName);
            overview.FallbackManagementCertificateId.Should().BeNull();
            overview.FallbackManagementCertificateName.Should().Be(TlsCertificateRuntimeService.DefaultSelfSignedDisplayName);

            CertificateEntity savedRev = await db.Certificates.AsNoTracking().FirstAsync(c => c.Id == revId);
            savedRev.IsActive.Should().BeFalse();
            savedRev.IsActiveForFtps.Should().BeFalse();
            savedRev.Status.Should().Be("Revoked");

            CertificateEntity savedPending = await db.Certificates.AsNoTracking().FirstAsync(c => c.Id == pendingId);
            savedPending.IsActive.Should().BeFalse();
            savedPending.IsActiveForManagement.Should().BeFalse();

            using X509Certificate2 runtimeFtps = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(tempDir, "ftps-cert.der"));
            runtimeFtps.Subject.Should().Contain("CN=JinraiFTPD");
            mgmtHolder.GetCertificate()!.Subject.Should().Contain("CN=JinraiFTPD Management");
            mgmtHolder.GetCertificate()!.Thumbprint.Should().NotBe(oldMgmtCert.Thumbprint);
            notifier.LatestSnapshot.Generation.Should().BeGreaterThan(1);

            List<string> auditActions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
            auditActions.Should().Contain("CERT_RECONCILE_FALLBACK");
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
    /// [UT_RECONCILE_003_OrphanedNonDefaultRuntimeCert_WithNoDbActiveRow_FallsBackToDefaultSelfSigned]
    /// DB 上にアクティブ行もトラッキング記録も無いにもかかわらず、ランタイムに外部削除済みの非既定証明書ファイルが残存している場合、
    /// 整合性チェックが孤立証明書を検知してシステム既定自己署名証明書へ自動フォールバックすることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RECONCILE_003_OrphanedNonDefaultRuntimeCert_WithNoDbActiveRow_FallsBackToDefaultSelfSigned()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-rec3-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "virtualftp.db");

        try
        {
            DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);

            (X509Certificate2 orphanCert, string orphanKeyPem) = CreateSignedCertPair("orphan.example.com", "CN=Orphan External CA");
            using (var rsa = RSA.Create())
            {
                rsa.ImportFromPem(orphanKeyPem);
                await File.WriteAllBytesAsync(Path.Combine(tempDir, "ftps-cert.der"), orphanCert.Export(X509ContentType.Cert));
                await File.WriteAllBytesAsync(Path.Combine(tempDir, "ftps-key.der"), rsa.ExportPkcs8PrivateKey());
            }

            byte[] orphanPfx = ExportCertAsPfx(orphanCert, orphanKeyPem);
            await File.WriteAllBytesAsync(Path.Combine(tempDir, "management-https.pfx"), orphanPfx);
            var mgmtHolder = new ManagementCertificateHolder(X509CertificateLoader.LoadPkcs12(orphanPfx, password: null));
            string orphanThumb = orphanCert.Thumbprint;
            orphanCert.Dispose();

            var notifier = new RecordingSettingsNotifier();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo, mgmtHolder, notifier);
            var orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(),
                new AcmeChallengeStore(),
                protector,
                runtimeService,
                TimeProvider.System);

            await using var db = new VirtualFtpDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            CertificateReconcileResult result = await orchestrator.ReconcileActiveCertificatesAsync(
                db, audit, "system:startup", "127.0.0.1", "startup");

            result.FallbackTriggered.Should().BeTrue();
            result.ManagementCertSwitched.Should().BeTrue();
            result.Reasons.Should().Contain(r => r.Contains("OrphanedRuntimeCertificateNotInDb", StringComparison.Ordinal));

            using X509Certificate2 runtimeFtps = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(tempDir, "ftps-cert.der"));
            runtimeFtps.Thumbprint.Should().NotBe(orphanThumb);
            runtimeFtps.Subject.Should().Contain("CN=JinraiFTPD");
            mgmtHolder.GetCertificate()!.Thumbprint.Should().NotBe(orphanThumb);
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
    /// [UT_RECONCILE_004_HealthyActiveCert_DoesNotTriggerFallback]
    /// 正常なアクティブ証明書と整合するランタイムファイルが存在する通常状態ではフォールバックや監査ログ記録が誤発動しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RECONCILE_004_HealthyActiveCert_DoesNotTriggerFallback()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-rec4-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "virtualftp.db");

        try
        {
            DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            var mgmtHolder = new ManagementCertificateHolder();
            var notifier = new RecordingSettingsNotifier();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo, mgmtHolder, notifier);
            var orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(),
                new AcmeChallengeStore(),
                protector,
                runtimeService,
                TimeProvider.System);

            await using var db = new VirtualFtpDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            (X509Certificate2 healthyCert, string healthyKeyPem) = CreateSignedCertPair("healthy.example.com", "CN=Healthy CA");
            var entity = new CertificateEntity
            {
                Id = Guid.CreateVersion7(),
                Name = "Healthy Cert",
                Usage = "Both",
                SourceType = "Manual",
                Subject = healthyCert.Subject,
                Issuer = healthyCert.Issuer,
                DomainsJson = "[\"healthy.example.com\"]",
                CertPem = healthyCert.ExportCertificatePem(),
                PrivateKeyEnc = protector.Protect(healthyKeyPem),
                NotAfter = DateTimeOffset.UtcNow.AddDays(90),
                Thumbprint = healthyCert.Thumbprint,
                Status = "Inactive",
            };
            await orchestrator.SetActiveFlagsExclusiveAsync(db, entity, "Both", healthyKeyPem, CancellationToken.None);
            long generationAfterApply = notifier.LatestSnapshot.Generation;

            CertificateReconcileResult result = await orchestrator.ReconcileActiveCertificatesAsync(
                db, audit, "superadmin", "127.0.0.1", "reconcile");

            result.FallbackTriggered.Should().BeFalse();
            result.ManagementCertSwitched.Should().BeFalse();
            notifier.LatestSnapshot.Generation.Should().Be(generationAfterApply);
            mgmtHolder.GetCertificate()!.Thumbprint.Should().Be(healthyCert.Thumbprint);
            healthyCert.Dispose();

            List<string> auditActions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
            auditActions.Should().NotContain("CERT_RECONCILE_FALLBACK");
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
    /// [UT_RECONCILE_005_DesktopReload_HandlesManagementAndFtpsFallbackNotifications]
    /// Desktop の <see cref="MainWindowViewModel.LoadCertificatesAsync"/>（再読込）実行時、
    /// 管理画面証明書フォールバック時は切断バナーではなく専用再接続案内状態（<c>IsManagementTlsCertSwitched == true</c>）へ遷移し、
    /// FTPS のみフォールバック時はフォールバック先証明書名を通知表示することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RECONCILE_005_DesktopReload_HandlesManagementAndFtpsFallbackNotifications()
    {
        int scenario = 0;
        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/wizard-draft")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    hasDraft = false,
                    currentStep = 1,
                    payload = (object?)null,
                    pendingDnsChallenges = Array.Empty<object>(),
                }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                if (scenario == 0)
                {
                    return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                    {
                        activeFtps = (object?)null,
                        activeManagement = (object?)null,
                        items = Array.Empty<object>(),
                        fallbackTriggered = true,
                        managementCertSwitched = true,
                        fallbackFtpsCertificateName = "システム既定自己署名証明書",
                        fallbackManagementCertificateName = "システム既定自己署名証明書",
                        fallbackMessage = "無効な管理画面証明書を検出し、システム既定自己署名証明書へフォールバックしました。",
                    }));
                }

                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    activeFtps = (object?)null,
                    activeManagement = (object?)null,
                    items = Array.Empty<object>(),
                    fallbackTriggered = true,
                    managementCertSwitched = false,
                    fallbackFtpsCertificateName = "Backup FTPS Cert",
                    fallbackMessage = "無効な FTPS 証明書を検出し、Backup FTPS Cert へフォールバックしました。",
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var api = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(api)
        {
            EnableBackgroundHealthPolling = false,
            CurrentRole = "SuperAdmin",
            IsAuthenticated = true,
            IsServerConnected = true,
            ActiveScreenId = "SCR-041",
            CertReloadFeedbackDuration = TimeSpan.Zero,
        };

        // 1) 管理画面用証明書がフォールバックされたケース -> 再接続案内状態・切断バナー抑止
        await vm.LoadCertificatesAsync();
        vm.IsManagementTlsCertSwitched.Should().BeTrue();
        vm.IsConnectionLost.Should().BeFalse();
        vm.ManagementTlsSwitchMessage.Should().Contain("システム既定自己署名証明書");
        vm.CertStatusFeedback.Should().Contain("システム既定自己署名証明書");

        // 2) FTPS 用証明書のみフォールバックされたケース -> 切断せず FTPS フォールバック先名を通知
        scenario = 1;
        vm.IsManagementTlsCertSwitched = false;
        await vm.LoadCertificatesAsync();
        vm.IsManagementTlsCertSwitched.Should().BeFalse();
        vm.IsConnectionLost.Should().BeFalse();
        vm.CertStatusFeedback.Should().Contain("Backup FTPS Cert");
        vm.CertReloadFeedback.Should().Contain("Backup FTPS Cert");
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

    private static byte[] ExportCertAsPfx(X509Certificate2 cert, string keyPem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(keyPem);
        using X509Certificate2 paired = cert.CopyWithPrivateKey(rsa);
        return paired.Export(X509ContentType.Pfx);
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

