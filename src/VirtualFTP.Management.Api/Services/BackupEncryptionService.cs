// ============================================================================
// ファイル名 : BackupEncryptionService.cs
// 機能概要   : SCR-044 暗号化バックアップ (.jfbak) 向けの PBKDF2-HMAC-SHA256 鍵導出および AES-256-GCM 認証付き暗号化・復号サービス
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-08
// ============================================================================

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VirtualFTP.Management.Api.Services;

/// <summary>
/// [BackupKdfMetadata] .jfbak エンベロープに含まれる鍵導出（KDF）メタデータを表します。
/// </summary>
/// <param name="Algorithm">KDF アルゴリズム名（<c>PBKDF2-HMAC-SHA256</c>）。</param>
/// <param name="Iterations">PBKDF2 反復回数（200,000 回以上）。</param>
/// <param name="SaltBase64">Base64 エンコードされたランダム Salt（16 バイト）。</param>
public sealed record BackupKdfMetadata(
    string Algorithm,
    int Iterations,
    string SaltBase64);

/// <summary>
/// [BackupCipherMetadata] .jfbak エンベロープに含まれる認証付き暗号（AEAD）メタデータを表します。
/// </summary>
/// <param name="Algorithm">暗号アルゴリズム名（<c>AES-256-GCM</c>）。</param>
/// <param name="NonceBase64">Base64 エンコードされたランダム Nonce（12 バイト）。</param>
/// <param name="TagBase64">Base64 エンコードされた認証タグ（16 バイト）。</param>
public sealed record BackupCipherMetadata(
    string Algorithm,
    string NonceBase64,
    string TagBase64);

/// <summary>
/// [BackupFileEnvelope] 暗号化バックアップファイル (.jfbak) の最上位 UTF-8 JSON エンベロープ構造です。
/// </summary>
public sealed record BackupFileEnvelope(
    int FormatVersion,
    string AppVersion,
    DateTimeOffset CreatedAtUtc,
    BackupKdfMetadata Kdf,
    BackupCipherMetadata Cipher,
    string CiphertextBase64);

/// <summary>
/// [BackupDecryptedEnvelope] 復号に成功したエンベロープヘッダおよび平文 JSON ペイロードを表します。
/// </summary>
public sealed record BackupDecryptedEnvelope(
    int FormatVersion,
    string AppVersion,
    DateTimeOffset CreatedAtUtc,
    string PlaintextJson);

/// <summary>
/// [BackupEncryptionService] PBKDF2-HMAC-SHA256 + AES-256-GCM による .jfbak 暗号化・復号および改ざん検知を提供します。
/// </summary>
public static class BackupEncryptionService
{
    /// <summary>現在のバックアップフォーマットバージョン。</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>規定の KDF アルゴリズム識別子。</summary>
    public const string KdfAlgorithm = "PBKDF2-HMAC-SHA256";

    /// <summary>規定の暗号アルゴリズム識別子。</summary>
    public const string CipherAlgorithm = "AES-256-GCM";

    /// <summary>PBKDF2 の規定反復回数（OWASP 推奨に沿った 210,000 回）。</summary>
    public const int DefaultIterations = 210_000;

    /// <summary>復号時に許容する最小 PBKDF2 反復回数。</summary>
    public const int MinAcceptedIterations = 200_000;

    /// <summary>復号時に許容する最大 PBKDF2 反復回数（DoS 防止上限）。</summary>
    public const int MaxAcceptedIterations = 2_000_000;

    /// <summary>Salt サイズ（バイト）。</summary>
    public const int SaltSizeBytes = 16;

    /// <summary>AES-GCM Nonce サイズ（バイト）。</summary>
    public const int NonceSizeBytes = 12;

    /// <summary>AES-GCM 認証タグサイズ（バイト）。</summary>
    public const int TagSizeBytes = 16;

    /// <summary>AES-256 鍵長（バイト）。</summary>
    public const int KeySizeBytes = 32;

