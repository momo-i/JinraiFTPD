// ============================================================================
// ファイル名 : Phase3UxAndLinuxRuntimeTests.cs
// 機能概要   : v1.10.0 Phase 3 の UX 改善・タイムゾーン拡張・DB ポリシー保護・クラスタ履歴ページング・Linux 実機対策の単体/セキュリティテスト
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [Phase3UxAndLinuxRuntimeTests] v1.10.0 Phase 3 の各要件（UT-025 / ST-013 / Linux 実機対策 / 証明書既定用途 / クラスタ履歴ページング）を検証します。
/// </summary>
public sealed class Phase3UxAndLinuxRuntimeTests
{
    /// <summary>
    /// [UT_025_DisplayTimeZone_SupportsAll34WorldIanaPresetsAndPreservesCustomValidTimeZone]
    /// 世界主要 34 IANA タイムゾーン + auto + UTC がすべてプリセットに含まれ有効判定を通ること、
    /// および Desktop ViewModel がプリセット外の有効な OS タイムゾーン設定を失わず保持することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_025_DisplayTimeZone_SupportsAll34WorldIanaPresetsAndPreservesCustomValidTimeZone()
    {
        string[] expectedIana34 =
        [
            // Asia / Oceania (13)
            "Asia/Tokyo", "Asia/Seoul", "Asia/Shanghai", "Asia/Taipei", "Asia/Hong_Kong",
            "Asia/Singapore", "Asia/Bangkok", "Asia/Jakarta", "Asia/Kolkata", "Asia/Dubai",
            "Australia/Sydney", "Australia/Perth", "Pacific/Auckland",
            // Europe (11)
            "Europe/London", "Europe/Dublin", "Europe/Paris", "Europe/Berlin", "Europe/Amsterdam",
            "Europe/Zurich", "Europe/Madrid", "Europe/Rome", "Europe/Stockholm", "Europe/Helsinki",
            "Europe/Moscow",
            // Americas (8)
            "America/New_York", "America/Chicago", "America/Denver", "America/Los_Angeles",
            "America/Toronto", "America/Vancouver", "America/Sao_Paulo", "America/Mexico_City",
            // Africa (2)
            "Africa/Johannesburg", "Africa/Cairo",
        ];

        DisplayTimeZoneHelper.Presets.Should().HaveCount(36);
        DisplayTimeZoneHelper.Presets.Select(p => p.Id).Should().OnlyHaveUniqueItems();
        DisplayTimeZoneHelper.Presets.Select(p => p.Id).Should().Contain(["auto", "UTC"]);
        DisplayTimeZoneHelper.Presets.Select(p => p.Id).Should().Contain(expectedIana34);

        var validator = new ServerSettingsValidator();
        var baseReq = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10);

        foreach (DisplayTimeZonePreset preset in DisplayTimeZoneHelper.Presets)
        {
            DisplayTimeZoneHelper.IsValid(preset.Id).Should().BeTrue($"Preset '{preset.Id}' must be valid");
            validator.Validate(baseReq with { DisplayTimeZone = preset.Id }).IsValid
                .Should().BeTrue($"ServerSettingsValidator must accept preset '{preset.Id}'");
        }

