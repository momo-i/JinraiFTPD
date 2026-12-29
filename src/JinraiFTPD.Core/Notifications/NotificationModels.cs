// ============================================================================
// ファイル名 : NotificationModels.cs
// 機能概要   : イベント通知ドメインモデル・設定スナップショット・Webhook ペイロード整形・通知サービス契約定義
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-29
// ============================================================================

using System.Net.Mail;
using System.Text.Json;

namespace JinraiFTPD.Core.Notifications;

/// <summary>
/// [NotificationEventType] 外部通知(Webhook / メール)の対象となるイベント種別を定義します。
/// </summary>
public enum NotificationEventType
{
    TlsCertAutoRenewFailed,
    TlsCertAutoReloaded,
    TlsCertExpiringWarning,
    LoginBruteForceDetected,
    ServerLifecycle,
    StorageOrTempFileWarning,
    MalwareDetected,
    AccountExpiryWarning,
    AccountExpired,
    ClusterSyncFailed,
    Test,
}

/// <summary>
/// [NotificationSeverity] イベント通知の重要度レベルを定義します。
/// </summary>
public enum NotificationSeverity
{
    Info,
    Warning,
    Error,
    Critical,
}

/// <summary>
/// [NotificationEvent] 発生したシステムイベントの通知ペイロードを表す不変レコードです。
/// </summary>
/// <param name="EventType">イベント種別。</param>
/// <param name="Severity">重要度。</param>
/// <param name="Title">通知タイトル。</param>
/// <param name="Message">通知本文メッセージ。</param>
/// <param name="TimestampUtc">発生日時(UTC)。</param>
/// <param name="ServerName">送信元サーバー名。</param>
/// <param name="CooldownKey">同一イベント連打抑止に使用する任意キー。</param>
public sealed record NotificationEvent(
    NotificationEventType EventType,
    NotificationSeverity Severity,
    string Title,
    string Message,
    DateTimeOffset TimestampUtc,
    string ServerName,
    string? CooldownKey = null);

/// <summary>
/// [NotificationWebhookTypes] サポートされる Webhook ペイロード種別の定数と正規化ヘルパーを提供します。
/// </summary>
public static class NotificationWebhookTypes
{
    public const string Discord = "Discord";
    public const string Slack = "Slack";
    public const string GenericJson = "GenericJson";

    /// <summary>
    /// [Normalize] 入力文字列を正規化された Webhook 種別定数へ変換します。
    /// </summary>
    /// <param name="value">入力値。</param>
    /// <returns>正規化後の Webhook 種別。</returns>
    public static string Normalize(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "slack" => Slack,
        "generic" or "genericjson" or "json" or "汎用 json" or "汎用json" => GenericJson,
        _ => Discord,
    };

    /// <summary>
    /// [IsValid] 指定文字列が有効な Webhook 種別かどうかを判定します。
    /// </summary>
    /// <param name="value">検証対象文字列。</param>
    /// <returns>有効な場合は <see langword="true"/>。</returns>
    public static bool IsValid(string? value) =>
        string.IsNullOrWhiteSpace(value)
        || value.Trim().ToLowerInvariant() is "discord" or "slack" or "generic" or "genericjson" or "json" or "汎用 json" or "汎用json";
}

/// <summary>
/// [NotificationSmtpSecurityModes] サポートされる SMTP 暗号化方式の定数と正規化ヘルパーを提供します。
/// </summary>
public static class NotificationSmtpSecurityModes
{
    public const string StartTls = "StartTls";
    public const string SslTls = "SslTls";
    public const string None = "None";

    /// <summary>
    /// [Normalize] 入力文字列を正規化された SMTP 暗号化方式定数へ変換します。
    /// </summary>
    /// <param name="value">入力値。</param>
    /// <returns>正規化後の SMTP 暗号化方式。</returns>
    public static string Normalize(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "ssltls" or "ssl/tls" or "ssl/tls(smtps)" or "smtps" or "ssl" => SslTls,
        "none" or "plain" or "なし" => None,
        _ => StartTls,
    };

