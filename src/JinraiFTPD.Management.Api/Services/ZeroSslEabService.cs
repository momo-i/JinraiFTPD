// ============================================================================
// ファイル名 : ZeroSslEabService.cs
// 機能概要   : ZeroSSL REST API 経由で ACME EAB 認証情報（eab_kid / eab_hmac_key）を安全に自動取得する中継サービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-15
// ============================================================================

using System.Net;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Core;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ZeroSslEabFetchResult] ZeroSSL EAB 認証情報の取得結果を表します。
/// </summary>
/// <param name="IsSuccess">取得成功時は <see langword="true"/>。</param>
/// <param name="StatusCode">クライアントへ返却する HTTP ステータスコード。</param>
/// <param name="Data">取得成功時の EAB 認証情報（失敗時は <see langword="null"/>）。</param>
/// <param name="ErrorMessage">失敗時の日本語エラーメッセージ（成功時は <see langword="null"/>）。</param>
/// <param name="NormalizedMode">正規化された取得モード（"email" / "apiKey" / "invalid"）。</param>
public sealed record ZeroSslEabFetchResult(
    bool IsSuccess,
    int StatusCode,
    ZeroSslEabFetchResponse? Data,
    string? ErrorMessage,
    string NormalizedMode);

/// <summary>
/// [ZeroSslEabService] ZeroSSL 公式 EAB API を呼び出し、CORS 回避および機密情報非ログ出力ポリシーの下で EAB 資格情報を取得します。
/// </summary>
public sealed class ZeroSslEabService : IDisposable
{
    /// <summary>メールアドレス指定による EAB 発行エンドポイント URL。</summary>
    public const string EmailEndpointUrl = "https://api.zerossl.com/acme/eab-credentials-email";

    /// <summary>ZeroSSL API キー指定による EAB 発行エンドポイントベース URL。</summary>
    public const string ApiKeyEndpointBaseUrl = "https://api.zerossl.com/acme/eab-credentials";

    /// <summary>外部 API 呼び出しの既定タイムアウト時間（15 秒）。</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _httpClient;
    private readonly ILogger<ZeroSslEabService>? _logger;
    private readonly TimeSpan _timeout;
    private readonly bool _ownsHttpClient;

    /// <summary>
    /// [ZeroSslEabService] 本番稼働用の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="logger">ロガーインスタンス（機密値は一切出力しません）。</param>
    [ActivatorUtilitiesConstructor]
    public ZeroSslEabService(ILogger<ZeroSslEabService> logger)
    {
        _logger = logger;
        _timeout = DefaultTimeout;
        _httpClient = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd($"JinraiFTPD-ZeroSSL-EAB/{AppVersionInfo.Current}");
        _ownsHttpClient = true;
    }