        // プリセット外の有効なタイムゾーン (Asia/Manila) が Desktop ViewModel で失われず保持されること
        const string customValidTz = "Asia/Manila";
        DisplayTimeZoneHelper.IsValid(customValidTz).Should().BeTrue();
        DisplayTimeZoneHelper.Presets.Select(p => p.Id).Should().NotContain(customValidTz);

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new { displayTimeZone = customValidTz });
            }
            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });
        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);
        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");
        await vm.LoadSettingsAsync();

        vm.ActiveDisplayTimeZone.Should().Be(customValidTz);
        vm.SelectedDisplayTimeZoneOption?.Id.Should().Be(customValidTz);
        vm.DisplayTimeZoneOptions.Select(o => o.Id).Should().Contain(customValidTz);
    }

    /// <summary>
    /// [ST_013_DatabasePolicy_ReadOnlyGuideAndZeroConnectionStringExposure]
    /// ServerSettingsDto / SystemInfoResponse に DB 種別・接続文字列を変更または露出するプロパティが存在しないこと、
    /// および Web/Desktop の SCR-040 下部に SQLite (WAL モード) / PostgreSQL の読み取り専用ガイドがあることを検証します。
    /// </summary>
    [Fact]
    public void ST_013_DatabasePolicy_ReadOnlyGuideAndZeroConnectionStringExposure()
    {
        string[] forbiddenNames = ["ConnectionString", "DbProvider", "DatabaseProvider", "DbPassword", "DatabasePassword"];
        foreach (Type dtoType in new[] { typeof(ServerSettingsDto), typeof(ServerSettingsUpdateRequest), typeof(SystemInfoResponse) })
        {
            string[] propNames = dtoType.GetProperties().Select(p => p.Name).ToArray();
            foreach (string forbidden in forbiddenNames)
            {
                propNames.Should().NotContain(
                    n => n.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                    $"{dtoType.Name} must not expose or accept '{forbidden}'");
            }
        }

        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = File.ReadAllText(Path.Combine(webRoot, "index.html"), Encoding.UTF8);
        indexHtml.Should().Contain("SQLite (WAL モード)");
        indexHtml.Should().Contain("PostgreSQL");
        indexHtml.Should().Contain("appsettings.Production.json");
        indexHtml.Should().NotContain("Data Source=");
        indexHtml.Should().NotContain("Host=");

        string desktopAxamlPath = Path.GetFullPath(Path.Combine(webRoot, "..", "..", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string axaml = File.ReadAllText(desktopAxamlPath, Encoding.UTF8);
        axaml.Should().Contain("SQLite (WAL モード)");
        axaml.Should().Contain("PostgreSQL");
    }

    /// <summary>
    /// [UT_HOST_LOGDIR_001_ExplicitCliLogDir_OverridesDatabaseDefaultAndCustomLogDirectory]
    /// DashboardTelemetryService の初期シンク先が DefaultLogDirectory を即座に採用し、
    /// 明示的な --log-dir 指定時は DB 側の "logs" や他パスを上書きして優先されることを検証します。
    /// </summary>
    [Fact]
    public void UT_HOST_LOGDIR_001_ExplicitCliLogDir_OverridesDatabaseDefaultAndCustomLogDirectory()
    {
        string cliLogDir = Path.Combine(Path.GetTempPath(), $"jinrai-cli-logs-{Guid.NewGuid():N}");
        string staleDbLogDir = Path.Combine(Path.GetTempPath(), $"jinrai-stale-logs-{Guid.NewGuid():N}");

        using var telemetry = new DashboardTelemetryService(initialLogDirectory: cliLogDir);
        telemetry.GetConfiguredLogDirectory().Should().Be(Path.GetFullPath(cliLogDir));

        HostCli.ResolveConfiguredLogDirectory("logs", cliLogDir, "/opt/jinraiftpd", hasExplicitLogDirOverride: true)
            .Should().Be(Path.GetFullPath(cliLogDir));
        HostCli.ResolveConfiguredLogDirectory(staleDbLogDir, cliLogDir, "/opt/jinraiftpd", hasExplicitLogDirOverride: true)
            .Should().Be(Path.GetFullPath(cliLogDir));

        var runtimeWithOverride = new ManagementHostRuntimeInfo(
            "JinraiFTPD",
            "1.10.0",
            Path.Combine(Path.GetTempPath(), "data"),
            DateTimeOffset.UtcNow,
            DefaultLogDirectory: cliLogDir,
            HasExplicitLogDirectoryOverride: true);
        LogExportService.ResolveEffectiveLogDirectory("logs", runtimeWithOverride, telemetry)
            .Should().Be(Path.GetFullPath(cliLogDir));
        LogExportService.ResolveEffectiveLogDirectory(staleDbLogDir, runtimeWithOverride, telemetry)
            .Should().Be(Path.GetFullPath(cliLogDir));

        // Explicit override 未指定時は従来の DB 指定優先を維持
        var runtimeDefault = runtimeWithOverride with { HasExplicitLogDirectoryOverride = false };
        LogExportService.ResolveEffectiveLogDirectory(staleDbLogDir, runtimeDefault, telemetry)
            .Should().Be(Path.GetFullPath(staleDbLogDir));
    }

    /// <summary>
    /// [UT_HOST_WWWROOT_001_WebApplicationBuilder_DoesNotCreateEmptyWwwRootInProductionOrMissingDev]
    /// 本番環境または物理 wwwroot 未存在の開発環境で ResolveWebRootPathOption が null を返し、
    /// WebApplication.CreateBuilder 実行時に空の wwwroot ディレクトリが作成されないことを検証します。
    /// </summary>
    [Fact]
    public void UT_HOST_WWWROOT_001_WebApplicationBuilder_DoesNotCreateEmptyWwwRootInProductionOrMissingDev()
    {
        string tempContentRoot = Path.Combine(Path.GetTempPath(), $"jinrai-no-wwwroot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempContentRoot);
        try
        {
            string? prodWebRoot = HostCli.ResolveWebRootPathOption(isDevelopment: false, tempContentRoot, tempContentRoot);
            prodWebRoot.Should().BeNull();

            _ = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = [],
                EnvironmentName = Environments.Production,
                ContentRootPath = tempContentRoot,
                WebRootPath = prodWebRoot,
            });
            Directory.Exists(Path.Combine(tempContentRoot, "wwwroot")).Should().BeFalse();

            string? devWebRoot = HostCli.ResolveWebRootPathOption(isDevelopment: true, tempContentRoot, tempContentRoot);
            devWebRoot.Should().BeNull();
        }
        finally
        {
            if (Directory.Exists(tempContentRoot))
            {
                Directory.Delete(tempContentRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_HOST_ROOT_001_LinuxRootStartupGuard_BlocksRunServerAsRootAndAllowsSubcommandsOrExplicitOverride]
    /// Linux サーバー起動モードでの root (UID=0) 直接起動拒否、--allow-root / 環境変数許可、
    /// 非 root 許可、および CLI 保守サブコマンド除外を検証します。
    /// </summary>
    [Fact]
    public void UT_HOST_ROOT_001_LinuxRootStartupGuard_BlocksRunServerAsRootAndAllowsSubcommandsOrExplicitOverride()
    {
        HostCliParseResult parsedDefault = HostCli.Parse(["run"]);
        parsedDefault.Mode.Should().Be(HostCliMode.RunServer);
        parsedDefault.AllowRoot.Should().BeFalse();

        HostCliParseResult parsedAllow = HostCli.Parse(["run", "--allow-root"]);
        parsedAllow.Mode.Should().Be(HostCliMode.RunServer);
        parsedAllow.AllowRoot.Should().BeTrue();

        HostCliParseResult parsedStart = HostCli.Parse(["start"]);
        parsedStart.Mode.Should().Be(HostCliMode.RunServer);
        parsedStart.RunInBackground.Should().BeTrue();
        parsedStart.AllowRoot.Should().BeFalse();

        LinuxRootStartupCheckResult blocked = HostCli.CheckLinuxRootStartup(
            HostCliMode.RunServer, isLinux: true, effectiveUid: 0, cliAllowRoot: false, envAllowRoot: null);
        blocked.IsBlocked.Should().BeTrue();
        blocked.IsAllowedWithWarning.Should().BeFalse();
        blocked.Message.Should().Contain("sudo systemctl start jinraiftpd");
        blocked.Message.Should().Contain("sudo -u jinraiftpd");
        blocked.Message.Should().Contain("--allow-root");

        LinuxRootStartupCheckResult allowedByFlag = HostCli.CheckLinuxRootStartup(
            HostCliMode.RunServer, isLinux: true, effectiveUid: 0, cliAllowRoot: true, envAllowRoot: null);
        allowedByFlag.IsBlocked.Should().BeFalse();
        allowedByFlag.IsAllowedWithWarning.Should().BeTrue();

        LinuxRootStartupCheckResult allowedByEnv = HostCli.CheckLinuxRootStartup(
            HostCliMode.RunServer, isLinux: true, effectiveUid: 0, cliAllowRoot: false, envAllowRoot: "1");
        allowedByEnv.IsBlocked.Should().BeFalse();
        allowedByEnv.IsAllowedWithWarning.Should().BeTrue();

        HostCli.CheckLinuxRootStartup(HostCliMode.RunServer, isLinux: true, effectiveUid: 1000, cliAllowRoot: false).IsBlocked.Should().BeFalse();
        HostCli.CheckLinuxRootStartup(HostCliMode.RunServer, isLinux: false, effectiveUid: 0, cliAllowRoot: false).IsBlocked.Should().BeFalse();

        foreach (HostCliMode subMode in new[]
        {
            HostCliMode.Setup, HostCliMode.ServiceStatus, HostCliMode.ServiceInstall,
            HostCliMode.ServiceUninstall, HostCliMode.ServiceStart, HostCliMode.ServiceStop,
            HostCliMode.AdminUnlock, HostCliMode.AdminResetPassword, HostCliMode.AdminResetMfa,
            HostCliMode.Help, HostCliMode.Version,
        })
        {
            HostCli.CheckLinuxRootStartup(subMode, isLinux: true, effectiveUid: 0, cliAllowRoot: false)
                .IsBlocked.Should().BeFalse($"CLI mode {subMode} must not be blocked by root guard");
        }
    }

    /// <summary>
    /// [UT_HOST_TTY_001_And_StartupFailure_CleanExitWithoutObjectDisposedException]
    /// Linux 非リダイレクト TTY 終了時の \x1b[?1l\x1b> 送出制御と、
    /// OuterServiceHostSupervisor の起動失敗時 ExitCode=1 終了（ObjectDisposedException 非発生）を検証します。
    /// </summary>
    [Fact]
    public async Task UT_HOST_TTY_001_And_StartupFailure_CleanExitWithoutObjectDisposedException()
    {
        using var linuxTty = new StringWriter();
        HostCli.TryRestoreLinuxTerminalModes(linuxTty, isLinuxOverride: true, isOutputRedirectedOverride: false).Should().BeTrue();
        linuxTty.ToString().Should().Be("\x1b[?1l\x1b>");

        using var redirected = new StringWriter();
        HostCli.TryRestoreLinuxTerminalModes(redirected, isLinuxOverride: true, isOutputRedirectedOverride: true).Should().BeFalse();
        redirected.ToString().Should().BeEmpty();

        using var winTty = new StringWriter();
        HostCli.TryRestoreLinuxTerminalModes(winTty, isLinuxOverride: false, isOutputRedirectedOverride: false).Should().BeFalse();
        winTty.ToString().Should().BeEmpty();

        HostApplicationBuilder builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder([]);
        builder.Services.AddSingleton<OuterServiceHostSupervisor>(sp => new OuterServiceHostSupervisor(
            (_, _) => Task.FromException<ServerRestartCycle>(new InvalidOperationException("Simulated fatal startup failure")),
            sp.GetRequiredService<IHostApplicationLifetime>(),
            NullLogger<OuterServiceHostSupervisor>.Instance));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<OuterServiceHostSupervisor>());

        using IHost host = builder.Build();
        OuterServiceHostSupervisor supervisor = host.Services.GetRequiredService<OuterServiceHostSupervisor>();
        Func<Task> act = async () => await host.RunAsync();
        await act.Should().NotThrowAsync<ObjectDisposedException>();
        supervisor.ExitCode.Should().Be(1);
    }

    /// <summary>
    /// [UT_CLUSTER_LOGS_001_ClusterLogsPagingResultFilterAndDesktopViewModelParity]
    /// ClusterSyncService.QuerySyncLogsPageAsync のページング・結果フィルタおよび Desktop ViewModel 連携を検証します。
    /// </summary>
    [Fact]
    public async Task UT_CLUSTER_LOGS_001_ClusterLogsPagingResultFilterAndDesktopViewModelParity()
    {
        await using var sqliteConn = new SqliteConnection("Data Source=:memory:");
        await sqliteConn.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqliteConn));
        using ServiceProvider sp = services.BuildServiceProvider();
        using (IServiceScope initScope = sp.CreateScope())
        {
            var db = initScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();

            var baseTime = new DateTimeOffset(2027, 1, 2, 1, 0, 0, TimeSpan.Zero);
            for (int i = 0; i < 25; i++)
            {
                db.ClusterSyncLogs.Add(new ClusterSyncLogEntity
                {
                    Id = Guid.CreateVersion7(),
                    PeerNodeId = "replica-01",
                    PeerName = "Replica-01",
                    Direction = "push_notify",
                    Trigger = "manual",
                    Revision = i + 1,
                    PayloadBytes = 1024,
                    Succeeded = i % 5 != 0, // 20 success, 5 failure
                    Message = $"msg-{i + 1}",
                    StartedAtUtc = baseTime.AddSeconds(i),
                    CompletedAtUtc = baseTime.AddSeconds(i + 1),
                });
            }
            await db.SaveChangesAsync();
        }

        var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();
        var secretProtector = new CertificateSecretProtector();
        var configService = new ClusterConfigService(scopeFactory, TimeProvider.System);
        var httpFactory = new ClusterHttpClientFactory(TimeProvider.System);
        using var syncService = new ClusterSyncService(
            scopeFactory,
            configService,
            secretProtector,
            httpFactory,
            TimeProvider.System,
            NullLogger<ClusterSyncService>.Instance);

        ClusterSyncLogPageResponse page1 = await syncService.QuerySyncLogsPageAsync(page: 1, pageSize: 20, result: "all");
        page1.TotalCount.Should().Be(25);
        page1.TotalPages.Should().Be(2);
        page1.Items.Should().HaveCount(20);
        page1.HasPreviousPage.Should().BeFalse();
        page1.HasNextPage.Should().BeTrue();

        ClusterSyncLogPageResponse page2 = await syncService.QuerySyncLogsPageAsync(page: 2, pageSize: 20, result: "all");
        page2.Items.Should().HaveCount(5);
        page2.HasPreviousPage.Should().BeTrue();
        page2.HasNextPage.Should().BeFalse();

        ClusterSyncLogPageResponse failures = await syncService.QuerySyncLogsPageAsync(page: 1, pageSize: 20, result: "failure");
        failures.TotalCount.Should().Be(5);
        failures.Items.Should().OnlyContain(x => !x.Succeeded);

        ClusterSyncLogPageResponse successes = await syncService.QuerySyncLogsPageAsync(page: 1, pageSize: 20, result: "success");
        successes.TotalCount.Should().Be(20);
        successes.Items.Should().OnlyContain(x => x.Succeeded);

        // Desktop MainWindowViewModel ページング・日本語結果ラベル連携の検証
        var stubHandler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/cluster/logs")
            {
                string query = req.RequestUri.Query;
                ClusterSyncLogPageResponse resp = query.Contains("page=2", StringComparison.Ordinal) ? page2 : page1;
                return JsonResponse(HttpStatusCode.OK, resp);
            }
            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });
        var apiClient = new ManagementApiClient(new HttpClient(stubHandler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(apiClient);
        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");
        await vm.LoadClusterLogsAsync(1);

        vm.SelectedClusterLogPageSize.Should().Be(20);
        vm.ClusterSyncLogRows.Should().HaveCount(20);
        vm.ClusterLogHasNextPage.Should().BeTrue();
        vm.ClusterSyncLogRows.Select(r => r.ResultLabel).Should().BeSubsetOf(["成功", "失敗"]);

        await vm.ClusterLogNextPageAsync();
        vm.ClusterLogCurrentPage.Should().Be(2);
        vm.ClusterSyncLogRows.Should().HaveCount(5);
    }

    /// <summary>
    /// [UT_CERT_USAGE_001_DefaultUsageIsBoth]
    /// SCR-041 の ACME ウィザードおよび手動インポートの既定「用途」が Web UI / Desktop UI とも Both であることを検証します。
    /// </summary>
    [Fact]
    public void UT_CERT_USAGE_001_DefaultUsageIsBoth()
    {
        var client = new ManagementApiClient(new HttpClient(new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, new { })))
        {
            BaseAddress = new Uri("https://127.0.0.1:8443"),
        });
        var vm = new MainWindowViewModel(client);
        vm.AcmeUsage.Should().Be("Both");
        vm.ManualCertUsage.Should().Be("Both");

        string webRoot = WebUiTestAssetLoader.FindWebRootDirectory();
        string indexHtml = File.ReadAllText(Path.Combine(webRoot, "index.html"), Encoding.UTF8);
        indexHtml.Should().Contain("<select class=\"u-st-203\" id=\"acme-usage\" data-ui-change=\"updateAcmeStep4ManagementNotice\">\r\n                      <option value=\"Ftps\">FTPS サーバー用</option>\r\n                      <option value=\"ManagementHttps\">管理画面 HTTPS 用</option>\r\n                      <option value=\"Both\" selected>FTPS &amp; 管理画面 両方</option>");
        indexHtml.Should().Contain("<select class=\"u-st-203\" id=\"c-usage\">\r\n                    <option value=\"Ftps\">FTPS サーバー用</option>\r\n                    <option value=\"ManagementHttps\">管理画面 HTTPS 用</option>\r\n                    <option value=\"Both\" selected>FTPS &amp; 管理画面 両方</option>");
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

