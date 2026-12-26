// ============================================================================
// ファイル名 : LogForwarderDispatcher.cs
// 機能概要   : ノンブロッキング有界チャネル（DropOldest）・フィルタ・各シンク接続テスト統括ディスパッチャ
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Diagnostics;
using System.Threading.Channels;
using JinraiFTPD.Contracts.Observability;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [LogForwarderSinkTestResult] 接続テストにおける個別転送シンクの診断結果 DTO です。
/// </summary>
public sealed record LogForwarderSinkTestResult(
    string Sink,
    bool Enabled,
    bool Succeeded,
    long LatencyMs,
    string Message);

/// <summary>
/// [LogForwarderTestResponse] <c>POST /api/v1/modules/jinrai.observability.logforwarder/test</c> の応答 DTO です。
/// </summary>
public sealed record LogForwarderTestResponse(
    bool AllSucceeded,
    IReadOnlyList<LogForwarderSinkTestResult> Results,
    string Summary);

/// <summary>
/// [LogForwarderDispatcher] FTP/セキュリティ/監査イベントをフィルタリングし、有界チャネルへ非同期投入します。
/// </summary>
public sealed class LogForwarderDispatcher : IObservabilityEventSink
{
    private readonly LogForwarderOptions _options;
    private readonly ISyslogSink _syslogSink;
    private readonly ISiemHttpSink _siemHttpSink;
    private readonly IWindowsEventLogSink _windowsEventLogSink;
    private readonly HashSet<string> _enabledEvents;
    private readonly LogForwarderSeverity _minSeverity;
    private readonly Channel<LogForwarderEvent> _channel;
    private long _droppedCount;

    /// <summary>
    /// [LogForwarderDispatcher] ディスパッチャと内部有界チャネルを初期化します。
    /// </summary>
    public LogForwarderDispatcher(
        LogForwarderOptions options,
        ISyslogSink syslogSink,
        ISiemHttpSink siemHttpSink,
        IWindowsEventLogSink windowsEventLogSink)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(syslogSink);
        ArgumentNullException.ThrowIfNull(siemHttpSink);
        ArgumentNullException.ThrowIfNull(windowsEventLogSink);

        _options = options;
        _syslogSink = syslogSink;
        _siemHttpSink = siemHttpSink;
        _windowsEventLogSink = windowsEventLogSink;
        _enabledEvents = options.GetEffectiveEventSet();
        _minSeverity = options.GetEffectiveMinimumSeverity();