    /// <summary>
    /// [IsValid] 指定文字列が有効な SMTP 暗号化方式かどうかを判定します。
    /// </summary>
    /// <param name="value">検証対象文字列。</param>
    /// <returns>有効な場合は <see langword="true"/>。</returns>
    public static bool IsValid(string? value) =>
        string.IsNullOrWhiteSpace(value)
        || value.Trim().ToLowerInvariant() is "starttls" or "ssltls" or "ssl/tls" or "ssl/tls(smtps)" or "smtps" or "ssl" or "none" or "plain" or "なし";
}

/// <summary>
/// [NotificationRuntimeConfiguration] バックエンド通知ディスパッチャが参照する最新の通知設定スナップショットです。
/// </summary>
/// <param name="ServerName">通知に表示するサーバー名。</param>
/// <param name="CooldownSeconds">同一イベントの連続送信抑止秒数(既定 300 秒)。</param>
/// <param name="NotifyOnTlsAutoRenewFailure">TLS 証明書自動更新失敗を通知するか。</param>
/// <param name="NotifyOnTlsCertExpiring">TLS 証明書有効期限切れ警告を通知するか。</param>
/// <param name="NotifyOnLoginBruteForce">ログイン連続失敗検知を通知するか。</param>
/// <param name="NotifyOnServerLifecycle">サーバー起動・停止を通知するか。</param>
/// <param name="NotifyOnStorageWarning">ストレージ容量・一時ファイル警告を通知するか。</param>
/// <param name="WebhookEnabled">Webhook 通知が有効か。</param>
/// <param name="WebhookType">Webhook 種別(<c>Discord</c> / <c>Slack</c> / <c>GenericJson</c>)。</param>
/// <param name="WebhookUrl">Webhook 送信先 URL。</param>
/// <param name="EmailEnabled">SMTP メール通知が有効か。</param>
/// <param name="SmtpHost">SMTP サーバーホスト名または IP。</param>
/// <param name="SmtpPort">SMTP ポート番号(既定 587)。</param>
/// <param name="SmtpSecurity">SMTP 暗号化方式(<c>StartTls</c> / <c>SslTls</c> / <c>None</c>)。</param>
/// <param name="SmtpUsername">SMTP 認証ユーザー名。</param>
/// <param name="SmtpPassword">復号済み SMTP 認証パスワード(メモリ上のみ保持・ログ非出力)。</param>
/// <param name="EmailFrom">送信元メールアドレス(From)。</param>
/// <param name="EmailTo">送信先メールアドレス(カンマ区切り)。</param>
public sealed record NotificationRuntimeConfiguration(
    string ServerName = "JinraiFTPD",
    int CooldownSeconds = 300,
    bool NotifyOnTlsAutoRenewFailure = true,
    bool NotifyOnTlsCertExpiring = true,
    bool NotifyOnLoginBruteForce = true,
    bool NotifyOnServerLifecycle = false,
    bool NotifyOnStorageWarning = true,
    bool NotifyOnClusterSyncFailed = true,
    bool WebhookEnabled = false,
    string WebhookType = NotificationWebhookTypes.Discord,
    string? WebhookUrl = null,
    bool EmailEnabled = false,
    string? SmtpHost = null,
    int SmtpPort = 587,
    string SmtpSecurity = NotificationSmtpSecurityModes.StartTls,
    string? SmtpUsername = null,
    string? SmtpPassword = null,
    string? EmailFrom = null,
    string? EmailTo = null,
    bool NotifyOnAccountExpiry = true);

/// <summary>
/// [NotificationWebhookTestSettings] Webhook テスト送信 API へ渡す入力パラメータを表します。
/// </summary>
/// <param name="WebhookType">Webhook 種別。</param>
/// <param name="WebhookUrl">Webhook 送信先 URL。</param>
public sealed record NotificationWebhookTestSettings(
    string WebhookType,
    string WebhookUrl);

