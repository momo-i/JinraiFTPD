// ============================================================================
// ファイル名 : ClusterCryptoHelper.cs
// 機能概要   : クラスタノード間通信向けの HKDF 鍵導出・AES-256-GCM 暗号化エンベロープ・HMAC-SHA256 署名・証明書ピン正規化
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [ClusterEnvelopeCipher] AES-256-GCM で暗号化されたエンベロープのバイナリ要素を保持します。
/// </summary>
/// <param name="EncryptedPayload">Base64 文字列化された暗号文。</param>
/// <param name="Nonce">Base64 文字列化された 12 バイト Nonce。</param>
/// <param name="Tag">Base64 文字列化された 16 バイト認証タグ。</param>
public sealed record ClusterEnvelopeCipher(
    string EncryptedPayload,
    string Nonce,
    string Tag);

/// <summary>
/// [ClusterCryptoHelper] 外部パッケージ非依存でクラスタノード間の相互認証・暗号化エンベロープ・入力検証を提供します。
/// </summary>
public static class ClusterCryptoHelper
{
    public const string NodeIdHeaderName = "X-Jinrai-Node-Id";
    public const string TimestampHeaderName = "X-Jinrai-Timestamp";
    public const string NonceHeaderName = "X-Jinrai-Nonce";
    public const string SignatureHeaderName = "X-Jinrai-Signature";

    public const int SharedSecretByteLength = 32;
    public const int SecretPrefixLength = 8;
    public const int NonceByteLength = 12;
    public const int TagByteLength = 16;
    public const int RequestNonceByteLength = 16;
    public const long TimestampToleranceSeconds = 300;

    private static readonly byte[] HmacKeyInfo = "jinraiftpd-cluster-hmac-v1"u8.ToArray();
    private static readonly byte[] AeadKeyInfo = "jinraiftpd-cluster-aead-v1"u8.ToArray();

