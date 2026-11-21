using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace VirtualFTP.Management.Api.Security;

public sealed class PasswordHasher
{
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 3;
    private const int MemoryKb = 65536;
    private const int Parallelism = 1;

    public string HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = DeriveKey(password, salt, Iterations, MemoryKb, Parallelism, HashSize);
        return $"$argon2id$v=19$m={MemoryKb},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool VerifyPassword(string password, string encodedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(encodedHash))
        {
            return false;
        }

        string[] parts = encodedHash.Split('$', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || parts[0] != "argon2id")
        {
            return false;
        }

        try
        {
            int mem = MemoryKb;
            int iter = Iterations;
            int par = Parallelism;
            foreach (string param in parts[2].Split(','))
            {
                if (param.StartsWith("m=", StringComparison.Ordinal))
                {
                    mem = int.Parse(param[2..]);
                }
                else if (param.StartsWith("t=", StringComparison.Ordinal))
                {
                    iter = int.Parse(param[2..]);
                }
                else if (param.StartsWith("p=", StringComparison.Ordinal))
                {
                    par = int.Parse(param[2..]);
                }
            }

            byte[] salt = Convert.FromBase64String(parts[3]);
            byte[] expected = Convert.FromBase64String(parts[4]);
            byte[] actual = DeriveKey(password, salt, iter, mem, par, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations, int memoryKb, int parallelism, int length)
    {
        var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithSalt(salt)
            .WithIterations(iterations)
            .WithMemoryAsKB(memoryKb)
            .WithParallelism(parallelism)
            .Build();

        var generator = new Argon2BytesGenerator();
        generator.Init(parameters);
        byte[] output = new byte[length];
        generator.GenerateBytes(Encoding.UTF8.GetBytes(password), output, 0, output.Length);
        return output;
    }
}

