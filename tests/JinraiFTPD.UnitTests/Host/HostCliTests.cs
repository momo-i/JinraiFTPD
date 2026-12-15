// ============================================================================
// ファイル名 : HostCliTests.cs
// 機能概要   : JinraiFTPD.Host CLI 引数パーサー（help / version / usage / --data-dir / admin reset-mfa）の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-15
// ============================================================================

using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Core;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.UnitTests.Host;

/// <summary>
/// <see cref="HostCli"/> および <see cref="AdminRecoveryCli"/> の CLI 引数解析・ヘルプ/バージョン出力・--data-dir 解決・MFA リセット動作を検証する単体テストクラスです。
/// </summary>
public sealed class HostCliTests
{
    /// <summary>
    /// [UT_CLI_001_NoArgsOrDataDirOnly_SelectsRunServerAndNormalizesRelativeDataDir] 引数なしおよび --data-dir のみ指定時にサーバー起動モードとなり相対パスが絶対パスへ正規化されることを検証します。
    /// </summary>
    [Fact]
    public void UT_CLI_001_NoArgsOrDataDirOnly_SelectsRunServerAndNormalizesRelativeDataDir()
    {
        HostCliParseResult noArgs = HostCli.Parse([]);
        noArgs.Mode.Should().Be(HostCliMode.RunServer);
        noArgs.DataDir.Should().BeNull();

        string baseDir = Path.Combine(Path.GetTempPath(), "jinrai-cli-base");
        HostCliParseResult onlyDataDir = HostCli.Parse(["--data-dir", "custom-data/node1"], baseDir);
        onlyDataDir.Mode.Should().Be(HostCliMode.RunServer);
        onlyDataDir.DataDir.Should().Be(Path.GetFullPath(Path.Combine("custom-data", "node1"), baseDir));

        HostCliParseResult equalsDataDir = HostCli.Parse([$"--data-dir={Path.Combine(baseDir, "abs-node")}"], baseDir);
        equalsDataDir.Mode.Should().Be(HostCliMode.RunServer);
        equalsDataDir.DataDir.Should().Be(Path.GetFullPath(Path.Combine(baseDir, "abs-node")));

        string connStr = HostCli.ApplyDataDirToSqliteConnectionString(
            DatabaseProvider.Sqlite,
            "Data Source=data/jinraiftpd.db",
            onlyDataDir.DataDir);
        var csb = new SqliteConnectionStringBuilder(connStr);
        csb.DataSource.Should().Be(Path.Combine(onlyDataDir.DataDir!, "jinraiftpd.db"));
    }

    /// <summary>
    /// [UT_CLI_002_HelpOptions_ReturnExitCode0AndSubcommandUsage] ルート help / -h / --help およびサブコマンド後ろの --help / -h が各 Usage を stdout へ出力し終了コード 0 を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(new[] { "help" }, HostCliHelpTopic.Root, "admin reset-mfa")]
    [InlineData(new[] { "-h" }, HostCliHelpTopic.Root, "--data-dir")]
    [InlineData(new[] { "--help" }, HostCliHelpTopic.Root, "JinraiFTPD.Host.exe")]
    [InlineData(new[] { "admin", "--help" }, HostCliHelpTopic.Admin, "reset-password")]
    [InlineData(new[] { "admin", "-h" }, HostCliHelpTopic.Admin, "reset-mfa")]
    [InlineData(new[] { "admin", "unlock", "--help" }, HostCliHelpTopic.AdminUnlock, "admin unlock --user")]
    [InlineData(new[] { "admin", "reset-password", "-h" }, HostCliHelpTopic.AdminResetPassword, "admin reset-password --user")]
    [InlineData(new[] { "admin", "reset-mfa", "--help" }, HostCliHelpTopic.AdminResetMfa, "admin reset-mfa --user")]
    [InlineData(new[] { "help", "admin", "reset-mfa" }, HostCliHelpTopic.AdminResetMfa, "--yes")]
    public async Task UT_CLI_002_HelpOptions_ReturnExitCode0AndSubcommandUsage(
        string[] args,
        HostCliHelpTopic expectedTopic,
        string expectedText)
    {
        HostCliParseResult parsed = HostCli.Parse(args);
        parsed.Mode.Should().Be(HostCliMode.Help);
        parsed.HelpTopic.Should().Be(expectedTopic);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await HostCli.ExecuteAsync(parsed, DatabaseProvider.Sqlite, "Data Source=:memory:", stdout: stdout, stderr: stderr);

        exitCode.Should().Be(0);
        stdout.ToString().Should().Contain(expectedText);
        stderr.ToString().Should().BeEmpty();
    }

