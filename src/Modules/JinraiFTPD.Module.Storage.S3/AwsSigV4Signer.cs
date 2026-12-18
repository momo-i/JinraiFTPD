// ============================================================================
// ファイル名 : AwsSigV4Signer.cs
// 機能概要   : AWS Signature Version 4 (AWS4-HMAC-SHA256) の URI エンコード・ペイロード SHA-256 計算・署名生成を行う純粋 .NET 10 署名器
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace JinraiFTPD.Module.Storage.S3;

/// <summary>
/// [SigV4SignatureResult] AWS Signature Version 4 署名計算の中間表現および最終 Authorization ヘッダ値を保持するレコードです。
/// </summary>
/// <param name="CanonicalRequest">署名対象の正規化リクエスト文字列。</param>
/// <param name="StringToSign">HMAC 署名の入力となる String-to-Sign。</param>
/// <param name="CredentialScope">スコープ文字列（例：<c>20261218/us-east-1/s3/aws4_request</c>）。</param>
/// <param name="SignedHeaders">セミコロン区切りの署名対象ヘッダ一覧。</param>
/// <param name="AmzDate">ISO-8601 基本形式の UTC 日時文字列（例：<c>20261218T000000Z</c>）。</param>
/// <param name="PayloadHash">ペイロードの小文字 16 進 SHA-256 ダイジェスト。</param>
/// <param name="Signature">最終の小文字 16 進 HMAC-SHA256 署名値。</param>
/// <param name="AuthorizationHeader"><c>Authorization</c> ヘッダへ設定する完全な値。</param>
public sealed record SigV4SignatureResult(
    string CanonicalRequest,
    string StringToSign,
    string CredentialScope,
    string SignedHeaders,
    string AmzDate,
    string PayloadHash,
    string Signature,
    string AuthorizationHeader);

/// <summary>
/// [AwsSigV4Signer] 外部 SDK に依存せず AWS Signature Version 4 (<c>AWS4-HMAC-SHA256</c>) 署名を生成する静的ヘルパークラスです。
/// </summary>
public static class AwsSigV4Signer
{
    /// <summary>AWS SigV4 アルゴリズム識別子。</summary>
    public const string Algorithm = "AWS4-HMAC-SHA256";

    /// <summary>S3 サービス識別子。</summary>
    public const string Service = "s3";

    /// <summary>署名スコープ終端文字列。</summary>
    public const string TerminationString = "aws4_request";

    /// <summary>空ペイロード時の小文字 SHA-256 ハッシュ値。</summary>
    public const string EmptyPayloadHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private static readonly char[] HexLower = "0123456789abcdef".ToCharArray();
    private static readonly char[] HexUpper = "0123456789ABCDEF".ToCharArray();

    /// <summary>
    /// [UriEncode] RFC 3986 に準拠して UTF-8 バイト列をパーセントエンコードします（16 進表記は大文字）。
    /// </summary>
    /// <param name="value">エンコード対象文字列。</param>
    /// <param name="encodeSlash">スラッシュ <c>/</c> も <c>%2F</c> へエンコードする場合は <see langword="true"/>。</param>
    /// <returns>RFC 3986 エンコード済み文字列。</returns>
    public static string UriEncode(string? value, bool encodeSlash = true)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        var sb = new StringBuilder(utf8.Length * 2);
        foreach (byte b in utf8)
        {
            bool isUnreserved =
                (b is >= (byte)'A' and <= (byte)'Z') ||
                (b is >= (byte)'a' and <= (byte)'z') ||
                (b is >= (byte)'0' and <= (byte)'9') ||
                b is (byte)'-' or (byte)'_' or (byte)'.' or (byte)'~';

            if (isUnreserved || (!encodeSlash && b == (byte)'/'))
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%');
                sb.Append(HexUpper[b >> 4]);
                sb.Append(HexUpper[b & 0x0F]);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// [BuildCanonicalUri] 未エンコードの URI パス（<c>/</c> 区切り維持）を正規化・エンコードします。
    /// </summary>
    /// <param name="unencodedPath">未エンコードのパス。</param>
    /// <returns>必ず <c>/</c> から始まる正規化 URI。</returns>
    public static string BuildCanonicalUri(string? unencodedPath)
    {
        if (string.IsNullOrEmpty(unencodedPath))
        {
            return "/";
        }

        string withLeadingSlash = unencodedPath.StartsWith('/') ? unencodedPath : "/" + unencodedPath;
        return UriEncode(withLeadingSlash, encodeSlash: false);
    }

    /// <summary>
    /// [BuildCanonicalQueryString] クエリパラメータ群を RFC 3986 エンコード後、パラメータ名・値で昇順ソートして結合します。
    /// </summary>
    /// <param name="queryParameters">未エンコードのクエリキー・値ペア一覧。</param>
    /// <returns>正規化クエリ文字列（空の場合は空文字列）。</returns>
    public static string BuildCanonicalQueryString(IEnumerable<KeyValuePair<string, string>>? queryParameters)
    {
        if (queryParameters is null)
        {
            return string.Empty;
        }

        var encodedPairs = new List<(string Key, string Value)>();
        foreach (KeyValuePair<string, string> kv in queryParameters)
        {
            string encKey = UriEncode(kv.Key, encodeSlash: true);
            string encVal = UriEncode(kv.Value ?? string.Empty, encodeSlash: true);
            encodedPairs.Add((encKey, encVal));
        }

        if (encodedPairs.Count == 0)
        {
            return string.Empty;
        }

        encodedPairs.Sort((a, b) =>
        {
            int cmp = StringComparer.Ordinal.Compare(a.Key, b.Key);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Value, b.Value);
        });

        var sb = new StringBuilder();
        for (int i = 0; i < encodedPairs.Count; i++)
        {
            if (i > 0)
            {
                sb.Append('&');
            }

            sb.Append(encodedPairs[i].Key);
            sb.Append('=');
            sb.Append(encodedPairs[i].Value);
        }

        return sb.ToString();
    }

