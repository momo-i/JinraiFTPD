// ============================================================================
// ファイル名 : MaintenanceCoordinator.cs
// 機能概要   : メンテナンスモード(ドレイン)およびグレースフル停止の状態・接続/転送カウンタ・安全停止判定をスレッドセーフに管理するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-20
// ============================================================================

using System.Collections.Concurrent;

namespace JinraiFTPD.Core.Maintenance;

/// <summary>
/// [MaintenanceStatusSnapshot] 現在のメンテナンスモードおよびグレースフル停止状態のスナップショットを表します。
/// </summary>
/// <param name="IsMaintenanceMode">メンテナンスモードが有効な場合は <see langword="true"/>。</param>
/// <param name="Reason">メンテナンスまたは停止理由(任意)。</param>
/// <param name="EnteredAtUtc">メンテナンスモード開始日時(UTC)。解除中は <see langword="null"/>。</param>
/// <param name="IsShuttingDown">グレースフル停止処理が進行中の場合は <see langword="true"/>。</param>
/// <param name="ActiveSessionCount">現在のアクティブ FTP セッション数。</param>
/// <param name="ActiveTransferCount">現在進行中のファイル転送数(RETR/STOR/APPE 等)。</param>
/// <param name="CanShutdownSafely">メンテナンスモード有効かつ進行中転送が 0 件で安全停止可能な場合は <see langword="true"/>。</param>
/// <param name="ShutdownTimeoutSeconds">グレースフル停止または再起動時の最大待機秒数(未要求時は <see langword="null"/>)。</param>
/// <param name="ShutdownRequestedAtUtc">グレースフル停止または再起動要求日時(UTC)。</param>
/// <param name="IsRestarting">インプロセス再起動処理が進行中の場合は <see langword="true"/>。</param>
/// <param name="BootId">現在の起動サイクル識別子。</param>
/// <param name="StartedAtUtc">現在の起動サイクル開始日時(UTC)。</param>
/// <param name="LifecycleState">現在のライフサイクル状態。</param>
public sealed record MaintenanceStatusSnapshot(
    bool IsMaintenanceMode,
    string? Reason,
    DateTimeOffset? EnteredAtUtc,
    bool IsShuttingDown,
    int ActiveSessionCount,
    int ActiveTransferCount,
    bool CanShutdownSafely,
    int? ShutdownTimeoutSeconds = null,
    DateTimeOffset? ShutdownRequestedAtUtc = null,
    bool IsRestarting = false,
    string? BootId = null,
    DateTimeOffset? StartedAtUtc = null,
    ServerLifecycleState LifecycleState = ServerLifecycleState.Running);

/// <summary>
/// [DrainWaitResult] グレースフル停止時の転送ドレイン待機結果を表します。
/// </summary>
/// <param name="CompletedCleanly">タイムアウト前に進行中転送がすべて 0 件になり完了した場合は <see langword="true"/>。</param>
/// <param name="TimedOut">待機タイムアウトに到達して終了へ進んだ場合は <see langword="true"/>。</param>
/// <param name="Elapsed">待機に要した経過時間。</param>
/// <param name="RemainingTransfers">待機終了時点の残存転送数。</param>
/// <param name="RemainingSessions">待機終了時点の残存セッション数。</param>
public sealed record DrainWaitResult(
    bool CompletedCleanly,
    bool TimedOut,
    TimeSpan Elapsed,
    int RemainingTransfers,
    int RemainingSessions);

/// <summary>
/// [IMaintenanceMetricsProvider] 実行中のセッション数・進行中ファイル転送数のライブ値を供給する契約です。
/// </summary>
public interface IMaintenanceMetricsProvider
{
    /// <summary>
    /// [GetLiveCounts] 現在のアクティブセッション数および進行中転送数を取得します。
    /// </summary>
    /// <returns>アクティブセッション数と進行中転送数のタプル。</returns>
    (int ActiveSessions, int ActiveTransfers) GetLiveCounts();
}

