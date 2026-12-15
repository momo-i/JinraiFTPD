// ============================================================================
// ファイル名 : LogRotationAndExportTests.cs
// 機能概要   : ログローテーション(保持日数・GZip 圧縮・連番衝突回避)・監査ログ CSV/JSON エクスポート・ログファイル一覧/ダウンロード API を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-15
// ============================================================================

using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [LogRotationAndExportTests] ログメンテナンス(GZip 圧縮・保持期間削除・サイズローテーション)および SCR-043 ログエクスポート API を検証します。
/// </summary>
public sealed class LogRotationAndExportTests
{
    /// <summary>
    /// [FixedTimeProvider] テスト内で固定 UTC 時刻を返す <see cref="TimeProvider"/> 実装です。
    /// </summary>
    /// <param name="fixedUtc">固定する UTC 日時。</param>
    private sealed class FixedTimeProvider(DateTimeOffset fixedUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => fixedUtc;
    }

    /// <summary>
    /// [UT_LOG_001_RollingLogFileSink_CompressesPastLogsAndEnforcesRetentionDays]
    /// 過去ログのみが GZip 圧縮されて元ファイルが削除されること、当日ログが保護されること、保持日数超過削除と 0 日(無制限)保持が正しく動作することを検証します。
    /// </summary>
    [Fact]
    public void UT_LOG_001_RollingLogFileSink_CompressesPastLogsAndEnforcesRetentionDays()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp_log_maint_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var todayLocal = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 14, 12, 0, 0)));
            var clock = new FixedTimeProvider(todayLocal.ToUniversalTime());

            string todayNormal = Path.Combine(tempDir, "jinraiftpd-20261214.log");
            string todayAccess = Path.Combine(tempDir, "jinraiftpd-access-20261214.log");
            string recentPastNormal = Path.Combine(tempDir, "jinraiftpd-20261212.log");
            string recentPastAccess = Path.Combine(tempDir, "jinraiftpd-access-20261212.log");
            string expiredLog = Path.Combine(tempDir, "jinraiftpd-20261201.log");
            string expiredGz = Path.Combine(tempDir, "jinraiftpd-20261130.log.gz");

            File.WriteAllText(todayNormal, "today-normal\n");
            File.WriteAllText(todayAccess, "today-access\n");
            File.WriteAllText(recentPastNormal, "past-normal-content\n");
            File.WriteAllText(recentPastAccess, "past-access-content\n");
            File.WriteAllText(expiredLog, "very-old-log\n");
            File.WriteAllBytes(expiredGz, [0x1F, 0x8B, 0x08, 0x00]);

            // 1) 保持日数 = 0(無制限) かつ GZip 圧縮 ON: 古いファイルも削除されず、過去ログはすべて .gz 化され当日ログは非圧縮のまま残る
            using (var sink = new RollingLogFileSink(clock))
            {
                sink.Configure(enabled: true, logDirectory: tempDir, fileLogLevel: "INFO", maxLogFileSizeMb: 50, logRetentionDays: 0, compressOldLogs: true);
                sink.Write(todayLocal.ToUniversalTime(), JinraiFtpdLogLevel.Info, "AUTH", "127.0.0.1 alice logged in.");
            }

            File.Exists(todayNormal).Should().BeTrue();
            File.Exists(todayAccess).Should().BeTrue();
            File.Exists(todayNormal + ".gz").Should().BeFalse();
            File.Exists(todayAccess + ".gz").Should().BeFalse();

            File.Exists(recentPastNormal).Should().BeFalse();
            File.Exists(recentPastNormal + ".gz").Should().BeTrue();
            File.Exists(recentPastAccess).Should().BeFalse();
            File.Exists(recentPastAccess + ".gz").Should().BeTrue();
            File.Exists(expiredLog).Should().BeFalse();
            File.Exists(expiredLog + ".gz").Should().BeTrue("保持日数 0 日のときは古いログを削除してはいけません");
            File.Exists(expiredGz).Should().BeTrue();

            using (FileStream gzFs = File.OpenRead(recentPastNormal + ".gz"))
            using (var gz = new GZipStream(gzFs, CompressionMode.Decompress))
            using (var sr = new StreamReader(gz, Encoding.UTF8))
            {
                sr.ReadToEnd().Should().Be("past-normal-content\n");
            }

            // 2) 保持日数 = 7 日へ変更してメンテナンス実行: 7 日より前の .log.gz は削除され、20261212 の .log.gz および当日は維持される
            using (var sink = new RollingLogFileSink(clock))
            {
                sink.Configure(enabled: true, logDirectory: tempDir, fileLogLevel: "INFO", maxLogFileSizeMb: 50, logRetentionDays: 7, compressOldLogs: true);
            }

            File.Exists(expiredLog + ".gz").Should().BeFalse();
            File.Exists(expiredGz).Should().BeFalse();
            File.Exists(recentPastNormal + ".gz").Should().BeTrue();
            File.Exists(recentPastAccess + ".gz").Should().BeTrue();
            File.Exists(todayNormal).Should().BeTrue();
            File.Exists(todayAccess).Should().BeTrue();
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
    /// [UT_LOG_002_AuditLogExport_GeneratesBomCsvWithDisplayTimeZoneAndJson]
    /// 監査ログエクスポート API が UTF-8 BOM 付き CSV(displayTimeZone 整形)・期間フィルタ・JSON 出力および不正入力 400 拒否を正しく行うことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LOG_002_AuditLogExport_GeneratesBomCsvWithDisplayTimeZoneAndJson()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddJinraiFtpdManagementApi();

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();

            db.Settings.Add(new SettingEntity
            {
                Key = "ftp.settings",
                Value = JsonSerializer.Serialize(new { displayTimeZone = "Asia/Tokyo", logDirectory = "logs" }),
                Generation = 1,
                RequiresRestart = false,
            });

            var t1 = new DateTimeOffset(2026, 12, 1, 1, 0, 0, TimeSpan.Zero); // JST 2026/12/01 10:00:00
            var t2 = new DateTimeOffset(2026, 12, 10, 15, 30, 0, TimeSpan.Zero); // JST 2026/12/11 00:30:00
            var rec1 = new AuditLogEntity
            {
                OccurredAt = t1,
                ActorType = "Admin",
                ActorId = "auditor1",
                SourceIp = "127.0.0.1",
                Action = "OLD_ACTION",
                TargetResource = "sys:1",
                Result = "Success",
                DetailJson = "{\"k\":\"v1\"}",
                PrevHash = new string('0', 64),
            };
            db.AuditLogs.Add(rec1);
            await db.SaveChangesAsync();

            string h1 = AuditLogService.ComputeEntryHash(rec1);
            var rec2 = new AuditLogEntity
            {
                OccurredAt = t2,
                ActorType = "Admin",
                ActorId = "superadmin",
                SourceIp = "127.0.0.1",
                Action = "RECENT_ACTION",
                TargetResource = "sys:2",
                Result = "Success",
                DetailJson = "{\"note\":\"日本語ログ, カンマ含み\"}",
                PrevHash = h1,
            };
            db.AuditLogs.Add(rec2);
            await db.SaveChangesAsync();
        }

        app.UseJinraiFtpdManagementApi();
        await app.StartAsync();

        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string token = sessions.CreateSession(Guid.CreateVersion7(), "auditor1", ManagementRbac.RoleAuditor).Token;
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            // 1) CSV エクスポート(JST 基準 2026-12-11 指定で t2 のみ抽出・UTF-8 BOM 検証)
            HttpResponseMessage csvResp = await http.GetAsync("/api/v1/audit-logs/export?format=csv&from=2026-12-11&to=2026-12-11");
            csvResp.StatusCode.Should().Be(HttpStatusCode.OK);
            csvResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");

            byte[] rawCsv = await csvResp.Content.ReadAsByteArrayAsync();
            rawCsv.Length.Should().BeGreaterThan(3);
            rawCsv[0].Should().Be(0xEF);
            rawCsv[1].Should().Be(0xBB);
            rawCsv[2].Should().Be(0xBF);

            string csvText = Encoding.UTF8.GetString(rawCsv, 3, rawCsv.Length - 3);
            csvText.Should().Contain("日時,ID,操作者種別,操作者ID,接続元IP,アクション,対象リソース,結果,詳細JSON,直前ハッシュ,エントリハッシュ");
            csvText.Should().Contain("2026/12/11 00:30:00");
            csvText.Should().Contain("RECENT_ACTION");
            csvText.Should().NotContain("OLD_ACTION");

            // 2) JSON エクスポート(直前の CSV エクスポート自体も AUDIT_LOG_EXPORT として記録されるため 3 件)
            HttpResponseMessage jsonResp = await http.GetAsync("/api/v1/audit-logs/export?format=json");
            jsonResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument jsonDoc = JsonDocument.Parse(await jsonResp.Content.ReadAsStringAsync());
            jsonDoc.RootElement.GetProperty("totalCount").GetInt32().Should().Be(3);
            jsonDoc.RootElement.GetProperty("items").GetArrayLength().Should().Be(3);
            jsonDoc.RootElement.GetProperty("items").EnumerateArray()
                .Select(x => x.GetProperty("action").GetString())
                .Should().Contain(["OLD_ACTION", "RECENT_ACTION", "AUDIT_LOG_EXPORT"]);

            // 3) 不正形式および期間逆転は HTTP 400
            (await http.GetAsync("/api/v1/audit-logs/export?format=xml")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await http.GetAsync("/api/v1/audit-logs/export?format=csv&from=2026-12-12&to=2026-12-10")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_LOG_003_LogFilesApi_ListsDownloadsAndBlocksPathTraversal]
    /// ログファイル一覧・ダウンロード API がアクセス/システム種別と .log/.gz を正しく返却し、パストラバーサルを HTTP 400 で拒否することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LOG_003_LogFilesApi_ListsDownloadsAndBlocksPathTraversal()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp_logapi_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string outsideFile = Path.Combine(Path.GetTempPath(), $"outside_{Guid.NewGuid():N}.log");
        File.WriteAllText(outsideFile, "TOP_SECRET");

        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        try
        {
            string sysFile = Path.Combine(tempDir, "jinraiftpd-20261214.log");
            string accGzFile = Path.Combine(tempDir, "jinraiftpd-access-20261213.log.gz");
            string ignoredTxt = Path.Combine(tempDir, "notes.txt");
            await File.WriteAllTextAsync(sysFile, "[INFO] system started\r\n");
            await File.WriteAllBytesAsync(accGzFile, [0x1F, 0x8B, 0x08, 0x00, 0x01, 0x02]);
            await File.WriteAllTextAsync(ignoredTxt, "ignore");

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            builder.Services.AddJinraiFtpdManagementApi();

            await using WebApplication app = builder.Build();
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                db.Settings.Add(new SettingEntity
                {
                    Key = "ftp.settings",
                    Value = JsonSerializer.Serialize(new { logDirectory = tempDir }),
                    Generation = 1,
                    RequiresRestart = false,
                });
                await db.SaveChangesAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            try
            {
                var sessions = app.Services.GetRequiredService<ManagementSessionService>();
                string token = sessions.CreateSession(Guid.CreateVersion7(), "auditor1", ManagementRbac.RoleAuditor).Token;
                using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

                // 1) 一覧取得
                HttpResponseMessage listResp = await http.GetAsync("/api/v1/logs/files");
                listResp.StatusCode.Should().Be(HttpStatusCode.OK);
                LogFileListResponse? list = await listResp.Content.ReadFromJsonAsync<LogFileListResponse>();
                list.Should().NotBeNull();
                list!.Files.Should().HaveCount(2);
                list.Files.Should().ContainSingle(f => f.FileName == "jinraiftpd-20261214.log" && f.Category == "System" && f.CategoryDisplay == "システム" && !f.IsCompressed);
                list.Files.Should().ContainSingle(f => f.FileName == "jinraiftpd-access-20261213.log.gz" && f.Category == "Access" && f.CategoryDisplay == "アクセス" && f.IsCompressed);

                // 2) .log および .gz の正常ダウンロード
                HttpResponseMessage dlSys = await http.GetAsync("/api/v1/logs/files/jinraiftpd-20261214.log/download");
                dlSys.StatusCode.Should().Be(HttpStatusCode.OK);
                (await dlSys.Content.ReadAsStringAsync()).Should().Contain("system started");

                HttpResponseMessage dlAcc = await http.GetAsync("/api/v1/logs/files/jinraiftpd-access-20261213.log.gz/download");
                dlAcc.StatusCode.Should().Be(HttpStatusCode.OK);
                (await dlAcc.Content.ReadAsByteArrayAsync()).Should().Equal([0x1F, 0x8B, 0x08, 0x00, 0x01, 0x02]);

                // 3) パストラバーサルおよび非許可拡張子は HTTP 400 拒否
                (await http.GetAsync("/api/v1/logs/files/..%2Fsecret.log/download")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await http.GetAsync("/api/v1/logs/files/..%5Csecret.log/download")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await http.GetAsync("/api/v1/logs/files/notes.txt/download")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await http.GetAsync("/api/v1/logs/files/jinraiftpd-20990101.log/download")).StatusCode.Should().Be(HttpStatusCode.NotFound);

                // 4) TryResolveLogFilePath 直接検証
                LogExportService.TryResolveLogFilePath(tempDir, "../outside.log", out _, out string? err1, out _).Should().BeFalse();
                err1.Should().NotBeNullOrWhiteSpace();
                LogExportService.TryResolveLogFilePath(tempDir, Path.GetFileName(outsideFile), out _, out _, out bool notFound).Should().BeFalse();
                notFound.Should().BeTrue();
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }

            if (File.Exists(outsideFile))
            {
                File.Delete(outsideFile);
            }
        }
    }

    /// <summary>
    /// [UT_LOG_004_LogExportService_ResolvesRelativeLogsToRuntimeDefaultLogDirectory]
    /// DB の <c>logDirectory</c> が相対既定値(<c>"logs"</c> 等)または未設定であっても、カレントディレクトリ(Windows サービス時は <c>System32</c>)ではなく
    /// <see cref="ManagementHostRuntimeInfo.DefaultLogDirectory"/> 基準のログ一覧・ダウンロードが行われることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LOG_004_LogExportService_ResolvesRelativeLogsToRuntimeDefaultLogDirectory()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"vftp_svclog_{Guid.NewGuid():N}");
        string serviceLogDir = Path.Combine(tempRoot, "ProgramDataStyle", "logs");
        Directory.CreateDirectory(serviceLogDir);

        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        try
        {
            string sysFile = Path.Combine(serviceLogDir, "jinraiftpd-20261215.log");
            await File.WriteAllTextAsync(sysFile, "[INFO] service mode log\r\n");

            var runtimeInfo = new ManagementHostRuntimeInfo(
                ProductName: "JinraiFTPD",
                HostVersion: AppVersionInfo.Current,
                DataDirectory: Path.Combine(tempRoot, "ProgramDataStyle", "data"),
                ServerStartedAtUtc: DateTimeOffset.UtcNow,
                DefaultLogDirectory: serviceLogDir);

            // 直接パス解決ロジックの網羅検証
            string expectedServiceLogDir = Path.GetFullPath(serviceLogDir);
            LogExportService.ResolveEffectiveLogDirectory("logs", runtimeInfo).Should().Be(expectedServiceLogDir);
            LogExportService.ResolveEffectiveLogDirectory("./logs", runtimeInfo).Should().Be(expectedServiceLogDir);
            LogExportService.ResolveEffectiveLogDirectory(@".\logs", runtimeInfo).Should().Be(expectedServiceLogDir);
            LogExportService.ResolveEffectiveLogDirectory(null, runtimeInfo).Should().Be(expectedServiceLogDir);
            LogExportService.ResolveEffectiveLogDirectory(string.Empty, runtimeInfo).Should().Be(expectedServiceLogDir);

            string expectedSiblingDir = Path.Combine(Path.GetDirectoryName(expectedServiceLogDir)!, "custom-logs");
            LogExportService.ResolveEffectiveLogDirectory("custom-logs", runtimeInfo).Should().Be(Path.GetFullPath(expectedSiblingDir));

            string explicitAbs = Path.Combine(tempRoot, "explicit-abs-logs");
            LogExportService.ResolveEffectiveLogDirectory(explicitAbs, runtimeInfo).Should().Be(Path.GetFullPath(explicitAbs));

            LogExportService.ResolveEffectiveLogDirectory("logs", null)
                .Should().Be(Path.GetFullPath("logs", AppContext.BaseDirectory));

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            builder.Services.AddSingleton(runtimeInfo);
            builder.Services.AddJinraiFtpdManagementApi();

            await using WebApplication app = builder.Build();
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                db.Settings.Add(new SettingEntity
                {
                    Key = "ftp.settings",
                    Value = JsonSerializer.Serialize(new { logDirectory = "logs" }),
                    Generation = 1,
                    RequiresRestart = false,
                });
                await db.SaveChangesAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            try
            {
                var sessions = app.Services.GetRequiredService<ManagementSessionService>();
                string token = sessions.CreateSession(Guid.CreateVersion7(), "auditor-svc", ManagementRbac.RoleAuditor).Token;
                using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
                http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

                HttpResponseMessage listResp = await http.GetAsync("/api/v1/logs/files");
                listResp.StatusCode.Should().Be(HttpStatusCode.OK);
                LogFileListResponse? list = await listResp.Content.ReadFromJsonAsync<LogFileListResponse>();
                list.Should().NotBeNull();
                list!.LogDirectory.Should().Be(expectedServiceLogDir);
                list.Files.Should().ContainSingle(f => f.FileName == "jinraiftpd-20261215.log");

                HttpResponseMessage dlResp = await http.GetAsync("/api/v1/logs/files/jinraiftpd-20261215.log/download");
                dlResp.StatusCode.Should().Be(HttpStatusCode.OK);
                (await dlResp.Content.ReadAsStringAsync()).Should().Contain("service mode log");
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}

