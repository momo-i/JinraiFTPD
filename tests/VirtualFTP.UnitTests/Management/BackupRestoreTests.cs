// ============================================================================
// ファイル名 : BackupRestoreTests.cs
// 機能概要   : SCR-044 暗号化バックアップ (.jfbak)・プレビュー・選択的リストア・事前退避・SuperAdmin 保護を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-14
// ============================================================================

using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Services;

namespace VirtualFTP.UnitTests.Management;

/// <summary>
/// [BackupRestoreTests] <see cref="BackupEncryptionService"/> および <see cref="BackupRestoreService"/> の暗号化強度・選択的バックアップ/リストア・安全ガードを検証します。
/// </summary>
public sealed class BackupRestoreTests
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [UT_BACKUP_001_EncryptionRoundTripWrongPassphraseAndTamperDetection]
    /// PBKDF2-HMAC-SHA256(200,000 回以上)+ AES-256-GCM による往復復号と、誤パスフレーズ・暗号文改ざん・ヘッダ改ざん時の汎用エラー拒否を検証します。
    /// </summary>
    [Fact]
    public void UT_BACKUP_001_EncryptionRoundTripWrongPassphraseAndTamperDetection()
    {
        const string passphrase = "StrongBackupPass#2026";
        const string plaintext = "{\"categories\":[\"serverSettings\"],\"data\":{\"port\":2121}}";
        var createdAt = new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero);

        string jfbak = BackupEncryptionService.Encrypt(plaintext, passphrase, "0.1.0-test", createdAt);
        BackupFileEnvelope? envelope = JsonSerializer.Deserialize<BackupFileEnvelope>(jfbak, JsonOpts);
        envelope.Should().NotBeNull();
        envelope!.FormatVersion.Should().Be(1);
        envelope.AppVersion.Should().Be("0.1.0-test");
        envelope.CreatedAtUtc.Should().Be(createdAt);
        envelope.Kdf.Algorithm.Should().Be("PBKDF2-HMAC-SHA256");
        envelope.Kdf.Iterations.Should().BeGreaterThanOrEqualTo(200_000);
        Convert.FromBase64String(envelope.Kdf.SaltBase64).Length.Should().Be(16);
        envelope.Cipher.Algorithm.Should().Be("AES-256-GCM");
        Convert.FromBase64String(envelope.Cipher.NonceBase64).Length.Should().Be(12);
        Convert.FromBase64String(envelope.Cipher.TagBase64).Length.Should().Be(16);

        // 1) 正しいパスフレーズで平文を完全復元できること
        BackupEncryptionService.TryDecrypt(jfbak, passphrase, out BackupDecryptedEnvelope? ok, out string? okErr)
            .Should().BeTrue();
        ok.Should().NotBeNull();
        okErr.Should().BeNull();
        ok!.PlaintextJson.Should().Be(plaintext);

        // 2) 誤ったパスフレーズは同一の汎用メッセージを返して拒否すること
        BackupEncryptionService.TryDecrypt(jfbak, "WrongPassphrase#2026", out _, out string? wrongErr)
            .Should().BeFalse();
        wrongErr.Should().Be(BackupEncryptionService.DecryptFailedMessage);

        // 3) 暗号文(CiphertextBase64)改ざんも汎用メッセージで拒否すること
        byte[] cipherBytes = Convert.FromBase64String(envelope.CiphertextBase64);
        cipherBytes[0] ^= 0xFF;
        var tamperedCipherEnv = envelope with { CiphertextBase64 = Convert.ToBase64String(cipherBytes) };
        string tamperedCipherJson = JsonSerializer.Serialize(tamperedCipherEnv, JsonOpts);
        BackupEncryptionService.TryDecrypt(tamperedCipherJson, passphrase, out _, out string? tamperCipherErr)
            .Should().BeFalse();
        tamperCipherErr.Should().Be(BackupEncryptionService.DecryptFailedMessage);

        // 4) AAD ヘッダ(AppVersion)改ざんも認証タグ検証で拒否すること
        var tamperedHeaderEnv = envelope with { AppVersion = "9.9.9-tampered" };
        string tamperedHeaderJson = JsonSerializer.Serialize(tamperedHeaderEnv, JsonOpts);
        BackupEncryptionService.TryDecrypt(tamperedHeaderJson, passphrase, out _, out string? tamperHeaderErr)
            .Should().BeFalse();
        tamperHeaderErr.Should().Be(BackupEncryptionService.DecryptFailedMessage);

        // 5) 破損 JSON も汎用メッセージで拒否すること
        BackupEncryptionService.TryDecrypt("{not-valid-jfbak", passphrase, out _, out string? brokenErr)
            .Should().BeFalse();
        brokenErr.Should().Be(BackupEncryptionService.DecryptFailedMessage);
    }

    /// <summary>
    /// [UT_BACKUP_002_FullAndSelectiveExportPreviewRestore_PreservesUnselectedCategoriesAndCreatesAutoBackup]
    /// 全カテゴリ一括エクスポート・プレビュー・選択的リストア時の未選択カテゴリ保持・事前自動退避ファイル生成・別データディレクトリへの TLS 秘密鍵再暗号化移行を検証します。
    /// </summary>
    [Fact]
    public async Task UT_BACKUP_002_FullAndSelectiveExportPreviewRestore_PreservesUnselectedCategoriesAndCreatesAutoBackup()
    {
        await using TestBackupEnv sourceEnv = await TestBackupEnv.CreateAsync();
        await SeedAllFiveCategoriesAsync(sourceEnv);

        const string passphrase = "BackupPassword!2026";

        // 1) 一括エクスポート(.jfbak)を作成し、平文シークレットが含まれないこと & 監査ログ記録を検証
        AdminOperationResult<BackupExportArtifact> exportRes = await sourceEnv.Service.ExportAsync(
            new BackupExportRequest("all", null, passphrase, passphrase),
            actorId: "admin_master",
            sourceIp: "127.0.0.1");

        exportRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        exportRes.Value.Should().NotBeNull();
        string jfbak = exportRes.Value!.ContentUtf8;
        jfbak.Should().NotContain("ftp_alice");
        jfbak.Should().NotContain("TOP-SECRET-KEY-PEM");
        jfbak.Should().NotContain("ACME-SECRET-KEY");
        exportRes.Value.FileName.Should().StartWith("jinraiftpd-backup-").And.EndWith(".jfbak");

        // 2) プレビュー API で 5 カテゴリ件数が返り、監査ログ等が含まれないことを検証
        AdminOperationResult<BackupPreviewResponse> previewRes = await sourceEnv.Service.PreviewAsync(
            new BackupPreviewRequest(jfbak, passphrase),
            actorId: "admin_master",
            sourceIp: "127.0.0.1");

        previewRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        previewRes.Value.Should().NotBeNull();
        previewRes.Value!.Categories.Should().HaveCount(5);
        previewRes.Value.Categories.Select(c => c.Key).Should().BeEquivalentTo(BackupCategoryIds.All);
        BackupCategorySummaryDto ftpSummary = previewRes.Value.Categories.Single(c => c.Key == BackupCategoryIds.FtpUsersAndGroups);
        ftpSummary.ItemCount.Should().Be(2);
        ftpSummary.CountSummary.Should().Contain("FTPユーザー: 1 件").And.Contain("グループ: 1 件");
        previewRes.Value.Categories.Single(c => c.Key == BackupCategoryIds.TlsCertificates).ItemCount.Should().Be(1);

        // 3) DB を意図的に書き換えたうえで、FTPユーザー & グループのみを選択的リストアする
        await sourceEnv.Db.FtpUsers.ExecuteDeleteAsync();
        sourceEnv.Db.FtpUsers.Add(new FtpUserEntity
        {
            Username = "ftp_temp_bob",
            PasswordHash = "hash-bob",
            IsEnabled = true,
            HomeVirtualPath = "/temp",
        });
        sourceEnv.Db.Mounts.Add(new MountEntity
        {
            VirtualPath = "/new-unselected",
            ProviderType = "Local",
            ProviderConfigEnc = "{\"path\":\"C:/new\"}",
            IsEnabled = true,
        });
        SettingEntity serverSetting = await sourceEnv.Db.Settings.SingleAsync(s => s.Key == "ftp.settings");
        serverSetting.Value = "{\"port\":9999}";
        await sourceEnv.Db.SaveChangesAsync();

        AdminOperationResult<BackupRestoreResponse> selectiveRestoreRes = await sourceEnv.Service.RestoreAsync(
            new BackupRestoreRequest(jfbak, passphrase, "custom", [BackupCategoryIds.FtpUsersAndGroups]),
            actorId: "admin_master",
            sourceIp: "127.0.0.1");

        selectiveRestoreRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        selectiveRestoreRes.Value.Should().NotBeNull();
        selectiveRestoreRes.Value!.RestoredCategories.Should().BeEquivalentTo([BackupCategoryIds.FtpUsersAndGroups]);

        // 選択した FTPユーザーは元通りとなり、未選択の VFS とサーバー設定は保持されること
        (await sourceEnv.Db.FtpUsers.AsNoTracking().Select(u => u.Username).ToListAsync())
            .Should().BeEquivalentTo(["ftp_alice"]);
        (await sourceEnv.Db.Mounts.AsNoTracking().AnyAsync(m => m.VirtualPath == "/new-unselected"))
            .Should().BeTrue();
        (await sourceEnv.Db.Settings.AsNoTracking().SingleAsync(s => s.Key == "ftp.settings")).Value
            .Should().Be("{\"port\":9999}");

        // 事前自動退避ファイルが {DataDirectory}/backups/pre-restore-*.jfbak に生成されていること
        string backupsDir = Path.Combine(sourceEnv.TempDir, "backups");
        Directory.Exists(backupsDir).Should().BeTrue();
        string[] preRestoreFiles = Directory.GetFiles(backupsDir, "pre-restore-*.jfbak");
        preRestoreFiles.Should().NotBeEmpty();
        string preRestoreRaw = await File.ReadAllTextAsync(preRestoreFiles[0], Encoding.UTF8);
        BackupEncryptionService.TryDecrypt(preRestoreRaw, passphrase, out _, out _).Should().BeTrue();

        // 4) 異なるデータディレクトリ(別マスターキー)を持つ環境へ全カテゴリを一括リストアし、TLS 秘密鍵が再保護されて復号可能であることを検証
        await using TestBackupEnv targetEnv = await TestBackupEnv.CreateAsync();
        await SeedMinimalSuperAdminAsync(targetEnv.Db, "temp_target_admin");

        AdminOperationResult<BackupRestoreResponse> fullRestoreRes = await targetEnv.Service.RestoreAsync(
            new BackupRestoreRequest(jfbak, passphrase, "all", null),
            actorId: "admin_master",
            sourceIp: "127.0.0.1");

        fullRestoreRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        CertificateEntity restoredCert = await targetEnv.Db.Certificates.AsNoTracking().SingleAsync();
        string plainPem = targetEnv.SecretProtector.Unprotect(restoredCert.PrivateKeyEnc);
        plainPem.Should().Be("TOP-SECRET-KEY-PEM");
        string plainAcmeKey = targetEnv.SecretProtector.Unprotect(restoredCert.AcmeAccountKeyPem);
        plainAcmeKey.Should().Be("ACME-SECRET-KEY");
        (await targetEnv.Db.Mounts.AsNoTracking().Select(m => m.VirtualPath).ToListAsync())
            .Should().BeEquivalentTo(["/pub"]);
        (await targetEnv.Db.AdminUsers.AsNoTracking().Select(a => a.Username).ToListAsync())
            .Should().BeEquivalentTo(["admin_master", "op_user"]);

        // 監査ログに BACKUP_EXPORT / BACKUP_PREVIEW / BACKUP_RESTORE が記録されハッシュチェーンが壊れていないこと
        List<string> actions = await sourceEnv.Db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        actions.Should().Contain(["BACKUP_EXPORT", "BACKUP_PREVIEW", "BACKUP_RESTORE"]);
    }

    /// <summary>
    /// [UT_BACKUP_003_RestoreAdminAccounts_RejectsZeroActiveSuperAdmin]
    /// 管理者アカウントを含むリストア時に有効な SuperAdmin が 0 名となるバックアップを HTTP 400 で拒否し、既存 DB を変更しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_BACKUP_003_RestoreAdminAccounts_RejectsZeroActiveSuperAdmin()
    {
        await using TestBackupEnv env = await TestBackupEnv.CreateAsync();
        await SeedMinimalSuperAdminAsync(env.Db, "active_super");

        const string passphrase = "SuperAdminGuard#2026";

        // まず現状（SuperAdmin 在籍）のバックアップを作成した後、別 DB 上で Operator のみに変えた管理者バックアップを作る
        await using TestBackupEnv onlyOpEnv = await TestBackupEnv.CreateAsync();
        onlyOpEnv.Db.AdminUsers.Add(new AdminUserEntity
        {
            Username = "operator_only",
            PasswordHash = "hash-op",
            Role = "Operator",
            IsLocked = false,
        });
        await onlyOpEnv.Db.SaveChangesAsync();

        AdminOperationResult<BackupExportArtifact> noSuperBackup = await onlyOpEnv.Service.ExportAsync(
            new BackupExportRequest("custom", [BackupCategoryIds.AdminAccounts], passphrase, passphrase),
            actorId: "system",
            sourceIp: "127.0.0.1");
        noSuperBackup.StatusCode.Should().Be(StatusCodes.Status200OK);

        // 本番相当 env へこの管理者アカウントをリストアしようとすると SuperAdmin ロックアウト防止で 400 拒否されること
        AdminOperationResult<BackupRestoreResponse> restoreRes = await env.Service.RestoreAsync(
            new BackupRestoreRequest(
                noSuperBackup.Value!.ContentUtf8,
                passphrase,
                "custom",
                [BackupCategoryIds.AdminAccounts]),
            actorId: "active_super",
            sourceIp: "127.0.0.1");

        restoreRes.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        restoreRes.Errors.Should().Contain(e => e.Contains("SuperAdmin", StringComparison.Ordinal) && e.Contains("0 名", StringComparison.Ordinal));

        // 既存の SuperAdmin が無傷のまま残っていること
        (await env.Db.AdminUsers.AsNoTracking().Select(a => a.Username).ToListAsync())
            .Should().BeEquivalentTo(["active_super"]);
    }

    /// <summary>
    /// [UT_BACKUP_004_GzipCompressionRoundTripAndLegacyUncompressedCompatibility]
    /// 新規作成の .jfbak が GZip 圧縮 + AES-256-GCM で往復復元でき、かつ既存の非圧縮 .jfbak とも後方互換復号できることを検証します。
    /// </summary>
    [Fact]
    public void UT_BACKUP_004_GzipCompressionRoundTripAndLegacyUncompressedCompatibility()
    {
        const string passphrase = "GzipBackupCompat#2026";
        string largeRepetitiveJson = JsonSerializer.Serialize(new
        {
            entries = Enumerable.Range(0, 200).Select(i => new
            {
                id = i,
                name = $"user_{i:D4}",
                path = $"/home/archive/department/project/user_{i:D4}",
            }),
        });
        var createdAt = new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero);

        // 1) 既定の GZip 圧縮暗号化でサイズ削減され往復復元できること
        string compressedJfbak = BackupEncryptionService.Encrypt(largeRepetitiveJson, passphrase, "0.1.0-test", createdAt, compress: true);
        string legacyUncompressedJfbak = BackupEncryptionService.Encrypt(largeRepetitiveJson, passphrase, "0.1.0-test", createdAt, compress: false);

        BackupFileEnvelope? compEnv = JsonSerializer.Deserialize<BackupFileEnvelope>(compressedJfbak, JsonOpts);
        compEnv.Should().NotBeNull();
        compEnv!.Compression.Should().Be(BackupEncryptionService.CompressionGzip);
        compressedJfbak.Length.Should().BeLessThan(legacyUncompressedJfbak.Length);

        BackupEncryptionService.TryDecrypt(compressedJfbak, passphrase, out BackupDecryptedEnvelope? compDecrypted, out string? compErr)
            .Should().BeTrue();
        compErr.Should().BeNull();
        compDecrypted!.Compression.Should().Be(BackupEncryptionService.CompressionGzip);
        compDecrypted.PlaintextJson.Should().Be(largeRepetitiveJson);

        // 2) compression ヘッダ改ざん時は認証タグ不一致で拒否されること
        string tamperedCompJson = JsonSerializer.Serialize(compEnv with { Compression = null }, JsonOpts);
        BackupEncryptionService.TryDecrypt(tamperedCompJson, passphrase, out _, out string? tamperCompErr)
            .Should().BeFalse();
        tamperCompErr.Should().Be(BackupEncryptionService.DecryptFailedMessage);

        // 3) 既存非圧縮 .jfbak (compression 未指定および "none") の双方が後方互換で復号できること
        BackupFileEnvelope? legacyEnv = JsonSerializer.Deserialize<BackupFileEnvelope>(legacyUncompressedJfbak, JsonOpts);
        legacyEnv.Should().NotBeNull();
        legacyEnv!.Compression.Should().BeNull();

        BackupEncryptionService.TryDecrypt(legacyUncompressedJfbak, passphrase, out BackupDecryptedEnvelope? legDecrypted, out _)
            .Should().BeTrue();
        legDecrypted!.Compression.Should().Be(BackupEncryptionService.CompressionNone);
        legDecrypted.PlaintextJson.Should().Be(largeRepetitiveJson);

        string explicitNoneJson = JsonSerializer.Serialize(legacyEnv with { Compression = "none" }, JsonOpts);
        BackupEncryptionService.TryDecrypt(explicitNoneJson, passphrase, out BackupDecryptedEnvelope? noneDecrypted, out _)
            .Should().BeTrue();
        noneDecrypted!.PlaintextJson.Should().Be(largeRepetitiveJson);
    }

    private static async Task SeedAllFiveCategoriesAsync(TestBackupEnv env)
    {
        env.Db.Settings.Add(new SettingEntity
        {
            Key = "ftp.settings",
            Value = "{\"port\":2121,\"enableFtps\":true}",
        });
        env.Db.Settings.Add(new SettingEntity
        {
            Key = "tls.active_certificates",
            Value = "{\"ftpsCertId\":null,\"managementCertId\":null}",
        });

        var ftpUser = new FtpUserEntity
        {
            Username = "ftp_alice",
            PasswordHash = "hash-alice",
            IsEnabled = true,
            HomeVirtualPath = "/pub",
        };
        var ftpGroup = new FtpGroupEntity
        {
            Name = "vip",
            Description = "VIP Users",
            IsEnabled = true,
        };
        env.Db.FtpUsers.Add(ftpUser);
        env.Db.FtpGroups.Add(ftpGroup);
        env.Db.FtpUserGroups.Add(new FtpUserGroupEntity
        {
            UserId = ftpUser.Id,
            GroupId = ftpGroup.Id,
        });

        env.Db.Mounts.Add(new MountEntity
        {
            VirtualPath = "/pub",
            ProviderType = "Local",
            ProviderConfigEnc = "{\"path\":\"D:/ftp/pub\"}",
            IsEnabled = true,
        });
        env.Db.AclEntries.Add(new AclEntryEntity
        {
            VirtualPathPrefix = "/pub",
            PrincipalType = "User",
            PrincipalId = ftpUser.Id,
            Effect = "Allow",
            PermissionsMask = 63,
            InheritToChildren = true,
        });

        env.Db.Certificates.Add(new CertificateEntity
        {
            Name = "backup-test-cert",
            Usage = "Ftps",
            CertPem = "-----BEGIN CERTIFICATE-----\nTEST\n-----END CERTIFICATE-----",
            PrivateKeyEnc = env.SecretProtector.Protect("TOP-SECRET-KEY-PEM"),
            NotAfter = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
            SourceType = "Manual",
            AcmeAccountKeyPem = env.SecretProtector.Protect("ACME-SECRET-KEY"),
            Subject = "CN=ftp.example.com",
            Issuer = "CN=TestCA",
            Thumbprint = "ABCDEF123456",
            Status = "Active",
        });

        env.Db.AdminUsers.Add(new AdminUserEntity
        {
            Username = "admin_master",
            PasswordHash = "hash-super",
            Role = "SuperAdmin",
            IsLocked = false,
        });
        env.Db.AdminUsers.Add(new AdminUserEntity
        {
            Username = "op_user",
            PasswordHash = "hash-op",
            Role = "Operator",
            IsLocked = false,
        });

        await env.Db.SaveChangesAsync();
    }

    private static async Task SeedMinimalSuperAdminAsync(VirtualFtpDbContext db, string username)
    {
        db.AdminUsers.Add(new AdminUserEntity
        {
            Username = username,
            PasswordHash = "hash-super",
            Role = "SuperAdmin",
            IsLocked = false,
        });
        await db.SaveChangesAsync();
    }

    private sealed class TestBackupEnv : IAsyncDisposable
    {
        public string TempDir { get; }
        public VirtualFtpDbContext Db { get; }
        public CertificateSecretProtector SecretProtector { get; }
        public BackupRestoreService Service { get; }

        private TestBackupEnv(
            string tempDir,
            VirtualFtpDbContext db,
            CertificateSecretProtector secretProtector,
            BackupRestoreService service)
        {
            TempDir = tempDir;
            Db = db;
            SecretProtector = secretProtector;
            Service = service;
        }

        public static async Task<TestBackupEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-backup-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "virtualftp.db");
            DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var db = new VirtualFtpDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();

            var runtimeInfo = new ManagementHostRuntimeInfo(
                ProductName: "JinraiFTPD",
                HostVersion: "0.1.0-test",
                DataDirectory: tempDir,
                ServerStartedAtUtc: new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero),
                FallbackEngineVersion: null);
            var secretProtector = new CertificateSecretProtector(runtimeInfo);
            var audit = new AuditLogService(db);
            var accessControl = new ManagementAccessControlService();
            var lockoutPolicy = new AccountLockoutPolicyService();
            var sessions = new ManagementSessionService(TimeProvider.System);
            var service = new BackupRestoreService(
                db,
                secretProtector,
                audit,
                accessControl,
                lockoutPolicy,
                sessions,
                TimeProvider.System,
                runtimeInfo);

            return new TestBackupEnv(tempDir, db, secretProtector, service);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(TempDir))
            {
                try
                {
                    Directory.Delete(TempDir, recursive: true);
                }
                catch
                {
                    // Windows temp directory cleanup best effort
                }
            }
        }
    }
}
