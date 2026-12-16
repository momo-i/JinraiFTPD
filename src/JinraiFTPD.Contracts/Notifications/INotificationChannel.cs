// ============================================================================
// ファイル名 : INotificationChannel.cs
// 機能概要   : 拡張モジュールが独自通知先（Slack / Discord / Syslog 等）を提供する契約インターフェース
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Notifications;

/// <summary>
/// [INotificationChannel] イベント通知を外部サービスまたはローカルチャネルへ送信する拡張チャネル契約です。
/// </summary>
/// <remarks>
/// 注意点：既存の <c>JinraiFTPD.Core.Notifications.NotificationEvent</c> との互換ブリッジは次段階ディスパッチャ側で提供し、Contracts は Core へ依存しない疎結合を維持します。
/// </remarks>
public interface INotificationChannel
{
    /// <summary>
    /// [ChannelId] チャネル種別の一意識別子（例: <c>jinrai.notify.slack</c>）を取得します。
    /// </summary>
    string ChannelId { get; }

    /// <summary>
    /// [DisplayName] 管理 UI 等に表示するチャネル名を取得します。
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// [SendAsync] 指定された通知イベントをチャネルへ非同期送信します。
    /// </summary>
    /// <param name="notification">送信対象の通知イベント。</param>
    /// <param name="cancellationToken">キャンセル監視用トークン。</param>
    /// <returns>送信成否を表す <see cref="NotificationSendResult"/>。</returns>
    /// <remarks>
    /// 注意点：例外をそのまま送出する代わりに可能な限り <see cref="NotificationSendResult.Fail"/> で失敗理由を返却してください。
    /// </remarks>
    Task<NotificationSendResult> SendAsync(
        NotificationEvent notification,
        CancellationToken cancellationToken = default);
}

