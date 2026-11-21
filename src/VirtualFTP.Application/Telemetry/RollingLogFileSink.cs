using System.Globalization;
using System.Text;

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

public sealed class RollingLogFileSink : IDisposable
{
    private readonly object _sync = new();
    private bool _enabled = true;
    private string _logDirectory = "logs";
    private VirtualFtpLogLevel _configuredLevel = VirtualFtpLogLevel.Info;
    private long _maxFileBytes = 50L * 1024 * 1024;

    private string? _normalDateStamp;
    private StreamWriter? _normalWriter;
    private long _normalBytes;

    private string? _debugDateStamp;
    private StreamWriter? _debugWriter;
    private long _debugBytes;

    public VirtualFtpLogLevel ConfiguredLevel
    {
        get { lock (_sync) return _configuredLevel; }
    }

    public void Configure(bool enabled, string? logDirectory, string? fileLogLevel, int maxLogFileSizeMb)
    {
        lock (_sync)
        {
            string resolvedDir = string.IsNullOrWhiteSpace(logDirectory) ? "logs" : logDirectory.Trim();
            VirtualFtpLogLevel parsedLevel = VirtualFtpLogLevelParser.ParseOrDefault(fileLogLevel, VirtualFtpLogLevel.Info);
            long maxBytes = Math.Clamp(maxLogFileSizeMb, 1, 10_240) * 1024L * 1024L;

            bool pathChanged = !string.Equals(_logDirectory, resolvedDir, StringComparison.OrdinalIgnoreCase);
            _enabled = enabled;
            _logDirectory = resolvedDir;
            _configuredLevel = parsedLevel;
            _maxFileBytes = maxBytes;

            if (!enabled || pathChanged)
            {
                CloseWritersUnsafe();
            }
        }
    }

    public void Write(DateTimeOffset timestampUtc, VirtualFtpLogLevel level, string category, string formattedMessage)
    {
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
                string dateStamp = local.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                string line = $"[{VirtualFtpLogLevelParser.ToLabel(level)}] {local:yyyy/MM/dd HH:mm:ss} [{category}] {formattedMessage}";
                int lineBytes = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;

                if (level >= VirtualFtpLogLevel.Info)
                {
                    WriteToTargetUnsafe(
                        fullDir,
                        "virtualftpd.log",
                        dateStamp,
                        line,
                        lineBytes,
                        ref _normalDateStamp,
                        ref _normalWriter,
                        ref _normalBytes);
                }
                else
                {
                    WriteToTargetUnsafe(
                        fullDir,
                        "virtualftpd-debug.log",
                        dateStamp,
                        line,
                        lineBytes,
                        ref _debugDateStamp,
                        ref _debugWriter,
                        ref _debugBytes);
                }
            }
            catch
            {
                // Best-effort log sink: never fail FTP or management operations due to log file write issues
            }
        }
    }

    private void WriteToTargetUnsafe(
        string fullDir,
        string baseFileName,
        string dateStamp,
        string line,
        int lineBytes,
        ref string? currentDateStamp,
        ref StreamWriter? writer,
        ref long currentBytes)
    {
        string activePath = Path.Combine(fullDir, baseFileName);
        if (writer is null)
        {
            if (File.Exists(activePath))
            {
                var fi = new FileInfo(activePath);
                currentBytes = fi.Length;
                currentDateStamp = fi.LastWriteTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            }
            else
            {
                currentBytes = 0;
                currentDateStamp = dateStamp;
            }
        }

        if (currentDateStamp != dateStamp || currentBytes + lineBytes > _maxFileBytes)
        {
            writer?.Dispose();
            writer = null;

            if (File.Exists(activePath) && new FileInfo(activePath).Length > 0)
            {
                string archiveTag = string.IsNullOrEmpty(currentDateStamp) ? dateStamp : currentDateStamp;
                string archivePath = FindNextArchivePath(fullDir, baseFileName, archiveTag);
                File.Move(activePath, archivePath);
            }

            currentBytes = 0;
            currentDateStamp = dateStamp;
        }

        if (writer is null)
        {
            var fs = new FileStream(activePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            writer = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
        }

        writer.WriteLine(line);
        currentBytes += lineBytes;
    }

    private static string FindNextArchivePath(string dir, string baseFileName, string dateTag)
    {
        string first = Path.Combine(dir, $"{baseFileName}.{dateTag}");
        if (!File.Exists(first)) return first;

        for (int i = 1; i < 10_000; i++)
        {
            string candidate = Path.Combine(dir, $"{baseFileName}.{dateTag}.{i}");
            if (!File.Exists(candidate)) return candidate;
        }

        return Path.Combine(dir, $"{baseFileName}.{dateTag}.{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}");
    }

    private void CloseWritersUnsafe()
    {
        _normalWriter?.Dispose();
        _normalWriter = null;
        _normalDateStamp = null;
        _normalBytes = 0;

        _debugWriter?.Dispose();
        _debugWriter = null;
        _debugDateStamp = null;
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

