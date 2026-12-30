// ============================================================================
// ファイル名 : CertificateFileAutoReloadTests.cs
// 機能概要   : 手動インポート TLS 証明書のファイル監視による自動更新・安全検証・2 段階間隔・API/RBAC・バックアップ整合を検証するテスト
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [CertificateFileAutoReloadTests] 手動インポート証明書のファイル監視自動更新サービス・HostedService・管理 API・バックアップ互換を検証します。
/// </summary>
public sealed class CertificateFileAutoReloadTests
{
    /// <summary>
    /// [UT_CERT_RELOAD_001_ValidReplacement_ReloadsDbRuntimeAuditAndNotification]
    /// 監視ファイルが新しい有効な証明書＋秘密鍵ペアへ差し替わった際に DB・サムプリント・FTPS/管理ランタイム・監査ログ・通知が更新されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_RELOAD_001_ValidReplacement_ReloadsDbRuntimeAuditAndNotification()
    {
        using var env = await TestEnv.CreateAsync();
        DateTimeOffset now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        env.Clock.Set(now);

        (string cert1Pem, string key1Pem, string thumb1) = CreateSelfSignedPem("reload.example.com", now.AddDays(-1), now.AddDays(30));
        (string cert2Pem, string key2Pem, string thumb2) = CreateSelfSignedPem("reload.example.com", now.AddDays(-1), now.AddDays(90));

        string certFile = Path.Combine(env.TempDir, "fullchain.pem");
        string keyFile = Path.Combine(env.TempDir, "privkey.pem");
        await File.WriteAllTextAsync(certFile, cert2Pem);
        await File.WriteAllTextAsync(keyFile, key2Pem);

        Guid certId = await env.SeedManualCertAsync("Watched Both Cert", "Both", cert1Pem, key1Pem, now.AddDays(30), thumb1, true, certFile, keyFile, isActiveFtps: true, isActiveMgmt: true);

        await using var db = new JinraiFtpdDbContext(env.DbOptions);
        var audit = new AuditLogService(db);

        CertificateFileAutoReloadOutcome outcome = await env.AutoReloadService.CheckAndReloadCertificateAsync(
            certId, db, audit, "system:test", "127.0.0.1", "scheduled");

        outcome.Found.Should().BeTrue();
        outcome.Reloaded.Should().BeTrue();
        outcome.Skipped.Should().BeFalse();
        outcome.ManagementCertSwitched.Should().BeTrue();
        outcome.Certificate!.Thumbprint.Should().Be(thumb2);

        CertificateEntity updated = await db.Certificates.AsNoTracking().SingleAsync(c => c.Id == certId);
        updated.Thumbprint.Should().Be(thumb2);
        updated.LastAutoReloadCheckAt.Should().Be(now);
        updated.LastAutoReloadError.Should().BeNull();

        File.Exists(Path.Combine(env.TempDir, "ftps-cert.der")).Should().BeTrue();
        File.Exists(Path.Combine(env.TempDir, "ftps-key.der")).Should().BeTrue();
        File.Exists(Path.Combine(env.TempDir, "management-https.pfx")).Should().BeTrue();
        env.MgmtHolder.GetCertificate()!.GetCertHashString(HashAlgorithmName.SHA256).Should().Be(thumb2);
        env.Notifier.UpdateCount.Should().BeGreaterThan(0);

        AuditLogEntity auditLog = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "CERT_AUTO_RELOADED");
        auditLog.Result.Should().Be("Success");
        auditLog.TargetResource.Should().Be($"cert:{certId}");
        auditLog.DetailJson.Should().Contain(thumb2).And.NotContain("PRIVATE KEY");

