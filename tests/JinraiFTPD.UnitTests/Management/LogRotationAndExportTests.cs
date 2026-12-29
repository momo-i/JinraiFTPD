// ============================================================================
// ファイル名 : LogRotationAndExportTests.cs
// 機能概要   : ログローテーション(保持日数・GZip 圧縮・連番衝突回避)・監査ログ CSV/JSON エクスポート・ログファイル一覧/ダウンロード API を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-29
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
        builder.Logging.ConfigureTestLogging("unit-tests");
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
            builder.Logging.ConfigureTestLogging("unit-tests");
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
            builder.Logging.ConfigureTestLogging("unit-tests");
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

    /// <summary>
    /// [UT_LOG_005_SystemLogsJapaneseAndActorDisplayNameResolution_PreservesAuditHashChain]
    /// システムログの日本語出力・設定更新ログの管理者名出力、監査ログ API / CSV / JSON の操作者名バッチ解決とキーワード検索、
    /// ハッシュチェーン整合性維持、およびアクティブセッション一覧の管理者ユーザー名返却を検証します。
    /// </summary>
    [Fact]
    public async Task UT_LOG_005_SystemLogsJapaneseAndActorDisplayNameResolution_PreservesAuditHashChain()
    {
        // 1) DashboardTelemetryService の各イベントが日本語メッセージで記録されること
        var tel = new DashboardTelemetryService();
        tel.RecordEngineConnected("engine-01");
        tel.RecordSessionAuthenticated(new JinraiFTPD.Application.Auth.ActiveSession(
            SessionToken: "tok-log-005",
            EngineId: "engine-01",
            UserId: Guid.NewGuid(),
            Username: "alice",
            HomeVirtualPath: JinraiFTPD.Core.VirtualPath.Root,
            BandwidthLimitBps: 0,
            GroupIds: [],
            ExpiresAtUtc: DateTimeOffset.UtcNow.AddHours(1),
            ClientIp: "192.0.2.50",
            UserLevel: "Normal",
            GroupNames: ["users"],
            Protocol: "FTPS"));
        tel.RecordTransferStarted("tok-log-005", isDownload: false, virtualPath: "/up.bin", totalBytes: 1024);
        tel.RecordTransferCompleted("tok-log-005", isDownload: false, totalBytes: 512, succeeded: false);
        tel.RecordAclDenied("tok-log-005", "alice", "/secret", "explicit_deny");
        tel.RecordSessionClosed("tok-log-005", "DISCONNECT");
        tel.RecordEngineDisconnected("engine-01");

        IReadOnlyList<LiveLogEntry> logs = tel.GetLogs(0, JinraiFtpdLogLevel.Trace);
        logs.Select(l => l.Message).Should().Contain(m => m.Contains("engine-01") && m.Contains("準備が完了しました"));
        logs.Select(l => l.Message).Should().Contain(m => m.Contains("alice(users)") && m.Contains("がログインしました。"));
        logs.Select(l => l.Message).Should().Contain(m => m.Contains("/up.bin") && m.Contains("転送が中断されました"));
        logs.Select(l => l.Message).Should().Contain(m => m.Contains("/secret") && m.Contains("アクセスが拒否されました"));
        logs.Select(l => l.Message).Should().Contain(m => m.Contains("セッションが終了しました (DISCONNECT)"));
        logs.Select(l => l.Message).Should().Contain(m => m.Contains("engine-01") && m.Contains("が切断されました。"));

        // 2) 実管理 API: 設定更新システムログのユーザー名出力・監査ログ操作者名解決・ハッシュチェーン維持・セッションユーザー名返却
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        Guid adminId = Guid.CreateVersion7();
        Guid ftpUserId = Guid.CreateVersion7();
        Guid unknownId = Guid.CreateVersion7();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddJinraiFtpdManagementApi();

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();

            db.AdminUsers.Add(new AdminUserEntity
            {
                Id = adminId,
                Username = "superadmin",
                PasswordHash = "hash",
                Role = ManagementRbac.RoleSuperAdmin,
                TotpEnabled = false,
            });
            db.FtpUsers.Add(new FtpUserEntity
            {
                Id = ftpUserId,
                Username = "alice",
                PasswordHash = "hash",
                HomeVirtualPath = "/",
                IsEnabled = true,
                UserLevel = "Normal",
            });
            await db.SaveChangesAsync();

            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
            await audit.RecordAsync(new AuditLogEntryInput("Admin", adminId.ToString("D"), "127.0.0.1", "ADMIN_ACTION", "sys", "Success", "{}"));
            await audit.RecordAsync(new AuditLogEntryInput("FtpUser", ftpUserId.ToString("D"), "192.0.2.10", "FTP_LOGIN_SUCCESS", "ftp:alice", "Success", "{}"));
            await audit.RecordAsync(new AuditLogEntryInput("Admin", unknownId.ToString("D"), "127.0.0.1", "DELETED_ADMIN_ACTION", "sys", "Success", "{}"));
            await audit.RecordAsync(new AuditLogEntryInput("System", "system", "127.0.0.1", "SYSTEM_EVENT", "sys", "Success", "{}"));
        }

        app.UseJinraiFtpdManagementApi();
        await app.StartAsync();

        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            var apiTelemetry = app.Services.GetRequiredService<IDashboardTelemetryService>();
            string token = sessions.CreateSession(adminId, "superadmin", ManagementRbac.RoleSuperAdmin).Token;
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            // 設定更新のシステムログに GUID ではなく 'superadmin' が出ること
            var updateReq = new ServerSettingsUpdateRequest(
                21, 990, 8443, 50000, 50100, false, true, 100, 10,
                ServerName: "JinraiTest");
            HttpResponseMessage putResp = await http.PutAsJsonAsync("/api/v1/settings", updateReq);
            putResp.StatusCode.Should().Be(HttpStatusCode.OK);
            apiTelemetry.GetLogs(0, JinraiFtpdLogLevel.Trace)
                .Select(l => l.Message)
                .Should().Contain(m => m.Contains("管理者 'superadmin' がサーバー設定を更新しました") && !m.Contains(adminId.ToString("D")));

            // 監査ログ一覧 API で GUID がユーザー名へ解決され、未解決・system は元値フォールバックすること
            HttpResponseMessage auditResp = await http.GetAsync("/api/v1/audit-logs?page=1&pageSize=50");
            auditResp.StatusCode.Should().Be(HttpStatusCode.OK);
            AuditLogPageResponse? page = await auditResp.Content.ReadFromJsonAsync<AuditLogPageResponse>();
            page.Should().NotBeNull();
            page!.Items.Single(i => i.Action == "ADMIN_ACTION").ActorDisplayName.Should().Be("superadmin");
            page.Items.Single(i => i.Action == "ADMIN_ACTION").ActorId.Should().Be(adminId.ToString("D"));
            page.Items.Single(i => i.Action == "FTP_LOGIN_SUCCESS").ActorDisplayName.Should().Be("alice");
            page.Items.Single(i => i.Action == "DELETED_ADMIN_ACTION").ActorDisplayName.Should().Be(unknownId.ToString("D"));
            page.Items.Single(i => i.Action == "SYSTEM_EVENT").ActorDisplayName.Should().Be("system");

            // ユーザー名でのキーワード検索が動作すること
            HttpResponseMessage kwResp = await http.GetAsync("/api/v1/audit-logs?keyword=superadmin");
            kwResp.StatusCode.Should().Be(HttpStatusCode.OK);
            AuditLogPageResponse? kwPage = await kwResp.Content.ReadFromJsonAsync<AuditLogPageResponse>();
            kwPage!.Items.Should().Contain(i => i.Action == "ADMIN_ACTION");
            kwPage.Items.Should().Contain(i => i.Action == "SETTINGS_UPDATE");

            // CSV / JSON エクスポートに操作者名が含まれること
            HttpResponseMessage csvResp = await http.GetAsync("/api/v1/audit-logs/export?format=csv");
            csvResp.StatusCode.Should().Be(HttpStatusCode.OK);
            byte[] rawCsv = await csvResp.Content.ReadAsByteArrayAsync();
            string csvText = Encoding.UTF8.GetString(rawCsv, 3, rawCsv.Length - 3);
            csvText.Should().Contain("日時,ID,操作者種別,操作者ID,接続元IP,アクション,対象リソース,結果,詳細JSON,直前ハッシュ,エントリハッシュ,操作者名");
            csvText.Should().Contain("superadmin");
            csvText.Should().Contain("alice");

            HttpResponseMessage jsonResp = await http.GetAsync("/api/v1/audit-logs/export?format=json");
            jsonResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument jsonDoc = JsonDocument.Parse(await jsonResp.Content.ReadAsStringAsync());
            jsonDoc.RootElement.GetProperty("items").EnumerateArray()
                .Single(x => x.GetProperty("action").GetString() == "FTP_LOGIN_SUCCESS")
                .GetProperty("actorDisplayName").GetString().Should().Be("alice");

            // ハッシュチェーン検証が 100% 正常通過すること
            HttpResponseMessage verifyResp = await http.PostAsync("/api/v1/audit-logs/verify-integrity", null);
            verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
            AuditIntegrityResponse? verify = await verifyResp.Content.ReadFromJsonAsync<AuditIntegrityResponse>();
            verify.Should().NotBeNull();
            verify!.IsValid.Should().BeTrue();
            verify.CheckedCount.Should().BeGreaterThanOrEqualTo(6);

            // アクティブセッション一覧で AdminUsername が返却されること
            HttpResponseMessage sessResp = await http.GetAsync("/api/v1/auth/sessions");
            sessResp.StatusCode.Should().Be(HttpStatusCode.OK);
            List<ActiveAdminSessionDto>? sessList = await sessResp.Content.ReadFromJsonAsync<List<ActiveAdminSessionDto>>();
            sessList.Should().NotBeNull();
            sessList!.Should().ContainSingle();
            sessList[0].AdminUsername.Should().Be("superadmin");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_LOG_006_LogFileContentPreview_PlainGzipTailQueryTraversalAndSizeLimit]
    /// GET /api/v1/logs/files/{fileName}/content の .log / .gz 透過展開、tailLines クランプ、
    /// query 大文字小文字非区別絞り込み、パストラバーサル/破損 .gz 拒否、および安全上限打ち切りを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LOG_006_LogFileContentPreview_PlainGzipTailQueryTraversalAndSizeLimit()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-log-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            // .log (80 行: 偶数行は WARN、奇数行は INFO)
            string plainPath = Path.Combine(tempDir, "jinraiftpd-20261229.log");
            var plainLines = Enumerable.Range(1, 80)
                .Select(i => i % 2 == 0
                    ? $"2026-12-29 10:00:{i % 60:00} [WARN] warn-entry-{i}"
                    : $"2026-12-29 10:00:{i % 60:00} [INFO] info-entry-{i}")
                .ToArray();
            await File.WriteAllLinesAsync(plainPath, plainLines, new UTF8Encoding(false));

            // .log.gz (GZip 圧縮 120 行)
            string gzPath = Path.Combine(tempDir, "jinraiftpd-access-20261228.log.gz");
            var gzLines = Enumerable.Range(1, 120)
                .Select(i => $"2026-12-28 09:00:{i % 60:00} [INFO] user=alice seq={i}")
                .ToArray();
            await using (var gzOut = new FileStream(gzPath, FileMode.Create, FileAccess.Write))
            await using (var gzip = new GZipStream(gzOut, CompressionLevel.Optimal))
            await using (var writer = new StreamWriter(gzip, new UTF8Encoding(false)))
            {
                foreach (string line in gzLines)
                {
                    await writer.WriteLineAsync(line);
                }
            }

            // 破損 .gz
            string corruptGzPath = Path.Combine(tempDir, "jinraiftpd-corrupt-20261227.log.gz");
            await File.WriteAllBytesAsync(corruptGzPath, [0x1F, 0x8B, 0x08, 0xFF, 0x00, 0x01, 0x02]);

            await using var conn = new SqliteConnection("DataSource=:memory:");
            await conn.OpenAsync();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-tests");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(conn));
            builder.Services.AddJinraiFtpdManagementApi();

            await using WebApplication app = builder.Build();
            await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
            {
                JinraiFtpdDbContext db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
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

                // 1) .log + tailLines=10 (最小 50 にクランプ)
                HttpResponseMessage plainResp = await http.GetAsync("/api/v1/logs/files/jinraiftpd-20261229.log/content?tailLines=10");
                plainResp.StatusCode.Should().Be(HttpStatusCode.OK);
                LogFileContentResponse? plainDto = await plainResp.Content.ReadFromJsonAsync<LogFileContentResponse>();
                plainDto.Should().NotBeNull();
                plainDto!.IsCompressed.Should().BeFalse();
                plainDto.Truncated.Should().BeFalse();
                plainDto.TotalMatchedLineCount.Should().Be(80);
                plainDto.ReturnedLineCount.Should().Be(50);
                plainDto.Lines.First().Should().Contain("info-entry-31");
                plainDto.Lines.Last().Should().Contain("warn-entry-80");

                // 2) .log + query 大文字小文字非区別絞り込み
                HttpResponseMessage qResp = await http.GetAsync("/api/v1/logs/files/jinraiftpd-20261229.log/content?tailLines=500&query=warn");
                qResp.StatusCode.Should().Be(HttpStatusCode.OK);
                LogFileContentResponse? qDto = await qResp.Content.ReadFromJsonAsync<LogFileContentResponse>();
                qDto.Should().NotBeNull();
                qDto!.TotalMatchedLineCount.Should().Be(40);
                qDto.ReturnedLineCount.Should().Be(40);
                qDto.Lines.Should().AllSatisfy(l => l.Should().Contain("[WARN]"));

                // 3) .gz 透過展開 + tailLines=99999 (最大 2000 にクランプ、全 120 行返却)
                HttpResponseMessage gzResp = await http.GetAsync("/api/v1/logs/files/jinraiftpd-access-20261228.log.gz/content?tailLines=99999");
                gzResp.StatusCode.Should().Be(HttpStatusCode.OK);
                LogFileContentResponse? gzDto = await gzResp.Content.ReadFromJsonAsync<LogFileContentResponse>();
                gzDto.Should().NotBeNull();
                gzDto!.IsCompressed.Should().BeTrue();
                gzDto.Truncated.Should().BeFalse();
                gzDto.TotalMatchedLineCount.Should().Be(120);
                gzDto.ReturnedLineCount.Should().Be(120);
                gzDto.Lines.First().Should().Contain("seq=1");
                gzDto.Lines.Last().Should().Contain("seq=120");

                // 4) パストラバーサル・非許可拡張子・破損 .gz は HTTP 400、未存在は HTTP 404
                (await http.GetAsync("/api/v1/logs/files/..%2Fsecret.log/content")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await http.GetAsync("/api/v1/logs/files/..%5Csecret.log/content")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await http.GetAsync("/api/v1/logs/files/notes.txt/content")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await http.GetAsync("/api/v1/logs/files/jinraiftpd-corrupt-20261227.log.gz/content")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
                (await http.GetAsync("/api/v1/logs/files/jinraiftpd-20990101.log/content")).StatusCode.Should().Be(HttpStatusCode.NotFound);

                // 5) 展開読み取り上限ガード (Zip Bomb / 巨大ファイル対策)
                await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
                {
                    JinraiFtpdDbContext db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                    LogExportService svc = scope.ServiceProvider.GetRequiredService<LogExportService>();
                    AdminOperationResult<LogFileContentResponse> truncRes = await svc.ReadLogFileContentAsync(
                        db,
                        "jinraiftpd-access-20261228.log.gz",
                        tailLines: 200,
                        query: null,
                        ct: CancellationToken.None,
                        maxReadBytesOverride: 256);
                    truncRes.StatusCode.Should().Be(Microsoft.AspNetCore.Http.StatusCodes.Status200OK);
                    truncRes.Value.Should().NotBeNull();
                    truncRes.Value!.Truncated.Should().BeTrue();
                    truncRes.Value.ReturnedLineCount.Should().BeLessThan(120);
                }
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
        }
    }
}

