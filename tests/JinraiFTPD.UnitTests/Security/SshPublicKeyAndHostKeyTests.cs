// ============================================================================
// ファイル名 : SshPublicKeyAndHostKeyTests.cs
// 機能概要   : SshPublicKeyHelper・SshHostKeyService・ServerSettingsValidator(SFTP) の単体テスト群
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-30
// ============================================================================

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.UnitTests.Security;

/// <summary>
/// [SshPublicKeyAndHostKeyTests] OpenSSH 公開鍵パース・フィンガープリント・SSH ホスト鍵管理・SFTP 設定検証を網羅検証します。
/// </summary>
public sealed class SshPublicKeyAndHostKeyTests
{
    private const string SampleEd25519KeyLine = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl test@example.com";

    /// <summary>
    /// [UT_SFTP_KEY_001_Ed25519ParsesAndMatchesOpenSshFingerprint] Ed25519 公開鍵の正常パースと OpenSSH 準拠 SHA256 フィンガープリント一致を検証します。
    /// </summary>
    [Fact]
    public void UT_SFTP_KEY_001_Ed25519ParsesAndMatchesOpenSshFingerprint()
    {
        bool ok = SshPublicKeyHelper.TryParse(SampleEd25519KeyLine, out ParsedSshPublicKey? parsed, out string? error);

        ok.Should().BeTrue(error);
        parsed.Should().NotBeNull();
        parsed!.Algorithm.Should().Be("ssh-ed25519");
        parsed.KeyBits.Should().Be(256);
        parsed.Comment.Should().Be("test@example.com");

        string expectedFp = "SHA256:" + Convert.ToBase64String(SHA256.HashData(parsed.KeyBlob)).TrimEnd('=');
        parsed.FingerprintSha256.Should().Be(expectedFp);
        parsed.NormalizedOpenSsh.Should().Be(SampleEd25519KeyLine);
    }

    /// <summary>
    /// [UT_SFTP_KEY_002_EcdsaNistCurvesParseAndFormatCorrectly] ECDSA NIST P-256 / P-384 / P-521 公開鍵の生成・パース・フィンガープリントを検証します。
    /// </summary>
    [Theory]
    [InlineData("nistp256", "ecdsa-sha2-nistp256", 256)]
    [InlineData("nistp384", "ecdsa-sha2-nistp384", 384)]
    [InlineData("nistp521", "ecdsa-sha2-nistp521", 521)]
    public void UT_SFTP_KEY_002_EcdsaNistCurvesParseAndFormatCorrectly(string curveName, string expectedAlg, int expectedBits)
    {
        ECCurve curve = curveName switch
        {
            "nistp256" => ECCurve.NamedCurves.nistP256,
            "nistp384" => ECCurve.NamedCurves.nistP384,
            "nistp521" => ECCurve.NamedCurves.nistP521,
            _ => throw new ArgumentOutOfRangeException(nameof(curveName)),
        };

        using var ecdsa = ECDsa.Create(curve);
        ParsedSshPublicKey formatted = SshPublicKeyHelper.FormatEcdsaPublicKey(ecdsa, "host-comment");

        bool ok = SshPublicKeyHelper.TryParse(formatted.NormalizedOpenSsh, out ParsedSshPublicKey? parsed, out string? error);
        ok.Should().BeTrue(error);
        parsed.Should().NotBeNull();
        parsed!.Algorithm.Should().Be(expectedAlg);
        parsed.KeyBits.Should().Be(expectedBits);
        parsed.FingerprintSha256.Should().Be(formatted.FingerprintSha256);
        parsed.Comment.Should().Be("host-comment");
    }