/// <summary>
/// [NotificationEmailTestSettings] メールテスト送信 API へ渡す SMTP 設定パラメータを表します。
/// </summary>
/// <param name="SmtpHost">SMTP ホスト名または IP。</param>
/// <param name="SmtpPort">SMTP ポート番号。</param>
/// <param name="SmtpSecurity">SMTP 暗号化方式。</param>
/// <param name="SmtpUsername">認証ユーザー名(任意)。</param>
/// <param name="SmtpPassword">認証パスワード(任意)。</param>
/// <param name="FromAddress">送信元メールアドレス。</param>
/// <param name="ToAddresses">カンマ区切り送信先メールアドレス。</param>
public sealed record NotificationEmailTestSettings(
    string SmtpHost,
    int SmtpPort,
    string SmtpSecurity,
    string? SmtpUsername,
    string? SmtpPassword,
    string FromAddress,
    string ToAddresses);

/// <summary>
/// [NotificationDispatchResult] テスト送信または個別チャネル送信の成否と結果メッセージを表します。
/// </summary>
/// <param name="Success">送信に成功した場合は <see langword="true"/>。</param>
/// <param name="Message">日本語の結果説明またはエラー詳細メッセージ。</param>
public sealed record NotificationDispatchResult(bool Success, string Message);

/// <summary>
/// [INotificationService] サーバーイベント発生時の非同期通知送出および設定更新・テスト送信を提供する契約です。
/// </summary>
public interface INotificationService
{
    /// <summary>
    /// [UpdateConfiguration] 最新の通知設定をランタイムディスパッチャへ即時反映します。
    /// </summary>
    /// <param name="config">新しい設定スナップショット。</param>
    void UpdateConfiguration(NotificationRuntimeConfiguration config);

    /// <summary>
    /// [GetConfiguration] 現在のランタイム通知設定スナップショットを取得します。
    /// </summary>
    /// <returns>現在の <see cref="NotificationRuntimeConfiguration"/>。</returns>
    NotificationRuntimeConfiguration GetConfiguration();

    /// <summary>
    /// [Publish] 指定されたイベントを非同期・非ブロッキングで通知キューへ投入します。
    /// </summary>
    /// <param name="notification">送信対象の通知イベント。</param>
    void Publish(NotificationEvent notification);

    /// <summary>
    /// [PublishAndWaitBestEffortAsync] サーバー終了時などにベストエフォートで上限時間付き同期送信を試行します。
    /// </summary>
    /// <param name="notification">送信対象の通知イベント。</param>
    /// <param name="maxWait">最大待機時間。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>完了を表すタスク。</returns>
    Task PublishAndWaitBestEffortAsync(NotificationEvent notification, TimeSpan maxWait, CancellationToken ct = default);

    /// <summary>
    /// [SendTestWebhookAsync] 指定された Webhook 設定で即時にテスト通知を送信します。
    /// </summary>
    /// <param name="settings">Webhook テスト設定。</param>
    /// <param name="serverName">送信元サーバー名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>送信結果と日本語メッセージ。</returns>
    Task<NotificationDispatchResult> SendTestWebhookAsync(NotificationWebhookTestSettings settings, string serverName, CancellationToken ct = default);

    /// <summary>
    /// [SendTestEmailAsync] 指定された SMTP 設定で即時にテストメールを送信します。
    /// </summary>
    /// <param name="settings">SMTP メールテスト設定。</param>
    /// <param name="serverName">送信元サーバー名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>送信結果と日本語メッセージ。</returns>
    Task<NotificationDispatchResult> SendTestEmailAsync(NotificationEmailTestSettings settings, string serverName, CancellationToken ct = default);
}

