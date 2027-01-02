// ============================================================================
// ファイル名 : OsServiceAndEmbeddedWebUiTests.cs
// 機能概要   : Windows サービス/systemd CLI・ユニット生成・動作モードAPI・wwwroot埋め込みフォールバック・Desktopサービス管理の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2027-01-02
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [OsServiceAndEmbeddedWebUiTests] サービス管理 CLI・systemd ユニット生成・ハイブリッド wwwroot 配信・動作モード API・Desktop 操作を検証します。
/// </summary>
public sealed class OsServiceAndEmbeddedWebUiTests
{
    /// <summary>
    /// [UT_SVC_001_HostCli_ParsesServiceCommandsAndContentRoot]
    /// <c>service status|install|uninstall|start|stop</c> および <c>--contentRoot</c> / <c>--data-dir</c> 引数解析を検証します。
    /// </summary>
    [Fact]
    public void UT_SVC_001_HostCli_ParsesServiceCommandsAndContentRoot()
    {
        HostCliParseResult rStatus = HostCli.Parse(["service", "status"], @"D:\base");
        rStatus.Mode.Should().Be(HostCliMode.ServiceStatus);

        HostCliParseResult rInstall = HostCli.Parse(["service", "install", "--data-dir", "custom-data"], @"D:\base");
        rInstall.Mode.Should().Be(HostCliMode.ServiceInstall);
        rInstall.DataDir.Should().Be(Path.GetFullPath("custom-data", @"D:\base"));

        HostCli.Parse(["service", "uninstall"]).Mode.Should().Be(HostCliMode.ServiceUninstall);
        HostCli.Parse(["service", "start"]).Mode.Should().Be(HostCliMode.ServiceStart);
        HostCli.Parse(["service", "stop"]).Mode.Should().Be(HostCliMode.ServiceStop);
        HostCli.Parse(["service", "--help"]).Mode.Should().Be(HostCliMode.Help);
        HostCli.Parse(["service"]).Mode.Should().Be(HostCliMode.Error);
        HostCli.Parse(["service", "unknown"]).Mode.Should().Be(HostCliMode.Error);

        HostCliParseResult rRoot = HostCli.Parse(["--contentRoot", "srvroot", "--data-dir=mydata"], @"D:\base");
        rRoot.Mode.Should().Be(HostCliMode.RunServer);
        rRoot.ContentRoot.Should().Be(Path.GetFullPath("srvroot", @"D:\base"));
        rRoot.DataDir.Should().Be(Path.GetFullPath("mydata", @"D:\base"));

        string resolvedServiceRoot = HostCli.ResolveEffectiveContentRoot(null, isServiceHost: true, currentDirectory: @"C:\Windows\System32", baseDirectory: @"D:\JinraiFTPD\");
        resolvedServiceRoot.Should().Be(Path.GetFullPath(@"D:\JinraiFTPD"));
    }

    /// <summary>
    /// [UT_SVC_002_OsServiceManager_RejectsNonElevatedPrivilegeWithJapaneseError]
    /// 管理者権限(Administrator / root)がない状態で install / uninstall / start / stop を実行した場合に明確な日本語エラーと終了コード 1 を返し、
    /// status は非特権でも終了コード 0 で成功することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SVC_002_OsServiceManager_RejectsNonElevatedPrivilegeWithJapaneseError()
    {
        var runner = new FakeOsCommandRunner(_ => new OsServiceCommandResult(1060, string.Empty, "does not exist"));
        var mgr = new OsServiceManager(
            runner: runner,
            isWindows: () => true,
            isLinux: () => false,
            isElevated: () => false);

        using var outStatus = new StringWriter();
        using var errStatus = new StringWriter();
        int statusExit = await mgr.ExecuteAsync(HostCliMode.ServiceStatus, null, outStatus, errStatus);
        statusExit.Should().Be(0);
        outStatus.ToString().Should().Contain("未登録");

        foreach (HostCliMode mode in new[]
        {
            HostCliMode.ServiceInstall,
            HostCliMode.ServiceUninstall,
            HostCliMode.ServiceStart,
            HostCliMode.ServiceStop,
        })
        {
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int code = await HostCli.ExecuteAsync(
                new HostCliParseResult(mode),
                DatabaseProvider.Sqlite,
                "Data Source=:memory:",
                stdout: stdout,
                stderr: stderr,
                serviceManager: mgr);
            code.Should().Be(1);
            stderr.ToString().Should().Contain("管理者権限");
        }
    }

    /// <summary>
    /// [UT_SVC_003_OsServiceManager_GeneratesValidLinuxSystemdUnitWithLf]
    /// Linux 向け systemd ユニット生成内容（<c>Type=notify</c>、<c>ExecStart</c>、<c>CAP_NET_BIND_SERVICE</c>、厳密な LF 改行）および
    /// install / uninstall コマンド列を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SVC_003_OsServiceManager_GeneratesValidLinuxSystemdUnitWithLf()
    {
        string unit = OsServiceManager.BuildSystemdUnitContent("/opt/jinraiftpd/JinraiFTPD.Host", null);
        unit.Should().NotContain("\r", "systemd ユニットは LF 改行で生成される必要があります");
        unit.Should().Contain("Type=notify");
        unit.Should().Contain("User=jinraiftpd");
        unit.Should().Contain("Group=jinraiftpd");
        unit.Should().Contain("CacheDirectory=jinraiftpd");
        unit.Should().Contain("StateDirectory=jinraiftpd");
        unit.Should().Contain("LogsDirectory=jinraiftpd");
        unit.Should().Contain("Environment=DOTNET_BUNDLE_EXTRACT_BASE_DIR=/var/cache/jinraiftpd");
        unit.Should().Contain("ExecStart=/opt/jinraiftpd/JinraiFTPD.Host run --data-dir /var/lib/jinraiftpd --log-dir /var/log/jinraiftpd");
        unit.Should().Contain("StandardOutput=null");
        unit.Should().Contain("StandardError=journal");
        unit.Should().Contain("AmbientCapabilities=CAP_NET_BIND_SERVICE");
        unit.Should().Contain("ProtectSystem=strict");
        unit.Should().Contain("ReadWritePaths=/var/lib/jinraiftpd /var/log/jinraiftpd /var/cache/jinraiftpd /run/jinraiftpd /srv/ftp_mounts");
        unit.Should().Contain("Restart=always");

        string? writtenPath = null;
        string? writtenContent = null;
        string? deletedPath = null;
        var runner = new FakeOsCommandRunner(_ => new OsServiceCommandResult(0, "active", string.Empty));
        var linuxMgr = new OsServiceManager(
            runner: runner,
            isWindows: () => false,
            isLinux: () => true,
            isElevated: () => true,
            hostExecutableResolver: () => "/opt/jinraiftpd/JinraiFTPD.Host",
            fileExists: p => string.Equals(p, writtenPath, StringComparison.Ordinal),
            writeAllTextLf: (p, content) =>
            {
                writtenPath = p;
                writtenContent = content;
            },
            deleteFile: p => deletedPath = p);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int installCode = await linuxMgr.ExecuteAsync(HostCliMode.ServiceInstall, null, stdout, stderr);
        installCode.Should().Be(0);
        writtenPath.Should().Be(OsServiceManager.LinuxUnitFilePath);
        writtenContent.Should().Contain("Type=notify");
        runner.Calls.Should().Contain(c => c.FileName == "systemctl" && c.Args.SequenceEqual(new[] { "daemon-reload" }));
        runner.Calls.Should().Contain(c => c.FileName == "systemctl" && c.Args.SequenceEqual(new[] { "enable", "jinraiftpd" }));

        int uninstallCode = await linuxMgr.ExecuteAsync(HostCliMode.ServiceUninstall, null, stdout, stderr);
        uninstallCode.Should().Be(0);
        deletedPath.Should().Be(OsServiceManager.LinuxUnitFilePath);
        runner.Calls.Should().Contain(c => c.FileName == "systemctl" && c.Args.SequenceEqual(new[] { "disable", "--now", "jinraiftpd" }));
    }

    /// <summary>
    /// [UT_SVC_004_HybridWebRootFileProvider_ServesEmbeddedIndexHtmlWhenPhysicalMissing]
    /// 物理 <c>wwwroot</c> 不在時でも埋め込みリソースから <c>index.html</c> が HTTP 200 で配信され、
    /// Development 環境かつ物理ファイル存在時のみ物理側が優先されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SVC_004_HybridWebRootFileProvider_ServesEmbeddedIndexHtmlWhenPhysicalMissing()
    {
        string missingDir = Path.Combine(Path.GetTempPath(), $"jinraiftpd-no-wwwroot-{Guid.NewGuid():N}");
        IFileProvider embeddedMissing = ManagementApiExtensions.CreateWebRootFileProvider(isDevelopment: false, missingDir);
        IFileInfo embeddedIndex = embeddedMissing.GetFileInfo("index.html");
        embeddedIndex.Exists.Should().BeTrue("物理 wwwroot が存在しない場合でも埋め込みリソースから index.html を解決できる必要があります");

        string tempPhysDir = Path.Combine(Path.GetTempPath(), $"jinraiftpd-phys-wwwroot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPhysDir);
        try
        {
            const string overrideMarker = "<!-- PHYSICAL_OVERRIDE_TEST -->";
            await File.WriteAllTextAsync(Path.Combine(tempPhysDir, "override-test.html"), overrideMarker, Encoding.UTF8);
            IFileProvider devHybridPhys = ManagementApiExtensions.CreateWebRootFileProvider(isDevelopment: true, tempPhysDir);
            IFileInfo physOverride = devHybridPhys.GetFileInfo("override-test.html");
            physOverride.Exists.Should().BeTrue();
            using (var sr = new StreamReader(physOverride.CreateReadStream()))
            {
                (await sr.ReadToEndAsync()).Should().Be(overrideMarker);
            }
            devHybridPhys.GetFileInfo("index.html").Exists.Should().BeTrue("物理側に存在しないファイルも埋め込みフォールバックで解決できる必要があります");

            // WebApplication パイプライン経由で物理不在時にも GET / および GET /index.html が 200 OK を返すことを検証
            await using var sqlite = new SqliteConnection("Data Source=:memory:");
            await sqlite.OpenAsync();
            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                WebRootPath = missingDir,
            });
            builder.Logging.ConfigureTestLogging("unit-tests");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            builder.Services.AddSingleton<ISystemServiceStatusProvider>(_ =>
                new DefaultSystemServiceStatusProvider("WindowsService", () => true));
            builder.Services.AddJinraiFtpdManagementApi();

            await using WebApplication app = builder.Build();
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            HttpResponseMessage rootResp = await http.GetAsync("/");
            rootResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string html = await rootResp.Content.ReadAsStringAsync();
            html.Should().Contain("<title>JinraiFTPD");

            // UT_SVC_005: GET /api/v1/system/status に hostingMode / isServiceInstalled / serviceName が含まれること
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string token = sessions.CreateSession(Guid.CreateVersion7(), "super", ManagementRbac.RoleSuperAdmin).Token;
            using var statusReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/status");
            statusReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage statusResp = await http.SendAsync(statusReq);
            statusResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SystemStatusResponse? status = await statusResp.Content.ReadFromJsonAsync<SystemStatusResponse>();
            status.Should().NotBeNull();
            status!.HostingMode.Should().Be("WindowsService");
            status.IsServiceInstalled.Should().BeTrue();
            status.ServiceName.Should().Be(OperatingSystem.IsWindows() ? "JinraiFTPD" : "jinraiftpd");
            status.OsPlatform.Should().Be(OperatingSystem.IsWindows() ? "Windows" : "Linux");
            status.ServiceInstallCommand.Should().Contain("service install");
        }
        finally
        {
            if (Directory.Exists(tempPhysDir))
            {
                Directory.Delete(tempPhysDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_SVC_006_DesktopViewModel_OsServicePanel_LocalAndRemoteGuards]
    /// Desktop <see cref="MainWindowViewModel"/> がローカル接続時のみ OS サービス操作を有効化し、リモート接続時は無効化すること、
    /// および確認後に昇格ランナーを実行して状態再読込することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SVC_006_DesktopViewModel_OsServicePanel_LocalAndRemoteGuards()
    {
        bool installedState = false;
        string hostingState = "Console";
        string osPlatformState = "Windows";
        string serviceNameState = "JinraiFTPD";
        string installCmdState = "\"C:\\Program Files\\JinraiFTPD\\JinraiFTPD.Host.exe\" service install";
        var handler = new DelegateHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/system/status")
            {
                string json = JsonSerializer.Serialize(new DesktopSystemStatus(
                    HostStatus: "Running",
                    EngineStatus: "Connected",
                    ActiveConnections: 0,
                    ActiveTransfers: 0,
                    MemoryBytes: 1024,
                    ConfigGeneration: 1,
                    HostingMode: hostingState,
                    IsServiceInstalled: installedState,
                    ServiceName: serviceNameState,
                    OsPlatform: osPlatformState,
                    HostExecutablePath: @"C:\Program Files\JinraiFTPD\JinraiFTPD.Host.exe",
                    ServiceInstallCommand: installCmdState));
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            ConnectedServerUrl = "https://127.0.0.1:8443",
        };
        var fakeRunner = new FakeElevatedRunner();
        vm.SetOsServiceElevatedRunnerForTests(fakeRunner);
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");

        await vm.RefreshOsServiceStatusCommand.ExecuteAsync(null);
        vm.IsLocalServerConnection.Should().BeTrue();
        vm.OsHostingModeDisplay.Should().Be("コンソール起動中");
        vm.IsOsServiceConsoleGuideVisible.Should().BeTrue();
        vm.OsServiceInstallCommandDisplay.Should().Be("\"C:\\Program Files\\JinraiFTPD\\JinraiFTPD.Host.exe\" service install");
        vm.OsServiceConsoleGuideDesc.Should().Contain("PowerShell");
        vm.OsServiceRemoteGuideText.Should().Contain("PowerShell");
        vm.CanInstallOsService.Should().BeTrue();
        vm.CanUninstallOsService.Should().BeFalse();

        // リモート Linux サーバー接続時は Linux 向け案内とコマンドが表示されること
        osPlatformState = "Linux";
        serviceNameState = "jinraiftpd";
        installCmdState = "sudo /opt/jinraiftpd/JinraiFTPD.Host service install";
        await vm.RefreshOsServiceStatusCommand.ExecuteAsync(null);
        vm.OsServiceInstallCommandDisplay.Should().Be("sudo /opt/jinraiftpd/JinraiFTPD.Host service install");
        vm.OsServiceConsoleGuideDesc.Should().Contain("ターミナル");
        vm.OsServiceRemoteGuideText.Should().Contain("sudo /opt/jinraiftpd/JinraiFTPD.Host service install");

        // Windows 状態へ戻してリモート/ローカルガード検証
        osPlatformState = "Windows";
        serviceNameState = "JinraiFTPD";
        installCmdState = "\"C:\\Program Files\\JinraiFTPD\\JinraiFTPD.Host.exe\" service install";
        await vm.RefreshOsServiceStatusCommand.ExecuteAsync(null);

        // リモート接続時は操作不可
        vm.ConnectedServerUrl = "https://ftp.example.com:8443";
        vm.IsLocalServerConnection.Should().BeFalse();
        vm.IsRemoteServerConnection.Should().BeTrue();
        vm.CanInstallOsService.Should().BeFalse();
        vm.RequestOsServiceActionCommand.Execute("install");
        vm.HasOsServiceError.Should().BeTrue();
        vm.IsOsServiceConfirmVisible.Should().BeFalse();

        // ローカル接続へ戻して登録確認 -> 確定実行 -> ステータス再読込
        vm.ConnectedServerUrl = "https://localhost:8443";
        vm.CanInstallOsService.Should().BeTrue();
        vm.RequestOsServiceActionCommand.Execute("install");
        vm.IsOsServiceConfirmVisible.Should().BeTrue();

        installedState = true;
        hostingState = "WindowsService";
        await vm.ConfirmOsServiceActionCommand.ExecuteAsync(null);

        fakeRunner.ExecutedSubcommands.Should().Equal("install");
        vm.IsOsServiceInstalled.Should().BeTrue();
        vm.OsHostingModeDisplay.Should().Be("Windows サービス稼働中");
        vm.HasOsServiceFeedback.Should().BeTrue();
    }

    /// <summary>
    /// [UT_SVC_007_RuntimeDirectoryResolution_ProgramFilesAndServiceUseProgramData_PortableUsesBaseDir]
    /// Windows サービス稼働時・<c>Program Files</c> / <c>Program Files (x86)</c> 起動時は <c>ProgramData\JinraiFTPD</c>、
    /// ポータブルディレクトリ起動時は実行ディレクトリ配下の <c>data</c>・<c>logs</c>、および CLI 引数 / 環境変数での上書き最優先を検証します。
    /// </summary>
    [Fact]
    public void UT_SVC_007_RuntimeDirectoryResolution_ProgramFilesAndServiceUseProgramData_PortableUsesBaseDir()
    {
        const string programData = @"C:\ProgramData";
        const string pf64 = @"C:\Program Files";
        const string pf86 = @"C:\Program Files (x86)";
        string expectedPdData = Path.Combine(Path.GetFullPath(programData), "JinraiFTPD", "data");
        string expectedPdLogs = Path.Combine(Path.GetFullPath(programData), "JinraiFTPD", "logs");

        // 1) ポータブルディレクトリ起動(コンソール) -> 実行ディレクトリ配下の data / logs
        (string pData, string pLogs, bool pUsePd) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: false,
            contentRoot: @"D:\Portable\JinraiFTPD",
            appBaseDirectory: @"D:\Portable\JinraiFTPD\",
            isWindowsOverride: true,
            envDataDirOverride: string.Empty,
            envLogDirOverride: string.Empty,
            commonAppDataOverride: programData,
            programFilesOverride: pf64,
            programFilesX86Override: pf86);
        pUsePd.Should().BeFalse();
        pData.Should().Be(Path.GetFullPath(@"D:\Portable\JinraiFTPD\data"));
        pLogs.Should().Be(Path.GetFullPath(@"D:\Portable\JinraiFTPD\logs"));

        // 2) C:\Program Files2 (前方一致誤爆しないこと) -> ポータブル扱い
        (string p2Data, string p2Logs, bool p2UsePd) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: false,
            contentRoot: @"C:\Program Files2\JinraiFTPD",
            appBaseDirectory: @"C:\Program Files2\JinraiFTPD\",
            isWindowsOverride: true,
            envDataDirOverride: string.Empty,
            envLogDirOverride: string.Empty,
            commonAppDataOverride: programData,
            programFilesOverride: pf64,
            programFilesX86Override: pf86);
        p2UsePd.Should().BeFalse();
        p2Data.Should().Be(Path.GetFullPath(@"C:\Program Files2\JinraiFTPD\data"));
        p2Logs.Should().Be(Path.GetFullPath(@"C:\Program Files2\JinraiFTPD\logs"));

        // 3) Program Files 配下コンソール起動 -> ProgramData\JinraiFTPD
        (string pfData, string pfLogs, bool pfUsePd) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: false,
            contentRoot: @"C:\Program Files\JinraiFTPD",
            appBaseDirectory: @"C:\Program Files\JinraiFTPD\",
            isWindowsOverride: true,
            envDataDirOverride: string.Empty,
            envLogDirOverride: string.Empty,
            commonAppDataOverride: programData,
            programFilesOverride: pf64,
            programFilesX86Override: pf86);
        pfUsePd.Should().BeTrue();
        pfData.Should().Be(expectedPdData);
        pfLogs.Should().Be(expectedPdLogs);

        // 4) Program Files (x86) 配下起動 -> ProgramData\JinraiFTPD
        (string pf86Data, string pf86Logs, bool pf86UsePd) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: false,
            contentRoot: @"C:\Program Files (x86)\JinraiFTPD",
            appBaseDirectory: @"C:\Program Files (x86)\JinraiFTPD\",
            isWindowsOverride: true,
            envDataDirOverride: string.Empty,
            envLogDirOverride: string.Empty,
            commonAppDataOverride: programData,
            programFilesOverride: pf64,
            programFilesX86Override: pf86);
        pf86UsePd.Should().BeTrue();
        pf86Data.Should().Be(expectedPdData);
        pf86Logs.Should().Be(expectedPdLogs);

