// ============================================================================
// ファイル名 : ClusterSyncHostedService.cs
// 機能概要   : Primary 変更時デバウンス Push 通知および Replica 起動・定期・Push 連動 Pull 同期バックグラウンドワーカー
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using JinraiFTPD.Core.Security;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ClusterSyncOptions] <see cref="ClusterSyncHostedService"/> の起動待機およびデバウンス時間オプションです。
/// </summary>
public sealed record ClusterSyncOptions(
    TimeSpan StartupDelay = default,
    TimeSpan PushDebounceDelay = default,
    TimeSpan PullDebounceDelay = default)
{
    public TimeSpan EffectiveStartupDelay => StartupDelay > TimeSpan.Zero ? StartupDelay : TimeSpan.FromSeconds(5);
    public TimeSpan EffectivePushDebounceDelay => PushDebounceDelay > TimeSpan.Zero ? PushDebounceDelay : TimeSpan.FromSeconds(2);
    public TimeSpan EffectivePullDebounceDelay => PullDebounceDelay > TimeSpan.Zero ? PullDebounceDelay : TimeSpan.FromSeconds(1);
}

/// <summary>
/// [ClusterSyncHostedService] <see cref="IClusterChangeNotifier"/> を実装し、Primary 側の暗号化 Push 配信と Replica 側の定期・即時 Pull 同期を実行します。
/// </summary>
public sealed class ClusterSyncHostedService(
    ClusterConfigService configService,
    ClusterSyncService syncService,
    ILogger<ClusterSyncHostedService> logger,
    ClusterSyncOptions? options = null) : BackgroundService, IClusterChangeNotifier
{
    private readonly ClusterSyncOptions _options = options ?? new ClusterSyncOptions();
    private readonly object _signalLock = new();
    private readonly SemaphoreSlim _signal = new(0, 1);

    private bool _pushPending;
    private string _pendingPushReason = string.Empty;
    private string _pendingPushEventType = ClusterNotifyEventTypes.ConfigUpdated;
    private bool _pullPending;
    private string _pendingPullTrigger = ClusterSyncTriggers.Push;

    /// <inheritdoc />
    public async Task NotifyChangeAsync(
        string reason,
        string eventType = ClusterNotifyEventTypes.ConfigUpdated,
        CancellationToken ct = default)
    {
        ClusterNodeConfiguration cfg = await configService.GetConfigurationAsync(ct);
        if (!string.Equals(cfg.ClusterRole, ClusterRoles.Primary, StringComparison.Ordinal))
        {
            return;
        }

        lock (_signalLock)
        {
            _pushPending = true;
            _pendingPushReason = reason;
            _pendingPushEventType = eventType;
        }

        ReleaseSignal();
    }

    /// <summary>
    /// [EnqueueReplicaPull] Primary からの Push 通知受信時に Replica の即時 Pull 同期をキューイングします。
    /// </summary>
    public void EnqueueReplicaPull(string trigger = ClusterSyncTriggers.Push)
    {
        lock (_signalLock)
        {
            _pullPending = true;
            _pendingPullTrigger = trigger;
        }

        ReleaseSignal();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(_options.EffectiveStartupDelay, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        DateTimeOffset nextScheduledPullUtc = DateTimeOffset.UtcNow;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                ClusterNodeConfiguration cfg = await configService.GetConfigurationAsync(stoppingToken);

                if (string.Equals(cfg.ClusterRole, ClusterRoles.Standalone, StringComparison.Ordinal))
                {
                    ClearPendingFlags();
                    await WaitForSignalAsync(TimeSpan.FromSeconds(15), stoppingToken);
                    continue;
                }

                if (string.Equals(cfg.ClusterRole, ClusterRoles.Primary, StringComparison.Ordinal))
                {
                    bool shouldPush;
                    string reason;
                    string eventType;
                    lock (_signalLock)
                    {
                        shouldPush = _pushPending;
                        reason = _pendingPushReason;
                        eventType = _pendingPushEventType;
                        _pushPending = false;
                        _pullPending = false;
                    }

                    if (shouldPush)
                    {
                        await Task.Delay(_options.EffectivePushDebounceDelay, stoppingToken);
                        lock (_signalLock)
                        {
                            if (_pushPending)
                            {
                                reason = _pendingPushReason;
                                eventType = _pendingPushEventType;
                                _pushPending = false;
                            }
                        }

                        ClusterNodeState nextState = await configService.IncrementRevisionAsync(ct: stoppingToken);
                        if (cfg.ClusterPushNotificationsEnabled)
                        {
                            await syncService.PushNotifyAllReplicasAsync(
                                eventType,
                                reason,
                                ClusterSyncTriggers.Push,
                                nextState.SyncRevision,
                                nextState.LastSnapshotHash,
                                stoppingToken);
                        }
                    }

                    await WaitForSignalAsync(TimeSpan.FromSeconds(15), stoppingToken);
                    continue;
                }

                if (string.Equals(cfg.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
                {
                    bool shouldPull;
                    string pullTrigger;
                    lock (_signalLock)
                    {
                        shouldPull = _pullPending;
                        pullTrigger = _pendingPullTrigger;
                        _pullPending = false;
                        _pushPending = false;
                    }

                    DateTimeOffset now = DateTimeOffset.UtcNow;
                    if (shouldPull)
                    {
                        await Task.Delay(_options.EffectivePullDebounceDelay, stoppingToken);
                        lock (_signalLock)
                        {
                            _pullPending = false;
                        }

                        await syncService.PullFromPrimaryAsync(pullTrigger, "system", "cluster-push", stoppingToken);
                        nextScheduledPullUtc = DateTimeOffset.UtcNow.AddSeconds(cfg.ClusterSyncIntervalSeconds);
                    }
                    else if (now >= nextScheduledPullUtc)
                    {
                        await syncService.PullFromPrimaryAsync(
                            nextScheduledPullUtc == DateTimeOffset.MinValue ? ClusterSyncTriggers.Startup : ClusterSyncTriggers.Scheduled,
                            "system",
                            "cluster-schedule",
                            stoppingToken);
                        nextScheduledPullUtc = DateTimeOffset.UtcNow.AddSeconds(cfg.ClusterSyncIntervalSeconds);
                    }

                    TimeSpan wait = nextScheduledPullUtc - DateTimeOffset.UtcNow;
                    if (wait < TimeSpan.FromSeconds(1))
                    {
                        wait = TimeSpan.FromSeconds(1);
                    }
                    else if (wait > TimeSpan.FromSeconds(15))
                    {
                        wait = TimeSpan.FromSeconds(15);
                    }

                    await WaitForSignalAsync(wait, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "クラスタ同期バックグラウンドループで例外が発生しました。");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }
    }

    private void ClearPendingFlags()
    {
        lock (_signalLock)
        {
            _pushPending = false;
            _pullPending = false;
        }
    }

    private void ReleaseSignal()
    {
        try
        {
            if (_signal.CurrentCount == 0)
            {
                _signal.Release();
            }
        }
        catch (SemaphoreFullException)
        {
        }
    }

    private async Task WaitForSignalAsync(TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            await _signal.WaitAsync(timeout, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
    }
}

