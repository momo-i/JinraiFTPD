// ============================================================================
// ファイル名 : MaintenanceModeTests.cs
// 機能概要   : メンテナンスモード(ドレイン)・安全停止判定・グレースフル停止待機・管理 API 認可を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Channels;
using FluentAssertions;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Quota;
using VirtualFTP.Application.Storage;
using VirtualFTP.Application.Vfs;
using VirtualFTP.Contracts.Ipc.V1;
using VirtualFTP.Core;
using VirtualFTP.Core.Maintenance;
using VirtualFTP.Core.Notifications;
using VirtualFTP.Engine.Ipc;
using VirtualFTP.Host;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Management.Api;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Vfs;
using CoreErrorCode = VirtualFTP.Core.ErrorCode;

namespace VirtualFTP.UnitTests.Management;

/// <summary>
/// [MaintenanceModeTests] <see cref="MaintenanceCoordinator"/>・<see cref="EngineIpcService"/>・<see cref="RustEngineSupervisorService"/>・管理 API の動作を検証します。
/// </summary>
public sealed class MaintenanceModeTests
{
    /// <summary>
    /// [UT_MAINT_001_MaintenanceModeToggleRejectsNewLoginWith421AndRestoresOnDisable]
    /// メンテナンスモード ON 時に新規 FTP 認証が ErrorCode.MaintenanceMode (421 相当) で拒否され、OFF 解除で再許可されること、および RuntimeLimits へ即時配信されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_MAINT_001_MaintenanceModeToggleRejectsNewLoginWith421AndRestoresOnDisable()
    {
        var coordinator = new MaintenanceCoordinator();
        var eventHub = new EngineEventHub();
        var settingsStore = new EngineRuntimeSettingsStore(eventHub);
        coordinator.RegisterStateNotifier(settingsStore);

        ChannelReader<HostCommandEvent> engineReader = eventHub.Subscribe("engine-maint-01");
        var auth = new StubUserAuthenticator();
        var sessionManager = new InMemorySessionManager(auth);
        var ipcService = new EngineIpcService(
            sessionManager,
            new StubVfsContextProvider(),
            new VfsPathNormalizer(),
            new AclEvaluator(),
            new VfsService(),
            new QuotaCalculator(),
            new HandleTable(),
            eventHub,
            NullLogger<EngineIpcService>.Instance,
            settingsStore: settingsStore,
            maintenanceCoordinator: coordinator);

        // 1) 通常稼働時はログイン成功
        AuthenticateResponse okBefore = await ipcService.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "engine-maint-01",
                Username = "alice",
                Password = "secret",
                ClientIp = "127.0.0.1",
                ClientPort = 50000,
                IsTls = true,
                Protocol = "FTPS",
            },
            new TestServerCallContext());
        okBefore.Status.Code.Should().Be(VirtualFTP.Contracts.Ipc.V1.ErrorCode.Ok);
        okBefore.SessionToken.Should().NotBeNullOrWhiteSpace();

        // 2) メンテナンスモード ON -> 新規ログインが MaintenanceMode (Rust 側 421) で拒否され、RuntimeLimits も更新されること
        MaintenanceStatusSnapshot enabledSnap = await coordinator.SetMaintenanceModeAsync(true, "バージョンアップ実施");
        enabledSnap.IsMaintenanceMode.Should().BeTrue();
        enabledSnap.Reason.Should().Be("バージョンアップ実施");
        enabledSnap.EnteredAtUtc.Should().NotBeNull();
        settingsStore.BuildRuntimeLimits(new EngineIpcOptions()).MaintenanceMode.Should().BeTrue();

        HostCommandEvent onEvent = await engineReader.ReadAsync();
        onEvent.ConfigUpdated.Limits.MaintenanceMode.Should().BeTrue();
        onEvent.ConfigUpdated.Limits.MaintenanceReason.Should().Be("バージョンアップ実施");

        AuthenticateResponse rejected = await ipcService.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "engine-maint-01",
                Username = "bob",
                Password = "secret",
                ClientIp = "127.0.0.1",
                ClientPort = 50001,
                IsTls = true,
                Protocol = "FTPS",
            },
            new TestServerCallContext());
        rejected.Status.Code.Should().Be(VirtualFTP.Contracts.Ipc.V1.ErrorCode.MaintenanceMode);

        // 3) メンテナンスモード OFF -> 新規ログインが再許可されること
        MaintenanceStatusSnapshot disabledSnap = await coordinator.SetMaintenanceModeAsync(false);
        disabledSnap.IsMaintenanceMode.Should().BeFalse();
        disabledSnap.EnteredAtUtc.Should().BeNull();
        settingsStore.BuildRuntimeLimits(new EngineIpcOptions()).MaintenanceMode.Should().BeFalse();

        HostCommandEvent offEvent = await engineReader.ReadAsync();
        offEvent.ConfigUpdated.Limits.MaintenanceMode.Should().BeFalse();

        AuthenticateResponse okAfter = await ipcService.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "engine-maint-01",
                Username = "bob",
                Password = "secret",
                ClientIp = "127.0.0.1",
                ClientPort = 50002,
                IsTls = true,
                Protocol = "FTPS",
            },
            new TestServerCallContext());
        okAfter.Status.Code.Should().Be(VirtualFTP.Contracts.Ipc.V1.ErrorCode.Ok);
    }

    /// <summary>
    /// [UT_MAINT_002_CanShutdownSafelyReflectsActiveTransfers]
    /// 進行中転送数(activeTransferCount)が 1 以上のときは canShutdownSafely が false であり、メンテナンスモード中に 0 件となった時点で true になることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_MAINT_002_CanShutdownSafelyReflectsActiveTransfers()
    {
        var coordinator = new MaintenanceCoordinator();

        coordinator.GetSnapshot().CanShutdownSafely.Should().BeFalse();

        coordinator.IncrementActiveSessions();
        coordinator.IncrementActiveTransfers();

        await coordinator.SetMaintenanceModeAsync(true, "メンテナンス中");
        MaintenanceStatusSnapshot duringTransfer = coordinator.GetSnapshot();
        duringTransfer.IsMaintenanceMode.Should().BeTrue();
        duringTransfer.ActiveSessionCount.Should().Be(1);
        duringTransfer.ActiveTransferCount.Should().Be(1);
        duringTransfer.CanShutdownSafely.Should().BeFalse();

        coordinator.DecrementActiveTransfers();
        MaintenanceStatusSnapshot afterTransfer = coordinator.GetSnapshot();
        afterTransfer.ActiveTransferCount.Should().Be(0);
        afterTransfer.CanShutdownSafely.Should().BeTrue();

        await coordinator.SetMaintenanceModeAsync(false);
        coordinator.GetSnapshot().CanShutdownSafely.Should().BeFalse();
    }

    /// <summary>
    /// [UT_MAINT_003_GracefulDrainWaitsForTransfersAndRespectsTimeout]
    /// グレースフル停止処理が進行中転送の完了を待ってから終了すること、タイムアウト超過時は強制終了へ進むこと、および HostedService.StopAsync の統合を検証します。
    /// </summary>
    [Fact]
    public async Task UT_MAINT_003_GracefulDrainWaitsForTransfersAndRespectsTimeout()
    {
        // 1) 転送完了を待ってから正常終了すること
        var coordinator1 = new MaintenanceCoordinator();
        coordinator1.IncrementActiveTransfers();
        await coordinator1.BeginGracefulShutdownAsync(timeoutSeconds: 10, reason: "計画停止");

        Task<DrainWaitResult> waitTask = coordinator1.WaitForDrainAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(80);
        waitTask.IsCompleted.Should().BeFalse("進行中転送があるため待機している必要があります");

        coordinator1.DecrementActiveTransfers();
        DrainWaitResult cleanResult = await waitTask;
        cleanResult.CompletedCleanly.Should().BeTrue();
        cleanResult.TimedOut.Should().BeFalse();
        cleanResult.RemainingTransfers.Should().Be(0);

        // 2) タイムアウト超過時は TimedOut=true で待機を抜けて終了処理へ進めること
        var coordinator2 = new MaintenanceCoordinator();
        coordinator2.IncrementActiveTransfers();
        await coordinator2.BeginGracefulShutdownAsync(timeoutSeconds: 1, reason: "強制タイムアウト確認");
        DrainWaitResult timedOutResult = await coordinator2.WaitForDrainAsync(TimeSpan.FromMilliseconds(120));
        timedOutResult.CompletedCleanly.Should().BeFalse();
        timedOutResult.TimedOut.Should().BeTrue();
        timedOutResult.RemainingTransfers.Should().Be(1);

        // 3) RustEngineSupervisorService.StopAsync がメンテナンス有効化＋ドレイン待機＋セッション/ハンドル終了を一貫実行すること
        var coordStop = new MaintenanceCoordinator();
        coordStop.IncrementActiveTransfers();
        var handleTable = new HandleTable();
        var sessionManager = new InMemorySessionManager(new StubUserAuthenticator());
        var supervisor = new RustEngineSupervisorService(
            handleTable,
            sessionManager,
            new IpcTransportOptions(),
            NullLogger<RustEngineSupervisorService>.Instance,
            new EngineSupervisorOptions(EngineId: "engine-stop-test", ExternalManualMode: true),
            new EngineEventHub(),
            telemetry: null,
            settingsNotifier: null,
            maintenanceCoordinator: coordStop);

        using var finishTrigger = new CancellationTokenSource();
        Task stopTask = supervisor.StopAsync(CancellationToken.None);
        await Task.Delay(80);
        coordStop.IsMaintenanceMode.Should().BeTrue("StopAsync 開始時に新規接続停止のためメンテナンスモードへ移行する必要があります");
        stopTask.IsCompleted.Should().BeFalse("進行中転送の完了を待機する必要があります");

        coordStop.DecrementActiveTransfers();
        await stopTask.WaitAsync(TimeSpan.FromSeconds(5));
        coordStop.IsDrainCompleted.Should().BeTrue();
    }

    /// <summary>
    /// [UT_MAINT_004_ApiEndpointsRbacSuperAdminOnlyAndResponses]
    /// GET/POST /api/v1/system/maintenance および POST /api/v1/system/shutdown が SuperAdmin のみに認可され、状態更新・通知・202 応答・停止トリガーが正しく動作することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_MAINT_004_ApiEndpointsRbacSuperAdminOnlyAndResponses()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        var spyNotify = new SpyNotificationService();
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<VirtualFtpDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddSingleton<INotificationService>(spyNotify);
        builder.Services.AddVirtualFtpManagementApi();

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        app.UseVirtualFtpManagementApi();
        await app.StartAsync();

        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string opToken = sessions.CreateSession(Guid.CreateVersion7(), "op1", "Operator").Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            // 1) 未認証 401 および Operator 403 拒否
            (await http.GetAsync("/api/v1/system/maintenance")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/maintenance"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/system/maintenance"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                req.Content = JsonContent.Create(new MaintenanceModeUpdateRequest(true, "op try"));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/system/shutdown"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                req.Content = JsonContent.Create(new SystemShutdownRequest(30, "op stop"));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            // 2) SuperAdmin によるメンテナンスモード ON/OFF と health 連携・通知発火・監査ログ
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/system/maintenance"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                req.Content = JsonContent.Create(new MaintenanceModeUpdateRequest(true, "定期メンテナンス"));
                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                MaintenanceStatusResponse? body = await resp.Content.ReadFromJsonAsync<MaintenanceStatusResponse>();
                body!.IsMaintenanceMode.Should().BeTrue();
                body.Reason.Should().Be("定期メンテナンス");
                body.CanShutdownSafely.Should().BeTrue();
            }

            SystemHealthResponse? health = await http.GetFromJsonAsync<SystemHealthResponse>("/api/v1/system/health");
            health!.IsMaintenanceMode.Should().BeTrue();
            health.MaintenanceReason.Should().Be("定期メンテナンス");

            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/maintenance"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                MaintenanceStatusResponse? body = await resp.Content.ReadFromJsonAsync<MaintenanceStatusResponse>();
                body!.IsMaintenanceMode.Should().BeTrue();
            }

            // 3) 範囲外タイムアウトは 400 BadRequest
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/system/shutdown"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                req.Content = JsonContent.Create(new SystemShutdownRequest(601, "invalid"));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            }

            // 4) SuperAdmin によるグレースフル停止 -> 202 Accepted & HostApplicationLifetime 停止通知
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/system/shutdown"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                req.Content = JsonContent.Create(new SystemShutdownRequest(5, "インストーラー更新"));
                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.Accepted);
                SystemShutdownResponse? body = await resp.Content.ReadFromJsonAsync<SystemShutdownResponse>();
                body!.Accepted.Should().BeTrue();
                body.TimeoutSeconds.Should().Be(5);
                body.Message.Should().Contain("グレースフル停止を開始しました");
                body.Status.IsShuttingDown.Should().BeTrue();
                body.Status.IsMaintenanceMode.Should().BeTrue();
            }

            // ドレイン完了後に ApplicationStopping が発火すること
            for (int i = 0; i < 40 && !app.Lifetime.ApplicationStopping.IsCancellationRequested; i++)
            {
                await Task.Delay(50);
            }
            app.Lifetime.ApplicationStopping.IsCancellationRequested.Should().BeTrue();

            spyNotify.PublishedEvents.Should().Contain(e => e.Title.Contains("メンテナンスモード", StringComparison.Ordinal));
            spyNotify.PublishedEvents.Should().Contain(e => e.Title.Contains("グレースフル停止", StringComparison.Ordinal));

            using IServiceScope verifyScope = app.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            List<string> actions = await verifyDb.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
            actions.Should().Contain(["SYSTEM_MAINTENANCE_ENABLE", "SYSTEM_GRACEFUL_SHUTDOWN"]);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private sealed class StubUserAuthenticator : IUserAuthenticator
    {
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
            Task.FromResult(VfsResult<AuthenticatedUser>.Success(new AuthenticatedUser(
                Guid.NewGuid(), username, new VirtualPath("/"), 0, [], "Normal")));
    }

    private sealed class StubVfsContextProvider : IVfsContextProvider
    {
        public Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MountContext>>([]);

        public Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AclEntryRule>>([]);

        public Task<QuotaDefinition?> GetEffectiveQuotaAsync(
            Guid userId,
            IReadOnlyList<Guid> groupIds,
            Guid mountId,
            CancellationToken ct = default) =>
            Task.FromResult<QuotaDefinition?>(null);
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

    private sealed class TestServerCallContext : ServerCallContext
    {
        protected override string MethodCore => "Test";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "127.0.0.1";
        protected override DateTime DeadlineCore => DateTime.UtcNow.AddMinutes(5);
        protected override Metadata RequestHeadersCore { get; } = [];
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore { get; } = new(null, []);
        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options)
            => throw new NotSupportedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}