    /// <summary>
    /// [UT_CLI_003_VersionOptions_ReturnExitCode0WithRuntimeAndEngineInfo] version / -v / --version がホスト・.NET・Rust エンジンのバージョン情報を表示し終了コード 0 を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData("version")]
    [InlineData("-v")]
    [InlineData("--version")]
    public async Task UT_CLI_003_VersionOptions_ReturnExitCode0WithRuntimeAndEngineInfo(string flag)
    {
        HostCliParseResult parsed = HostCli.Parse([flag]);
        parsed.Mode.Should().Be(HostCliMode.Version);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await HostCli.ExecuteAsync(
            parsed,
            DatabaseProvider.Sqlite,
            "Data Source=:memory:",
            engineVersionResolver: _ => "jinraiftpd-engine 0.1.0",
            stdout: stdout,
            stderr: stderr);

        exitCode.Should().Be(0);
        string output = stdout.ToString();
        output.Should().Contain("JinraiFTPD Host");
        output.Should().Contain(AppVersionInfo.Current);
        output.Should().Contain(".NET Runtime");
        output.Should().Contain("jinraiftpd-engine 0.1.0");
        stderr.ToString().Should().BeEmpty();
    }

    /// <summary>
    /// [UT_CLI_004_InvalidCommandsAndMissingRequiredArgs_WriteStderrUsageAndExit1] 必須引数不足・未知コマンド・平文パスワード指定・不正 --data-dir 時に stderr へエラーと Usage を出し終了コード 1 を返すことを検証します。
    /// </summary>
    [Theory]
    [InlineData(new[] { "unknown-cmd" }, "未知のコマンド", "Commands:")]
    [InlineData(new[] { "admin" }, "サブコマンドを指定", "Subcommands:")]
    [InlineData(new[] { "admin", "unknown" }, "未知の admin サブコマンド", "Subcommands:")]
    [InlineData(new[] { "admin", "unlock" }, "--user", "admin unlock --user")]
    [InlineData(new[] { "admin", "reset-password" }, "--user", "admin reset-password --user")]
    [InlineData(new[] { "admin", "reset-mfa" }, "--user", "admin reset-mfa --user")]
    [InlineData(new[] { "admin", "reset-password", "--user", "admin1", "--password", "Secret!123" }, "平文パスワードを渡すことは禁止", "admin reset-password --user")]
    [InlineData(new[] { "--data-dir" }, "--data-dir", "Usage:")]
    [InlineData(new[] { "admin", "unlock", "--user", "admin1", "--extra" }, "未知のオプション", "admin unlock --user")]
    public async Task UT_CLI_004_InvalidCommandsAndMissingRequiredArgs_WriteStderrUsageAndExit1(
        string[] args,
        string expectedErrorSubstring,
        string expectedUsageSubstring)
    {
        HostCliParseResult parsed = HostCli.Parse(args);
        parsed.Mode.Should().Be(HostCliMode.Error);

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await HostCli.ExecuteAsync(parsed, DatabaseProvider.Sqlite, "Data Source=:memory:", stdout: stdout, stderr: stderr);

        exitCode.Should().Be(1);
        stdout.ToString().Should().BeEmpty();
        string errText = stderr.ToString();
        errText.Should().Contain(expectedErrorSubstring);
        errText.Should().Contain(expectedUsageSubstring);
    }