    /// <summary>パスフレーズ誤りまたは改ざん・破損時の統一日本語エラーメッセージ。</summary>
    public const string DecryptFailedMessage =
        "パスフレーズが正しくないか、バックアップファイルが破損しています。";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// [Encrypt] 平文 JSON ペイロードをパスフレーズで認証付き暗号化し、.jfbak UTF-8 JSON エンベロープ文字列を返します。
    /// </summary>
    /// <param name="plaintextJson">暗号化対象の JSON 文字列。</param>
    /// <param name="passphrase">暗号化パスフレーズ。</param>
    /// <param name="appVersion">サーバーのアプリケーションバージョン文字列。</param>
    /// <param name="createdAtUtc">バックアップ作成日時（UTC）。</param>
    /// <param name="iterations">PBKDF2 反復回数（省略時は <see cref="DefaultIterations"/>）。</param>
    /// <returns>.jfbak 形式の UTF-8 JSON 文字列。</returns>
    public static string Encrypt(
        string plaintextJson,
        string passphrase,
        string appVersion,
        DateTimeOffset createdAtUtc,
        int iterations = DefaultIterations)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintextJson);
        ArgumentException.ThrowIfNullOrEmpty(passphrase);
        if (iterations < MinAcceptedIterations || iterations > MaxAcceptedIterations)
        {
            throw new ArgumentOutOfRangeException(nameof(iterations));
        }

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[] tag = new byte[TagSizeBytes];
        byte[] plaintextBytes = Encoding.UTF8.GetBytes(plaintextJson);
        byte[] ciphertextBytes = new byte[plaintextBytes.Length];
        byte[] passBytes = Encoding.UTF8.GetBytes(passphrase);
        byte[] key = new byte[KeySizeBytes];

        string cleanAppVersion = string.IsNullOrWhiteSpace(appVersion) ? "0.1.0" : appVersion.Trim();
        byte[] aad = BuildAssociatedData(CurrentFormatVersion, cleanAppVersion, createdAtUtc, KdfAlgorithm, iterations, CipherAlgorithm);

        try
        {
            Rfc2898DeriveBytes.Pbkdf2(passBytes, salt, key, iterations, HashAlgorithmName.SHA256);
            using var aesGcm = new AesGcm(key, TagSizeBytes);
            aesGcm.Encrypt(nonce, plaintextBytes, ciphertextBytes, tag, aad);

            var envelope = new BackupFileEnvelope(
                FormatVersion: CurrentFormatVersion,
                AppVersion: cleanAppVersion,
                CreatedAtUtc: createdAtUtc.ToUniversalTime(),
                Kdf: new BackupKdfMetadata(
                    Algorithm: KdfAlgorithm,
                    Iterations: iterations,
                    SaltBase64: Convert.ToBase64String(salt)),
                Cipher: new BackupCipherMetadata(
                    Algorithm: CipherAlgorithm,
                    NonceBase64: Convert.ToBase64String(nonce),
                    TagBase64: Convert.ToBase64String(tag)),
                CiphertextBase64: Convert.ToBase64String(ciphertextBytes));

            return JsonSerializer.Serialize(envelope, JsonOpts);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(passBytes);
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    /// <summary>
    /// [TryDecrypt] .jfbak UTF-8 JSON エンベロープを検証・復号します。パスフレーズ誤りや改ざん検知時は統一日本語エラーを返します。
    /// </summary>
    /// <param name="jfbakJson">読み込んだ .jfbak ファイル内容（UTF-8 JSON）。</param>
    /// <param name="passphrase">復号パスフレーズ。</param>
    /// <param name="decrypted">復号成功時のエンベロープおよび平文 JSON。</param>
    /// <param name="errorMessage">失敗時の日本語エラーメッセージ。</param>
    /// <returns>復号および認証タグ検証に成功した場合は <see langword="true"/>。</returns>
    public static bool TryDecrypt(
        string? jfbakJson,
        string? passphrase,
        out BackupDecryptedEnvelope? decrypted,
        out string? errorMessage)
    {
        decrypted = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(jfbakJson) || string.IsNullOrEmpty(passphrase))
        {
            errorMessage = DecryptFailedMessage;
            return false;
        }

        BackupFileEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<BackupFileEnvelope>(jfbakJson, JsonOpts);
        }
        catch (JsonException)
        {
            errorMessage = DecryptFailedMessage;
            return false;
        }

        if (envelope is null
            || envelope.FormatVersion != CurrentFormatVersion
            || string.IsNullOrWhiteSpace(envelope.AppVersion)
            || envelope.Kdf is null
            || envelope.Cipher is null
            || !string.Equals(envelope.Kdf.Algorithm, KdfAlgorithm, StringComparison.Ordinal)
            || !string.Equals(envelope.Cipher.Algorithm, CipherAlgorithm, StringComparison.Ordinal)
            || envelope.Kdf.Iterations < MinAcceptedIterations
            || envelope.Kdf.Iterations > MaxAcceptedIterations
            || string.IsNullOrWhiteSpace(envelope.Kdf.SaltBase64)
            || string.IsNullOrWhiteSpace(envelope.Cipher.NonceBase64)
            || string.IsNullOrWhiteSpace(envelope.Cipher.TagBase64)
            || string.IsNullOrWhiteSpace(envelope.CiphertextBase64))
        {
            errorMessage = DecryptFailedMessage;
            return false;
        }

        byte[] salt;
        byte[] nonce;
        byte[] tag;
        byte[] ciphertext;
        try
        {
            salt = Convert.FromBase64String(envelope.Kdf.SaltBase64);
            nonce = Convert.FromBase64String(envelope.Cipher.NonceBase64);
            tag = Convert.FromBase64String(envelope.Cipher.TagBase64);
            ciphertext = Convert.FromBase64String(envelope.CiphertextBase64);
        }
        catch (FormatException)
        {
            errorMessage = DecryptFailedMessage;
            return false;
        }

        if (salt.Length != SaltSizeBytes
            || nonce.Length != NonceSizeBytes
            || tag.Length != TagSizeBytes
            || ciphertext.Length == 0)
        {
            errorMessage = DecryptFailedMessage;
            return false;
        }

        byte[] passBytes = Encoding.UTF8.GetBytes(passphrase);
        byte[] key = new byte[KeySizeBytes];
        byte[] plaintextBytes = new byte[ciphertext.Length];
        byte[] aad = BuildAssociatedData(
            envelope.FormatVersion,
            envelope.AppVersion.Trim(),
            envelope.CreatedAtUtc,
            envelope.Kdf.Algorithm,
            envelope.Kdf.Iterations,
            envelope.Cipher.Algorithm);

        try
        {
            Rfc2898DeriveBytes.Pbkdf2(passBytes, salt, key, envelope.Kdf.Iterations, HashAlgorithmName.SHA256);
            using var aesGcm = new AesGcm(key, TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintextBytes, aad);

            string plaintextJson = Encoding.UTF8.GetString(plaintextBytes);
            decrypted = new BackupDecryptedEnvelope(
                FormatVersion: envelope.FormatVersion,
                AppVersion: envelope.AppVersion.Trim(),
                CreatedAtUtc: envelope.CreatedAtUtc.ToUniversalTime(),
                PlaintextJson: plaintextJson);
            return true;
        }
        catch (AuthenticationTagMismatchException)
        {
            errorMessage = DecryptFailedMessage;
            return false;
        }
        catch (CryptographicException)
        {
            errorMessage = DecryptFailedMessage;
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(passBytes);
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    private static byte[] BuildAssociatedData(
        int formatVersion,
        string appVersion,
        DateTimeOffset createdAtUtc,
        string kdfAlgorithm,
        int iterations,
        string cipherAlgorithm) =>
        Encoding.UTF8.GetBytes(
            $"jfbak:v{formatVersion}:{appVersion}:{createdAtUtc.ToUniversalTime():O}:{kdfAlgorithm}:{iterations}:{cipherAlgorithm}");
}

