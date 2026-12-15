// ============================================================================
// ファイル名 : SetupWizardAndPortCheckTests.cs
// 機能概要   : setup サブコマンド(対話/非対話)・server-config.json 優先順位・空きポート検査・--start-mode・Desktop ポート自動追従の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-15
// ============================================================================

using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using JinraiFTPD.Core.Configuration;
using JinraiFTPD.Core.Network;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Persistence;

namespace JinraiFTPD.UnitTests.Host;

/// <summary>
/// [SetupWizardAndPortCheckTests] Windows / Linux 共通の初回セットアップ基盤（<c>setup</c>・<c>server-config.json</c>・空きポートチェック・<c>--start-mode</c>・Desktop ポート追従）を検証します。
/// </summary>
public sealed class SetupWizardAndPortCheckTests
{
    /// <summary>
    /// [UT_SETUP_001_NonInteractiveSetup_SavesValidConfigAndRejectsInvalidPorts]
    /// <c>setup --non-interactive</c> が妥当なポート構成を <c>server-config.json</c> へ保存し、不正値（範囲外・重複・PASV逆転・PASV重複）を拒否して終了コード 1 を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SETUP_001_NonInteractiveSetup_SavesValidConfigAndRejectsInvalidPorts()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-setup-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            HostCliParseResult parsed = HostCli.Parse(
            [
                "setup",
                "--non-interactive",
                "--ftp-port", "2121",
                "--ftps-port", "9900",
                "--mgmt-port", "9443",
                "--pasv-min", "51000",
                "--pasv-max", "51100",
                "--data-dir", tempDir,
            ]);
            parsed.Mode.Should().Be(HostCliMode.Setup);
            parsed.NonInteractive.Should().BeTrue();
            parsed.FtpPort.Should().Be(2121);
            parsed.ImplicitFtpsPort.Should().Be(9900);
            parsed.ManagementPort.Should().Be(9443);
            parsed.PasvMinPort.Should().Be(51000);
            parsed.PasvMaxPort.Should().Be(51100);

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await HostCli.ExecuteAsync(
                parsed,
                DatabaseProvider.Sqlite,
                "Data Source=:memory:",
                stdout: stdout,
                stderr: stderr);
            exit.Should().Be(0, stderr.ToString());
            stderr.ToString().Should().BeEmpty();
            stdout.ToString().Should().Contain("https://localhost:9443/");

            string cfgPath = Path.Combine(tempDir, ServerPortConfigStore.FileName);
            File.Exists(cfgPath).Should().BeTrue();
            ServerPortConfigStore.TryLoad(cfgPath, out ServerPortConfig? loaded).Should().BeTrue();
            loaded.Should().NotBeNull();
            loaded!.FtpPort.Should().Be(2121);
            loaded.ImplicitFtpsPort.Should().Be(9900);
            loaded.ManagementPort.Should().Be(9443);
            loaded.PasvMinPort.Should().Be(51000);
            loaded.PasvMaxPort.Should().Be(51100);

            // 1) 重複ポート -> exit 1 & 既存設定を壊さない
            HostCliParseResult dupParsed = HostCli.Parse(
            [
                "setup",
                "--non-interactive",
                "--ftp-port", "8443",
                "--mgmt-port", "8443",
                "--data-dir", tempDir,
            ]);
            using var errDup = new StringWriter();
            int dupExit = await HostCli.ExecuteAsync(
                dupParsed,
                DatabaseProvider.Sqlite,
                "Data Source=:memory:",
                stdout: TextWriter.Null,
                stderr: errDup);
            dupExit.Should().Be(1);
            errDup.ToString().Should().Contain("重複");

            // 2) PASV 範囲逆転 -> exit 1
            HostCliParseResult revPasv = HostCli.Parse(
            [
                "setup",
                "--non-interactive",
                "--pasv-min", "50200",
                "--pasv-max", "50100",
                "--data-dir", tempDir,
            ]);
            using var errRev = new StringWriter();
            int revExit = await HostCli.ExecuteAsync(
                revPasv,
                DatabaseProvider.Sqlite,
                "Data Source=:memory:",
                stdout: TextWriter.Null,
                stderr: errRev);
            revExit.Should().Be(1);
            errRev.ToString().Should().Contain("最小ポートは最大ポート以下");

            // 3) PASV 範囲に管理ポートが含まれる場合 -> exit 1
            HostCliParseResult overlapPasv = HostCli.Parse(
            [
                "setup",
                "--non-interactive",
                "--mgmt-port", "51050",
                "--pasv-min", "51000",
                "--pasv-max", "51100",
                "--data-dir", tempDir,
            ]);
            using var errOverlap = new StringWriter();
            int overlapExit = await HostCli.ExecuteAsync(
                overlapPasv,
                DatabaseProvider.Sqlite,
                "Data Source=:memory:",
                stdout: TextWriter.Null,
                stderr: errOverlap);
            overlapExit.Should().Be(1);
            errOverlap.ToString().Should().Contain("PASV ポート範囲");

            // 4) 範囲外ポートは Parse 段階で Error
            HostCli.Parse(["setup", "--non-interactive", "--ftp-port", "70000"]).Mode.Should().Be(HostCliMode.Error);
            HostCli.Parse(["setup", "--non-interactive", "--ftp-port", "0"]).Mode.Should().Be(HostCliMode.Error);

            // 既存設定が保たれていること
            ServerPortConfigStore.TryLoad(cfgPath, out ServerPortConfig? stillLoaded).Should().BeTrue();
            stillLoaded!.ManagementPort.Should().Be(9443);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_SETUP_002_ServerPortConfigResolution_FollowsCliEnvFileAppSettingsPriority]
    /// 起動時ポート設定の優先順位（CLI &gt; 環境変数 &gt; <c>server-config.json</c> &gt; <c>appsettings.json</c> &gt; 既定値）および OS 別設定パス解決を検証します。
    /// </summary>
    [Fact]
    public void UT_SETUP_002_ServerPortConfigResolution_FollowsCliEnvFileAppSettingsPriority()
    {
        var appDefaults = new ServerPortConfig(2100, 9901, 8444, 52000, 52100);
        var fileConfig = new ServerPortConfig(2121, 9902, 9443, 51000, 51100);

        // 1) appsettings のみ
        ServerPortResolutionResult rApp = ServerPortConfigStore.ResolveWithPriority(
            appSettingsDefaults: appDefaults,
            getEnv: _ => null);
        rApp.Config.Should().Be(appDefaults);
        rApp.HasExplicitManagementPortOverride.Should().BeFalse();
        rApp.LoadedFromServerConfigFile.Should().BeFalse();

        // 2) server-config.json が appsettings より優先
        ServerPortResolutionResult rFile = ServerPortConfigStore.ResolveWithPriority(
            fileConfig: fileConfig,
            appSettingsDefaults: appDefaults,
            serverConfigFilePath: @"C:\ProgramData\JinraiFTPD\data\server-config.json",
            getEnv: _ => null);
        rFile.Config.Should().Be(fileConfig);
        rFile.LoadedFromServerConfigFile.Should().BeTrue();
        rFile.HasExplicitManagementPortOverride.Should().BeFalse();

        // 3) 環境変数が server-config.json より優先され、CLI 引数が環境変数より優先される
        ServerPortResolutionResult rCliEnv = ServerPortConfigStore.ResolveWithPriority(
            cliFtpPort: 2221,
            cliManagementPort: 10443,
            fileConfig: fileConfig,
            appSettingsDefaults: appDefaults,
            getEnv: key => key switch
            {
                "JINRAIFTPD_FTP_PORT" => "3333",
                "JINRAIFTPD_MANAGEMENT_PORT" => "9999",
                "JINRAIFTPD_IMPLICIT_FTPS_PORT" => "9990",
                "JINRAIFTPD_PASV_START" => "53000",
                "JINRAIFTPD_PASV_END" => "53050",
                _ => null,
            });
        rCliEnv.Config.FtpPort.Should().Be(2221);
        rCliEnv.Config.ManagementPort.Should().Be(10443);
        rCliEnv.Config.ImplicitFtpsPort.Should().Be(9990);
        rCliEnv.Config.PasvMinPort.Should().Be(53000);
        rCliEnv.Config.PasvMaxPort.Should().Be(53050);
        rCliEnv.HasExplicitManagementPortOverride.Should().BeTrue();

        // 4) server-config.json の OS 別パス解決
        string winPdPath = HostCli.ResolveServerConfigPath(
            cliDataDir: null,
            effectiveDataDir: @"C:\ProgramData\JinraiFTPD\data",
            isWindowsService: true,
            isSystemdService: false,
            appBaseDirectory: @"C:\Program Files\JinraiFTPD\",
            isWindowsOverride: true,
            isLinuxOverride: false,
            envDataDirOverride: string.Empty,
            commonAppDataOverride: @"C:\ProgramData");
        winPdPath.Should().Be(Path.Combine(Path.GetFullPath(@"C:\ProgramData"), "JinraiFTPD", "data", "server-config.json"));

        string linuxPkgPath = HostCli.ResolveServerConfigPath(
            cliDataDir: null,
            effectiveDataDir: "/var/lib/jinraiftpd",
            isWindowsService: false,
            isSystemdService: true,
            appBaseDirectory: "/opt/jinraiftpd/",
            isWindowsOverride: false,
            isLinuxOverride: true,
            envDataDirOverride: string.Empty);
        linuxPkgPath.Should().Be("/etc/jinraiftpd/server-config.json");

        string portablePath = HostCli.ResolveServerConfigPath(
            cliDataDir: null,
            effectiveDataDir: @"D:\Portable\JinraiFTPD\data",
            isWindowsService: false,
            isSystemdService: false,
            appBaseDirectory: @"D:\Portable\JinraiFTPD\",
            isWindowsOverride: true,
            isLinuxOverride: false,
            envDataDirOverride: string.Empty);
        portablePath.Should().Be(Path.GetFullPath(@"D:\Portable\JinraiFTPD\data\server-config.json"));
    }

    /// <summary>
    /// [UT_SETUP_003_TcpPortAvailabilityChecker_DetectsBoundPortAndFreeAfterStop]
    /// <see cref="TcpPortAvailabilityChecker"/> が一時バインド中ポートを使用中と判定し、停止・解放後は空きと判定することを検証します。
    /// </summary>
    [Fact]
    public void UT_SETUP_003_TcpPortAvailabilityChecker_DetectsBoundPortAndFreeAfterStop()
    {
        var checker = new TcpPortAvailabilityChecker();
        checker.CheckPort(0).IsAvailable.Should().BeFalse();
        checker.CheckPort(70000).IsAvailable.Should().BeFalse();

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        PortCheckResult busyLoopback = checker.CheckPort(port, IPAddress.Loopback);
        busyLoopback.IsAvailable.Should().BeFalse();
        busyLoopback.Reason.Should().NotBeNullOrWhiteSpace();

        PortCheckResult busyAny = checker.CheckPort(port);
        busyAny.IsAvailable.Should().BeFalse();

        listener.Stop();

        PortCheckResult freed = checker.CheckPort(port, IPAddress.Loopback);
        freed.IsAvailable.Should().BeTrue();
    }

    /// <summary>
    /// [UT_SETUP_004_InteractiveSetup_RePromptsOnBusyPortAndOffersSystemdEnableOnLinux]
    /// 対話モード <c>setup</c> で使用中ポート時の再入力・ユーザー承認続行が動作し、Linux systemd 環境では <c>systemctl enable --now jinraiftpd</c> を実行することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SETUP_004_InteractiveSetup_RePromptsOnBusyPortAndOffersSystemdEnableOnLinux()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-interactive-setup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfgPath = Path.Combine(tempDir, "server-config.json");
            var fakeChecker = new StubPortChecker(port => port switch
            {
                21 => new PortCheckResult(21, false, "使用中テスト"),
                8443 => new PortCheckResult(8443, false, "競合テスト"),
                _ => new PortCheckResult(port, true),
            });

            var runnerCalls = new List<(string File, string[] Args)>();
            var fakeRunner = new StubCommandRunner((file, args) =>
            {
                runnerCalls.Add((file, args.ToArray()));
                return new OsServiceCommandResult(0, string.Empty, string.Empty);
            });

            // シーケンス:
            // 1) FTP 21(使用中) -> 変更しますか? Y -> 2121
            // 2) FTPS Enter(990)
            // 3) Mgmt 8443(使用中) -> 変更しますか? n (続行)
            // 4) PASV min 51000, PASV max 51200
            // 5) systemd enable --now? Y
            var answers = new Queue<string?>(
            [
                "21",
                "Y",
                "2121",
                "",
                "8443",
                "n",
                "51000",
                "51200",
                "Y",
            ]);

            var handler = new SetupCommandHandler(
                portChecker: fakeChecker,
                serviceCommandRunner: fakeRunner,
                isLinux: () => true,
                isSystemdAvailable: () => true);

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await handler.ExecuteAsync(
                new HostCliParseResult(HostCliMode.Setup),
                cfgPath,
                stdout,
                stderr,
                _ => answers.Count > 0 ? answers.Dequeue() : string.Empty);

            exit.Should().Be(0, stderr.ToString());
            ServerPortConfigStore.TryLoad(cfgPath, out ServerPortConfig? saved).Should().BeTrue();
            saved!.FtpPort.Should().Be(2121);
            saved.ImplicitFtpsPort.Should().Be(990);
            saved.ManagementPort.Should().Be(8443);
            saved.PasvMinPort.Should().Be(51000);
            saved.PasvMaxPort.Should().Be(51200);

            runnerCalls.Should().ContainSingle(c =>
                c.File == "systemctl"
                && c.Args.SequenceEqual(new[] { "enable", "--now", "jinraiftpd" }));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_SETUP_005_ServiceInstallStartMode_ParsesAutoAndManualAndPassesToScAndSystemd]
    /// <c>service install --start-mode auto|manual</c> の引数パース、不正値の拒否、および Windows <c>sc.exe</c> / Linux <c>systemctl</c> 呼び出し分岐を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SETUP_005_ServiceInstallStartMode_ParsesAutoAndManualAndPassesToScAndSystemd()
    {
        HostCli.Parse(["service", "install"]).StartMode.Should().Be(ServiceStartMode.Auto);
        HostCli.Parse(["service", "install", "--start-mode", "auto"]).StartMode.Should().Be(ServiceStartMode.Auto);
        HostCli.Parse(["service", "install", "--start-mode", "manual"]).StartMode.Should().Be(ServiceStartMode.Manual);
        HostCli.Parse(["service", "install", "--start-mode=manual"]).StartMode.Should().Be(ServiceStartMode.Manual);
        HostCli.Parse(["service", "install", "--start-mode", "invalid"]).Mode.Should().Be(HostCliMode.Error);
        HostCli.Parse(["service", "install", "--start-mode"]).Mode.Should().Be(HostCliMode.Error);

        // Windows Manual -> sc.exe start= demand
        var winCalls = new List<string[]>();
        var winRunner = new StubCommandRunner((file, args) =>
        {
            if (file == "sc.exe")
            {
                winCalls.Add(args.ToArray());
                if (args.Count > 0 && args[0] == "query")
                {
                    return new OsServiceCommandResult(1060, string.Empty, "does not exist");
                }
            }

            return new OsServiceCommandResult(0, string.Empty, string.Empty);
        });
        var winMgr = new OsServiceManager(
            runner: winRunner,
            isWindows: () => true,
            isLinux: () => false,
            isElevated: () => true,
            hostExecutableResolver: () => @"C:\Program Files\JinraiFTPD\JinraiFTPD.Host.exe");

        using var outWin = new StringWriter();
        using var errWin = new StringWriter();
        int winManualCode = await winMgr.ExecuteAsync(
            HostCliMode.ServiceInstall,
            dataDir: @"C:\ProgramData\JinraiFTPD\data",
            stdout: outWin,
            stderr: errWin,
            startMode: ServiceStartMode.Manual);
        winManualCode.Should().Be(0, errWin.ToString());
        winCalls.Should().Contain(a => a.Length >= 8 && a[0] == "create" && a.Contains("demand"));

        winCalls.Clear();
        int winAutoCode = await winMgr.ExecuteAsync(
            HostCliMode.ServiceInstall,
            dataDir: @"C:\ProgramData\JinraiFTPD\data",
            stdout: outWin,
            stderr: errWin,
            startMode: ServiceStartMode.Auto);
        winAutoCode.Should().Be(0);
        winCalls.Should().Contain(a => a.Length >= 8 && a[0] == "create" && a.Contains("auto"));

        // Linux Manual -> systemctl enable を呼ばず disable のみ
        var linuxCalls = new List<string[]>();
        var linuxRunner = new StubCommandRunner((file, args) =>
        {
            if (file == "systemctl")
            {
                linuxCalls.Add(args.ToArray());
            }

            return new OsServiceCommandResult(0, string.Empty, string.Empty);
        });
        var linuxMgr = new OsServiceManager(
            runner: linuxRunner,
            isWindows: () => false,
            isLinux: () => true,
            isElevated: () => true,
            hostExecutableResolver: () => "/opt/jinraiftpd/JinraiFTPD.Host",
            writeAllTextLf: (_, _) => { });

        int linuxManualCode = await linuxMgr.ExecuteAsync(
            HostCliMode.ServiceInstall,
            dataDir: null,
            stdout: outWin,
            stderr: errWin,
            startMode: ServiceStartMode.Manual);
        linuxManualCode.Should().Be(0);
        linuxCalls.Should().NotContain(a => a.SequenceEqual(new[] { "enable", "jinraiftpd" }));
        linuxCalls.Should().Contain(a => a.SequenceEqual(new[] { "disable", "jinraiftpd" }));
    }

    /// <summary>
    /// [UT_SETUP_006_DesktopSettingsStore_FollowsServerConfigManagementPort]
    /// <see cref="DesktopSettingsStore"/> が <c>server-config.json</c> の <c>ManagementPort</c> を読み込み
    /// <c>https://localhost:&lt;ManagementPort&gt;</c> を既定 URL として解決し、未存在時は既定 URL へフォールバックすることを検証します。
    /// </summary>
    [Fact]
    public void UT_SETUP_006_DesktopSettingsStore_FollowsServerConfigManagementPort()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-desktop-port-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfgPath = Path.Combine(tempDir, ServerPortConfigStore.FileName);
            DesktopSettingsStore.ResolveDefaultLocalServerUrl([cfgPath])
                .Should().Be(DesktopSettingsStore.DefaultServerUrl);

            ServerPortConfigStore.Save(cfgPath, new ServerPortConfig(2121, 9900, 9443, 51000, 51100));
            DesktopSettingsStore.ResolveDefaultLocalServerUrl([cfgPath])
                .Should().Be("https://localhost:9443");

            var store = new DesktopSettingsStore(
                filePath: Path.Combine(tempDir, "desktop-settings.json"),
                serverConfigCandidatePaths: [cfgPath]);
            store.GetDefaultLocalServerUrl().Should().Be("https://localhost:9443");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_SETUP_007_ConsolePortConflictGuidance_SuggestsSetupWhenConfigMissing]
    /// <c>server-config.json</c> 未作成時のコンソール起動ポート競合エラーメッセージに <c>setup</c> 実行案内が含まれることを検証します。
    /// </summary>
    [Fact]
    public void UT_SETUP_007_ConsolePortConflictGuidance_SuggestsSetupWhenConfigMissing()
    {
        string winMsg = HostCli.FormatConsolePortConflictGuidance(false, "Address already in use", isWindows: true);
        winMsg.Should().Contain("JinraiFTPD.Host.exe setup");

        string linuxMsg = HostCli.FormatConsolePortConflictGuidance(false, "Address already in use", isWindows: false);
        linuxMsg.Should().Contain("JinraiFTPD.Host setup");
    }

    /// <summary>
    /// [UT_SETUP_008_LinuxServerConfigFallback_LoadsEtcConfigWhenDataDirHasNoConfig]
    /// Linux systemd 経由で <c>--data-dir /var/lib/jinraiftpd</c> が渡された際、同ディレクトリに <c>server-config.json</c> が存在しなければ
    /// <c>/etc/jinraiftpd/server-config.json</c> へフォールバックし、ローカル設定が存在する場合はローカル側を優先することを検証します。
    /// </summary>
    [Fact]
    public void UT_SETUP_008_LinuxServerConfigFallback_LoadsEtcConfigWhenDataDirHasNoConfig()
    {
        // 1) --data-dir /var/lib/jinraiftpd 配下に設定がなく /etc/jinraiftpd/server-config.json がある場合 -> /etc 側を参照
        string fallbackPath = HostCli.ResolveServerConfigPathForLoad(
            cliDataDir: "/var/lib/jinraiftpd",
            effectiveDataDir: "/var/lib/jinraiftpd",
            isWindowsService: false,
            isSystemdService: true,
            appBaseDirectory: "/opt/jinraiftpd/",
            isWindowsOverride: false,
            isLinuxOverride: true,
            envDataDirOverride: string.Empty,
            fileExistsOverride: p => string.Equals(p, "/etc/jinraiftpd/server-config.json", StringComparison.Ordinal));
        fallbackPath.Should().Be("/etc/jinraiftpd/server-config.json");

        // 2) --data-dir 配下に直接 server-config.json がある場合 -> --data-dir 配下を優先
        string dataDirPreferred = HostCli.ResolveServerConfigPathForLoad(
            cliDataDir: "/var/lib/jinraiftpd",
            effectiveDataDir: "/var/lib/jinraiftpd",
            isWindowsService: false,
            isSystemdService: true,
            appBaseDirectory: "/opt/jinraiftpd/",
            isWindowsOverride: false,
            isLinuxOverride: true,
            envDataDirOverride: string.Empty,
            fileExistsOverride: p => p is "/var/lib/jinraiftpd/server-config.json" or "/etc/jinraiftpd/server-config.json");
        dataDirPreferred.Should().Be("/var/lib/jinraiftpd/server-config.json");

        // 3) ポータブル Linux 起動でローカル ./data/server-config.json がある場合 -> ローカル側を優先
        string portablePreferred = HostCli.ResolveServerConfigPathForLoad(
            cliDataDir: null,
            effectiveDataDir: "/home/dev/jinraiftpd/data",
            isWindowsService: false,
            isSystemdService: false,
            appBaseDirectory: "/home/dev/jinraiftpd/",
            isWindowsOverride: false,
            isLinuxOverride: true,
            envDataDirOverride: string.Empty,
            invocationIdOverride: string.Empty,
            fileExistsOverride: p => p is "/home/dev/jinraiftpd/data/server-config.json" or "/etc/jinraiftpd/server-config.json");
        portablePreferred.Should().Be("/home/dev/jinraiftpd/data/server-config.json");

        // 4) Linux INVOCATION_ID あり・--data-dir 未指定 -> 直接 /etc/jinraiftpd/server-config.json を返すこと
        string systemdDefault = HostCli.ResolveServerConfigPathForLoad(
            cliDataDir: null,
            effectiveDataDir: "/var/lib/jinraiftpd",
            isWindowsService: false,
            isSystemdService: false,
            appBaseDirectory: "/srv/jinraiftpd/",
            isWindowsOverride: false,
            isLinuxOverride: true,
            envDataDirOverride: string.Empty,
            invocationIdOverride: "inv-42",
            fileExistsOverride: _ => false);
        systemdDefault.Should().Be("/etc/jinraiftpd/server-config.json");
    }

    private sealed class StubPortChecker(Func<int, PortCheckResult> checkFunc) : IPortAvailabilityChecker
    {
        public PortCheckResult CheckPort(int port, IPAddress? bindAddress = null) => checkFunc(port);
    }

    private sealed class StubCommandRunner(Func<string, IReadOnlyList<string>, OsServiceCommandResult> handler) : IOsServiceCommandRunner
    {
        public Task<OsServiceCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
            => Task.FromResult(handler(fileName, arguments));
    }
}

