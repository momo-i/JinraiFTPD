// ============================================================================
// ファイル名 : PasswordHasher.cs
// 機能概要   : Argon2id アルゴリズムを用いた管理者パスワードのハッシュ化および定数時間検証サービス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-30
// ============================================================================

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [PasswordHasher] Argon2id を用いてパスワードのハッシュ生成および検証を行うクラスです。
/// </summary>
public sealed class PasswordHasher : IDisposable
{
    /// <summary>DoS 対策のためパスワード検証・ハッシュ生成で許容する最大文字数。</summary>
    public const int MaxPasswordLength = 128;

    /// <summary>同時実行 Argon2id 導出処理の既定上限値（CPU コア数の半分を 2〜4 にクランプ）。</summary>
    public static int DefaultMaxConcurrency => Math.Clamp(Environment.ProcessorCount / 2, 2, 4);

    internal const int DefaultIterations = 2;
    internal const int DefaultMemoryKb = 19456;
    internal const int DefaultParallelism = 1;

    private const int SaltSize = 16;
    private const int HashSize = 32;
    private const int MinMemoryKb = 1024;
    private const int MaxMemoryKb = 262144;
    private const int MinIterations = 1;
    private const int MaxIterations = 16;
    private const int MinParallelism = 1;
    private const int MaxParallelism = 8;
    private const int MinSaltBytes = 8;
    private const int MaxSaltBytes = 64;
    private const int MinHashBytes = 16;
    private const int MaxHashBytes = 64;

    private static readonly TimeSpan DefaultGateTimeout = TimeSpan.FromSeconds(25);

    private readonly SemaphoreSlim _derivationGate;
    private readonly TimeSpan _gateTimeout;
    private readonly Lazy<string> _dummyHash;

    private int _activeDerivations;
    private int _peakActiveDerivations;
    private int _dummyVerifyInvocationCount;

    /// <summary>このインスタンスで許可される Argon2id 導出の最大同時実行数。</summary>
    internal int MaxConcurrency { get; }

    /// <summary>テスト検証用: Argon2id 導出の同時実行数ピーク値。</summary>
    internal int PeakActiveDerivations => Volatile.Read(ref _peakActiveDerivations);

    /// <summary>テスト検証用: ダミーパスワード検証が実行された累積回数。</summary>
    internal int DummyVerifyInvocationCount => Volatile.Read(ref _dummyVerifyInvocationCount);

    /// <summary>
    /// [PasswordHasher] 既定の同時実行数上限および待機タイムアウトでインスタンスを初期化します。
    /// </summary>
    public PasswordHasher()
        : this(DefaultMaxConcurrency, DefaultGateTimeout)
    {
    }

    /// <summary>
    /// [PasswordHasher] 同時実行数上限および待機タイムアウトを指定してインスタンスを初期化します（テスト用）。
    /// </summary>
    /// <param name="maxConcurrency">同時に実行可能な Argon2id 導出処理の上限数（1 以上）。</param>
    /// <param name="gateTimeout">同時実行枠の待機タイムアウト時間。</param>
    internal PasswordHasher(int maxConcurrency, TimeSpan? gateTimeout = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrency, 1);
        MaxConcurrency = maxConcurrency;
        _gateTimeout = gateTimeout ?? DefaultGateTimeout;
        _derivationGate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        _dummyHash = new Lazy<string>(() =>
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[]? hash = DeriveKey(
                "jinraiftpd-dummy-timing-probe",
                salt,
                DefaultIterations,
                DefaultMemoryKb,
                DefaultParallelism,
                HashSize,
                throwOnTimeout: true);
            return $"$argon2id$v=19$m={DefaultMemoryKb},t={DefaultIterations},p={DefaultParallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash!)}";
        }, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// [HashPassword] 平文パスワードからランダムソルト付きの Argon2id エンコードハッシュ文字列を生成します。
    /// </summary>
    /// <param name="password">ハッシュ化対象の平文パスワード。</param>
    /// <returns>PHC 形式（$argon2id$...）のエンコード済みハッシュ文字列。</returns>
    /// <remarks>
    /// 注意点：password が null または空文字列の場合は ArgumentException（または ArgumentNullException）がスローされます。
    /// 同時実行枠の取得がタイムアウトした場合は TimeoutException がスローされます。
    /// </remarks>
    public string HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        if (password.Length > MaxPasswordLength)
        {
            throw new ArgumentOutOfRangeException(nameof(password), $"パスワードは {MaxPasswordLength} 文字以下である必要があります。");
        }

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[]? hash = DeriveKey(
            password,
            salt,
            DefaultIterations,
            DefaultMemoryKb,
            DefaultParallelism,
            HashSize,
            throwOnTimeout: true);
        return $"$argon2id$v=19$m={DefaultMemoryKb},t={DefaultIterations},p={DefaultParallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash!)}";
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
    /// <returns>一致する場合は true、形式不正・パラメーター範囲外・不一致・タイムアウト・例外発生時は false。</returns>
    /// <remarks>
    /// 注意点：タイミング攻撃対策として CryptographicOperations.FixedTimeEquals を使用します。
    /// 既存の m=65536,t=3,p=1 等のハッシュとも後方互換性を維持しつつ、異常な m/t/p によるメモリ枯渇を防止します。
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
            bool hasMem = false;
            bool hasIter = false;
            bool hasPar = false;
            int mem = 0;
            int iter = 0;
            int par = 0;
            foreach (string param in parts[2].Split(','))
            {
                if (param.StartsWith("m=", StringComparison.Ordinal))
                {
                    if (!int.TryParse(param[2..], NumberStyles.None, CultureInfo.InvariantCulture, out mem))
                    {
                        return false;
                    }

                    hasMem = true;
                }
                else if (param.StartsWith("t=", StringComparison.Ordinal))
                {
                    if (!int.TryParse(param[2..], NumberStyles.None, CultureInfo.InvariantCulture, out iter))
                    {
                        return false;
                    }

                    hasIter = true;
                }
                else if (param.StartsWith("p=", StringComparison.Ordinal))
                {
                    if (!int.TryParse(param[2..], NumberStyles.None, CultureInfo.InvariantCulture, out par))
                    {
                        return false;
                    }

                    hasPar = true;
                }
            }

