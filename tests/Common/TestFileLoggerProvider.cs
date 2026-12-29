// ============================================================================
// ファイル名 : TestFileLoggerProvider.cs
// 機能概要   : 自動テスト実行時の EventLog 完全抑止および TestResults/logs へのスレッドセーフなファイルログ出力プロバイダー
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Management.Api.Logging;

namespace JinraiFTPD.Tests.Logging;

/// <summary>
/// [TestLoggingModuleInitializer] テストアセンブリ読み込み時に EventLog 出力レベルをプロセス全体で None に抑止します。
/// </summary>
internal static class TestLoggingModuleInitializer
{
    /// <summary>
    /// [Initialize] 環境変数未設定時のみ EventLog 抑止用の既定設定を投入します。
    /// </summary>
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("Logging__EventLog__LogLevel__Default")))
        {
            Environment.SetEnvironmentVariable("Logging__EventLog__LogLevel__Default", "None");
        }

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DOTNET_Logging__EventLog__LogLevel__Default")))
        {
            Environment.SetEnvironmentVariable("DOTNET_Logging__EventLog__LogLevel__Default", "None");
        }
    }
}

/// <summary>
/// [TestFileLoggerProvider] 自動テスト実行時のホスト・サーバーログを専用ディレクトリ配下のテキストファイルへ出力する軽量ロガープロバイダーです。
/// </summary>
public sealed class TestFileLoggerProvider : ILoggerProvider
{
    /// <summary>テストログ出力先ディレクトリを上書きする環境変数名です。</summary>
    public const string TestLogDirectoryEnvVar = "JINRAIFTPD_TEST_LOG_DIR";

    private readonly Lock _writeLock = new();
    private readonly FileStream _stream;
    private readonly StreamWriter _writer;
    private bool _disposed;

    /// <summary>ログファイルの出力先ディレクトリ（絶対パス）です。</summary>
    public string LogDirectory { get; }

    /// <summary>書き込み対象のログファイルパス（絶対パス）です。</summary>
    public string LogFilePath { get; }

    /// <summary>
    /// [TestFileLoggerProvider] テストスイート名と任意の出力先ディレクトリを指定してプロバイダーを初期化します。
    /// </summary>
    /// <param name="suiteName">ログファイル名プレフィックス（例: <c>integration-tests</c> / <c>unit-tests</c>）。</param>
    /// <param name="explicitDirectory">明示指定のログ出力ディレクトリ（null 時は環境変数または <c>TestResults/logs</c>）。</param>
    public TestFileLoggerProvider(string suiteName, string? explicitDirectory = null)
    {
        string safeSuite = SanitizeSuiteName(suiteName);
        LogDirectory = ResolveTestLogDirectory(explicitDirectory);
        Directory.CreateDirectory(LogDirectory);

        string stamp = DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        LogFilePath = Path.Combine(LogDirectory, $"{safeSuite}-{stamp}.log");

        _stream = new FileStream(
            LogFilePath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(_stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true,
        };
    }

    /// <summary>
    /// [ResolveTestLogDirectory] 明示指定 → 環境変数 <c>JINRAIFTPD_TEST_LOG_DIR</c> → リポジトリルート <c>TestResults/logs</c> → 一時フォルダの優先順位でログディレクトリを決定します。
    /// </summary>
    /// <param name="explicitDirectory">明示指定のディレクトリパス（任意）。</param>
    /// <returns>正規化された絶対ディレクトリパス。</returns>
    public static string ResolveTestLogDirectory(string? explicitDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitDirectory))
        {
            return Path.GetFullPath(explicitDirectory.Trim());
        }

        string? envDir = Environment.GetEnvironmentVariable(TestLogDirectoryEnvVar);
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            return Path.GetFullPath(envDir.Trim());
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
            {
                return Path.Combine(dir.FullName, "TestResults", "logs");
            }