    /// <summary>
    /// [UT_CLI_005_AdminResetMfa_DeletesPasskeysRegeneratesTotpUnlocksAndAudits] admin reset-mfa の確認キャンセル、実行時のパスキー全削除・TOTP 再発行・ロック解除・監査ログ記録・--yes スキップを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CLI_005_AdminResetMfa_DeletesPasskeysRegeneratesTotpUnlocksAndAudits()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        DbContextOptions<JinraiFtpdDbContext> dbOpts = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
            .UseSqlite(conn)
            .Options;

        await using var db = new JinraiFtpdDbContext(dbOpts);
        await db.Database.EnsureCreatedAsync();

        var hasher = new PasswordHasher();
        var totp = new TotpService();
        var audit = new AuditLogService(db, TimeProvider.System);

        string oldSecret = totp.GenerateSecretBase32();
        Guid adminId = Guid.CreateVersion7();
        db.AdminUsers.Add(new AdminUserEntity
        {
            Id = adminId,
            Username = "mfaadmin",
            PasswordHash = hasher.HashPassword("StrongAdmin!2026"),
            Role = "SuperAdmin",
            TotpSecretEnc = oldSecret,
            TotpEnabled = true,
            IsLocked = true,
            FailedLoginCount = 5,
            LockedUntil = null,
        });
        db.AdminWebAuthnCredentials.Add(new AdminWebAuthnCredentialEntity
        {
            Id = Guid.CreateVersion7(),
            AdminUserId = adminId,
            CredentialId = [1, 2, 3, 4],
            PublicKey = [5, 6, 7, 8],
            SignCount = 10,
            DeviceName = "Lost YubiKey",
        });
        await db.SaveChangesAsync();

        // 1) Unknown admin -> exit 1
        using (var out1 = new StringWriter())
        using (var err1 = new StringWriter())
        {
            int missingExit = await AdminRecoveryCli.ExecuteWithContextAsync(
                ["admin", "reset-mfa", "--user", "ghost", "--yes"],
                db,
                hasher,
                audit,
                stdout: out1,
                stderr: err1,
                totpService: totp);
            missingExit.Should().Be(1);
            err1.ToString().Should().Contain("見つかりません");
        }

        // 2) Interactive decline ("n") -> exit 1 & no changes
        using (var out2 = new StringWriter())
        using (var err2 = new StringWriter())
        {
            string? capturedPrompt = null;
            int declineExit = await AdminRecoveryCli.ExecuteWithContextAsync(
                ["admin", "reset-mfa", "--user", "mfaadmin"],
                db,
                hasher,
                audit,
                stdout: out2,
                stderr: err2,
                totpService: totp,
                confirmPrompt: p =>
                {
                    capturedPrompt = p;
                    return "n";
                });
            declineExit.Should().Be(1);
            capturedPrompt.Should().Contain("[y/N]");
            (await db.AdminWebAuthnCredentials.CountAsync()).Should().Be(1);
        }

        // 3) Interactive confirm ("y") -> deletes passkeys, regenerates TOTP, unlocks, outputs otpauth://, writes CLI_RECOVERY audit
        using (var out3 = new StringWriter())
        using (var err3 = new StringWriter())
        {
            int confirmExit = await AdminRecoveryCli.ExecuteWithContextAsync(
                ["admin", "reset-mfa", "--user", "mfaadmin"],
                db,
                hasher,
                audit,
                stdout: out3,
                stderr: err3,
                totpService: totp,
                confirmPrompt: _ => "y");
            confirmExit.Should().Be(0);
            err3.ToString().Should().BeEmpty();

            string stdText = out3.ToString();
            stdText.Should().Contain("削除されたパスキー: 1 件");
            stdText.Should().Contain("otpauth://totp/");
            stdText.Should().NotContain(oldSecret);
        }

