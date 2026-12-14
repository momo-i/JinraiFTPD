// ============================================================================
// ファイル名 : EngineEventHub.cs
// 機能概要   : 接続中の Rust エンジンへホスト側コマンドイベントを配信するハブ。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Collections.Concurrent;
using System.Threading.Channels;
using Google.Protobuf.WellKnownTypes;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Contracts.Ipc.V1;

namespace JinraiFTPD.Engine.Ipc;

/// <summary>
/// 各エンジン ID ごとの有界チャネルを管理し、ホストからの制御コマンドを配信するイベントハブです。
/// </summary>
/// <param name="timeProvider">イベント発行時刻の取得に使用する時刻プロバイダー。null の場合はシステム時刻を使用します。</param>
/// <remarks>
/// 注意点：スレッドセーフに複数エンジンからの購読・配信・解除を処理します。
/// </remarks>
public sealed class EngineEventHub(TimeProvider? timeProvider = null) : ISessionKickNotifier
{
    private readonly ConcurrentDictionary<string, Channel<HostCommandEvent>> _engineChannels = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// [Subscribe] 指定したエンジン ID 向けのコマンドイベントチャネルを取得または新規作成し、リーダーを返します。
    /// </summary>
    /// <param name="engineId">購読対象のエンジン識別子。</param>
    /// <returns>ホストコマンドイベントを受信するためのチャネルリーダー。</returns>
    /// <remarks>
    /// 注意点：チャネル容量は 256 件で、満杯時は最古のイベントが破棄（DropOldest）されます。
    /// </remarks>
    public ChannelReader<HostCommandEvent> Subscribe(string engineId)
    {
        Channel<HostCommandEvent> channel = _engineChannels.GetOrAdd(
            engineId,
            static _ => Channel.CreateBounded<HostCommandEvent>(new BoundedChannelOptions(256)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false,
            }));

