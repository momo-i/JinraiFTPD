// ============================================================================
// ファイル名 : ServerRestartTests.cs
// 機能概要   : インプロセス・ホスト再起動ループ、再起動管理 API、Web UI・Desktop 再起動／自動復帰ポーリングの総合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Host;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Module.Security.ClamAv;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [ServerRestartTests] 安全なサーバー再起動（インプロセス・ホスト再起動）機能のバックエンド／API／Web UI／Desktop UI を検証します。
/// </summary>
public sealed class ServerRestartTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_restart_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_RESTART_001_InProcessHostLoop_ReloadsModulesJsonAndUpdatesBootId_AndExitsOnShutdown]
    /// 1 回目の起動サイクルで <c>Disabled</c> のモジュールを <c>modules.json</c> 更新後に再起動要求すると、
    /// 新しい <see cref="IServerLifecycleCoordinator.BootId"/> で 2 回目のサイクルが起動して対象モジュールが <c>Enabled</c> になり、
    /// 続けて <c>Shutdown</c> 要求時は再起動ループへ入らず終了コード 0 で停止することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RESTART_001_InProcessHostLoop_ReloadsModulesJsonAndUpdatesBootId_AndExitsOnShutdown()
    {
        Directory.CreateDirectory(_tempRoot);
        string modulesJsonPath = Path.Combine(_tempRoot, "modules.json");
        var observedCycles = new List<(int Cycle, string BootId, ModuleState ClamAvState)>();

        Task<int> loopTask = ServerRestartHostRunner.RunLoopAsync(
            buildAndStartCycleAsync: async (cycle, ct) =>
            {
                WebApplicationBuilder builder = WebApplication.CreateBuilder();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Configuration.AddJsonFile(modulesJsonPath, optional: true, reloadOnChange: false);

                JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
                    [new ClamAvModule()],
                    builder.Services,
                    builder.Configuration,
                    NullLogger.Instance);
                builder.Services.AddSingleton<IServerLifecycleCoordinator, ServerLifecycleCoordinator>();
                builder.Services.AddSingleton<IJinraiModuleRegistry>(loadResult.Registry);
                builder.Services.AddSingleton<IModuleConfigurationStore>(
                    new FileModuleConfigurationStore(modulesJsonPath, builder.Configuration));

                WebApplication app = builder.Build();
                await app.StartAsync(ct);

                var lifecycle = app.Services.GetRequiredService<IServerLifecycleCoordinator>();
                ModuleState clamState = loadResult.Registry.GetModule(ClamAvModule.ModuleId)!.State;
                observedCycles.Add((cycle, lifecycle.BootId, clamState));

                // 1 回目のサイクルで modules.json を Enabled=true へ更新し、インプロセス再起動を要求
                if (cycle == 1)
                {
                    var store = app.Services.GetRequiredService<IModuleConfigurationStore>();
                    await store.SaveModuleAsync(
                        ClamAvModule.ModuleId,
                        defaultEnabled: false,
                        enabled: true,
                        new JsonObject
                        {
                            ["Host"] = "127.0.0.1",
                            ["Port"] = 3310,
                        },
                        ["Host", "Port"],
                        ct);

                    lifecycle.TryBeginRestart(out _).Should().BeTrue();
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(50);
                        app.Lifetime.StopApplication();
                    });
                }
                else
                {
                    // 2 回目のサイクルでは完全停止要求でループを抜ける
                    lifecycle.TryBeginShutdown(out _).Should().BeTrue();
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(50);
                        app.Lifetime.StopApplication();
                    });
                }

                return new ServerRestartCycle(app, lifecycle);
            },
            restartDelay: TimeSpan.FromMilliseconds(50),
            maxConsecutiveStartupFailures: 2);

        int exitCode = await loopTask.WaitAsync(TimeSpan.FromSeconds(30));

        exitCode.Should().Be(0);
        observedCycles.Should().HaveCount(2);
        observedCycles[0].ClamAvState.Should().Be(ModuleState.Disabled);
        observedCycles[1].ClamAvState.Should().Be(ModuleState.Enabled);
        observedCycles[1].BootId.Should().NotBe(observedCycles[0].BootId);
    }

    /// <summary>
    /// [UT_RESTART_002_RestartApi_EnforcesRbacValidationConflictAndAuditLog]
    /// <c>POST /api/v1/maintenance/restart</c>（および <c>/api/v1/system/restart</c>）が
    /// 未認証 401・非 SuperAdmin 403・不正待機秒数 400・正常 202・重複 409・監査ログ記録・<c>bootId</c> 返却を正しく行うことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_RESTART_002_RestartApi_EnforcesRbacValidationConflictAndAuditLog()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        var lifecycle = new ServerLifecycleCoordinator();
        var maintenance = new MaintenanceCoordinator(lifecycleCoordinator: lifecycle);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddSingleton<IServerLifecycleCoordinator>(lifecycle);
        builder.Services.AddSingleton(maintenance);
        builder.Services.AddSingleton<IMaintenanceCoordinator>(maintenance);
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
            string auditorToken = sessions.CreateSession(Guid.CreateVersion7(), "aud1", "Auditor").Token;
            string operatorToken = sessions.CreateSession(Guid.CreateVersion7(), "op1", "Operator").Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            HttpResponseMessage SendRestart(string path, string? token, string body)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, path)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                };
                if (!string.IsNullOrEmpty(token))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }

                return http.Send(req);
            }

            // 1) 未認証 -> 401
            SendRestart("/api/v1/maintenance/restart", null, """{"maxWaitSeconds":10}""")
                .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // 2) Auditor / Operator -> 403
            SendRestart("/api/v1/maintenance/restart", auditorToken, """{"maxWaitSeconds":10}""")
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            SendRestart("/api/v1/maintenance/restart", operatorToken, """{"maxWaitSeconds":10}""")
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);

            // 3) 不正な maxWaitSeconds -> 400
            SendRestart("/api/v1/maintenance/restart", superToken, """{"maxWaitSeconds":999}""")
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            SendRestart("/api/v1/maintenance/restart", superToken, """{"maxWaitSeconds":-1}""")
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // 4) GET /api/v1/system/maintenance に bootId / startedAtUtc / isRestarting が含まれること
            using (var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/maintenance"))
            {
                getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage getResp = await http.SendAsync(getReq);
                getResp.StatusCode.Should().Be(HttpStatusCode.OK);
                MaintenanceStatusResponse? st = await getResp.Content.ReadFromJsonAsync<MaintenanceStatusResponse>();
                st.Should().NotBeNull();
                st!.BootId.Should().Be(lifecycle.BootId);
                st.IsRestarting.Should().BeFalse();
                st.StartedAtUtc.Should().NotBeNull();
            }

            // 5) SuperAdmin 正常受付 -> 202 Accepted
            HttpResponseMessage okResp = SendRestart("/api/v1/maintenance/restart", superToken, """{"maxWaitSeconds":5,"reason":"モジュール設定反映"}""");
            okResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
            SystemRestartResponse? resDto = await okResp.Content.ReadFromJsonAsync<SystemRestartResponse>();
            resDto.Should().NotBeNull();
            resDto!.Accepted.Should().BeTrue();
            resDto.Restarting.Should().BeTrue();
            resDto.BootId.Should().Be(lifecycle.BootId);
            resDto.MaxWaitSeconds.Should().Be(5);
            resDto.Status.IsRestarting.Should().BeTrue();
            lifecycle.RequestedExitAction.Should().Be(ServerExitAction.Restart);

            // 6) 重複再起動要求（および停止要求） -> 409 Conflict
            SendRestart("/api/v1/system/restart", superToken, """{"maxWaitSeconds":5}""")
                .StatusCode.Should().Be(HttpStatusCode.Conflict);
            SendRestart("/api/v1/system/shutdown", superToken, """{"timeoutSeconds":5}""")
                .StatusCode.Should().Be(HttpStatusCode.Conflict);

            // 7) 監査ログに記録されていること
            using IServiceScope verifyScope = app.Services.CreateScope();
            var dbVerify = verifyScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            AuditLogEntity? auditRow = await dbVerify.AuditLogs
                .FirstOrDefaultAsync(a => a.Action == "SYSTEM_GRACEFUL_RESTART");
            auditRow.Should().NotBeNull();
            auditRow!.Result.Should().Be("Accepted");
            using JsonDocument detailDoc = JsonDocument.Parse(auditRow.DetailJson ?? "{}");
            detailDoc.RootElement.GetProperty("bootId").GetString().Should().Be(lifecycle.BootId);
            detailDoc.RootElement.GetProperty("reason").GetString().Should().Be("モジュール設定反映");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_RESTART_003_WebUiIndexHtml_ContainsRestartButtonsOverlayAndBootIdPolling]
    /// Web 管理 UI（<c>wwwroot/index.html</c>）に再起動 API 呼び出し・モジュール再起動ボタン・メンテナンス画面の再起動/停止分離・
    /// <c>bootId</c> 自動復帰ポーリング・オーバーレイ・ヘルプ解説が含まれていることを検証します。
    /// </summary>
    [Fact]
    public void UT_RESTART_003_WebUiIndexHtml_ContainsRestartButtonsOverlayAndBootIdPolling()
    {
        string indexPath = FindRepoFile("src", "JinraiFTPD.Management.Api", "wwwroot", "index.html");
        string html = File.ReadAllText(indexPath, Encoding.UTF8);

        html.Should().Contain("/api/v1/maintenance/restart");
        html.Should().Contain("id=\"btn-modules-restart-now\"");
        html.Should().Contain("id=\"modules-restart-confirm-box\"");
        html.Should().Contain("今すぐサーバーを再起動");
        html.Should().Contain("メンテナンスモード &amp; サーバー再起動 / 停止");
        html.Should().Contain("id=\"btn-maint-restart\"");
        html.Should().Contain("id=\"maint-restart-confirm-box\"");
        html.Should().Contain("サーバーを安全に再起動");
        html.Should().Contain("サーバーを安全に停止(プロセス終了)");
        html.Should().Contain("id=\"server-restart-overlay\"");
        html.Should().Contain("async function initiateServerRestart(");
        html.Should().Contain("preRestartBootId");
        html.Should().Contain("サーバーの再起動が完了しました。");
        html.Should().Contain("再起動の完了確認がタイムアウトしました。");
    }

    /// <summary>
    /// [UT_RESTART_004_DesktopClientAndViewModel_RestartPollingRecovery401TimeoutAndRbac]
    /// Desktop の <see cref="ManagementApiClient.RestartServerAsync(int, CancellationToken)"/> および ViewModel の
    /// 確認フロー・<c>BootId</c> 変化による自動復帰とモジュール再読込・401 遷移・タイムアウト・非 SuperAdmin 制御を検証します。
    /// </summary>
    [Fact]
    public async Task UT_RESTART_004_DesktopClientAndViewModel_RestartPollingRecovery401TimeoutAndRbac()
    {
        int scenario = 0;
        int pollCount = 0;
        int modulesGetCount = 0;
        bool restartPosted = false;
        var restartBodies = new List<string>();

        var handler = new StubHttpHandler(async (req, ct) =>
        {
            string path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/v1/maintenance/restart" && req.Method == HttpMethod.Post)
            {
                restartPosted = true;
                restartBodies.Add(await req.Content!.ReadAsStringAsync(ct));
                string payload = """
                    {
                      "accepted": true,
                      "restarting": true,
                      "bootId": "boot-old",
                      "maxWaitSeconds": 10,
                      "timeoutSeconds": 10,
                      "message": "再起動を開始しました。",
                      "status": {
                        "isMaintenanceMode": true,
                        "isShuttingDown": false,
                        "isRestarting": true,
                        "bootId": "boot-old",
                        "lifecycleState": "Restarting",
                        "activeSessionCount": 0,
                        "activeTransferCount": 0,
                        "canShutdownSafely": true
                      }
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.Accepted)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                };
            }

            if (path == "/api/v1/system/maintenance" && req.Method == HttpMethod.Get)
            {
                if (!restartPosted)
                {
                    const string beforeRestart = """
                        {
                          "isMaintenanceMode": false,
                          "isShuttingDown": false,
                          "isRestarting": false,
                          "bootId": "boot-old",
                          "lifecycleState": "Running",
                          "activeSessionCount": 0,
                          "activeTransferCount": 0,
                          "canShutdownSafely": false
                        }
                        """;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(beforeRestart, Encoding.UTF8, "application/json"),
                    };
                }

                pollCount++;
                if (scenario == 1)
                {
                    if (pollCount == 1)
                    {
                        throw new HttpRequestException("connection refused");
                    }

                    const string recovered = """
                        {
                          "isMaintenanceMode": false,
                          "isShuttingDown": false,
                          "isRestarting": false,
                          "bootId": "boot-new",
                          "lifecycleState": "Running",
                          "activeSessionCount": 0,
                          "activeTransferCount": 0,
                          "canShutdownSafely": false
                        }
                        """;
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(recovered, Encoding.UTF8, "application/json"),
                    };
                }

                if (scenario == 2)
                {
                    return new HttpResponseMessage(HttpStatusCode.Unauthorized);
                }

                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            if (path == "/api/v1/modules" && req.Method == HttpMethod.Get)
            {
                modulesGetCount++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[]", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var api = new ManagementApiClient(http);
        api.SetBearerToken("test-token");

        // 1) ManagementApiClient.RestartServerAsync 直接検証
        DesktopSystemRestartResult? direct = await api.RestartServerAsync(10);
        direct.Should().NotBeNull();
        direct!.Accepted.Should().BeTrue();
        direct.Restarting.Should().BeTrue();
        direct.BootId.Should().Be("boot-old");
        restartBodies.Should().HaveCount(1);

        // 2) 非 SuperAdmin では再起動実行・ボタン表示ともに不可
        var vm = new MainWindowViewModel(api, new DesktopSettingsStore(Path.Combine(_tempRoot, "desktop.json")))
        {
            IsAuthenticated = true,
            CurrentRole = "Operator",
            HasModulesRestartRequired = true,
            RestartPollInterval = TimeSpan.FromMilliseconds(15),
            RestartPollTimeout = TimeSpan.FromMilliseconds(500),
        };
        vm.ShowModulesRestartNowButton.Should().BeFalse();
        vm.CanExecuteGracefulRestart.Should().BeFalse();
        vm.RequestModulesRestartNow();
        vm.IsModulesRestartConfirmVisible.Should().BeFalse();

        // 3) SuperAdmin: 確認 -> 切断 -> BootId 変化で自動復帰 & モジュール一覧再読み込み
        vm.CurrentRole = "SuperAdmin";
        vm.ShowModulesRestartNowButton.Should().BeTrue();
        vm.CanExecuteGracefulRestart.Should().BeTrue();

        scenario = 1;
        pollCount = 0;
        modulesGetCount = 0;
        restartPosted = false;
        await vm.ExecuteServerRestartAndPollAsync(10, "設定反映", fromModulesScreen: true);
        vm.IsServerRestartWaiting.Should().BeFalse();
        vm.IsServerRestartTimedOut.Should().BeFalse();
        vm.IsMaintenanceRestarting.Should().BeFalse();
        vm.MaintenanceFeedbackMessage.Should().Be("サーバーの再起動が完了しました。");
        modulesGetCount.Should().Be(1);

        // 4) 401 応答 -> 待機解除してセッション期限切れ（再ログイン誘導）へ遷移
        scenario = 2;
        pollCount = 0;
        restartPosted = false;
        vm.IsAuthenticated = true;
        vm.CurrentRole = "SuperAdmin";
        await vm.ExecuteServerRestartAndPollAsync(10, "設定反映", fromModulesScreen: false);
        vm.IsServerRestartWaiting.Should().BeFalse();
        vm.IsAuthenticated.Should().BeFalse();

        // 5) タイムアウト -> タイムアウト案内状態へ遷移
        scenario = 3;
        pollCount = 0;
        restartPosted = false;
        vm.IsAuthenticated = true;
        vm.CurrentRole = "SuperAdmin";
        vm.RestartPollTimeout = TimeSpan.FromMilliseconds(40);
        await vm.ExecuteServerRestartAndPollAsync(10, "設定反映", fromModulesScreen: false);
        vm.IsServerRestartWaiting.Should().BeTrue();
        vm.IsServerRestartTimedOut.Should().BeTrue();
        vm.ServerRestartWaitingTitle.Should().Be("再起動確認タイムアウト");
        vm.DismissServerRestartWait();
        vm.IsServerRestartWaiting.Should().BeFalse();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private static string FindRepoFile(params string[] relativeParts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
            {
                return Path.Combine([dir.FullName, .. relativeParts]);
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine([Directory.GetCurrentDirectory(), .. relativeParts]));
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }
}