        int capacity = options.GetEffectiveQueueCapacity();
        _channel = Channel.CreateBounded<LogForwarderEvent>(
            new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            },
            _ => Interlocked.Increment(ref _droppedCount));
    }

    /// <summary>チャネル飽和により破棄された累計イベント件数を取得します。</summary>
    public long DroppedCount => Interlocked.Read(ref _droppedCount);

    /// <summary>バックグラウンドワーカー用の読み取りチャネルを取得します。</summary>
    internal ChannelReader<LogForwarderEvent> Reader => _channel.Reader;

    /// <inheritdoc />
    public void Publish(ObservabilityEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        LogForwarderSeverity severity = LogForwarderEvent.ParseSeverity(logEvent.Severity);
        int eventId = LogForwarderEvent.MapEventId(logEvent.Category, logEvent.EventType);
        var normalized = new LogForwarderEvent(
            EventId: eventId,
            Category: logEvent.Category,
            EventType: logEvent.EventType,
            Severity: severity,
            Message: logEvent.Message,
            TimestampUtc: logEvent.TimestampUtc,
            Username: logEvent.Username,
            RemoteIp: logEvent.RemoteIp,
            VirtualPath: logEvent.VirtualPath,
            TargetResource: logEvent.TargetResource,
            Outcome: logEvent.Outcome,
            BytesTransferred: logEvent.BytesTransferred,
            Attributes: LogForwarderEvent.SanitizeAttributes(logEvent.Attributes));

        Enqueue(normalized);
    }

    /// <summary>
    /// [Enqueue] フィルタ条件（対象イベント種別・最小重要度）を評価し、ノンブロッキングでキューへ投入します。
    /// </summary>
    /// <returns>投入した場合は <see langword="true"/>、フィルタ除外時は <see langword="false"/>。</returns>
    public bool Enqueue(LogForwarderEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);

        if (ev.Severity < _minSeverity)
        {
            return false;
        }

        string filterKey = ResolveFilterKey(ev);
        if (_enabledEvents.Count == 0 || !_enabledEvents.Contains(filterKey))
        {
            return false;
        }

        return _channel.Writer.TryWrite(ev);
    }

    /// <summary>
    /// [RunConnectionTestAsync] 有効な転送先（または指定ターゲット）へテストイベントを送信して疎通結果を返します。
    /// </summary>
    public async Task<LogForwarderTestResponse> RunConnectionTestAsync(
        IReadOnlyCollection<string>? targets = null,
        CancellationToken ct = default)
    {
        bool filterTargets = targets is { Count: > 0 };
        var requested = filterTargets
            ? new HashSet<string>(targets!.Select(static t => (t ?? string.Empty).Trim()), StringComparer.OrdinalIgnoreCase)
            : null;

        bool shouldTestSyslog = filterTargets
            ? requested!.Contains("Syslog")
            : _options.SyslogEnabled;
        bool shouldTestSiem = filterTargets
            ? requested!.Contains("SiemHttp")
            : _options.SiemHttpEnabled;
        bool shouldTestWinLog = filterTargets
            ? requested!.Contains("WindowsEventLog")
            : _options.WindowsEventLogEnabled;

        var testEvent = new LogForwarderEvent(
            EventId: LogForwarderEventIds.Audit,
            Category: "Audit",
            EventType: "ConnectionTest",
            Severity: LogForwarderSeverity.Info,
            Message: "JinraiFTPD SIEM & ログ転送の接続テストイベントです。",
            TimestampUtc: DateTimeOffset.UtcNow,
            Username: "system:test",
            RemoteIp: "127.0.0.1",
            Outcome: "Test");

        var results = new List<LogForwarderSinkTestResult>();

        if (shouldTestSyslog)
        {
            var sw = Stopwatch.StartNew();
            SinkSendResult res = await _syslogSink.SendAsync(testEvent, ct).ConfigureAwait(false);
            sw.Stop();
            results.Add(new LogForwarderSinkTestResult("Syslog", _options.SyslogEnabled, res.Succeeded, sw.ElapsedMilliseconds, res.Message));
        }

        if (shouldTestSiem)
        {
            var sw = Stopwatch.StartNew();
            SinkSendResult res = await _siemHttpSink.SendBatchAsync([testEvent], ct).ConfigureAwait(false);
            sw.Stop();
            results.Add(new LogForwarderSinkTestResult("SiemHttp", _options.SiemHttpEnabled, res.Succeeded, sw.ElapsedMilliseconds, res.Message));
        }

        if (shouldTestWinLog)
        {
            var sw = Stopwatch.StartNew();
            SinkSendResult res = _windowsEventLogSink.Write(testEvent);
            sw.Stop();
            results.Add(new LogForwarderSinkTestResult("WindowsEventLog", _options.WindowsEventLogEnabled, res.Succeeded, sw.ElapsedMilliseconds, res.Message));
        }

        if (results.Count == 0)
        {
            return new LogForwarderTestResponse(
                AllSucceeded: false,
                Results: [],
                Summary: "テスト対象の転送先が有効になっていません。");
        }

        bool allOk = results.All(static r => r.Succeeded);
        int okCount = results.Count(static r => r.Succeeded);
        string summary = allOk
            ? $"全 {results.Count} 件の転送先への接続テストに成功しました。"
            : $"{results.Count} 件中 {okCount} 件成功しました。失敗した転送先の詳細を確認してください。";

        return new LogForwarderTestResponse(allOk, results, summary);
    }

    private static string ResolveFilterKey(LogForwarderEvent ev) => ev.EventId switch
    {
        LogForwarderEventIds.LoginSuccess => "LoginSuccess",
        LogForwarderEventIds.LoginFailed => "LoginFailed",
        LogForwarderEventIds.FileTransfer => "FileTransfer",
        LogForwarderEventIds.FileChange => "FileChange",
        LogForwarderEventIds.Security => "Security",
        LogForwarderEventIds.Audit => "Audit",
        _ => ev.Category,
    };
}