        return channel.Reader;
    }

    /// <summary>
    /// [Unsubscribe] 指定したエンジン ID の購読を解除し、チャネルの書き込み側を完了状態にします。
    /// </summary>
    /// <param name="engineId">購読解除対象のエンジン識別子。</param>
    /// <remarks>
    /// 注意点：対象のエンジン ID が登録されていない場合は何も行いません。
    /// </remarks>
    public void Unsubscribe(string engineId)
    {
        if (_engineChannels.TryRemove(engineId, out Channel<HostCommandEvent>? channel))
        {
            channel.Writer.TryComplete();
        }
    }

    /// <summary>
    /// [PublishConfigUpdatedAsync] 設定世代の更新イベントを現在接続中のすべてのエンジンへ配信します。
    /// </summary>
    /// <param name="newConfigGeneration">新しい設定世代番号。</param>
    /// <param name="limits">適用するランタイム制限およびサーバー設定。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>全チャネルへの書き込み完了を表す ValueTask。</returns>
    /// <remarks>
    /// 注意点：購読中チャネルの列挙時点のスナップショットに対して順次非同期書き込みを行います。
    /// </remarks>
    public async ValueTask PublishConfigUpdatedAsync(
        ulong newConfigGeneration,
        RuntimeLimits limits,
        CancellationToken ct = default)
    {
        var evt = CreateEvent();
        evt.ConfigUpdated = new ConfigGenerationUpdatedCommand
        {
            NewConfigGeneration = newConfigGeneration,
            Limits = limits,
        };

        foreach (Channel<HostCommandEvent> channel in _engineChannels.Values)
        {
            await channel.Writer.WriteAsync(evt, ct);
        }
    }

    /// <summary>
    /// [PublishRevokeSessionAsync] 指定したエンジンの特定セッションを強制切断するイベントを送信します。
    /// </summary>
    /// <param name="engineId">送信先エンジンの識別子。</param>
    /// <param name="sessionToken">強制切断対象のセッショントークン。</param>
    /// <param name="reason">切断理由を表すメッセージ。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>対象エンジンが購読中で送信できた場合は true、未接続の場合は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async ValueTask<bool> PublishRevokeSessionAsync(
        string engineId,
        string sessionToken,
        string reason,
        CancellationToken ct = default)
    {
        if (!_engineChannels.TryGetValue(engineId, out Channel<HostCommandEvent>? channel))
        {
            return false;
        }

        var evt = CreateEvent();
        evt.ForceDisconnect = new ForceDisconnectSessionCommand
        {
            SessionToken = sessionToken,
            Reason = reason,
        };

        await channel.Writer.WriteAsync(evt, ct);
        return true;
    }

    /// <summary>
    /// [DisconnectSessionAsync] ISessionKickNotifier 実装としてセッション切断通知を送信します。
    /// </summary>
    /// <param name="engineId">送信先エンジンの識別子。</param>
    /// <param name="sessionToken">切断対象のセッショントークン。</param>
    /// <param name="reason">切断理由を表すメッセージ。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>対象エンジンが購読中で送信できた場合は true、未接続の場合は false。</returns>
    /// <remarks>
    /// 注意点：内部的には PublishRevokeSessionAsync に処理を委譲します。
    /// </remarks>
    public async Task<bool> DisconnectSessionAsync(
        string engineId,
        string sessionToken,
        string reason,
        CancellationToken ct = default) =>
        await PublishRevokeSessionAsync(engineId, sessionToken, reason, ct);

    /// <summary>
    /// [PublishCancelTransferAsync] 指定したエンジン上で進行中のファイル転送をキャンセルするイベントを送信します。
    /// </summary>
    /// <param name="engineId">送信先エンジンの識別子。</param>
    /// <param name="transferId">キャンセル対象の転送識別子。</param>
    /// <param name="reason">キャンセル理由を表すメッセージ。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>対象エンジンが購読中で送信できた場合は true、未接続の場合は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async ValueTask<bool> PublishCancelTransferAsync(
        string engineId,
        string transferId,
        string reason,
        CancellationToken ct = default)
    {
        if (!_engineChannels.TryGetValue(engineId, out Channel<HostCommandEvent>? channel))
        {
            return false;
        }

        var evt = CreateEvent();
        evt.CancelTransfer = new CancelTransferCommand
        {
            TransferId = transferId,
            Reason = reason,
        };

        await channel.Writer.WriteAsync(evt, ct);
        return true;
    }

    /// <summary>
    /// [PublishShutdownAsync] 指定したエンジンへシャットダウン要求イベントを送信します。
    /// </summary>
    /// <param name="engineId">送信先エンジンの識別子。</param>
    /// <param name="graceful">グレースフルシャットダウンを行う場合は true。</param>
    /// <param name="drainTimeoutSeconds">接続ドレインの待機タイムアウト秒数。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>対象エンジンが購読中で送信できた場合は true、未接続の場合は false。</returns>
    /// <remarks>
    /// 注意点：drainTimeoutSeconds が負数の場合は 0 に切り上げられます。
    /// </remarks>
    public async ValueTask<bool> PublishShutdownAsync(
        string engineId,
        bool graceful = true,
        int drainTimeoutSeconds = 1,
        CancellationToken ct = default)
    {
        if (!_engineChannels.TryGetValue(engineId, out Channel<HostCommandEvent>? channel))
        {
            return false;
        }

        var evt = CreateEvent();
        evt.Shutdown = new ShutdownEngineCommand
        {
            Graceful = graceful,
            DrainTimeoutSeconds = (uint)Math.Max(0, drainTimeoutSeconds),
        };

        await channel.Writer.WriteAsync(evt, ct);
        return true;
    }

    /// <summary>
    /// [CreateEvent] 一意なイベント ID と発行日時を設定した HostCommandEvent インスタンスを生成します。
    /// </summary>
    /// <returns>共通ヘッダフィールドが初期化された HostCommandEvent。</returns>
    /// <remarks>
    /// 注意点：イベント ID には UUID v7 形式を使用します。
    /// </remarks>
    private HostCommandEvent CreateEvent() => new()
    {
        EventId = Guid.CreateVersion7().ToString("D"),
        IssuedAt = Timestamp.FromDateTimeOffset(_timeProvider.GetUtcNow()),
    };
}

