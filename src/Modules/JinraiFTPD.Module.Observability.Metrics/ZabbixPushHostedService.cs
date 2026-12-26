// ============================================================================
// ファイル名 : ZabbixPushHostedService.cs
// 機能概要   : Zabbix Trapper へ設定間隔ごとにメトリクスを定期送信するバックグラウンドサービス
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using JinraiFTPD.Contracts.Observability;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [ZabbixPushHostedService] 有効化かつ平文 TCP 送信許可時に、定期周期で Zabbix Trapper 送信を実行します。
/// </summary>
public sealed class ZabbixPushHostedService : BackgroundService
{
    private readonly MetricsOptions _options;
    private readonly MetricsCollector _collector;
    private readonly ZabbixSenderClient _senderClient;
    private readonly IMetricsSnapshotProvider? _snapshotProvider;
    private readonly ILogger<ZabbixPushHostedService>? _logger;

    /// <summary>
    /// [ZabbixPushHostedService] 必要な依存を受け取りバックグラウンドサービスを初期化します。
    /// </summary>
    public ZabbixPushHostedService(
        MetricsOptions options,
        MetricsCollector collector,
        ZabbixSenderClient senderClient,
        IMetricsSnapshotProvider? snapshotProvider = null,
        ILogger<ZabbixPushHostedService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(collector);
        ArgumentNullException.ThrowIfNull(senderClient);

        _options = options;
        _collector = collector;
        _senderClient = senderClient;
        _snapshotProvider = snapshotProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.ZabbixEnabled)
        {
            return;
        }

        if (!_options.AllowPlaintextZabbix)
        {
            _logger?.LogWarning("Zabbix Trapper push is enabled but AllowPlaintextZabbix is false. Periodic push is skipped.");
            return;
        }

        TimeSpan interval = _options.GetEffectivePushInterval();
        using var timer = new PeriodicTimer(interval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await PushOnceSafeAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful host shutdown
        }
    }

    /// <summary>
    /// [PushOnceSafeAsync] 1 回分の Zabbix Trapper 送信を実行し、失敗時は警告ログのみ記録して継続します。
    /// </summary>
    private async Task PushOnceSafeAsync(CancellationToken stoppingToken)
    {
        try
        {
            MetricsPointSnapshot snapshot = _collector.Collect(_snapshotProvider);
            ZabbixSendResult result = await _senderClient.SendAsync(_options, snapshot, stoppingToken).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                _logger?.LogWarning("Zabbix Trapper periodic push failed: {Message}", result.Message);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Zabbix Trapper periodic push encountered an unexpected error.");
        }
    }
}