    /// <summary>
    /// [GenerateSharedSecret] 256-bit 暗号学的乱数の共有シークレット (Base64Url 43 文字) を生成します。
    /// </summary>
    /// <returns>Base64Url エンコード済み共有シークレット。</returns>
    public static string GenerateSharedSecret() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(SharedSecretByteLength));

    /// <summary>
    /// [GetSecretPrefix] 管理画面識別用の先頭プレフィックス (最大 8 文字) を返します。
    /// </summary>
    /// <param name="sharedSecret">共有シークレット。</param>
    /// <returns>先頭プレフィックス文字列。</returns>
    public static string GetSecretPrefix(string? sharedSecret)
    {
        if (string.IsNullOrEmpty(sharedSecret))
        {
            return string.Empty;
        }

        return sharedSecret.Length <= SecretPrefixLength
            ? sharedSecret
            : sharedSecret[..SecretPrefixLength];
    }

    /// <summary>
    /// [IsValidSharedSecret] 共有シークレットが有効な長さ (Base64Url 32 バイト以上または UTF-8 32 バイト以上) かを検証します。
    /// </summary>
    /// <param name="sharedSecret">検証対象の共有シークレット。</param>
    /// <returns>有効な場合は <see langword="true"/>。</returns>
    public static bool IsValidSharedSecret(string? sharedSecret)
    {
        if (string.IsNullOrWhiteSpace(sharedSecret))
        {
            return false;
        }

        return TryDecodeSharedSecretBytes(sharedSecret.Trim(), out byte[] bytes) && bytes.Length >= SharedSecretByteLength;
    }

    /// <summary>
    /// [GenerateNonceHex] HTTP 署名用 16 バイトランダムノンス (小文字 32 文字 Hex) を生成します。
    /// </summary>
    /// <returns>小文字 16 進文字列。</returns>
    public static string GenerateNonceHex() =>
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(RequestNonceByteLength));

    /// <summary>
    /// [DeriveAuthKey] HKDF-SHA256 を用いて共有シークレットからリクエスト署名用サブ鍵 (32 バイト) を導出します。
    /// </summary>
    /// <param name="sharedSecret">共有シークレット文字列。</param>
    /// <returns>導出された 32 バイト鍵。</returns>
    public static byte[] DeriveAuthKey(string sharedSecret)
    {
        byte[] ikm = DecodeSharedSecretBytes(sharedSecret);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt: default, info: HmacKeyInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    /// <summary>
    /// [DeriveEncryptionKey] HKDF-SHA256 を用いて共有シークレットから AES-256-GCM 用サブ鍵 (32 バイト) を導出します。
    /// </summary>
    /// <param name="sharedSecret">共有シークレット文字列。</param>
    /// <returns>導出された 32 バイト鍵。</returns>
    public static byte[] DeriveEncryptionKey(string sharedSecret)
    {
        byte[] ikm = DecodeSharedSecretBytes(sharedSecret);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt: default, info: AeadKeyInfo);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    /// <summary>
    /// [BuildAad] エンベロープ種別・送信元ノード ID・リビジョンを束縛する AAD バイト列を構築します。
    /// </summary>
    public static byte[] BuildAad(string envelopeType, string senderNodeId, long revision) =>
        Encoding.UTF8.GetBytes($"{envelopeType}|{senderNodeId}|{revision}");

    /// <summary>
    /// [EncryptEnvelope] AES-256-GCM とコンテキスト束縛 AAD を用いて平文バイト列を暗号化します。
    /// </summary>
    public static ClusterEnvelopeCipher EncryptEnvelope(
        string sharedSecret,
        string envelopeType,
        string senderNodeId,
        long revision,
        ReadOnlySpan<byte> plaintext)
    {
        byte[] encKey = DeriveEncryptionKey(sharedSecret);
        try
        {
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceByteLength);
            byte[] cipher = new byte[plaintext.Length];
            byte[] tag = new byte[TagByteLength];
            byte[] aad = BuildAad(envelopeType, senderNodeId, revision);

            using var aes = new AesGcm(encKey, TagByteLength);
            aes.Encrypt(nonce, plaintext, cipher, tag, aad);

            return new ClusterEnvelopeCipher(
                Convert.ToBase64String(cipher),
                Convert.ToBase64String(nonce),
                Convert.ToBase64String(tag));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encKey);
        }
    }

    /// <summary>
    /// [DecryptEnvelope] AES-256-GCM 暗号化エンベロープを AAD 検証付きで復号します。
    /// </summary>
    public static byte[] DecryptEnvelope(
        string sharedSecret,
        string envelopeType,
        string senderNodeId,
        long revision,
        string encryptedPayloadBase64,
        string nonceBase64,
        string tagBase64)
    {
        byte[] cipher = Convert.FromBase64String(encryptedPayloadBase64);
        byte[] nonce = Convert.FromBase64String(nonceBase64);
        byte[] tag = Convert.FromBase64String(tagBase64);

        if (nonce.Length != NonceByteLength)
        {
            throw new CryptographicException("暗号化エンベロープの Nonce 長が不正です。");
        }

        if (tag.Length != TagByteLength)
        {
            throw new CryptographicException("暗号化エンベロープの認証タグ長が不正です。");
        }

        byte[] encKey = DeriveEncryptionKey(sharedSecret);
        try
        {
            byte[] plaintext = new byte[cipher.Length];
            byte[] aad = BuildAad(envelopeType, senderNodeId, revision);

            using var aes = new AesGcm(encKey, TagByteLength);
            aes.Decrypt(nonce, cipher, tag, plaintext, aad);
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encKey);
        }
    }

    /// <summary>
    /// [ComputeBodySha256Hex] HTTP ボディバイト列の SHA-256 ハッシュ (小文字 Hex) を計算します。
    /// </summary>
    public static string ComputeBodySha256Hex(ReadOnlySpan<byte> body) =>
        Convert.ToHexStringLower(SHA256.HashData(body));

    /// <summary>
    /// [ComputeRequestSignature] HTTP リクエストの HMAC-SHA256 署名 (小文字 Hex) を計算します。
    /// </summary>
    public static string ComputeRequestSignature(
        string sharedSecret,
        string method,
        string pathAndQuery,
        long timestampUnixSeconds,
        string nonceHex,
        string bodySha256Hex)
    {
        string canonical = $"{method.ToUpperInvariant()}\n{pathAndQuery}\n{timestampUnixSeconds}\n{nonceHex}\n{bodySha256Hex.ToLowerInvariant()}";
        byte[] authKey = DeriveAuthKey(sharedSecret);
        try
        {
            byte[] mac = HMACSHA256.HashData(authKey, Encoding.UTF8.GetBytes(canonical));
            return Convert.ToHexStringLower(mac);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(authKey);
        }
    }

    /// <summary>
    /// [VerifyRequestSignature] 受信した HMAC-SHA256 署名を定数時間比較で検証します。
    /// </summary>
    public static bool VerifyRequestSignature(
        string sharedSecret,
        string method,
        string pathAndQuery,
        long timestampUnixSeconds,
        string nonceHex,
        string bodySha256Hex,
        string? providedSignatureHex)
    {
        if (string.IsNullOrWhiteSpace(providedSignatureHex))
        {
            return false;
        }

        byte[] providedBytes;
        try
        {
            providedBytes = Convert.FromHexString(providedSignatureHex.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        string expectedHex = ComputeRequestSignature(sharedSecret, method, pathAndQuery, timestampUnixSeconds, nonceHex, bodySha256Hex);
        byte[] expectedBytes = Convert.FromHexString(expectedHex);
        return providedBytes.Length == expectedBytes.Length
               && CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }

    /// <summary>
    /// [TryNormalizeCertPinSha256] SHA-256 証明書フィンガープリント入力を正規化 (64 文字大文字 Hex) します。
    /// 空文字・null はピンニング無効 (<c>normalized = null</c>) として成功を返します。
    /// </summary>
    public static bool TryNormalizeCertPinSha256(string? raw, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        string cleaned = raw.Replace(":", string.Empty, StringComparison.Ordinal)
                            .Replace("-", string.Empty, StringComparison.Ordinal)
                            .Replace(" ", string.Empty, StringComparison.Ordinal)
                            .Trim();

        if (cleaned.Length != 64)
        {
            return false;
        }

        foreach (char c in cleaned)
        {
            if (!Uri.IsHexDigit(c))
            {
                return false;
            }
        }

        normalized = cleaned.ToUpperInvariant();
        return true;
    }

    /// <summary>
    /// [ValidateHttpsEndpointBaseUrl] ピアのエンドポイントベース URL が厳格な <c>https://</c> URL かを検証・正規化します。
    /// </summary>
    public static bool ValidateHttpsEndpointBaseUrl(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "接続先エンドポイント URL を入力してください。";
            return false;
        }

        string trimmed = raw.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            error = "接続先エンドポイント URL の形式が正しくありません。";
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "接続先エンドポイント URL は https:// スキームのみ指定できます。";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "接続先エンドポイント URL にユーザー情報を含めることはできません。";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            error = "接続先エンドポイント URL にクエリ文字列またはフラグメントを含めることはできません。";
            return false;
        }

        normalized = trimmed.TrimEnd('/');
        return true;
    }

    private static byte[] DecodeSharedSecretBytes(string sharedSecret)
    {
        if (!TryDecodeSharedSecretBytes(sharedSecret, out byte[] bytes) || bytes.Length == 0)
        {
            throw new CryptographicException("共有シークレットの形式が不正です。");
        }

        return bytes;
    }

    private static bool TryDecodeSharedSecretBytes(string sharedSecret, out byte[] bytes)
    {
        string trimmed = sharedSecret.Trim();
        if (Base64Url.IsValid(trimmed) && trimmed.Length >= 43)
        {
            try
            {
                bytes = Base64Url.DecodeFromChars(trimmed);
                if (bytes.Length >= SharedSecretByteLength)
                {
                    return true;
                }
            }
            catch (FormatException)
            {
                // Fall through to UTF-8 fallback check
            }
        }

        bytes = Encoding.UTF8.GetBytes(trimmed);
        return bytes.Length >= SharedSecretByteLength;
    }
}

