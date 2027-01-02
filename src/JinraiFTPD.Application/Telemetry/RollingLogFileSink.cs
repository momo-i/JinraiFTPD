// ============================================================================
// ファイル名 : RollingLogFileSink.cs
// 機能概要   : 日次・サイズ上限によるローテーション、GZip アーカイブ圧縮、保持期間 GC を備えたファイルログシンクを実装します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace JinraiFTPD.Application.Telemetry;

/// <summary>
/// ログメンテナンス(過去ログの GZip 圧縮および保持期限超過ファイルの削除)結果を表します。
/// </summary>
/// <param name="CompressedCount">今回 GZip 圧縮されたファイル数。</param>
/// <param name="DeletedCount">保持期間超過により削除されたファイル数。</param>
/// <param name="Warnings">処理中に発生した警告メッセージ一覧。</param>
public sealed record LogMaintenanceResult(
    int CompressedCount,
    int DeletedCount,
    IReadOnlyList<string> Warnings);

/// <summary>
/// JinraiFTPD 全体で使用するログレベル列挙型。
/// </summary>
public enum JinraiFtpdLogLevel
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
/// ログレベル文字列と <see cref="JinraiFtpdLogLevel"/> 値の相互変換を行う静的パーサークラス。
/// </summary>
public static class JinraiFtpdLogLevelParser
{
    /// <summary>
    /// [ParseOrDefault] ログレベル文字列を <see cref="JinraiFtpdLogLevel"/> に変換します。
    /// </summary>
    /// <param name="raw">変換元のログレベル文字列(null 可)。</param>
    /// <param name="fallback">解釈できない場合や空白時に返す既定ログレベル。</param>
    /// <returns>変換された <see cref="JinraiFtpdLogLevel"/> 値。</returns>
    /// <remarks>
    /// 注意点：大文字・小文字を区別せずに判定します。<paramref name="raw"/> は null を許容します。
    /// </remarks>
    public static JinraiFtpdLogLevel ParseOrDefault(string? raw, JinraiFtpdLogLevel fallback = JinraiFtpdLogLevel.Info)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return raw.Trim().ToUpperInvariant() switch
        {
            "TRACE" => JinraiFtpdLogLevel.Trace,
            "DEBUG" => JinraiFtpdLogLevel.Debug,
            "INFO" => JinraiFtpdLogLevel.Info,
            "NOTICE" => JinraiFtpdLogLevel.Notice,
            "WARN" or "WARNING" => JinraiFtpdLogLevel.Warn,
            "ERROR" or "ERR" => JinraiFtpdLogLevel.Error,
            "FATAL" or "CRITICAL" => JinraiFtpdLogLevel.Fatal,
            _ => fallback,
        };
    }

    /// <summary>
    /// [ToLabel] 指定された <see cref="JinraiFtpdLogLevel"/> に対応する大文字ラベル文字列を取得します。
    /// </summary>
    /// <param name="level">変換対象のログレベル。</param>
    /// <returns>ログレベルを表す大文字ラベル文字列。</returns>
    /// <remarks>
    /// 注意点：未定義の列挙値が渡された場合は "INFO" を返却します。
    /// </remarks>
    public static string ToLabel(JinraiFtpdLogLevel level) => level switch
    {
        JinraiFtpdLogLevel.Trace => "TRACE",
        JinraiFtpdLogLevel.Debug => "DEBUG",
        JinraiFtpdLogLevel.Info => "INFO",
        JinraiFtpdLogLevel.Notice => "NOTICE",
        JinraiFtpdLogLevel.Warn => "WARN",
        JinraiFtpdLogLevel.Error => "ERROR",
        JinraiFtpdLogLevel.Fatal => "FATAL",
        _ => "INFO",
    };
}

/// <summary>
/// 通常ログ、アクセスログおよびデバッグログを日次・サイズ単位でローテーション出力するスレッドセーフなファイルシンク。
/// </summary>
public sealed partial class RollingLogFileSink : IDisposable
{
    private const string NormalFilePrefix = "jinraiftpd";
    private const string DebugFilePrefix = "jinraiftpd-debug";
    private const string AccessFilePrefix = "jinraiftpd-access";

    private readonly TimeProvider _time;
    private readonly Action<string>? _onWarning;
    private readonly object _sync = new();

    private bool _enabled = true;
    private string _logDirectory = "logs";
    private JinraiFtpdLogLevel _configuredLevel = JinraiFtpdLogLevel.Info;
    private long _maxFileBytes = 50L * 1024 * 1024;
    private int _retentionDays;
    private bool _compressOldLogs;
    private string? _lastGcDateStamp;

