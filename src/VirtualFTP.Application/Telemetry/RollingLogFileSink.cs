// ============================================================================
// ファイル名 : RollingLogFileSink.cs
// 機能概要   : 日次・サイズ上限によるローテーションと保持期間 GC を備えたファイルログシンクを実装します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-25
// ============================================================================

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VirtualFTP.Application.Telemetry;

/// <summary>
/// VirtualFTP 全体で使用するログレベル列挙型。
/// </summary>
public enum VirtualFtpLogLevel
{
    Trace = 0,
    Debug = 1,
    Info = 2,
    Notice = 3,
    Warn = 4,
    Error = 5,
    Fatal = 6,
}

/// <summary>
/// ログレベル文字列と <see cref="VirtualFtpLogLevel"/> 値の相互変換を行う静的パーサークラス。
/// </summary>
public static class VirtualFtpLogLevelParser
{
    /// <summary>
    /// [ParseOrDefault] ログレベル文字列を <see cref="VirtualFtpLogLevel"/> に変換します。
    /// </summary>
    /// <param name="raw">変換元のログレベル文字列（null 可）。</param>
    /// <param name="fallback">解釈できない場合や空白時に返す既定ログレベル。</param>
    /// <returns>変換された <see cref="VirtualFtpLogLevel"/> 値。</returns>
    /// <remarks>
    /// 注意点：大文字・小文字を区別せずに判定します。<paramref name="raw"/> は null を許容します。
    /// </remarks>
    public static VirtualFtpLogLevel ParseOrDefault(string? raw, VirtualFtpLogLevel fallback = VirtualFtpLogLevel.Info)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return raw.Trim().ToUpperInvariant() switch
        {
            "TRACE" => VirtualFtpLogLevel.Trace,
            "DEBUG" => VirtualFtpLogLevel.Debug,
            "INFO" => VirtualFtpLogLevel.Info,
            "NOTICE" => VirtualFtpLogLevel.Notice,
            "WARN" or "WARNING" => VirtualFtpLogLevel.Warn,
            "ERROR" or "ERR" => VirtualFtpLogLevel.Error,
            "FATAL" or "CRITICAL" => VirtualFtpLogLevel.Fatal,
            _ => fallback,
        };
    }

    /// <summary>
    /// [ToLabel] 指定された <see cref="VirtualFtpLogLevel"/> に対応する大文字ラベル文字列を取得します。
    /// </summary>
    /// <param name="level">変換対象のログレベル。</param>
    /// <returns>ログレベルを表す大文字ラベル文字列。</returns>
    /// <remarks>
    /// 注意点：未定義の列挙値が渡された場合は "INFO" を返却します。
    /// </remarks>
    public static string ToLabel(VirtualFtpLogLevel level) => level switch
    {
        VirtualFtpLogLevel.Trace => "TRACE",
        VirtualFtpLogLevel.Debug => "DEBUG",
        VirtualFtpLogLevel.Info => "INFO",
        VirtualFtpLogLevel.Notice => "NOTICE",
        VirtualFtpLogLevel.Warn => "WARN",
        VirtualFtpLogLevel.Error => "ERROR",
        VirtualFtpLogLevel.Fatal => "FATAL",
        _ => "INFO",
    };
}

/// <summary>
/// 通常ログおよびデバッグログを日次・サイズ単位でローテーション出力するスレッドセーフなファイルシンク。
/// </summary>
public sealed partial class RollingLogFileSink : IDisposable
{
    private const string NormalFilePrefix = "jinraiftpd";
    private const string DebugFilePrefix = "jinraiftpd-debug";

    private readonly TimeProvider _time;
    private readonly Action<string>? _onWarning;
    private readonly object _sync = new();

    private bool _enabled = true;
    private string _logDirectory = "logs";
    private VirtualFtpLogLevel _configuredLevel = VirtualFtpLogLevel.Info;
    private long _maxFileBytes = 50L * 1024 * 1024;
    private int _retentionDays;
    private string? _lastGcDateStamp;

