// ============================================================================
// ファイル名 : PostQuantumKeyExchangeTests.cs
// 機能概要   : PreferPostQuantumKeyExchange 設定・IPC 配信・バックアップ・クラスタ同期・ダッシュボード/監査ログ伝播の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Host;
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
/// [PostQuantumKeyExchangeTests] 耐量子ハイブリッド鍵交換設定およびネゴシエーション結果伝播の単体・結合テストです。
/// </summary>
public sealed class PostQuantumKeyExchangeTests
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [UT_PQC_001_SettingsDefault_RoundTrip_IpcLimits_And_JfbakBackup]
    /// 既定値 true、GET/PUT /api/v1/settings 往復、RuntimeLimits 変換、および .jfbak バックアップ/リストア往復を検証します。
    /// </summary>
    [Fact]
    public async Task UT_PQC_001_SettingsDefault_RoundTrip_IpcLimits_And_JfbakBackup()
    {
        ServerSettingsRuntimeSnapshot.CreateDefault().PreferPostQuantumKeyExchange.Should().BeTrue();
        EngineRuntimeSettingsStore.ToRuntimeLimits(ServerSettingsRuntimeSnapshot.CreateDefault(), new EngineIpcOptions())
            .PreferPostQuantumKeyExchange.Should().BeTrue();
        EngineRuntimeSettingsStore.ToRuntimeLimits(
                ServerSettingsRuntimeSnapshot.CreateDefault() with { PreferPostQuantumKeyExchange = false },
                new EngineIpcOptions())
            .PreferPostQuantumKeyExchange.Should().BeFalse();

        await using var host = await TestHostFixture.CreateAsync();

        // 1. 既定値 true
        ServerSettingsDto? initial = await (await host.SendAdminAsync(HttpMethod.Get, "/api/v1/settings"))
            .Content.ReadFromJsonAsync<ServerSettingsDto>(JsonOpts);
        initial!.PreferPostQuantumKeyExchange.Should().BeTrue();

        // 2. false へ更新往復 & IPC 通知
        var updateFalse = new ServerSettingsUpdateRequest(
            21, 990, 8443, 50000, 50100, false, true, 100, 10,
            PreferPostQuantumKeyExchange: false);
        HttpResponseMessage putResp = await host.SendAdminAsync(HttpMethod.Put, "/api/v1/settings", updateFalse);
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        ServerSettingsDto? updated = await putResp.Content.ReadFromJsonAsync<ServerSettingsDto>(JsonOpts);
        updated!.PreferPostQuantumKeyExchange.Should().BeFalse();
        host.SettingsStore.GetCurrentSnapshot()!.PreferPostQuantumKeyExchange.Should().BeFalse();
        host.SettingsStore.BuildRuntimeLimits(new EngineIpcOptions()).PreferPostQuantumKeyExchange.Should().BeFalse();

        // 3. .jfbak バックアップ → true 変更 → リストアで false 復元
        const string pass = "PqcBackupPass!2026";
        using IServiceScope scope = host.App.Services.CreateScope();
        var backupSvc = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
        AdminOperationResult<BackupExportArtifact> exported = await backupSvc.ExportAsync(
            new BackupExportRequest("custom", [BackupCategoryIds.ServerSettings], pass, pass),
            host.SuperAdminId.ToString("D"),
            "127.0.0.1");
        exported.StatusCode.Should().Be(StatusCodes.Status200OK);

        (await host.SendAdminAsync(HttpMethod.Put, "/api/v1/settings", updateFalse with { PreferPostQuantumKeyExchange = true }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        host.SettingsStore.GetCurrentSnapshot()!.PreferPostQuantumKeyExchange.Should().BeTrue();

        AdminOperationResult<BackupRestoreResponse> restored = await backupSvc.RestoreAsync(
            new BackupRestoreRequest(exported.Value!.ContentUtf8, pass, "custom", [BackupCategoryIds.ServerSettings]),
            host.SuperAdminId.ToString("D"),
            "127.0.0.1");
        restored.StatusCode.Should().Be(StatusCodes.Status200OK);

        ServerSettingsDto? afterRestore = await (await host.SendAdminAsync(HttpMethod.Get, "/api/v1/settings"))
            .Content.ReadFromJsonAsync<ServerSettingsDto>(JsonOpts);
        afterRestore!.PreferPostQuantumKeyExchange.Should().BeFalse();
    }

    /// <summary>
    /// [UT_PQC_002_ClusterSnapshot_PropagatesPreferPostQuantumKeyExchange]
    /// クラスタスナップショット同期で PreferPostQuantumKeyExchange が Primary から Replica へ伝播することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_PQC_002_ClusterSnapshot_PropagatesPreferPostQuantumKeyExchange()
    {
        await using var primary = await TestHostFixture.CreateAsync();
        await using var replica = await TestHostFixture.CreateAsync();

        (await primary.SendAdminAsync(
            HttpMethod.Put,
            "/api/v1/settings",
            new ServerSettingsUpdateRequest(21, 990, 8443, 50000, 50100, false, true, 100, 10, PreferPostQuantumKeyExchange: false)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        BackupRestoreService.ClusterSnapshotDocument snapshot;
        using (IServiceScope pScope = primary.App.Services.CreateScope())
        {
            var pBackup = pScope.ServiceProvider.GetRequiredService<BackupRestoreService>();
            snapshot = await pBackup.ExportClusterSnapshotAsync(new ClusterSyncScope(SyncServerSettings: true), CancellationToken.None);
        }

        using (IServiceScope rScope = replica.App.Services.CreateScope())
        {
            var rBackup = rScope.ServiceProvider.GetRequiredService<BackupRestoreService>();
            await rBackup.ApplyClusterSnapshotAsync(snapshot, new ClusterSyncScope(SyncServerSettings: true), "system", "127.0.0.1", CancellationToken.None);
        }

        ServerSettingsDto? rSettings = await (await replica.SendAdminAsync(HttpMethod.Get, "/api/v1/settings"))
            .Content.ReadFromJsonAsync<ServerSettingsDto>(JsonOpts);
        rSettings!.PreferPostQuantumKeyExchange.Should().BeFalse();
    }

    /// <summary>
    /// [UT_PQC_003_DashboardAndAuditLog_PropagateNegotiatedKexMetadata]
    /// ダッシュボード DTO および認証成功監査ログへ KEX アルゴリズム名・耐量子保護フラグ・件数が正しく伝播することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_PQC_003_DashboardAndAuditLog_PropagateNegotiatedKexMetadata()
    {
        await using var host = await TestHostFixture.CreateAsync();

        using (IServiceScope seedScope = host.App.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var hasher = seedScope.ServiceProvider.GetRequiredService<PasswordHasher>();
            db.FtpUsers.Add(new FtpUserEntity
            {
                Id = Guid.NewGuid(),
                Username = "pqc-user",
                PasswordHash = hasher.HashPassword("StrongPass!123"),
                IsEnabled = true,
                HomeVirtualPath = "/",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var sessionManager = host.App.Services.GetRequiredService<ISessionManager>();
        var telemetry = host.App.Services.GetRequiredService<IDashboardTelemetryService>();

        VfsResult<ActiveSession> pqcAuth = await sessionManager.AuthenticateAsync(
            "engine-pqc", "pqc-user", "StrongPass!123", "127.0.0.1", 51001, true, "FTPS", "X25519MLKEM768", true);
        pqcAuth.IsSuccess.Should().BeTrue();
        pqcAuth.Value!.KeyExchangeAlgorithm.Should().Be("X25519MLKEM768");
        pqcAuth.Value.IsPostQuantumKeyExchange.Should().BeTrue();
        telemetry.RecordSessionAuthenticated(pqcAuth.Value);

        VfsResult<ActiveSession> classicAuth = await sessionManager.AuthenticateAsync(
            "engine-pqc", "pqc-user", "StrongPass!123", "127.0.0.1", 51002, true, "FTPS", "X25519", false);
        classicAuth.IsSuccess.Should().BeTrue();
        telemetry.RecordSessionAuthenticated(classicAuth.Value!);

        DashboardSnapshotDto? snap = await (await host.SendAdminAsync(HttpMethod.Get, "/api/v1/dashboard/snapshot"))
            .Content.ReadFromJsonAsync<DashboardSnapshotDto>(JsonOpts);
        snap.Should().NotBeNull();
        snap!.Server.PreferPostQuantumKeyExchange.Should().BeTrue();
        snap.Server.PostQuantumSessionCount.Should().Be(1);
        snap.Clients.Should().Contain(c => c.KeyExchangeAlgorithm == "X25519MLKEM768" && c.IsPostQuantumKeyExchange);
        snap.Clients.Should().Contain(c => c.KeyExchangeAlgorithm == "X25519" && !c.IsPostQuantumKeyExchange);

        using (IServiceScope verifyScope = host.App.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<AuditLogEntity> audits = await db.AuditLogs.AsNoTracking()
                .Where(a => a.Action == "FTP_LOGIN_SUCCESS")
                .ToListAsync();
            audits.Should().Contain(a => a.DetailJson.Contains("\"kex\":\"X25519MLKEM768\"") && a.DetailJson.Contains("\"isPostQuantumKex\":true"));
            audits.Should().Contain(a => a.DetailJson.Contains("\"kex\":\"X25519\"") && a.DetailJson.Contains("\"isPostQuantumKex\":false"));
        }
    }

    private sealed class TestHostFixture : IAsyncDisposable
    {
        public required WebApplication App { get; init; }
        public required HttpClient Client { get; init; }
        public required EngineRuntimeSettingsStore SettingsStore { get; init; }
        public required Guid SuperAdminId { get; init; }
        public required string SuperAdminToken { get; init; }
        public required string TempDir { get; init; }

        public static async Task<TestHostFixture> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-pqc-{Guid.NewGuid():N}");
            string dataDir = Path.Combine(tempDir, "data");
            string logsDir = Path.Combine(tempDir, "logs");
            string dbPath = Path.Combine(dataDir, "jinraiftpd.db");
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(logsDir);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-tests");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.6.0-test", dataDir, DateTimeOffset.UtcNow, null, logsDir));
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite($"Data Source={dbPath}"));
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddSingleton<PasswordHasher>();
            builder.Services.AddSingleton<IAuditLogService, AuditLogService>();
            builder.Services.AddSingleton<IUserAuthenticator, DbUserAuthenticator>();
            builder.Services.AddSingleton<ISessionManager, InMemorySessionManager>();
            builder.Services.AddSingleton<IDashboardTelemetryService, DashboardTelemetryService>();
            builder.Services.AddSingleton<EngineEventHub>();
            builder.Services.AddSingleton<EngineRuntimeSettingsStore>();
            builder.Services.AddSingleton<IServerSettingsRuntimeNotifier>(sp => sp.GetRequiredService<EngineRuntimeSettingsStore>());
            builder.Services.AddSingleton(new VfsRetentionOptions(InitialStartupDelay: TimeSpan.FromHours(1)));
            builder.Services.AddSingleton(new UpdateCheckOptions(InitialStartupDelay: TimeSpan.FromHours(1)));
            builder.Services.AddSingleton(new ClusterSyncOptions(TimeSpan.FromHours(1), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100)));
            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            Guid superId = Guid.CreateVersion7();
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;");
                await db.EnsureSqliteSchemaColumnsAsync();
                var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = superId,
                    Username = "admin",
                    PasswordHash = hasher.HashPassword("SuperPass!1234"),
                    Role = ManagementRbac.RoleSuperAdmin,
                });
                await db.SaveChangesAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string token = sessions.CreateSession(superId, "admin", ManagementRbac.RoleSuperAdmin).Token;
            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            return new TestHostFixture
            {
                App = app,
                Client = client,
                SettingsStore = app.Services.GetRequiredService<EngineRuntimeSettingsStore>(),
                SuperAdminId = superId,
                SuperAdminToken = token,
                TempDir = tempDir,
            };
        }

        public async Task<HttpResponseMessage> SendAdminAsync(HttpMethod method, string path, object? body = null)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", SuperAdminToken);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body);
            }

            return await Client.SendAsync(req);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(TempDir))
            {
                try { Directory.Delete(TempDir, recursive: true); } catch { }
            }
        }
    }
}