    private string? _normalDateStamp;
    private string? _normalActivePath;
    private StreamWriter? _normalWriter;
    private long _normalBytes;

    private string? _debugDateStamp;
    private string? _debugActivePath;
    private StreamWriter? _debugWriter;
    private long _debugBytes;

    private string? _accessDateStamp;
    private string? _accessActivePath;
    private StreamWriter? _accessWriter;
    private long _accessBytes;

    /// <summary>
    /// [RollingLogFileSink] <see cref="RollingLogFileSink"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="timeProvider">現在時刻の取得に使用するタイムプロバイダー(省略時はシステム時刻)。</param>
    /// <param name="onWarning">ログ書き込みや GC 失敗時の警告通知コールバック(省略可)。</param>
    /// <param name="initialLogDirectory">起動時に確定済みの初期ログディレクトリパス(省略時は "logs")。</param>
    /// <remarks>
    /// 注意点：<paramref name="timeProvider"/>・<paramref name="onWarning"/>・<paramref name="initialLogDirectory"/> は null を許容します。
    /// </remarks>
    public RollingLogFileSink(TimeProvider? timeProvider = null, Action<string>? onWarning = null, string? initialLogDirectory = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _onWarning = onWarning;
        if (!string.IsNullOrWhiteSpace(initialLogDirectory))
        {
            _logDirectory = Path.GetFullPath(initialLogDirectory.Trim());
        }
    }

