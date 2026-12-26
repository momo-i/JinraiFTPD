// ============================================================================
// ファイル名 : LogForwarderHostedService.cs
// 機能概要   : 有界チャネルからイベントを読み取り Syslog / SIEM HTTP（バッチ）/ Windows イベントログへ非同期配送するワーカー
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [LogForwarderHostedService] バックグラウンドで転送キューを消費し、各有効シンクへ配送します。
/// </summary>
/// <remarks>
/// 注意点：ホスト終了キャンセル時の <see cref="OperationCanceledException"/> は正常終了として捕捉します。
/// </remarks>
public sealed class LogForwarderHostedService(
    LogForwarderOptions options,
    LogForwarderDispatcher dispatcher,
    ISyslogSink syslogSink,
    ISiemHttpSink siemHttpSink,
    IWindowsEventLogSink windowsEventLogSink,
    ILogger<LogForwarderHostedService> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int maxBatchSize = options.GetEffectiveBatchSize();
        TimeSpan flushInterval = options.GetEffectiveFlushInterval();
        var batch = new List<LogForwarderEvent>(maxBatchSize);
        DateTimeOffset nextFlushUtc = DateTimeOffset.UtcNow + flushInterval;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                bool hasImmediateData = dispatcher.Reader.TryRead(out LogForwarderEvent? ev);
                if (!hasImmediateData)
                {
                    if (options.SiemHttpEnabled && batch.Count > 0)
                    {
                        TimeSpan wait = nextFlushUtc - DateTimeOffset.UtcNow;
                        if (wait <= TimeSpan.Zero)
                        {
                            await FlushSiemBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                            nextFlushUtc = DateTimeOffset.UtcNow + flushInterval;
                            continue;
                        }

                        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                        waitCts.CancelAfter(wait);
                        try
                        {
                            if (!await dispatcher.Reader.WaitToReadAsync(waitCts.Token).ConfigureAwait(false))
                            {
                                break;
                            }
                        }
                        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                        {
                            await FlushSiemBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                            nextFlushUtc = DateTimeOffset.UtcNow + flushInterval;
                        }

                        continue;
                    }

                    if (!await dispatcher.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
                    {
                        break;
                    }

                    continue;
                }

                if (ev is null)
                {
                    continue;
                }

                if (options.SyslogEnabled)
                {
                    await SendSyslogSafeAsync(ev, stoppingToken).ConfigureAwait(false);
                }

                if (options.WindowsEventLogEnabled)
                {
                    WriteWindowsEventLogSafe(ev);
                }

                if (options.SiemHttpEnabled)
                {
                    if (batch.Count == 0)
                    {
                        nextFlushUtc = DateTimeOffset.UtcNow + flushInterval;
                    }

                    batch.Add(ev);
                    if (batch.Count >= maxBatchSize)
                    {
                        await FlushSiemBatchAsync(batch, stoppingToken).ConfigureAwait(false);
                        nextFlushUtc = DateTimeOffset.UtcNow + flushInterval;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // 正常終了
        }
        finally
        {
            if (options.SiemHttpEnabled && batch.Count > 0)
            {
                using var shutdownFlushCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await FlushSiemBatchAsync(batch, shutdownFlushCts.Token).ConfigureAwait(false);
            }
        }
    }

    private async Task SendSyslogSafeAsync(LogForwarderEvent ev, CancellationToken ct)
    {
        try
        {
            SinkSendResult res = await syslogSink.SendAsync(ev, ct).ConfigureAwait(false);
            if (!res.Succeeded)
            {
                logger.LogWarning("Syslog forward failed for event {EventType}: {Message}", ev.EventType, res.Message);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Syslog forward threw unexpected exception for event {EventType}.", ev.EventType);
        }
    }

    private void WriteWindowsEventLogSafe(LogForwarderEvent ev)
    {
        try
        {
            SinkSendResult res = windowsEventLogSink.Write(ev);
            if (!res.Succeeded && OperatingSystem.IsWindows())
            {
                logger.LogWarning("Windows Event Log write failed for event {EventType}: {Message}", ev.EventType, res.Message);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Windows Event Log write threw unexpected exception for event {EventType}.", ev.EventType);
        }
    }

    private async Task FlushSiemBatchAsync(List<LogForwarderEvent> batch, CancellationToken ct)
    {
        if (batch.Count == 0)
        {
            return;
        }

        LogForwarderEvent[] snapshot = [.. batch];
        batch.Clear();

        try
        {
            SinkSendResult res = await siemHttpSink.SendBatchAsync(snapshot, ct).ConfigureAwait(false);
            if (!res.Succeeded)
            {
                logger.LogWarning("SIEM HTTP flush failed ({Count} events): {Message}", snapshot.Length, res.Message);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // シャットダウンまたはキャンセル時はそのまま終了
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "SIEM HTTP flush threw unexpected exception ({Count} events).", snapshot.Length);
        }
    }
}

