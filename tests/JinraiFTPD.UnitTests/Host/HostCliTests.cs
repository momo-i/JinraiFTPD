// ============================================================================
// ファイル名 : HostCliTests.cs
// 機能概要   : JinraiFTPD.Host CLI 引数パーサー（help / version / usage / --data-dir / admin reset-mfa）の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2027-01-02
// ============================================================================

using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc;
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
    /// [UT_CLI_001_NoArgsOrDataDirOnly_SelectsRunServerAndNormalizesRelativeDataDir] 非サービス起動時の引数なし拒否、OS サービス起動時の引数なし後方互換、および run / --data-dir の正規化を検証します。
    /// </summary>
    [Fact]
    public void UT_CLI_001_NoArgsOrDataDirOnly_SelectsRunServerAndNormalizesRelativeDataDir()
    {
        HostCliParseResult noArgsConsole = HostCli.Parse([]);
        noArgsConsole.Mode.Should().Be(HostCliMode.Error);
        noArgsConsole.HelpTopic.Should().Be(HostCliHelpTopic.Root);
        noArgsConsole.ErrorMessage.Should().NotBeNullOrWhiteSpace();

        HostCliParseResult noArgsService = HostCli.Parse([], isOsServiceHost: true);
        noArgsService.Mode.Should().Be(HostCliMode.RunServer);
        noArgsService.DataDir.Should().BeNull();

        HostCliParseResult explicitRun = HostCli.Parse(["run"]);
        explicitRun.Mode.Should().Be(HostCliMode.RunServer);
        explicitRun.RunInBackground.Should().BeFalse();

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
    [InlineData(new[] { "--help" }, HostCliHelpTopic.Root, "JinraiFTPD.Host")]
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

    /// <summary>
    /// [UT_DEV_001_ResolveExecutablePath_DevelopmentFallsBackToRepoTarget_ProductionDoesNot]
    /// <c>Development</c> 環境ではリポジトリ内の <c>target/debug</c> → <c>target/release</c> を自動探索し、
    /// <c>Production</c> 環境では同階層に無ければフォールバックしないことを検証します。
    /// </summary>
    [Fact]
    public void UT_DEV_001_ResolveExecutablePath_DevelopmentFallsBackToRepoTarget_ProductionDoesNot()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai-dev-resolve-{Guid.NewGuid():N}");
        string hostDir = Path.Combine(tempRoot, "src", "JinraiFTPD.Host");
        string binDir = Path.Combine(hostDir, "bin", "Debug", "net10.0");
        string debugDir = Path.Combine(tempRoot, "rust", "jinraiftpd-engine", "target", "debug");
        string releaseDir = Path.Combine(tempRoot, "rust", "jinraiftpd-engine", "target", "release");
        Directory.CreateDirectory(binDir);
        Directory.CreateDirectory(debugDir);
        Directory.CreateDirectory(releaseDir);

        try
        {
            File.WriteAllText(Path.Combine(tempRoot, "JinraiFTPD.slnx"), string.Empty);
            string exeName = OperatingSystem.IsWindows() ? "jinraiftpd-engine.exe" : "jinraiftpd-engine";
            string releaseExe = Path.Combine(releaseDir, exeName);
            string debugExe = Path.Combine(debugDir, exeName);
            File.WriteAllBytes(releaseExe, [0x01]);

            // release のみ存在する場合: Development は release を検出、Production はフォールバックしない
            RustEngineSupervisorService.ResolveExecutablePath(
                "jinraiftpd-engine",
                isDevelopment: true,
                contentRootPath: hostDir,
                appBaseDirectory: binDir).Should().Be(releaseExe);

            RustEngineSupervisorService.ResolveExecutablePath(
                "jinraiftpd-engine",
                isDevelopment: false,
                contentRootPath: hostDir,
                appBaseDirectory: binDir).Should().Be("jinraiftpd-engine");

            // debug も存在する場合: Development は debug を優先
            File.WriteAllBytes(debugExe, [0x02]);
            RustEngineSupervisorService.ResolveExecutablePath(
                "jinraiftpd-engine",
                isDevelopment: true,
                contentRootPath: hostDir,
                appBaseDirectory: binDir).Should().Be(debugExe);

            // アプリ同階層に存在する場合は最優先
            string sideBySideExe = Path.Combine(binDir, exeName);
            File.WriteAllBytes(sideBySideExe, [0x03]);
            RustEngineSupervisorService.ResolveExecutablePath(
                "jinraiftpd-engine",
                isDevelopment: true,
                contentRootPath: hostDir,
                appBaseDirectory: binDir).Should().Be(sideBySideExe);
            RustEngineSupervisorService.ResolveExecutablePath(
                "jinraiftpd-engine",
                isDevelopment: false,
                contentRootPath: hostDir,
                appBaseDirectory: binDir).Should().Be(sideBySideExe);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_DEV_002_RustEngineSupervisor_DisabledInDevelopment_SkipsOnlyInDevelopment]
    /// <c>Engine:DisabledInDevelopment=true</c> が <c>Development</c> 環境でプロセス起動をスキップしてキャンセル待機終了することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DEV_002_RustEngineSupervisor_DisabledInDevelopment_SkipsOnlyInDevelopment()
    {
        var handleTable = new HandleTable();
        var sessionManager = new InMemorySessionManager(new StubDevUserAuthenticator());
        var env = new StubHostEnvironment(Environments.Development, AppContext.BaseDirectory);
        var options = new EngineSupervisorOptions(
            ExecutablePath: "nonexistent-engine-should-not-start",
            DisabledInDevelopment: true);

        using var service = new RustEngineSupervisorService(
            handleTable,
            sessionManager,
            new IpcTransportOptions(),
            NullLogger<RustEngineSupervisorService>.Instance,
            options,
            hostEnvironment: env);

        using var cts = new CancellationTokenSource();
        await service.StartAsync(cts.Token);
        await Task.Delay(150);
        cts.Cancel();
        await service.StopAsync(CancellationToken.None);
    }

    /// <summary>
    /// [UT_DEV_003_HostCli_DevelopmentWebRootAndRuntimeDirectories_IsolateDevDataAndPreserveProduction]
    /// <c>ResolveHostEnvironmentName</c>・<c>ResolveDevelopmentRuntimeDirectories</c>・<c>ResolveDevelopmentWebRootPath</c> が
    /// 開発時に <c>.dev-data/</c> および <c>src/JinraiFTPD.Management.Api/wwwroot</c> へ解決しつつ本番挙動を不変に保つことを検証します。
    /// </summary>
    [Fact]
    public void UT_DEV_003_HostCli_DevelopmentWebRootAndRuntimeDirectories_IsolateDevDataAndPreserveProduction()
    {
        HostCli.ResolveHostEnvironmentName("Development", "Production").Should().Be("Development");
        HostCli.ResolveHostEnvironmentName(null, "Staging").Should().Be("Staging");
        HostCli.ResolveHostEnvironmentName("", "").Should().Be(Environments.Production);

        string tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai-dev-paths-{Guid.NewGuid():N}");
        string hostDir = Path.Combine(tempRoot, "src", "JinraiFTPD.Host");
        string apiWebRoot = Path.Combine(tempRoot, "src", "JinraiFTPD.Management.Api", "wwwroot");
        Directory.CreateDirectory(hostDir);
        Directory.CreateDirectory(apiWebRoot);

        try
        {
            File.WriteAllText(Path.Combine(tempRoot, "JinraiFTPD.slnx"), string.Empty);

            string prodData = Path.Combine(hostDir, "data");
            string prodLogs = Path.Combine(hostDir, "logs");

            (string devData, string devLogs) = HostCli.ResolveDevelopmentRuntimeDirectories(
                isDevelopment: true,
                cliDataDir: null,
                cliLogDir: null,
                prodData,
                prodLogs,
                hostDir,
                envDataDirOverride: "",
                envLogDirOverride: "");
            devData.Should().Be(Path.Combine(tempRoot, ".dev-data", "data"));
            devLogs.Should().Be(Path.Combine(tempRoot, ".dev-data", "logs"));

            // CLI 指定時は明示パスを維持
            (string customData, string customLogs) = HostCli.ResolveDevelopmentRuntimeDirectories(
                isDevelopment: true,
                cliDataDir: @"C:\custom\data",
                cliLogDir: null,
                @"C:\custom\data",
                prodLogs,
                hostDir,
                envDataDirOverride: "",
                envLogDirOverride: "");
            customData.Should().Be(@"C:\custom\data");
            customLogs.Should().Be(Path.Combine(tempRoot, ".dev-data", "logs"));

            // Production は変更しない
            (string keptData, string keptLogs) = HostCli.ResolveDevelopmentRuntimeDirectories(
                isDevelopment: false,
                cliDataDir: null,
                cliLogDir: null,
                prodData,
                prodLogs,
                hostDir);
            keptData.Should().Be(prodData);
            keptLogs.Should().Be(prodLogs);

            // WebRootPath 解決
            HostCli.ResolveDevelopmentWebRootPath(isDevelopment: true, hostDir).Should().Be(apiWebRoot);
            HostCli.ResolveDevelopmentWebRootPath(isDevelopment: false, hostDir).Should().Be(Path.Combine(hostDir, "wwwroot"));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private sealed class StubDevUserAuthenticator : IUserAuthenticator
    {
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
            Task.FromResult(VfsResult<AuthenticatedUser>.Success(new AuthenticatedUser(
                Guid.NewGuid(), username, new VirtualPath("/"), 0, [], "Normal")));
    }

    private sealed class StubHostEnvironment(string environmentName, string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "JinraiFTPD.Host";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

