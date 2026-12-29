// ============================================================================
// ファイル名 : UserWizardApiIntegrationTests.cs
// 機能概要   : レガシー SQLite DB 修復およびユーザーウィザード向け管理 API 統合テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.IntegrationTests.Management;

/// <summary>
/// レガシー SQLite スキーマからの自動修復と、ユーザーウィザード／グループ／マウント作成 API の連携を検証する統合テストクラスです。
/// </summary>
public sealed class UserWizardApiIntegrationTests : IAsyncLifetime
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"vftp_wiz_it_{Guid.NewGuid():N}");
    private string _dbPath = string.Empty;
    private int _port;
    private WebApplication? _app;
    private HttpClient _client = null!;
    private string _bearerToken = string.Empty;

    /// <summary>
    /// [InitializeAsync] 旧スキーマの SQLite DB を事前構築した上で管理 API ホストを起動し、ローカルブートストラップ認証を完了します。
    /// </summary>
    /// <returns>初期化完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：EnsureSqliteSchemaColumnsAsync によるカラム追加修復が起動時に実行されます。
    /// </remarks>
    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "legacy.db");
        _port = ReserveFreeTcpPort();

        // Pre-seed a legacy SQLite database missing all new ftp_users and mounts columns
        var seedOptions = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;
        await using (var seedDb = new JinraiFtpdDbContext(seedOptions))
        {
            await seedDb.Database.EnsureCreatedAsync();
            await seedDb.Database.ExecuteSqlRawAsync("""
                DROP TABLE IF EXISTS ftp_user_groups;
                DROP TABLE IF EXISTS ftp_users;
                DROP TABLE IF EXISTS mounts;
                CREATE TABLE ftp_users (
                    id TEXT NOT NULL PRIMARY KEY,
                    username TEXT NOT NULL UNIQUE,
                    password_hash TEXT NOT NULL,
                    is_enabled INTEGER NOT NULL DEFAULT 1,
                    home_virtual_path TEXT NOT NULL DEFAULT '/',
                    max_concurrent_sessions INTEGER NOT NULL DEFAULT 0,
                    max_concurrent_transfers INTEGER NOT NULL DEFAULT 0,
                    bandwidth_limit_bps INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                CREATE TABLE ftp_user_groups (
                    user_id TEXT NOT NULL,
                    group_id TEXT NOT NULL,
                    assigned_at TEXT NOT NULL,
                    PRIMARY KEY (user_id, group_id)
                );
                CREATE TABLE mounts (
                    id TEXT NOT NULL PRIMARY KEY,
                    virtual_path TEXT NOT NULL UNIQUE,
                    provider_type TEXT NOT NULL,
                    provider_config_enc TEXT NOT NULL,
                    is_read_only INTEGER NOT NULL DEFAULT 0,
                    is_enabled INTEGER NOT NULL DEFAULT 1,
                    created_at TEXT NOT NULL
                );
                """);
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("integration-tests");
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, _port));
        builder.Services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, $"Data Source={_dbPath}"));
        builder.Services.AddJinraiFtpdManagementApi();
        builder.Services.AddScoped<IAuditLogService, AuditLogService>();

        _app = builder.Build();
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteWalModeAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        _app.UseJinraiFtpdManagementApi();
        await _app.StartAsync();

        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{_port}") };
        var sessions = _app.Services.GetRequiredService<ManagementSessionService>();
        HttpResponseMessage authResp = await _client.PostAsJsonAsync(
            "/api/v1/auth/local-bootstrap",
            new LocalBootstrapRequest(sessions.CurrentLocalBootstrapToken!));
        authResp.EnsureSuccessStatusCode();
        AuthTokenResponse token = (await authResp.Content.ReadFromJsonAsync<AuthTokenResponse>())!;
        _bearerToken = token.AccessToken;
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _bearerToken);
    }

    /// <summary>
    /// [DisposeAsync] HttpClient と WebApplication を破棄し、SQLite 接続プールをクリアした上で一時ディレクトリを削除します。
    /// </summary>
    /// <returns>解放処理の完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：Windows 環境でのファイルロック回避のため SqliteConnection.ClearAllPools を呼び出します。
    /// </remarks>
    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup of temp SQLite directory
            }
        }
    }

    /// <summary>
    /// [IT_UserWizard_PostAndGetUsers_WorksWithLegacyDbRepairAndEmptyStrings] 空文字フィールドやエイリアスを含むウィザード形式のユーザー作成・取得、バリデーションエラー、グループ冪等作成、およびマウント作成を検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public async Task IT_UserWizard_PostAndGetUsers_WorksWithLegacyDbRepairAndEmptyStrings()
    {
        // 1. 4-step wizard payload with empty strings for unselected groupId/expiresAt and IgnoreMaxUsers alias
        string payloadJson = """
            {
              "username": "wizuser1",
              "password": "StrongWizardPass!1",
              "groupId": "",
              "userLevel": "Super",
              "homeVirtualPath": "/",
              "isEnabled": true,
              "expiresAt": "",
              "uploadSpeedLimitKbps": 256,
              "downloadSpeedLimitKbps": 512,
              "ignoreIpCheck": true,
              "ignoreMaxUsers": true,
              "memo": "created via wizard"
            }
            """;

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users")
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage resp1 = await _client.SendAsync(req1);
        resp1.StatusCode.Should().Be(HttpStatusCode.Created);
        FtpUserDto created1 = (await resp1.Content.ReadFromJsonAsync<FtpUserDto>())!;
        created1.Username.Should().Be("wizuser1");
        created1.UserLevel.Should().Be("Super");
        created1.ExpiresAtUtc.Should().BeNull();
        created1.UploadSpeedLimitKbps.Should().Be(256);
        created1.DownloadSpeedLimitKbps.Should().Be(512);
        created1.IgnoreIpCheck.Should().BeTrue();
        created1.IgnoreMaxUsersLimit.Should().BeTrue();
        created1.Memo.Should().Be("created via wizard");

        // 2. Wizard payload with expiresAt (+3 days) and inline groupName
        string expIso = DateTimeOffset.UtcNow.AddDays(3).ToString("O");
        string payloadJson2 = $$"""
            {
              "username": "wizuser2",
              "password": "StrongWizardPass!2",
              "groupName": "WizardGroup",
              "userLevel": "Normal",
              "homeVirtualPath": "/Upload",
              "isEnabled": true,
              "expiresAt": "{{expIso}}",
              "uploadSpeedLimitKbps": 0,
              "downloadSpeedLimitKbps": 0,
              "ignoreIpCheck": false,
              "ignoreMaxUsers": false,
              "memo": ""
            }
            """;

        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users")
        {
            Content = new StringContent(payloadJson2, Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage resp2 = await _client.SendAsync(req2);
        resp2.StatusCode.Should().Be(HttpStatusCode.Created);
        FtpUserDto created2 = (await resp2.Content.ReadFromJsonAsync<FtpUserDto>())!;
        created2.GroupIds.Should().HaveCount(1);
        created2.ExpiresAtUtc.Should().NotBeNull();

        // 3. Verify GET /api/v1/users returns both created users
        List<FtpUserDto> allUsers = (await _client.GetFromJsonAsync<List<FtpUserDto>>("/api/v1/users"))!;
        allUsers.Select(u => u.Username).Should().Contain(["wizuser1", "wizuser2"]);

        // 4. Short password validation returns descriptive Japanese error message
        string invalidPayload = """
            {
              "username": "wizshort",
              "password": "123",
              "groupId": "",
              "userLevel": "Normal",
              "homeVirtualPath": "/",
              "isEnabled": true,
              "expiresAt": ""
            }
            """;
        using var req3 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users")
        {
            Content = new StringContent(invalidPayload, Encoding.UTF8, "application/json"),
        };
        HttpResponseMessage resp3 = await _client.SendAsync(req3);
        resp3.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        string errBody = await resp3.Content.ReadAsStringAsync();
        using var errDoc = JsonDocument.Parse(errBody);
        errDoc.RootElement.GetProperty("error").GetString().Should().Contain("8 文字以上");

        // 5. Group creation idempotency for Setup Step 2 (existing same-name group returns 200 OK with same ID)
        HttpResponseMessage gResp1 = await _client.PostAsJsonAsync("/api/v1/groups", new FtpGroupUpsertRequest("ftp-admins", "Admins", true));
        gResp1.StatusCode.Should().Be(HttpStatusCode.Created);
        FtpGroupDto g1 = (await gResp1.Content.ReadFromJsonAsync<FtpGroupDto>())!;

        HttpResponseMessage gResp2 = await _client.PostAsJsonAsync("/api/v1/groups", new FtpGroupUpsertRequest("ftp-admins", "Admins", true));
        gResp2.StatusCode.Should().Be(HttpStatusCode.OK);
        FtpGroupDto g2 = (await gResp2.Content.ReadFromJsonAsync<FtpGroupDto>())!;
        g2.Id.Should().Be(g1.Id);

        // 6. Mount creation with createDirectoryIfNotExists: true creates missing local folder, rejects traversal
        string autoDir = Path.Combine(_tempDir, "auto_ftproot");
        Directory.Exists(autoDir).Should().BeFalse();
        HttpResponseMessage mResp = await _client.PostAsJsonAsync(
            "/api/v1/mounts",
            new MountUpsertRequest("/", "Local", autoDir, false, true, CreateDirectoryIfNotExists: true));
        mResp.EnsureSuccessStatusCode();
        Directory.Exists(autoDir).Should().BeTrue();

        string badTraversal = Path.Combine(_tempDir, "..", "escape_attempt");
        HttpResponseMessage mBadResp = await _client.PostAsJsonAsync(
            "/api/v1/mounts",
            new MountUpsertRequest("/escape", "Local", badTraversal, false, true, CreateDirectoryIfNotExists: true));
        mBadResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// [ReserveFreeTcpPort] ループバックアドレス上で空き TCP ポートを一時確保してポート番号を返します。
    /// </summary>
    /// <returns>取得された空き TCP ポート番号。</returns>
    /// <remarks>
    /// 注意点：ソケット解放後から Kestrel バインドまでの間に稀に他プロセスと競合する可能性があります。
    /// </remarks>
    private static int ReserveFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