    /// <summary>
    /// [UT_SFTP_KEY_003_RsaAccepts2048And4096AndRejects1024] RSA 2048 / 4096 bit を許可し、1024 bit を拒否することを検証します。
    /// </summary>
    [Fact]
    public void UT_SFTP_KEY_003_RsaAccepts2048And4096AndRejects1024()
    {
        string rsa2048 = BuildRsaOpenSsh(2048, "rsa2048");
        SshPublicKeyHelper.TryParse(rsa2048, out ParsedSshPublicKey? p2048, out string? e2048).Should().BeTrue(e2048);
        p2048!.Algorithm.Should().Be("ssh-rsa");
        p2048.KeyBits.Should().Be(2048);

        string rsa4096 = BuildRsaOpenSsh(4096, "rsa4096");
        SshPublicKeyHelper.TryParse(rsa4096, out ParsedSshPublicKey? p4096, out string? e4096).Should().BeTrue(e4096);
        p4096!.Algorithm.Should().Be("ssh-rsa");
        p4096.KeyBits.Should().Be(4096);

        string rsa1024 = BuildRsaOpenSsh(1024, "rsa1024");
        SshPublicKeyHelper.TryParse(rsa1024, out ParsedSshPublicKey? p1024, out string? e1024).Should().BeFalse();
        p1024.Should().BeNull();
        e1024.Should().Contain("2048");
    }

    /// <summary>
    /// [UT_SFTP_KEY_004_RejectsInvalidKeysDsaOptionsMultilineAndTrailingBytes] 非推奨アルゴリズム・オプション前置・複数行・不正 Base64・末尾余剰バイトを拒否することを検証します。
    /// </summary>
    [Fact]
    public void UT_SFTP_KEY_004_RejectsInvalidKeysDsaOptionsMultilineAndTrailingBytes()
    {
        string dsaBlob = Convert.ToBase64String(BuildWireString(Encoding.ASCII.GetBytes("ssh-dss")));
        string edBlobWithTrailing = Convert.ToBase64String(
            Concat(
                BuildWireString(Encoding.ASCII.GetBytes("ssh-ed25519")),
                BuildWireString(new byte[32]),
                [0x00]));
        string edShort = Convert.ToBase64String(
            Concat(
                BuildWireString(Encoding.ASCII.GetBytes("ssh-ed25519")),
                BuildWireString(new byte[31])));

        string[] invalidInputs =
        [
            "",
            "   ",
            $"ssh-dss {dsaBlob} legacy",
            $"command=\"/bin/sh\" {SampleEd25519KeyLine}",
            $"{SampleEd25519KeyLine}\n{SampleEd25519KeyLine}",
            $"{SampleEd25519KeyLine}\r\n",
            "ssh-ed25519 not-valid-base64!!!",
            $"ssh-ed25519 {edBlobWithTrailing}",
            $"ssh-ed25519 {edShort}",
            "ssh-ed25519 " + new string('A', SshPublicKeyHelper.MaxOpenSshLineLength),
        ];

        foreach (string input in invalidInputs)
        {
            SshPublicKeyHelper.TryParse(input, out ParsedSshPublicKey? parsed, out string? error)
                .Should().BeFalse($"不正な入力は拒否されるべきです: {input[..Math.Min(40, input.Length)]}");
            parsed.Should().BeNull();
            error.Should().NotBeNullOrWhiteSpace();
        }
    }

