// ============================================================================
// ファイル名 : AcmeV2Client.cs
// 機能概要   : RFC 8555 準拠 ACME v2 クライアント（ES256 JWS・EAB・CSR 生成・チャレンジ・失効対応）
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VirtualFTP.Management.Api.Services;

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
/// [AcmeV2Client] Let's Encrypt / ZeroSSL / カスタム CA と RFC 8555 プロトコルで通信するクライアント実装です。
/// </summary>
public sealed class AcmeV2Client
{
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
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("JinraiFTPD-ACME/0.1.0");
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
    /// <returns><see cref="AcmeDirectoryInfo"/>。</returns>
    public async Task<AcmeDirectoryInfo> GetDirectoryAsync(string directoryUrl, CancellationToken ct = default)
    {
        using HttpResponseMessage resp = await _http.GetAsync(directoryUrl, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"ACME Directory の取得に失敗しました ({(int)resp.StatusCode}): {ExtractAcmeError(body)}");
        }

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
    /// <returns>登録・確定済み <see cref="AcmeAccountState"/>。</returns>
    public async Task<AcmeAccountState> EnsureAccountAsync(
        AcmeDirectoryInfo directory,
        string email,
        string? existingKeyPem = null,
        string? eabKid = null,
        string? eabHmacKey = null,
        CancellationToken ct = default)
    {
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
            ct);

        if (!res.IsSuccess)
        {
            throw new InvalidOperationException($"ACME アカウント登録に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}");
        }