/// <summary>
/// [IMaintenanceStateNotifier] メンテナンスモード変更時に Rust エンジンなど外部コンポーネントへ即時反映する契約です。
/// </summary>
public interface IMaintenanceStateNotifier
{
    /// <summary>
    /// [NotifyMaintenanceModeChangedAsync] メンテナンス状態の変更を非同期通知します。
    /// </summary>
    /// <param name="enabled">メンテナンスモード有効フラグ。</param>
    /// <param name="reason">メンテナンス理由。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>通知処理を表すタスク。</returns>
    Task NotifyMaintenanceModeChangedAsync(bool enabled, string? reason, CancellationToken ct = default);
}

/// <summary>
/// [IMaintenanceCoordinator] メンテナンスモード(ドレイン)およびグレースフル停止の協調制御を提供する契約です。
/// </summary>
public interface IMaintenanceCoordinator
{
    /// <summary>現在メンテナンスモードが有効かどうかを取得します。</summary>
    bool IsMaintenanceMode { get; }

    /// <summary>現在グレースフル停止処理中かどうかを取得します。</summary>
    bool IsShuttingDown { get; }

    /// <summary>現在インプロセス再起動処理中かどうかを取得します。</summary>
    bool IsRestarting => false;

    /// <summary>現在のメンテナンスまたは停止理由を取得します。</summary>
    string? Reason { get; }

    /// <summary>規定のグレースフル停止最大待機秒数(60 秒)を取得します。</summary>
    int DefaultShutdownTimeoutSeconds { get; }

    /// <summary>直近のグレースフル停止要求で指定された最大待機秒数を取得します。</summary>
    int? PendingShutdownTimeoutSeconds { get; }

    /// <summary>ドレイン待機が完了(またはスキップ)済みかどうかを取得します。</summary>
    bool IsDrainCompleted { get; }

    /// <summary>
    /// [GetSnapshot] 現在のメンテナンス状態・セッション数・転送数・安全停止判定を取得します。
    /// </summary>
    /// <returns>スナップショット。</returns>
    MaintenanceStatusSnapshot GetSnapshot();

    /// <summary>
    /// [SetMaintenanceModeAsync] メンテナンスモードの ON / OFF を切り替え、登録済みリスナーへ通知します。
    /// </summary>
    /// <param name="enabled">有効化する場合は <see langword="true"/>、解除する場合は <see langword="false"/>。</param>
    /// <param name="reason">メンテナンス理由(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後の状態スナップショット。</returns>
    Task<MaintenanceStatusSnapshot> SetMaintenanceModeAsync(bool enabled, string? reason = null, CancellationToken ct = default);

    /// <summary>
    /// [BeginGracefulShutdownAsync] メンテナンスモードを有効化し、グレースフル停止状態へ移行します。
    /// </summary>
    /// <param name="timeoutSeconds">進行中転送完了を待機する最大秒数(0〜600 秒)。</param>
    /// <param name="reason">停止理由(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>移行後の状態スナップショット。</returns>
    Task<MaintenanceStatusSnapshot> BeginGracefulShutdownAsync(int timeoutSeconds = 60, string? reason = null, CancellationToken ct = default);

    /// <summary>
    /// [BeginGracefulRestartAsync] メンテナンスモードを有効化し、インプロセス再起動状態へ移行します。
    /// </summary>
    /// <param name="timeoutSeconds">進行中転送完了を待機する最大秒数(0〜600 秒)。</param>
    /// <param name="reason">再起動理由(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>移行後の状態スナップショット。</returns>
    Task<MaintenanceStatusSnapshot> BeginGracefulRestartAsync(int timeoutSeconds = 60, string? reason = null, CancellationToken ct = default)
        => BeginGracefulShutdownAsync(timeoutSeconds, reason, ct);

    /// <summary>
    /// [WaitForDrainAsync] 進行中ファイル転送数が 0 になるまで、指定タイムアウトを上限に待機します。
    /// </summary>
    /// <param name="timeout">最大待機時間。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ドレイン待機結果。</returns>
    Task<DrainWaitResult> WaitForDrainAsync(TimeSpan timeout, CancellationToken ct = default);

    /// <summary>
    /// [IncrementActiveSessions] アクティブ FTP セッション数を 1 加算します。
    /// </summary>
    void IncrementActiveSessions();

