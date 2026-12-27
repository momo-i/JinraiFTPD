// ============================================================================
// ファイル名 : CertificateSecretProtector.cs
// 機能概要   : TLS 証明書秘密鍵および ACME アカウント鍵・EAB HMAC キーを AES-256-GCM で保護保存するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-14
// ============================================================================

using System.Security.Cryptography;
using System.Text;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [CertificateSecretProtector] DB へ永続化する秘密鍵・ACME アカウント鍵・EAB キーを AES-256-GCM で暗号化／復号するサービスです。
/// </summary>
public sealed class CertificateSecretProtector
{
    private const string Prefix = "enc:v1:";
    private readonly byte[] _masterKey;

    /// <summary>
    /// [CertificateSecretProtector] データディレクトリ上のマスターキーを読み込むか新規生成して初期化します。
    /// </summary>
    /// <param name="runtimeInfo">Host 起動時のデータディレクトリ情報（テスト時は null 可）。</param>
    /// <remarks>
    /// 注意点：マスターキーファイル（<c>cert-master.key</c>）はログへ絶対に出力しません。
    /// </remarks>
    public CertificateSecretProtector(ManagementHostRuntimeInfo? runtimeInfo = null)
    {
        string baseDir = !string.IsNullOrWhiteSpace(runtimeInfo?.DataDirectory)
            ? runtimeInfo.DataDirectory
            : Path.Combine(AppContext.BaseDirectory, "data");
        _masterKey = LoadOrCreateMasterKey(baseDir);
    }

    /// <summary>
    /// [Protect] 平文シークレット文字列を AES-256-GCM 暗号化トークン（<c>enc:v1:...</c>）へ変換します。
    /// </summary>
    /// <param name="plaintext">保護対象の平文文字列。</param>
    /// <returns>暗号化済み文字列。入力が空の場合は空文字列。</returns>
    /// <remarks>
    /// 注意点：すでに <c>enc:v1:</c> プレフィックスを持つ場合は二重暗号化せずそのまま返却します。
    /// </remarks>
    public string Protect(string? plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
        {
            return string.Empty;
        }

        if (plaintext.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return plaintext;
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(plaintext);
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] cipher = new byte[plainBytes.Length];
        byte[] tag = new byte[16];

        using (var aes = new AesGcm(_masterKey, tagSizeInBytes: 16))
        {
            aes.Encrypt(nonce, plainBytes, cipher, tag);
        }

        byte[] combined = new byte[12 + 16 + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(tag, 0, combined, 12, 16);
        Buffer.BlockCopy(cipher, 0, combined, 28, cipher.Length);
        return Prefix + Convert.ToBase64String(combined);
    }

    /// <summary>
    /// [Unprotect] 保護済み文字列（<c>enc:v1:...</c>）を平文へ復号します。
    /// </summary>
    /// <param name="protectedValue">DB に保存されている値。</param>
    /// <returns>復号された平文文字列。既存の未暗号化データはその値を返却します。</returns>
    /// <remarks>
    /// 注意点：既存マイグレーション前の平文データとの後方互換性を維持しています。
    /// </remarks>
    public string Unprotect(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue))
        {
            return string.Empty;
        }

        if (!protectedValue.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return protectedValue;
        }

        byte[] combined = Convert.FromBase64String(protectedValue[Prefix.Length..]);
        if (combined.Length < 28)
        {
            throw new CryptographicException("暗号化データ長が不正です。");
        }

        byte[] nonce = new byte[12];
        byte[] tag = new byte[16];
        byte[] cipher = new byte[combined.Length - 28];
        Buffer.BlockCopy(combined, 0, nonce, 0, 12);
        Buffer.BlockCopy(combined, 12, tag, 0, 16);
        Buffer.BlockCopy(combined, 28, cipher, 0, cipher.Length);

        byte[] plainBytes = new byte[cipher.Length];
        using (var aes = new AesGcm(_masterKey, tagSizeInBytes: 16))
        {
            aes.Decrypt(nonce, cipher, tag, plainBytes);
        }

        return Encoding.UTF8.GetString(plainBytes);
    }

    /// <summary>
    /// [DeriveSubKey] 用途別のドメイン分離文字列を用いてマスターキーから 32 バイトの HMAC サブキーを導出します。
    /// </summary>
    /// <param name="purpose">サブキーの用途識別文字列。</param>
    /// <returns>導出された 32 バイトの鍵配列。</returns>
    public byte[] DeriveSubKey(string purpose)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        return HMACSHA256.HashData(_masterKey, Encoding.UTF8.GetBytes(purpose));
    }

    /// <summary>
    /// [LoadOrCreateMasterKey] 指定データディレクトリ配下のマスターキーを読み込むか 32 バイト乱数で新規作成します。
    /// </summary>
    /// <param name="baseDir">データディレクトリ。</param>
    /// <returns>32 バイトの AES-256 マスターキー。</returns>
    /// <remarks>
    /// 注意点：ファイル書き込み権限がない一時テスト環境ではメモリ内キーへフォールバックします。
    /// </remarks>
    private static byte[] LoadOrCreateMasterKey(string baseDir)
    {
        try
        {
            if (!Directory.Exists(baseDir))
            {
                Directory.CreateDirectory(baseDir);
            }

            string keyPath = Path.Combine(baseDir, "cert-master.key");
            if (File.Exists(keyPath))
            {
                byte[] existing = File.ReadAllBytes(keyPath);
                if (existing.Length == 32)
                {
                    return existing;
                }
            }

            byte[] created = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(keyPath, created);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            return created;
        }
        catch
        {
            return RandomNumberGenerator.GetBytes(32);
        }
    }
}