            dir = dir.Parent;
        }

        return Path.Combine(Path.GetTempPath(), "JinraiFTPD-TestResults", "logs");
    }

    /// <summary>
    /// [CreateLogger] 指定カテゴリ向けのロガーインスタンスを生成します。
    /// </summary>
    /// <param name="categoryName">ログカテゴリ名。</param>
    /// <returns>ファイル出力用 <see cref="ILogger"/>。</returns>
    public ILogger CreateLogger(string categoryName) => new TestFileLogger(this, categoryName);

    /// <summary>
    /// [WriteLine] スレッドセーフに整形済みログ行をファイルへ追記します。Dispose 後の呼び出しは安全に無視します。
    /// </summary>
    private void WriteEntry(string categoryName, LogLevel logLevel, EventId eventId, string message, Exception? exception)
    {
        string timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        string levelText = logLevel switch
        {
            LogLevel.Trace => "TRACE",
            LogLevel.Debug => "DEBUG",
            LogLevel.Information => "INFO",
            LogLevel.Warning => "WARN",
            LogLevel.Error => "ERROR",
            LogLevel.Critical => "FATAL",
            _ => "NONE",
        };

        var sb = new StringBuilder();
        sb.Append('[').Append(timestamp).Append("] [").Append(levelText).Append("] [")
            .Append(categoryName).Append("] ").Append(message);
        if (eventId.Id != 0)
        {
            sb.Append(" (EventId=").Append(eventId.Id).Append(')');
        }

        if (exception is not null)
        {
            sb.Append("\r\n").Append(exception);
        }

        lock (_writeLock)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                _writer.WriteLine(sb.ToString());
            }
            catch (ObjectDisposedException)
            {
                // Ignore late writes during teardown
            }
        }
    }

    /// <summary>
    /// [Dispose] ライターおよびファイルストリームをフラッシュして安全に解放します。
    /// </summary>
    public void Dispose()
    {
        lock (_writeLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer.Flush();
            _writer.Dispose();
            _stream.Dispose();
        }
    }

    /// <summary>
    /// [SanitizeSuiteName] ファイル名として安全な英数字・ハイフン・アンダースコアのみのスイート名へ正規化します。
    /// </summary>
    private static string SanitizeSuiteName(string? suiteName)
    {
        if (string.IsNullOrWhiteSpace(suiteName))
        {
            return "tests";
        }

        var sb = new StringBuilder(suiteName.Length);
        foreach (char c in suiteName.Trim())
        {
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-');
        }

        return sb.Length > 0 ? sb.ToString() : "tests";
    }

    private sealed class TestFileLogger(TestFileLoggerProvider owner, string categoryName) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel) || formatter is null)
            {
                return;
            }

            string message = formatter(state, exception);
            if (string.IsNullOrEmpty(message) && exception is null)
            {
                return;
            }

            owner.WriteEntry(categoryName, logLevel, eventId, message, exception);
        }
    }
}

/// <summary>
/// [TestLoggingExtensions] 自動テスト用ホストへ EventLog 抑止とテストログファイル出力を一括適用する拡張メソッドです。
/// </summary>
public static class TestLoggingExtensions
{
    /// <summary>
    /// [ConfigureTestLogging] <see cref="HostEventLogConfigurator.ConfigureWindowsEventLog"/> で EventLog を完全抑止し、
    /// <see cref="TestFileLoggerProvider"/> を登録してログをファイル出力します。
    /// </summary>
    /// <param name="logging">構成対象のロギングビルダー。</param>
    /// <param name="suiteName">ログファイル名プレフィックス（例: <c>integration-tests</c> / <c>unit-tests</c>）。</param>
    /// <param name="logDirectoryOverride">テストログ出力先ディレクトリの明示上書き（任意）。</param>
    /// <returns>構成後の <see cref="ILoggingBuilder"/>。</returns>
    public static ILoggingBuilder ConfigureTestLogging(
        this ILoggingBuilder logging,
        string suiteName,
        string? logDirectoryOverride = null)
    {
        ArgumentNullException.ThrowIfNull(logging);
        logging.ConfigureWindowsEventLog(isWindowsService: false);
        logging.Services.AddSingleton<ILoggerProvider>(_ => new TestFileLoggerProvider(suiteName, logDirectoryOverride));
        return logging;
    }
}

