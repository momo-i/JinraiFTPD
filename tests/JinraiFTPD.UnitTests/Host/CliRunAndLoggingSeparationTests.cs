// ============================================================================
// ファイル名 : CliRunAndLoggingSeparationTests.cs
// 機能概要   : OS 別ヘルプ表示・オンラインドキュメント URL・run/start 引数・バックグラウンド引数・コンソール出力分離の単体テスト
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api.Logging;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Host;

/// <summary>
/// [CliRunAndLoggingSeparationTests] v1.10.1 の CLI 表示名・起動サブコマンド制御・コンソールログ分離を検証します。
/// </summary>
public sealed class CliRunAndLoggingSeparationTests
{
    /// <summary>
    /// [UT_CLI_RUN_001_FormatUsage_UsesOsSpecificExecutableNameAndIncludesOnlineDocsUrl]
    /// すべてのヘルプトピックが OS に応じた実行ファイル名（Windows: .exe あり / Linux: .exe なし）とオンラインマニュアル URL を含むことを検証します。
    /// </summary>
    [Fact]
    public void UT_CLI_RUN_001_FormatUsage_UsesOsSpecificExecutableNameAndIncludesOnlineDocsUrl()
    {
        HostCli.GetExecutableDisplayName(isWindowsOverride: true).Should().Be("JinraiFTPD.Host.exe");
        HostCli.GetExecutableDisplayName(isWindowsOverride: false).Should().Be("JinraiFTPD.Host");

        foreach (HostCliHelpTopic topic in Enum.GetValues<HostCliHelpTopic>())
        {
            string winUsage = HostCli.FormatUsage(topic, isWindowsOverride: true);
            winUsage.Should().Contain("JinraiFTPD.Host.exe");
            winUsage.Should().Contain("Documentation:");
            winUsage.Should().Contain(LocalDocsService.OnlineDocsUrl);

            string linuxUsage = HostCli.FormatUsage(topic, isWindowsOverride: false);
            linuxUsage.Should().Contain("JinraiFTPD.Host");
            linuxUsage.Should().NotContain("JinraiFTPD.Host.exe");
            linuxUsage.Should().Contain("Documentation:");
            linuxUsage.Should().Contain(LocalDocsService.OnlineDocsUrl);
        }
    }

    /// <summary>
    /// [UT_CLI_RUN_002_NoArgsConsoleReturnsExit1_OsServiceAndNotifySocketAllowBackwardCompatibleRun]
    /// 非サービス起動時の引数なし終了コード 1 / stderr Usage 出力、および systemd (INVOCATION_ID / NOTIFY_SOCKET)・Windows サービスでの後方互換起動判定を検証します。
    /// </summary>
    [Fact]
    public async Task UT_CLI_RUN_002_NoArgsConsoleReturnsExit1_OsServiceAndNotifySocketAllowBackwardCompatibleRun()
    {
        HostCliParseResult consoleNoArgs = HostCli.Parse([], isOsServiceHost: false);
        consoleNoArgs.Mode.Should().Be(HostCliMode.Error);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await HostCli.ExecuteAsync(
            consoleNoArgs,
            DatabaseProvider.Sqlite,
            "Data Source=:memory:",
            stdout: stdout,
            stderr: stderr);

        exitCode.Should().Be(1);
        stdout.ToString().Should().BeEmpty();
        stderr.ToString().Should().Contain("run");
        stderr.ToString().Should().Contain("start");
        stderr.ToString().Should().Contain(LocalDocsService.OnlineDocsUrl);

        HostCli.IsSystemdInvocation(isSystemdService: false, invocationIdOverride: "", notifySocketOverride: "").Should().BeFalse();
        HostCli.IsSystemdInvocation(isSystemdService: false, invocationIdOverride: "inv-1", notifySocketOverride: "").Should().BeTrue();
        HostCli.IsSystemdInvocation(isSystemdService: false, invocationIdOverride: "", notifySocketOverride: "/run/systemd/notify").Should().BeTrue();
        HostCli.IsOsServiceHost(isWindowsService: false, isSystemdService: false, invocationIdOverride: "", notifySocketOverride: "/run/systemd/notify").Should().BeTrue();
        HostCli.IsOsServiceHost(isWindowsService: true, isSystemdService: false, invocationIdOverride: "", notifySocketOverride: "").Should().BeTrue();

        HostCli.Parse([], isOsServiceHost: true).Mode.Should().Be(HostCliMode.RunServer);
    }