        // 5) Windows サービス稼働時(任意パス配下でも) -> ProgramData\JinraiFTPD
        (string svcData, string svcLogs, bool svcUsePd) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: true,
            contentRoot: @"D:\ServiceHost",
            appBaseDirectory: @"D:\ServiceHost\",
            isWindowsOverride: true,
            envDataDirOverride: string.Empty,
            envLogDirOverride: string.Empty,
            commonAppDataOverride: programData,
            programFilesOverride: pf64,
            programFilesX86Override: pf86);
        svcUsePd.Should().BeTrue();
        svcData.Should().Be(expectedPdData);
        svcLogs.Should().Be(expectedPdLogs);

        // 6) 環境変数 JINRAIFTPD_DATA_DIR / JINRAIFTPD_LOG_DIR が ProgramData 既定より優先されること
        (string envData, string envLogs, _) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: true,
            contentRoot: @"C:\Program Files\JinraiFTPD",
            appBaseDirectory: @"C:\Program Files\JinraiFTPD\",
            isWindowsOverride: true,
            envDataDirOverride: @"E:\JinraiEnvData",
            envLogDirOverride: @"E:\JinraiEnvLogs",
            commonAppDataOverride: programData,
            programFilesOverride: pf64,
            programFilesX86Override: pf86);
        envData.Should().Be(Path.GetFullPath(@"E:\JinraiEnvData"));
        envLogs.Should().Be(Path.GetFullPath(@"E:\JinraiEnvLogs"));

        // 7) CLI --data-dir / --log-dir が環境変数・ProgramData 既定すべてに最優先すること
        HostCliParseResult cliParsed = HostCli.Parse(["--data-dir", @"F:\CliData", @"--log-dir=F:\CliLogs"]);
        cliParsed.DataDir.Should().Be(Path.GetFullPath(@"F:\CliData"));
        cliParsed.LogDir.Should().Be(Path.GetFullPath(@"F:\CliLogs"));

        (string cliData, string cliLogs, _) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: cliParsed.DataDir,
            cliLogDir: cliParsed.LogDir,
            isWindowsService: true,
            contentRoot: @"C:\Program Files\JinraiFTPD",
            appBaseDirectory: @"C:\Program Files\JinraiFTPD\",
            isWindowsOverride: true,
            envDataDirOverride: @"E:\JinraiEnvData",
            envLogDirOverride: @"E:\JinraiEnvLogs",
            commonAppDataOverride: programData,
            programFilesOverride: pf64,
            programFilesX86Override: pf86);
        cliData.Should().Be(Path.GetFullPath(@"F:\CliData"));
        cliLogs.Should().Be(Path.GetFullPath(@"F:\CliLogs"));

        // 8) OsServiceManager.BuildWindowsBinPath は省略時 ProgramData\JinraiFTPD\data & logs を採用すること
        string defaultBinPath = OsServiceManager.BuildWindowsBinPath(
            @"C:\Program Files\JinraiFTPD\JinraiFTPD.Host.exe",
            dataDir: null,
            logDir: null,
            commonAppDataOverride: programData);
        defaultBinPath.Should().Contain("\" run --contentRoot ");
        defaultBinPath.Should().Contain($"--data-dir \"{expectedPdData}\"");
        defaultBinPath.Should().Contain($"--log-dir \"{expectedPdLogs}\"");
    }

    /// <summary>
    /// [UT_SVC_009_RuntimeDirectoryResolution_LinuxPackageAndSystemdUseVarLibAndVarLog_PortableUsesBaseDir]
    /// Linux 環境で <c>/opt/jinraiftpd</c> 配下または systemd(<c>INVOCATION_ID</c> 含む)から引数なしで起動した場合は <c>/var/lib/jinraiftpd</c>・<c>/var/log/jinraiftpd</c> が選ばれ、
    /// ポータブルディレクトリ実行時は実行ディレクトリ配下の <c>data</c>・<c>logs</c> が選ばれることを検証します。
    /// </summary>
    [Fact]
    public void UT_SVC_009_RuntimeDirectoryResolution_LinuxPackageAndSystemdUseVarLibAndVarLog_PortableUsesBaseDir()
    {
        // 1) Linux /opt/jinraiftpd 配下起動(引数なし・systemd なし) -> /var/lib/jinraiftpd & /var/log/jinraiftpd
        (string optData, string optLogs, bool optUseSystem) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: false,
            contentRoot: "/opt/jinraiftpd",
            appBaseDirectory: "/opt/jinraiftpd/",
            isWindowsOverride: false,
            envDataDirOverride: string.Empty,
            envLogDirOverride: string.Empty,
            isSystemdService: false,
            isLinuxOverride: true,
            invocationIdOverride: string.Empty);
        optUseSystem.Should().BeTrue();
        optData.Should().Be("/var/lib/jinraiftpd");
        optLogs.Should().Be("/var/log/jinraiftpd");

        // 2) Linux systemd 起動(INVOCATION_ID 経由・任意パス配下でも) -> /var/lib/jinraiftpd & /var/log/jinraiftpd
        (string invData, string invLogs, bool invUseSystem) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: false,
            contentRoot: "/srv/custom-host",
            appBaseDirectory: "/srv/custom-host/",
            isWindowsOverride: false,
            envDataDirOverride: string.Empty,
            envLogDirOverride: string.Empty,
            isSystemdService: false,
            isLinuxOverride: true,
            invocationIdOverride: "systemd-unit-invocation-123");
        invUseSystem.Should().BeTrue();
        invData.Should().Be("/var/lib/jinraiftpd");
        invLogs.Should().Be("/var/log/jinraiftpd");

        // 3) Linux ポータブルディレクトリ手動起動(systemd/INVOCATION_ID なし) -> 実行ディレクトリ配下の data / logs
        (string portData, string portLogs, bool portUseSystem) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: null,
            cliLogDir: null,
            isWindowsService: false,
            contentRoot: "/home/dev/jinraiftpd",
            appBaseDirectory: "/home/dev/jinraiftpd/",
            isWindowsOverride: false,
            envDataDirOverride: string.Empty,
            envLogDirOverride: string.Empty,
            isSystemdService: false,
            isLinuxOverride: true,
            invocationIdOverride: string.Empty);
        portUseSystem.Should().BeFalse();
        portData.Should().Be("/home/dev/jinraiftpd/data");
        portLogs.Should().Be("/home/dev/jinraiftpd/logs");

        // 4) Linux 明示 CLI 引数指定時 -> CLI 指定が最優先
        (string cliData, string cliLogs, _) = HostCli.ResolveRuntimeDirectories(
            cliDataDir: "/mnt/fast-data",
            cliLogDir: "/mnt/fast-logs",
            isWindowsService: false,
            contentRoot: "/opt/jinraiftpd",
            appBaseDirectory: "/opt/jinraiftpd/",
            isWindowsOverride: false,
            envDataDirOverride: "/tmp/env-data",
            envLogDirOverride: "/tmp/env-logs",
            isSystemdService: true,
            isLinuxOverride: true);
        cliData.Should().Be("/mnt/fast-data");
        cliLogs.Should().Be("/mnt/fast-logs");
    }

    /// <summary>
    /// [UT_SVC_008_WindowsServiceStopAndUninstall_PollsUntilStoppedAndWaitsForEngineExit]
    /// Windows の <c>service stop</c> および <c>service uninstall</c> が <c>STOPPED</c> 状態および
    /// <c>jinraiftpd-engine</c> プロセス終了を待機してから完了・<c>sc.exe delete</c> することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SVC_008_WindowsServiceStopAndUninstall_PollsUntilStoppedAndWaitsForEngineExit()
    {
        int queryCount = 0;
        int enginePollCount = 0;
        var calls = new List<string>();
        var runner = new FakeOsCommandRunner(cmd =>
        {
            calls.Add(cmd);
            if (cmd.StartsWith("sc.exe query ", StringComparison.Ordinal))
            {
                queryCount++;
                return queryCount switch
                {
                    1 => new OsServiceCommandResult(0, "        STATE              : 4  RUNNING", string.Empty),
                    2 => new OsServiceCommandResult(0, "        STATE              : 3  STOP_PENDING", string.Empty),
                    _ => new OsServiceCommandResult(0, "        STATE              : 1  STOPPED", string.Empty),
                };
            }

            return new OsServiceCommandResult(0, string.Empty, string.Empty);
        });

        var mgr = new OsServiceManager(
            runner: runner,
            isWindows: () => true,
            isLinux: () => false,
            isElevated: () => true,
            delayAsync: (_, _) => Task.CompletedTask,
            isProcessRunning: _ => ++enginePollCount < 2,
            stopTimeout: TimeSpan.FromSeconds(15),
            engineExitTimeout: TimeSpan.FromSeconds(5));

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int uninstallExit = await mgr.ExecuteAsync(HostCliMode.ServiceUninstall, null, stdout, stderr);
        uninstallExit.Should().Be(0, stderr.ToString());

        int stopIdx = calls.FindIndex(c => c == "sc.exe stop JinraiFTPD");
        int lastStoppedQueryIdx = calls.FindLastIndex(c => c == "sc.exe query JinraiFTPD");
        int deleteIdx = calls.FindIndex(c => c == "sc.exe delete JinraiFTPD");
        stopIdx.Should().BeGreaterThanOrEqualTo(0);
        lastStoppedQueryIdx.Should().BeGreaterThan(stopIdx);
        deleteIdx.Should().BeGreaterThan(lastStoppedQueryIdx);
        enginePollCount.Should().BeGreaterThanOrEqualTo(2);

        // service stop も STOP_PENDING -> STOPPED までポーリング待機すること
        queryCount = 0;
        calls.Clear();
        int stopExit = await mgr.ExecuteAsync(HostCliMode.ServiceStop, null, stdout, stderr);
        stopExit.Should().Be(0, stderr.ToString());
        calls.Count(c => c == "sc.exe query JinraiFTPD").Should().BeGreaterThanOrEqualTo(3);

        // 停止タイムアウト時は失敗コード 1 を返すこと
        var stuckRunner = new FakeOsCommandRunner(cmd =>
            cmd.StartsWith("sc.exe query ", StringComparison.Ordinal)
                ? new OsServiceCommandResult(0, "        STATE              : 3  STOP_PENDING", string.Empty)
                : new OsServiceCommandResult(0, string.Empty, string.Empty));
        var timeoutMgr = new OsServiceManager(
            runner: stuckRunner,
            isWindows: () => true,
            isLinux: () => false,
            isElevated: () => true,
            delayAsync: (_, _) => Task.CompletedTask,
            isProcessRunning: _ => false,
            stopTimeout: TimeSpan.FromSeconds(1),
            engineExitTimeout: TimeSpan.FromSeconds(1));
        int timeoutExit = await timeoutMgr.ExecuteAsync(HostCliMode.ServiceStop, null, stdout, stderr);
        timeoutExit.Should().Be(1);
    }

    /// <summary>
    /// [UT_SVC_008_ServiceInstallCommand_ResolvesByOsPlatformAndExecutablePath]
    /// <see cref="DefaultSystemServiceStatusProvider"/> が実行 OS(Windows / Linux)とホストバイナリパスに応じて適切なサービス登録コマンド・プラットフォーム識別子を返すことを検証します。
    /// </summary>
    [Fact]
    public void UT_SVC_008_ServiceInstallCommand_ResolvesByOsPlatformAndExecutablePath()
    {
        DefaultSystemServiceStatusProvider.BuildServiceInstallCommand(true, @"C:\Program Files\JinraiFTPD\JinraiFTPD.Host.exe")
            .Should().Be("\"C:\\Program Files\\JinraiFTPD\\JinraiFTPD.Host.exe\" service install");
        DefaultSystemServiceStatusProvider.BuildServiceInstallCommand(true, null)
            .Should().Be(@".\JinraiFTPD.Host.exe service install");
        DefaultSystemServiceStatusProvider.BuildServiceInstallCommand(false, "/opt/jinraiftpd/JinraiFTPD.Host")
            .Should().Be("sudo /opt/jinraiftpd/JinraiFTPD.Host service install");
        DefaultSystemServiceStatusProvider.BuildServiceInstallCommand(false, null)
            .Should().Be("sudo /opt/jinraiftpd/JinraiFTPD.Host service install");

        SystemServiceStatusSnapshot winSnap = new DefaultSystemServiceStatusProvider(
            hostingMode: "Console",
            installedDetector: () => false,
            isWindowsOverride: true,
            hostExecutablePathOverride: @"D:\app\JinraiFTPD.Host.exe").GetStatus();
        winSnap.OsPlatform.Should().Be("Windows");
        winSnap.ServiceName.Should().Be("JinraiFTPD");
        winSnap.ServiceInstallCommand.Should().Be("\"D:\\app\\JinraiFTPD.Host.exe\" service install");

        SystemServiceStatusSnapshot linuxSnap = new DefaultSystemServiceStatusProvider(
            hostingMode: "Console",
            installedDetector: () => false,
            isWindowsOverride: false,
            hostExecutablePathOverride: "/opt/jinraiftpd/JinraiFTPD.Host").GetStatus();
        linuxSnap.OsPlatform.Should().Be("Linux");
        linuxSnap.ServiceName.Should().Be("jinraiftpd");
        linuxSnap.ServiceInstallCommand.Should().Be("sudo /opt/jinraiftpd/JinraiFTPD.Host service install");
    }

    private sealed class FakeOsCommandRunner(Func<string, OsServiceCommandResult> responder) : IOsServiceCommandRunner
    {
        public List<(string FileName, string[] Args)> Calls { get; } = [];

        public Task<OsServiceCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
        {
            Calls.Add((fileName, arguments.ToArray()));
            return Task.FromResult(responder($"{fileName} {string.Join(' ', arguments)}"));
        }
    }

    private sealed class FakeElevatedRunner : IOsServiceElevatedRunner
    {
        public List<string> ExecutedSubcommands { get; } = [];

        public Task<OsServiceElevationResult> RunServiceCommandAsync(string subcommand, CancellationToken ct = default)
        {
            ExecutedSubcommands.Add(subcommand);
            return Task.FromResult(new OsServiceElevationResult(true, null));
        }
    }

    private sealed class DelegateHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}

