using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace VirtualFTP.Management.Api.Security;

public sealed class TotpService(TimeProvider? timeProvider = null)
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, long> _lastUsedStepByUser = new(StringComparer.Ordinal);

    public string GenerateSecretBase32(int byteLength = 20)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(byteLength);
        return EncodeBase32(bytes);
    }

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

