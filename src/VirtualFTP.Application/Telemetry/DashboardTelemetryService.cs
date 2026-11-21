using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using VirtualFTP.Application.Auth;

namespace VirtualFTP.Application.Telemetry;

public sealed record LiveLogEntry(
    long Id,
    DateTimeOffset TimestampUtc,
    string Category,
    string Message);

public sealed record EngineTelemetrySnapshot(
    bool IsEngineConnected,
    string EngineStatus,
    DateTimeOffset StartedAtUtc,
    int ActiveConnections,
    int ActiveTransfers,
    long BytesSentTotal,
    long BytesReceivedTotal,
    double OutSpeedKbps,
    double InSpeedKbps,
    long MemoryRssBytes);

public sealed record SessionLiveTelemetrySnapshot(
    string SessionToken,
    string ClientIp,
    string DomainName,
    string Username,
    string ClientType,
    string CurrentVirtualDirectory,
    string LastCommand,
    DateTimeOffset ConnectedAtUtc,
    DateTimeOffset LastActivityAtUtc,
    double LastDownloadSpeedKbps,
    double LastUploadSpeedKbps,
    long SessionDownloadBytes,
    long SessionUploadBytes,
    string TransferFileName,
    long TransferBytesDone,
    long TransferBytesTotal,
    double RealtimeSpeedKbps,
    int? EstimatedRemainingSeconds);

public interface IDashboardTelemetryService
{
    void AppendLog(string category, string message);
    IReadOnlyList<LiveLogEntry> GetLogs(long sinceId = 0);
    EngineTelemetrySnapshot GetEngineSnapshot();
    IReadOnlyList<SessionLiveTelemetrySnapshot> GetSessionSnapshots(IReadOnlyList<ActiveSession> activeSessions);
    void RecordEngineConnected(string engineId);
    void RecordEngineDisconnected(string engineId);
    void RecordEngineStatus(int activeConnections, int activeTransfers, long bytesSentTotal, long bytesReceivedTotal, long memoryRssBytes);
    void RecordSessionAuthenticated(ActiveSession session);
    void RecordSessionClosed(string sessionToken, string reason);
    void RecordSessionCommand(string sessionToken, string clientIp, string username, string verb, string argRedacted, string? clientType, string? cwd);
    void RecordTransferStarted(string sessionToken, bool isDownload, string virtualPath, long totalBytes);
    void RecordTransferProgress(string sessionToken, bool isDownload, long bytesDone);
    void RecordTransferCompleted(string sessionToken, bool isDownload, long totalBytes);
}

public sealed class DashboardTelemetryService(TimeProvider? timeProvider = null) : IDashboardTelemetryService
{
    private const int MaxLogEntries = 200;
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly DateTimeOffset _startedAtUtc = (timeProvider ?? TimeProvider.System).GetUtcNow();
    private readonly object _logLock = new();
    private readonly Queue<LiveLogEntry> _logs = new(MaxLogEntries + 4);
    private long _nextLogId;

    private readonly object _engineLock = new();
    private bool _engineConnected;
    private int _activeConnections;
    private int _activeTransfers;
    private long _bytesSentTotal;
    private long _bytesReceivedTotal;
    private double _outSpeedKbps;
    private double _inSpeedKbps;
    private long _memoryRssBytes;
    private DateTimeOffset _lastStatusAtUtc = DateTimeOffset.MinValue;

    private readonly ConcurrentDictionary<string, MutableSessionTelemetry> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _rdnsCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _rdnsPending = new(StringComparer.Ordinal);

    private sealed class MutableSessionTelemetry
    {
        public readonly object Sync = new();
        public string SessionToken = string.Empty;
        public string ClientIp = string.Empty;
        public string Username = string.Empty;
        public string ClientType = "Unknown";
        public string CurrentVirtualDirectory = "/";
        public string LastCommand = "IDLE";
        public DateTimeOffset ConnectedAtUtc;
        public DateTimeOffset LastActivityAtUtc;
        public double LastDownloadSpeedKbps;
        public double LastUploadSpeedKbps;
        public long SessionDownloadBytes;
        public long SessionUploadBytes;
        public string TransferFileName = string.Empty;
        public long TransferBytesDone;
        public long TransferBytesTotal;
        public bool IsTransferring;
        public bool TransferIsDownload;
        public DateTimeOffset TransferStartedAtUtc;
        public double RealtimeSpeedKbps;
        public int? EstimatedRemainingSeconds;
    }

