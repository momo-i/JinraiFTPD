// ============================================================================
// ファイル名 : ServerLifecycleCoordinator.cs
// 機能概要   : ホスト起動サイクルの BootId・稼働日時・停止/インプロセス再起動の排他遷移を管理するコーディネータ
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

namespace JinraiFTPD.Core.Maintenance;

/// <summary>
/// [ServerLifecycleState] サーバーホストの現在ライフサイクル状態を表します。
/// </summary>
public enum ServerLifecycleState
{
    /// <summary>通常稼働中（またはメンテナンスモードのみ有効）。</summary>
    Running = 0,

    /// <summary>グレースフル停止（プロセス終了）処理中。</summary>
    ShuttingDown = 1,

    /// <summary>インプロセス・ホスト再起動処理中。</summary>
    Restarting = 2,
}

/// <summary>
/// [ServerExitAction] 内側 WebApplication ホスト終了後に外側ランナーが取るべき後続アクションを表します。
/// </summary>
public enum ServerExitAction
{
    /// <summary>外部シグナル等による通常終了（再起動ループへ入らない）。</summary>
    None = 0,

    /// <summary>管理 API からの完全停止要求（再起動ループを抜けプロセス終了）。</summary>
    Shutdown = 1,

    /// <summary>管理 API からのインプロセス再起動要求（構成を再読込して新ホスト起動）。</summary>
    Restart = 2,
}

/// <summary>
/// [IServerLifecycleCoordinator] 起動サイクル識別子（<see cref="BootId"/>）および停止／再起動の排他遷移制御を提供する契約です。
/// </summary>
public interface IServerLifecycleCoordinator
{
    /// <summary>起動サイクルごとに一意に生成される識別子（32 桁 hex）。</summary>
    string BootId { get; }

    /// <summary>現在の起動サイクル開始日時（UTC）。</summary>
    DateTimeOffset StartedAtUtc { get; }

    /// <summary>現在のライフサイクル状態。</summary>
    ServerLifecycleState State { get; }

    /// <summary>確定した終了後アクション。</summary>
    ServerExitAction RequestedExitAction { get; }

    /// <summary>
    /// [TryBeginShutdown] 通常稼働状態からグレースフル停止（プロセス終了）状態へ原子的に遷移します。
    /// </summary>
    /// <param name="currentState">遷移成否判定時点の状態。</param>
    /// <returns>遷移に成功した場合は <see langword="true"/>。既に停止中または再起動中の場合は <see langword="false"/>。</returns>
    bool TryBeginShutdown(out ServerLifecycleState currentState);

    /// <summary>
    /// [TryBeginRestart] 通常稼働状態からインプロセス再起動状態へ原子的に遷移します。
    /// </summary>
    /// <param name="currentState">遷移成否判定時点の状態。</param>
    /// <returns>遷移に成功した場合は <see langword="true"/>。既に停止中または再起動中の場合は <see langword="false"/>。</returns>
    bool TryBeginRestart(out ServerLifecycleState currentState);
}

/// <summary>
/// [ServerLifecycleCoordinator] スレッドセーフにサーバー起動サイクル状態と停止／再起動要求を管理する既定実装です。
/// </summary>
/// <param name="timeProvider">起動日時取得用の時刻プロバイダー（省略時はシステム時刻）。</param>
public sealed class ServerLifecycleCoordinator(TimeProvider? timeProvider = null) : IServerLifecycleCoordinator
{
    private readonly object _sync = new();
    private ServerLifecycleState _state = ServerLifecycleState.Running;
    private ServerExitAction _requestedExitAction = ServerExitAction.None;

    /// <inheritdoc />
    public string BootId { get; } = Guid.NewGuid().ToString("N");

    /// <inheritdoc />
    public DateTimeOffset StartedAtUtc { get; } = (timeProvider ?? TimeProvider.System).GetUtcNow();

    /// <inheritdoc />
    public ServerLifecycleState State
    {
        get
        {
            lock (_sync)
            {
                return _state;
            }
        }
    }

    /// <inheritdoc />
    public ServerExitAction RequestedExitAction
    {
        get
        {
            lock (_sync)
            {
                return _requestedExitAction;
            }
        }
    }

    /// <inheritdoc />
    public bool TryBeginShutdown(out ServerLifecycleState currentState)
    {
        lock (_sync)
        {
            if (_state != ServerLifecycleState.Running)
            {
                currentState = _state;
                return false;
            }

            _state = ServerLifecycleState.ShuttingDown;
            _requestedExitAction = ServerExitAction.Shutdown;
            currentState = _state;
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryBeginRestart(out ServerLifecycleState currentState)
    {
        lock (_sync)
        {
            if (_state != ServerLifecycleState.Running)
            {
                currentState = _state;
                return false;
            }

            _state = ServerLifecycleState.Restarting;
            _requestedExitAction = ServerExitAction.Restart;
            currentState = _state;
            return true;
        }
    }
}

