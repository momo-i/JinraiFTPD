// ============================================================================
// ファイル名 : PasswordHasherTests.cs
// 機能概要   : PasswordHasher（Argon2id）の OWASP 推奨パラメーター・後方互換性・境界値検証・同時実行上限の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using JinraiFTPD.Management.Api.Security;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [PasswordHasherTests] PasswordHasher の Argon2id パラメーター、互換性、入力境界検証、および同時実行数制限を検証します。
/// </summary>
public sealed class PasswordHasherTests
{
    /// <summary>
    /// [UT_HASH_001_NewHash_UsesOwaspRecommendedParameters_AndVerifies] 新規生成ハッシュが OWASP 推奨値（m=19456,t=2,p=1）を使用し検証に成功することを確認します。
    /// </summary>
    [Fact]
    public void UT_HASH_001_NewHash_UsesOwaspRecommendedParameters_AndVerifies()
    {
        using var hasher = new PasswordHasher();
        string encoded = hasher.HashPassword("ValidPass!2026");

        encoded.Should().StartWith("$argon2id$v=19$m=19456,t=2,p=1$");
        hasher.VerifyPassword("ValidPass!2026", encoded).Should().BeTrue();
        hasher.VerifyPassword("WrongPass!2026", encoded).Should().BeFalse();
    }

    /// <summary>
    /// [UT_HASH_002_VerifyPassword_MaintainsBackwardCompatibilityWithLegacy64MiBHash] 既存の 64 MiB Argon2id ハッシュ（m=65536,t=3,p=1）が引き続き検証可能であることを確認します。
    /// </summary>
    [Fact]
    public void UT_HASH_002_VerifyPassword_MaintainsBackwardCompatibilityWithLegacy64MiBHash()
    {
        const string password = "LegacySecret!123";
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithSalt(salt)
            .WithIterations(3)
            .WithMemoryAsKB(65536)
            .WithParallelism(1)
            .Build();
        var generator = new Argon2BytesGenerator();
        generator.Init(parameters);
        byte[] derived = new byte[32];
        generator.GenerateBytes(Encoding.UTF8.GetBytes(password), derived, 0, derived.Length);
        string legacyHash = $"$argon2id$v=19$m=65536,t=3,p=1${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";

        using var hasher = new PasswordHasher();
        hasher.VerifyPassword(password, legacyHash).Should().BeTrue();
        hasher.VerifyPassword("WrongLegacy!123", legacyHash).Should().BeFalse();
    }

    /// <summary>
    /// [UT_HASH_003_VerifyPassword_RejectsOutOfBoundsParameters_WithoutOom] 異常な m/t/p パラメーターを含むハッシュ文字列を例外やメモリ枯渇なく拒否することを確認します。
    /// </summary>
    /// <param name="paramSegment">検証対象の PHC パラメーター節。</param>
    [Theory]
    [InlineData("m=10000000,t=2,p=1")]
    [InlineData("m=0,t=2,p=1")]
    [InlineData("m=-1,t=2,p=1")]
    [InlineData("m=19456,t=999,p=1")]
    [InlineData("m=19456,t=0,p=1")]
    [InlineData("m=19456,t=2,p=99")]
    [InlineData("m=abc,t=2,p=1")]
    [InlineData("m=19456,t=2")]
    public void UT_HASH_003_VerifyPassword_RejectsOutOfBoundsParameters_WithoutOom(string paramSegment)
    {
        string saltB64 = Convert.ToBase64String(new byte[16]);
        string hashB64 = Convert.ToBase64String(new byte[32]);
        string malformed = $"$argon2id$v=19${paramSegment}${saltB64}${hashB64}";

        using var hasher = new PasswordHasher();
        hasher.VerifyPassword("ValidPass!2026", malformed).Should().BeFalse();
    }

    /// <summary>
    /// [UT_HASH_004_ConcurrentDerivations_AreBoundedByMaxConcurrency] 並列の VerifyPassword および VerifyDummyPassword が指定した最大同時実行数以下に制限されることを確認します。
    /// </summary>
    [Fact]
    public async Task UT_HASH_004_ConcurrentDerivations_AreBoundedByMaxConcurrency()
    {
        using var hasher = new PasswordHasher(maxConcurrency: 2);
        string encoded = hasher.HashPassword("ConcurrentPass!2026");

        var tasks = new List<Task<bool>>(capacity: 16);
        for (int i = 0; i < 16; i++)
        {
            int idx = i;
            tasks.Add(Task.Run(() =>
            {
                if (idx % 2 == 0)
                {
                    return hasher.VerifyPassword("ConcurrentPass!2026", encoded);
                }

                hasher.VerifyDummyPassword("non-existent-user-probe");
                return true;
            }));
        }

        bool[] results = await Task.WhenAll(tasks);
        results.Should().AllSatisfy(r => r.Should().BeTrue());
        hasher.PeakActiveDerivations.Should().BeInRange(1, 2);
    }

    /// <summary>
    /// [UT_HASH_005_DefaultMaxConcurrency_IsClampedBetween2And4] 既定の最大同時実行数が 2〜4 の範囲に収まることを確認します。
    /// </summary>
    [Fact]
    public void UT_HASH_005_DefaultMaxConcurrency_IsClampedBetween2And4()
    {
        PasswordHasher.DefaultMaxConcurrency.Should().BeInRange(2, 4);
    }
}