    /// <summary>
    /// [ZeroSslEabService] 単体テスト向けに任意の <see cref="HttpMessageHandler"/> とタイムアウトを指定して初期化します。
    /// </summary>
    /// <param name="messageHandler">HTTP 送信ハンドラ（テスト用モック等）。</param>
    /// <param name="logger">任意のロガーインスタンス。</param>
    /// <param name="timeout">外部 API 通信タイムアウト（省略時は 15 秒）。</param>
    public ZeroSslEabService(
        HttpMessageHandler messageHandler,
        ILogger<ZeroSslEabService>? logger = null,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(messageHandler);
        _logger = logger;
        _timeout = timeout ?? DefaultTimeout;
        _httpClient = new HttpClient(messageHandler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd($"JinraiFTPD-ZeroSSL-EAB/{AppVersionInfo.Current}");
        _ownsHttpClient = true;
    }

    /// <summary>
    /// [FetchEabAsync] 指定されたモード（email / apiKey）で ZeroSSL API を呼び出し、EAB KID と HMAC Key を取得します。
    /// </summary>
    /// <param name="request">取得モードおよびメールアドレスまたは API キーを含むリクエスト。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>取得結果を表す <see cref="ZeroSslEabFetchResult"/>。</returns>
    /// <remarks>
    /// 注意点：apiKey・eabHmacKey・クエリ付き URL は例外およびログメッセージへ一切出力しません。
    /// </remarks>
    public async Task<ZeroSslEabFetchResult> FetchEabAsync(ZeroSslEabFetchRequest? request, CancellationToken ct = default)
    {
        if (request is null)
        {
            return new ZeroSslEabFetchResult(false, StatusCodes.Status400BadRequest, null, "リクエストボディが指定されていません。", "invalid");
        }

        string rawMode = (request.Mode ?? string.Empty).Trim();
        string normalizedMode;
        if (string.Equals(rawMode, "email", StringComparison.OrdinalIgnoreCase))
        {
            normalizedMode = "email";
        }
        else if (string.Equals(rawMode, "apiKey", StringComparison.OrdinalIgnoreCase))
        {
            normalizedMode = "apiKey";
        }
        else
        {
            return new ZeroSslEabFetchResult(false, StatusCodes.Status400BadRequest, null, "mode は 'email' または 'apiKey' を指定してください。", "invalid");
        }

        using HttpRequestMessage httpReq = BuildZeroSslHttpRequest(normalizedMode, request, out string? validationError);
        if (validationError is not null)
        {
            return new ZeroSslEabFetchResult(false, StatusCodes.Status400BadRequest, null, validationError, normalizedMode);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_timeout);

        try
        {
            using HttpResponseMessage resp = await _httpClient.SendAsync(httpReq, timeoutCts.Token);
            string body = await resp.Content.ReadAsStringAsync(timeoutCts.Token);

            ZeroSslEabFetchResult parsed = ParseZeroSslResponse(resp.StatusCode, body, normalizedMode);
            if (parsed.IsSuccess)
            {
                _logger?.LogInformation("ZeroSSL EAB 資格情報の取得に成功しました (mode={Mode})。", normalizedMode);
            }
            else
            {
                _logger?.LogWarning("ZeroSSL EAB 資格情報の取得に失敗しました (mode={Mode}, status={StatusCode})。", normalizedMode, parsed.StatusCode);
            }

            return parsed;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger?.LogWarning("ZeroSSL EAB API 呼び出しがタイムアウトしました (mode={Mode})。", normalizedMode);
            return new ZeroSslEabFetchResult(
                false,
                StatusCodes.Status504GatewayTimeout,
                null,
                "ZeroSSL API との通信がタイムアウトしました（15秒）。しばらく時間をおいて再試行するか、下部の手動取得手順をご利用ください。",
                normalizedMode);
        }
        catch (HttpRequestException)
        {
            _logger?.LogWarning("ZeroSSL EAB API とのネットワーク通信に失敗しました (mode={Mode})。", normalizedMode);
            return new ZeroSslEabFetchResult(
                false,
                StatusCodes.Status502BadGateway,
                null,
                "ZeroSSL API サーバーへ接続できませんでした。ネットワーク接続・プロキシ設定をご確認のうえ、必要に応じ手動取得手順をご利用ください。",
                normalizedMode);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private static HttpRequestMessage BuildZeroSslHttpRequest(
        string normalizedMode,
        ZeroSslEabFetchRequest request,
        out string? validationError)
    {
        if (normalizedMode == "email")
        {
            string email = (request.Email ?? string.Empty).Trim();
            if (!IsValidEmailAddress(email))
            {
                validationError = "有効な連絡先メールアドレスを入力してください（例: admin@example.com）。";
                return new HttpRequestMessage();
            }

            validationError = null;
            return new HttpRequestMessage(HttpMethod.Post, EmailEndpointUrl)
            {
                Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("email", email)]),
            };
        }

        string apiKey = (request.ApiKey ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(apiKey) || apiKey.Any(char.IsControl))
        {
            validationError = "ZeroSSL API キーを入力してください。";
            return new HttpRequestMessage();
        }

        validationError = null;
        string targetUrl = $"{ApiKeyEndpointBaseUrl}?access_key={Uri.EscapeDataString(apiKey)}";
        return new HttpRequestMessage(HttpMethod.Post, targetUrl);
    }

    private static ZeroSslEabFetchResult ParseZeroSslResponse(
        HttpStatusCode statusCode,
        string responseBody,
        string normalizedMode)
    {
        if (statusCode == HttpStatusCode.TooManyRequests)
        {
            return new ZeroSslEabFetchResult(
                false,
                StatusCodes.Status429TooManyRequests,
                null,
                "ZeroSSL のレート制限（1日あたりの発行上限等）に達しました。既に取得済みの EAB 認証情報を再利用するか、しばらく待ってから再試行してください。",
                normalizedMode);
        }

        if (statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new ZeroSslEabFetchResult(
                false,
                StatusCodes.Status400BadRequest,
                null,
                "ZeroSSL API キーまたは認証情報が無効です。ZeroSSL 管理画面で API キーを確認してください。",
                normalizedMode);
        }

        JsonDocument? doc = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(responseBody))
            {
                doc = JsonDocument.Parse(responseBody);
            }
        }
        catch (JsonException)
        {
            return new ZeroSslEabFetchResult(
                false,
                StatusCodes.Status502BadGateway,
                null,
                $"ZeroSSL API から予期しない応答形式を受信しました（HTTP {(int)statusCode}）。下部の手動取得手順をご利用ください。",
                normalizedMode);
        }

