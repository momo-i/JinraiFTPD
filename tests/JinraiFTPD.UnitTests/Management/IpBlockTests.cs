// ============================================================================
// ファイル名 : IpBlockTests.cs
// 機能概要   : 自動・手動 IP ブロック判定、正規化・CIDR ホワイトリスト・通知連携・一覧/追加/解除を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [IpBlockTests] <see cref="IpBlockService"/> および <see cref="IpAddressCidrHelper"/> の動作を検証します。
/// </summary>
public sealed class IpBlockTests
{
    /// <summary>
    /// [UT_IPBLOCK_001_AutoBlockExpirationAndResetOnSuccess]
    /// しきい値到達による自動ブロック発動、期限切れ後の自動解除、およびログイン成功時の失敗カウンターリセットを検証します。
    /// </summary>
    [Fact]
    public async Task UT_IPBLOCK_001_AutoBlockExpirationAndResetOnSuccess()
    {
        await using TestIpBlockEnv env = await TestIpBlockEnv.CreateAsync();
        env.Service.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 3,
            WindowMinutes: 10,
            BlockDurationMinutes: 30,
            MonitorFtpLogin: true,
            MonitorManagementLogin: true,
            WhitelistEntries: ["127.0.0.1", "::1"]));

        const string targetIp = "203.0.113.10";

        // 1) 2 回失敗後に成功 -> カウンターリセットされること
        (await env.Service.RecordLoginFailureAsync(targetIp, IpBlockLoginSource.Ftp, "alice")).IsBlocked.Should().BeFalse();
        (await env.Service.RecordLoginFailureAsync(targetIp, IpBlockLoginSource.Ftp, "alice")).IsBlocked.Should().BeFalse();
        env.Service.ResetFailures(targetIp);

        // リセット後の 2 回失敗ではまだブロックされないこと
        (await env.Service.RecordLoginFailureAsync(targetIp, IpBlockLoginSource.Ftp, "alice")).IsBlocked.Should().BeFalse();
        (await env.Service.RecordLoginFailureAsync(targetIp, IpBlockLoginSource.Ftp, "alice")).IsBlocked.Should().BeFalse();
        env.Service.CheckBlocked(targetIp).IsBlocked.Should().BeFalse();

        // 2) 3 回目の失敗で自動ブロック発動
        IpBlockCheckResult triggered = await env.Service.RecordLoginFailureAsync(targetIp, IpBlockLoginSource.Ftp, "alice");
        triggered.IsBlocked.Should().BeTrue();
        triggered.Entry.Should().NotBeNull();
        triggered.Entry!.FailureCount.Should().Be(3);
        triggered.Entry.BlockType.Should().Be(IpBlockTypes.Auto);
        env.Service.CheckBlocked(targetIp).IsBlocked.Should().BeTrue();
        (await env.Service.GetActiveBlocksAsync()).Should().ContainSingle(b => b.IpAddress == targetIp);

        // 3) 29 分時点ではブロック継続、30 分経過後は自動解除・DB クリーンアップされること
        env.Clock.Advance(TimeSpan.FromMinutes(29));
        env.Service.CheckBlocked(targetIp).IsBlocked.Should().BeTrue();

        env.Clock.Advance(TimeSpan.FromMinutes(2));
        env.Service.CheckBlocked(targetIp).IsBlocked.Should().BeFalse();
        (await env.Service.GetActiveBlocksAsync()).Should().BeEmpty();
    }

    /// <summary>
    /// [UT_IPBLOCK_002_IpNormalizationIpv4MappedIpv6CidrWhitelistAndLoopbackProtection]
    /// IPv4 射影 IPv6 の IPv4 正規化、IPv4/IPv6 CIDR ホワイトリスト除外、およびループバック常時保護を検証します。
    /// </summary>
    [Fact]
    public async Task UT_IPBLOCK_002_IpNormalizationIpv4MappedIpv6CidrWhitelistAndLoopbackProtection()
    {
        IpAddressCidrHelper.TryNormalizeIp("::ffff:203.0.113.55", out _, out string normMapped).Should().BeTrue();
        normMapped.Should().Be("203.0.113.55");
        IpAddressCidrHelper.TryNormalizeIp("[2001:db8::1]", out _, out string normV6).Should().BeTrue();
        normV6.Should().Be("2001:db8::1");
        IpAddressCidrHelper.TryNormalizeIp("fe80::1%12", out _, out string normLink).Should().BeTrue();
        normLink.Should().Be("fe80::1");

        await using TestIpBlockEnv env = await TestIpBlockEnv.CreateAsync();
        env.Service.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 2,
            WindowMinutes: 10,
            BlockDurationMinutes: 30,
            MonitorFtpLogin: true,
            MonitorManagementLogin: true,
            WhitelistEntries: ["192.168.10.0/24", "2001:db8:abcd::/48"]));

        // 1) ホワイトリスト(CIDR)とループバックは何度失敗してもブロックされないこと
        foreach (string safeIp in new[] { "127.0.0.1", "::1", "::ffff:127.0.0.1", "192.168.10.42", "2001:db8:abcd::99" })
        {
            await env.Service.RecordLoginFailureAsync(safeIp, IpBlockLoginSource.Management, "tester");
            await env.Service.RecordLoginFailureAsync(safeIp, IpBlockLoginSource.Management, "tester");
            env.Service.CheckBlocked(safeIp).IsBlocked.Should().BeFalse();
        }

        // 2) IPv4 表記と ::ffff:IPv4 表記の混在失敗でも同一 IP としてカウント・ブロックされること
        (await env.Service.RecordLoginFailureAsync("203.0.113.55", IpBlockLoginSource.Ftp, "bob")).IsBlocked.Should().BeFalse();
        IpBlockCheckResult blocked = await env.Service.RecordLoginFailureAsync("::ffff:203.0.113.55", IpBlockLoginSource.Management, "bob");
        blocked.IsBlocked.Should().BeTrue();
        env.Service.CheckBlocked("203.0.113.55").IsBlocked.Should().BeTrue();
        env.Service.CheckBlocked("::ffff:203.0.113.55").IsBlocked.Should().BeTrue();

        // 3) 範囲外の IPv6 は通常通りブロックされること
        await env.Service.RecordLoginFailureAsync("2001:db8:9999::1", IpBlockLoginSource.Ftp, "bob");
        (await env.Service.RecordLoginFailureAsync("2001:db8:9999::1", IpBlockLoginSource.Ftp, "bob")).IsBlocked.Should().BeTrue();
    }

    /// <summary>
    /// [UT_IPBLOCK_003_AutoBlockTriggersNotificationServiceAndAuditLog]
    /// 自動 IP ブロック発動時に INotificationService のブルートフォース通知とハッシュチェーン監査ログが記録されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_IPBLOCK_003_AutoBlockTriggersNotificationServiceAndAuditLog()
    {
        await using TestIpBlockEnv env = await TestIpBlockEnv.CreateAsync();
        env.Service.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 2,
            WindowMinutes: 10,
            BlockDurationMinutes: 60,
            MonitorFtpLogin: true,
            MonitorManagementLogin: true,
            WhitelistEntries: ["127.0.0.1", "::1"]));

        const string attackerIp = "198.51.100.77";
        await env.Service.RecordLoginFailureAsync(attackerIp, IpBlockLoginSource.Management, "admin");
        IpBlockCheckResult res = await env.Service.RecordLoginFailureAsync(attackerIp, IpBlockLoginSource.Management, "admin");
        res.IsBlocked.Should().BeTrue();

        env.Notifications.PublishedEvents.Should().ContainSingle(e =>
            e.EventType == NotificationEventType.LoginBruteForceDetected
            && e.Message.Contains(attackerIp, StringComparison.Ordinal)
            && e.Message.Contains("2 回", StringComparison.Ordinal));

        await using AsyncServiceScope scope = env.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        (await db.AuditLogs.AsNoTracking().AnyAsync(a => a.Action == "IP_AUTO_BLOCK" && a.TargetResource == $"ip:{attackerIp}"))
            .Should().BeTrue();
    }

    /// <summary>
    /// [UT_IPBLOCK_004_ManualAddListRemoveClearAndSafetyGuards]
    /// 手動ブロック追加(ループバック・自分自身・ホワイトリスト拒否ガード含む)、個別解除、全件一括解除および監査ログを検証します。
    /// </summary>
    [Fact]
    public async Task UT_IPBLOCK_004_ManualAddListRemoveClearAndSafetyGuards()
    {
        await using TestIpBlockEnv env = await TestIpBlockEnv.CreateAsync();
        env.Service.UpdatePolicy(new IpBlockPolicyConfiguration(
            WhitelistEntries: ["127.0.0.1", "::1", "192.168.1.0/24"]));

        // 安全ガード検証: ループバック・自分の管理接続元 IP・ホワイトリスト一致 IP は拒否されること
        (await env.Service.AddManualBlockAsync("127.0.0.1", "test", 30, "super", "203.0.113.99"))
            .StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        (await env.Service.AddManualBlockAsync("::1", "test", 30, "super", "203.0.113.99"))
            .StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        (await env.Service.AddManualBlockAsync("203.0.113.99", "self", 30, "super", "203.0.113.99"))
            .StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        (await env.Service.AddManualBlockAsync("192.168.1.50", "wl", 30, "super", "203.0.113.99"))
            .StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // 正常追加(無期限 + 期限付き)
        IpBlockMutationResult add1 = await env.Service.AddManualBlockAsync("198.51.100.10", "スキャン攻撃", 0, "super", "203.0.113.99");
        add1.Success.Should().BeTrue();
        add1.Entry!.ExpiresAtUtc.Should().BeNull();
        env.Service.CheckBlocked("198.51.100.10").IsBlocked.Should().BeTrue();

        IpBlockMutationResult add2 = await env.Service.AddManualBlockAsync("198.51.100.11", null, 15, "super", "203.0.113.99");
        add2.Success.Should().BeTrue();

        IReadOnlyList<IpBlockEntry> active = await env.Service.GetActiveBlocksAsync();
        active.Should().HaveCount(2);

        // 個別解除(404 含む)
        (await env.Service.RemoveBlockAsync("198.51.100.10", "super", "203.0.113.99")).Success.Should().BeTrue();
        (await env.Service.RemoveBlockAsync("198.51.100.10", "super", "203.0.113.99")).StatusCode.Should().Be(StatusCodes.Status404NotFound);
        env.Service.CheckBlocked("198.51.100.10").IsBlocked.Should().BeFalse();

        // 全件一括解除
        int cleared = await env.Service.ClearAllBlocksAsync("super", "203.0.113.99");
        cleared.Should().Be(1);
        (await env.Service.GetActiveBlocksAsync()).Should().BeEmpty();
        env.Service.CheckBlocked("198.51.100.11").IsBlocked.Should().BeFalse();
    }

    /// <summary>
    /// [UT_IPBLOCK_005_IpBlockHttpEndpoints_EnforceRbacAndCrud]
    /// ブロック中 IP 管理 API(GET / POST / DELETE 個別［IPv6含む］ / DELETE 全件)の HTTP 認可および CRUD 応答を検証します。
    /// </summary>
    [Fact]
    public async Task UT_IPBLOCK_005_IpBlockHttpEndpoints_EnforcesRbacAndCrud()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddJinraiFtpdManagementApi();

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        app.UseJinraiFtpdManagementApi();
        await app.StartAsync();

        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string auditorToken = sessions.CreateSession(Guid.CreateVersion7(), "auditor1", "Auditor").Token;
            string opToken = sessions.CreateSession(Guid.CreateVersion7(), "op1", "Operator").Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            // 未認証は 401
            (await http.GetAsync("/api/v1/security/ip-blocks")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // Auditor は GET 不可(403) / Operator は GET 可だが POST 不可(403)
            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/security/ip-blocks"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auditorToken);
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/security/ip-blocks"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                req.Content = JsonContent.Create(new IpBlockCreateRequest("198.51.100.30", "op try", 10));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            // SuperAdmin で IPv4 + IPv6 を手動追加 -> 一覧取得 -> IPv6 個別解除 -> 全件一括解除
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/security/ip-blocks"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                req.Content = JsonContent.Create(new IpBlockCreateRequest("198.51.100.30", "v4 attack", 30));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Created);
            }

            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/security/ip-blocks"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                req.Content = JsonContent.Create(new IpBlockCreateRequest("2001:db8::9", "v6 attack", 0));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Created);
            }

            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/security/ip-blocks"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                HttpResponseMessage listResp = await http.SendAsync(req);
                listResp.StatusCode.Should().Be(HttpStatusCode.OK);
                IpBlockItemDto[]? list = await listResp.Content.ReadFromJsonAsync<IpBlockItemDto[]>();
                list.Should().NotBeNull();
                list!.Select(x => x.IpAddress).Should().BeEquivalentTo(["198.51.100.30", "2001:db8::9"]);
            }

            using (var req = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/security/ip-blocks/{Uri.EscapeDataString("2001:db8::9")}"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.OK);
            }

            using (var req = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/security/ip-blocks"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage clrResp = await http.SendAsync(req);
                clrResp.StatusCode.Should().Be(HttpStatusCode.OK);
                IpBlockClearResponse? clr = await clrResp.Content.ReadFromJsonAsync<IpBlockClearResponse>();
                clr!.ClearedCount.Should().Be(1);
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private sealed class TestIpBlockEnv : IAsyncDisposable
    {
        private readonly string _tempDir;
        public ServiceProvider Services { get; }
        public IpBlockService Service { get; }
        public FakeTimeProvider Clock { get; }
        public SpyNotificationService Notifications { get; }

        private TestIpBlockEnv(
            string tempDir,
            ServiceProvider services,
            IpBlockService service,
            FakeTimeProvider clock,
            SpyNotificationService notifications)
        {
            _tempDir = tempDir;
            Services = services;
            Service = service;
            Clock = clock;
            Notifications = notifications;
        }

        public static async Task<TestIpBlockEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-ipblock-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

            var sc = new ServiceCollection();
            sc.AddDbContext<JinraiFtpdDbContext>(opts => opts.UseSqlite($"Data Source={dbPath}"));
            sc.AddScoped<IAuditLogService, AuditLogService>();
            ServiceProvider sp = sc.BuildServiceProvider();

            await using (AsyncServiceScope scope = sp.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero));
            var spyNotify = new SpyNotificationService();
            var svc = new IpBlockService(
                sp.GetRequiredService<IServiceScopeFactory>(),
                clock,
                NullLogger<IpBlockService>.Instance,
                spyNotify)
            {
                MaxFailureBackoffMs = 0,
            };

            return new TestIpBlockEnv(tempDir, sp, svc, clock, spyNotify);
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