    private string? _normalDateStamp;
    private string? _normalActivePath;
    private StreamWriter? _normalWriter;
    private long _normalBytes;

    private string? _debugDateStamp;
    private string? _debugActivePath;
    private StreamWriter? _debugWriter;
    private long _debugBytes;

    /// <summary>
    /// [RollingLogFileSink] <see cref="RollingLogFileSink"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="timeProvider">現在時刻の取得に使用するタイムプロバイダー（省略時はシステム時刻）。</param>
    /// <param name="onWarning">ログ書き込みや GC 失敗時の警告通知コールバック（省略可）。</param>
    /// <remarks>
    /// 注意点：<paramref name="timeProvider"/> および <paramref name="onWarning"/> は null を許容します。
    /// </remarks>
    public RollingLogFileSink(TimeProvider? timeProvider = null, Action<string>? onWarning = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _onWarning = onWarning;
    }

    /// <summary>
    /// [LogFileDateRegex] ローテーション済みおよび現行ログファイル名から日付部分を抽出する正規表現を返します。
    /// </summary>
    /// <returns>ログファイル名判定用のコンパイル済み <see cref="Regex"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [GeneratedRegex(@"^jinraiftpd(?:-debug)?-(\d{8})(?:\.\d+)?\.log$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LogFileDateRegex();

    public VirtualFtpLogLevel ConfiguredLevel
    {
        get { lock (_sync) return _configuredLevel; }
    }

    public int RetentionDays
    {
        get { lock (_sync) return _retentionDays; }
    }

    /// <summary>
    /// [Configure] ファイルログの有効状態・出力ディレクトリ・レベル・最大サイズ・保持日数を動的に更新します。
    /// </summary>
    /// <param name="enabled">ファイル出力を有効にする場合は true。</param>
    /// <param name="logDirectory">出力先ディレクトリパス（null または空白時は "logs"）。</param>
    /// <param name="fileLogLevel">出力対象とする最小ログレベル文字列（null 可）。</param>
    /// <param name="maxLogFileSizeMb">1 ファイルあたりの最大サイズ（MB、1〜10240 にクランプ）。</param>
    /// <param name="logRetentionDays">ログ保持日数（0 以下の場合は自動削除無効）。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。出力無効化またはディレクトリ変更時は既存ライターを閉じ、保持日数が正の場合は期限切れログの削除を実行します。
    /// </remarks>
    public void Configure(
        bool enabled,
        string? logDirectory,
        string? fileLogLevel,
        int maxLogFileSizeMb,
        int logRetentionDays = 0)
    {
        List<string>? warnings = null;
        lock (_sync)
        {
            string resolvedDir = string.IsNullOrWhiteSpace(logDirectory) ? "logs" : logDirectory.Trim();
            VirtualFtpLogLevel parsedLevel = VirtualFtpLogLevelParser.ParseOrDefault(fileLogLevel, VirtualFtpLogLevel.Info);
            long maxBytes = Math.Clamp(maxLogFileSizeMb, 1, 10_240) * 1024L * 1024L;
            int normalizedRetention = Math.Max(0, logRetentionDays);

            bool pathChanged = !string.Equals(_logDirectory, resolvedDir, StringComparison.OrdinalIgnoreCase);
            _enabled = enabled;
            _logDirectory = resolvedDir;
            _configuredLevel = parsedLevel;
            _maxFileBytes = maxBytes;
            _retentionDays = normalizedRetention;

            if (!enabled || pathChanged)
            {
                CloseWritersUnsafe();
            }

            if (_retentionDays > 0)
            {
                DateTimeOffset localNow = _time.GetUtcNow().ToLocalTime();
                DateOnly todayDate = DateOnly.FromDateTime(localNow.DateTime);
                string todayStamp = todayDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                warnings = CleanupExpiredLogsUnsafe(Path.GetFullPath(_logDirectory), todayDate);
                _lastGcDateStamp = todayStamp;
            }
            else
            {
                _lastGcDateStamp = null;
            }
        }

        EmitWarnings(warnings);
    }

