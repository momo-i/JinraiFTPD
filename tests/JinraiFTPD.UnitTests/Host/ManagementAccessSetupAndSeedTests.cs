// ============================================================================
// ファイル名 : ManagementAccessSetupAndSeedTests.cs
// 機能概要   : CLI setup 管理画面アクセス設定および起動時ワンタイムシード反映・監査ログ・自動削除の単体テスト
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Core.Configuration;
using JinraiFTPD.Core.Network;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.UnitTests.Host;

/// <summary>
/// [ManagementAccessSetupAndSeedTests] <c>setup</c> サブコマンドの待受・許可リスト出力および起動時ワンタイムシード反映を検証します。
/// </summary>
public sealed class ManagementAccessSetupAndSeedTests
{
    /// <summary>
    /// [UT_SETUP_SEED_001_CliSetupNonInteractive_WritesValidSeedAndAutoPreservesLocalhost]
    /// <c>setup --bind / --allow / --yes</c> が <c>management-access.seed.json</c> を出力し、
    /// <c>127.0.0.1</c>・<c>::1</c> が自動補完され、help 表示にも新オプションが含まれることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SETUP_SEED_001_CliSetupNonInteractive_WritesValidSeedAndAutoPreservesLocalhost()
    {
        string rootUsage = HostCli.FormatUsage(HostCliHelpTopic.Root);
        string setupUsage = HostCli.FormatUsage(HostCliHelpTopic.Setup);
        rootUsage.Should().Contain("setup");
        setupUsage.Should().Contain("--bind");
        setupUsage.Should().Contain("--allow");
        setupUsage.Should().Contain("--yes");
        setupUsage.Should().Contain("management-access.seed.json");

        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-seed-cli-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            HostCliParseResult parsed = HostCli.Parse(
            [
                "setup",
                "--data-dir", tempDir,
                "--bind", "0.0.0.0",
                "--allow", "192.168.1.0/24,admin-pc.local",
                "--yes",
            ]);
            parsed.Mode.Should().Be(HostCliMode.Setup);
            parsed.AssumeYes.Should().BeTrue();
            parsed.SetupBindAddressesRaw.Should().Be("0.0.0.0");
            parsed.SetupAllowedClientsRaw.Should().Be("192.168.1.0/24,admin-pc.local");

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await HostCli.ExecuteAsync(
                parsed,
                DatabaseProvider.Sqlite,
                Path.Combine(tempDir, "jinraiftpd.db"),
                stdout: stdout,
                stderr: stderr,
                dataDirectory: tempDir);

            exit.Should().Be(0, stderr.ToString());
            stderr.ToString().Should().BeEmpty();
            stdout.ToString().Should().Contain("systemctl restart jinraiftpd");

            // CLI setup は DB ファイルを直接開かないこと
            File.Exists(Path.Combine(tempDir, "jinraiftpd.db")).Should().BeFalse();

            string seedPath = ManagementAccessSeedService.GetSeedFilePath(tempDir);
            File.Exists(seedPath).Should().BeTrue();

            string json = await File.ReadAllTextAsync(seedPath);
            ManagementAccessSeedPayload? payload = JsonSerializer.Deserialize<ManagementAccessSeedPayload>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            payload.Should().NotBeNull();
            payload!.SchemaVersion.Should().Be(1);
            payload.ManagementBindAddresses.Should().Equal(["0.0.0.0"]);
            payload.ManagementAllowedClients.Should().Contain(["192.168.1.0/24", "admin-pc.local", "127.0.0.1", "::1"]);
            payload.ManagementAlwaysAllowLocalhost.Should().BeTrue();

            // サーバー起動モードの root ガードは setup には適用されないこと
            HostCli.CheckLinuxRootStartup(HostCliMode.Setup, isLinux: true, effectiveUid: 0, cliAllowRoot: false)
                .IsBlocked.Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_SETUP_SEED_002_CliSetupInvalidBindOrAllow_ReturnsExitCode1WithoutWritingSeed]
    /// 不正な <c>--bind</c> または <c>--allow</c> 指定時に終了コード 1 を返し、シードファイルを出力しないことを検証します。
    /// </summary>
    [Theory]
    [InlineData("not-an-ip", "192.168.1.0/24")]
    [InlineData("192.168.1.0/24", "192.168.1.0/24")]
    [InlineData("0.0.0.0", "999.999.999.999")]
    [InlineData("0.0.0.0", "192.168.1.0/33")]
    [InlineData("0.0.0.0", "::1/129")]
    [InlineData("0.0.0.0", "bad host!")]
    public async Task UT_SETUP_SEED_002_CliSetupInvalidBindOrAllow_ReturnsExitCode1WithoutWritingSeed(string bind, string allow)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-seed-invalid-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            HostCliParseResult parsed = HostCli.Parse(
            [
                "setup",
                "--data-dir", tempDir,
                "--bind", bind,
                "--allow", allow,
                "--yes",
            ]);

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await HostCli.ExecuteAsync(
                parsed,
                DatabaseProvider.Sqlite,
                "Data Source=:memory:",
                stdout: stdout,
                stderr: stderr,
                dataDirectory: tempDir);