    /// <summary>
    /// [DecrementActiveSessions] アクティブ FTP セッション数を 1 減算します。
    /// </summary>
    void DecrementActiveSessions();

    /// <summary>
    /// [IncrementActiveTransfers] 進行中ファイル転送数を 1 加算します。
    /// </summary>
    void IncrementActiveTransfers();

    /// <summary>
    /// [DecrementActiveTransfers] 進行中ファイル転送数を 1 減算し、ドレイン待機タスクへ完了通知を送ります。
    /// </summary>
    void DecrementActiveTransfers();

    /// <summary>
    /// [NotifyTransferCountChanged] 外部プロバイダー上の転送数変化を通知し、ドレイン待機チェックを即時再評価させます。
    /// </summary>
    void NotifyTransferCountChanged();

    /// <summary>
    /// [RegisterMetricsProvider] セッション数および転送数のライブ計測プロバイダーを登録します。
    /// </summary>
    /// <param name="provider">メトリクスプロバイダー。</param>
    void RegisterMetricsProvider(IMaintenanceMetricsProvider provider);

    /// <summary>
    /// [RegisterStateNotifier] メンテナンス状態変更時の通知先(Rust エンジン設定配信ストア等)を登録します。
    /// </summary>
    /// <param name="notifier">状態変更通知先。</param>
    void RegisterStateNotifier(IMaintenanceStateNotifier notifier);
}

