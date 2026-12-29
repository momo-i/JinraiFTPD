// ============================================================================
// ファイル名 : HostLoggingSuppressionTests.cs
// 機能概要   : 非 Windows サービス稼働・テスト実行時の EventLog 抑制とテスト用ファイルロガー動作を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Management.Api.Logging;

namespace JinraiFTPD.UnitTests.Host;

/// <summary>
/// [HostLoggingSuppressionTests] EventLog 抑制ヘルパーおよびテストログファイル出力プロバイダーを検証します。
/// </summary>
public sealed class HostLoggingSuppressionTests
{
    /// <summary>
    /// [UT_LOGCFG_001_NonWindowsService_RemovesAndSuppressesEventLogProvider]
    /// 非 Windows サービス環境では EventLogLoggerProvider の登録が除外され、ビルド後のプロバイダー一覧にも含まれないこと、
    /// および Host / API / appsettings.Development.json の設定が整合していることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LOGCFG_001_NonWindowsService_RemovesAndSuppressesEventLogProvider()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureWindowsEventLog(isWindowsService: false);

        HostEventLogConfigurator.HasEventLogProvider(builder.Services).Should().BeFalse();

        await using WebApplication app = builder.Build();
        IEnumerable<ILoggerProvider> providers = app.Services.GetServices<ILoggerProvider>();
        providers.Should().NotContain(p =>
            string.Equals(p.GetType().FullName, "Microsoft.Extensions.Logging.EventLog.EventLogLoggerProvider", StringComparison.Ordinal));

        // Windows サービス稼働時は既存登録を削除しないこと
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddLogging();
        if (OperatingSystem.IsWindows())
        {
            serviceCollection.AddSingleton<ILoggerProvider, FakeProvider>();
            WebApplicationBuilder svcBuilder = WebApplication.CreateBuilder();
            bool hadBefore = HostEventLogConfigurator.HasEventLogProvider(svcBuilder.Services);
            svcBuilder.Logging.ConfigureWindowsEventLog(isWindowsService: true, isWindowsOverride: true);
            HostEventLogConfigurator.HasEventLogProvider(svcBuilder.Services).Should().Be(hadBefore);
        }

        // ホスト・API・開発環境設定ファイルへ抑制が組み込まれていること
        string repoRoot = FindRepositoryRoot();
        string hostProgram = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Host", "Program.cs"));
        string apiProgram = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Management.Api", "Program.cs"));
        string devAppSettings = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Host", "appsettings.Development.json"));

        hostProgram.Should().Contain("outerBuilder.Logging.ConfigureWindowsEventLog(isWindowsServiceHost);");
        hostProgram.Should().Contain("builder.Logging.ConfigureWindowsEventLog(string.Equals(hostingMode, \"WindowsService\", StringComparison.Ordinal));");
        apiProgram.Should().Contain("builder.Logging.ConfigureWindowsEventLog(isWindowsService: false);");
        devAppSettings.Should().Contain("\"EventLog\"");
        devAppSettings.Should().Contain("\"Default\": \"None\"");
    }

    /// <summary>
    /// [UT_LOGCFG_002_TestFileLoggerProvider_AutoCreatesDirectoryWritesAndDisposesCleanly]
    /// テスト用ファイルロガーが未存在ディレクトリを自動作成し、ログ・例外をファイルへ出力して Dispose 後にロックを解放することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LOGCFG_002_TestFileLoggerProvider_AutoCreatesDirectoryWritesAndDisposesCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-testlog-{Guid.NewGuid():N}", "nested", "logs");
        Directory.Exists(tempDir).Should().BeFalse();
        string expectedFilePath;

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-verify", tempDir);
            HostEventLogConfigurator.HasEventLogProvider(builder.Services).Should().BeFalse();

            await using (WebApplication app = builder.Build())
            {
                TestFileLoggerProvider provider = app.Services.GetServices<ILoggerProvider>()
                    .OfType<TestFileLoggerProvider>()
                    .Single();
                expectedFilePath = provider.LogFilePath;

                ILogger<HostLoggingSuppressionTests> logger = app.Services.GetRequiredService<ILogger<HostLoggingSuppressionTests>>();
                logger.LogInformation("test-info-message-123");
                logger.LogWarning("test-warn-message-456");
                logger.LogError(new InvalidOperationException("boom-err"), "test-error-message-789");
            }

            Directory.Exists(tempDir).Should().BeTrue();
            File.Exists(expectedFilePath).Should().BeTrue();

            // Dispose 後に排他オープンできること（ロック残留なし）
            using (var exclusive = new FileStream(expectedFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                exclusive.Length.Should().BeGreaterThan(0);
            }

            string content = await File.ReadAllTextAsync(expectedFilePath);
            content.Should().Contain("[INFO]");
            content.Should().Contain("test-info-message-123");
            content.Should().Contain("[WARN]");
            content.Should().Contain("test-warn-message-456");
            content.Should().Contain("[ERROR]");
            content.Should().Contain("test-error-message-789");
            content.Should().Contain("InvalidOperationException: boom-err");
        }
        finally
        {
            string? root = Path.GetDirectoryName(Path.GetDirectoryName(tempDir));
            if (root is not null && Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_LOGCFG_003_TestLogging_ResolvesDirectoryAndGitIgnoreExcludesTestResults]
    /// テストログディレクトリの解決優先順位（明示指定・環境変数・既定 TestResults/logs）および .gitignore 除外を検証します。
    /// </summary>
    [Fact]
    public void UT_LOGCFG_003_TestLogging_ResolvesDirectoryAndGitIgnoreExcludesTestResults()
    {
        string? savedEnv = Environment.GetEnvironmentVariable(TestFileLoggerProvider.TestLogDirectoryEnvVar);
        try
        {
            string explicitDir = Path.Combine(Path.GetTempPath(), "jinrai-explicit-log-dir");
            TestFileLoggerProvider.ResolveTestLogDirectory(explicitDir).Should().Be(Path.GetFullPath(explicitDir));

            string envDir = Path.Combine(Path.GetTempPath(), "jinrai-env-log-dir");
            Environment.SetEnvironmentVariable(TestFileLoggerProvider.TestLogDirectoryEnvVar, envDir);
            TestFileLoggerProvider.ResolveTestLogDirectory().Should().Be(Path.GetFullPath(envDir));
            TestFileLoggerProvider.ResolveTestLogDirectory(explicitDir).Should().Be(Path.GetFullPath(explicitDir));

            Environment.SetEnvironmentVariable(TestFileLoggerProvider.TestLogDirectoryEnvVar, null);
            string repoRoot = FindRepositoryRoot();
            string expectedDefault = Path.Combine(repoRoot, "TestResults", "logs");
            TestFileLoggerProvider.ResolveTestLogDirectory().Should().Be(expectedDefault);

            string gitIgnore = File.ReadAllText(Path.Combine(repoRoot, ".gitignore"));
            gitIgnore.Should().Contain("TestResults/");
        }
        finally
        {
            Environment.SetEnvironmentVariable(TestFileLoggerProvider.TestLogDirectoryEnvVar, savedEnv);
        }
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("JinraiFTPD.slnx を含むリポジトリルートが見つかりませんでした。");
    }

    private sealed class FakeProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        public void Dispose() { }
    }
}