    /// <summary>
    /// [ComputeSha256Hex] バイトスパンの SHA-256 ダイジェストを小文字 16 進文字列として計算します。
    /// </summary>
    public static string ComputeSha256Hex(ReadOnlySpan<byte> data)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(data, digest);
        return ToLowerHex(digest);
    }

    /// <summary>
    /// [ComputeSha256HexAsync] 任意サイズのストリーム（ローカルファイル等）をメモリ全展開せずストリーミングで SHA-256 計算します。
    /// </summary>
    /// <param name="stream">読み取り可能な入力ストリーム。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>小文字 16 進 SHA-256 ハッシュ文字列。</returns>
    public static async Task<string> ComputeSha256HexAsync(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(131_072);
        try
        {
            while (true)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                hasher.AppendData(buffer, 0, read);
            }

            Span<byte> digest = stackalloc byte[32];
            hasher.GetHashAndReset(digest);
            return ToLowerHex(digest);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// [Sign] エンコード済み正規化 URI・正規化クエリ文字列・ヘッダ・日時を指定して AWS SigV4 署名を決定的に生成します。
    /// </summary>
    /// <param name="httpMethod">HTTP メソッド（例：<c>GET</c>, <c>PUT</c>）。</param>
    /// <param name="canonicalUri">エンコード済み正規化 URI（例：<c>/bucket/key</c>）。</param>
    /// <param name="canonicalQueryString"><see cref="BuildCanonicalQueryString"/> で生成済みのクエリ文字列。</param>
    /// <param name="headers"><c>host</c>, <c>x-amz-content-sha256</c>, <c>x-amz-date</c> 等を含むヘッダ辞書。</param>
    /// <param name="payloadHashHex">小文字 16 進 SHA-256 ペイロードハッシュ（空ボディ時は <see cref="EmptyPayloadHash"/>）。</param>
    /// <param name="accessKeyId">アクセスキー ID。</param>
    /// <param name="secretAccessKey">シークレットアクセスキー。</param>
    /// <param name="region">リージョン名（例：<c>us-east-1</c>）。</param>
    /// <param name="timestampUtc">署名基準 UTC 時刻。</param>
    /// <returns>署名計算詳細と <c>Authorization</c> ヘッダ文字列。</returns>
    public static SigV4SignatureResult Sign(
        string httpMethod,
        string canonicalUri,
        string canonicalQueryString,
        IReadOnlyDictionary<string, string> headers,
        string payloadHashHex,
        string accessKeyId,
        string secretAccessKey,
        string region,
        DateTimeOffset timestampUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(httpMethod);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessKeyId);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretAccessKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(region);
        ArgumentNullException.ThrowIfNull(headers);

        DateTimeOffset utc = timestampUtc.ToUniversalTime();
        string dateStamp = utc.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string amzDate = utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string credentialScope = $"{dateStamp}/{region}/{Service}/{TerminationString}";

        var normalizedHeaders = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kv in headers)
        {
            string lowerName = kv.Key.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(lowerName))
            {
                continue;
            }

            normalizedHeaders[lowerName] = NormalizeHeaderValue(kv.Value);
        }

        var canonicalHeadersSb = new StringBuilder();
        var signedHeadersList = new List<string>(normalizedHeaders.Count);
        foreach (KeyValuePair<string, string> kv in normalizedHeaders)
        {
            canonicalHeadersSb.Append(kv.Key);
            canonicalHeadersSb.Append(':');
            canonicalHeadersSb.Append(kv.Value);
            canonicalHeadersSb.Append('\n');
            signedHeadersList.Add(kv.Key);
        }

        string signedHeaders = string.Join(';', signedHeadersList);
        string effectiveCanonicalUri = string.IsNullOrEmpty(canonicalUri) ? "/" : canonicalUri;
        string effectivePayloadHash = string.IsNullOrWhiteSpace(payloadHashHex) ? EmptyPayloadHash : payloadHashHex.Trim().ToLowerInvariant();

        string canonicalRequest = string.Concat(
            httpMethod.ToUpperInvariant(), "\n",
            effectiveCanonicalUri, "\n",
            canonicalQueryString ?? string.Empty, "\n",
            canonicalHeadersSb.ToString(), "\n",
            signedHeaders, "\n",
            effectivePayloadHash);

        string canonicalRequestHash = ComputeSha256Hex(Encoding.UTF8.GetBytes(canonicalRequest));
        string stringToSign = string.Concat(
            Algorithm, "\n",
            amzDate, "\n",
            credentialScope, "\n",
            canonicalRequestHash);

        byte[] kSecret = Encoding.UTF8.GetBytes("AWS4" + secretAccessKey);
        byte[] kDate = HmacSha256(kSecret, dateStamp);
        byte[] kRegion = HmacSha256(kDate, region);
        byte[] kService = HmacSha256(kRegion, Service);
        byte[] kSigning = HmacSha256(kService, TerminationString);
        byte[] signatureBytes = HmacSha256(kSigning, stringToSign);
        string signatureHex = ToLowerHex(signatureBytes);

        string authHeader =
            $"{Algorithm} Credential={accessKeyId}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signatureHex}";

        return new SigV4SignatureResult(
            CanonicalRequest: canonicalRequest,
            StringToSign: stringToSign,
            CredentialScope: credentialScope,
            SignedHeaders: signedHeaders,
            AmzDate: amzDate,
            PayloadHash: effectivePayloadHash,
            Signature: signatureHex,
            AuthorizationHeader: authHeader);
    }

    /// <summary>
    /// [SignHttpRequest] <see cref="HttpRequestMessage"/> に <c>Host</c>・<c>x-amz-date</c>・<c>x-amz-content-sha256</c>・<c>Authorization</c> ヘッダを付与します。
    /// </summary>
    public static SigV4SignatureResult? SignHttpRequest(
        HttpRequestMessage request,
        string canonicalUri,
        string canonicalQueryString,
        string payloadHashHex,
        string accessKeyId,
        string secretAccessKey,
        string region,
        DateTimeOffset timestampUtc,
        IReadOnlyDictionary<string, string>? extraAmzHeaders = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RequestUri is null)
        {
            throw new InvalidOperationException("RequestUri must be set before signing.");
        }

        string hostHeader = request.RequestUri.IsDefaultPort
            ? request.RequestUri.Host
            : $"{request.RequestUri.Host}:{request.RequestUri.Port}";
        request.Headers.Host = hostHeader;

        if (string.IsNullOrEmpty(accessKeyId) || string.IsNullOrEmpty(secretAccessKey))
        {
            return null;
        }

        DateTimeOffset utc = timestampUtc.ToUniversalTime();
        string amzDate = utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string effectivePayloadHash = string.IsNullOrWhiteSpace(payloadHashHex)
            ? EmptyPayloadHash
            : payloadHashHex.Trim().ToLowerInvariant();

        request.Headers.Remove("x-amz-date");
        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);

        request.Headers.Remove("x-amz-content-sha256");
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", effectivePayloadHash);

        var signHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["host"] = hostHeader,
            ["x-amz-date"] = amzDate,
            ["x-amz-content-sha256"] = effectivePayloadHash,
        };

        if (extraAmzHeaders is not null)
        {
            foreach (KeyValuePair<string, string> kv in extraAmzHeaders)
            {
                request.Headers.Remove(kv.Key);
                request.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                signHeaders[kv.Key] = kv.Value;
            }
        }

        SigV4SignatureResult signed = Sign(
            request.Method.Method,
            canonicalUri,
            canonicalQueryString,
            signHeaders,
            effectivePayloadHash,
            accessKeyId,
            secretAccessKey,
            region,
            utc);

        request.Headers.Remove("Authorization");
        request.Headers.TryAddWithoutValidation("Authorization", signed.AuthorizationHeader);
        return signed;
    }

    private static string NormalizeHeaderValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        string trimmed = value.Trim();
        var sb = new StringBuilder(trimmed.Length);
        bool prevWhitespace = false;
        foreach (char c in trimmed)
        {
            if (c is ' ' or '\t')
            {
                if (!prevWhitespace)
                {
                    sb.Append(' ');
                    prevWhitespace = true;
                }
            }
            else
            {
                sb.Append(c);
                prevWhitespace = false;
            }
        }

        return sb.ToString();
    }

    private static byte[] HmacSha256(byte[] key, string data) =>
        HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(data));

    private static string ToLowerHex(ReadOnlySpan<byte> bytes)
    {
        char[] chars = new char[bytes.Length * 2];
        for (int i = 0; i < bytes.Length; i++)
        {
            chars[i * 2] = HexLower[bytes[i] >> 4];
            chars[i * 2 + 1] = HexLower[bytes[i] & 0x0F];
        }

        return new string(chars);
    }
}