            if (!hasMem || !hasIter || !hasPar
                || mem < MinMemoryKb || mem > MaxMemoryKb
                || iter < MinIterations || iter > MaxIterations
                || par < MinParallelism || par > MaxParallelism)
            {
                return false;
            }

            byte[] salt = Convert.FromBase64String(parts[3]);
            byte[] expected = Convert.FromBase64String(parts[4]);
            if (salt.Length < MinSaltBytes || salt.Length > MaxSaltBytes
                || expected.Length < MinHashBytes || expected.Length > MaxHashBytes)
            {
                return false;
            }

            byte[]? actual = DeriveKey(password, salt, iter, mem, par, expected.Length, throwOnTimeout: false);
            if (actual is null)
            {
                return false;
            }

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [Dispose] 同時実行制御用セマフォリソースを解放します。
    /// </summary>
    public void Dispose()
    {
        _derivationGate.Dispose();
    }

    /// <summary>
    /// [DeriveKey] 同時実行数セマフォで保護した上で、指定された Argon2id パラメーターで鍵バイト列を導出します。
    /// </summary>
    /// <param name="password">平文パスワード。</param>
    /// <param name="salt">ソルトバイト配列。</param>
    /// <param name="iterations">反復回数。</param>
    /// <param name="memoryKb">使用メモリ量（KB）。</param>
    /// <param name="parallelism">並列度。</param>
    /// <param name="length">出力ハッシュのバイト長。</param>
    /// <param name="throwOnTimeout">待機タイムアウト時に TimeoutException を送出する場合は true。</param>
    /// <returns>導出されたハッシュバイト配列。throwOnTimeout=false かつタイムアウト時は null。</returns>
    /// <remarks>
    /// 注意点：一時パスワードバイト配列は導出完了後に ZeroMemory で消去します。
    /// </remarks>
    private byte[]? DeriveKey(
        string password,
        byte[] salt,
        int iterations,
        int memoryKb,
        int parallelism,
        int length,
        bool throwOnTimeout)
    {
        if (!_derivationGate.Wait(_gateTimeout))
        {
            if (throwOnTimeout)
            {
                throw new TimeoutException("パスワードハッシュ処理が混み合っています。しばらく待ってから再試行してください。");
            }

            return null;
        }

        int current = Interlocked.Increment(ref _activeDerivations);
        UpdatePeakActive(current);
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        try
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
            generator.GenerateBytes(passwordBytes, output, 0, output.Length);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            Interlocked.Decrement(ref _activeDerivations);
            _derivationGate.Release();
        }
    }

    /// <summary>
    /// [UpdatePeakActive] 同時実行数のピーク値をスレッドセーフに更新します。
    /// </summary>
    /// <param name="current">現在観測された同時実行数。</param>
    private void UpdatePeakActive(int current)
    {
        while (true)
        {
            int observed = Volatile.Read(ref _peakActiveDerivations);
            if (current <= observed)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _peakActiveDerivations, current, observed) == observed)
            {
                return;
            }
        }
    }
}

