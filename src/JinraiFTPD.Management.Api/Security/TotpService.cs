// ============================================================================
// ファイル名 : TotpService.cs
// 機能概要   : RFC 6238 準拠の TOTP シークレット生成・コード算出・リプレイ防止付き検証サービス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [TotpService] TOTP（Time-based One-Time Password）の秘密鍵生成、ワンタイムコード算出および検証を行うサービスです。
/// </summary>
/// <param name="timeProvider">現在時刻の取得に使用する TimeProvider。null の場合はシステム時刻を使用します。</param>
/// <remarks>
/// 注意点：ユーザーキーごとの最終使用タイムステップを ConcurrentDictionary に記録し、同一ステップ以前のコード再利用を拒否します。
/// </remarks>
public sealed class TotpService(TimeProvider? timeProvider = null)
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, long> _lastUsedStepByUser = new(StringComparer.Ordinal);

    /// <summary>
    /// [GenerateSecretBase32] 指定バイト長の暗号論的乱数を生成し、Base32 文字列として返します。
    /// </summary>
    /// <param name="byteLength">生成する乱数のバイト長（既定値 20 バイト）。</param>
    /// <returns>Base32 エンコードされた TOTP シークレット文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public string GenerateSecretBase32(int byteLength = 20)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(byteLength);
        return EncodeBase32(bytes);
    }

    /// <summary>
    /// [ComputeCode] 指定された Base32 シークレットとタイムステップから 6 桁の TOTP コードを算出します。
    /// </summary>
    /// <param name="secretBase32">Base32 エンコードされた TOTP シークレット。</param>
    /// <param name="timeStep">30 秒単位の Unix タイムステップ値。</param>
    /// <returns>ゼロ埋めされた 6 桁の数字文字列。</returns>
    /// <remarks>
    /// 注意点：不正な Base32 文字が含まれる場合は DecodeBase32 から FormatException がスローされます。
    /// </remarks>
    public string ComputeCode(string secretBase32, long timeStep)
    {
        byte[] key = DecodeBase32(secretBase32);
        byte[] counter = BitConverter.GetBytes(timeStep);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(counter);
        }

        using var hmac = new HMACSHA1(key);
        byte[] hash = hmac.ComputeHash(counter);
        int offset = hash[^1] & 0x0F;
        int binary = ((hash[offset] & 0x7F) << 24)
            | ((hash[offset + 1] & 0xFF) << 16)
            | ((hash[offset + 2] & 0xFF) << 8)
            | (hash[offset + 3] & 0xFF);
        int otp = binary % 1_000_000;
        return otp.ToString("D6");
    }

    /// <summary>
    /// [VerifyCode] 入力された 6 桁の TOTP コードを前後 1 ステップ（±30 秒）の許容範囲で検証し、リプレイ攻撃を防止します。
    /// </summary>
    /// <param name="userKey">リプレイ防止記録に用いるユーザー識別キー。</param>
    /// <param name="secretBase32">Base32 エンコードされた TOTP シークレット。</param>
    /// <param name="code">検証対象の 6 桁コード文字列。</param>
    /// <returns>コードが一致し、かつ未消費の新しいタイムステップであれば true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：検証成功時は _lastUsedStepByUser を更新するため、同じコードの再利用は拒否されます。比較には FixedTimeEquals を使用します。
    /// </remarks>
    public bool VerifyCode(string userKey, string secretBase32, string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length != 6 || !code.All(char.IsDigit))
        {
            return false;
        }

        long currentStep = _timeProvider.GetUtcNow().ToUnixTimeSeconds() / 30;
        for (long delta = -1; delta <= 1; delta++)
        {
            long candidateStep = currentStep + delta;
            string expected = ComputeCode(secretBase32, candidateStep);
            if (CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(expected),
                System.Text.Encoding.ASCII.GetBytes(code)))
            {
                // Replay protection: reject if this or a newer step was already consumed
                if (_lastUsedStepByUser.TryGetValue(userKey, out long lastStep) && candidateStep <= lastStep)
                {
                    return false;
                }

                _lastUsedStepByUser[userKey] = candidateStep;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [EncodeBase32] バイト配列を RFC 4648 準拠の Base32 文字列（パディングなし）へエンコードします。
    /// </summary>
    /// <param name="data">エンコード対象のバイト配列。</param>
    /// <returns>Base32 文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static string EncodeBase32(byte[] data)
    {
        var result = new System.Text.StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0;
        int bitsLeft = 0;

        foreach (byte b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                result.Append(Base32Alphabet[(buffer >> (bitsLeft - 5)) & 0x1F]);
                bitsLeft -= 5;
            }
        }

        if (bitsLeft > 0)
        {
            result.Append(Base32Alphabet[(buffer << (5 - bitsLeft)) & 0x1F]);
        }

        return result.ToString();
    }

    /// <summary>
    /// [DecodeBase32] Base32 文字列をバイト配列へデコードします。
    /// </summary>
    /// <param name="base32">デコード対象の Base32 文字列（前後の空白・末尾 '=' は無視、大文字小文字不問）。</param>
    /// <returns>デコードされたバイト配列。</returns>
    /// <remarks>
    /// 注意点：Base32 アルファベット以外の文字が含まれる場合は FormatException をスローします。
    /// </remarks>
    private static byte[] DecodeBase32(string base32)
    {
        string clean = base32.Trim().TrimEnd('=').ToUpperInvariant();
        var bytes = new List<byte>(clean.Length * 5 / 8);
        int buffer = 0;
        int bitsLeft = 0;

        foreach (char c in clean)
        {
            int val = Base32Alphabet.IndexOf(c);
            if (val < 0)
            {
                throw new FormatException("Invalid Base32 character.");
            }

            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bytes.Add((byte)((buffer >> (bitsLeft - 8)) & 0xFF));
                bitsLeft -= 8;
            }
        }

        return [.. bytes];
    }
}

