// ============================================================================
// ファイル名 : PasswordSprayAndEnumerationTests.cs
// 機能概要   : ユーザー名総当たり(パスワードスプレー)検知・自動ブロック・分散攻撃アラート・非同期遅延・アカウント列挙対策・設定/バックアップ/クラスタ同期の単体・結合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [PasswordSprayAndEnumerationTests] パスワードスプレー対策・非同期バックオフ・アカウント列挙防御・設定整合を検証します。
/// </summary>
public sealed class PasswordSprayAndEnumerationTests
{
    /// <summary>
    /// [UT_SPRAY_001_SameIpDistinctUsersTriggersAutoBlockAndAuditLog]
    /// 同一 IP から異なる 5 ユーザー (存在しないユーザー含む) で 1 回ずつ失敗した場合、
    /// 単一失敗回数上限に達していなくても自動 IP ブロックが発動し監査ログ・通知が記録されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SPRAY_001_SameIpDistinctUsersTriggersAutoBlockAndAuditLog()
    {
        await using SprayTestEnv env = await SprayTestEnv.CreateAsync();
        env.IpBlockService.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 20,
            WindowMinutes: 10,
            BlockDurationMinutes: 30,
            MonitorFtpLogin: true,
            MonitorManagementLogin: true,
            WhitelistEntries: ["127.0.0.1", "::1"],
            PasswordSprayProtectionEnabled: true,
            PasswordSprayUniqueUsersThreshold: 5,
            PasswordSprayWindowMinutes: 10,
            PasswordSprayDistributedThreshold: 50));

        const string attackerIp = "198.51.100.42";
        string[] users = ["ghost1", "ghost2", "ghost3", "ghost4"];
        foreach (string user in users)
        {
            (await env.IpBlockService.RecordLoginFailureAsync(attackerIp, IpBlockLoginSource.Ftp, user))
                .IsBlocked.Should().BeFalse();
        }

        IpBlockCheckResult blocked = await env.IpBlockService.RecordLoginFailureAsync(attackerIp, IpBlockLoginSource.Ftp, "ghost5");
        blocked.IsBlocked.Should().BeTrue();
        blocked.Entry.Should().NotBeNull();
        blocked.Entry!.BlockType.Should().Be(IpBlockTypes.Auto);
        blocked.Entry.FailureCount.Should().Be(5);
        blocked.Entry.Reason.Should().Contain("パスワードスプレー検知");

        await using (AsyncServiceScope scope = env.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            AuditLogEntity? audit = await db.AuditLogs.FirstOrDefaultAsync(a => a.Action == "PASSWORD_SPRAY_IP_BLOCKED");
            audit.Should().NotBeNull();
            audit!.SourceIp.Should().Be(attackerIp);
        }

        env.Notifications.PublishedEvents.Should().Contain(e =>
            e.EventType == NotificationEventType.LoginBruteForceDetected
            && e.Title.Contains("パスワードスプレー"));
    }

    /// <summary>
    /// [UT_SPRAY_002_SameUsernameRepeatedDoesNotDoubleCount]
    /// 大文字・小文字や前後空白が異なる同一ユーザー名での連続失敗は異ユーザー数として二重カウントされないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SPRAY_002_SameUsernameRepeatedDoesNotDoubleCount()
    {
        await using SprayTestEnv env = await SprayTestEnv.CreateAsync();
        env.IpBlockService.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 20,
            WindowMinutes: 10,
            BlockDurationMinutes: 30,
            PasswordSprayProtectionEnabled: true,
            PasswordSprayUniqueUsersThreshold: 3,
            PasswordSprayWindowMinutes: 10,
            PasswordSprayDistributedThreshold: 50));

        const string attackerIp = "198.51.100.77";
        foreach (string variant in new[] { "Alice", "alice", " ALICE ", "aLiCe" })
        {
            (await env.IpBlockService.RecordLoginFailureAsync(attackerIp, IpBlockLoginSource.Ftp, variant))
                .IsBlocked.Should().BeFalse();
        }

        (await env.IpBlockService.RecordLoginFailureAsync(attackerIp, IpBlockLoginSource.Ftp, "bob"))
            .IsBlocked.Should().BeFalse();
        (await env.IpBlockService.RecordLoginFailureAsync(attackerIp, IpBlockLoginSource.Ftp, "carol"))
            .IsBlocked.Should().BeTrue();
    }

    /// <summary>
    /// [UT_SPRAY_003_DistributedSprayTriggersAlertWithCooldown]
    /// 複数 IP にまたがる分散攻撃しきい値超過時に監査ログと Critical 通知が発報され、
    /// クールダウン中は重複発報せず、経過後は再発報されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SPRAY_003_DistributedSprayTriggersAlertWithCooldown()
    {
        await using SprayTestEnv env = await SprayTestEnv.CreateAsync();
        env.IpBlockService.DistributedAlertCooldownOverride = TimeSpan.FromMinutes(10);
        env.IpBlockService.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 20,
            WindowMinutes: 10,
            BlockDurationMinutes: 30,
            PasswordSprayProtectionEnabled: true,
            PasswordSprayUniqueUsersThreshold: 5,
            PasswordSprayWindowMinutes: 10,
            PasswordSprayDistributedThreshold: 20));

        // 5 IPs * 4 distinct users = 20 distinct users (どの単一 IP も 5 には達しない)
        for (int ipIdx = 1; ipIdx <= 5; ipIdx++)
        {
            string ip = $"203.0.113.{ipIdx}";
            for (int u = 1; u <= 4; u++)
            {
                string user = $"dist_u_{ipIdx}_{u}";
                IpBlockCheckResult res = await env.IpBlockService.RecordLoginFailureAsync(ip, IpBlockLoginSource.Ftp, user);
                res.IsBlocked.Should().BeFalse();
            }
        }

        env.Notifications.PublishedEvents
            .Count(e => e.CooldownKey == "PasswordSpray:Distributed" && e.Severity == NotificationSeverity.Critical)
            .Should().Be(1);

        // クールダウン中の追加失敗は重複通知されないこと
        env.Clock.Advance(TimeSpan.FromMinutes(2));
        await env.IpBlockService.RecordLoginFailureAsync("203.0.113.9", IpBlockLoginSource.Ftp, "dist_u_extra_1");
        env.Notifications.PublishedEvents
            .Count(e => e.CooldownKey == "PasswordSpray:Distributed")
            .Should().Be(1);

        // クールダウン経過後は再発報されること (ただし監視ウィンドウ 10 分を超えた分は消えるため新しい時刻内で到達させる)
        env.IpBlockService.DistributedAlertCooldownOverride = TimeSpan.FromMinutes(2);
        env.Clock.Advance(TimeSpan.FromMinutes(1));
        await env.IpBlockService.RecordLoginFailureAsync("203.0.113.10", IpBlockLoginSource.Ftp, "dist_u_extra_2");
        env.Notifications.PublishedEvents
            .Count(e => e.CooldownKey == "PasswordSpray:Distributed")
            .Should().Be(2);

        await using AsyncServiceScope scope = env.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        (await db.AuditLogs.CountAsync(a => a.Action == "DISTRIBUTED_PASSWORD_SPRAY_DETECTED")).Should().Be(2);
    }

    /// <summary>
    /// [UT_SPRAY_004_FailureBackoffProgressiveDelayAndCancellation]
    /// 失敗回数に応じた段階的バックオフ遅延 (250ms -> 500ms -> 1000ms -> 2000ms) および CancellationToken 伝播を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SPRAY_004_FailureBackoffProgressiveDelayAndCancellation()
    {
        IpBlockService.ComputeFailureBackoffDelay(0, 2000).Should().Be(TimeSpan.Zero);
        IpBlockService.ComputeFailureBackoffDelay(1, 2000).Should().Be(TimeSpan.FromMilliseconds(250));
        IpBlockService.ComputeFailureBackoffDelay(2, 2000).Should().Be(TimeSpan.FromMilliseconds(500));
        IpBlockService.ComputeFailureBackoffDelay(3, 2000).Should().Be(TimeSpan.FromMilliseconds(1000));
        IpBlockService.ComputeFailureBackoffDelay(4, 2000).Should().Be(TimeSpan.FromMilliseconds(2000));
        IpBlockService.ComputeFailureBackoffDelay(5, 800).Should().Be(TimeSpan.FromMilliseconds(800));

        await using SprayTestEnv env = await SprayTestEnv.CreateAsync();
        env.IpBlockService.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 10,
            PasswordSprayProtectionEnabled: true,
            PasswordSprayUniqueUsersThreshold: 10));

        var recordedDelays = new List<TimeSpan>();
        env.IpBlockService.MaxFailureBackoffMs = 2000;
        env.IpBlockService.DelayAsyncOverride = (delay, _) =>
        {
            recordedDelays.Add(delay);
            return Task.CompletedTask;
        };

        for (int i = 0; i < 4; i++)
        {
            await env.IpBlockService.RecordLoginFailureAsync("198.51.100.200", IpBlockLoginSource.Ftp, "user1");
        }

        recordedDelays.Should().Equal(
            TimeSpan.FromMilliseconds(250),
            TimeSpan.FromMilliseconds(500),
            TimeSpan.FromMilliseconds(1000),
            TimeSpan.FromMilliseconds(2000));

        // 実際の Task.Delay で CancellationToken が伝播すること
        env.IpBlockService.DelayAsyncOverride = null;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Func<Task> act = () => env.IpBlockService.RecordLoginFailureAsync("198.51.100.201", IpBlockLoginSource.Ftp, "user1", cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    /// <summary>
    /// [UT_SPRAY_005_AccountEnumerationDummyVerifyAndUnifiedResponse]
    /// FTP/FTPS 認証および管理画面ログインの双方で、存在しないユーザー名に対してダミー検証が実行され、
    /// パスワード不一致・期限切れ・ロック時と同一のエラーメッセージが返されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SPRAY_005_AccountEnumerationDummyVerifyAndUnifiedResponse()
    {
        await using SprayTestEnv env = await SprayTestEnv.CreateAsync();
        env.IpBlockService.MaxFailureBackoffMs = 0;

        await using (AsyncServiceScope scope = env.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            db.FtpUsers.AddRange(
                new FtpUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "realuser",
                    PasswordHash = env.Hasher.HashPassword("StrongPass!123"),
                    IsEnabled = true,
                },
                new FtpUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "expireduser",
                    PasswordHash = env.Hasher.HashPassword("StrongPass!123"),
                    IsEnabled = true,
                    ExpiresAt = env.Clock.GetUtcNow().AddDays(-1),
                });
            db.AdminUsers.Add(new AdminUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "realadmin",
                PasswordHash = env.Hasher.HashPassword("AdminPass!12345"),
                Role = "SuperAdmin",
            });
            await db.SaveChangesAsync();
        }

        // 1) FTP/FTPS 認証 (DbUserAuthenticator)
        var ftpAuth = new DbUserAuthenticator(
            env.Services.GetRequiredService<IServiceScopeFactory>(),
            env.Hasher,
            timeProvider: env.Clock,
            notificationService: env.Notifications,
            ipBlockService: env.IpBlockService);

        int beforeDummy = env.Hasher.DummyVerifyInvocationCount;
        VfsResult<AuthenticatedUser> rNonExistent = await ftpAuth.AuthenticateAsync("nonexistent_ftp", "Wrong!1", "198.51.100.50");
        env.Hasher.DummyVerifyInvocationCount.Should().Be(beforeDummy + 1);

        VfsResult<AuthenticatedUser> rWrongPass = await ftpAuth.AuthenticateAsync("realuser", "Wrong!1", "198.51.100.51");
        VfsResult<AuthenticatedUser> rExpired = await ftpAuth.AuthenticateAsync("expireduser", "StrongPass!123", "198.51.100.52");
        env.Hasher.DummyVerifyInvocationCount.Should().Be(beforeDummy + 2);

        rNonExistent.ErrorCode.Should().Be(ErrorCode.AuthInvalidCredentials);
        rWrongPass.ErrorCode.Should().Be(ErrorCode.AuthInvalidCredentials);
        rExpired.ErrorCode.Should().Be(ErrorCode.AuthInvalidCredentials);
        rNonExistent.DebugMessage.Should().Be(rWrongPass.DebugMessage);
        rExpired.DebugMessage.Should().Be(rWrongPass.DebugMessage);

        // 2) 管理画面ログイン (/api/v1/auth/login)
        await using WebApplication app = await env.StartTestApiAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        int beforeAdminDummy = env.Hasher.DummyVerifyInvocationCount;
        HttpResponseMessage respMissing = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = "missing_admin", password = "WrongPassword!1" });
        env.Hasher.DummyVerifyInvocationCount.Should().Be(beforeAdminDummy + 1);

        HttpResponseMessage respWrong = await client.PostAsJsonAsync("/api/v1/auth/login", new { username = "realadmin", password = "WrongPassword!1" });

        respMissing.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        respWrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        string bodyMissing = await respMissing.Content.ReadAsStringAsync();
        string bodyWrong = await respWrong.Content.ReadAsStringAsync();
        bodyMissing.Should().Be(bodyWrong);
        await app.StopAsync();
    }

    /// <summary>
    /// [UT_SPRAY_006_SettingsApiBackupRestoreAndClusterSyncRoundTrip]
    /// パスワードスプレー 4 設定項目が設定 API・.jfbak バックアップ/リストア・クラスタスナップショット同期で
    /// 往復保持され、<see cref="IIpBlockService.GetPolicy"/> へ即時反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SPRAY_006_SettingsApiBackupRestoreAndClusterSyncRoundTrip()
    {
        await using SprayTestEnv env = await SprayTestEnv.CreateAsync();
        await using WebApplication app = await env.StartTestApiAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        string token = env.IssueSuperAdminToken(app.Services);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1) 設定 API PUT -> GET & IpBlockService 即時反映
        var updatePayload = new
        {
            ftpPort = 21,
            implicitFtpsPort = 990,
            managementHttpsPort = 8443,
            pasvPortMin = 50000,
            pasvPortMax = 50100,
            allowPlaintextFtp = false,
            requireProtP = true,
            maxConnections = 100,
            maxConnectionsPerIp = 10,
            passwordSprayProtectionEnabled = false,
            passwordSprayUniqueUsersThreshold = 7,
            passwordSprayWindowMinutes = 15,
            passwordSprayDistributedThreshold = 35,
        };

        HttpResponseMessage putResp = await client.PutAsJsonAsync("/api/v1/settings", updatePayload);
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);

        ServerSettingsDto? getDto = await client.GetFromJsonAsync<ServerSettingsDto>("/api/v1/settings");
        getDto.Should().NotBeNull();
        getDto!.PasswordSprayProtectionEnabled.Should().BeFalse();
        getDto.PasswordSprayUniqueUsersThreshold.Should().Be(7);
        getDto.PasswordSprayWindowMinutes.Should().Be(15);
        getDto.PasswordSprayDistributedThreshold.Should().Be(35);

        IpBlockPolicyConfiguration livePolicy = env.IpBlockService.GetPolicy();
        livePolicy.PasswordSprayProtectionEnabled.Should().BeFalse();
        livePolicy.PasswordSprayUniqueUsersThreshold.Should().Be(7);
        livePolicy.PasswordSprayWindowMinutes.Should().Be(15);
        livePolicy.PasswordSprayDistributedThreshold.Should().Be(35);

        // 2) .jfbak バックアップ -> 変更 -> リストア
        BackupExportArtifact exportArtifact;
        await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
        {
            var backupSvc = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
            AdminOperationResult<BackupExportArtifact> expRes = await backupSvc.ExportAsync(
                new BackupExportRequest("custom", ["serverSettings"], "ValidBackupPassphrase!2026", "ValidBackupPassphrase!2026"),
                "superadmin",
                "127.0.0.1");
            expRes.StatusCode.Should().Be(200);
            exportArtifact = expRes.Value!;
        }

        // 設定を別値へ変更してからリストア
        HttpResponseMessage putReset = await client.PutAsJsonAsync("/api/v1/settings", new
        {
            ftpPort = 21,
            implicitFtpsPort = 990,
            managementHttpsPort = 8443,
            pasvPortMin = 50000,
            pasvPortMax = 50100,
            allowPlaintextFtp = false,
            requireProtP = true,
            maxConnections = 100,
            maxConnectionsPerIp = 10,
            passwordSprayProtectionEnabled = true,
            passwordSprayUniqueUsersThreshold = 9,
            passwordSprayWindowMinutes = 30,
            passwordSprayDistributedThreshold = 50,
        });
        putReset.StatusCode.Should().Be(HttpStatusCode.OK);

        BackupRestoreService.ClusterSnapshotDocument snapshot;
        await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
        {
            var backupSvc = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
            AdminOperationResult<BackupRestoreResponse> restoreRes = await backupSvc.RestoreAsync(
                new BackupRestoreRequest(exportArtifact.ContentUtf8, "ValidBackupPassphrase!2026", "custom", ["serverSettings"]),
                "superadmin",
                "127.0.0.1");
            restoreRes.StatusCode.Should().Be(200);

            IpBlockPolicyConfiguration restoredPolicy = env.IpBlockService.GetPolicy();
            restoredPolicy.PasswordSprayProtectionEnabled.Should().BeFalse();
            restoredPolicy.PasswordSprayUniqueUsersThreshold.Should().Be(7);
            restoredPolicy.PasswordSprayWindowMinutes.Should().Be(15);
            restoredPolicy.PasswordSprayDistributedThreshold.Should().Be(35);

            // 3) クラスタスナップショット export -> apply で反映されること
            snapshot = await backupSvc.ExportClusterSnapshotAsync(
                new ClusterSyncScope(
                    SyncServerSettings: true,
                    SyncUsersAndGroups: false,
                    SyncShareLinks: false,
                    SyncVfsAndAcl: false,
                    SyncCertificatesAndHostKeys: false,
                    SyncIpBlocks: false));
        }

        snapshot.ServerSettings.Should().NotBeNull();
        snapshot.ServerSettings!.ValueJson.Should().Contain("PasswordSprayUniqueUsersThreshold").And.Contain("7");

        await using SprayTestEnv replicaEnv = await SprayTestEnv.CreateAsync();
        await using WebApplication replicaApp = await replicaEnv.StartTestApiAsync();
        await using (AsyncServiceScope replicaScope = replicaApp.Services.CreateAsyncScope())
        {
            var replicaBackup = replicaScope.ServiceProvider.GetRequiredService<BackupRestoreService>();
            await replicaBackup.ApplyClusterSnapshotAsync(
                snapshot,
                new ClusterSyncScope(
                    SyncServerSettings: true,
                    SyncUsersAndGroups: false,
                    SyncShareLinks: false,
                    SyncVfsAndAcl: false,
                    SyncCertificatesAndHostKeys: false,
                    SyncIpBlocks: false),
                "cluster:primary",
                "192.0.2.1");
        }

        IpBlockPolicyConfiguration replicaPolicy = replicaEnv.IpBlockService.GetPolicy();
        replicaPolicy.PasswordSprayProtectionEnabled.Should().BeFalse();
        replicaPolicy.PasswordSprayUniqueUsersThreshold.Should().Be(7);
        replicaPolicy.PasswordSprayWindowMinutes.Should().Be(15);
        replicaPolicy.PasswordSprayDistributedThreshold.Should().Be(35);

        await replicaApp.StopAsync();
        await app.StopAsync();
    }

    private sealed class SprayTestEnv : IAsyncDisposable
    {
        private readonly string _tempDir;
        public ServiceProvider Services { get; }
        public IpBlockService IpBlockService { get; }
        public PasswordHasher Hasher { get; }
        public FakeTimeProvider Clock { get; }
        public SpyNotificationService Notifications { get; }

        private SprayTestEnv(
            string tempDir,
            ServiceProvider services,
            IpBlockService ipBlockService,
            PasswordHasher hasher,
            FakeTimeProvider clock,
            SpyNotificationService notifications)
        {
            _tempDir = tempDir;
            Services = services;
            IpBlockService = ipBlockService;
            Hasher = hasher;
            Clock = clock;
            Notifications = notifications;
        }

        public static async Task<SprayTestEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-spray-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 29, 8, 0, 0, TimeSpan.Zero));
            var notifications = new SpyNotificationService();
            var hasher = new PasswordHasher();

            var sc = new ServiceCollection();
            sc.AddDbContext<JinraiFtpdDbContext>(opts => opts.UseSqlite($"Data Source={dbPath}"));
            sc.AddScoped<IAuditLogService, AuditLogService>();
            sc.AddSingleton<TimeProvider>(clock);
            sc.AddSingleton<INotificationService>(notifications);
            sc.AddSingleton(hasher);
            ServiceProvider sp = sc.BuildServiceProvider();

            await using (AsyncServiceScope scope = sp.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            var ipBlock = new IpBlockService(
                sp.GetRequiredService<IServiceScopeFactory>(),
                clock,
                NullLogger<IpBlockService>.Instance,
                notifications)
            {
                MaxFailureBackoffMs = 0,
            };

            return new SprayTestEnv(tempDir, sp, ipBlock, hasher, clock, notifications);
        }

        public async Task<WebApplication> StartTestApiAsync()
        {
            string dbPath = Path.Combine(_tempDir, "jinraiftpd.db");
            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Testing",
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opts => opts.UseSqlite($"Data Source={dbPath}"));
            builder.Services.AddJinraiFtpdManagementApi();
            builder.Services.AddSingleton<TimeProvider>(Clock);
            builder.Services.AddSingleton<INotificationService>(Notifications);
            builder.Services.AddSingleton<IIpBlockService>(IpBlockService);
            builder.Services.AddSingleton(IpBlockService);
            builder.Services.AddSingleton(Hasher);

            WebApplication app = builder.Build();
            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();
            return app;
        }

        public string IssueSuperAdminToken(IServiceProvider sp)
        {
            var sessions = sp.GetRequiredService<ManagementSessionService>();
            AdminSessionInfo sess = sessions.CreateSession(Guid.CreateVersion7(), "superadmin", "SuperAdmin");
            return sess.Token;
        }

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch { }
            }
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public void Advance(TimeSpan delta) => _utcNow += delta;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class SpyNotificationService : INotificationService
    {
        public ConcurrentQueue<NotificationEvent> PublishedEvents { get; } = new();
        private NotificationRuntimeConfiguration _cfg = new(ServerName: "JinraiFTPD-Test");

        public void UpdateConfiguration(NotificationRuntimeConfiguration config) => _cfg = config;
        public NotificationRuntimeConfiguration GetConfiguration() => _cfg;
        public void Publish(NotificationEvent notification) => PublishedEvents.Enqueue(notification);
        public Task PublishAndWaitBestEffortAsync(NotificationEvent notification, TimeSpan maxWait, CancellationToken ct = default)
        {
            PublishedEvents.Enqueue(notification);
            return Task.CompletedTask;
        }
        public Task<NotificationDispatchResult> SendTestWebhookAsync(NotificationWebhookTestSettings settings, string serverName, CancellationToken ct = default)
            => Task.FromResult(new NotificationDispatchResult(true, "OK"));
        public Task<NotificationDispatchResult> SendTestEmailAsync(NotificationEmailTestSettings settings, string serverName, CancellationToken ct = default)
            => Task.FromResult(new NotificationDispatchResult(true, "OK"));
    }
}

