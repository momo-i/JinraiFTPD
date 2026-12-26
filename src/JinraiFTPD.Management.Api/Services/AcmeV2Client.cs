// ============================================================================
// ファイル名 : AcmeV2Client.cs
// 機能概要   : RFC 8555 準拠 ACME v2 クライアント（ES256 JWS・EAB・CSR 生成・チャレンジ・失効対応）
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-15
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using JinraiFTPD.Core;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [AcmeDirectoryInfo] ACME サーバーのディレクトリエンドポイント URL 群を保持するレコードです。
/// </summary>
public sealed record AcmeDirectoryInfo(
    string NewNonce,
    string NewAccount,
    string NewOrder,
    string RevokeCert);

/// <summary>
/// [AcmeAccountState] ACME アカウントキー（PEM）およびアカウント URL を保持するレコードです。
/// </summary>
public sealed record AcmeAccountState(
    string AccountKeyPem,
    string AccountUrl,
    string JwkThumbprint);

/// <summary>
/// [AcmeChallengeDescriptor] 承認（Authorization）内の単一チャレンジ項目を表します。
/// </summary>
public sealed record AcmeChallengeDescriptor(
    string Type,
    string Url,
    string Token,
    string Status,
    string Domain,
    bool IsWildcard);

/// <summary>
/// [AcmeOrderDescriptor] 新規オーダー作成後の注文 URL・Finalize URL・承認 URL 群を保持するレコードです。
/// </summary>
public sealed record AcmeOrderDescriptor(
    string OrderUrl,
    string Status,
    string FinalizeUrl,
    IReadOnlyList<string> AuthorizationUrls);

/// <summary>
/// [AcmeProblemException] ACME v2 サーバーからの RFC 8555 Problem Details エラーまたは invalid 検証状態を構造化保持する例外です。
/// </summary>
public sealed class AcmeProblemException : Exception
{
    /// <summary>HTTP 応答ステータスコード（取得できた場合）。</summary>
    public HttpStatusCode? HttpStatusCode { get; }

    /// <summary>CA が返却したエラー種別（RFC 8555 <c>type</c> フィールド）。</summary>
    public string? AcmeErrorType { get; }

    /// <summary>CA が返却した詳細エラーメッセージ（RFC 8555 <c>detail</c> フィールド）。</summary>
    public string? AcmeErrorDetail { get; }

    /// <summary>Authorization または Order のステータス（例：<c>invalid</c>）。</summary>
    public string? AcmeStatus { get; }

    /// <summary>検証失敗が発生した対象ドメイン名（判明している場合）。</summary>
    public string? TargetDomain { get; }

    /// <summary>
    /// [AcmeProblemException] 詳細フィールドを指定して例外インスタンスを生成します。
    /// </summary>
    /// <param name="message">日本語要約メッセージ。</param>
    /// <param name="httpStatusCode">HTTP ステータスコード。</param>
    /// <param name="acmeErrorType">ACME エラー種別。</param>
    /// <param name="acmeErrorDetail">ACME エラー詳細文。</param>
    /// <param name="acmeStatus">ACME リソースステータス。</param>
    /// <param name="targetDomain">対象ドメイン名。</param>
    /// <param name="innerException">内部例外。</param>
    public AcmeProblemException(
        string message,
        HttpStatusCode? httpStatusCode = null,
        string? acmeErrorType = null,
        string? acmeErrorDetail = null,
        string? acmeStatus = null,
        string? targetDomain = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        HttpStatusCode = httpStatusCode;
        AcmeErrorType = acmeErrorType;
        AcmeErrorDetail = acmeErrorDetail;
        AcmeStatus = acmeStatus;
        TargetDomain = targetDomain;
    }
}

/// <summary>
/// [AcmeV2Client] Let's Encrypt / ZeroSSL / カスタム CA と RFC 8555 プロトコルで通信するクライアント実装です。
/// </summary>
public sealed class AcmeV2Client
{
    /// <summary>ACME Authorization ポーリングの既定タイムアウト上限秒数（180 秒 / 3 分）。</summary>
    public const int DefaultAuthorizationPollTimeoutSeconds = 180;

    /// <summary>Replay-Nonce エラー（badNonce / base64url デコード不可等）発生時の最大自動リトライ回数（初回送信を含め最大 4 回試行）。</summary>
    public const int MaxNonceRetryCount = 3;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _nonceLock = new(1, 1);
    private string? _latestNonce;

