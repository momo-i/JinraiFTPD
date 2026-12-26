// ============================================================================
// ファイル名 : LogForwarderEvent.cs
// 機能概要   : SIEM & ログ転送モジュール内部の統一イベント構造体・重要度・EventID マッピング・機密除外処理
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using JinraiFTPD.Contracts.Security;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [LogForwarderSeverity] ログ転送モジュールの統一重要度レベルを表します。
/// </summary>
public enum LogForwarderSeverity
{
    /// <summary>一般情報。</summary>
    Info = 0,

    /// <summary>注目すべき正常運用イベント。</summary>
    Notice = 1,

    /// <summary>警告・ログイン失敗・拒否等。</summary>
    Warning = 2,

    /// <summary>エラー・重大セキュリティ検知。</summary>
    Error = 3,
}

/// <summary>
/// [LogForwarderEventIds] Windows イベントログおよび CEF 出力で使用する統一 EventID 体系を定義します。
/// </summary>
public static class LogForwarderEventIds
{
    /// <summary>一般システムイベント。</summary>
    public const int General = 1000;

    /// <summary>FTP ログイン成功。</summary>
    public const int LoginSuccess = 1100;

    /// <summary>FTP ログイン失敗。</summary>
    public const int LoginFailed = 1101;

    /// <summary>ファイルアップロード／ダウンロード完了・失敗。</summary>
    public const int FileTransfer = 1200;

    /// <summary>ファイル・ディレクトリ削除／作成／リネーム。</summary>
    public const int FileChange = 1201;

    /// <summary>セキュリティイベント（マルウェア検知・IP ブロック・認証異常等）。</summary>
    public const int Security = 1300;

    /// <summary>管理者監査イベントおよび接続テスト。</summary>
    public const int Audit = 1400;
}

/// <summary>
/// [LogForwarderEvent] 全転送シンク（Syslog / SIEM HTTP / Windows イベントログ）へ渡される正規化済みイベントです。
/// </summary>
public sealed record LogForwarderEvent(
    int EventId,
    string Category,
    string EventType,
    LogForwarderSeverity Severity,
    string Message,
    DateTimeOffset TimestampUtc,
    string? Username = null,
    string? RemoteIp = null,
    string? VirtualPath = null,
    string? DestinationVirtualPath = null,
    string? TargetResource = null,
    string? Outcome = null,
    long? BytesTransferred = null,
    IReadOnlyDictionary<string, string>? Attributes = null)
{
    private static readonly HashSet<string> ExtraBlockedAttributeKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "authorization",
        "cookie",
        "set-cookie",
        "physicalpath",
        "detailjson",
    };

    /// <summary>
    /// [ParseSeverity] 任意の重要度文字列を <see cref="LogForwarderSeverity"/> へ変換します。
    /// </summary>
    public static LogForwarderSeverity ParseSeverity(string? raw)
        => LogForwarderOptions.TryParseSeverityStrict(raw, out LogForwarderSeverity sev)
            ? sev
            : LogForwarderSeverity.Info;

    /// <summary>
    /// [MapEventId] カテゴリおよびイベント種別から統一 EventID を解決します。
    /// </summary>
    public static int MapEventId(string? category, string? eventType)
    {
        string cat = (category ?? string.Empty).Trim();
        string type = (eventType ?? string.Empty).Trim();

        if (string.Equals(type, "LoginSuccess", StringComparison.OrdinalIgnoreCase))
        {
            return LogForwarderEventIds.LoginSuccess;
        }

        if (string.Equals(type, "LoginFailed", StringComparison.OrdinalIgnoreCase))
        {
            return LogForwarderEventIds.LoginFailed;
        }

        if (string.Equals(cat, "FileTransfer", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "PostUpload", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "PostDownload", StringComparison.OrdinalIgnoreCase))
        {
            return LogForwarderEventIds.FileTransfer;
        }

        if (string.Equals(cat, "FileChange", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "PostDelete", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "Mkdir", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "Rename", StringComparison.OrdinalIgnoreCase))
        {
            return LogForwarderEventIds.FileChange;
        }

        if (string.Equals(cat, "Security", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "MalwareDetected", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "IpBlocked", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "AuthFailure", StringComparison.OrdinalIgnoreCase))
        {
            return LogForwarderEventIds.Security;
        }

        if (string.Equals(cat, "Audit", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "AdminAudit", StringComparison.OrdinalIgnoreCase)
            || string.Equals(type, "ConnectionTest", StringComparison.OrdinalIgnoreCase))
        {
            return LogForwarderEventIds.Audit;
        }

        return LogForwarderEventIds.General;
    }

    /// <summary>
    /// [SanitizeAttributes] 属性マップから機密キー・内部物理パス・ヘッダー秘密値を完全に除外し、URL 認証情報もマスクします。
    /// </summary>
    public static IReadOnlyDictionary<string, string>? SanitizeAttributes(
        IReadOnlyDictionary<string, string>? rawAttributes)
    {
        if (rawAttributes is null || rawAttributes.Count == 0)
        {
            return null;
        }

        var sanitized = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kv in rawAttributes)
        {
            if (string.IsNullOrWhiteSpace(kv.Key))
            {
                continue;
            }

            if (SecretMaskingHelper.IsSensitiveKey(kv.Key) || ExtraBlockedAttributeKeys.Contains(kv.Key))
            {
                continue;
            }

            string cleanVal = SecretMaskingHelper.MaskUrlCredentials(kv.Value ?? string.Empty);
            sanitized[kv.Key] = cleanVal;
        }

        return sanitized.Count > 0 ? sanitized : null;
    }
}