    /// <summary>
    /// [UT_SFTP_HOSTKEY_001_AutoGenerateEncryptPersistReloadAndRotate] ECDSA P-256 自動生成・暗号化保存・再ロード一致・ローテーション・外部登録を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SFTP_HOSTKEY_001_AutoGenerateEncryptPersistReloadAndRotate()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "jinrai-sshkey-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string dbPath = Path.Combine(tempDir, "test.db");
            var services = new ServiceCollection();
            services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, $"Data Source={dbPath}"));
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "1.4.5", tempDir, DateTimeOffset.UtcNow);
            services.AddSingleton(runtimeInfo);
            services.AddSingleton<CertificateSecretProtector>();
            services.AddSingleton<SshHostKeyService>();

            using ServiceProvider sp = services.BuildServiceProvider();
            using (IServiceScope initScope = sp.CreateScope())
            {
                var db = initScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            SshHostKeyService svc = sp.GetRequiredService<SshHostKeyService>();
            SshHostKeyDto created = await svc.EnsureActiveHostKeyAsync();
            created.Algorithm.Should().Be("ssh-ed25519");
            created.PublicKeyOpenSsh.Should().StartWith("ssh-ed25519 ");
            created.FingerprintSha256.Should().StartWith("SHA256:");
            created.IsActive.Should().BeTrue();

            // DB 上に平文秘密鍵が保存されていないことを確認
            using (IServiceScope checkScope = sp.CreateScope())
            {
                var db = checkScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                SshHostKeyEntity row = await db.SshHostKeys.SingleAsync();
                row.EncryptedPrivateKeyPem.Should().StartWith("enc:v1:");
                row.EncryptedPrivateKeyPem.Should().NotContain("BEGIN PRIVATE KEY");
            }

            // 再ロードで同一鍵が取得されること
            SshHostKeyDto reloaded = await svc.EnsureActiveHostKeyAsync();
            reloaded.Id.Should().Be(created.Id);
            reloaded.FingerprintSha256.Should().Be(created.FingerprintSha256);
            svc.GetActiveHostKeys().Should().ContainSingle(k => k.FingerprintSha256 == created.FingerprintSha256 && k.PrivateKeyPem.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal));

            // ローテーションで旧鍵が無効化され、新鍵（既定 ssh-ed25519 および ecdsa-sha2-nistp256 指定）が有効になること
            SshHostKeyDto rotated = await svc.RotateHostKeyAsync();
            rotated.Id.Should().NotBe(created.Id);
            rotated.Algorithm.Should().Be("ssh-ed25519");
            rotated.FingerprintSha256.Should().NotBe(created.FingerprintSha256);
            rotated.IsActive.Should().BeTrue();
            svc.GetActiveHostKeys().Should().ContainSingle(k => k.FingerprintSha256 == rotated.FingerprintSha256);

            // 明示指定での ecdsa-sha2-nistp256 ローテーション、および既存 ECDSA 鍵が EnsureActiveHostKeyAsync で上書きされないこと
            SshHostKeyDto rotatedEcdsa = await svc.RotateHostKeyAsync("ecdsa-sha2-nistp256");
            rotatedEcdsa.Algorithm.Should().Be("ecdsa-sha2-nistp256");
            rotatedEcdsa.IsActive.Should().BeTrue();
            SshHostKeyDto preservedEcdsa = await svc.EnsureActiveHostKeyAsync();
            preservedEcdsa.Id.Should().Be(rotatedEcdsa.Id);
            preservedEcdsa.Algorithm.Should().Be("ecdsa-sha2-nistp256");

            // 未対応アルゴリズム指定は ArgumentException
            Func<Task> invalidAct = () => svc.RotateHostKeyAsync("ssh-rsa");
            await invalidAct.Should().ThrowAsync<ArgumentException>();

            using (IServiceScope afterRotateScope = sp.CreateScope())
            {
                var db = afterRotateScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                List<SshHostKeyEntity> rows = await db.SshHostKeys.ToListAsync();
                rows.Should().HaveCount(3);
                rows.Single(r => r.Id == created.Id).IsActive.Should().BeFalse();
                rows.Single(r => r.Id == rotated.Id).IsActive.Should().BeFalse();
                rows.Single(r => r.Id == rotatedEcdsa.Id).IsActive.Should().BeTrue();
            }

            // 外部生成済み鍵の暗号化登録
            SshHostKeyDto imported = await svc.RegisterHostKeyAsync(
                "ssh-ed25519",
                SampleEd25519KeyLine,
                "-----BEGIN PRIVATE KEY-----\nTEST_ED25519_PLACEHOLDER\n-----END PRIVATE KEY-----");
            imported.Algorithm.Should().Be("ssh-ed25519");
            svc.GetActiveHostKeys().Should().HaveCount(2);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure on Windows file lock
            }
        }
    }

    /// <summary>
    /// [UT_SFTP_SETTINGS_001_ValidatorChecksPortsAuthFlagsAndBanner] SFTP 設定のポート重複・認証全無効・矛盾設定・バナー検証をテストします。
    /// </summary>
    [Fact]
    public void UT_SFTP_SETTINGS_001_ValidatorChecksPortsAuthFlagsAndBanner()
    {
        var validator = new ServerSettingsValidator();

        ServerSettingsUpdateRequest BaseValid() => new(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10,
            SftpEnabled: true,
            SftpPort: 2222,
            SftpAllowPasswordAuth: true,
            SftpAllowPublicKeyAuth: true,
            SftpRequirePublicKey: false,
            SftpBanner: "JinraiFTPD SFTP");

        validator.Validate(BaseValid()).IsValid.Should().BeTrue();

        // 有効な Explicit FTPS ポートとの重複は拒否
        validator.Validate(BaseValid() with { SftpPort = 21 }).IsValid.Should().BeFalse();
        // 有効な管理画面 HTTPS ポートとの重複は拒否
        validator.Validate(BaseValid() with { SftpPort = 8443 }).IsValid.Should().BeFalse();
        // 無効な Implicit FTPS ポートとの重複は許可
        validator.Validate(BaseValid() with { ImplicitFtpsEnabled = false, SftpPort = 990 }).IsValid.Should().BeTrue();
        // 認証方式全無効は拒否
        validator.Validate(BaseValid() with { SftpAllowPasswordAuth = false, SftpAllowPublicKeyAuth = false }).IsValid.Should().BeFalse();
        // 公開鍵必須なのに公開鍵認証無効の矛盾設定は拒否
        validator.Validate(BaseValid() with { SftpRequirePublicKey = true, SftpAllowPublicKeyAuth = false }).IsValid.Should().BeFalse();
        // バナー制御文字・長文超過は拒否
        validator.Validate(BaseValid() with { SftpBanner = "line1\nline2" }).IsValid.Should().BeFalse();
        validator.Validate(BaseValid() with { SftpBanner = new string('A', 257) }).IsValid.Should().BeFalse();
    }

    private static string BuildRsaOpenSsh(int keyBits, string comment)
    {
        using var rsa = RSA.Create(keyBits);
        RSAParameters p = rsa.ExportParameters(includePrivateParameters: false);
        byte[] blob = Concat(
            BuildWireString(Encoding.ASCII.GetBytes("ssh-rsa")),
            BuildWireMpint(p.Exponent!),
            BuildWireMpint(p.Modulus!));
        return $"ssh-rsa {Convert.ToBase64String(blob)} {comment}";
    }

    private static byte[] BuildWireString(byte[] data)
    {
        byte[] buf = new byte[4 + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0, 4), (uint)data.Length);
        data.CopyTo(buf.AsSpan(4));
        return buf;
    }

    private static byte[] BuildWireMpint(byte[] unsignedBigEndian)
    {
        int i = 0;
        while (i < unsignedBigEndian.Length - 1 && unsignedBigEndian[i] == 0)
        {
            i++;
        }

        ReadOnlySpan<byte> trimmed = unsignedBigEndian.AsSpan(i);
        bool needsLeadingZero = (trimmed[0] & 0x80) != 0;
        byte[] mpint = new byte[trimmed.Length + (needsLeadingZero ? 1 : 0)];
        trimmed.CopyTo(mpint.AsSpan(needsLeadingZero ? 1 : 0));
        return BuildWireString(mpint);
    }

    private static byte[] Concat(params byte[][] parts)
    {
        byte[] result = new byte[parts.Sum(p => p.Length)];
        int offset = 0;
        foreach (byte[] part in parts)
        {
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }
}