    public void AppendLog(string category, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        string cleanMsg = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (cleanMsg.Length > 500) cleanMsg = cleanMsg[..500] + "...";

        lock (_logLock)
        {
            long id = ++_nextLogId;
            _logs.Enqueue(new LiveLogEntry(id, _time.GetUtcNow(), category, cleanMsg));
            while (_logs.Count > MaxLogEntries)
            {
                _logs.Dequeue();
            }
        }
    }

    public IReadOnlyList<LiveLogEntry> GetLogs(long sinceId = 0)
    {
        lock (_logLock)
        {
            if (sinceId <= 0)
            {
                return _logs.ToArray();
            }

            return _logs.Where(l => l.Id > sinceId).ToArray();
        }
    }

    public void RecordEngineConnected(string engineId)
    {
        lock (_engineLock)
        {
            _engineConnected = true;
            _lastStatusAtUtc = _time.GetUtcNow();
        }
        AppendLog("SYSTEM", $"FTP/FTPS Engine '{engineId}' connected and ready.");
    }

    public void RecordEngineDisconnected(string engineId)
    {
        lock (_engineLock)
        {
            _engineConnected = false;
            _outSpeedKbps = 0;
            _inSpeedKbps = 0;
        }
        AppendLog("WARN", $"FTP/FTPS Engine '{engineId}' disconnected.");
    }

    public void RecordEngineStatus(int activeConnections, int activeTransfers, long bytesSentTotal, long bytesReceivedTotal, long memoryRssBytes)
    {
        DateTimeOffset now = _time.GetUtcNow();
        lock (_engineLock)
        {
            _engineConnected = true;
            _activeConnections = Math.Max(0, activeConnections);
            _activeTransfers = Math.Max(0, activeTransfers);
            _memoryRssBytes = Math.Max(0, memoryRssBytes);

            if (_lastStatusAtUtc != DateTimeOffset.MinValue)
            {
                double elapsedSec = (now - _lastStatusAtUtc).TotalSeconds;
                if (elapsedSec > 0.1)
                {
                    long deltaSent = Math.Max(0, bytesSentTotal - _bytesSentTotal);
                    long deltaRecv = Math.Max(0, bytesReceivedTotal - _bytesReceivedTotal);
                    _outSpeedKbps = (deltaSent / 1024.0) / elapsedSec;
                    _inSpeedKbps = (deltaRecv / 1024.0) / elapsedSec;
                }
            }

            _bytesSentTotal = Math.Max(_bytesSentTotal, bytesSentTotal);
            _bytesReceivedTotal = Math.Max(_bytesReceivedTotal, bytesReceivedTotal);
            _lastStatusAtUtc = now;
        }
    }

    public EngineTelemetrySnapshot GetEngineSnapshot()
    {
        lock (_engineLock)
        {
            return new EngineTelemetrySnapshot(
                IsEngineConnected: _engineConnected,
                EngineStatus: _engineConnected ? "Connected" : "Stopped",
                StartedAtUtc: _startedAtUtc,
                ActiveConnections: _activeConnections,
                ActiveTransfers: _activeTransfers,
                BytesSentTotal: _bytesSentTotal,
                BytesReceivedTotal: _bytesReceivedTotal,
                OutSpeedKbps: Math.Round(_outSpeedKbps, 2),
                InSpeedKbps: Math.Round(_inSpeedKbps, 2),
                MemoryRssBytes: _memoryRssBytes);
        }
    }

    public void RecordSessionAuthenticated(ActiveSession session)
    {
        DateTimeOffset now = session.CreatedAtUtc ?? _time.GetUtcNow();
        MutableSessionTelemetry st = _sessions.GetOrAdd(session.SessionToken, _ => new MutableSessionTelemetry());
        lock (st.Sync)
        {
            st.SessionToken = session.SessionToken;
            st.ClientIp = session.ClientIp;
            st.Username = session.Username;
            st.CurrentVirtualDirectory = session.HomeVirtualPath.Value;
            st.LastCommand = "PASS ********";
            st.ConnectedAtUtc = now;
            st.LastActivityAtUtc = now;
        }
        TriggerReverseDnsIfNeeded(session.ClientIp);
        AppendLog("AUTH", $"User '{session.Username}' logged in from {session.ClientIp}.");
    }

