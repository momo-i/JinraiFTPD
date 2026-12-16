// ============================================================================
// ファイル名 : NotificationEvent.cs
// 機能概要   : 外部モジュール向け通知チャネルが受け取るイベントデータおよび送信結果レコード
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Notifications;

/// <summary>
/// [NotificationLevel] 拡張通知チャネルへ渡されるイベント重要度レベルを表します。
/// </summary>
public enum NotificationLevel
{
    /// <summary>通常情報通知。</summary>
    Info = 0,

    /// <summary>注意喚起を伴う警告通知。</summary>
    Warning = 1,

    /// <summary>処理失敗等のエラー通知。</summary>
    Error = 2,

    /// <summary>即時対応を要する重大障害・セキュリティ通知。</summary>
    Critical = 3,
}

/// <summary>
/// [NotificationEvent] 拡張通知モジュールへ配送されるドメインイベントペイロードを表します。
/// </summary>
/// <param name="EventType">イベント識別種別文字列（例: <c>TlsCertExpiringWarning</c>）。</param>
/// <param name="Level">通知重要度レベル。</param>
/// <param name="Title">通知タイトル。</param>
/// <param name="Message">通知本文メッセージ。</param>
/// <param name="TimestampUtc">発生日時（UTC）。</param>
/// <param name="ServerName">送信元サーバー識別名（任意）。</param>
/// <param name="Metadata">チャネル固有の拡張属性マップ（任意）。</param>
public sealed record NotificationEvent(
    string EventType,
    NotificationLevel Level,
    string Title,
    string Message,
    DateTimeOffset TimestampUtc,
    string? ServerName = null,
    IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>
/// [NotificationSendResult] 通知チャネル送信処理の成否およびエラー詳細を表す不変レコードです。
/// </summary>
/// <param name="Succeeded">送信成功時は <see langword="true"/>。</param>
/// <param name="ErrorMessage">送信失敗時のエラー説明（成功時は <see langword="null"/>）。</param>
public sealed record NotificationSendResult(
    bool Succeeded,
    string? ErrorMessage = null)
{
    /// <summary>
    /// [Ok] 送信成功を表す <see cref="NotificationSendResult"/> を生成します。
    /// </summary>
    /// <returns>成功結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static NotificationSendResult Ok() => new(true);

    /// <summary>
    /// [Fail] 送信失敗を表す <see cref="NotificationSendResult"/> を生成します。
    /// </summary>
    /// <param name="errorMessage">エラー内容の説明。</param>
    /// <returns>失敗結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static NotificationSendResult Fail(string errorMessage) => new(false, errorMessage);
}

