using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VirtualFTP.Application.Telemetry;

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

public static class VirtualFtpLogLevelParser
{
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

    public RollingLogFileSink(TimeProvider? timeProvider = null, Action<string>? onWarning = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _onWarning = onWarning;
    }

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

    private static string FindNextSizeArchivePath(string dir, string filePrefix, string dateStamp)
    {
        for (int i = 1; i < 10_000; i++)
        {
            string candidate = Path.Combine(dir, $"{filePrefix}-{dateStamp}.{i}.log");
            if (!File.Exists(candidate)) return candidate;
        }

        return Path.Combine(dir, $"{filePrefix}-{dateStamp}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.log");
    }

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

    public void Dispose()
    {
        lock (_sync)
        {
            CloseWritersUnsafe();
        }
    }
}
