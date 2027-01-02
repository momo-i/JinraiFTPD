// ============================================================================
// ファイル名 : DailyRollupStatsAndExportTests.cs
// 機能概要   : UT-023〜024 / IT-011 日次ロールアップ蓄積・SQLite 自動補完・FailOpen・TZ 境界集約・UTF-8 BOM CSV・API RBAC 検証
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Infrastructure.Telemetry;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Tests.Logging;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [DailyRollupStatsAndExportTests] v1.10.0 Phase 2 の日次ロールアップ・統計 API・CSV/JSON エクスポート自動テスト群。
/// </summary>
public sealed class DailyRollupStatsAndExportTests
{
    private sealed class FixedTimeProvider(DateTimeOffset nowUtc) : TimeProvider
    {
        public DateTimeOffset NowUtc { get; set; } = nowUtc;

        public override DateTimeOffset GetUtcNow() => NowUtc;
    }

    /// <summary>
    /// [UT_023_DailyRollupStats_AtomicallyAccumulatesAllCategories_AutoMigratesSqlite_AndFailsOpen]
    /// SQLite 起動時補完によるテーブル作成、全カテゴリの原子的加算、および DB 障害時の FailOpen 動作を検証します。
    /// </summary>
    [Fact]
    public async Task UT_023_DailyRollupStats_AtomicallyAccumulatesAllCategories_AutoMigratesSqlite_AndFailsOpen()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-ut023-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "legacy.db");
        string connStr = $"Data Source={dbPath}";

        try
        {
            // 既存テーブルのみで daily_rollup_stats が存在しない旧 SQLite DB を模擬
            await using (var rawConn = new SqliteConnection(connStr))
            {
                await rawConn.OpenAsync();
                await using SqliteCommand cmd = rawConn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE "ftp_users" ("id" TEXT PRIMARY KEY, "username" TEXT NOT NULL, "password_hash" TEXT NOT NULL, "is_enabled" INTEGER NOT NULL DEFAULT 1, "home_virtual_path" TEXT NOT NULL DEFAULT '/', "max_concurrent_sessions" INTEGER NOT NULL DEFAULT 0, "max_concurrent_transfers" INTEGER NOT NULL DEFAULT 0, "bandwidth_limit_bps" INTEGER NOT NULL DEFAULT 0, "created_at" TEXT NOT NULL, "updated_at" TEXT NOT NULL);
                    CREATE TABLE "ftp_groups" ("id" TEXT PRIMARY KEY, "name" TEXT NOT NULL, "is_enabled" INTEGER NOT NULL DEFAULT 1);
                    CREATE TABLE "admin_users" ("id" TEXT PRIMARY KEY, "username" TEXT NOT NULL, "role" TEXT NOT NULL, "totp_enabled" INTEGER NOT NULL DEFAULT 0);
                    CREATE TABLE "mounts" ("id" TEXT PRIMARY KEY, "virtual_path" TEXT NOT NULL, "provider_type" TEXT NOT NULL, "provider_config_enc" TEXT NOT NULL, "is_read_only" INTEGER NOT NULL DEFAULT 0, "is_enabled" INTEGER NOT NULL DEFAULT 1, "created_at" TEXT NOT NULL);
                    CREATE TABLE "certificates" ("id" TEXT PRIMARY KEY, "name" TEXT NOT NULL, "usage" TEXT NOT NULL, "cert_pem" TEXT NOT NULL, "private_key_enc" TEXT NOT NULL, "not_after" TEXT NOT NULL, "is_active" INTEGER NOT NULL DEFAULT 0);
                    CREATE TABLE "share_links" ("id" TEXT PRIMARY KEY, "token_hash_sha256" TEXT NOT NULL, "token_prefix" TEXT NOT NULL, "share_type" TEXT NOT NULL, "owner_ftp_user_id" TEXT NOT NULL, "virtual_path" TEXT NOT NULL, "display_name" TEXT NOT NULL, "expires_at_utc" TEXT NOT NULL, "created_at_utc" TEXT NOT NULL);
                    CREATE TABLE "settings" ("key" TEXT PRIMARY KEY, "value" TEXT NOT NULL, "generation" INTEGER NOT NULL DEFAULT 1, "requires_restart" INTEGER NOT NULL DEFAULT 0);
                    CREATE TABLE "audit_logs" ("id" TEXT PRIMARY KEY, "occurred_at" TEXT NOT NULL, "actor_type" TEXT NOT NULL, "actor_id" TEXT NOT NULL, "source_ip" TEXT NOT NULL, "action" TEXT NOT NULL, "target_resource" TEXT NOT NULL, "result" TEXT NOT NULL, "detail_json" TEXT NOT NULL, "prev_hash" TEXT NOT NULL);
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero));
            var services = new ServiceCollection();
            services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, connStr));
            await using ServiceProvider sp = services.BuildServiceProvider();

            using (IServiceScope initScope = sp.CreateScope())
            {
                var db = initScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.EnsureSqliteSchemaColumnsAsync();
                // 冪等再実行でも失敗しないこと
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            using var recorder = new DailyRollupStatsRecorder(sp.GetRequiredService<IServiceScopeFactory>(), clock);

            // 並列加算テスト
            Parallel.For(0, 10, _ =>
            {
                recorder.RecordTransfer("alice", "ftp-users", "FTPS", isDownload: true, bytes: 1000, succeeded: true);
                recorder.RecordTransfer("alice", "ftp-users", "FTPS", isDownload: false, bytes: 500, succeeded: true);
            });
            recorder.RecordTransfer("alice", "ftp-users", "FTPS", isDownload: false, bytes: 0, succeeded: false);
            recorder.RecordAccessEvent("LOGIN_SUCCESS", "203.0.113.10", "FTPS", isError: false);
            recorder.RecordAccessEvent("LOGIN_FAILURE", "203.0.113.20", "FTPS", isError: true);
            recorder.RecordAccessEvent("IP_BLOCK", "203.0.113.20", "Security", isError: true);
            recorder.RecordSystemLog(JinraiFtpdLogLevel.Trace, "IPC");
            recorder.RecordSystemLog(JinraiFtpdLogLevel.Warn, "FTPS");
            recorder.RecordSystemLog(JinraiFtpdLogLevel.Error, "TLS");

            await recorder.FlushAsync();

            // 2 回目の増分フラッシュが既存行へ原子的に加算されること
            recorder.RecordTransfer("alice", "ftp-users", "FTPS", isDownload: true, bytes: 250, succeeded: true);
            await recorder.FlushAsync();

            using (IServiceScope checkScope = sp.CreateScope())
            {
                var db = checkScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                DailyRollupStatEntity tr = await db.DailyRollupStats
                    .SingleAsync(x => x.Category == DailyRollupCategories.Transfer && x.DimensionKey == "alice");
                tr.DownloadBytes.Should().Be(10_250);
                tr.UploadBytes.Should().Be(5_000);
                tr.TransferCount.Should().Be(21);
                tr.ErrorCount.Should().Be(1);
                tr.EventCount.Should().Be(22);

                (await db.DailyRollupStats.CountAsync(x => x.Category == DailyRollupCategories.Access)).Should().Be(3);
                (await db.DailyRollupStats.CountAsync(x => x.Category == DailyRollupCategories.System)).Should().Be(3);
            }

            // FailOpen: 壊れた DI スコープに対しても例外を投げないこと
            var badServices = new ServiceCollection();
            badServices.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, "Data Source=/invalid/nonexistent/dir/fail.db"));
            await using ServiceProvider badSp = badServices.BuildServiceProvider();
            using var badRecorder = new DailyRollupStatsRecorder(badSp.GetRequiredService<IServiceScopeFactory>(), clock);
            badRecorder.RecordTransfer("bob", "users", "SFTP", isDownload: true, bytes: 100, succeeded: true);
            Func<Task> act = () => badRecorder.FlushAsync();
            await act.Should().NotThrowAsync();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore cleanup error */ }
            }
        }
    }

    /// <summary>
    /// [UT_024_StatsQueryAndExport_AppliesDisplayTimeZoneBoundaries_AcrossDayMonthYear_AndEmitsUtf8BomCsv]
    /// displayTimeZone (UTC vs Asia/Tokyo) の年/月/日境界集約・フィルタ・UTF-8 BOM 付き CSV / JSON 出力を検証します。
    /// </summary>
    [Fact]
    public async Task UT_024_StatsQueryAndExport_AppliesDisplayTimeZoneBoundaries_AcrossDayMonthYear_AndEmitsUtf8BomCsv()
    {
        await using SqliteConnection conn = new("DataSource=:memory:");
        await conn.OpenAsync();
        DbContextOptions<JinraiFtpdDbContext> dbOpts = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
            .UseSqlite(conn).Options;
        await using var db = new JinraiFtpdDbContext(dbOpts);
        await db.Database.EnsureCreatedAsync();

        // 2026-12-31T16:00:00Z は UTC では 2026-12-31 (2026年12月)、Asia/Tokyo (+09:00) では 2027-01-01 (2027年1月)
        db.DailyRollupStats.AddRange(
            new DailyRollupStatEntity
            {
                StatDateUtc = "2026-12-31",
                Category = DailyRollupCategories.Transfer,
                DimensionKey = "alice",
                DimensionSub = "FTPS|ftp-users",
                DownloadBytes = 2000,
                UploadBytes = 500,
                TransferCount = 2,
                ErrorCount = 0,
                EventCount = 2,
                UpdatedAt = new DateTimeOffset(2026, 12, 31, 16, 0, 0, TimeSpan.Zero),
            },
            new DailyRollupStatEntity
            {
                StatDateUtc = "2027-01-01",
                Category = DailyRollupCategories.Transfer,
                DimensionKey = "bob",
                DimensionSub = "SFTP|ftp-admins",
                DownloadBytes = 4000,
                UploadBytes = 1000,
                TransferCount = 1,
                ErrorCount = 1,
                EventCount = 2,
                UpdatedAt = new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.Zero),
            });

        // まず UTC 設定で検証
        db.Settings.Add(new SettingEntity { Key = "ftp.settings", Value = """{"displayTimeZone":"UTC"}""", Generation = 1 });
        await db.SaveChangesAsync();

        var clock = new FixedTimeProvider(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
        var noOpRecorder = new NoOpRollupRecorder();
        var svc = new StatsQueryAndExportService(noOpRecorder, clock);

        var utcYear = await svc.GetTransferStatsAsync(db, "year", "2026-01-01", "2027-12-31", null, null, null);
        utcYear.StatusCode.Should().Be(200);
        utcYear.Value!.Items.Single(x => x.Username == "alice").Period.Should().Be("2026");
        utcYear.Value!.Items.Single(x => x.Username == "bob").Period.Should().Be("2027");

        // Asia/Tokyo (+09:00) へ切り替えると alice の行も 2027-01-01 / 2027-01 / 2027 へ集約されること
        SettingEntity cfg = await db.Settings.SingleAsync(s => s.Key == "ftp.settings");
        cfg.Value = """{"displayTimeZone":"Asia/Tokyo"}""";
        await db.SaveChangesAsync();

        var jstDay = await svc.GetTransferStatsAsync(db, "day", "2027-01-01", "2027-01-01", null, null, null);
        jstDay.Value!.Items.Should().HaveCount(2);
        jstDay.Value!.Items.Should().OnlyContain(x => x.Period == "2027-01-01");

        var jstMonth = await svc.GetTransferStatsAsync(db, "month", "2027-01-01", "2027-01-31", "alice", "ftp-users", "FTPS");
        jstMonth.Value!.Items.Should().HaveCount(1);
        jstMonth.Value!.Items[0].Period.Should().Be("2027-01");
        jstMonth.Value!.Items[0].DownloadBytes.Should().Be(2000);

        // CSV 出力は UTF-8 BOM (0xEF, 0xBB, 0xBF) 付きであること
        var csvRes = await svc.ExportAsync(db, "csv", "transfers", "month", "2027-01-01", "2027-01-31", "alice", "ftp-users", "FTPS", null, null);
        csvRes.StatusCode.Should().Be(200);
        byte[] csvBytes = csvRes.Value!.ContentBytes;
        csvBytes.Length.Should().BeGreaterThan(3);
        csvBytes[0].Should().Be(0xEF);
        csvBytes[1].Should().Be(0xBB);
        csvBytes[2].Should().Be(0xBF);
        string csvText = Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3);
        csvText.Should().Contain("2027-01,alice,ftp-users,FTPS,2000,500,2,0,Asia/Tokyo");

        // JSON 出力も同じフィルタ結果であること
        var jsonRes = await svc.ExportAsync(db, "json", "transfers", "month", "2027-01-01", "2027-01-31", "alice", "ftp-users", "FTPS", null, null);
        jsonRes.StatusCode.Should().Be(200);
        string jsonText = Encoding.UTF8.GetString(jsonRes.Value!.ContentBytes);
        jsonText.Should().Contain("\"alice\"").And.NotContain("\"bob\"");
    }

    /// <summary>
    /// [IT_011_EndToEndEvents_RollupToStatsApiAndExport_WithAuditorRbac]
    /// 監査イベント/システムログ発生 → ロールアップ → 統計 API・エクスポートを一気通貫検証し、未認証 401・Auditor 200・逆転期間 400 を確認します。
    /// </summary>
    [Fact]
    public async Task IT_011_EndToEndEvents_RollupToStatsApiAndExport_WithAuditorRbac()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-it011-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "it011.db");
        string connStr = $"Data Source={dbPath}";

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ContentRootPath = tempDir,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Logging.Services.AddSingleton<ILoggerProvider>(_ =>
            new TestFileLoggerProvider(nameof(DailyRollupStatsAndExportTests)));

        builder.Services.AddSingleton(new ManagementHostRuntimeInfo(
            "JinraiFTPD", "1.9.6", tempDir, DateTimeOffset.UtcNow));
        builder.Services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, connStr));
        builder.Services.AddJinraiFtpdManagementApi();

        WebApplication app = builder.Build();
        app.UseJinraiFtpdManagementApi();

        Guid audId = Guid.NewGuid();
        try
        {
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = audId,
                    Username = "aud",
                    PasswordHash = hasher.HashPassword("AudPass!12345"),
                    Role = ManagementRbac.RoleAuditor,
                });
                await db.SaveChangesAsync();

                // 監査ログ経由のアクセス統計 & テレメトリ経由のシステムログ & 転送統計
                var auditSvc = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                await auditSvc.RecordAsync(new AuditLogEntryInput("FtpUser", "alice", "203.0.113.5", "FTP_LOGIN_SUCCESS", "ftp:alice", "Success", "{}"));
                await auditSvc.RecordAsync(new AuditLogEntryInput("FtpUser", "mallory", "198.51.100.7", "FTP_LOGIN_FAILED", "ftp:mallory", "Failure", "{}"));
                await auditSvc.RecordAsync(new AuditLogEntryInput("System", "system", "198.51.100.7", "IP_AUTO_BLOCK", "ip:198.51.100.7", "Success", "{}"));

                var rollup = scope.ServiceProvider.GetRequiredService<IDailyRollupStatsRecorder>();
                rollup.RecordTransfer("alice", "ftp-users", "FTPS", isDownload: true, bytes: 4096, succeeded: true);

                var telemetry = scope.ServiceProvider.GetRequiredService<IDashboardTelemetryService>();
                telemetry.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", "IT-011 test warning");
            }

            string audToken = app.Services.GetRequiredService<ManagementSessionService>()
                .CreateSession(audId, "aud", ManagementRbac.RoleAuditor).Token;
            await app.StartAsync();

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            client.DefaultRequestHeaders.Add("X-Requested-With", "JinraiFTPD");

            // 未認証は 401
            (await client.GetAsync("/api/v1/stats/today")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.GetAsync("/api/v1/stats/transfers")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.GetAsync("/api/v1/stats/logs")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.GetAsync("/api/v1/stats/export?format=csv&tab=transfers")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", audToken);

            TodayStatsSummaryResponse? today = await client.GetFromJsonAsync<TodayStatsSummaryResponse>("/api/v1/stats/today");
            today.Should().NotBeNull();
            today!.DownloadBytes.Should().Be(4096);
            today.TransferCount.Should().Be(1);
            today.LoginSuccessCount.Should().Be(1);
            today.LoginFailureCount.Should().Be(1);
            today.IpBlockCount.Should().Be(1);
            today.WarnErrorLogCount.Should().BeGreaterThanOrEqualTo(1);

            TransferStatsResponse? tr = await client.GetFromJsonAsync<TransferStatsResponse>("/api/v1/stats/transfers?granularity=day&protocol=FTPS");
            tr.Should().NotBeNull();
            tr!.Summary.TotalDownloadBytes.Should().Be(4096);

            LogStatsResponse? logs = await client.GetFromJsonAsync<LogStatsResponse>("/api/v1/stats/logs?granularity=day");
            logs.Should().NotBeNull();
            logs!.AccessSummary.IpBlockCount.Should().Be(1);
            logs.SystemSummary.WarnCount.Should().BeGreaterThanOrEqualTo(1);

            // 逆転期間は 400
            (await client.GetAsync("/api/v1/stats/transfers?from=2027-12-31&to=2027-01-01")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // CSV BOM 確認
            HttpResponseMessage csvResp = await client.GetAsync("/api/v1/stats/export?format=csv&tab=transfers&granularity=day");
            csvResp.StatusCode.Should().Be(HttpStatusCode.OK);
            byte[] csvBytes = await csvResp.Content.ReadAsByteArrayAsync();
            csvBytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
            Encoding.UTF8.GetString(csvBytes, 3, csvBytes.Length - 3).Should().Contain("alice");

            // JSON 確認
            HttpResponseMessage jsonResp = await client.GetAsync("/api/v1/stats/export?format=json&tab=access&granularity=day");
            jsonResp.StatusCode.Should().Be(HttpStatusCode.OK);
            (await jsonResp.Content.ReadAsStringAsync()).Should().Contain("IP_BLOCK");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore temp cleanup */ }
            }
        }
    }

    private sealed class NoOpRollupRecorder : IDailyRollupStatsRecorder
    {
        public void RecordTransfer(string? username, string? groupName, string? protocol, bool isDownload, long bytes, bool succeeded, DateTimeOffset? occurredAtUtc = null) { }
        public void RecordAccessEvent(string eventType, string? targetIpOrPath, string? component, bool isError = false, DateTimeOffset? occurredAtUtc = null) { }
        public void RecordSystemLog(JinraiFtpdLogLevel level, string? component, DateTimeOffset? occurredAtUtc = null) { }
        public Task FlushAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}