    /// <summary>
    /// [AcmeV2Client] 既定の HTTP 設定で ACME v2 クライアントを初期化します。
    /// </summary>
    /// <param name="httpClient">外部注入またはテスト用の HttpClient（省略時は新規作成）。</param>
    public AcmeV2Client(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd($"JinraiFTPD-ACME/{AppVersionInfo.Current}");
        }
    }

    /// <summary>
    /// [GenerateAccountKeyPem] 新しい P-256 ECDSA アカウント秘密鍵を PKCS#8 PEM 形式で生成します。
    /// </summary>
    /// <returns>PKCS#8 PEM 形式の ECDSA 秘密鍵文字列。</returns>
    public static string GenerateAccountKeyPem()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return ecdsa.ExportPkcs8PrivateKeyPem();
    }

    /// <summary>
    /// [ComputeJwkThumbprint] アカウント秘密鍵 PEM から RFC 7638 準拠の JWK サムプリント（Base64Url）を算出します。
    /// </summary>
    /// <param name="accountKeyPem">P-256 ECDSA アカウント秘密鍵（PEM）。</param>
    /// <returns>Base64Url エンコードされた SHA-256 サムプリント文字列。</returns>
    public static string ComputeJwkThumbprint(string accountKeyPem)
    {
        using ECDsa ecdsa = ImportAccountKey(accountKeyPem);
        string canonicalJwk = BuildCanonicalJwkJson(ecdsa);
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJwk));
        return Base64UrlEncode(digest);
    }

    /// <summary>
    /// [ComputeKeyAuthorization] 指定トークンと JWK サムプリントから鍵認可文字列を生成します。
    /// </summary>
    /// <param name="token">ACME チャレンジトークン。</param>
    /// <param name="jwkThumbprint">アカウント JWK サムプリント。</param>
    /// <returns><c>{token}.{thumbprint}</c> 形式の鍵認可文字列。</returns>
    public static string ComputeKeyAuthorization(string token, string jwkThumbprint)
        => $"{token}.{jwkThumbprint}";

    /// <summary>
    /// [ComputeDns01TxtValue] 鍵認可文字列から DNS-01 TXT レコードへ登録すべき Base64Url(SHA-256) 値を算出します。
    /// </summary>
    /// <param name="keyAuthorization">鍵認可文字列。</param>
    /// <returns>DNS TXT レコード値。</returns>
    public static string ComputeDns01TxtValue(string keyAuthorization)
    {
        byte[] digest = SHA256.HashData(Encoding.ASCII.GetBytes(keyAuthorization));
        return Base64UrlEncode(digest);
    }

    /// <summary>
    /// [GetDirectoryAsync] ACME Directory URL から各エンドポイント URL を取得します。
    /// </summary>
    /// <param name="directoryUrl">ACME Directory URL。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <returns><see cref="AcmeDirectoryInfo"/>。</returns>
    public async Task<AcmeDirectoryInfo> GetDirectoryAsync(
        string directoryUrl,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null)
    {
        diagnosticLog?.Invoke($"ACME Directory 取得を開始します: {directoryUrl}");
        using HttpResponseMessage resp = await _http.GetAsync(directoryUrl, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(body);
            diagnosticLog?.Invoke($"ACME Directory 取得に失敗しました: HTTP {(int)resp.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(body)}");
            throw new AcmeProblemException(
                $"ACME Directory の取得に失敗しました ({(int)resp.StatusCode}): {ExtractAcmeError(body)}",
                resp.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(body),
                acmeStatus: null);
        }

        diagnosticLog?.Invoke($"ACME Directory 取得成功 (HTTP {(int)resp.StatusCode})");
        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        string newNonce = root.GetProperty("newNonce").GetString() ?? throw new InvalidOperationException("ACME Directory に newNonce がありません。");
        string newAccount = root.GetProperty("newAccount").GetString() ?? throw new InvalidOperationException("ACME Directory に newAccount がありません。");
        string newOrder = root.GetProperty("newOrder").GetString() ?? throw new InvalidOperationException("ACME Directory に newOrder がありません。");
        string revokeCert = root.GetProperty("revokeCert").GetString() ?? throw new InvalidOperationException("ACME Directory に revokeCert がありません。");
        return new AcmeDirectoryInfo(newNonce, newAccount, newOrder, revokeCert);
    }

    /// <summary>
    /// [EnsureAccountAsync] ACME サーバーへアカウントを登録または既存アカウント URL を取得します（ZeroSSL EAB 対応）。
    /// </summary>
    /// <param name="directory">取得済み ACME ディレクトリ情報。</param>
    /// <param name="email">連絡先メールアドレス。</param>
    /// <param name="existingKeyPem">既存アカウント鍵 PEM（新規時は null）。</param>
    /// <param name="eabKid">EAB Key Identifier（ZeroSSL 等使用時）。</param>
    /// <param name="eabHmacKey">EAB Base64Url エンコード済み HMAC キー（ZeroSSL 等使用時）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <returns>登録・確定済み <see cref="AcmeAccountState"/>。</returns>
    public async Task<AcmeAccountState> EnsureAccountAsync(
        AcmeDirectoryInfo directory,
        string email,
        string? existingKeyPem = null,
        string? eabKid = null,
        string? eabHmacKey = null,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null)
    {
        diagnosticLog?.Invoke($"ACME アカウント登録/確認を実行します (EAB={(string.IsNullOrWhiteSpace(eabKid) ? "なし" : "あり")})");
        string keyPem = string.IsNullOrWhiteSpace(existingKeyPem) ? GenerateAccountKeyPem() : existingKeyPem.Trim();
        using ECDsa accountKey = ImportAccountKey(keyPem);
        string thumbprint = ComputeJwkThumbprint(keyPem);

        Dictionary<string, object?> payload = new()
        {
            ["termsOfServiceAgreed"] = true,
            ["contact"] = new[] { $"mailto:{email.Trim()}" },
        };

        if (!string.IsNullOrWhiteSpace(eabKid) && !string.IsNullOrWhiteSpace(eabHmacKey))
        {
            payload["externalAccountBinding"] = BuildExternalAccountBinding(
                accountKey,
                directory.NewAccount,
                eabKid.Trim(),
                eabHmacKey.Trim());
        }

        AcmeHttpResult res = await SendSignedAsync(
            directory,
            directory.NewAccount,
            payload,
            accountKey,
            kid: null,
            ct,
            diagnosticLog: diagnosticLog);

        if (!res.IsSuccess)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(res.Body);
            diagnosticLog?.Invoke($"ACME アカウント登録失敗: HTTP {(int)res.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(res.Body)}");
            throw new AcmeProblemException(
                $"ACME アカウント登録に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}",
                res.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(res.Body));
        }

        string accountUrl = res.Location ?? throw new InvalidOperationException("ACME サーバーがアカウント Location URL を返却しませんでした。");
        diagnosticLog?.Invoke($"ACME アカウント確認完了 (HTTP {(int)res.StatusCode})");
        return new AcmeAccountState(keyPem, accountUrl, thumbprint);
    }

    /// <summary>
    /// [CreateOrderAsync] 指定ドメイン群に対する新規証明書オーダーを発行します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="domains">取得対象ドメイン一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <returns><see cref="AcmeOrderDescriptor"/>。</returns>
    public async Task<AcmeOrderDescriptor> CreateOrderAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        IReadOnlyList<string> domains,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null)
    {
        diagnosticLog?.Invoke($"ACME 新規オーダーを作成します (対象: {string.Join(", ", domains)})");
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        var payload = new
        {
            identifiers = domains.Select(d => new { type = "dns", value = d.Trim().ToLowerInvariant() }).ToArray(),
        };

        AcmeHttpResult res = await SendSignedAsync(
            directory,
            directory.NewOrder,
            payload,
            accountKey,
            account.AccountUrl,
            ct,
            diagnosticLog: diagnosticLog);

        if (!res.IsSuccess)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(res.Body);
            diagnosticLog?.Invoke($"ACME オーダー作成失敗: HTTP {(int)res.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(res.Body)}");
            throw new AcmeProblemException(
                $"ACME オーダー作成に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}",
                res.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(res.Body));
        }

        using JsonDocument doc = JsonDocument.Parse(res.Body);
        JsonElement root = doc.RootElement;
        string orderUrl = res.Location ?? throw new InvalidOperationException("ACME オーダー応答に Location URL がありません。");
        string status = root.TryGetProperty("status", out JsonElement stEl) ? stEl.GetString() ?? string.Empty : string.Empty;
        string finalizeUrl = root.GetProperty("finalize").GetString() ?? throw new InvalidOperationException("ACME オーダー応答に finalize URL がありません。");
        var authzUrls = new List<string>();
        if (root.TryGetProperty("authorizations", out JsonElement authEl) && authEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in authEl.EnumerateArray())
            {
                if (item.GetString() is { } u && !string.IsNullOrWhiteSpace(u))
                {
                    authzUrls.Add(u);
                }
            }
        }

        diagnosticLog?.Invoke($"ACME オーダー作成完了 (status={status}, authzCount={authzUrls.Count})");
        return new AcmeOrderDescriptor(orderUrl, status, finalizeUrl, authzUrls);
    }

    /// <summary>
    /// [GetAuthorizationChallengesAsync] 指定された Authorization URL から検証可能なチャレンジ一覧を取得します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="authzUrl">Authorization URL。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <returns>(Domain, AuthzStatus, Challenges) タプル。</returns>
    public async Task<(string Domain, string Status, IReadOnlyList<AcmeChallengeDescriptor> Challenges)> GetAuthorizationChallengesAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        string authzUrl,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null)
    {
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        AcmeHttpResult res = await SendSignedAsync(directory, authzUrl, payload: null, accountKey, account.AccountUrl, ct, diagnosticLog: diagnosticLog);
        if (!res.IsSuccess)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(res.Body);
            diagnosticLog?.Invoke($"Authorization 取得失敗 ({authzUrl}): HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)}");
            throw new AcmeProblemException(
                $"ACME Authorization 取得に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}",
                res.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(res.Body));
        }

        using JsonDocument doc = JsonDocument.Parse(res.Body);
        JsonElement root = doc.RootElement;
        string authzStatus = root.TryGetProperty("status", out JsonElement st) ? st.GetString() ?? string.Empty : string.Empty;
        bool isWildcard = root.TryGetProperty("wildcard", out JsonElement wc) && wc.ValueKind == JsonValueKind.True;
        string idValue = root.GetProperty("identifier").GetProperty("value").GetString() ?? string.Empty;
        string displayDomain = isWildcard ? $"*.{idValue}" : idValue;

        var list = new List<AcmeChallengeDescriptor>();
        if (root.TryGetProperty("challenges", out JsonElement chArr) && chArr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement ch in chArr.EnumerateArray())
            {
                string type = ch.GetProperty("type").GetString() ?? string.Empty;
                string url = ch.GetProperty("url").GetString() ?? string.Empty;
                string token = ch.TryGetProperty("token", out JsonElement tk) ? tk.GetString() ?? string.Empty : string.Empty;
                string status = ch.TryGetProperty("status", out JsonElement cst) ? cst.GetString() ?? string.Empty : string.Empty;
                list.Add(new AcmeChallengeDescriptor(type, url, token, status, idValue, isWildcard));
            }
        }

        diagnosticLog?.Invoke($"Authorization 取得完了: domain={displayDomain}, status={authzStatus}, challenges={list.Count}");
        return (displayDomain, authzStatus, list);
    }

    /// <summary>
    /// [GetOrderStatusAsync] ACME オーダー URL を POST-as-GET で照会し、現在のステータス・証明書 URL・エラー詳細を取得します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="orderUrl">照会対象の Order URL。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <returns>(Status, CertificateUrl, FinalizeUrl, ErrorType, ErrorDetail) のタプル。</returns>
    public async Task<(string Status, string? CertificateUrl, string? FinalizeUrl, string? ErrorType, string? ErrorDetail)> GetOrderStatusAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        string orderUrl,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null)
    {
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        AcmeHttpResult res = await SendSignedAsync(directory, orderUrl, payload: null, accountKey, account.AccountUrl, ct, diagnosticLog: diagnosticLog);
        if (!res.IsSuccess)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(res.Body);
            diagnosticLog?.Invoke($"Order 照会失敗 ({orderUrl}): HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)}");
            throw new AcmeProblemException(
                $"ACME オーダー状態の照会に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}",
                res.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(res.Body));
        }

        using JsonDocument doc = JsonDocument.Parse(res.Body);
        JsonElement root = doc.RootElement;
        string status = root.TryGetProperty("status", out JsonElement st) ? st.GetString() ?? string.Empty : string.Empty;
        string? certUrl = root.TryGetProperty("certificate", out JsonElement cEl) ? cEl.GetString() : null;
        string? finUrl = root.TryGetProperty("finalize", out JsonElement fEl) ? fEl.GetString() : null;
        (string? oErrType, string? oErrDetail) = string.Equals(status, "invalid", StringComparison.OrdinalIgnoreCase)
            ? ParseOrderError(root, res.Body)
            : (null, null);
        diagnosticLog?.Invoke($"Order 状態確認結果: status={status}");
        return (status, certUrl, finUrl, oErrType, oErrDetail);
    }

    /// <summary>
    /// [GetAuthorizationStatusAsync] Authorization URL を POST-as-GET で照会し、検証ステータスと失敗詳細を取得します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="authzUrl">照会対象の Authorization URL。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <returns>(Domain, Status, ErrorType, ErrorDetail, Challenges) のタプル。</returns>
    public async Task<(string? Domain, string Status, string? ErrorType, string? ErrorDetail, IReadOnlyList<AcmeChallengeDescriptor> Challenges)> GetAuthorizationStatusAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        string authzUrl,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null)
    {
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        AcmeHttpResult res = await SendSignedAsync(directory, authzUrl, payload: null, accountKey, account.AccountUrl, ct, diagnosticLog: diagnosticLog);
        if (!res.IsSuccess)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(res.Body);
            diagnosticLog?.Invoke($"Authorization 照会失敗 ({authzUrl}): HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)}");
            throw new AcmeProblemException(
                $"ACME Authorization の照会に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}",
                res.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(res.Body));
        }

        using JsonDocument doc = JsonDocument.Parse(res.Body);
        JsonElement root = doc.RootElement;
        string authzStatus = root.TryGetProperty("status", out JsonElement st) ? st.GetString() ?? string.Empty : string.Empty;
        string? domain = ExtractAuthorizationDomain(root);
        bool isWildcard = root.TryGetProperty("wildcard", out JsonElement wc) && wc.ValueKind == JsonValueKind.True;
        string idValue = root.TryGetProperty("identifier", out JsonElement idEl) && idEl.TryGetProperty("value", out JsonElement valEl)
            ? valEl.GetString() ?? string.Empty
            : string.Empty;

        var list = new List<AcmeChallengeDescriptor>();
        if (root.TryGetProperty("challenges", out JsonElement chArr) && chArr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement ch in chArr.EnumerateArray())
            {
                string type = ch.GetProperty("type").GetString() ?? string.Empty;
                string url = ch.GetProperty("url").GetString() ?? string.Empty;
                string token = ch.TryGetProperty("token", out JsonElement tk) ? tk.GetString() ?? string.Empty : string.Empty;
                string cStatus = ch.TryGetProperty("status", out JsonElement cst) ? cst.GetString() ?? string.Empty : string.Empty;
                list.Add(new AcmeChallengeDescriptor(type, url, token, cStatus, idValue, isWildcard));
            }
        }

        (string? aErrType, string? aErrDetail) = string.Equals(authzStatus, "invalid", StringComparison.OrdinalIgnoreCase)
            ? ExtractAuthorizationFailureInfo(root)
            : (null, null);
        diagnosticLog?.Invoke($"Authorization 状態確認: domain={domain ?? "-"}, status={authzStatus}");
        return (domain, authzStatus, aErrType, aErrDetail, list);
    }

    /// <summary>
    /// [TriggerChallengeAsync] ACME サーバーへ対象チャレンジの検証開始を通知します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="challengeUrl">対象チャレンジ URL。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    public async Task TriggerChallengeAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        string challengeUrl,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null)
    {
        diagnosticLog?.Invoke($"ACME チャレンジ検証通知を送信します: {challengeUrl}");
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        AcmeHttpResult res = await SendSignedAsync(directory, challengeUrl, new { }, accountKey, account.AccountUrl, ct, diagnosticLog: diagnosticLog);
        if (!res.IsSuccess)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(res.Body);
            diagnosticLog?.Invoke($"チャレンジ検証通知エラー ({challengeUrl}): HTTP {(int)res.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(res.Body)}");
            throw new AcmeProblemException(
                $"ACME チャレンジ開始要求に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}",
                res.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(res.Body));
        }

        diagnosticLog?.Invoke($"チャレンジ検証通知を受理しました (HTTP {(int)res.StatusCode})");
    }

    /// <summary>
    /// [WaitForAuthorizationsValidAsync] すべての Authorization が <c>valid</c> になるまで適応間隔で非同期ポーリング待機します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="authzUrls">待機対象の Authorization URL 一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <param name="pollTimeout">最大ポーリング待機時間（省略時は 180 秒）。</param>
    /// <param name="pollInterval">固定ポーリング間隔（省略時は開始 30 秒まで 2.5 秒、以降 5 秒の適応間隔）。</param>
    /// <param name="onPollAttempt">試行ごとの試行回数・ドメイン・ステータス通知コールバック（任意）。</param>
    public async Task WaitForAuthorizationsValidAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        IReadOnlyList<string> authzUrls,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null,
        TimeSpan? pollTimeout = null,
        TimeSpan? pollInterval = null,
        Action<int, string?, string>? onPollAttempt = null)
    {
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        TimeSpan effectiveTimeout = pollTimeout ?? TimeSpan.FromSeconds(DefaultAuthorizationPollTimeoutSeconds);
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        DateTimeOffset deadline = startedAt.Add(effectiveTimeout);

        foreach (string authzUrl in authzUrls)
        {
            int attempt = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                attempt++;
                AcmeHttpResult res = await SendSignedAsync(directory, authzUrl, payload: null, accountKey, account.AccountUrl, ct, diagnosticLog: diagnosticLog);
                if (!res.IsSuccess)
                {
                    (string? errType, string? errDetail) = ParseAcmeProblem(res.Body);
                    diagnosticLog?.Invoke($"Authorization ポーリング試行 #{attempt} で HTTP エラー: HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)}");
                    throw new AcmeProblemException(
                        $"ACME 検証状態のポーリングに失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}",
                        res.StatusCode,
                        errType,
                        errDetail ?? ExtractAcmeError(res.Body));
                }

                using JsonDocument doc = JsonDocument.Parse(res.Body);
                JsonElement root = doc.RootElement;
                string status = root.TryGetProperty("status", out JsonElement st) ? st.GetString() ?? string.Empty : string.Empty;
                string? authzDomain = ExtractAuthorizationDomain(root);
                diagnosticLog?.Invoke($"Authorization ポーリング試行 #{attempt}: domain={authzDomain ?? "-"}, status={status}");
                onPollAttempt?.Invoke(attempt, authzDomain, status);

                if (string.Equals(status, "valid", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (string.Equals(status, "invalid", StringComparison.OrdinalIgnoreCase))
                {
                    (string? errType, string errDetail) = ExtractAuthorizationFailureInfo(root);
                    diagnosticLog?.Invoke($"CA がドメイン検証を invalid と判定: domain={authzDomain ?? "-"}, type={errType ?? "-"}, detail={errDetail}");
                    throw new AcmeProblemException(
                        $"ACME ドメイン所有権の検証に失敗しました: {errDetail}",
                        HttpStatusCode.UnprocessableEntity,
                        errType,
                        errDetail,
                        acmeStatus: status,
                        targetDomain: authzDomain);
                }

                DateTimeOffset now = DateTimeOffset.UtcNow;
                if (now >= deadline)
                {
                    diagnosticLog?.Invoke($"Authorization 検証ポーリングが {effectiveTimeout.TotalSeconds:0} 秒でタイムアウトしました (domain={authzDomain ?? "-"}, lastStatus={status})");
                    throw new TimeoutException($"ACME ドメイン所有権の検証待機が {effectiveTimeout.TotalSeconds:0} 秒でタイムアウトしました。最終ステータス: {status}。ZeroSSL 等の CA 側で検証に時間がかかっている場合があります。");
                }

                TimeSpan delay = pollInterval ?? (now - startedAt < TimeSpan.FromSeconds(30)
                    ? TimeSpan.FromMilliseconds(2500)
                    : TimeSpan.FromSeconds(5));
                TimeSpan remaining = deadline - now;
                if (delay > remaining)
                {
                    delay = remaining;
                }

                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct);
                }
            }
        }
    }

    /// <summary>
    /// [FinalizeAndDownloadCertificateAsync] 新しい RSA-2048 秘密鍵で CSR を生成してオーダーを完了し、証明書チェーン PEM をダウンロードします。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="order">対象の ACME オーダー。</param>
    /// <param name="domains">CSR の SAN に含めるドメイン一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <param name="pollTimeout">最大オーダー待機時間（省略時は 60 秒）。</param>
    /// <param name="pollInterval">ポーリング間隔（省略時は 2 秒）。</param>
    /// <param name="onPollAttempt">オーダー確認ごとの通知コールバック（任意）。</param>
    /// <returns>発行された証明書 PEM チェーンと PKCS#8 秘密鍵 PEM のタプル。</returns>
    public async Task<(string CertPem, string PrivateKeyPem)> FinalizeAndDownloadCertificateAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        AcmeOrderDescriptor order,
        IReadOnlyList<string> domains,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null,
        TimeSpan? pollTimeout = null,
        TimeSpan? pollInterval = null,
        Action<int, string?, string>? onPollAttempt = null)
    {
        diagnosticLog?.Invoke($"RSA-2048 CSR を生成し Finalize 要求を送信します (対象: {string.Join(", ", domains)})");
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        using var certKey = RSA.Create(2048);
        string cn = domains[0].Trim();
        var certReq = new CertificateRequest($"CN={cn}", certKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        foreach (string domain in domains)
        {
            string trimmed = domain.Trim();
            if (IPAddress.TryParse(trimmed, out IPAddress? ip))
            {
                san.AddIpAddress(ip);
            }
            else
            {
                san.AddDnsName(trimmed);
            }
        }

        certReq.CertificateExtensions.Add(san.Build());
        byte[] csrDer = certReq.CreateSigningRequest();
        string privateKeyPem = certKey.ExportPkcs8PrivateKeyPem();

        AcmeHttpResult finRes = await SendSignedAsync(
            directory,
            order.FinalizeUrl,
            new { csr = Base64UrlEncode(csrDer) },
            accountKey,
            account.AccountUrl,
            ct,
            diagnosticLog: diagnosticLog);

        if (!finRes.IsSuccess)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(finRes.Body);
            diagnosticLog?.Invoke($"Finalize 要求失敗: HTTP {(int)finRes.StatusCode} type={errType ?? "-"} detail={errDetail ?? ExtractAcmeError(finRes.Body)}");
            throw new AcmeProblemException(
                $"ACME 証明書 Finalize に失敗しました ({(int)finRes.StatusCode}): {ExtractAcmeError(finRes.Body)}",
                finRes.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(finRes.Body));
        }

        string? certificateUrl = null;
        TimeSpan effectiveTimeout = pollTimeout ?? TimeSpan.FromSeconds(60);
        TimeSpan effectiveInterval = pollInterval ?? TimeSpan.FromSeconds(2);
        DateTimeOffset deadline = DateTimeOffset.UtcNow.Add(effectiveTimeout);
        string currentOrderJson = finRes.Body;
        int orderAttempt = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            orderAttempt++;
            using (JsonDocument doc = JsonDocument.Parse(currentOrderJson))
            {
                JsonElement root = doc.RootElement;
                string status = root.TryGetProperty("status", out JsonElement st) ? st.GetString() ?? string.Empty : string.Empty;
                diagnosticLog?.Invoke($"Order 状態確認 #{orderAttempt}: status={status}");
                onPollAttempt?.Invoke(orderAttempt, domains.FirstOrDefault(), $"order:{status}");
                if (string.Equals(status, "valid", StringComparison.OrdinalIgnoreCase) &&
                    root.TryGetProperty("certificate", out JsonElement certEl) &&
                    certEl.GetString() is { } certUrl &&
                    !string.IsNullOrWhiteSpace(certUrl))
                {
                    certificateUrl = certUrl;
                    break;
                }

                if (string.Equals(status, "invalid", StringComparison.OrdinalIgnoreCase))
                {
                    (string? errType, string? errDetail) = ParseOrderError(root, currentOrderJson);
                    diagnosticLog?.Invoke($"ACME オーダーが無効化されました: type={errType ?? "-"}, detail={errDetail ?? "-"}");
                    throw new AcmeProblemException(
                        $"ACME 証明書発行オーダーが無効化されました: {errDetail ?? ExtractAcmeError(currentOrderJson)}",
                        HttpStatusCode.UnprocessableEntity,
                        errType,
                        errDetail ?? ExtractAcmeError(currentOrderJson),
                        acmeStatus: status);
                }
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                diagnosticLog?.Invoke($"Order 完了待機が {effectiveTimeout.TotalSeconds:0} 秒でタイムアウトしました。");
                throw new TimeoutException("ACME 証明書ダウンロード URL の発行待機がタイムアウトしました。");
            }

            await Task.Delay(effectiveInterval, ct);
            AcmeHttpResult pollRes = await SendSignedAsync(directory, order.OrderUrl, payload: null, accountKey, account.AccountUrl, ct, diagnosticLog: diagnosticLog);
            if (!pollRes.IsSuccess)
            {
                (string? errType, string? errDetail) = ParseAcmeProblem(pollRes.Body);
                diagnosticLog?.Invoke($"Order 状態確認失敗: HTTP {(int)pollRes.StatusCode} {errDetail ?? ExtractAcmeError(pollRes.Body)}");
                throw new AcmeProblemException(
                    $"ACME オーダー状態の確認に失敗しました ({(int)pollRes.StatusCode}): {ExtractAcmeError(pollRes.Body)}",
                    pollRes.StatusCode,
                    errType,
                    errDetail ?? ExtractAcmeError(pollRes.Body));
            }
            currentOrderJson = pollRes.Body;
        }

        diagnosticLog?.Invoke("発行済み証明書チェーンをダウンロードします。");
        AcmeHttpResult dlRes = await SendSignedAsync(
            directory,
            certificateUrl,
            payload: null,
            accountKey,
            account.AccountUrl,
            ct,
            acceptHeader: "application/pem-certificate-chain",
            diagnosticLog: diagnosticLog);

        if (!dlRes.IsSuccess || !dlRes.Body.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(dlRes.Body);
            diagnosticLog?.Invoke($"証明書ダウンロード失敗: HTTP {(int)dlRes.StatusCode}");
            throw new AcmeProblemException(
                $"発行済み証明書のダウンロードに失敗しました ({(int)dlRes.StatusCode}): {ExtractAcmeError(dlRes.Body)}",
                dlRes.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(dlRes.Body));
        }

        diagnosticLog?.Invoke("証明書チェーン PEM のダウンロードが完了しました。");
        return (dlRes.Body.Trim(), privateKeyPem);
    }

    /// <summary>
    /// [RevokeCertificateAsync] ACME サーバーの revokeCert エンドポイントへ失効理由コード付きで証明書失効を要求します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="certPem">失効対象の PEM 証明書文字列。</param>
    /// <param name="reasonCode">RFC 5280 CRLReason コード（0, 1, 4, 5）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    public async Task RevokeCertificateAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        string certPem,
        int reasonCode,
        CancellationToken ct = default,
        Action<string>? diagnosticLog = null)
    {
        diagnosticLog?.Invoke($"ACME revokeCert 要求を送信します (reason={reasonCode})");
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        using X509Certificate2 leaf = X509Certificate2.CreateFromPem(certPem.Trim());
        string certBase64Url = Base64UrlEncode(leaf.RawData);

        var payload = new
        {
            certificate = certBase64Url,
            reason = reasonCode,
        };

        AcmeHttpResult res = await SendSignedAsync(
            directory,
            directory.RevokeCert,
            payload,
            accountKey,
            string.IsNullOrWhiteSpace(account.AccountUrl) ? null : account.AccountUrl,
            ct,
            diagnosticLog: diagnosticLog);

        if (!res.IsSuccess)
        {
            (string? errType, string? errDetail) = ParseAcmeProblem(res.Body);
            diagnosticLog?.Invoke($"revokeCert 失敗: HTTP {(int)res.StatusCode} {errDetail ?? ExtractAcmeError(res.Body)}");
            throw new AcmeProblemException(
                $"ACME 証明書失効 (Revoke) に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}",
                res.StatusCode,
                errType,
                errDetail ?? ExtractAcmeError(res.Body));
        }

        diagnosticLog?.Invoke($"revokeCert 成功 (HTTP {(int)res.StatusCode})");
    }

    /// <summary>
    /// [IsValidBase64UrlNonce] 指定文字列が空文字・空白・標準 Base64 記号・パディング・カンマ等を含まない有効な Base64Url 形式の Nonce であるかを検証します。
    /// </summary>
    /// <param name="nonce">検証対象の Nonce 文字列。</param>
    /// <returns>有効な Base64Url エンコード済みバイト列としてデコード可能な場合は <see langword="true"/>。</returns>
    public static bool IsValidBase64UrlNonce(string? nonce)
    {
        if (string.IsNullOrEmpty(nonce) || nonce.Length % 4 == 1)
        {
            return false;
        }

        foreach (char ch in nonce)
        {
            bool isBase64UrlChar = (ch >= 'A' && ch <= 'Z')
                || (ch >= 'a' && ch <= 'z')
                || (ch >= '0' && ch <= '9')
                || ch == '-'
                || ch == '_';
            if (!isBase64UrlChar)
            {
                return false;
            }
        }

        string padded = nonce.Replace('-', '+').Replace('_', '/');
        int mod = padded.Length % 4;
        if (mod == 2) padded += "==";
        else if (mod == 3) padded += "=";

        byte[] buffer = new byte[(padded.Length * 3) / 4];
        return Convert.TryFromBase64String(padded, buffer, out int written) && written > 0;
    }

    /// <summary>
    /// [TryExtractValidReplayNonce] HTTP レスポンスの Replay-Nonce ヘッダーから単一かつ有効な Base64Url Nonce 値を抽出します。
    /// </summary>
    /// <param name="response">ACME サーバーからの HTTP レスポンスメッセージ。</param>
    /// <param name="nonce">抽出・検証に成功した Nonce 文字列。</param>
    /// <returns>単一かつ有効な Base64Url Nonce が抽出できた場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：複数ヘッダーのカンマ連結値や不正文字を含む値は拒否し、<see langword="false"/> を返します。
    /// </remarks>
    public static bool TryExtractValidReplayNonce(HttpResponseMessage response, out string nonce)
    {
        nonce = string.Empty;
        if (!response.Headers.TryGetValues("Replay-Nonce", out IEnumerable<string>? rawValues))
        {
            return false;
        }

        string[] values = rawValues.ToArray();
        if (values.Length != 1)
        {
            return false;
        }

        string candidate = values[0].Trim();
        if (!IsValidBase64UrlNonce(candidate))
        {
            return false;
        }

        nonce = candidate;
        return true;
    }

    /// <summary>
    /// [IsRetryableNonceError] サーバー応答が badNonce または Base64Url デコード不能な Replay-Nonce エラー（リトライ対象）かどうかを判定します。
    /// </summary>
    /// <param name="statusCode">HTTP ステータスコード。</param>
    /// <param name="responseBody">レスポンスボディ文字列。</param>
    /// <returns>Nonce 再取得・再署名リトライを行うべきエラーの場合は <see langword="true"/>。</returns>
    internal static bool IsRetryableNonceError(HttpStatusCode statusCode, string responseBody)
    {
        (string? errType, string? errDetail) = ParseAcmeProblem(responseBody);
        if ((!string.IsNullOrWhiteSpace(errType) &&
             errType.Contains("urn:ietf:params:acme:error:badNonce", StringComparison.OrdinalIgnoreCase)) ||
            responseBody.Contains("badNonce", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (statusCode == HttpStatusCode.BadRequest)
        {
            bool hasReplayNonceMention =
                (!string.IsNullOrWhiteSpace(errDetail) && errDetail.Contains("Replay Nonce", StringComparison.OrdinalIgnoreCase)) ||
                responseBody.Contains("Replay Nonce", StringComparison.OrdinalIgnoreCase);
            bool hasBase64UrlMention =
                (!string.IsNullOrWhiteSpace(errDetail) && errDetail.Contains("base64url", StringComparison.OrdinalIgnoreCase)) ||
                responseBody.Contains("base64url", StringComparison.OrdinalIgnoreCase);
            if (hasReplayNonceMention || hasBase64UrlMention)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [SendSignedAsync] RFC 8555 JWS 署名付き HTTP POST を送信し、Nonce エラー時はキャッシュ破棄・newNonce 再取得のうえ最大 3 回自動再試行します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="url">送信先エンドポイント URL。</param>
    /// <param name="payload">JWS ペイロード（POST-as-GET の場合は <see langword="null"/>）。</param>
    /// <param name="accountKey">署名に使用するアカウント ECDSA 秘密鍵。</param>
    /// <param name="kid">アカウント URL（newAccount 等 jwk 署名時は <see langword="null"/>）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="acceptHeader">Accept ヘッダー値。</param>
    /// <param name="diagnosticLog">ステップ単位の診断ログ出力コールバック（任意）。</param>
    /// <returns>HTTP 応答結果。</returns>
    private async Task<AcmeHttpResult> SendSignedAsync(
        AcmeDirectoryInfo directory,
        string url,
        object? payload,
        ECDsa accountKey,
        string? kid,
        CancellationToken ct,
        string acceptHeader = "application/json",
        Action<string>? diagnosticLog = null)
    {
        for (int attempt = 0; attempt <= MaxNonceRetryCount; attempt++)
        {
            string nonce = await ConsumeOrFetchNonceAsync(directory.NewNonce, diagnosticLog, ct);
            string jwsBody = BuildJwsJson(accountKey, url, nonce, kid, payload);
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(jwsBody, Encoding.UTF8),
            };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/jose+json");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(acceptHeader));

            using HttpResponseMessage resp = await _http.SendAsync(req, ct);
            await CaptureNonceAsync(resp, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            string? location = resp.Headers.Location?.ToString();

            if (!resp.IsSuccessStatusCode && IsRetryableNonceError(resp.StatusCode, body))
            {
                if (attempt < MaxNonceRetryCount)
                {
                    await ClearLatestNonceAsync(ct);
                    diagnosticLog?.Invoke(
                        $"Replay-Nonce エラー (HTTP {(int)resp.StatusCode}) を検出したため Nonce を破棄し newNonce から再取得してリトライします ({attempt + 1}/{MaxNonceRetryCount}): {ExtractAcmeError(body)}");
                    continue;
                }

                diagnosticLog?.Invoke(
                    $"Replay-Nonce エラーのリトライ上限 ({MaxNonceRetryCount} 回) に達しました: {ExtractAcmeError(body)}");
            }

            return new AcmeHttpResult(resp.IsSuccessStatusCode, resp.StatusCode, location, body);
        }

        throw new InvalidOperationException("ACME Replay-Nonce の再同期に失敗しました。");
    }

    /// <summary>
    /// [ConsumeOrFetchNonceAsync] 送信直前にキャッシュ済み Replay-Nonce の Base64Url 妥当性を検証して消費し、無効または未保持時は newNonce から新規取得します。
    /// </summary>
    /// <param name="newNonceUrl">ACME newNonce エンドポイント URL。</param>
    /// <param name="diagnosticLog">診断ログ出力コールバック（任意）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>検証済みの有効な Base64Url Nonce 文字列。</returns>
    private async Task<string> ConsumeOrFetchNonceAsync(
        string newNonceUrl,
        Action<string>? diagnosticLog,
        CancellationToken ct)
    {
        string? existing = null;
        await _nonceLock.WaitAsync(ct);
        try
        {
            existing = _latestNonce;
            _latestNonce = null;
        }
        finally
        {
            _nonceLock.Release();
        }

        if (IsValidBase64UrlNonce(existing))
        {
            return existing!;
        }

        if (existing is not null)
        {
            diagnosticLog?.Invoke("保持していた Replay-Nonce が不正な形式のため破棄し、newNonce から再取得します。");
        }

        return await RefreshNonceAsync(newNonceUrl, diagnosticLog, ct);
    }

    /// <summary>
    /// [RefreshNonceAsync] ACME newNonce エンドポイントへ HEAD リクエスト（失敗時は GET フォールバック）を送信し、有効な Base64Url 形式の最新 Nonce を取得します。
    /// </summary>
    /// <param name="newNonceUrl">ACME newNonce エンドポイント URL。</param>
    /// <param name="diagnosticLog">診断ログ出力コールバック（任意）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取得・検証された Nonce 文字列。</returns>
    private async Task<string> RefreshNonceAsync(
        string newNonceUrl,
        Action<string>? diagnosticLog,
        CancellationToken ct)
    {
        using (var headReq = new HttpRequestMessage(HttpMethod.Head, newNonceUrl))
        {
            using HttpResponseMessage headResp = await _http.SendAsync(headReq, ct);
            if (TryExtractValidReplayNonce(headResp, out string headNonce))
            {
                return headNonce;
            }
        }

        diagnosticLog?.Invoke("HEAD newNonce から有効な Replay-Nonce を取得できなかったため GET newNonce を試行します。");
        using var getReq = new HttpRequestMessage(HttpMethod.Get, newNonceUrl);
        using HttpResponseMessage getResp = await _http.SendAsync(getReq, ct);
        if (TryExtractValidReplayNonce(getResp, out string getNonce))
        {
            return getNonce;
        }

        throw new InvalidOperationException("ACME サーバーから有効な Base64Url 形式の Replay-Nonce ヘッダーを取得できませんでした。");
    }

    /// <summary>
    /// [CaptureNonceAsync] ACME HTTP レスポンスの Replay-Nonce ヘッダーを検証し、有効な場合のみキャッシュし、無効または欠如時はキャッシュを破棄します。
    /// </summary>
    /// <param name="resp">HTTP レスポンス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    private async Task CaptureNonceAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        string? next = TryExtractValidReplayNonce(resp, out string validNonce) ? validNonce : null;
        await _nonceLock.WaitAsync(ct);
        try
        {
            _latestNonce = next;
        }
        finally
        {
            _nonceLock.Release();
        }
    }

    /// <summary>
    /// [ClearLatestNonceAsync] キャッシュ済みの Replay-Nonce を明示的に破棄します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    private async Task ClearLatestNonceAsync(CancellationToken ct)
    {
        await _nonceLock.WaitAsync(ct);
        try
        {
            _latestNonce = null;
        }
        finally
        {
            _nonceLock.Release();
        }
    }

    /// <summary>
    /// [BuildJwsJson] RFC 7515 / RFC 8555 準拠の Flattened JSON Serialization JWS を生成します。
    /// </summary>
    private static string BuildJwsJson(ECDsa accountKey, string url, string nonce, string? kid, object? payload)
    {
        object protectedHeader = string.IsNullOrWhiteSpace(kid)
            ? new
            {
                alg = "ES256",
                jwk = BuildJwkDictionary(accountKey),
                nonce,
                url,
            }
            : new
            {
                alg = "ES256",
                kid,
                nonce,
                url,
            };

        string headerJson = JsonSerializer.Serialize(protectedHeader, JsonOpts);
        string protectedB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        string payloadB64 = payload is null
            ? string.Empty
            : Base64UrlEncode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts)));

        byte[] signingInput = Encoding.ASCII.GetBytes($"{protectedB64}.{payloadB64}");
        byte[] sig = accountKey.SignData(
            signingInput,
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        return JsonSerializer.Serialize(new
        {
            @protected = protectedB64,
            payload = payloadB64,
            signature = Base64UrlEncode(sig),
        });
    }

    /// <summary>
    /// [BuildExternalAccountBinding] ZeroSSL 等の EAB 登録に必要な HS256 署名 JWS オブジェクトを構築します。
    /// </summary>
    private static Dictionary<string, string> BuildExternalAccountBinding(
        ECDsa accountKey,
        string newAccountUrl,
        string eabKid,
        string eabHmacKeyBase64Url)
    {
        byte[] hmacKeyBytes = Base64UrlDecode(eabHmacKeyBase64Url);
        string protectedJson = JsonSerializer.Serialize(new
        {
            alg = "HS256",
            kid = eabKid,
            url = newAccountUrl,
        });
        string protectedB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(protectedJson));
        string payloadJson = BuildCanonicalJwkJson(accountKey);
        string payloadB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));

        byte[] signingInput = Encoding.ASCII.GetBytes($"{protectedB64}.{payloadB64}");
        byte[] mac = HMACSHA256.HashData(hmacKeyBytes, signingInput);

        return new Dictionary<string, string>
        {
            ["protected"] = protectedB64,
            ["payload"] = payloadB64,
            ["signature"] = Base64UrlEncode(mac),
        };
    }

    /// <summary>
    /// [BuildJwkDictionary] アカウント鍵から JWK 辞書オブジェクトを構築します。
    /// </summary>
    private static Dictionary<string, string> BuildJwkDictionary(ECDsa key)
    {
        ECParameters p = key.ExportParameters(includePrivateParameters: false);
        return new Dictionary<string, string>
        {
            ["crv"] = "P-256",
            ["kty"] = "EC",
            ["x"] = Base64UrlEncode(PadCoordinate(p.Q.X!, 32)),
            ["y"] = Base64UrlEncode(PadCoordinate(p.Q.Y!, 32)),
        };
    }

    /// <summary>
    /// [BuildCanonicalJwkJson] RFC 7638 サムプリント計算用にキーを辞書順で並べた JWK JSON 文字列を生成します。
    /// </summary>
    private static string BuildCanonicalJwkJson(ECDsa key)
    {
        Dictionary<string, string> d = BuildJwkDictionary(key);
        return $"{{\"crv\":\"{d["crv"]}\",\"kty\":\"{d["kty"]}\",\"x\":\"{d["x"]}\",\"y\":\"{d["y"]}\"}}";
    }

    /// <summary>
    /// [ImportAccountKey] PEM 文字列から P-256 ECDSA キーインスタンスを読み込みます。
    /// </summary>
    private static ECDsa ImportAccountKey(string pem)
    {
        var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(pem);
        return ecdsa;
    }

    /// <summary>
    /// [PadCoordinate] 楕円曲線座標バイト配列を固定長（32 バイト）へゼロパディングします。
    /// </summary>
    private static byte[] PadCoordinate(byte[] raw, int length)
    {
        if (raw.Length == length)
        {
            return raw;
        }

        byte[] buf = new byte[length];
        if (raw.Length < length)
        {
            Buffer.BlockCopy(raw, 0, buf, length - raw.Length, raw.Length);
        }
        else
        {
            Buffer.BlockCopy(raw, raw.Length - length, buf, 0, length);
        }
        return buf;
    }

    /// <summary>
    /// [Base64UrlEncode] バイト配列をパディングなし Base64Url 文字列へエンコードします。
    /// </summary>
    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// [Base64UrlDecode] Base64Url（または通常 Base64）文字列をバイト配列へデコードします。
    /// </summary>
    private static byte[] Base64UrlDecode(string input)
    {
        string s = input.Trim().Replace('-', '+').Replace('_', '/');
        int mod = s.Length % 4;
        if (mod == 2) s += "==";
        else if (mod == 3) s += "=";
        return Convert.FromBase64String(s);
    }

    /// <summary>
    /// [ParseAcmeProblem] RFC 8555 Problem Details JSON から type と detail を抽出します。
    /// </summary>
    private static (string? Type, string? Detail) ParseAcmeProblem(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (null, null);
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            string? type = root.TryGetProperty("type", out JsonElement t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            string? detail = root.TryGetProperty("detail", out JsonElement d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            return (type, detail);
        }
        catch
        {
            return (null, null);
        }
    }

    /// <summary>
    /// [ParseOrderError] Order JSON の error オブジェクトから type と detail を抽出します。
    /// </summary>
    private static (string? Type, string? Detail) ParseOrderError(JsonElement orderRoot, string rawBody)
    {
        if (orderRoot.TryGetProperty("error", out JsonElement errEl) && errEl.ValueKind == JsonValueKind.Object)
        {
            string? type = errEl.TryGetProperty("type", out JsonElement t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            string? detail = errEl.TryGetProperty("detail", out JsonElement d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            return (type, detail);
        }

        return ParseAcmeProblem(rawBody);
    }

    /// <summary>
    /// [ExtractAuthorizationDomain] Authorization JSON から表示用ドメイン名を抽出します。
    /// </summary>
    private static string? ExtractAuthorizationDomain(JsonElement authzRoot)
    {
        if (authzRoot.TryGetProperty("identifier", out JsonElement idEl) &&
            idEl.TryGetProperty("value", out JsonElement valEl) &&
            valEl.GetString() is { } val &&
            !string.IsNullOrWhiteSpace(val))
        {
            bool isWildcard = authzRoot.TryGetProperty("wildcard", out JsonElement wc) && wc.ValueKind == JsonValueKind.True;
            return isWildcard ? $"*.{val}" : val;
        }

        return null;
    }

    /// <summary>
    /// [ExtractAcmeError] ACME Problem Details JSON から詳細エラー文言を抽出します。
    /// </summary>
    private static string ExtractAcmeError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return "空の応答";
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            string? detail = root.TryGetProperty("detail", out JsonElement d) ? d.GetString() : null;
            string? type = root.TryGetProperty("type", out JsonElement t) ? t.GetString() : null;
            return !string.IsNullOrWhiteSpace(detail)
                ? (string.IsNullOrWhiteSpace(type) ? detail : $"{detail} ({type})")
                : body;
        }
        catch
        {
            return body.Length > 300 ? body[..300] : body;
        }
    }

    /// <summary>
    /// [ExtractAuthorizationFailureInfo] invalid 状態となった Authorization からチャレンジ失敗のエラー種別と詳細理由を抽出します。
    /// </summary>
    private static (string? ErrorType, string Detail) ExtractAuthorizationFailureInfo(JsonElement authzRoot)
    {
        if (authzRoot.TryGetProperty("challenges", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement ch in arr.EnumerateArray())
            {
                if (ch.TryGetProperty("error", out JsonElement err) && err.ValueKind == JsonValueKind.Object)
                {
                    string? errType = err.TryGetProperty("type", out JsonElement t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
                    string? errDetail = err.TryGetProperty("detail", out JsonElement detailEl) && detailEl.ValueKind == JsonValueKind.String ? detailEl.GetString() : null;

                    if (err.TryGetProperty("subproblems", out JsonElement subs) && subs.ValueKind == JsonValueKind.Array)
                    {
                        var subDetails = new List<string>();
                        foreach (JsonElement sub in subs.EnumerateArray())
                        {
                            string? sd = sub.TryGetProperty("detail", out JsonElement sde) && sde.ValueKind == JsonValueKind.String ? sde.GetString() : null;
                            string? st = sub.TryGetProperty("type", out JsonElement ste) && ste.ValueKind == JsonValueKind.String ? ste.GetString() : null;
                            if (string.IsNullOrWhiteSpace(errType) && !string.IsNullOrWhiteSpace(st))
                            {
                                errType = st;
                            }
                            if (!string.IsNullOrWhiteSpace(sd))
                            {
                                subDetails.Add(sd);
                            }
                        }

                        if (string.IsNullOrWhiteSpace(errDetail) && subDetails.Count > 0)
                        {
                            errDetail = string.Join(" / ", subDetails);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(errDetail))
                    {
                        return (errType, errDetail);
                    }
                }
            }
        }

        return (null, "CA によるチャレンジ検証に失敗しました。DNS/ファイアウォール設定をご確認ください。");
    }

    private sealed record AcmeHttpResult(bool IsSuccess, HttpStatusCode StatusCode, string? Location, string Body);
}

