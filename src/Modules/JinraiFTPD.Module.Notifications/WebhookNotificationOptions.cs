// ============================================================================
// ファイル名 : WebhookNotificationOptions.cs
// 機能概要   : Webhook 通知モジュールの設定モデル・URI 検証・タイムアウトおよびイベントフィルタ制御
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-18
// ============================================================================

namespace JinraiFTPD.Module.Notifications;

/// <summary>
/// [WebhookNotificationOptions] Webhook 通知モジュール（<c>Modules:jinrai.notifications.webhook:Settings</c>）の設定オプションを表します。
/// </summary>
public sealed class WebhookNotificationOptions
{
    /// <summary>HTTP クライアントファクトリで用いる既定の名前付きクライアント名。</summary>
    public const string DefaultHttpClientName = "jinrai.notifications.webhook";

    /// <summary>Webhook 送信時の既定タイムアウト（秒）。</summary>
    public const int DefaultTimeoutSeconds = 5;

    /// <summary>タイムアウト秒数の最小許容値。</summary>
    public const int MinTimeoutSeconds = 1;

    /// <summary>タイムアウト秒数の最大許容値。</summary>
    public const int MaxTimeoutSeconds = 60;

    /// <summary>設定未指定時に通知対象とする既定の FTP イベント一覧。</summary>
    public static readonly IReadOnlyList<string> DefaultEvents = ["PostLogin", "PostUpload", "PostDelete", "MalwareDetected"];

    /// <summary>
    /// [WebhookUrl] 通知ペイロードを POST 送信する宛先 URL を取得または設定します。
    /// </summary>
    public string WebhookUrl { get; set; } = string.Empty;

    /// <summary>
    /// [Events] 通知を有効にする FTP イベント名一覧（<c>PostLogin</c> / <c>PostUpload</c> / <c>PostDelete</c>）を取得または設定します。
    /// </summary>
    public List<string>? Events { get; set; }

    /// <summary>
    /// [TimeoutSeconds] HTTP リクエストのタイムアウト時間（秒）を取得または設定します。
    /// </summary>
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>
    /// [SigningSecret] <c>X-JinraiFTPD-Signature</c> ヘッダの HMAC-SHA256 署名計算に用いる共有シークレットを取得または設定します（任意）。
    /// </summary>
    public string? SigningSecret { get; set; }

    /// <summary>
    /// [AllowInsecureHttp] 開発・検証環境向けに <c>http://</c> スキームを明示的に許可するかを取得または設定します（既定値: <see langword="false"/>）。
    /// </summary>
    public bool AllowInsecureHttp { get; set; } = false;

    /// <summary>
    /// [ServerName] Webhook ペイロードに含めるサーバー識別名を取得または設定します（任意）。
    /// </summary>
    public string? ServerName { get; set; }

    /// <summary>
    /// [GetEffectiveTimeoutSeconds] 有効範囲（1〜60 秒）へ正規化されたタイムアウト秒数を返します。
    /// </summary>
    /// <returns>正規化後のタイムアウト秒数。</returns>
    /// <remarks>
    /// 注意点：0 以下の値が設定されている場合は既定値（5 秒）にフォールバックします。
    /// </remarks>
    public int GetEffectiveTimeoutSeconds()
    {
        return TimeoutSeconds <= 0
            ? DefaultTimeoutSeconds
            : Math.Clamp(TimeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds);
    }

    /// <summary>
    /// [GetEffectiveTimeout] 有効なタイムアウト時間を <see cref="TimeSpan"/> として返します。
    /// </summary>
    /// <returns>正規化済みの <see cref="TimeSpan"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public TimeSpan GetEffectiveTimeout() => TimeSpan.FromSeconds(GetEffectiveTimeoutSeconds());