    public void RecordSessionClosed(string sessionToken, string reason)
    {
        if (_sessions.TryRemove(sessionToken, out MutableSessionTelemetry? st))
        {
            AppendLog("AUTH", $"Session closed for '{st.Username}' ({st.ClientIp}): {reason}");
        }
    }

    public void RecordSessionCommand(string sessionToken, string clientIp, string username, string verb, string argRedacted, string? clientType, string? cwd)
    {
        DateTimeOffset now = _time.GetUtcNow();
        string cmdText = string.IsNullOrWhiteSpace(argRedacted) ? verb : $"{verb} {argRedacted}";

        if (!string.IsNullOrEmpty(sessionToken) && _sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st))
        {
            lock (st.Sync)
            {
                st.LastCommand = cmdText;
                st.LastActivityAtUtc = now;
                if (!string.IsNullOrWhiteSpace(clientType)) st.ClientType = clientType.Trim();
                if (!string.IsNullOrWhiteSpace(cwd)) st.CurrentVirtualDirectory = cwd;
            }
        }

        string actor = !string.IsNullOrWhiteSpace(username) ? $"{username}@{clientIp}" : clientIp;
        AppendLog("FTP", $"[{actor}] {cmdText}");
    }

    public void RecordTransferStarted(string sessionToken, bool isDownload, string virtualPath, long totalBytes)
    {
        DateTimeOffset now = _time.GetUtcNow();
        string fileName = Path.GetFileName(virtualPath.TrimEnd('/'));
        if (string.IsNullOrEmpty(fileName)) fileName = virtualPath;

        if (_sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st))
        {
            lock (st.Sync)
            {
                st.IsTransferring = true;
                st.TransferIsDownload = isDownload;
                st.TransferFileName = fileName;
                st.TransferBytesDone = 0;
                st.TransferBytesTotal = Math.Max(0, totalBytes);
                st.TransferStartedAtUtc = now;
                st.RealtimeSpeedKbps = 0;
                st.EstimatedRemainingSeconds = null;
                st.LastCommand = $"{(isDownload ? "RETR" : "STOR")} {fileName}";
                st.LastActivityAtUtc = now;
            }
        }
    }

    public void RecordTransferProgress(string sessionToken, bool isDownload, long bytesDone)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (!_sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st)) return;

        lock (st.Sync)
        {
            st.TransferIsDownload = isDownload;
            st.IsTransferring = true;
            st.TransferBytesDone = Math.Max(0, bytesDone);
            st.LastActivityAtUtc = now;
            double sec = Math.Max(0.1, (now - st.TransferStartedAtUtc).TotalSeconds);
            double kbps = (bytesDone / 1024.0) / sec;
            st.RealtimeSpeedKbps = Math.Round(kbps, 2);
            if (st.TransferBytesTotal > bytesDone && kbps > 0.1)
            {
                double remBytes = st.TransferBytesTotal - bytesDone;
                st.EstimatedRemainingSeconds = (int)Math.Ceiling(remBytes / (kbps * 1024.0));
            }
            else
            {
                st.EstimatedRemainingSeconds = null;
            }
        }
    }

    public void RecordTransferCompleted(string sessionToken, bool isDownload, long totalBytes)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (!_sessions.TryGetValue(sessionToken, out MutableSessionTelemetry? st)) return;

        lock (st.Sync)
        {
            double sec = Math.Max(0.1, (now - st.TransferStartedAtUtc).TotalSeconds);
            double kbps = Math.Round((Math.Max(0, totalBytes) / 1024.0) / sec, 2);
            if (isDownload)
            {
                st.SessionDownloadBytes += Math.Max(0, totalBytes);
                st.LastDownloadSpeedKbps = kbps;
            }
            else
            {
                st.SessionUploadBytes += Math.Max(0, totalBytes);
                st.LastUploadSpeedKbps = kbps;
            }

            st.IsTransferring = false;
            st.TransferFileName = string.Empty;
            st.TransferBytesDone = 0;
            st.TransferBytesTotal = 0;
            st.RealtimeSpeedKbps = 0;
            st.EstimatedRemainingSeconds = null;
            st.LastActivityAtUtc = now;
        }
    }

    public IReadOnlyList<SessionLiveTelemetrySnapshot> GetSessionSnapshots(IReadOnlyList<ActiveSession> activeSessions)
    {
        var result = new List<SessionLiveTelemetrySnapshot>(activeSessions.Count);
        foreach (ActiveSession s in activeSessions)
        {
            TriggerReverseDnsIfNeeded(s.ClientIp);
            string domain = ResolveCachedDomain(s.ClientIp);

            if (_sessions.TryGetValue(s.SessionToken, out MutableSessionTelemetry? st))
            {
                lock (st.Sync)
                {
                    result.Add(new SessionLiveTelemetrySnapshot(
                        SessionToken: s.SessionToken,
                        ClientIp: string.IsNullOrWhiteSpace(s.ClientIp) ? st.ClientIp : s.ClientIp,
                        DomainName: domain,
                        Username: s.Username,
                        ClientType: st.ClientType,
                        CurrentVirtualDirectory: st.CurrentVirtualDirectory,
                        LastCommand: st.LastCommand,
                        ConnectedAtUtc: st.ConnectedAtUtc,
                        LastActivityAtUtc: st.LastActivityAtUtc,
                        LastDownloadSpeedKbps: st.LastDownloadSpeedKbps,
                        LastUploadSpeedKbps: st.LastUploadSpeedKbps,
                        SessionDownloadBytes: st.SessionDownloadBytes,
                        SessionUploadBytes: st.SessionUploadBytes,
                        TransferFileName: st.IsTransferring ? st.TransferFileName : string.Empty,
                        TransferBytesDone: st.IsTransferring ? st.TransferBytesDone : 0,
                        TransferBytesTotal: st.IsTransferring ? st.TransferBytesTotal : 0,
                        RealtimeSpeedKbps: st.IsTransferring ? st.RealtimeSpeedKbps : 0,
                        EstimatedRemainingSeconds: st.IsTransferring ? st.EstimatedRemainingSeconds : null));
                }
            }
            else
            {
                DateTimeOffset created = s.CreatedAtUtc ?? _time.GetUtcNow();
                result.Add(new SessionLiveTelemetrySnapshot(
                    SessionToken: s.SessionToken,
                    ClientIp: s.ClientIp,
                    DomainName: domain,
                    Username: s.Username,
                    ClientType: "Unknown",
                    CurrentVirtualDirectory: s.HomeVirtualPath.Value,
                    LastCommand: "IDLE",
                    ConnectedAtUtc: created,
                    LastActivityAtUtc: created,
                    LastDownloadSpeedKbps: 0,
                    LastUploadSpeedKbps: 0,
                    SessionDownloadBytes: 0,
                    SessionUploadBytes: 0,
                    TransferFileName: string.Empty,
                    TransferBytesDone: 0,
                    TransferBytesTotal: 0,
                    RealtimeSpeedKbps: 0,
                    EstimatedRemainingSeconds: null));
            }
        }
        return result;
    }

    private string ResolveCachedDomain(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return "N/A";
        return _rdnsCache.TryGetValue(ip, out string? cached) ? cached : ip;
    }

    private void TriggerReverseDnsIfNeeded(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || _rdnsCache.ContainsKey(ip)) return;
        if (IPAddress.TryParse(ip, out IPAddress? parsed) && IPAddress.IsLoopback(parsed))
        {
            _rdnsCache[ip] = ip;
            return;
        }
        if (!_rdnsPending.TryAdd(ip, 0)) return;

        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
                IPHostEntry entry = await Dns.GetHostEntryAsync(ip, cts.Token);
                _rdnsCache[ip] = string.IsNullOrWhiteSpace(entry.HostName) ? ip : entry.HostName;
            }
            catch
            {
                _rdnsCache[ip] = ip;
            }
            finally
            {
                _rdnsPending.TryRemove(ip, out _);
            }
        });
    }
}