        string accountUrl = res.Location ?? throw new InvalidOperationException("ACME サーバーがアカウント Location URL を返却しませんでした。");
        return new AcmeAccountState(keyPem, accountUrl, thumbprint);
    }

    /// <summary>
    /// [CreateOrderAsync] 指定ドメイン群に対する新規証明書オーダーを発行します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="domains">取得対象ドメイン一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns><see cref="AcmeOrderDescriptor"/>。</returns>
    public async Task<AcmeOrderDescriptor> CreateOrderAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        IReadOnlyList<string> domains,
        CancellationToken ct = default)
    {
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
            ct);

        if (!res.IsSuccess)
        {
            throw new InvalidOperationException($"ACME オーダー作成に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}");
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

        return new AcmeOrderDescriptor(orderUrl, status, finalizeUrl, authzUrls);
    }

    /// <summary>
    /// [GetAuthorizationChallengesAsync] 指定された Authorization URL から検証可能なチャレンジ一覧を取得します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="authzUrl">Authorization URL。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>(Domain, AuthzStatus, Challenges) タプル。</returns>
    public async Task<(string Domain, string Status, IReadOnlyList<AcmeChallengeDescriptor> Challenges)> GetAuthorizationChallengesAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        string authzUrl,
        CancellationToken ct = default)
    {
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        AcmeHttpResult res = await SendSignedAsync(directory, authzUrl, payload: null, accountKey, account.AccountUrl, ct);
        if (!res.IsSuccess)
        {
            throw new InvalidOperationException($"ACME Authorization 取得に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}");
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

        return (displayDomain, authzStatus, list);
    }

    /// <summary>
    /// [TriggerChallengeAsync] ACME サーバーへ対象チャレンジの検証開始を通知します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="challengeUrl">対象チャレンジ URL。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task TriggerChallengeAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        string challengeUrl,
        CancellationToken ct = default)
    {
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        AcmeHttpResult res = await SendSignedAsync(directory, challengeUrl, new { }, accountKey, account.AccountUrl, ct);
        if (!res.IsSuccess)
        {
            throw new InvalidOperationException($"ACME チャレンジ開始要求に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}");
        }
    }

    /// <summary>
    /// [WaitForAuthorizationsValidAsync] すべての Authorization が <c>valid</c> になるまでポーリング待機します。
    /// </summary>
    /// <param name="directory">ACME ディレクトリ情報。</param>
    /// <param name="account">アカウント状態。</param>
    /// <param name="authzUrls">待機対象の Authorization URL 一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task WaitForAuthorizationsValidAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        IReadOnlyList<string> authzUrls,
        CancellationToken ct = default)
    {
        using ECDsa accountKey = ImportAccountKey(account.AccountKeyPem);
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(90);

        foreach (string authzUrl in authzUrls)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                AcmeHttpResult res = await SendSignedAsync(directory, authzUrl, payload: null, accountKey, account.AccountUrl, ct);
                if (!res.IsSuccess)
                {
                    throw new InvalidOperationException($"ACME 検証状態のポーリングに失敗しました: {ExtractAcmeError(res.Body)}");
                }

                using JsonDocument doc = JsonDocument.Parse(res.Body);
                JsonElement root = doc.RootElement;
                string status = root.TryGetProperty("status", out JsonElement st) ? st.GetString() ?? string.Empty : string.Empty;
                if (string.Equals(status, "valid", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (string.Equals(status, "invalid", StringComparison.OrdinalIgnoreCase))
                {
                    string reason = ExtractAuthorizationFailureDetail(root);
                    throw new InvalidOperationException($"ACME ドメイン所有権の検証に失敗しました: {reason}");
                }

                if (DateTimeOffset.UtcNow >= deadline)
                {
                    throw new TimeoutException("ACME ドメイン所有権の検証待機がタイムアウトしました。");
                }

                await Task.Delay(TimeSpan.FromSeconds(2), ct);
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
    /// <returns>発行された証明書 PEM チェーンと PKCS#8 秘密鍵 PEM のタプル。</returns>
    public async Task<(string CertPem, string PrivateKeyPem)> FinalizeAndDownloadCertificateAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        AcmeOrderDescriptor order,
        IReadOnlyList<string> domains,
        CancellationToken ct = default)
    {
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
            ct);

        if (!finRes.IsSuccess)
        {
            throw new InvalidOperationException($"ACME 証明書 Finalize に失敗しました ({(int)finRes.StatusCode}): {ExtractAcmeError(finRes.Body)}");
        }

        string? certificateUrl = null;
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(90);
        string currentOrderJson = finRes.Body;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            using (JsonDocument doc = JsonDocument.Parse(currentOrderJson))
            {
                JsonElement root = doc.RootElement;
                string status = root.TryGetProperty("status", out JsonElement st) ? st.GetString() ?? string.Empty : string.Empty;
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
                    throw new InvalidOperationException($"ACME 証明書発行オーダーが無効化されました: {ExtractAcmeError(currentOrderJson)}");
                }
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("ACME 証明書ダウンロード URL の発行待機がタイムアウトしました。");
            }

            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            AcmeHttpResult pollRes = await SendSignedAsync(directory, order.OrderUrl, payload: null, accountKey, account.AccountUrl, ct);
            if (!pollRes.IsSuccess)
            {
                throw new InvalidOperationException($"ACME オーダー状態の確認に失敗しました: {ExtractAcmeError(pollRes.Body)}");
            }
            currentOrderJson = pollRes.Body;
        }

        AcmeHttpResult dlRes = await SendSignedAsync(
            directory,
            certificateUrl,
            payload: null,
            accountKey,
            account.AccountUrl,
            ct,
            acceptHeader: "application/pem-certificate-chain");

        if (!dlRes.IsSuccess || !dlRes.Body.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"発行済み証明書のダウンロードに失敗しました ({(int)dlRes.StatusCode}): {ExtractAcmeError(dlRes.Body)}");
        }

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
    public async Task RevokeCertificateAsync(
        AcmeDirectoryInfo directory,
        AcmeAccountState account,
        string certPem,
        int reasonCode,
        CancellationToken ct = default)
    {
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
            ct);

        if (!res.IsSuccess)
        {
            throw new InvalidOperationException($"ACME 証明書失効 (Revoke) に失敗しました ({(int)res.StatusCode}): {ExtractAcmeError(res.Body)}");
        }
    }

    /// <summary>
    /// [SendSignedAsync] RFC 8555 JWS 署名付き HTTP POST を送信し、badNonce 応答時は 1 回自動再試行します。
    /// </summary>
    private async Task<AcmeHttpResult> SendSignedAsync(
        AcmeDirectoryInfo directory,
        string url,
        object? payload,
        ECDsa accountKey,
        string? kid,
        CancellationToken ct,
        string acceptHeader = "application/json")
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            string nonce = await ConsumeOrFetchNonceAsync(directory.NewNonce, ct);
            string jwsBody = BuildJwsJson(accountKey, url, nonce, kid, payload);
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(jwsBody, Encoding.UTF8),
            };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/jose+json");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(acceptHeader));

            using HttpResponseMessage resp = await _http.SendAsync(req, ct);
            CaptureNonce(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            string? location = resp.Headers.Location?.ToString();

            if (!resp.IsSuccessStatusCode &&
                attempt == 0 &&
                body.Contains("badNonce", StringComparison.OrdinalIgnoreCase))
            {
                await RefreshNonceAsync(directory.NewNonce, ct);
                continue;
            }

            return new AcmeHttpResult(resp.IsSuccessStatusCode, resp.StatusCode, location, body);
        }

        throw new InvalidOperationException("ACME Replay-Nonce の再同期に失敗しました。");
    }

    /// <summary>
    /// [ConsumeOrFetchNonceAsync] 保持中の Replay-Nonce を取得・消費し、未保持時はサーバーから新規取得します。
    /// </summary>
    private async Task<string> ConsumeOrFetchNonceAsync(string newNonceUrl, CancellationToken ct)
    {
        await _nonceLock.WaitAsync(ct);
        try
        {
            if (!string.IsNullOrWhiteSpace(_latestNonce))
            {
                string existing = _latestNonce;
                _latestNonce = null;
                return existing;
            }
        }
        finally
        {
            _nonceLock.Release();
        }

        return await RefreshNonceAsync(newNonceUrl, ct);
    }

    /// <summary>
    /// [RefreshNonceAsync] ACME newNonce エンドポイントへ HEAD リクエストを送信して最新 Nonce を取得します。
    /// </summary>
    private async Task<string> RefreshNonceAsync(string newNonceUrl, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Head, newNonceUrl);
        using HttpResponseMessage resp = await _http.SendAsync(req, ct);
        if (resp.Headers.TryGetValues("Replay-Nonce", out IEnumerable<string>? values))
        {
            string? nonce = values.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(nonce))
            {
                return nonce.Trim();
            }
        }

        throw new InvalidOperationException("ACME サーバーから Replay-Nonce ヘッダーを取得できませんでした。");
    }

    /// <summary>
    /// [CaptureNonce] ACME HTTP レスポンスに含まれる Replay-Nonce ヘッダーをキャッシュします。
    /// </summary>
    private void CaptureNonce(HttpResponseMessage resp)
    {
        if (resp.Headers.TryGetValues("Replay-Nonce", out IEnumerable<string>? values))
        {
            string? next = values.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(next) && _nonceLock.Wait(0))
            {
                try
                {
                    _latestNonce = next.Trim();
                }
                finally
                {
                    _nonceLock.Release();
                }
            }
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
    /// [ExtractAuthorizationFailureDetail] invalid 状態となった Authorization からチャレンジ失敗理由を抽出します。
    /// </summary>
    private static string ExtractAuthorizationFailureDetail(JsonElement authzRoot)
    {
        if (authzRoot.TryGetProperty("challenges", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement ch in arr.EnumerateArray())
            {
                if (ch.TryGetProperty("error", out JsonElement err) &&
                    err.TryGetProperty("detail", out JsonElement detailEl) &&
                    detailEl.GetString() is { } msg &&
                    !string.IsNullOrWhiteSpace(msg))
                {
                    return msg;
                }
            }
        }

        return "CA によるチャレンジ検証に失敗しました。DNS/ファイアウォール設定をご確認ください。";
    }

    private sealed record AcmeHttpResult(bool IsSuccess, HttpStatusCode StatusCode, string? Location, string Body);
}