/// <summary>
/// [MaintenanceCoordinator] スレッドセーフにメンテナンス状態・転送ドレイン待機・安全停止/再起動判定を管理する既定実装です。
/// </summary>
/// <param name="timeProvider">時刻取得および待機タイマー用のプロバイダー(省略時はシステム時刻)。</param>
/// <param name="lifecycleCoordinator">起動サイクルおよび停止／再起動の排他遷移を管理するコーディネータ(省略時は内部生成)。</param>
public sealed class MaintenanceCoordinator(
    TimeProvider? timeProvider = null,
    IServerLifecycleCoordinator? lifecycleCoordinator = null) : IMaintenanceCoordinator
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly IServerLifecycleCoordinator _lifecycleCoordinator = lifecycleCoordinator ?? new ServerLifecycleCoordinator(timeProvider);
    private readonly object _sync = new();
    private readonly ConcurrentDictionary<IMaintenanceMetricsProvider, byte> _metricsProviders = new();
    private readonly ConcurrentDictionary<IMaintenanceStateNotifier, byte> _notifiers = new();

    private bool _isMaintenanceMode;
    private bool _isShuttingDown;
    private bool _isRestarting;
    private bool _isDrainCompleted;
    private string? _reason;
    private DateTimeOffset? _enteredAtUtc;
    private int? _shutdownTimeoutSeconds;
    private DateTimeOffset? _shutdownRequestedAtUtc;
    private int _trackedSessions;
    private int _trackedTransfers;
    private TaskCompletionSource<bool> _transferChangedSignal = CreateSignal();

    /// <summary>規定のグレースフル停止最大待機秒数(60 秒)。</summary>
    public int DefaultShutdownTimeoutSeconds => 60;

    /// <inheritdoc />
    public bool IsMaintenanceMode
    {
        get { lock (_sync) return _isMaintenanceMode; }
    }

    /// <inheritdoc />
    public bool IsShuttingDown
    {
        get { lock (_sync) return _isShuttingDown; }
    }

    /// <inheritdoc />
    public bool IsRestarting
    {
        get { lock (_sync) return _isRestarting; }
    }

    /// <inheritdoc />
    public string? Reason
    {
        get { lock (_sync) return _reason; }
    }

    /// <inheritdoc />
    public int? PendingShutdownTimeoutSeconds
    {
        get { lock (_sync) return _shutdownTimeoutSeconds; }
    }

    /// <inheritdoc />
    public bool IsDrainCompleted
    {
        get { lock (_sync) return _isDrainCompleted; }
    }

    /// <inheritdoc />
    public MaintenanceStatusSnapshot GetSnapshot()
    {
        int externalSessions = 0;
        int externalTransfers = 0;
        foreach (IMaintenanceMetricsProvider provider in _metricsProviders.Keys)
        {
            (int s, int t) = provider.GetLiveCounts();
            externalSessions = Math.Max(externalSessions, Math.Max(0, s));
            externalTransfers = Math.Max(externalTransfers, Math.Max(0, t));
        }

        lock (_sync)
        {
            int activeSessions = Math.Max(_trackedSessions, externalSessions);
            int activeTransfers = Math.Max(_trackedTransfers, externalTransfers);
            bool canShutdownSafely = _isMaintenanceMode && activeTransfers == 0;
            return new MaintenanceStatusSnapshot(
                IsMaintenanceMode: _isMaintenanceMode,
                Reason: _reason,
                EnteredAtUtc: _enteredAtUtc,
                IsShuttingDown: _isShuttingDown,
                ActiveSessionCount: activeSessions,
                ActiveTransferCount: activeTransfers,
                CanShutdownSafely: canShutdownSafely,
                ShutdownTimeoutSeconds: _shutdownTimeoutSeconds,
                ShutdownRequestedAtUtc: _shutdownRequestedAtUtc,
                IsRestarting: _isRestarting,
                BootId: _lifecycleCoordinator.BootId,
                StartedAtUtc: _lifecycleCoordinator.StartedAtUtc,
                LifecycleState: _lifecycleCoordinator.State);
        }
    }

    /// <inheritdoc />
    public async Task<MaintenanceStatusSnapshot> SetMaintenanceModeAsync(
        bool enabled,
        string? reason = null,
        CancellationToken ct = default)
    {
        string? cleanReason = NormalizeReason(reason);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        lock (_sync)
        {
            if (enabled)
            {
                if (!_isMaintenanceMode)
                {
                    _enteredAtUtc = now;
                }
                _isMaintenanceMode = true;
                _reason = cleanReason ?? _reason;
                _isDrainCompleted = false;
            }
            else
            {
                _isMaintenanceMode = false;
                _reason = null;
                _enteredAtUtc = null;
                if (!_isShuttingDown && !_isRestarting)
                {
                    _isDrainCompleted = false;
                }
            }
        }

        await NotifyAllAsync(enabled, cleanReason, ct);
        return GetSnapshot();
    }

    /// <inheritdoc />
    public async Task<MaintenanceStatusSnapshot> BeginGracefulShutdownAsync(
        int timeoutSeconds = 60,
        string? reason = null,
        CancellationToken ct = default)
    {
        int clampedTimeout = Math.Clamp(timeoutSeconds, 0, 600);
        string? cleanReason = NormalizeReason(reason);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string effectiveReason;

        lock (_sync)
        {
            if (!_isMaintenanceMode)
            {
                _enteredAtUtc = now;
            }
            _isMaintenanceMode = true;
            _isShuttingDown = true;
            _isRestarting = false;
            _isDrainCompleted = false;
            _shutdownTimeoutSeconds = clampedTimeout;
            _shutdownRequestedAtUtc ??= now;
            _reason = cleanReason ?? _reason ?? "グレースフル停止を実行中";
            effectiveReason = _reason;
        }

        await NotifyAllAsync(true, effectiveReason, ct);
        return GetSnapshot();
    }

    /// <inheritdoc />
    public async Task<MaintenanceStatusSnapshot> BeginGracefulRestartAsync(
        int timeoutSeconds = 60,
        string? reason = null,
        CancellationToken ct = default)
    {
        int clampedTimeout = Math.Clamp(timeoutSeconds, 0, 600);
        string? cleanReason = NormalizeReason(reason);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string effectiveReason;

        lock (_sync)
        {
            if (!_isMaintenanceMode)
            {
                _enteredAtUtc = now;
            }
            _isMaintenanceMode = true;
            _isShuttingDown = false;
            _isRestarting = true;
            _isDrainCompleted = false;
            _shutdownTimeoutSeconds = clampedTimeout;
            _shutdownRequestedAtUtc ??= now;
            _reason = cleanReason ?? _reason ?? "サーバー再起動を実行中";
            effectiveReason = _reason;
        }

        await NotifyAllAsync(true, effectiveReason, ct);
        return GetSnapshot();
    }

    /// <inheritdoc />
    public async Task<DrainWaitResult> WaitForDrainAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        DateTimeOffset start = _timeProvider.GetUtcNow();
        TimeSpan safeTimeout = timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout;
        DateTimeOffset deadline = start + safeTimeout;

        while (true)
        {
            MaintenanceStatusSnapshot snap = GetSnapshot();
            if (snap.ActiveTransferCount <= 0)
            {
                lock (_sync) _isDrainCompleted = true;
                return new DrainWaitResult(
                    CompletedCleanly: true,
                    TimedOut: false,
                    Elapsed: _timeProvider.GetUtcNow() - start,
                    RemainingTransfers: 0,
                    RemainingSessions: snap.ActiveSessionCount);
            }

            DateTimeOffset now = _timeProvider.GetUtcNow();
            if (now >= deadline || ct.IsCancellationRequested)
            {
                lock (_sync) _isDrainCompleted = true;
                return new DrainWaitResult(
                    CompletedCleanly: false,
                    TimedOut: now >= deadline,
                    Elapsed: now - start,
                    RemainingTransfers: snap.ActiveTransferCount,
                    RemainingSessions: snap.ActiveSessionCount);
            }

            TimeSpan remaining = deadline - now;
            TimeSpan stepDelay = remaining < TimeSpan.FromMilliseconds(50)
                ? remaining
                : TimeSpan.FromMilliseconds(50);

            Task signalTask;
            lock (_sync)
            {
                signalTask = _transferChangedSignal.Task;
            }

            Task delayTask = Task.Delay(stepDelay, _timeProvider, ct);
            try
            {
                await Task.WhenAny(signalTask, delayTask);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                MaintenanceStatusSnapshot canceledSnap = GetSnapshot();
                lock (_sync) _isDrainCompleted = true;
                return new DrainWaitResult(
                    CompletedCleanly: canceledSnap.ActiveTransferCount <= 0,
                    TimedOut: false,
                    Elapsed: _timeProvider.GetUtcNow() - start,
                    RemainingTransfers: canceledSnap.ActiveTransferCount,
                    RemainingSessions: canceledSnap.ActiveSessionCount);
            }
        }
    }

    /// <inheritdoc />
    public void IncrementActiveSessions()
    {
        lock (_sync)
        {
            _trackedSessions++;
        }
    }

    /// <inheritdoc />
    public void DecrementActiveSessions()
    {
        lock (_sync)
        {
            _trackedSessions = Math.Max(0, _trackedSessions - 1);
        }
    }

    /// <inheritdoc />
    public void IncrementActiveTransfers()
    {
        lock (_sync)
        {
            _trackedTransfers++;
        }
    }

    /// <inheritdoc />
    public void DecrementActiveTransfers()
    {
        lock (_sync)
        {
            _trackedTransfers = Math.Max(0, _trackedTransfers - 1);
            SignalTransferChangedUnsafe();
        }
    }

    /// <inheritdoc />
    public void NotifyTransferCountChanged()
    {
        lock (_sync)
        {
            SignalTransferChangedUnsafe();
        }
    }

    /// <inheritdoc />
    public void RegisterMetricsProvider(IMaintenanceMetricsProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _metricsProviders.TryAdd(provider, 0);
    }

    /// <inheritdoc />
    public void RegisterStateNotifier(IMaintenanceStateNotifier notifier)
    {
        ArgumentNullException.ThrowIfNull(notifier);
        _notifiers.TryAdd(notifier, 0);
    }

    private void SignalTransferChangedUnsafe()
    {
        TaskCompletionSource<bool> current = _transferChangedSignal;
        _transferChangedSignal = CreateSignal();
        current.TrySetResult(true);
    }

    private async Task NotifyAllAsync(bool enabled, string? reason, CancellationToken ct)
    {
        foreach (IMaintenanceStateNotifier notifier in _notifiers.Keys)
        {
            try
            {
                await notifier.NotifyMaintenanceModeChangedAsync(enabled, reason, ct);
            }
            catch
            {
                // Best-effort notification so coordinator state transitions cannot be blocked by disconnected engines
            }
        }
    }

    private static TaskCompletionSource<bool> CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static string? NormalizeReason(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
}

