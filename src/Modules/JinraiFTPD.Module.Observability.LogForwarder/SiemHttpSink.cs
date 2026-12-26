// ============================================================================
// ファイル名 : SiemHttpSink.cs
// 機能概要   : バッチ送信・認証ヘッダー（Bearer / SplunkHec / CustomHeader）・指数バックオフ付き SIEM HTTP シンク
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [ISiemHttpSink] SIEM HTTP バッチ送信シンク契約です。
/// </summary>
public interface ISiemHttpSink
{
    /// <summary>
    /// [SendBatchAsync] 正規化済みイベントのバッチを SIEM HTTP エンドポイントへ送信します。
    /// </summary>
    Task<SinkSendResult> SendBatchAsync(IReadOnlyList<LogForwarderEvent> batch, CancellationToken ct = default);
}

/// <summary>
/// [SiemHttpSink] <see cref="HttpClient"/> 経由で SIEM HTTP エンドポイントへ非同期バッチ送信を行うシンク実装です。
/// </summary>
/// <remarks>
/// 注意点：認証トークンは一切ログへ出力しません。平文 HTTP は <see cref="LogForwarderOptions.AllowPlaintextHttp"/> が <c>true</c> の場合のみ許可します。
/// </remarks>
public sealed class SiemHttpSink : ISiemHttpSink
{
    private readonly LogForwarderOptions _options;
    private readonly IHttpClientFactory? _httpClientFactory;
    private readonly HttpClient? _directHttpClient;
    private readonly ILogger<SiemHttpSink>? _logger;
    private readonly int _maxRetries;
    private readonly TimeSpan _initialRetryDelay;

    /// <summary>
    /// [SiemHttpSink] <see cref="IHttpClientFactory"/> を使用してシンクを初期化します。
    /// </summary>
    public SiemHttpSink(
        LogForwarderOptions options,
        IHttpClientFactory httpClientFactory,
        ILogger<SiemHttpSink>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _options = options;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _maxRetries = 2;
        _initialRetryDelay = TimeSpan.FromMilliseconds(200);
    }

    /// <summary>
    /// [SiemHttpSink] テスト向けに直接 <see cref="HttpClient"/> およびリトライ待機を指定して初期化します。
    /// </summary>
    internal SiemHttpSink(
        LogForwarderOptions options,
        HttpClient httpClient,
        ILogger<SiemHttpSink>? logger = null,
        int maxRetries = 2,
        TimeSpan? initialRetryDelay = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(httpClient);
        _options = options;
        _directHttpClient = httpClient;
        _logger = logger;
        _maxRetries = Math.Clamp(maxRetries, 0, 2);
        _initialRetryDelay = initialRetryDelay ?? TimeSpan.FromMilliseconds(10);
    }

    /// <inheritdoc />
    public async Task<SinkSendResult> SendBatchAsync(IReadOnlyList<LogForwarderEvent> batch, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
        {
            return new SinkSendResult(true, "送信対象イベントはありません。");
        }

        if (!_options.SiemHttpEnabled)
        {
            return new SinkSendResult(false, "SIEM HTTP 転送は無効です。");
        }

        if (!LogForwarderOptions.TryValidateSiemEndpointUri(_options.SiemEndpointUrl, _options.AllowPlaintextHttp, out Uri? endpointUri, out string? uriError)
            || endpointUri is null)
        {
            return new SinkSendResult(false, $"SIEM エンドポイント URL が不正です: {uriError}");
        }

        SiemAuthMode authMode = _options.GetSiemAuthMode();
        if (authMode == SiemAuthMode.CustomHeader && !LogForwarderOptions.IsValidHttpHeaderName(_options.SiemAuthHeaderName))
        {
            return new SinkSendResult(false, "カスタム認証ヘッダー名が不正です。");
        }

        (string content, string mediaType) = LogEventFormatter.FormatSiemBatchPayload(batch, _options);
        HttpClient client = _directHttpClient ?? _httpClientFactory!.CreateClient(LogForwarderOptions.DefaultHttpClientName);

        int attempts = 1 + _maxRetries;
        string lastError = "SIEM HTTP 送信に失敗しました。";

        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt > 0)
            {
                TimeSpan delay = TimeSpan.FromMilliseconds(_initialRetryDelay.TotalMilliseconds * Math.Pow(3, attempt - 1));
                try
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return new SinkSendResult(false, "SIEM HTTP 送信がキャンセルされました。");
                }
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, endpointUri)
            {
                Content = new StringContent(content, Encoding.UTF8, mediaType),
            };
            ApplyAuthenticationHeader(req, authMode, _options.SiemAuthHeaderName, _options.SiemAuthToken);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_options.GetEffectiveSiemTimeout());

            try
            {
                using HttpResponseMessage resp = await client.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    return new SinkSendResult(true, $"SIEM HTTP へ {batch.Count} 件送信しました。HTTP ステータス: {(int)resp.StatusCode}");
                }

                lastError = $"SIEM HTTP 応答エラー: HTTP {(int)resp.StatusCode}";
                if ((int)resp.StatusCode is >= 400 and < 500 and not 429)
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return new SinkSendResult(false, "SIEM HTTP 送信がキャンセルされました。");
            }
            catch (OperationCanceledException)
            {
                lastError = "SIEM HTTP 送信がタイムアウトしました。";
            }
            catch (Exception ex)
            {
                lastError = $"SIEM HTTP 送信例外: {ex.GetType().Name}";
                _logger?.LogWarning(ex, "SIEM HTTP batch send failed (Attempt={Attempt}/{Total}, BatchSize={BatchSize}).", attempt + 1, attempts, batch.Count);
            }
        }

        _logger?.LogWarning("SIEM HTTP batch dropped after retries ({BatchSize} events, Reason={Reason}).", batch.Count, lastError);
        return new SinkSendResult(false, lastError);
    }

    private static void ApplyAuthenticationHeader(
        HttpRequestMessage request,
        SiemAuthMode authMode,
        string headerName,
        string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return;
        }

        switch (authMode)
        {
            case SiemAuthMode.Bearer:
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                break;
            case SiemAuthMode.SplunkHec:
                request.Headers.Authorization = new AuthenticationHeaderValue("Splunk", token);
                break;
            case SiemAuthMode.CustomHeader:
                request.Headers.TryAddWithoutValidation(headerName.Trim(), token);
                break;
            default:
                break;
        }
    }
}