    /// <summary>
    /// [UT_CLI_RUN_003_RunAndStartSubcommands_ParseModesRejectConflictsAndBuildDetachedChildArgs]
    /// <c>run</c>（既定フォアグラウンド）・<c>run --background</c> / <c>-b</c>・<c>start</c> の解析、競合オプション拒否、ヘルプ、および子プロセス引数構築を検証します。
    /// </summary>
    [Fact]
    public void UT_CLI_RUN_003_RunAndStartSubcommands_ParseModesRejectConflictsAndBuildDetachedChildArgs()
    {
        HostCliParseResult runDefault = HostCli.Parse(["run"]);
        runDefault.Mode.Should().Be(HostCliMode.RunServer);
        runDefault.RunInBackground.Should().BeFalse();

        HostCliParseResult runFg = HostCli.Parse(["run", "--foreground", "--ftp-port", "2121"]);
        runFg.Mode.Should().Be(HostCliMode.RunServer);
        runFg.RunInBackground.Should().BeFalse();
        runFg.FtpPort.Should().Be(2121);

        HostCliParseResult runBg = HostCli.Parse(["run", "--background", "--data-dir", "data1", "--log-dir", "logs1", "--allow-root"]);
        runBg.Mode.Should().Be(HostCliMode.RunServer);
        runBg.RunInBackground.Should().BeTrue();
        runBg.AllowRoot.Should().BeTrue();

        HostCliParseResult runShortBg = HostCli.Parse(["run", "-b"]);
        runShortBg.Mode.Should().Be(HostCliMode.RunServer);
        runShortBg.RunInBackground.Should().BeTrue();

        HostCliParseResult startAlias = HostCli.Parse(["start", "--mgmt-port=9443"]);
        startAlias.Mode.Should().Be(HostCliMode.RunServer);
        startAlias.RunInBackground.Should().BeTrue();
        startAlias.ManagementPort.Should().Be(9443);

        HostCli.Parse(["run", "--foreground", "--background"]).Mode.Should().Be(HostCliMode.Error);
        HostCli.Parse(["run", "--foreground", "-b"]).Mode.Should().Be(HostCliMode.Error);
        HostCli.Parse(["start", "--foreground"]).Mode.Should().Be(HostCliMode.Error);

        HostCli.Parse(["run", "--help"]).HelpTopic.Should().Be(HostCliHelpTopic.Run);
        HostCli.Parse(["start", "-h"]).HelpTopic.Should().Be(HostCliHelpTopic.Run);
        HostCli.Parse(["help", "run"]).HelpTopic.Should().Be(HostCliHelpTopic.Run);
        HostCli.Parse(["help", "start"]).HelpTopic.Should().Be(HostCliHelpTopic.Run);

        IReadOnlyList<string> childArgs = HostBackgroundLauncher.BuildChildArguments(runBg with
        {
            FtpPort = 2121,
            ImplicitFtpsPort = 9990,
            ManagementPort = 8444,
            PasvMinPort = 51000,
            PasvMaxPort = 51010,
        });
        childArgs.Should().ContainInOrder("run", "--foreground");
        childArgs.Should().Contain("--data-dir");
        childArgs.Should().Contain("--log-dir");
        childArgs.Should().Contain("--allow-root");
        childArgs.Should().ContainInOrder("--ftp-port", "2121");
        childArgs.Should().ContainInOrder("--ftps-port", "9990");
        childArgs.Should().ContainInOrder("--mgmt-port", "8444");
        childArgs.Should().ContainInOrder("--pasv-min", "51000");
        childArgs.Should().ContainInOrder("--pasv-max", "51010");
        childArgs.Should().NotContain("--background");
        childArgs.Should().NotContain("-b");

        HostBackgroundLauncher.IsBackgroundChildProcess("1").Should().BeTrue();
        HostBackgroundLauncher.IsBackgroundChildProcess("true").Should().BeTrue();
        HostBackgroundLauncher.IsBackgroundChildProcess("").Should().BeFalse();
        HostBackgroundLauncher.GetPidFilePath("my-data").Should().EndWith(HostBackgroundLauncher.PidFileName);
    }

    /// <summary>
    /// [UT_LOGCFG_004_ConfigureHostConsoleLogging_RestrictsToWarningAndStderrWhenEnabled]
    /// <see cref="HostEventLogConfigurator.ConfigureHostConsoleLogging"/> が有効時に <c>ConsoleLoggerProvider</c> の出力下限を Warning かつ
    /// 標準エラー閾値を Warning へ設定し、無効時はフィルターを追加しないことを検証します。
    /// </summary>
    [Fact]
    public void UT_LOGCFG_004_ConfigureHostConsoleLogging_RestrictsToWarningAndStderrWhenEnabled()
    {
        var unrestrictedServices = new ServiceCollection();
        unrestrictedServices.AddLogging(b => b.ConfigureHostConsoleLogging(restrictToWarningsAndErrors: false));
        using ServiceProvider unrestrictedSp = unrestrictedServices.BuildServiceProvider();
        LoggerFilterOptions unrestrictedFilter = unrestrictedSp.GetRequiredService<IOptions<LoggerFilterOptions>>().Value;
        unrestrictedFilter.Rules.Should().BeEmpty();

        var restrictedServices = new ServiceCollection();
        restrictedServices.AddLogging(b => b.ConfigureHostConsoleLogging(restrictToWarningsAndErrors: true));
        using ServiceProvider restrictedSp = restrictedServices.BuildServiceProvider();

        ConsoleLoggerOptions consoleOptions = restrictedSp.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value;
        consoleOptions.LogToStandardErrorThreshold.Should().Be(LogLevel.Warning);

        LoggerFilterOptions filterOptions = restrictedSp.GetRequiredService<IOptions<LoggerFilterOptions>>().Value;
        string consoleProviderName = typeof(ConsoleLoggerProvider).FullName!;
        filterOptions.Rules.Should().Contain(r =>
            r.ProviderName == consoleProviderName && r.CategoryName == null && r.LogLevel == LogLevel.Warning);
        filterOptions.Rules.Should().Contain(r =>
            r.ProviderName == consoleProviderName && r.CategoryName == "Microsoft.EntityFrameworkCore.Database.Command" && r.LogLevel == LogLevel.Warning);
        filterOptions.Rules.Should().Contain(r =>
            r.ProviderName == consoleProviderName && r.CategoryName == "Microsoft.AspNetCore.Hosting.Diagnostics" && r.LogLevel == LogLevel.Warning);
        filterOptions.Rules.Should().Contain(r =>
            r.ProviderName == consoleProviderName && r.CategoryName == "Microsoft.AspNetCore.Routing.EndpointMiddleware" && r.LogLevel == LogLevel.Warning);
    }
}