            exit.Should().Be(1);
            stderr.ToString().Should().NotBeNullOrWhiteSpace();
            File.Exists(ManagementAccessSeedService.GetSeedFilePath(tempDir)).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_SETUP_SEED_003_InteractiveSetup_PresetsRePromptOnInvalidAndLinuxRootChown]
    /// 対話モード <c>setup</c> のプリセット選択・カスタム不正入力時の再入力・許可リスト不正時の再入力、
    /// および Linux root 実行時の <c>chown jinraiftpd:jinraiftpd</c> 呼び出しと失敗時案内を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SETUP_SEED_003_InteractiveSetup_PresetsRePromptOnInvalidAndLinuxRootChown()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-seed-interactive-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfgPath = Path.Combine(tempDir, ServerPortConfigStore.FileName);
            var commands = new List<(string File, string[] Args)>();
            var stubRunner = new StubCommandRunner((file, args) =>
            {
                commands.Add((file, args.ToArray()));
                return new OsServiceCommandResult(0, "999", string.Empty);
            });
            var stubPortChecker = new StubPortChecker(port => new PortCheckResult(port, true));

            var handler = new SetupCommandHandler(
                portChecker: stubPortChecker,
                serviceCommandRunner: stubRunner,
                isLinux: () => true,
                isSystemdAvailable: () => false,
                getLinuxEffectiveUid: () => 0);

            // 1) ポートすべて既定(Enter×5) -> 管理画面設定する(Y) -> カスタム(4) -> 不正IP -> 有効IP -> 不正CIDR -> 有効CIDR -> 出力確認(Y)
            var answers = new Queue<string?>(
            [
                "", "", "", "", "",
                "Y",
                "4",
                "invalid-ip",
                "192.168.10.20, ::1",
                "192.168.10.0/99",
                "192.168.10.0/24",
                "Y",
            ]);

            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            int exit = await handler.ExecuteAsync(
                new HostCliParseResult(HostCliMode.Setup),
                cfgPath,
                stdout,
                stderr,
                _ => answers.Count > 0 ? answers.Dequeue() : string.Empty,
                dataDirectory: tempDir);

            exit.Should().Be(0, stderr.ToString());
            stdout.ToString().Should().Contain("有効な IPv4 または IPv6 アドレスではありません");
            stdout.ToString().Should().Contain("有効な IP / CIDR / ホスト名ではありません");

            string seedPath = ManagementAccessSeedService.GetSeedFilePath(tempDir);
            File.Exists(seedPath).Should().BeTrue();
            ManagementAccessSeedPayload? payload = JsonSerializer.Deserialize<ManagementAccessSeedPayload>(
                await File.ReadAllTextAsync(seedPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            payload!.ManagementBindAddresses.Should().Equal(["192.168.10.20", "::1"]);
            payload.ManagementAllowedClients.Should().Contain(["192.168.10.0/24", "127.0.0.1", "::1"]);

            commands.Should().Contain(c => c.File == "id" && c.Args.SequenceEqual(new[] { "-u", "jinraiftpd" }));
            commands.Should().Contain(c => c.File == "chown" && c.Args.SequenceEqual(new[] { "jinraiftpd:jinraiftpd", seedPath }));

            // 2) chown 失敗時は案内メッセージを stderr に出力すること
            var failRunner = new StubCommandRunner((file, _) =>
                file == "id"
                    ? new OsServiceCommandResult(0, "999", string.Empty)
                    : new OsServiceCommandResult(1, string.Empty, "Operation not permitted"));
            using var errChown = new StringWriter();
            await ManagementAccessSeedService.WriteSeedFileAsync(
                tempDir,
                ["0.0.0.0", "::"],
                ["10.0.0.0/8"],
                commandRunner: failRunner,
                isLinux: () => true,
                getLinuxEffectiveUid: () => 0,
                stdout: TextWriter.Null,
                stderr: errChown);
            errChown.ToString().Should().Contain("sudo chown jinraiftpd:jinraiftpd");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_SETUP_SEED_004_StartupSeedApply_UpdatesDbRecordsAuditDeletesSeedAndIsIdempotent]
    /// 起動時シード反映が既存 <c>ftp.settings</c> の他項目を維持したまま待受・許可設定を更新し、
    /// ハッシュチェーン付き監査ログを記録してシードファイルを自動削除し、2 回目起動時は何もしないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SETUP_SEED_004_StartupSeedApply_UpdatesDbRecordsAuditDeletesSeedAndIsIdempotent()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-seed-apply-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
        try
        {
            string connStr = new SqliteConnectionStringBuilder { DataSource = dbPath }.ConnectionString;
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite(connStr)
                .Options;

            await using var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteWalModeAsync();
            await db.EnsureSqliteSchemaColumnsAsync();

            string initialJson = JsonSerializer.Serialize(new ServerSettingsUpdateRequest(
                FtpPort: 2121,
                ImplicitFtpsPort: 990,
                ManagementHttpsPort: 8443,
                PasvPortMin: 50000,
                PasvPortMax: 50100,
                AllowPlaintextFtp: false,
                RequireProtP: true,
                MaxConnections: 100,
                MaxConnectionsPerIp: 10,
                ServerName: "MyCustomServer",
                ManagementBindAddresses: ["127.0.0.1"],
                ManagementAllowedClients: ["127.0.0.1"],
                ManagementAlwaysAllowLocalhost: true));
            db.Settings.Add(new SettingEntity { Key = "ftp.settings", Value = initialJson, Generation = 3 });
            await db.SaveChangesAsync();

            string seedPath = await ManagementAccessSeedService.WriteSeedFileAsync(
                tempDir,
                ["0.0.0.0"],
                ["192.168.10.0/24"]);
            File.Exists(seedPath).Should().BeTrue();

            var auditSvc = new AuditLogService(db);
            ManagementAccessSeedApplyResult res1 = await ManagementAccessSeedService.TryApplyPendingSeedAsync(
                tempDir,
                db,
                auditSvc);

            res1.Status.Should().Be(ManagementAccessSeedApplyStatus.Applied);
            res1.NewGeneration.Should().Be(4);
            res1.AppliedBindAddresses.Should().Equal(["0.0.0.0"]);
            res1.AppliedAllowedClients.Should().Contain(["192.168.10.0/24", "127.0.0.1", "::1"]);
            File.Exists(seedPath).Should().BeFalse();

            SettingEntity updatedRow = await db.Settings.AsNoTracking().SingleAsync(s => s.Key == "ftp.settings");
            updatedRow.Generation.Should().Be(4);
            ServerSettingsUpdateRequest? updatedReq = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(updatedRow.Value);
            updatedReq.Should().NotBeNull();
            updatedReq!.ServerName.Should().Be("MyCustomServer");
            updatedReq.FtpPort.Should().Be(2121);
            updatedReq.ManagementBindAddresses.Should().Equal(["0.0.0.0"]);
            updatedReq.ManagementAllowedClients.Should().Contain(["192.168.10.0/24", "127.0.0.1", "::1"]);
            updatedReq.ManagementAlwaysAllowLocalhost.Should().BeTrue();

            List<AuditLogEntity> audits = await db.AuditLogs.AsNoTracking().ToListAsync();
            audits.Should().ContainSingle(a => a.Action == ManagementAccessSeedService.AuditActionName && a.Result == "Succeeded");
            (await auditSvc.VerifyIntegrityAsync()).Value.Should().BeTrue();

            // 2 回目起動時は何もしないこと
            ManagementAccessSeedApplyResult res2 = await ManagementAccessSeedService.TryApplyPendingSeedAsync(
                tempDir,
                db,
                auditSvc);
            res2.Status.Should().Be(ManagementAccessSeedApplyStatus.NotFound);
            (await db.Settings.AsNoTracking().SingleAsync(s => s.Key == "ftp.settings")).Generation.Should().Be(4);
            (await db.AuditLogs.AsNoTracking().CountAsync()).Should().Be(1);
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
    /// [UT_SETUP_SEED_005_StartupSeedApply_CorruptJsonOrInvalidValues_DoesNotModifyDb]
    /// 破損 JSON またはバリデーション不正値を含むシードファイルの場合に DB を変更せず、原因確認のためファイルを残すことを検証します。
    /// </summary>
    [Theory]
    [InlineData("{ invalid json")]
    [InlineData("{\"schemaVersion\":1,\"managementBindAddresses\":[\"invalid-ip\"],\"managementAllowedClients\":[\"127.0.0.1\"]}")]
    [InlineData("{\"schemaVersion\":1,\"managementBindAddresses\":[\"0.0.0.0\"],\"managementAllowedClients\":[\"192.168.1.0/33\"]}")]
    public async Task UT_SETUP_SEED_005_StartupSeedApply_CorruptJsonOrInvalidValues_DoesNotModifyDb(string badJson)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-seed-corrupt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            await using var conn = new SqliteConnection("Data Source=:memory:");
            await conn.OpenAsync();
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite(conn)
                .Options;

            await using var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();

            string initialJson = ManagementResourceEndpoints.ApplyManagementAccessToSettingsJson(
                existingSettingsJson: null,
                bindAddresses: ["127.0.0.1"],
                allowedClients: ["127.0.0.1", "::1"],
                alwaysAllowLocalhost: true);
            db.Settings.Add(new SettingEntity { Key = "ftp.settings", Value = initialJson, Generation = 2 });
            await db.SaveChangesAsync();

            string seedPath = ManagementAccessSeedService.GetSeedFilePath(tempDir);
            await File.WriteAllTextAsync(seedPath, badJson);

            var errors = new List<string>();
            ManagementAccessSeedApplyResult res = await ManagementAccessSeedService.TryApplyPendingSeedAsync(
                tempDir,
                db,
                new AuditLogService(db),
                logError: errors.Add);

            res.Status.Should().Be(ManagementAccessSeedApplyStatus.ValidationFailed);
            errors.Should().NotBeEmpty();
            File.Exists(seedPath).Should().BeTrue("cause investigation requires retaining invalid seed file");

            SettingEntity row = await db.Settings.AsNoTracking().SingleAsync(s => s.Key == "ftp.settings");
            row.Generation.Should().Be(2);
            row.Value.Should().Be(initialJson);
            (await db.AuditLogs.AsNoTracking().CountAsync()).Should().Be(0);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class StubPortChecker(Func<int, PortCheckResult> checkFunc) : IPortAvailabilityChecker
    {
        public PortCheckResult CheckPort(int port, System.Net.IPAddress? bindAddress = null) => checkFunc(port);
    }

    private sealed class StubCommandRunner(Func<string, IReadOnlyList<string>, OsServiceCommandResult> handler) : IOsServiceCommandRunner
    {
        public Task<OsServiceCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
            => Task.FromResult(handler(fileName, arguments));
    }
}

