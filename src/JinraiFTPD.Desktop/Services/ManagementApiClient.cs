// ============================================================================
// ファイル名 : ManagementApiClient.cs
// 機能概要   : 管理 API (REST/WebSocket) 共通 HTTP 通信基盤および認証・セッション・パスキー通信
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Text.Json;
using JinraiFTPD.Core;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 REST API および WebSocket テレメトリと通信するクライアントクラスです。
/// </summary>
/// <param name="httpClient">API リクエスト送信に使用する HttpClient インスタンス。</param>
public sealed partial class ManagementApiClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions s_jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private string? _bearerToken;

    /// <summary>現在クライアントに設定されている Bearer アクセストークンを取得します。</summary>
    public string? BearerToken => _bearerToken;

    /// <summary>直近の API 呼び出しで発生したエラーメッセージを取得します。</summary>
    public string? LastErrorMessage { get; private set; }

    /// <summary>直近の API 呼び出しで返却された詳細エラーメッセージ一覧を取得します。</summary>
    public IReadOnlyList<string> LastErrorMessages { get; private set; } = [];

    /// <summary>直近の ACME 操作で取得された構造化エラー詳細（CA エラー・診断ログ等）を取得します。</summary>
    public DesktopAcmeOperationError? LastAcmeError { get; private set; }

    /// <summary>直近の ACME 開始操作がバックグラウンド実行（202 Accepted）となった場合の進捗情報を取得します。</summary>
    public DesktopAcmeVerificationProgress? LastStartedAcmeProgress { get; private set; }

    /// <summary>認証済み状態で 401 Unauthorized 応答を受信した際に呼び出されるコールバックを取得または設定します。</summary>
    public Action? OnUnauthorized { get; set; }

    /// <summary>サーバーとの通信断または 502/503/504 エラーを検知した際に呼び出されるコールバックを取得または設定します。</summary>
    public Action<string>? OnDisconnected { get; set; }

    /// <summary>サーバー通信断や TLS 証明書検証エラーの原因例外を通知する拡張コールバックを取得または設定します。</summary>
    public Action<Exception>? OnDisconnectedException { get; set; }

    /// <summary>
    /// [IsTlsCertificateException] 指定された例外（および内部例外チェーン）が TLS 証明書検証エラーに起因するかを判定します。
    /// </summary>
    /// <param name="ex">判定対象の例外。</param>
    /// <returns>TLS 証明書検証エラーに起因する場合は true。</returns>
    public static bool IsTlsCertificateException(Exception? ex)
    {
        for (Exception? cur = ex; cur is not null; cur = cur.InnerException)
        {
            if (cur is AuthenticationException)
            {
                return true;
            }

            if (cur is HttpRequestException httpEx && httpEx.HttpRequestError == HttpRequestError.SecureConnectionError)
            {
                return true;
            }

            string msg = cur.Message ?? string.Empty;
            if (msg.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("TLS", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("certificate", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("remote certificate", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("証明書", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [IsDisconnectStatusCode] HTTP ステータスコードがゲートウェイエラーまたはサービス停止（502 / 503 / 504）を表すか判定します。
    /// </summary>
    /// <param name="statusCode">判定対象の HTTP ステータスコード。</param>
    /// <returns>502 / 503 / 504 の場合は true。</returns>
    public static bool IsDisconnectStatusCode(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    /// <summary>
    /// [Create] 指定されたベース URL と証明書検証設定で新しい ManagementApiClient インスタンスを生成します。
    /// </summary>
    /// <param name="baseUrl">管理 API サーバーのベース URL。</param>
    /// <param name="allowSelfSignedCertificate">自己署名証明書を許可する場合は true、厳格検証する場合は false。</param>
    /// <returns>初期化済みの ManagementApiClient インスタンス。</returns>
    /// <remarks>
    /// 注意点：allowSelfSignedCertificate に true を指定するとすべてのサーバー証明書エラーが無視されます。
    /// </remarks>
    public static ManagementApiClient Create(string baseUrl, bool allowSelfSignedCertificate)
    {
        var handler = new HttpClientHandler();
        if (allowSelfSignedCertificate)
        {
            handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        }

        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/')),
            Timeout = TimeSpan.FromSeconds(150),
        };
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-Requested-With", "JinraiFTPD");
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-Jinrai-Client", "Desktop");
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"JinraiFTPD-Desktop/{AppVersionInfo.Current}");
        return new ManagementApiClient(http);
    }

    /// <summary>
    /// [UpdateBaseUrl] 内部の HttpClient が使用するベースアドレスを新しい URL へ更新します。
    /// </summary>
    /// <param name="baseUrl">新しい絶対 URI 文字列。</param>
    /// <remarks>
    /// 注意点：絶対 URI として解析できない文字列が渡された場合は変更を行いません。
    /// </remarks>
    public void UpdateBaseUrl(string baseUrl)
    {
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri))
        {
            httpClient.BaseAddress = uri;
        }
    }

    /// <summary>
    /// [SetBearerToken] 以降の API リクエストで使用する Bearer 認証トークンを設定または解除します。
    /// </summary>
    /// <param name="token">設定する JWT アクセストークン。null または空白の場合は Authorization ヘッダを解除します。</param>
    /// <remarks>
    /// 注意点：スレッドセーフではないため、単一クライアントの認証状態変更は直列化して呼び出してください。
    /// </remarks>
    public void SetBearerToken(string? token)
    {
        _bearerToken = token;
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token);
    }

    /// <summary>
    /// [CheckUnauthorized] 401 Unauthorized かつトークン設定済みの場合は未認証コールバックを起動します。
    /// </summary>
    /// <param name="resp">検査対象の HTTP レスポンス。</param>
    /// <remarks>
    /// 注意点：通常業務 API の 4xx/5xx 応答ではサーバー切断イベントを発火せず、HTTP エラーとして呼び出し元へ返却します。
    /// </remarks>
    private void CheckUnauthorized(HttpResponseMessage resp)
    {
        if (resp.StatusCode == HttpStatusCode.Unauthorized && !string.IsNullOrEmpty(_bearerToken))
        {
            OnUnauthorized?.Invoke();
        }
    }

    /// <summary>
    /// [SendCheckedAsync] 呼び出しごとのタイムアウトおよび切断検知制御を指定して HTTP リクエストを送信します。
    /// </summary>
    /// <param name="sendAsync">リンクトークンを受け取る HTTP リクエスト送信デリゲート。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <param name="timeout">個別タイムアウト（省略時は 20 秒）。</param>
    /// <param name="suppressDisconnectOnTimeout">タイムアウト時にサーバー切断イベントを抑止する場合は true。</param>
    /// <returns>取得された HTTP レスポンス。</returns>
    private async Task<HttpResponseMessage> SendCheckedAsync(
        Func<CancellationToken, Task<HttpResponseMessage>> sendAsync,
        CancellationToken ct,
        TimeSpan? timeout = null,
        bool suppressDisconnectOnTimeout = false)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout ?? TimeSpan.FromSeconds(20));
        try
        {
            return await sendAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            if (suppressDisconnectOnTimeout)
            {
                throw new TimeoutException(
                    "ACME 検証処理がタイムアウトしました。サーバーは稼働中です。DNS の反映状態を確認して再試行してください。",
                    ex);
            }

            OnDisconnected?.Invoke($"通信タイムアウト: {ex.Message}");
            throw;
        }
        catch (AuthenticationException ex)
        {
            NotifyDisconnected(ex);
            throw;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            NotifyDisconnected(ex);
            throw;
        }
    }

    /// <summary>
    /// [SendCoreAsync] リクエスト構築・送信・タイムアウト／切断検知・401 セッション失効通知を一本化した共通送信パイプラインです。
    /// </summary>
    /// <param name="method">HTTP メソッド。</param>
    /// <param name="relativeUrl">API 相対 URL。</param>
    /// <param name="content">送信コンテンツ（任意）。</param>
    /// <param name="notifyUnauthorized">401 応答時に OnUnauthorized を発火する場合は true。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <param name="timeout">個別タイムアウト（省略時は 20 秒）。</param>
    /// <param name="suppressDisconnectOnTimeout">タイムアウト時に切断通知を抑止する場合は true。</param>
    /// <returns>受信した HTTP レスポンス。</returns>
    private async Task<HttpResponseMessage> SendCoreAsync(
        HttpMethod method,
        string relativeUrl,
        HttpContent? content = null,
        bool notifyUnauthorized = true,
        CancellationToken ct = default,
        TimeSpan? timeout = null,
        bool suppressDisconnectOnTimeout = false)
    {
        HttpResponseMessage resp = await SendCheckedAsync(
            async linkedCt =>
            {
                using var req = new HttpRequestMessage(method, relativeUrl) { Content = content };
                return await httpClient.SendAsync(req, linkedCt);
            },
            ct,
            timeout,
            suppressDisconnectOnTimeout);
        if (notifyUnauthorized)
        {
            CheckUnauthorized(resp);
        }

        return resp;
    }

    /// <summary>
    /// [ResetLastErrors] 直近の単一・複数エラーメッセージをクリアします。
    /// </summary>
    private void ResetLastErrors()
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
    }

    /// <summary>
    /// [CaptureErrorAsync] エラー応答本文を一度だけ読み込み、LastErrorMessage / LastErrorMessages へ格納します。
    /// </summary>
    /// <param name="resp">エラー応答を含む HttpResponseMessage。</param>
    /// <param name="fallbackErrorMessage">本文から抽出できない場合のフォールバックメッセージ。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>抽出された単一エラーメッセージ。</returns>
    private async Task<string> CaptureErrorAsync(
        HttpResponseMessage resp,
        string? fallbackErrorMessage,
        CancellationToken ct)
    {
        string body = await resp.Content.ReadAsStringAsync(ct);
        string single = ExtractErrorMessageFromBody(body, resp);
        if (string.IsNullOrWhiteSpace(single) && !string.IsNullOrWhiteSpace(fallbackErrorMessage))
        {
            single = fallbackErrorMessage;
        }

        IReadOnlyList<string> list = ExtractErrorMessagesFromBody(body, resp);
        if (list.Count == 0 && !string.IsNullOrWhiteSpace(single))
        {
            list = [single];
        }

        LastErrorMessage = single;
        LastErrorMessages = list;
        return single;
    }

    /// <summary>
    /// [EnsureSuccessOrThrowAsync] 非成功レスポンス時にエラー本文を解析記録したうえで HttpRequestException を送出します。
    /// </summary>
    /// <param name="resp">検証対象の HTTP レスポンス。</param>
    /// <param name="fallbackErrorMessage">本文から抽出できない場合のフォールバックメッセージ。</param>
    /// <param name="ct">キャンセルトークン。</param>
    private async Task EnsureSuccessOrThrowAsync(
        HttpResponseMessage resp,
        string? fallbackErrorMessage,
        CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode)
        {
            return;
        }

        string msg = await CaptureErrorAsync(resp, fallbackErrorMessage, ct);
        throw new HttpRequestException(msg, inner: null, statusCode: resp.StatusCode);
    }

    /// <summary>
    /// [SendJsonAsync] JSON リクエストを共通パイプラインで送信し、成功時は TResponse へデシリアライズします。
    /// </summary>
    /// <typeparam name="TResponse">成功時の応答 DTO 型。</typeparam>
    /// <param name="method">HTTP メソッド。</param>
    /// <param name="relativeUrl">API 相対 URL。</param>
    /// <param name="requestBody">送信する JSON ボディ（null の場合はボディなし）。</param>
    /// <param name="fallbackError">本文が空の場合に使用するフォールバックエラー文言。</param>
    /// <param name="notifyUnauthorized">401 応答時に OnUnauthorized を発火する場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="requestJsonOptions">送信 JSON シリアライズオプション（任意）。</param>
    /// <returns>成功時はデシリアライズ結果、非成功時は default。</returns>
    private async Task<TResponse?> SendJsonAsync<TResponse>(
        HttpMethod method,
        string relativeUrl,
        object? requestBody = null,
        string? fallbackError = null,
        bool notifyUnauthorized = true,
        CancellationToken ct = default,
        JsonSerializerOptions? requestJsonOptions = null)
    {
        ResetLastErrors();
        using JsonContent? content = requestBody is null
            ? null
            : JsonContent.Create(requestBody, options: requestJsonOptions);
        using HttpResponseMessage resp = await SendCoreAsync(method, relativeUrl, content, notifyUnauthorized, ct);
        if (!resp.IsSuccessStatusCode)
        {
            await CaptureErrorAsync(resp, fallbackError, ct);
            return default;
        }

        return await resp.Content.ReadFromJsonAsync<TResponse>(s_jsonOpts, ct);
    }

    /// <summary>
    /// [SendNoContentAsync] 戻り値なし（成功可否のみ）の API を共通パイプラインで呼び出します。
    /// </summary>
    /// <param name="method">HTTP メソッド。</param>
    /// <param name="relativeUrl">API 相対 URL。</param>
    /// <param name="requestBody">送信する JSON ボディ（null の場合はボディなし）。</param>
    /// <param name="fallbackError">本文が空の場合に使用するフォールバックエラー文言。</param>
    /// <param name="notifyUnauthorized">401 応答時に OnUnauthorized を発火する場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="requestJsonOptions">送信 JSON シリアライズオプション（任意）。</param>
    /// <returns>2xx 応答時は true、それ以外は false。</returns>
    private async Task<bool> SendNoContentAsync(
        HttpMethod method,
        string relativeUrl,
        object? requestBody = null,
        string? fallbackError = null,
        bool notifyUnauthorized = true,
        CancellationToken ct = default,
        JsonSerializerOptions? requestJsonOptions = null)
    {
        ResetLastErrors();
        using JsonContent? content = requestBody is null
            ? null
            : JsonContent.Create(requestBody, options: requestJsonOptions);
        using HttpResponseMessage resp = await SendCoreAsync(method, relativeUrl, content, notifyUnauthorized, ct);
        if (!resp.IsSuccessStatusCode)
        {
            await CaptureErrorAsync(resp, fallbackError, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [SendJsonOrThrowAsync] 非成功時に HttpRequestException を送出する GET 系一覧 API 用共通ヘルパーです。
    /// </summary>
    /// <typeparam name="TResponse">成功時の応答 DTO 型。</typeparam>
    /// <param name="method">HTTP メソッド。</param>
    /// <param name="relativeUrl">API 相対 URL。</param>
    /// <param name="notifyUnauthorized">401 応答時に OnUnauthorized を発火する場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>デシリアライズされた応答 DTO。</returns>
    private async Task<TResponse?> SendJsonOrThrowAsync<TResponse>(
        HttpMethod method,
        string relativeUrl,
        bool notifyUnauthorized = false,
        CancellationToken ct = default)
    {
        using HttpResponseMessage resp = await SendCoreAsync(method, relativeUrl, content: null, notifyUnauthorized, ct);
        await EnsureSuccessOrThrowAsync(resp, fallbackErrorMessage: null, ct);
        return await resp.Content.ReadFromJsonAsync<TResponse>(s_jsonOpts, ct);
    }

    /// <summary>
    /// [SendTextDownloadAsync] Content-Disposition 付き UTF-8 テキストダウンロード API を共通処理します。
    /// </summary>
    private async Task<DesktopBackupExportResult?> SendTextDownloadAsync(
        HttpMethod method,
        string relativeUrl,
        object? requestBody,
        string defaultFileName,
        bool notifyUnauthorized = true,
        CancellationToken ct = default)
    {
        ResetLastErrors();
        using JsonContent? content = requestBody is null ? null : JsonContent.Create(requestBody);
        using HttpResponseMessage resp = await SendCoreAsync(method, relativeUrl, content, notifyUnauthorized, ct);
        if (!resp.IsSuccessStatusCode)
        {
            await CaptureErrorAsync(resp, fallbackErrorMessage: null, ct);
            return null;
        }

        string fileName = ExtractDownloadFileName(resp, defaultFileName);
        string contentUtf8 = await resp.Content.ReadAsStringAsync(ct);
        return new DesktopBackupExportResult(fileName, contentUtf8);
    }

    /// <summary>
    /// [SendBinaryDownloadAsync] Content-Disposition 付きバイナリダウンロード API を共通処理します。
    /// </summary>
    private async Task<DesktopBinaryDownloadResult?> SendBinaryDownloadAsync(
        HttpMethod method,
        string relativeUrl,
        string defaultFileName,
        bool notifyUnauthorized = true,
        CancellationToken ct = default)
    {
        ResetLastErrors();
        using HttpResponseMessage resp = await SendCoreAsync(method, relativeUrl, content: null, notifyUnauthorized, ct);
        if (!resp.IsSuccessStatusCode)
        {
            await CaptureErrorAsync(resp, fallbackErrorMessage: null, ct);
            return null;
        }

        string fileName = ExtractDownloadFileName(resp, defaultFileName);
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        return new DesktopBinaryDownloadResult(fileName, bytes);
    }

    /// <summary>
    /// [ExtractDownloadFileName] Content-Disposition ヘッダからファイル名を抽出し、未指定時は既定名を返します。
    /// </summary>
    private static string ExtractDownloadFileName(HttpResponseMessage resp, string fallbackFileName)
    {
        string? headerFileName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName;
        return string.IsNullOrWhiteSpace(headerFileName)
            ? fallbackFileName
            : headerFileName.Trim().Trim('"');
    }

    /// <summary>
    /// [NotifyDisconnected] 接続断または TLS 検証エラー発生時に登録された切断コールバックへ通知します。
    /// </summary>
    /// <param name="ex">原因となった例外。</param>
    private void NotifyDisconnected(Exception ex)
    {
        if (OnDisconnectedException is not null)
        {
            OnDisconnectedException.Invoke(ex);
        }
        else
        {
            OnDisconnected?.Invoke(ex.Message);
        }
    }

    /// <summary>
    /// [ReadAcmeErrorAsync] ACME 関連エンドポイントのエラー応答から構造化 <see cref="DesktopAcmeOperationError"/> を抽出します。
    /// </summary>
    /// <param name="resp">エラー応答を含む HttpResponseMessage。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>構造化エラーレコード。</returns>
    private async Task<DesktopAcmeOperationError> ReadAcmeErrorAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        string body = await resp.Content.ReadAsStringAsync(ct);
        string fallback = ExtractErrorMessageFromBody(body, resp);
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                DesktopAcmeOperationError? parsed = JsonSerializer.Deserialize<DesktopAcmeOperationError>(body, s_jsonOpts);
                if (parsed is not null && (!string.IsNullOrWhiteSpace(parsed.Message) || !string.IsNullOrWhiteSpace(parsed.Error)))
                {
                    string msg = !string.IsNullOrWhiteSpace(parsed.Message) ? parsed.Message : parsed.Error!;
                    return parsed with { Message = msg, Error = parsed.Error ?? msg };
                }
            }
            catch
            {
                // JSON 形式でない場合はフォールバック
            }
        }

        return new DesktopAcmeOperationError(fallback, fallback);
    }

    /// <summary>
    /// [ExtractErrorMessageFromBody] JSON またはテキスト応答本文からエラーメッセージ文字列を抽出します。
    /// </summary>
    private static string ExtractErrorMessageFromBody(string body, HttpResponseMessage resp)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (string key in new[] { "message", "detail", "error", "title" })
                    {
                        if (doc.RootElement.TryGetProperty(key, out JsonElement el) &&
                            el.ValueKind == JsonValueKind.String &&
                            !string.IsNullOrWhiteSpace(el.GetString()))
                        {
                            return el.GetString()!;
                        }
                    }

                    if (doc.RootElement.TryGetProperty("errors", out JsonElement errs) &&
                        errs.ValueKind == JsonValueKind.Array)
                    {
                        string[] items = errs.EnumerateArray()
                            .Select(x => x.GetString())
                            .Where(x => !string.IsNullOrWhiteSpace(x))
                            .ToArray()!;
                        if (items.Length > 0)
                        {
                            return string.Join(" / ", items);
                        }
                    }
                }
            }
            catch
            {
                return body.Trim();
            }
        }

        return $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}".Trim();
    }

    /// <summary>
    /// [ExtractErrorMessagesFromBody] JSON またはテキスト応答本文から箇条書き表示向けのエラーメッセージ一覧を抽出します。
    /// </summary>
    private static IReadOnlyList<string> ExtractErrorMessagesFromBody(string body, HttpResponseMessage resp)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("errors", out JsonElement errs))
                {
                    if (errs.ValueKind == JsonValueKind.Array)
                    {
                        string[] items = errs.EnumerateArray()
                            .Where(x => x.ValueKind == JsonValueKind.String)
                            .Select(x => x.GetString()?.Trim())
                            .Where(x => !string.IsNullOrWhiteSpace(x))
                            .Distinct(StringComparer.Ordinal)
                            .ToArray()!;
                        if (items.Length > 0)
                        {
                            return items;
                        }
                    }
                    else if (errs.ValueKind == JsonValueKind.Object)
                    {
                        var dictItems = new List<string>();
                        foreach (JsonProperty prop in errs.EnumerateObject())
                        {
                            if (prop.Value.ValueKind == JsonValueKind.Array)
                            {
                                foreach (JsonElement item in prop.Value.EnumerateArray())
                                {
                                    string? s = item.ValueKind == JsonValueKind.String ? item.GetString()?.Trim() : null;
                                    if (!string.IsNullOrWhiteSpace(s))
                                    {
                                        dictItems.Add(s);
                                    }
                                }
                            }
                            else if (prop.Value.ValueKind == JsonValueKind.String)
                            {
                                string? s = prop.Value.GetString()?.Trim();
                                if (!string.IsNullOrWhiteSpace(s))
                                {
                                    dictItems.Add(s);
                                }
                            }
                        }

                        if (dictItems.Count > 0)
                        {
                            return dictItems.Distinct(StringComparer.Ordinal).ToArray();
                        }
                    }
                }
            }
            catch
            {
                // JSON 解析失敗時は単一抽出へフォールバック
            }
        }

        string single = ExtractErrorMessageFromBody(body, resp);
        return string.IsNullOrWhiteSpace(single) ? [] : [single];
    }

    /// <summary>
    /// [GetBootstrapStatusInfoAsync] サーバーの初期セットアップ完了状態およびパスキー登録有無を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>初期化状態・パスキー登録有無を含むステータス情報。応答が空の場合は null。</returns>
    public async Task<DesktopBootstrapStatus?> GetBootstrapStatusInfoAsync(CancellationToken ct = default)
    {
        BootstrapStatusPayload? payload = await SendJsonOrThrowAsync<BootstrapStatusPayload>(
            HttpMethod.Get,
            "/api/v1/system/bootstrap-status",
            notifyUnauthorized: false,
            ct);
        return payload is null ? null : new DesktopBootstrapStatus(payload.IsInitialized, payload.HasPasskeys);
    }

    /// <summary>
    /// [GetBootstrapStatusAsync] サーバーの初期セットアップ（ブートストラップ）完了状態を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>初期化済みの場合は true、未初期化の場合は false、取得失敗時は null。</returns>
    public async Task<bool?> GetBootstrapStatusAsync(CancellationToken ct = default)
    {
        DesktopBootstrapStatus? status = await GetBootstrapStatusInfoAsync(ct);
        return status?.IsInitialized;
    }

    /// <summary>
    /// [CheckSessionAsync] 再接続後などに現在のセッション有効性を検証し、到達可否・認証状態・セッション詳細を返却します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>到達可否・認証有効フラグ・セッション情報のタプル。</returns>
    public async Task<(bool Reachable, bool Authenticated, DesktopSessionStatus? Session)> CheckSessionAsync(CancellationToken ct = default)
    {
        try
        {
            using HttpResponseMessage resp = await SendCoreAsync(
                HttpMethod.Get,
                "/api/v1/auth/session",
                notifyUnauthorized: false,
                ct: ct);
            if (IsDisconnectStatusCode(resp.StatusCode))
            {
                return (false, false, null);
            }

            if (resp.StatusCode == HttpStatusCode.Unauthorized || !resp.IsSuccessStatusCode)
            {
                return (true, false, null);
            }

            DesktopSessionStatus? sess = await resp.Content.ReadFromJsonAsync<DesktopSessionStatus>(s_jsonOpts, ct);
            return (true, sess?.Authenticated == true, sess);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return (false, false, null);
        }
    }

    /// <summary>
    /// [BootstrapAsync] ブートストラップトークンを使用して最初の管理者アカウントを作成し、TOTP 初期情報を取得します。
    /// </summary>
    public async Task<DesktopBootstrapResult> BootstrapAsync(
        string bootstrapToken,
        string username,
        string password,
        CancellationToken ct = default)
    {
        using HttpResponseMessage resp = await SendCoreAsync(
            HttpMethod.Post,
            "/api/v1/auth/bootstrap",
            JsonContent.Create(new { bootstrapToken, username, password }),
            notifyUnauthorized: false,
            ct: ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new DesktopBootstrapResult(false, null, null, null, [], $"Bootstrap failed ({(int)resp.StatusCode}).");
        }

        BootstrapApiPayload? data = await resp.Content.ReadFromJsonAsync<BootstrapApiPayload>(s_jsonOpts, ct);
        return data is null
            ? new DesktopBootstrapResult(false, null, null, null, [], "Empty bootstrap response.")
            : new DesktopBootstrapResult(true, data.TotpSecretBase32, data.OtpauthUri, data.QrCodeDataUrl, data.RecoveryCodes, null);
    }

    /// <summary>
    /// [LoginAsync] ユーザー名とパスワードでログイン認証を実行し、成功かつ MFA 不要時は Bearer トークンを設定します。
    /// </summary>
    public async Task<AuthSessionResult> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        using HttpResponseMessage resp = await SendCoreAsync(
            HttpMethod.Post,
            "/api/v1/auth/login",
            JsonContent.Create(new { username, password }),
            notifyUnauthorized: false,
            ct: ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new AuthSessionResult(false, false, null, null, null, null, $"Login failed ({(int)resp.StatusCode}).");
        }

        LoginApiPayload? payload = await resp.Content.ReadFromJsonAsync<LoginApiPayload>(s_jsonOpts, ct);
        if (payload is null)
        {
            return new AuthSessionResult(false, false, null, null, null, null, "Empty response.");
        }

        if (!payload.RequiresMfa && !string.IsNullOrEmpty(payload.AccessToken))
        {
            SetBearerToken(payload.AccessToken);
        }

        return new AuthSessionResult(true, payload.RequiresMfa, payload.MfaToken, payload.AccessToken, payload.Username, payload.Role, null, payload.HasPasskeys);
    }

    /// <summary>
    /// [VerifyTotpAsync] TOTP ワンタイムコードを検証し、認証完了後に Bearer トークンを設定します。
    /// </summary>
    public async Task<AuthSessionResult> VerifyTotpAsync(string mfaToken, string code, CancellationToken ct = default) =>
        await SendTokenAuthAsync("/api/v1/auth/totp", new { mfaToken, code }, "MFA failed", ct);

    /// <summary>
    /// [LocalBootstrapAsync] ローカルループバック専用ブートストラップトークンを用いて自動ログイン認証を行います。
    /// </summary>
    public async Task<AuthSessionResult> LocalBootstrapAsync(string localBootstrapToken, CancellationToken ct = default) =>
        await SendTokenAuthAsync("/api/v1/auth/local-bootstrap", new { localBootstrapToken }, "Local auth failed", ct);

    /// <summary>
    /// [SendTokenAuthAsync] トークン発行系認証エンドポイント（TOTP / ローカルブートストラップ）の共通送信処理です。
    /// </summary>
    private async Task<AuthSessionResult> SendTokenAuthAsync(
        string relativeUrl,
        object requestBody,
        string errorPrefix,
        CancellationToken ct)
    {
        using HttpResponseMessage resp = await SendCoreAsync(
            HttpMethod.Post,
            relativeUrl,
            JsonContent.Create(requestBody),
            notifyUnauthorized: false,
            ct: ct);
        if (!resp.IsSuccessStatusCode)
        {
            return new AuthSessionResult(false, false, null, null, null, null, $"{errorPrefix} ({(int)resp.StatusCode}).");
        }

        TokenApiPayload? payload = await resp.Content.ReadFromJsonAsync<TokenApiPayload>(s_jsonOpts, ct);
        if (payload is null)
        {
            return new AuthSessionResult(false, false, null, null, null, null, "Empty response.");
        }

        SetBearerToken(payload.AccessToken);
        return new AuthSessionResult(true, false, null, payload.AccessToken, payload.Username, payload.Role, null);
    }

    /// <summary>
    /// [GetPasskeysAsync] ログイン中の管理者に登録されているパスキー一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopPasskeyCredential>> GetPasskeysAsync(CancellationToken ct = default) =>
        await SendJsonAsync<List<DesktopPasskeyCredential>>(
            HttpMethod.Get,
            "/api/v1/auth/passkeys",
            notifyUnauthorized: false,
            ct: ct) ?? [];

    /// <summary>
    /// [BeginPasskeyRegistrationAsync] 新規パスキー登録用の WebAuthn オプションとチャレンジ識別子を取得します。
    /// </summary>
    public async Task<DesktopPasskeyOptionsResult> BeginPasskeyRegistrationAsync(string? deviceName, CancellationToken ct = default)
    {
        PasskeyOptionsPayload? payload = await SendJsonAsync<PasskeyOptionsPayload>(
            HttpMethod.Post,
            "/api/v1/auth/passkeys/register/options",
            new { deviceName },
            notifyUnauthorized: false,
            ct: ct);
        if (payload is null)
        {
            return new DesktopPasskeyOptionsResult(false, null, null, LastErrorMessage ?? "パスキー登録オプションの応答が空です。");
        }

        return new DesktopPasskeyOptionsResult(true, payload.ChallengeId, payload.Options, null);
    }

    /// <summary>
    /// [CompletePasskeyRegistrationAsync] クライアントが作成した Attestation 応答をサーバーで検証し、パスキーを保存します。
    /// </summary>
    public Task<DesktopPasskeyCredential?> CompletePasskeyRegistrationAsync(
        string challengeId,
        string deviceName,
        JsonElement attestationResponse,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopPasskeyCredential>(
            HttpMethod.Post,
            "/api/v1/auth/passkeys/register/verify",
            new { challengeId, deviceName, attestationResponse },
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [DeletePasskeyAsync] 指定されたパスキー資格情報を削除します。
    /// </summary>
    public Task<bool> DeletePasskeyAsync(Guid passkeyId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/auth/passkeys/{passkeyId}",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [BeginPasskeyLoginAsync] MFA トークンに紐づくパスキー認証オプション（AssertionOptions）を取得します。
    /// </summary>
    public async Task<DesktopPasskeyOptionsResult> BeginPasskeyLoginAsync(string mfaToken, CancellationToken ct = default)
    {
        PasskeyOptionsPayload? payload = await SendJsonAsync<PasskeyOptionsPayload>(
            HttpMethod.Post,
            "/api/v1/auth/passkeys/login/options",
            new { mfaToken },
            notifyUnauthorized: false,
            ct: ct);
        if (payload is null)
        {
            return new DesktopPasskeyOptionsResult(false, null, null, LastErrorMessage ?? "パスキー認証オプションの応答が空です。");
        }

        return new DesktopPasskeyOptionsResult(true, payload.ChallengeId, payload.Options, null);
    }

    /// <summary>
    /// [CompletePasskeyLoginAsync] クライアントの Assertion 応答を検証し、Bearer アクセストークンを確立します。
    /// </summary>
    public async Task<AuthSessionResult> CompletePasskeyLoginAsync(
        string challengeId,
        string mfaToken,
        JsonElement assertionResponse,
        CancellationToken ct = default)
    {
        TokenApiPayload? payload = await SendJsonAsync<TokenApiPayload>(
            HttpMethod.Post,
            "/api/v1/auth/passkeys/login/verify",
            new { challengeId, mfaToken, assertionResponse },
            notifyUnauthorized: false,
            ct: ct);
        if (payload is null)
        {
            return new AuthSessionResult(false, false, null, null, null, null, LastErrorMessage ?? "Empty response.");
        }

        SetBearerToken(payload.AccessToken);
        return new AuthSessionResult(true, false, null, payload.AccessToken, payload.Username, payload.Role, null);
    }

    /// <summary>
    /// [BeginPasswordlessPasskeyLoginAsync] ID/パスワード不要の Discoverable Credential パスキーログイン用オプションを取得します。
    /// </summary>
    /// <param name="username">任意の管理者ユーザー名（空または null の場合は全登録資格情報から選択）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>チャレンジ ID と W3C RequestOptions JSON を含む取得結果。</returns>
    public async Task<DesktopPasskeyOptionsResult> BeginPasswordlessPasskeyLoginAsync(
        string? username = null,
        CancellationToken ct = default)
    {
        object body = string.IsNullOrWhiteSpace(username)
            ? new { }
            : new { username = username.Trim() };
        PasskeyOptionsPayload? payload = await SendJsonAsync<PasskeyOptionsPayload>(
            HttpMethod.Post,
            "/api/v1/auth/passkey/options",
            body,
            notifyUnauthorized: false,
            ct: ct);
        if (payload is null)
        {
            return new DesktopPasskeyOptionsResult(false, null, null, LastErrorMessage ?? "パスキー認証オプションの応答が空です。");
        }

        return new DesktopPasskeyOptionsResult(true, payload.ChallengeId, payload.Options, null);
    }

    /// <summary>
    /// [CompletePasswordlessPasskeyLoginAsync] パスワードレスパスキー認証の Assertion 応答を検証し、Bearer アクセストークンを確立します。
    /// </summary>
    /// <param name="challengeId">チャレンジ識別子。</param>
    /// <param name="assertionResponse">WebAuthn Assertion JSON ペイロード。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>認証結果セッション情報。</returns>
    public async Task<AuthSessionResult> CompletePasswordlessPasskeyLoginAsync(
        string challengeId,
        JsonElement assertionResponse,
        CancellationToken ct = default)
    {
        TokenApiPayload? payload = await SendJsonAsync<TokenApiPayload>(
            HttpMethod.Post,
            "/api/v1/auth/passkey/verify",
            new { challengeId, assertionResponse },
            notifyUnauthorized: false,
            ct: ct);
        if (payload is null)
        {
            return new AuthSessionResult(false, false, null, null, null, null, LastErrorMessage ?? "パスキー認証に失敗しました。");
        }

        SetBearerToken(payload.AccessToken);
        return new AuthSessionResult(true, false, null, payload.AccessToken, payload.Username, payload.Role, null);
    }

    /// <summary>
    /// [GetSessionStatusAsync] 現在の認証トークンに対応するセッション状態を取得します。
    /// </summary>
    public Task<DesktopSessionStatus?> GetSessionStatusAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopSessionStatus>(
            HttpMethod.Get,
            "/api/v1/auth/session",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [LogoutAsync] サーバーへログアウトを通知し、ローカル保持の Bearer トークンをクリアします。
    /// </summary>
    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            using HttpResponseMessage _ = await SendCoreAsync(
                HttpMethod.Post,
                "/api/v1/auth/logout",
                notifyUnauthorized: false,
                ct: ct);
        }
        catch
        {
            // Best-effort logout notification to server
        }
        finally
        {
            SetBearerToken(null);
        }
    }

    /// <summary>ブートストラップ状態 API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record BootstrapStatusPayload(bool IsInitialized, bool HasPasskeys = false);

    /// <summary>ブートストラップ実行 API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record BootstrapApiPayload(string TotpSecretBase32, string? OtpauthUri, string? QrCodeDataUrl, IReadOnlyList<string> RecoveryCodes);

    /// <summary>ログイン API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record LoginApiPayload(bool RequiresMfa, string? MfaToken, string? AccessToken, string? Username, string? Role, bool HasPasskeys = false);

    /// <summary>パスキーチャレンジ API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record PasskeyOptionsPayload(string ChallengeId, JsonElement Options);

    /// <summary>トークン発行 API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record TokenApiPayload(string AccessToken, string Username, string Role);
}