    /// <summary>
    /// [LogFileDateRegex] ローテーション済み・圧縮済みおよび現行ログファイル名から日付部分を抽出する正規表現を返します。
    /// </summary>
    /// <returns>ログファイル名判定用のコンパイル済み <see cref="Regex"/>。</returns>
    /// <remarks>
    /// 注意点：システムログ、デバッグログ、アクセスログの <c>.log</c> および <c>.log.gz</c> を認識します。
    /// </remarks>
    [GeneratedRegex(@"^(?:jinraiftpd(?:-(?:debug|access))?|access)-(\d{8})(?:\.\d+)?\.log(?:\.gz)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LogFileDateRegex();

    public bool IsEnabled
    {
        get { lock (_sync) return _enabled; }
    }

    public string LogDirectory
    {
        get { lock (_sync) return _logDirectory; }
    }

    public JinraiFtpdLogLevel ConfiguredLevel
    {
        get { lock (_sync) return _configuredLevel; }
    }

    public int MaxLogFileSizeMb
    {
        get { lock (_sync) return (int)(_maxFileBytes / (1024L * 1024L)); }
    }

    public int RetentionDays
    {
        get { lock (_sync) return _retentionDays; }
    }

    public bool CompressOldLogs
    {
        get { lock (_sync) return _compressOldLogs; }
    }

    /// <summary>
    /// [Configure] ファイルログの有効状態・出力ディレクトリ・レベル・最大サイズ・保持日数・過去ログ GZip 圧縮有無を動的に更新します。
    /// </summary>
    /// <param name="enabled">ファイル出力を有効にする場合は true。</param>
    /// <param name="logDirectory">出力先ディレクトリパス(null または空白時は "logs")。</param>
    /// <param name="fileLogLevel">出力対象とする最小ログレベル文字列(null 可)。</param>
    /// <param name="maxLogFileSizeMb">1 ファイルあたりの最大サイズ(MB、1〜10240 にクランプ)。</param>
    /// <param name="logRetentionDays">ログ保持日数(0 以下の場合は自動削除無効)。</param>
    /// <param name="compressOldLogs">当日以外の過去ログを GZip 圧縮してアーカイブする場合は true。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。出力無効化またはディレクトリ変更時は既存ライターを閉じ、保持日数超過削除および過去ログ GZip 圧縮を即時実行します。
    /// </remarks>
    public void Configure(
        bool enabled,
        string? logDirectory,
        string? fileLogLevel,
        int maxLogFileSizeMb,
        int logRetentionDays = 0,
        bool compressOldLogs = false)
    {
        List<string>? warnings = null;
        lock (_sync)
        {
            string resolvedDir = string.IsNullOrWhiteSpace(logDirectory) ? "logs" : logDirectory.Trim();
            JinraiFtpdLogLevel parsedLevel = JinraiFtpdLogLevelParser.ParseOrDefault(fileLogLevel, JinraiFtpdLogLevel.Info);
            long maxBytes = Math.Clamp(maxLogFileSizeMb, 1, 10_240) * 1024L * 1024L;
            int normalizedRetention = Math.Max(0, logRetentionDays);

            bool pathChanged = !string.Equals(_logDirectory, resolvedDir, StringComparison.OrdinalIgnoreCase);
            _enabled = enabled;
            _logDirectory = resolvedDir;
            _configuredLevel = parsedLevel;
            _maxFileBytes = maxBytes;
            _retentionDays = normalizedRetention;
            _compressOldLogs = compressOldLogs;

            if (!enabled || pathChanged)
            {
                CloseWritersUnsafe();
            }

            if (_retentionDays > 0 || _compressOldLogs)
            {
                DateTimeOffset localNow = _time.GetUtcNow().ToLocalTime();
                DateOnly todayDate = DateOnly.FromDateTime(localNow.DateTime);
                string todayStamp = todayDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                LogMaintenanceResult maint = RunMaintenanceUnsafe(Path.GetFullPath(_logDirectory), todayDate);
                warnings = maint.Warnings.Count > 0 ? [.. maint.Warnings] : null;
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
    /// [RunMaintenance] 現在の設定に基づいて過去ログの GZip 圧縮および保持期限超過ログの削除を即時実行します。
    /// </summary>
    /// <returns>圧縮件数・削除件数・警告一覧を含む <see cref="LogMaintenanceResult"/>。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。当日分のログファイルおよび現在書き込み中のファイルは圧縮・削除の対象から除外します。
    /// </remarks>
    public LogMaintenanceResult RunMaintenance()
    {
        LogMaintenanceResult result;
        lock (_sync)
        {
            DateTimeOffset localNow = _time.GetUtcNow().ToLocalTime();
            DateOnly todayDate = DateOnly.FromDateTime(localNow.DateTime);
            result = RunMaintenanceUnsafe(Path.GetFullPath(_logDirectory), todayDate);
            _lastGcDateStamp = todayDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        }

        if (result.Warnings.Count > 0)
        {
            EmitWarnings([.. result.Warnings]);
        }

        return result;
    }

    /// <summary>
    /// [Write] 指定されたタイムスタンプ・レベル・カテゴリ・本文を該当ログファイルへ書き込みます。
    /// </summary>
    /// <param name="timestampUtc">ログ発生時刻(UTC)。</param>
    /// <param name="level">ログレベル。</param>
    /// <param name="category">ログカテゴリ名。</param>
    /// <param name="formattedMessage">整形済みログメッセージ本文。</param>
    /// <remarks>
    /// 注意点：スレッドセーフ。ベストエフォート方式であり、I/O 例外が発生しても例外を外へ送出せず警告コールバック経由で通知します。
    /// </remarks>
    public void Write(DateTimeOffset timestampUtc, JinraiFtpdLogLevel level, string category, string formattedMessage)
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
                string line = $"[{JinraiFtpdLogLevelParser.ToLabel(level)}] {local:yyyy/MM/dd HH:mm:ss} [{category}] {formattedMessage}";
                int lineBytes = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;

                bool dateRolledOver;
                if (level >= JinraiFtpdLogLevel.Info)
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

                    if (IsAccessLogCategory(category))
                    {
                        dateRolledOver |= WriteToTargetUnsafe(
                            fullDir,
                            AccessFilePrefix,
                            dateStamp,
                            line,
                            lineBytes,
                            ref _accessDateStamp,
                            ref _accessActivePath,
                            ref _accessWriter,
                            ref _accessBytes);
                    }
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

                if ((_retentionDays > 0 || _compressOldLogs)
                    && (dateRolledOver || !string.Equals(_lastGcDateStamp, dateStamp, StringComparison.Ordinal)))
                {
                    LogMaintenanceResult maint = RunMaintenanceUnsafe(fullDir, todayDate);
                    if (maint.Warnings.Count > 0)
                    {
                        warnings = [.. maint.Warnings];
                    }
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
    /// [IsAccessLogCategory] 指定されたログカテゴリが FTP アクセスログ対象かどうかを判定します。
    /// </summary>
    /// <param name="category">判定対象のカテゴリ文字列(null 可)。</param>
    /// <returns>アクセスログへも出力するカテゴリの場合は true。</returns>
    /// <remarks>
    /// 注意点：大文字・小文字は区別しません。
    /// </remarks>
    private static bool IsAccessLogCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return false;
        }

        return category.Trim().ToUpperInvariant() switch
        {
            "AUTH" or "DL" or "UL" or "DEL" or "MKDIR" or "RMDIR" or "REN" or "ACL" or "ACCESS" => true,
            _ => false,
        };
    }

    /// <summary>
    /// [WriteToTargetUnsafe] 日次およびサイズローテーションを処理した上で対象ストリームへ 1 行書き込みます。
    /// </summary>
    /// <param name="fullDir">出力先ディレクトリの絶対パス。</param>
    /// <param name="filePrefix">ファイル名接頭辞。</param>
    /// <param name="dateStamp">ローカル日付スタンプ(yyyyMMdd)。</param>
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
    /// [RunMaintenanceUnsafe] 日付が変わった古いライターを閉じた上で、保持期間超過ログの削除と過去ログの GZip 圧縮を実行します。
    /// </summary>
    /// <param name="fullDir">ログディレクトリの絶対パス。</param>
    /// <param name="todayDate">基準となるローカル日付。</param>
    /// <returns>処理結果を表す <see cref="LogMaintenanceResult"/>。</returns>
    /// <remarks>
    /// 注意点：呼び出し元で <c>_sync</c> ロックを保持している前提です。当日分および現在オープン中のファイルは絶対に圧縮・削除しません。
    /// </remarks>
    private LogMaintenanceResult RunMaintenanceUnsafe(string fullDir, DateOnly todayDate)
    {
        string todayStamp = todayDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        // Close writers from previous dates even if no new write occurred today so past files can be compressed/cleaned cleanly
        CloseWriterIfStaleUnsafe(todayStamp, ref _normalDateStamp, ref _normalActivePath, ref _normalWriter, ref _normalBytes);
        CloseWriterIfStaleUnsafe(todayStamp, ref _debugDateStamp, ref _debugActivePath, ref _debugWriter, ref _debugBytes);
        CloseWriterIfStaleUnsafe(todayStamp, ref _accessDateStamp, ref _accessActivePath, ref _accessWriter, ref _accessBytes);

        if ((!_compressOldLogs && _retentionDays <= 0) || !Directory.Exists(fullDir))
        {
            return new LogMaintenanceResult(0, 0, []);
        }

        List<string> warnings = [];
        int compressedCount = 0;
        int deletedCount = 0;
        string activeTodayNormal = Path.GetFullPath(Path.Combine(fullDir, $"{NormalFilePrefix}-{todayStamp}.log"));
        string activeTodayDebug = Path.GetFullPath(Path.Combine(fullDir, $"{DebugFilePrefix}-{todayStamp}.log"));
        string activeTodayAccess = Path.GetFullPath(Path.Combine(fullDir, $"{AccessFilePrefix}-{todayStamp}.log"));
        DateOnly cutoffDate = _retentionDays > 0 ? todayDate.AddDays(-_retentionDays) : DateOnly.MinValue;

        string[] candidates;
        try
        {
            candidates = Directory.EnumerateFiles(fullDir, "*", SearchOption.TopDirectoryOnly).ToArray();
        }
        catch (Exception ex)
        {
            return new LogMaintenanceResult(0, 0, [$"Failed to scan log directory '{fullDir}' for retention cleanup: {ex.Message}"]);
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

            string fileName = Path.GetFileName(normalizedFullPath);
            if (fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Match match = LogFileDateRegex().Match(fileName);
            if (!match.Success)
            {
                continue;
            }

            // Never compress or delete today's active files or any currently open writer target
            if (string.Equals(normalizedFullPath, activeTodayNormal, StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedFullPath, activeTodayDebug, StringComparison.OrdinalIgnoreCase)
                || string.Equals(normalizedFullPath, activeTodayAccess, StringComparison.OrdinalIgnoreCase)
                || (_normalActivePath is not null && string.Equals(normalizedFullPath, _normalActivePath, StringComparison.OrdinalIgnoreCase))
                || (_debugActivePath is not null && string.Equals(normalizedFullPath, _debugActivePath, StringComparison.OrdinalIgnoreCase))
                || (_accessActivePath is not null && string.Equals(normalizedFullPath, _accessActivePath, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            DateOnly fileDate;
            if (DateOnly.TryParseExact(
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
                    warnings.Add($"Failed to inspect timestamp for log file '{normalizedFullPath}': {ex.Message}");
                    continue;
                }
            }

            // Never compress or delete files dated today or newer
            if (fileDate >= todayDate)
            {
                continue;
            }

            if (_retentionDays > 0 && fileDate < cutoffDate)
            {
                try
                {
                    File.Delete(normalizedFullPath);
                    deletedCount++;
                }
                catch (Exception ex)
                {
                    warnings.Add($"Failed to delete expired log file '{normalizedFullPath}': {ex.Message}");
                }

                continue;
            }

            if (_compressOldLogs && !fileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                string gzPath = normalizedFullPath + ".gz";
                string tmpPath = gzPath + ".tmp";
                try
                {
                    DateTime lastWriteUtc = File.GetLastWriteTimeUtc(normalizedFullPath);
                    using (var src = new FileStream(normalizedFullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var dst = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var gz = new GZipStream(dst, CompressionLevel.Optimal))
                    {
                        src.CopyTo(gz);
                    }

                    File.SetLastWriteTimeUtc(tmpPath, lastWriteUtc);
                    File.Move(tmpPath, gzPath, overwrite: true);
                    File.SetLastWriteTimeUtc(gzPath, lastWriteUtc);
                    File.Delete(normalizedFullPath);
                    compressedCount++;
                }
                catch (Exception ex)
                {
                    try
                    {
                        if (File.Exists(tmpPath))
                        {
                            File.Delete(tmpPath);
                        }
                    }
                    catch
                    {
                        // Ignore temporary file cleanup failures
                    }

                    warnings.Add($"Failed to compress log file '{normalizedFullPath}': {ex.Message}");
                }
            }
        }

        return new LogMaintenanceResult(compressedCount, deletedCount, warnings);
    }

    /// <summary>
    /// [CloseWriterIfStaleUnsafe] 対象ライターの日付スタンプが当日と異なる場合にストリームを閉じて状態をリセットします。
    /// </summary>
    /// <param name="todayStamp">当日のローカル日付スタンプ(yyyyMMdd)。</param>
    /// <param name="currentDateStamp">対象ライターの日付スタンプ参照。</param>
    /// <param name="currentActivePath">対象ライターのファイルパス参照。</param>
    /// <param name="writer">対象ライターの参照。</param>
    /// <param name="currentBytes">対象ライターの累計バイト数参照。</param>
    /// <remarks>
    /// 注意点：呼び出し元で <c>_sync</c> ロックを保持している前提です。
    /// </remarks>
    private static void CloseWriterIfStaleUnsafe(
        string todayStamp,
        ref string? currentDateStamp,
        ref string? currentActivePath,
        ref StreamWriter? writer,
        ref long currentBytes)
    {
        if (currentDateStamp is not null && !string.Equals(currentDateStamp, todayStamp, StringComparison.Ordinal))
        {
            writer?.Dispose();
            writer = null;
            currentDateStamp = null;
            currentActivePath = null;
            currentBytes = 0;
        }
    }

    /// <summary>
    /// [EmitWarnings] ロック外で標準エラー出力および警告コールバックへ警告メッセージを送出します。
    /// </summary>
    /// <param name="warnings">送出する警告メッセージのリスト(null 可)。</param>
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
    /// [FindNextSizeArchivePath] サイズ上限到達時の退避先アーカイブファイルパス(連番付き)を決定します。
    /// </summary>
    /// <param name="dir">ログディレクトリのパス。</param>
    /// <param name="filePrefix">ファイル名接頭辞。</param>
    /// <param name="dateStamp">対象日付スタンプ(yyyyMMdd)。</param>
    /// <returns>重複しない退避先ファイルパス。</returns>
    /// <remarks>
    /// 注意点：非圧縮(.log)および GZip 圧縮済み(.log.gz)の双方と衝突しない連番を選択します。
    /// </remarks>
    private static string FindNextSizeArchivePath(string dir, string filePrefix, string dateStamp)
    {
        for (int i = 1; i < 10_000; i++)
        {
            string candidate = Path.Combine(dir, $"{filePrefix}-{dateStamp}.{i}.log");
            if (!File.Exists(candidate) && !File.Exists(candidate + ".gz"))
            {
                return candidate;
            }
        }

        return Path.Combine(dir, $"{filePrefix}-{dateStamp}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.log");
    }

    /// <summary>
    /// [CloseWritersUnsafe] 通常ログ・デバッグログ・アクセスログ用のファイルライターをすべて閉じ、内部状態をリセットします。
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

        _accessWriter?.Dispose();
        _accessWriter = null;
        _accessDateStamp = null;
        _accessActivePath = null;
        _accessBytes = 0;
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