        env.Notifications.Published.Should().ContainSingle(e => e.EventType == NotificationEventType.TlsCertAutoReloaded);
    }

    /// <summary>
    /// [UT_CERT_RELOAD_002_CorruptMissingOversizedOrMismatched_PreservesCurrentCertAndRecordsError]
    /// 書き込み途中の破損 PEM・ファイル未存在・サイズ上限超過・鍵ペア不一致の各ケースで現行証明書が維持されエラー記録されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_RELOAD_002_CorruptMissingOversizedOrMismatched_PreservesCurrentCertAndRecordsError()
    {
        using var env = await TestEnv.CreateAsync();
        DateTimeOffset now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        env.Clock.Set(now);

        (string cert1Pem, string key1Pem, string thumb1) = CreateSelfSignedPem("safe.example.com", now.AddDays(-1), now.AddDays(30));
        (string _, string otherKeyPem, _) = CreateSelfSignedPem("other.example.com", now.AddDays(-1), now.AddDays(90));
        (string certNewPem, _, _) = CreateSelfSignedPem("safe.example.com", now.AddDays(-1), now.AddDays(90));

        string certFile = Path.Combine(env.TempDir, "cert.pem");
        string keyFile = Path.Combine(env.TempDir, "key.pem");

        Guid certId = await env.SeedManualCertAsync("Guarded Cert", "Ftps", cert1Pem, key1Pem, now.AddDays(30), thumb1, true, certFile, keyFile, isActiveFtps: true, isActiveMgmt: false);

        await using var db = new JinraiFtpdDbContext(env.DbOptions);
        var audit = new AuditLogService(db);

        // 1) ファイル未存在
        CertificateFileAutoReloadOutcome missingRes = await env.AutoReloadService.CheckAndReloadCertificateAsync(certId, db, audit, "system:test", "127.0.0.1", "scheduled");
        missingRes.Reloaded.Should().BeFalse();
        missingRes.ErrorMessage.Should().Contain("見つかりません");

        // 2) 書き込み途中の壊れた PEM
        await File.WriteAllTextAsync(certFile, "-----BEGIN CERTIFICATE-----\nTRUNCATED");
        await File.WriteAllTextAsync(keyFile, otherKeyPem);
        CertificateFileAutoReloadOutcome corruptRes = await env.AutoReloadService.CheckAndReloadCertificateAsync(certId, db, audit, "system:test", "127.0.0.1", "scheduled");
        corruptRes.Reloaded.Should().BeFalse();
        corruptRes.ErrorMessage.Should().Contain("現行証明書を維持");

        // 3) 証明書と秘密鍵ペア不一致
        await File.WriteAllTextAsync(certFile, certNewPem);
        await File.WriteAllTextAsync(keyFile, otherKeyPem);
        CertificateFileAutoReloadOutcome mismatchRes = await env.AutoReloadService.CheckAndReloadCertificateAsync(certId, db, audit, "system:test", "127.0.0.1", "scheduled");
        mismatchRes.Reloaded.Should().BeFalse();
        mismatchRes.ErrorMessage.Should().Contain("現行証明書を維持");

        // 4) ファイルサイズ上限超過 (> 256 KB)
        await File.WriteAllTextAsync(certFile, new string('A', (256 * 1024) + 128));
        CertificateFileAutoReloadOutcome oversizedRes = await env.AutoReloadService.CheckAndReloadCertificateAsync(certId, db, audit, "system:test", "127.0.0.1", "scheduled");
        oversizedRes.Reloaded.Should().BeFalse();
        oversizedRes.ErrorMessage.Should().Contain("サイズ上限");

        CertificateEntity unchanged = await db.Certificates.AsNoTracking().SingleAsync(c => c.Id == certId);
        unchanged.Thumbprint.Should().Be(thumb1);
        unchanged.LastAutoReloadError.Should().NotBeNullOrWhiteSpace();
        (await db.AuditLogs.CountAsync(a => a.Action == "CERT_AUTO_RELOADED")).Should().Be(0);
    }

    /// <summary>
    /// [UT_CERT_RELOAD_003_IdenticalOrOlderSkipped_ExpiredReplacedByValidNewer]
    /// サムプリント同一や有効期限が古い証明書はスキップされ、期限切れの現行証明書はより新しい有効な証明書で置換されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_RELOAD_003_IdenticalOrOlderSkipped_ExpiredReplacedByValidNewer()
    {
        using var env = await TestEnv.CreateAsync();
        DateTimeOffset now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        env.Clock.Set(now);

        (string currentPem, string currentKey, string currentThumb) = CreateSelfSignedPem("skip.example.com", now.AddDays(-5), now.AddDays(60));
        (string olderPem, string olderKey, _) = CreateSelfSignedPem("skip.example.com", now.AddDays(-10), now.AddDays(30));

        string certFile = Path.Combine(env.TempDir, "skip-cert.pem");
        string keyFile = Path.Combine(env.TempDir, "skip-key.pem");
        await File.WriteAllTextAsync(certFile, currentPem);
        await File.WriteAllTextAsync(keyFile, currentKey);

        Guid certId = await env.SeedManualCertAsync("Skip Test", "Ftps", currentPem, currentKey, now.AddDays(60), currentThumb, true, certFile, keyFile, isActiveFtps: false, isActiveMgmt: false);

        await using var db = new JinraiFtpdDbContext(env.DbOptions);
        var audit = new AuditLogService(db);

        // 1) 同一サムプリント -> スキップ＆エラーなし
        CertificateFileAutoReloadOutcome sameRes = await env.AutoReloadService.CheckAndReloadCertificateAsync(certId, db, audit, "system:test", "127.0.0.1", "scheduled");
        sameRes.Reloaded.Should().BeFalse();
        sameRes.Skipped.Should().BeTrue();
        sameRes.Certificate!.LastAutoReloadError.Should().BeNull();

        // 2) 別証明書だが有効期限が古い -> スキップ＆エラー記録
        await File.WriteAllTextAsync(certFile, olderPem);
        await File.WriteAllTextAsync(keyFile, olderKey);
        CertificateFileAutoReloadOutcome olderRes = await env.AutoReloadService.CheckAndReloadCertificateAsync(certId, db, audit, "system:test", "127.0.0.1", "scheduled");
        olderRes.Reloaded.Should().BeFalse();
        olderRes.Skipped.Should().BeTrue();
        olderRes.ErrorMessage.Should().Contain("新しくない");

        // 3) 現行が期限切れなら有効な別証明書へ差し替え成功
        (string expiredPem, string expiredKey, string expiredThumb) = CreateSelfSignedPem("expired.example.com", now.AddDays(-30), now.AddDays(-1));
        (string renewedPem, string renewedKey, string renewedThumb) = CreateSelfSignedPem("expired.example.com", now.AddDays(-1), now.AddDays(60));
        string expCertFile = Path.Combine(env.TempDir, "exp-cert.pem");
        string expKeyFile = Path.Combine(env.TempDir, "exp-key.pem");
        await File.WriteAllTextAsync(expCertFile, renewedPem);
        await File.WriteAllTextAsync(expKeyFile, renewedKey);

        Guid expId = await env.SeedManualCertAsync("Expired Cert", "Ftps", expiredPem, expiredKey, now.AddDays(-1), expiredThumb, true, expCertFile, expKeyFile, isActiveFtps: false, isActiveMgmt: false);
        CertificateFileAutoReloadOutcome expRes = await env.AutoReloadService.CheckAndReloadCertificateAsync(expId, db, audit, "system:test", "127.0.0.1", "startup");
        expRes.Reloaded.Should().BeTrue();
        expRes.Certificate!.Thumbprint.Should().Be(renewedThumb);
        expRes.Certificate.Status.Should().NotBe("Expired");
    }

    /// <summary>
    /// [UT_CERT_RELOAD_004_IntervalPolicyAndStartupCheck_Follows24hThreshold]
    /// 残り期限 24 時間超は 6 時間間隔、24 時間以内／期限切れは 10 分間隔で判定され、起動時は直前チェック済みでも即時実行されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_RELOAD_004_IntervalPolicyAndStartupCheck_Follows24hThreshold()
    {
        using var env = await TestEnv.CreateAsync();
        DateTimeOffset now = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        env.Clock.Set(now);

        var opts = new CertificateFileAutoReloadOptions();
        CertificateFileAutoReloadService.GetEffectiveCheckInterval(now.AddHours(25), now, opts).Should().Be(TimeSpan.FromHours(6));
        CertificateFileAutoReloadService.GetEffectiveCheckInterval(now.AddHours(24), now, opts).Should().Be(TimeSpan.FromMinutes(10));
        CertificateFileAutoReloadService.GetEffectiveCheckInterval(now.AddHours(-1), now, opts).Should().Be(TimeSpan.FromMinutes(10));

        var certNormal = new CertificateEntity
        {
            SourceType = "Manual",
            AutoReloadEnabled = true,
            Status = "Active",
            SourceCertFilePath = @"C:\certs\fullchain.pem",
            SourceKeyFilePath = @"C:\certs\privkey.pem",
            NotAfter = now.AddDays(10),
            LastAutoReloadCheckAt = now.AddHours(-5),
        };
        CertificateFileAutoReloadService.IsCheckDue(certNormal, now, opts, isStartupCheck: false).Should().BeFalse();
        CertificateFileAutoReloadService.IsCheckDue(certNormal, now, opts, isStartupCheck: true).Should().BeTrue();
        certNormal.LastAutoReloadCheckAt = now.AddHours(-6);
        CertificateFileAutoReloadService.IsCheckDue(certNormal, now, opts, isStartupCheck: false).Should().BeTrue();

        var certUrgent = new CertificateEntity
        {
            SourceType = "Manual",
            AutoReloadEnabled = true,
            Status = "Active",
            SourceCertFilePath = @"C:\certs\fullchain.pem",
            SourceKeyFilePath = @"C:\certs\privkey.pem",
            NotAfter = now.AddHours(12),
            LastAutoReloadCheckAt = now.AddMinutes(-9),
        };
        CertificateFileAutoReloadService.IsCheckDue(certUrgent, now, opts, isStartupCheck: false).Should().BeFalse();
        certUrgent.LastAutoReloadCheckAt = now.AddMinutes(-10);
        CertificateFileAutoReloadService.IsCheckDue(certUrgent, now, opts, isStartupCheck: false).Should().BeTrue();

        // 起動サイクルは LastAutoReloadCheckAt が直前でも即座にチェックを実行する
        (string c1, string k1, string t1) = CreateSelfSignedPem("startup.example.com", now.AddDays(-1), now.AddDays(20));
        (string c2, string k2, string t2) = CreateSelfSignedPem("startup.example.com", now.AddDays(-1), now.AddDays(80));
        string cPath = Path.Combine(env.TempDir, "startup-c.pem");
        string kPath = Path.Combine(env.TempDir, "startup-k.pem");
        await File.WriteAllTextAsync(cPath, c2);
        await File.WriteAllTextAsync(kPath, k2);
        Guid id = await env.SeedManualCertAsync("Startup Cert", "Ftps", c1, k1, now.AddDays(20), t1, true, cPath, kPath, lastCheckAt: now.AddMinutes(-1));

        await env.AutoReloadService.RunScheduledCheckCycleAsync(isStartupCheck: true);

        await using var db = new JinraiFtpdDbContext(env.DbOptions);
        (await db.Certificates.AsNoTracking().SingleAsync(c => c.Id == id)).Thumbprint.Should().Be(t2);
    }

    /// <summary>
    /// [UT_CERT_RELOAD_005_ManagementApiAndBackupRoundTrip_EnforcesRbacAndPreservesFields]
    /// 管理 API（手動インポート拡張・自動更新設定 PUT・即時確認 POST・SuperAdmin RBAC）および .jfbak バックアップ／クラスタ同期での設定ラウンドトリップを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_RELOAD_005_ManagementApiAndBackupRoundTrip_EnforcesRbacAndPreservesFields()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-cert-api-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Production",
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.7.1", tempDir, DateTimeOffset.UtcNow));
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite($"Data Source={dbPath}"));
            builder.Services.AddJinraiFtpdManagementApi();

            await using WebApplication app = builder.Build();
            await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            try
            {
                string baseUrl = app.Urls.First();
                using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
                ManagementSessionService sessions = app.Services.GetRequiredService<ManagementSessionService>();
                AdminSessionInfo superSession = sessions.CreateSession(Guid.CreateVersion7(), "super", "SuperAdmin");
                AdminSessionInfo opSession = sessions.CreateSession(Guid.CreateVersion7(), "op", "Operator");

                DateTimeOffset now = DateTimeOffset.UtcNow;
                (string c1, string k1, _) = CreateSelfSignedPem("api.example.com", now.AddDays(-1), now.AddDays(30));
                (string c2, string k2, string t2) = CreateSelfSignedPem("api.example.com", now.AddDays(-1), now.AddDays(90));
                string cPath = Path.Combine(tempDir, "api-cert.pem");
                string kPath = Path.Combine(tempDir, "api-key.pem");
                await File.WriteAllTextAsync(cPath, c2);
                await File.WriteAllTextAsync(kPath, k2);

                // 1) POST /api/v1/certificates (ファイル監視有効で手動インポート)
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", superSession.Token);
                using HttpResponseMessage createResp = await http.PostAsync(
                    "/api/v1/certificates",
                    ContentJson(new
                    {
                        name = "API AutoReload Cert",
                        usage = "Ftps",
                        certPem = c1,
                        privateKeyPem = k1,
                        isActive = false,
                        autoReloadEnabled = true,
                        sourceCertFilePath = cPath,
                        sourceKeyFilePath = kPath,
                    }));
                createResp.StatusCode.Should().Be(HttpStatusCode.Created);
                CertificateDetailDto created = JsonSerializer.Deserialize<CertificateDetailDto>(
                    await createResp.Content.ReadAsStringAsync(),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                created.AutoReloadEnabled.Should().BeTrue();
                created.SourceCertFilePath.Should().Be(cPath);
                created.SourceKeyFilePath.Should().Be(kPath);

                // 2) Operator は PUT / POST ともに 403 Forbidden
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opSession.Token);
                (await http.PutAsync($"/api/v1/certificates/{created.Id}/auto-reload", ContentJson(new
                {
                    autoReloadEnabled = false,
                    sourceCertFilePath = (string?)null,
                    sourceKeyFilePath = (string?)null,
                }))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
                (await http.PostAsync($"/api/v1/certificates/{created.Id}/auto-reload/check", ContentJson(new { })))
                    .StatusCode.Should().Be(HttpStatusCode.Forbidden);

                // 3) SuperAdmin による即時確認で自動更新成功
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", superSession.Token);
                using HttpResponseMessage checkResp = await http.PostAsync($"/api/v1/certificates/{created.Id}/auto-reload/check", ContentJson(new { }));
                checkResp.StatusCode.Should().Be(HttpStatusCode.OK);
                CertificateAutoReloadCheckResponse checkBody = JsonSerializer.Deserialize<CertificateAutoReloadCheckResponse>(
                    await checkResp.Content.ReadAsStringAsync(),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                checkBody.Reloaded.Should().BeTrue();
                checkBody.Certificate.Thumbprint.Should().Be(t2);

                // 4) SuperAdmin による設定変更 (無効化)
                using HttpResponseMessage putResp = await http.PutAsync($"/api/v1/certificates/{created.Id}/auto-reload", ContentJson(new
                {
                    autoReloadEnabled = false,
                    sourceCertFilePath = cPath,
                    sourceKeyFilePath = kPath,
                }));
                putResp.StatusCode.Should().Be(HttpStatusCode.OK);
                CertificateDetailDto updated = JsonSerializer.Deserialize<CertificateDetailDto>(
                    await putResp.Content.ReadAsStringAsync(),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                updated.AutoReloadEnabled.Should().BeFalse();

                // 5) バックアップ/リストアとクラスタスナップショットで全監視設定が往復保持されること
                await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
                var backupService = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                var entity = await db.Certificates.SingleAsync(c => c.Id == created.Id);
                entity.AutoReloadEnabled = true;
                await db.SaveChangesAsync();

                const string pass = "BackupPass!12345";
                var exportRes = await backupService.ExportAsync(
                    new BackupExportRequest("custom", [BackupCategoryIds.TlsCertificates], pass, pass),
                    "super",
                    "127.0.0.1");
                exportRes.IsSuccess.Should().BeTrue();

                await db.Certificates.ExecuteDeleteAsync();
                var restoreRes = await backupService.RestoreAsync(
                    new BackupRestoreRequest(exportRes.Value!.ContentUtf8, pass, "custom", [BackupCategoryIds.TlsCertificates]),
                    "super",
                    "127.0.0.1");
                restoreRes.IsSuccess.Should().BeTrue();

                CertificateEntity restored = await db.Certificates.AsNoTracking().SingleAsync(c => c.Id == created.Id);
                restored.AutoReloadEnabled.Should().BeTrue();
                restored.SourceCertFilePath.Should().Be(cPath);
                restored.SourceKeyFilePath.Should().Be(kPath);
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
            catch
            {
                // Ignore temp cleanup locks
            }
        }
    }

    /// <summary>
    /// [UT_CERT_RELOAD_006_ClusterSnapshotSync_PreservesAutoReloadFields]
    /// クラスタ同期スナップショット（Primary → Replica）の往復および旧形式 JSON 互換でファイル監視自動更新の 5 フィールドが正しく保持・既定値補完されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_RELOAD_006_ClusterSnapshotSync_PreservesAutoReloadFields()
    {
        using var primary = await TestEnv.CreateAsync();
        using var replica = await TestEnv.CreateAsync();
        DateTimeOffset now = new(2026, 12, 29, 15, 0, 0, TimeSpan.Zero);
        DateTimeOffset lastCheck = now.AddMinutes(-30);
        primary.Clock.Set(now);
        replica.Clock.Set(now);

        (string certPem, string keyPem, string thumb) = CreateSelfSignedPem("cluster.example.com", now.AddDays(-1), now.AddDays(60));
        const string uncCertPath = @"\\fileserver\certs\fullchain.pem";
        const string uncKeyPath = @"\\fileserver\certs\privkey.pem";
        const string lastError = "一時エラー: 共有フォルダへ接続できませんでした";

        Guid certId = await primary.SeedManualCertAsync(
            "Cluster Watched Cert",
            "Both",
            certPem,
            keyPem,
            now.AddDays(60),
            thumb,
            autoReloadEnabled: true,
            certPath: uncCertPath,
            keyPath: uncKeyPath,
            lastCheckAt: lastCheck);

        await using (var pDb = new JinraiFtpdDbContext(primary.DbOptions))
        {
            CertificateEntity pEntity = await pDb.Certificates.SingleAsync(c => c.Id == certId);
            pEntity.LastAutoReloadError = lastError;
            await pDb.SaveChangesAsync();

            var pBackup = new BackupRestoreService(
                pDb,
                primary.Protector,
                new AuditLogService(pDb),
                new ManagementAccessControlService(),
                new AccountLockoutPolicyService(),
                new ManagementSessionService(primary.Clock),
                primary.Clock);

            var scope = new ClusterSyncScope(
                SyncServerSettings: false,
                SyncUsersAndGroups: false,
                SyncVfsAndAcl: false,
                SyncCertificatesAndHostKeys: true,
                SyncIpBlocks: false,
                SyncShareLinks: false);

            BackupRestoreService.ClusterSnapshotDocument exported = await pBackup.ExportClusterSnapshotAsync(scope);
            string json = JsonSerializer.Serialize(exported);
            BackupRestoreService.ClusterSnapshotDocument deserialized =
                JsonSerializer.Deserialize<BackupRestoreService.ClusterSnapshotDocument>(json)!;

            await using var rDb = new JinraiFtpdDbContext(replica.DbOptions);
            var rBackup = new BackupRestoreService(
                rDb,
                replica.Protector,
                new AuditLogService(rDb),
                new ManagementAccessControlService(),
                new AccountLockoutPolicyService(),
                new ManagementSessionService(replica.Clock),
                replica.Clock);

            await rBackup.ApplyClusterSnapshotAsync(deserialized, scope, "cluster:test", "127.0.0.1");

            CertificateEntity synced = await rDb.Certificates.AsNoTracking().SingleAsync(c => c.Id == certId);
            synced.AutoReloadEnabled.Should().BeTrue();
            synced.SourceCertFilePath.Should().Be(uncCertPath);
            synced.SourceKeyFilePath.Should().Be(uncKeyPath);
            synced.LastAutoReloadCheckAt.Should().Be(lastCheck);
            synced.LastAutoReloadError.Should().Be(lastError);

            // 旧形式互換：自動更新 5 フィールドが欠落した JSON でも既定値（false / null）で安全に復元されること
            var rootObj = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
            var tlsObj = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(rootObj["TlsCertificates"].GetRawText())!;
            var certsArr = JsonSerializer.Deserialize<List<Dictionary<string, JsonElement>>>(tlsObj["Certificates"].GetRawText())!;
            certsArr[0].Remove("AutoReloadEnabled");
            certsArr[0].Remove("SourceCertFilePath");
            certsArr[0].Remove("SourceKeyFilePath");
            certsArr[0].Remove("LastAutoReloadCheckAt");
            certsArr[0].Remove("LastAutoReloadError");
            tlsObj["Certificates"] = JsonSerializer.SerializeToElement(certsArr);
            rootObj["TlsCertificates"] = JsonSerializer.SerializeToElement(tlsObj);
            string legacyJson = JsonSerializer.Serialize(rootObj);

            BackupRestoreService.ClusterSnapshotDocument legacySnapshot =
                JsonSerializer.Deserialize<BackupRestoreService.ClusterSnapshotDocument>(legacyJson)!;
            await rBackup.ApplyClusterSnapshotAsync(legacySnapshot, scope, "cluster:test", "127.0.0.1");

            CertificateEntity legacySynced = await rDb.Certificates.AsNoTracking().SingleAsync(c => c.Id == certId);
            legacySynced.AutoReloadEnabled.Should().BeFalse();
            legacySynced.SourceCertFilePath.Should().BeNull();
            legacySynced.SourceKeyFilePath.Should().BeNull();
            legacySynced.LastAutoReloadCheckAt.Should().BeNull();
            legacySynced.LastAutoReloadError.Should().BeNull();
        }
    }

    /// <summary>
    /// [UT_CERT_RELOAD_009_SameLeafThumbprintWithExpandedChain_UpdatesDbAndRuntime]
    /// リーフ証明書の SHA-256 サムプリントが同一でも、監視ファイル側の証明書チェーンが 1 枚から 2 枚へ拡張された場合に
    /// スキップされず DB と FTPS ランタイムのフルチェーン PEM が更新されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_RELOAD_009_SameLeafThumbprintWithExpandedChain_UpdatesDbAndRuntime()
    {
        using var env = await TestEnv.CreateAsync();
        DateTimeOffset now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        env.Clock.Set(now);

        using var rootKey = RSA.Create(2048);
        var rootReq = new CertificateRequest("CN=Reload Root CA", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using X509Certificate2 rootCert = rootReq.CreateSelfSigned(now.AddDays(-60), now.AddYears(10));

        using var interKey = RSA.Create(2048);
        var interReq = new CertificateRequest("CN=Reload Intermediate CA", interKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        interReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        byte[] interRaw = interReq.Create(rootCert, now.AddDays(-30), now.AddYears(5), [10, 20, 30, 40]).RawData;
        using X509Certificate2 interWithKey = X509CertificateLoader.LoadCertificate(interRaw).CopyWithPrivateKey(interKey);
        using X509Certificate2 interPub = X509CertificateLoader.LoadCertificate(interRaw);

        using var leafKey = RSA.Create(2048);
        var leafReq = new CertificateRequest("CN=chain-reload.example.com", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("chain-reload.example.com");
        leafReq.CertificateExtensions.Add(san.Build());
        using X509Certificate2 leaf = leafReq.Create(interWithKey, now.AddDays(-1), now.AddDays(60), [50, 60, 70, 80]);

        string leafPem = leaf.ExportCertificatePem();
        string fullChainPem = $"{leafPem.TrimEnd()}\n{interPub.ExportCertificatePem().TrimEnd()}\n";
        string keyPem = leafKey.ExportPkcs8PrivateKeyPem();
        string thumb = leaf.GetCertHashString(HashAlgorithmName.SHA256);

        string certFile = Path.Combine(env.TempDir, "fullchain-expand.pem");
        string keyFile = Path.Combine(env.TempDir, "privkey-expand.pem");
        await File.WriteAllTextAsync(certFile, fullChainPem);
        await File.WriteAllTextAsync(keyFile, keyPem);

        Guid certId = await env.SeedManualCertAsync("Expand Chain Cert", "Ftps", leafPem, keyPem, now.AddDays(60), thumb, true, certFile, keyFile, isActiveFtps: true, isActiveMgmt: false);

        await using var db = new JinraiFtpdDbContext(env.DbOptions);
        var audit = new AuditLogService(db);

        CertificateFileAutoReloadOutcome outcome = await env.AutoReloadService.CheckAndReloadCertificateAsync(
            certId, db, audit, "superadmin", "127.0.0.1", "manual");

        outcome.Reloaded.Should().BeTrue("リーフサムプリントが同一でもチェーン枚数増加時は更新されること");
        outcome.Skipped.Should().BeFalse();

        CertificateEntity updated = await db.Certificates.AsNoTracking().SingleAsync(c => c.Id == certId);
        var dbChain = new X509Certificate2Collection();
        dbChain.ImportFromPem(updated.CertPem);
        dbChain.Count.Should().Be(2);
        foreach (X509Certificate2 c in dbChain) c.Dispose();

        string runtimeChainPath = Path.Combine(env.TempDir, "ftps-cert-chain.pem");
        File.Exists(runtimeChainPath).Should().BeTrue();
        var runtimeChain = new X509Certificate2Collection();
        runtimeChain.ImportFromPem(await File.ReadAllTextAsync(runtimeChainPath, Encoding.UTF8));
        runtimeChain.Count.Should().Be(2);
        foreach (X509Certificate2 c in runtimeChain) c.Dispose();
    }

    private static StringContent ContentJson(object body) =>
        new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static (string CertPem, string KeyPem, string Sha256Thumbprint) CreateSelfSignedPem(
        string commonName,
        DateTimeOffset notBeforeUtc,
        DateTimeOffset notAfterUtc)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={commonName}", ecdsa, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(commonName);
        req.CertificateExtensions.Add(san.Build());
        using X509Certificate2 cert = req.CreateSelfSigned(notBeforeUtc, notAfterUtc);
        return (cert.ExportCertificatePem(), ecdsa.ExportPkcs8PrivateKeyPem(), cert.GetCertHashString(HashAlgorithmName.SHA256));
    }

    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public void Set(DateTimeOffset value) => _now = value;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class RecordingSettingsNotifier : IServerSettingsRuntimeNotifier
    {
        public int UpdateCount { get; private set; }
        private ServerSettingsRuntimeSnapshot _current = ServerSettingsRuntimeSnapshot.CreateDefault(1);
        public ServerSettingsRuntimeSnapshot? GetCurrentSnapshot() => _current;
        public Task NotifySettingsUpdatedAsync(ServerSettingsRuntimeSnapshot snapshot, CancellationToken ct = default)
        {
            _current = snapshot;
            UpdateCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class CapturingNotificationService : INotificationService
    {
        public List<NotificationEvent> Published { get; } = [];
        private NotificationRuntimeConfiguration _cfg = new(ServerName: "TestSrv");
        public void UpdateConfiguration(NotificationRuntimeConfiguration config) => _cfg = config;
        public NotificationRuntimeConfiguration GetConfiguration() => _cfg;
        public void Publish(NotificationEvent notification) => Published.Add(notification);
        public Task PublishAndWaitBestEffortAsync(NotificationEvent notification, TimeSpan maxWait, CancellationToken ct = default)
        {
            Published.Add(notification);
            return Task.CompletedTask;
        }
        public Task<NotificationDispatchResult> SendTestWebhookAsync(NotificationWebhookTestSettings settings, string serverName, CancellationToken ct = default) =>
            Task.FromResult(new NotificationDispatchResult(true, "ok"));
        public Task<NotificationDispatchResult> SendTestEmailAsync(NotificationEmailTestSettings settings, string serverName, CancellationToken ct = default) =>
            Task.FromResult(new NotificationDispatchResult(true, "ok"));
    }

    private sealed class TestEnv : IDisposable
    {
        public string TempDir { get; }
        public DbContextOptions<JinraiFtpdDbContext> DbOptions { get; }
        public MutableTimeProvider Clock { get; }
        public ManagementCertificateHolder MgmtHolder { get; }
        public RecordingSettingsNotifier Notifier { get; }
        public CapturingNotificationService Notifications { get; }
        public CertificateSecretProtector Protector { get; }
        public CertificateFileAutoReloadService AutoReloadService { get; }
        private readonly ServiceProvider _sp;

        private TestEnv(string tempDir, DbContextOptions<JinraiFtpdDbContext> dbOptions, MutableTimeProvider clock)
        {
            TempDir = tempDir;
            DbOptions = dbOptions;
            Clock = clock;

            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "1.7.1", tempDir, clock.GetUtcNow());
            Protector = new CertificateSecretProtector(runtimeInfo);
            MgmtHolder = new ManagementCertificateHolder();
            Notifier = new RecordingSettingsNotifier();
            Notifications = new CapturingNotificationService();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo, MgmtHolder, Notifier);

            var services = new ServiceCollection();
            services.AddScoped(_ => new JinraiFtpdDbContext(dbOptions));
            services.AddScoped<JinraiFTPD.Application.Auditing.IAuditLogService, AuditLogService>();
            _sp = services.BuildServiceProvider();

            AutoReloadService = new CertificateFileAutoReloadService(
                _sp.GetRequiredService<IServiceScopeFactory>(),
                Protector,
                runtimeService,
                clock,
                NullLogger<CertificateFileAutoReloadService>.Instance,
                new CertificateFileAutoReloadOptions(),
                telemetry: null,
                notificationService: Notifications);
        }

        public static async Task<TestEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-cert-reload-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            await using (var db = new JinraiFtpdDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }
            return new TestEnv(tempDir, options, new MutableTimeProvider(DateTimeOffset.UtcNow));
        }

        public async Task<Guid> SeedManualCertAsync(
            string name,
            string usage,
            string certPem,
            string keyPem,
            DateTimeOffset notAfter,
            string thumbprint,
            bool autoReloadEnabled,
            string certPath,
            string keyPath,
            bool isActiveFtps = false,
            bool isActiveMgmt = false,
            DateTimeOffset? lastCheckAt = null)
        {
            await using var db = new JinraiFtpdDbContext(DbOptions);
            var entity = new CertificateEntity
            {
                Id = Guid.CreateVersion7(),
                Name = name,
                Usage = usage,
                SourceType = "Manual",
                CertPem = certPem,
                PrivateKeyEnc = Protector.Protect(keyPem),
                NotBeforeUtc = notAfter.AddDays(-31),
                NotAfter = notAfter,
                Subject = $"CN={name}",
                Issuer = $"CN={name}",
                Thumbprint = thumbprint,
                DomainsJson = "[\"example.com\"]",
                IsActive = isActiveFtps || isActiveMgmt,
                IsActiveForFtps = isActiveFtps,
                IsActiveForManagement = isActiveMgmt,
                Status = (isActiveFtps || isActiveMgmt) ? "Active" : "Inactive",
                AutoReloadEnabled = autoReloadEnabled,
                SourceCertFilePath = certPath,
                SourceKeyFilePath = keyPath,
                LastAutoReloadCheckAt = lastCheckAt,
                CreatedAtUtc = Clock.GetUtcNow(),
                UpdatedAtUtc = Clock.GetUtcNow(),
            };
            db.Certificates.Add(entity);
            await db.SaveChangesAsync();
            return entity.Id;
        }

        public void Dispose()
        {
            _sp.Dispose();
            try
            {
                if (Directory.Exists(TempDir))
                {
                    Directory.Delete(TempDir, recursive: true);
                }
            }
            catch
            {
                // Ignore temp cleanup locks
            }
        }
    }
}