    /// <summary>
    /// [Write] 指定されたタイムスタンプ・レベル・カテゴリ・本文を該当ログファイルへ書き込みます。
    /// </summary>
    /// <param name="timestampUtc">ログ発生時刻（UTC）。</param>
    /// <param name="level">ログレベル。</param>
    /// <param name="category">ログカテゴリ名。</param>
    /// <param name="formattedMessage">整形済みログメッセージ本文。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。ベストエフォート方式であり、I/O 例外が発生しても例外を外へ送出せず警告コールバック経由で通知します。
    /// </remarks>
    public void Write(DateTimeOffset timestampUtc, VirtualFtpLogLevel level, string category, string formattedMessage)
    {
        List<string>? warnings = null;
        lock (_sync)
        {
            if (!_enabled || level < _configuredLevel)
            {
                return;
            }

            try
            {
                string fullDir = Path.GetFullPath(_logDirectory);
                if (!Directory.Exists(fullDir))
                {
                    Directory.CreateDirectory(fullDir);
                }

                DateTimeOffset local = timestampUtc.ToLocalTime();
                DateOnly todayDate = DateOnly.FromDateTime(local.DateTime);
                string dateStamp = todayDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                string line = $"[{VirtualFtpLogLevelParser.ToLabel(level)}] {local:yyyy/MM/dd HH:mm:ss} [{category}] {formattedMessage}";
                int lineBytes = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;

                bool dateRolledOver;
                if (level >= VirtualFtpLogLevel.Info)
                {
                    dateRolledOver = WriteToTargetUnsafe(
                        fullDir,
                        NormalFilePrefix,
                        dateStamp,
                        line,
                        lineBytes,
                        ref _normalDateStamp,
                        ref _normalActivePath,
                        ref _normalWriter,
                        ref _normalBytes);
                }
                else
                {
                    dateRolledOver = WriteToTargetUnsafe(
                        fullDir,
                        DebugFilePrefix,
                        dateStamp,
                        line,
                        lineBytes,
                        ref _debugDateStamp,
                        ref _debugActivePath,
                        ref _debugWriter,
                        ref _debugBytes);
                }

                if (_retentionDays > 0 && (dateRolledOver || !string.Equals(_lastGcDateStamp, dateStamp, StringComparison.Ordinal)))
                {
                    warnings = CleanupExpiredLogsUnsafe(fullDir, todayDate);
                    _lastGcDateStamp = dateStamp;
                }
            }
            catch (Exception ex)
            {
                // Best-effort log sink: never fail FTP or management operations due to log file write issues
                warnings ??= [];
                warnings.Add($"Log write failed in '{_logDirectory}': {ex.Message}");
            }
        }

        EmitWarnings(warnings);
    }