        AdminUserEntity reloaded = await db.AdminUsers.AsNoTracking().FirstAsync(a => a.Id == adminId);
        reloaded.TotpEnabled.Should().BeTrue();
        reloaded.TotpSecretEnc.Should().NotBeNullOrWhiteSpace();
        reloaded.TotpSecretEnc.Should().NotBe(oldSecret);
        reloaded.IsLocked.Should().BeFalse();
        reloaded.FailedLoginCount.Should().Be(0);
        reloaded.LockedUntil.Should().BeNull();
        (await db.AdminWebAuthnCredentials.CountAsync()).Should().Be(0);

        AuditLogEntity auditRow = await db.AuditLogs.AsNoTracking().FirstAsync(a => a.Action == "CLI_RECOVERY");
        auditRow.ActorType.Should().Be("CLI");
        auditRow.DetailJson.Should().Contain("reset-mfa");
        auditRow.DetailJson.Should().NotContain(reloaded.TotpSecretEnc!);

        // 4) --yes skips prompt cleanly
        using (var out4 = new StringWriter())
        using (var err4 = new StringWriter())
        {
            bool promptCalled = false;
            int yesExit = await AdminRecoveryCli.ExecuteWithContextAsync(
                ["admin", "reset-mfa", "--user", adminId.ToString(), "--yes"],
                db,
                hasher,
                audit,
                stdout: out4,
                stderr: err4,
                totpService: totp,
                confirmPrompt: _ =>
                {
                    promptCalled = true;
                    return "n";
                });
            yesExit.Should().Be(0);
            promptCalled.Should().BeFalse();
        }
    }

    /// <summary>
    /// [UT_CLI_006_AdminUnlockAndResetMfa_WithCustomDataDir_OperatesAgainstCustomSqliteFile] --data-dir 指定時に当該ディレクトリ内の jinraiftpd.db を対象として admin サブコマンドが動作することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CLI_006_AdminUnlockAndResetMfa_WithCustomDataDir_OperatesAgainstCustomSqliteFile()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-cli-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
            string rawConnStr = "Data Source=data/jinraiftpd.db";
            string customConnStr = new SqliteConnectionStringBuilder { DataSource = dbPath }.ConnectionString;

            var hasher = new PasswordHasher();
            Guid adminId = Guid.CreateVersion7();
            await using (var setupDb = new JinraiFtpdDbContext(
                new DbContextOptionsBuilder<JinraiFtpdDbContext>().UseSqlite(customConnStr).Options))
            {
                await setupDb.Database.EnsureCreatedAsync();
                setupDb.AdminUsers.Add(new AdminUserEntity
                {
                    Id = adminId,
                    Username = "customdir_admin",
                    PasswordHash = hasher.HashPassword("CustomDir!2026"),
                    Role = "SuperAdmin",
                    IsLocked = true,
                    FailedLoginCount = 5,
                });
                await setupDb.SaveChangesAsync();
            }

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exitCode = await AdminRecoveryCli.ExecuteAsync(
                ["admin", "unlock", "--user", "customdir_admin", "--data-dir", tempDir],
                DatabaseProvider.Sqlite,
                rawConnStr,
                stdout: stdout,
                stderr: stderr);

            exitCode.Should().Be(0);
            stderr.ToString().Should().BeEmpty();
            stdout.ToString().Should().Contain("アカウントロックを解除");

            await using var verifyDb = new JinraiFtpdDbContext(
                new DbContextOptionsBuilder<JinraiFtpdDbContext>().UseSqlite(customConnStr).Options);
            AdminUserEntity updated = await verifyDb.AdminUsers.AsNoTracking().FirstAsync(a => a.Id == adminId);
            updated.IsLocked.Should().BeFalse();
            updated.FailedLoginCount.Should().Be(0);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}

