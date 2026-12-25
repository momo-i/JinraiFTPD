// ============================================================================
// ファイル名 : WebhookNotificationChannel.cs
// 機能概要   : HMAC-SHA256 署名付与および安全ログ対応のカスタム Webhook 通知チャネル実装
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-25
// ============================================================================

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using JinraiFTPD.Contracts.Notifications;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Notifications;

/// <summary>
/// [WebhookNotificationChannel] <see cref="INotificationChannel"/> を実装し、外部 HTTP(S) エンドポイントへ JSON Webhook を送信します。
/// </summary>
/// <remarks>
/// 注意点：URL のパス内トークンやクエリ文字列・署名シークレットはログへ一切出力せず、例外を送出せず <see cref="NotificationSendResult"/> で失敗を返します。
/// </remarks>
public sealed class WebhookNotificationChannel : INotificationChannel
{
    /// <summary>本チャネルの一意識別子。</summary>
    public const string ChannelIdentifier = "jinrai.notifications.webhook";

    /// <summary>HMAC-SHA256 署名を格納する HTTP リクエストヘッダ名。</summary>
    public const string SignatureHeaderName = "X-JinraiFTPD-Signature";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly WebhookNotificationOptions _options;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<WebhookNotificationChannel> _logger;

    /// <summary>
    /// [WebhookNotificationChannel] 新しい Webhook 通知チャネルインスタンスを初期化します。
    /// </summary>
    /// <param name="options">Webhook 通知オプション。</param>
    /// <param name="httpClientFactory">HTTP クライアントファクトリ。</param>
    /// <param name="logger">診断ログ出力用ロガー。</param>
    public WebhookNotificationChannel(
        WebhookNotificationOptions options,
        IHttpClientFactory httpClientFactory,
        ILogger<WebhookNotificationChannel> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// [ChannelId] チャネル種別の一意識別子を取得します。
    /// </summary>
    public string ChannelId => ChannelIdentifier;

    /// <summary>
    /// [DisplayName] 管理 UI 等へ表示するチャネル名を取得します。
    /// </summary>
    public string DisplayName => "カスタム Webhook 通知";

    /// <summary>
    /// [ComputeHmacSha256Signature] UTF-8 リクエストボディに対する <c>sha256=&lt;hex&gt;</c> 形式の HMAC-SHA256 署名を生成します。
    /// </summary>
    /// <param name="payloadUtf8">送信する JSON ペイロードの UTF-8 バイト列。</param>
    /// <param name="signingSecret">HMAC 署名計算に用いる共有シークレット。</param>
    /// <returns><c>sha256=</c> プレフィックス付きの 16 進小文字署名文字列。</returns>
    /// <remarks>
    /// 注意点：受信側検証とバイト単位で一致させるため、送信する生 UTF-8 バイト列そのものに対して計算します。
    /// </remarks>
    public static string ComputeHmacSha256Signature(ReadOnlySpan<byte> payloadUtf8, string signingSecret)
    {
        ArgumentException.ThrowIfNullOrEmpty(signingSecret);

        byte[] keyBytes = Encoding.UTF8.GetBytes(signingSecret);
        byte[] hash = HMACSHA256.HashData(keyBytes, payloadUtf8);
        return $"sha256={Convert.ToHexStringLower(hash)}";
    }

    /// <summary>
    /// [SendAsync] 指定された通知イベントを構造化 JSON として Webhook エンドポイントへ POST 送信します。
    /// </summary>
    /// <param name="notification">送信対象の通知イベント。</param>
    /// <param name="cancellationToken">キャンセル監視用トークン。</param>
    /// <returns>送信成否を表す <see cref="NotificationSendResult"/>。</returns>
    /// <remarks>
    /// 注意点：HTTP エラーやタイムアウト発生時も例外を送出せず <see cref="NotificationSendResult.Fail"/> を返します。
    /// </remarks>
    public async Task<NotificationSendResult> SendAsync(
        NotificationEvent notification,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (!_options.IsEventEnabled(notification.EventType))
        {
            return NotificationSendResult.Ok();
        }

        if (!WebhookNotificationOptions.TryValidateWebhookUri(
                _options.WebhookUrl,
                _options.AllowInsecureHttp,
                out Uri? targetUri,
                out string? validationError)
            || targetUri is null)
        {
            string invalidReason = validationError ?? "Invalid WebhookUrl configuration.";
            _logger.LogWarning(
                "Webhook notification skipped for event '{EventType}' ({TargetEndpoint}): {Reason}",
                notification.EventType,
                WebhookNotificationOptions.SanitizeUriForLog(_options.WebhookUrl),
                invalidReason);
            return NotificationSendResult.Fail(invalidReason);
        }

        string safeEndpoint = WebhookNotificationOptions.SanitizeUriForLog(_options.WebhookUrl);
        string resolvedServerName = !string.IsNullOrWhiteSpace(notification.ServerName)
            ? notification.ServerName
            : (!string.IsNullOrWhiteSpace(_options.ServerName) ? _options.ServerName : Environment.MachineName);

        var payload = new WebhookPayload(
            EventType: notification.EventType,
            Level: notification.Level.ToString(),
            Title: notification.Title,
            Message: notification.Message,
            TimestampUtc: notification.TimestampUtc,
            ServerName: resolvedServerName,
            Metadata: notification.Metadata);

        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, SerializerOptions);

        using var request = new HttpRequestMessage(HttpMethod.Post, targetUri)
        {
            Content = new ByteArrayContent(jsonBytes),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8",
        };

        if (!string.IsNullOrEmpty(_options.SigningSecret))
        {
            string signature = ComputeHmacSha256Signature(jsonBytes, _options.SigningSecret);
            request.Headers.TryAddWithoutValidation(SignatureHeaderName, signature);
        }

        TimeSpan timeout = _options.GetEffectiveTimeout();
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            HttpClient client = _httpClientFactory.CreateClient(WebhookNotificationOptions.DefaultHttpClientName);
            using HttpResponseMessage response = await client.SendAsync(request, linkedCts.Token).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                return NotificationSendResult.Ok();
            }