/// <summary>
/// [NotificationPayloadFormatter] Webhook(Discord / Slack / 汎用 JSON)ペイロードおよびメールアドレス検証・分割を行います。
/// </summary>
public static class NotificationPayloadFormatter
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    /// <summary>
    /// [BuildWebhookPayloadJson] Webhook 種別に応じた JSON ペイロード文字列を生成します。
    /// </summary>
    /// <param name="webhookType">Webhook 種別(<c>Discord</c> / <c>Slack</c> / <c>GenericJson</c>)。</param>
    /// <param name="evt">送信する通知イベント。</param>
    /// <returns>UTF-8 JSON 文字列。</returns>
    public static string BuildWebhookPayloadJson(string webhookType, NotificationEvent evt)
    {
        string normalizedType = NotificationWebhookTypes.Normalize(webhookType);
        string server = string.IsNullOrWhiteSpace(evt.ServerName) ? "JinraiFTPD" : evt.ServerName.Trim();
        string sevLabel = evt.Severity.ToString().ToUpperInvariant();
        string eventTypeName = evt.EventType.ToString();
        string timestampIso = evt.TimestampUtc.ToUniversalTime().ToString("O");

        if (normalizedType == NotificationWebhookTypes.Discord)
        {
            int color = evt.Severity switch
            {
                NotificationSeverity.Critical or NotificationSeverity.Error => 0xEF4444,
                NotificationSeverity.Warning => 0xF59E0B,
                _ => 0x38BDF8,
            };

            var discordPayload = new
            {
                content = $"[{server}][{sevLabel}] {evt.Title}",
                embeds = new[]
                {
                    new
                    {
                        title = evt.Title,
                        description = evt.Message,
                        color,
                        timestamp = timestampIso,
                        fields = new[]
                        {
                            new { name = "Server", value = server, inline = true },
                            new { name = "Event", value = eventTypeName, inline = true },
                            new { name = "Severity", value = evt.Severity.ToString(), inline = true },
                        },
                    },
                },
            };
            return JsonSerializer.Serialize(discordPayload, JsonOpts);
        }

        if (normalizedType == NotificationWebhookTypes.Slack)
        {
            string color = evt.Severity switch
            {
                NotificationSeverity.Critical or NotificationSeverity.Error => "#ef4444",
                NotificationSeverity.Warning => "#f59e0b",
                _ => "#38bdf8",
            };

            var slackPayload = new
            {
                text = $"[{server}][{sevLabel}] {evt.Title}",
                attachments = new[]
                {
                    new
                    {
                        color,
                        title = evt.Title,
                        text = evt.Message,
                        fields = new[]
                        {
                            new { title = "Server", value = server, @short = true },
                            new { title = "Event", value = eventTypeName, @short = true },
                            new { title = "Severity", value = evt.Severity.ToString(), @short = true },
                        },
                        ts = evt.TimestampUtc.ToUnixTimeSeconds(),
                    },
                },
            };
            return JsonSerializer.Serialize(slackPayload, JsonOpts);
        }

        var genericPayload = new
        {
            eventType = eventTypeName,
            severity = evt.Severity.ToString(),
            title = evt.Title,
            message = evt.Message,
            timestampUtc = timestampIso,
            serverName = server,
        };
        return JsonSerializer.Serialize(genericPayload, JsonOpts);
    }

    /// <summary>
    /// [ParseEmailRecipients] カンマまたはセミコロン区切りの送信先メールアドレス文字列を重複排除した一覧へ分割します。
    /// </summary>
    /// <param name="raw">生のメールアドレス文字列。</param>
    /// <returns>トリム済み・重複排除済みメールアドレス配列。</returns>
    public static IReadOnlyList<string> ParseEmailRecipients(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// [IsValidEmailAddress] 制御文字を含まず <see cref="MailAddress"/> として解釈可能な単一メールアドレスか検証します。
    /// </summary>
    /// <param name="address">検証対象のメールアドレス。</param>
    /// <returns>妥当な場合は <see langword="true"/>。</returns>
    public static bool IsValidEmailAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        string trimmed = address.Trim();
        if (trimmed.Any(char.IsControl) || trimmed.Contains('<') || trimmed.Contains('>'))
        {
            return false;
        }

        return MailAddress.TryCreate(trimmed, out MailAddress? parsed)
            && string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase);
    }
}

