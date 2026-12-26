// ============================================================================
// ファイル名 : IObservabilityEventSink.cs
// 機能概要   : セキュリティ・監査・システム運用イベントを外部ログ転送モジュール等へ非同期配送する共通シンク契約
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

namespace JinraiFTPD.Contracts.Observability;

/// <summary>
/// [ObservabilityEvent] 監査ログ・セキュリティ通知・システムイベントを表す正規化済み運用イベントです。
/// </summary>
/// <param name="Category">イベントカテゴリ（<c>Security</c> / <c>Audit</c> / <c>System</c> 等）。</param>
/// <param name="EventType">細分類イベント種別識別子。</param>
/// <param name="Severity">重要度（<c>Info</c> / <c>Notice</c> / <c>Warning</c> / <c>Error</c>）。</param>
/// <param name="Message">機密情報を含まないイベント概要メッセージ。</param>
/// <param name="TimestampUtc">発生日時（UTC）。</param>
/// <param name="Username">関連するユーザー名または管理者 ID（任意）。</param>
/// <param name="RemoteIp">接続元 IP アドレス（任意）。</param>
/// <param name="VirtualPath">関連する VFS 仮想パス（任意）。</param>
/// <param name="TargetResource">操作対象リソース識別子（任意）。</param>
/// <param name="Outcome">結果ステータス（例: <c>Success</c> / <c>Failed</c> / <c>Denied</c>）。</param>
/// <param name="BytesTransferred">転送バイト数（任意）。</param>
/// <param name="Attributes">機密値を除外した追加属性マップ（任意）。</param>
public sealed record ObservabilityEvent(
    string Category,
    string EventType,
    string Severity,
    string Message,
    DateTimeOffset TimestampUtc,
    string? Username = null,
    string? RemoteIp = null,
    string? VirtualPath = null,
    string? TargetResource = null,
    string? Outcome = null,
    long? BytesTransferred = null,
    IReadOnlyDictionary<string, string>? Attributes = null);

/// <summary>
/// [IObservabilityEventSink] 運用イベントをノンブロッキングに受け取るオブザーバビリティ転送シンク契約です。
/// </summary>
/// <remarks>
/// 注意点：実装側は呼び出し元処理（FTP 転送・監査ログ記録・管理 API）をブロックせず、例外を外部へ伝播させないでください。
/// </remarks>
public interface IObservabilityEventSink
{
    /// <summary>
    /// [Publish] 運用イベントを転送シンクの非同期キューへ投入します。
    /// </summary>
    /// <param name="logEvent">投入する正規化済み運用イベント。</param>
    void Publish(ObservabilityEvent logEvent);
}