            int statusCode = (int)response.StatusCode;
            _logger.LogWarning(
                "Webhook delivery failed for event '{EventType}' to {TargetEndpoint} with HTTP {StatusCode}.",
                notification.EventType,
                safeEndpoint,
                statusCode);
            return NotificationSendResult.Fail($"Webhook endpoint returned HTTP {statusCode}.");
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                "Webhook delivery timed out after {TimeoutSeconds}s for event '{EventType}' to {TargetEndpoint}.",
                _options.GetEffectiveTimeoutSeconds(),
                notification.EventType,
                safeEndpoint);
            return NotificationSendResult.Fail($"Webhook delivery timed out after {_options.GetEffectiveTimeoutSeconds()} seconds.");
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation(
                "Webhook delivery was canceled for event '{EventType}' to {TargetEndpoint}.",
                notification.EventType,
                safeEndpoint);
            return NotificationSendResult.Fail("Webhook delivery was canceled.");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(
                ex,
                "Webhook HTTP request failed for event '{EventType}' to {TargetEndpoint}.",
                notification.EventType,
                safeEndpoint);
            return NotificationSendResult.Fail($"Webhook HTTP request failed: {ex.GetType().Name}.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Unexpected error while sending Webhook event '{EventType}' to {TargetEndpoint}.",
                notification.EventType,
                safeEndpoint);
            return NotificationSendResult.Fail($"Unexpected Webhook delivery failure: {ex.GetType().Name}.");
        }
    }

    private sealed record WebhookPayload(
        string EventType,
        string Level,
        string Title,
        string Message,
        DateTimeOffset TimestampUtc,
        string ServerName,
        IReadOnlyDictionary<string, string>? Metadata);
}

