// ============================================================================
// ファイル名 : PasswordHasher.cs
// 機能概要   : Argon2id アルゴリズムを用いた管理者パスワードのハッシュ化および定数時間検証サービス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [PasswordHasher] Argon2id を用いてパスワードのハッシュ生成および検証を行うクラスです。
/// </summary>
public sealed class PasswordHasher
{
    /// <summary>DoS 対策のためパスワード検証・ハッシュ生成で許容する最大文字数。</summary>
    public const int MaxPasswordLength = 128;

    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int Iterations = 3;
    private const int MemoryKb = 65536;
    private const int Parallelism = 1;

    private readonly Lazy<string> _dummyHash = new(() =>
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = DeriveKey("jinraiftpd-dummy-timing-probe", salt, Iterations, MemoryKb, Parallelism, HashSize);
        return $"$argon2id$v=19$m={MemoryKb},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private int _dummyVerifyInvocationCount;

    /// <summary>テスト検証用: ダミーパスワード検証が実行された累積回数。</summary>
    internal int DummyVerifyInvocationCount => Volatile.Read(ref _dummyVerifyInvocationCount);

    /// <summary>
    /// [HashPassword] 平文パスワードからランダムソルト付きの Argon2id エンコードハッシュ文字列を生成します。
    /// </summary>
    /// <param name="password">ハッシュ化対象の平文パスワード。</param>
    /// <returns>PHC 形式（$argon2id$...）のエンコード済みハッシュ文字列。</returns>
    /// <remarks>
    /// 注意点：password が null または空文字列の場合は ArgumentException（または ArgumentNullException）がスローされます。
    /// </remarks>
    public string HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        if (password.Length > MaxPasswordLength)
        {
            throw new ArgumentOutOfRangeException(nameof(password), $"パスワードは {MaxPasswordLength} 文字以下である必要があります。");
        }

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = DeriveKey(password, salt, Iterations, MemoryKb, Parallelism, HashSize);
        return $"$argon2id$v=19$m={MemoryKb},t={Iterations},p={Parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    /// <summary>
    /// [VerifyDummyPassword] 存在しないユーザー名等の認証失敗時にダミーの Argon2id 検証を実行し、応答時間差によるアカウント列挙を防止します。
    /// </summary>
    /// <param name="password">入力された平文パスワード(null・空文字可)。</param>
    public void VerifyDummyPassword(string? password)
    {
        Interlocked.Increment(ref _dummyVerifyInvocationCount);
        string probe = string.IsNullOrEmpty(password)
            ? "dummy-constant-time-probe"
            : (password.Length > MaxPasswordLength ? password[..MaxPasswordLength] : password);
        _ = VerifyPassword(probe, _dummyHash.Value);
    }

    /// <summary>
    /// [VerifyPassword] 平文パスワードがエンコード済み Argon2id ハッシュ文字列と一致するかを定数時間比較で検証します。
    /// </summary>
    /// <param name="password">検証対象の平文パスワード。</param>
    /// <param name="encodedHash">保存されている Argon2id ハッシュ文字列。</param>
    /// <returns>一致する場合は true、形式不正・不一致・例外発生時は false。</returns>
    /// <remarks>
    /// 注意点：タイミング攻撃対策として CryptographicOperations.FixedTimeEquals を使用します。
    /// </remarks>
    public bool VerifyPassword(string password, string encodedHash)
    {
        if (string.IsNullOrEmpty(password) || password.Length > MaxPasswordLength || string.IsNullOrWhiteSpace(encodedHash))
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

    /// <summary>
    /// [DeriveKey] 指定された Argon2id パラメーターでパスワードとソルトから鍵バイト列を導出します。
    /// </summary>
    /// <param name="password">平文パスワード。</param>
    /// <param name="salt">ソルトバイト配列。</param>
    /// <param name="iterations">反復回数。</param>
    /// <param name="memoryKb">使用メモリ量（KB）。</param>
    /// <param name="parallelism">並列度。</param>
    /// <param name="length">出力ハッシュのバイト長。</param>
    /// <returns>導出されたハッシュバイト配列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