        using (doc)
        {
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new ZeroSslEabFetchResult(
                    false,
                    StatusCodes.Status502BadGateway,
                    null,
                    $"ZeroSSL API から空の応答を受信しました（HTTP {(int)statusCode}）。",
                    normalizedMode);
            }

            JsonElement root = doc.RootElement;
            bool explicitFailure = root.TryGetProperty("success", out JsonElement successProp)
                && successProp.ValueKind == JsonValueKind.False;

            if (explicitFailure || (int)statusCode >= 400)
            {
                string mappedMessage = MapZeroSslErrorToJapanese(root, statusCode, normalizedMode);
                int outStatus = statusCode == HttpStatusCode.TooManyRequests || mappedMessage.Contains("レート制限", StringComparison.Ordinal)
                    ? StatusCodes.Status429TooManyRequests
                    : ((int)statusCode >= 400 && (int)statusCode < 500 ? StatusCodes.Status400BadRequest : StatusCodes.Status502BadGateway);
                return new ZeroSslEabFetchResult(false, outStatus, null, mappedMessage, normalizedMode);
            }

            string? kid = root.TryGetProperty("eab_kid", out JsonElement kidEl) && kidEl.ValueKind == JsonValueKind.String
                ? kidEl.GetString()?.Trim()
                : null;
            string? hmac = root.TryGetProperty("eab_hmac_key", out JsonElement hmacEl) && hmacEl.ValueKind == JsonValueKind.String
                ? hmacEl.GetString()?.Trim()
                : null;

            if (string.IsNullOrWhiteSpace(kid) || string.IsNullOrWhiteSpace(hmac))
            {
                return new ZeroSslEabFetchResult(
                    false,
                    StatusCodes.Status502BadGateway,
                    null,
                    "ZeroSSL の応答に EAB 認証情報（eab_kid / eab_hmac_key）が含まれていませんでした。下部の手動取得手順をご利用ください。",
                    normalizedMode);
            }

            return new ZeroSslEabFetchResult(
                true,
                StatusCodes.Status200OK,
                new ZeroSslEabFetchResponse(kid, hmac),
                null,
                normalizedMode);
        }
    }

    private static string MapZeroSslErrorToJapanese(
        JsonElement root,
        HttpStatusCode statusCode,
        string normalizedMode)
    {
        int? errCode = null;
        string? errType = null;
        if (root.TryGetProperty("error", out JsonElement errObj) && errObj.ValueKind == JsonValueKind.Object)
        {
            if (errObj.TryGetProperty("code", out JsonElement codeEl) && codeEl.TryGetInt32(out int parsedCode))
            {
                errCode = parsedCode;
            }
            if (errObj.TryGetProperty("type", out JsonElement typeEl) && typeEl.ValueKind == JsonValueKind.String)
            {
                errType = typeEl.GetString();
            }
        }

        string typeLower = (errType ?? string.Empty).ToLowerInvariant();
        if (errCode == 101 || typeLower.Contains("access_key", StringComparison.Ordinal))
        {
            return "ZeroSSL API キーが無効です。ZeroSSL 管理画面の Developer メニューで API キーを確認してください。";
        }

        if (typeLower.Contains("rate", StringComparison.Ordinal) || typeLower.Contains("limit", StringComparison.Ordinal))
        {
            return "ZeroSSL のレート制限（1日あたりの発行上限等）に達しました。取得済みの EAB 認証情報を再利用するか、しばらく時間をおいてお試しください。";
        }

        if (typeLower.Contains("email", StringComparison.Ordinal))
        {
            return "指定されたメールアドレスでは ZeroSSL EAB を取得できませんでした。別のメールアドレスをお試しいただくか、手動取得手順をご利用ください。";
        }

        if (normalizedMode == "apiKey" && (int)statusCode == 400)
        {
            return "ZeroSSL API キーでの認証に失敗しました。API キーが正しいか確認してください。";
        }

        return $"ZeroSSL から EAB 認証情報を取得できませんでした（HTTP {(int)statusCode}）。しばらく時間をおくか、下部の手動取得手順をご利用ください。";
    }

    private static bool IsValidEmailAddress(string email)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254 || email.Any(char.IsControl))
        {
            return false;
        }

        try
        {
            var addr = new MailAddress(email);
            if (!string.Equals(addr.Address, email, StringComparison.Ordinal))
            {
                return false;
            }

            int at = email.IndexOf('@');
            return at > 0 && email[(at + 1)..].Contains('.');
        }
        catch
        {
            return false;
        }
    }
}