    /// <summary>
    /// [WriteToTargetUnsafe] 日次およびサイズローテーションを処理した上で対象ストリームへ 1 行書き込みます。
    /// </summary>
    /// <param name="fullDir">出力先ディレクトリの絶対パス。</param>
    /// <param name="filePrefix">ファイル名接頭辞。</param>
    /// <param name="dateStamp">ローカル日付スタンプ（yyyyMMdd）。</param>
    /// <param name="line">書き込む 1 行のログ文字列。</param>
    /// <param name="lineBytes">改行を含む UTF-8 バイト長。</param>
    /// <param name="currentDateStamp">現在開いているファイルの日付スタンプ参照。</param>
    /// <param name="currentActivePath">現在開いているファイルの絶対パス参照。</param>
    /// <param name="writer">使用する <see cref="StreamWriter"/> 参照。</param>
    /// <param name="currentBytes">現在のファイルサイズ累計バイト数参照。</param>
    /// <returns>日付跨ぎによる日次ローテーションが発生した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：呼び出し元で <c>_sync</c> ロックを保持している前提の非スレッドセーフ内部メソッドです。
    /// </remarks>
    private bool WriteToTargetUnsafe(
        string fullDir,
        string filePrefix,
        string dateStamp,
        string line,
        int lineBytes,
        ref string? currentDateStamp,
        ref string? currentActivePath,
        ref StreamWriter? writer,
        ref long currentBytes)
    {
        bool dateRolledOver = false;
        string activePath = Path.Combine(fullDir, $"{filePrefix}-{dateStamp}.log");

        // Daily rollover across midnight while running: close previous date's file immediately
        if (currentDateStamp is not null && !string.Equals(currentDateStamp, dateStamp, StringComparison.Ordinal))
        {
            writer?.Dispose();
            writer = null;
            currentActivePath = null;
            currentBytes = 0;
            currentDateStamp = dateStamp;
            dateRolledOver = true;
        }

        if (writer is null)
        {
            currentDateStamp = dateStamp;
            currentBytes = File.Exists(activePath) ? new FileInfo(activePath).Length : 0;
        }

        // Same-day size rollover: move active file to <prefix>-YYYYMMDD.<n>.log
        if (currentBytes > 0 && currentBytes + lineBytes > _maxFileBytes)
        {
            writer?.Dispose();
            writer = null;
            currentActivePath = null;

            if (File.Exists(activePath) && new FileInfo(activePath).Length > 0)
            {
                string archivePath = FindNextSizeArchivePath(fullDir, filePrefix, dateStamp);
                File.Move(activePath, archivePath);
            }

            currentBytes = 0;
        }

        if (writer is null)
        {
            var fs = new FileStream(activePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
            currentActivePath = Path.GetFullPath(activePath);
        }

        writer.WriteLine(line);
        currentBytes += lineBytes;
        return dateRolledOver;
    }

    /// <summary>
    /// [CleanupExpiredLogsUnsafe] 保持日数を経過した古いログファイルを安全に削除します。
    /// </summary>
    /// <param name="fullDir">ログディレクトリの絶対パス。</param>
    /// <param name="todayDate">基準となるローカル日付。</param>
    /// <returns>削除処理中に発生した警告メッセージのリスト。警告がない場合は null。</returns>
    /// <remarks>
    /// 注意点：呼び出し元で <c>_sync</c> ロックを保持している前提です。当日分および現在オープン中のファイルは絶対に削除しません。
    /// </remarks>
    private List<string>? CleanupExpiredLogsUnsafe(string fullDir, DateOnly todayDate)
    {
        if (_retentionDays <= 0 || !Directory.Exists(fullDir))
        {
            return null;
        }

        List<string>? warnings = null;
        string todayStamp = todayDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string activeTodayNormal = Path.GetFullPath(Path.Combine(fullDir, $"{NormalFilePrefix}-{todayStamp}.log"));
        string activeTodayDebug = Path.GetFullPath(Path.Combine(fullDir, $"{DebugFilePrefix}-{todayStamp}.log"));
        DateOnly cutoffDate = todayDate.AddDays(-_retentionDays);

        IEnumerable<string> candidates;
        try
        {
            candidates = Directory.EnumerateFiles(fullDir, "jinraiftpd-*.log", SearchOption.TopDirectoryOnly).ToArray();
        }
        catch (Exception ex)
        {
            return [$"Failed to scan log directory '{fullDir}' for retention cleanup: {ex.Message}"];
        }

        foreach (string filePath in candidates)
        {
            string normalizedFullPath;
            try
            {
                normalizedFullPath = Path.GetFullPath(filePath);
            }
            catch
            {
                continue;
            }

            // Never delete today's active files or any currently open writer target
            if (string.Equals(normalizedFullPath, activeTodayNormal, StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedFullPath, activeTodayDebug, StringComparison.OrdinalIgnoreCase)
                || (_normalActivePath is not null && string.Equals(normalizedFullPath, _normalActivePath, StringComparison.OrdinalIgnoreCase))
                || (_debugActivePath is not null && string.Equals(normalizedFullPath, _debugActivePath, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            DateOnly fileDate;
            string fileName = Path.GetFileName(normalizedFullPath);
            Match match = LogFileDateRegex().Match(fileName);
            if (match.Success && DateOnly.TryParseExact(
                    match.Groups[1].Value,
                    "yyyyMMdd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly parsedDate))
            {
                fileDate = parsedDate;
            }
            else
            {
                try
                {
                    fileDate = DateOnly.FromDateTime(File.GetLastWriteTime(normalizedFullPath));
                }
                catch (Exception ex)
                {
                    warnings ??= [];
                    warnings.Add($"Failed to inspect timestamp for log file '{normalizedFullPath}': {ex.Message}");
                    continue;
                }
            }

            // Never delete files dated today or newer
            if (fileDate >= todayDate)
            {
                continue;
            }

            if (fileDate < cutoffDate)
            {
                try
                {
                    File.Delete(normalizedFullPath);
                }
                catch (Exception ex)
                {
                    warnings ??= [];
                    warnings.Add($"Failed to delete expired log file '{normalizedFullPath}': {ex.Message}");
                }
            }
        }

        return warnings;
    }

    /// <summary>
    /// [EmitWarnings] ロック外で標準エラー出力および警告コールバックへ警告メッセージを送出します。
    /// </summary>
    /// <param name="warnings">送出する警告メッセージのリスト（null 可）。</param>
    /// <remarks>
    /// 注意点：<paramref name="warnings"/> が null または空の場合は何もしません。コールバック内の例外は握りつぶされます。
    /// </remarks>
    private void EmitWarnings(List<string>? warnings)
    {
        if (warnings is null || warnings.Count == 0)
        {
            return;
        }

        foreach (string w in warnings)
        {
            try
            {
                Console.Error.WriteLine($"[WARN] [LOGGC] {w}");
            }
            catch
            {
                // Ignore console errors in headless environments
            }

            try
            {
                _onWarning?.Invoke(w);
            }
            catch
            {
                // Never allow warning callbacks to disrupt logging
            }
        }
    }

    /// <summary>
    /// [FindNextSizeArchivePath] サイズ上限到達時の退避先アーカイブファイルパス（連番付き）を決定します。
    /// </summary>
    /// <param name="dir">ログディレクトリのパス。</param>
    /// <param name="filePrefix">ファイル名接頭辞。</param>
    /// <param name="dateStamp">対象日付スタンプ（yyyyMMdd）。</param>
    /// <returns>重複しない退避先ファイルパス。</returns>
    /// <remarks>
    /// 注意点：1〜9999 の連番がすべて存在する場合は Unix ミリ秒をサフィックスに使用します。
    /// </remarks>
    private static string FindNextSizeArchivePath(string dir, string filePrefix, string dateStamp)
    {
        for (int i = 1; i < 10_000; i++)
        {
            string candidate = Path.Combine(dir, $"{filePrefix}-{dateStamp}.{i}.log");
            if (!File.Exists(candidate)) return candidate;
        }

        return Path.Combine(dir, $"{filePrefix}-{dateStamp}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.log");
    }

    /// <summary>
    /// [CloseWritersUnsafe] 通常ログおよびデバッグログ用のファイルライターをすべて閉じ、内部状態をリセットします。
    /// </summary>
    /// <remarks>
    /// 注意点：呼び出し元で <c>_sync</c> ロックを保持している前提です。
    /// </remarks>
    private void CloseWritersUnsafe()
    {
        _normalWriter?.Dispose();
        _normalWriter = null;
        _normalDateStamp = null;
        _normalActivePath = null;
        _normalBytes = 0;

        _debugWriter?.Dispose();
        _debugWriter = null;
        _debugDateStamp = null;
        _debugActivePath = null;
        _debugBytes = 0;
    }

    /// <summary>
    /// [Dispose] 排他ロックを取得した上で、開いているすべてのログファイルライターを破棄します。
    /// </summary>
    /// <remarks>
    /// 注意点：スレッドセーフ。
    /// </remarks>
    public void Dispose()
    {
        lock (_sync)
        {
            CloseWritersUnsafe();
        }
    }
}