    /// <summary>
    /// [GetEffectiveEventSet] 通知対象として有効なイベント名のセット（大文字小文字区別なし）を返します。
    /// </summary>
    /// <returns>有効イベント名の読み取り専用セット。</returns>
    /// <remarks>
    /// 注意点：<see cref="Events"/> が未設定または空の場合は <see cref="DefaultEvents"/> を適用します。
    /// </remarks>
    public IReadOnlySet<string> GetEffectiveEventSet()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Events is { Count: > 0 })
        {
            foreach (string rawEvent in Events)
            {
                if (!string.IsNullOrWhiteSpace(rawEvent))
                {
                    set.Add(rawEvent.Trim());
                }
            }
        }

        if (set.Count == 0)
        {
            foreach (string defaultEvent in DefaultEvents)
            {
                set.Add(defaultEvent);
            }
        }

        return set;
    }

    /// <summary>
    /// [IsEventEnabled] 指定された FTP イベント名が通知対象に含まれているか判定します。
    /// </summary>
    /// <param name="eventName">判定するイベント名。</param>
    /// <returns>通知対象の場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：空白文字は無効とみなし <see langword="false"/> を返します。
    /// </remarks>
    public bool IsEventEnabled(string eventName)
    {
        return !string.IsNullOrWhiteSpace(eventName) && GetEffectiveEventSet().Contains(eventName.Trim());
    }

    /// <summary>
    /// [TryValidateWebhookUri] Webhook 宛先 URL の構文および HTTPS/HTTP ポリシーを検証します。
    /// </summary>
    /// <param name="webhookUrl">検証対象の URL 文字列。</param>
    /// <param name="allowInsecureHttp"><c>http://</c> スキームを許容する場合は <see langword="true"/>。</param>
    /// <param name="uri">検証成功時に解析された <see cref="Uri"/>。</param>
    /// <param name="errorMessage">検証失敗時のエラー説明。</param>
    /// <returns>URL が有効かつポリシーに適合する場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：エラーメッセージには機密を含む可能性のある生 URL を含めません。
    /// </remarks>
    public static bool TryValidateWebhookUri(
        string? webhookUrl,
        bool allowInsecureHttp,
        out Uri? uri,
        out string? errorMessage)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(webhookUrl))
        {
            errorMessage = "WebhookUrl must be configured.";
            return false;
        }

        if (!Uri.TryCreate(webhookUrl.Trim(), UriKind.Absolute, out Uri? parsed))
        {
            errorMessage = "WebhookUrl must be a valid absolute HTTP(S) URI.";
            return false;
        }

        if (string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            uri = parsed;
            errorMessage = null;
            return true;
        }

        if (string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            if (!allowInsecureHttp)
            {
                errorMessage = "Insecure HTTP WebhookUrl is rejected because AllowInsecureHttp is false. Use https:// or explicitly set AllowInsecureHttp to true.";
                return false;
            }

            uri = parsed;
            errorMessage = null;
            return true;
        }

        errorMessage = "WebhookUrl scheme must be https (or http when AllowInsecureHttp is true).";
        return false;
    }

    /// <summary>
    /// [ValidateAndGetUri] 現在の設定を検証し、有効な送信先 <see cref="Uri"/> を返します。
    /// </summary>
    /// <returns>検証済みの <see cref="Uri"/>。</returns>
    /// <exception cref="InvalidOperationException">URL 未設定またはポリシー違反時に送出されます。</exception>
    /// <remarks>
    /// 注意点：ホスト起動時に設定不備モジュールを隔離する用途でも使用されます。
    /// </remarks>
    public Uri ValidateAndGetUri()
    {
        if (!TryValidateWebhookUri(WebhookUrl, AllowInsecureHttp, out Uri? uri, out string? errorMessage) || uri is null)
        {
            throw new InvalidOperationException(errorMessage ?? "Invalid WebhookUrl configuration.");
        }

        return uri;
    }

    /// <summary>
    /// [SanitizeUriForLog] UserInfo・パス・クエリを除去した安全な <c>scheme://host[:port]</c> 表記を生成します。
    /// </summary>
    /// <param name="rawUrl">サニタイズ対象の生 URL。</param>
    /// <returns>機密トークンを含まないログ出力用エンドポイント表記。</returns>
    /// <remarks>
    /// 注意点：解析不能な URL の場合は <c>&lt;invalid-uri&gt;</c> を返します。
    /// </remarks>
    public static string SanitizeUriForLog(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)
            || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return "<invalid-uri>";
        }

        return uri.IsDefaultPort
            ? $"{uri.Scheme}://{uri.Host}"
            : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
    }
}

