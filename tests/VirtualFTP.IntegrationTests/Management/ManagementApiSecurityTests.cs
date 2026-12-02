// ============================================================================
// ファイル名 : ManagementApiSecurityTests.cs
// 機能概要   : 管理 API の認証ロックアウト・RBAC・Ed25519 リプレイ防止・Cookie/CSRF 検証テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-26
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api;
using VirtualFTP.Management.Api.Auth;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;

namespace VirtualFTP.IntegrationTests.Management;

/// <summary>
/// 管理 API のセキュリティ制御（ロックアウト、RBAC、公開鍵チャレンジ応答、Cookie セッションと CSRF 保護）を検証する統合テストクラスです。
/// </summary>
public sealed class ManagementApiSecurityTests : IAsyncLifetime
{
    private SqliteConnection? _sqliteConn;
    private WebApplication? _app;
    private HttpClient? _client;

    /// <summary>
    /// [InitializeAsync] インメモリ SQLite DB を使用した管理 API ホストおよび HttpClient を初期化します。
    /// </summary>
    /// <returns>初期化完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：インメモリ SQLite 接続をフィールドに保持し、テスト終了までスキーマを維持します。
    /// </remarks>
    public async Task InitializeAsync()
    {
        _sqliteConn = new SqliteConnection("Data Source=:memory:");
        await _sqliteConn.OpenAsync();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<VirtualFtpDbContext>(opt => opt.UseSqlite(_sqliteConn));
        builder.Services.AddVirtualFtpManagementApi();

        _app = builder.Build();
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        _app.UseVirtualFtpManagementApi();
        await _app.StartAsync();
        _client = new HttpClient { BaseAddress = new Uri(_app.Urls.First()) };
    }

    /// <summary>
    /// [DisposeAsync] HttpClient、WebApplication およびインメモリ SQLite 接続を破棄します。
    /// </summary>
    /// <returns>解放処理の完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (_sqliteConn is not null)
        {
            await _sqliteConn.DisposeAsync();
        }
    }

    /// <summary>
    /// [ST007_FiveConsecutiveFailedLogins_LockOutAdminAndRecordAuditLog] 5 回連続のログイン失敗で管理者アカウントがロックアウト（423 Locked）され監査ログが記録されることを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ロックアウト中は正しいパスワードでも 423 Locked が返されます。
    /// </remarks>
    [Fact]
    public async Task ST007_FiveConsecutiveFailedLogins_LockOutAdminAndRecordAuditLog()
    {
        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            db.AdminUsers.Add(new AdminUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "locktest",
                PasswordHash = hasher.HashPassword("CorrectPass!123"),
                Role = ManagementRbac.RoleOperator,
                TotpEnabled = false,
            });
            await db.SaveChangesAsync();
        }

        for (int i = 0; i < 4; i++)
        {
            HttpResponseMessage fail = await _client!.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginRequest("locktest", "WrongPass!"));
            fail.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        HttpResponseMessage fifthFail = await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("locktest", "WrongPass!"));
        fifthFail.StatusCode.Should().Be(HttpStatusCode.Locked);

        // Even correct password is rejected while locked out
        HttpResponseMessage duringLock = await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("locktest", "CorrectPass!123"));
        duringLock.StatusCode.Should().Be(HttpStatusCode.Locked);

        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            bool hasLockAudit = await db.AuditLogs.AnyAsync(a => a.Action == "ADMIN_LOCKOUT");
            hasLockAudit.Should().BeTrue();
        }
    }

    /// <summary>
    /// [ST008_AuditorRole_Receives403OnMutatingEndpoints] Auditor ロールが変更系エンドポイントで 403 Forbidden、参照系エンドポイントで 200 OK となることを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public async Task ST008_AuditorRole_Receives403OnMutatingEndpoints()
    {
        string auditorToken;
        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            var sessions = scope.ServiceProvider.GetRequiredService<ManagementSessionService>();
            var auditor = new AdminUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "auditor",
                Role = ManagementRbac.RoleAuditor,
            };
            db.AdminUsers.Add(auditor);
            await db.SaveChangesAsync();
            auditorToken = sessions.CreateSession(auditor.Id, auditor.Username, auditor.Role).Token;
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mounts");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auditorToken);
        req.Content = JsonContent.Create(new MountUpsertRequest("/Public", "Local", "/srv/pub", false, true));

        HttpResponseMessage resp = await _client!.SendAsync(req);
        resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var readReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/status");
        readReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auditorToken);
        HttpResponseMessage readResp = await _client.SendAsync(readReq);
        readResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// [ST009_Ed25519NonceReplay_IsRejectedWith401] Ed25519 チャレンジ署名の初回検証が成功し、同一署名の再送（リプレイ）が 401 Unauthorized で拒否されることを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：BouncyCastle によりテスト用の Ed25519 鍵ペアと署名を動的に生成します。
    /// </remarks>
    [Fact]
    public async Task ST009_Ed25519NonceReplay_IsRejectedWith401()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        AsymmetricCipherKeyPair pair = generator.GenerateKeyPair();
        var pub = (Ed25519PublicKeyParameters)pair.Public;
        var priv = (Ed25519PrivateKeyParameters)pair.Private;
        string pubBase64 = Convert.ToBase64String(pub.GetEncoded());

        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            var admin = new AdminUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "desktop-admin",
                Role = ManagementRbac.RoleSuperAdmin,
            };
            admin.Credentials.Add(new AdminCredentialEntity
            {
                Id = Guid.CreateVersion7(),
                AdminUserId = admin.Id,
                CredentialType = "Ed25519PublicKey",
                KeyIdentifier = "key-1",
                PublicKeyOrHash = pubBase64,
            });
            db.AdminUsers.Add(admin);
            await db.SaveChangesAsync();
        }

        HttpResponseMessage chResp = await _client!.PostAsJsonAsync(
            "/api/v1/auth/pubkey/challenge",
            new PubkeyChallengeRequest("desktop-admin", "key-1"));
        chResp.StatusCode.Should().Be(HttpStatusCode.OK);
        PubkeyChallengeResponse challenge = (await chResp.Content.ReadFromJsonAsync<PubkeyChallengeResponse>())!;

        byte[] nonce = Convert.FromBase64String(challenge.NonceBase64);
        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(nonce, 0, nonce.Length);
        string sigBase64 = Convert.ToBase64String(signer.GenerateSignature());

        var verifyReq = new PubkeyVerifyRequest(challenge.ChallengeId, pubBase64, sigBase64);

        // First submission succeeds
        HttpResponseMessage first = await _client!.PostAsJsonAsync("/api/v1/auth/pubkey/verify", verifyReq);
        first.StatusCode.Should().Be(HttpStatusCode.OK);

        // Replay of the exact same signed response is rejected with 401
        HttpResponseMessage replay = await _client!.PostAsJsonAsync("/api/v1/auth/pubkey/verify", verifyReq);
        replay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// [ST010_CookieSession_PersistsAcrossRequestsEnforcesCsrfAndRevokesOnLogout] Cookie セッションの属性、状態復元、CSRF ヘッダー検証（403/200）、およびログアウト後の失効（401）を検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：Set-Cookie 属性（HttpOnly / Secure / SameSite=Strict / Path=/ / Expires）をすべて検証します。
    /// </remarks>
    [Fact]
    public async Task ST010_CookieSession_PersistsAcrossRequestsEnforcesCsrfAndRevokesOnLogout()
    {
        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            db.AdminUsers.Add(new AdminUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "cookieadmin",
                PasswordHash = hasher.HashPassword("CookiePass!123"),
                Role = ManagementRbac.RoleSuperAdmin,
                TotpEnabled = false,
            });
            await db.SaveChangesAsync();
        }

        // 1) Login issues HttpOnly + Secure + SameSite=Strict persistent cookie jinrai_session
        HttpResponseMessage loginResp = await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("cookieadmin", "CookiePass!123"));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        loginResp.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? setCookies).Should().BeTrue();
        string sessionSetCookie = setCookies!.Single(c => c.StartsWith($"{ManagementSessionService.SessionCookieName}=", StringComparison.Ordinal));
        sessionSetCookie.ToLowerInvariant().Should().Contain("httponly");
        sessionSetCookie.ToLowerInvariant().Should().Contain("secure");
        sessionSetCookie.ToLowerInvariant().Should().Contain("samesite=strict");
        sessionSetCookie.ToLowerInvariant().Should().Contain("path=/");
        sessionSetCookie.ToLowerInvariant().Should().Contain("expires=");

        string cookiePair = sessionSetCookie.Split(';')[0];

        // 2) GET /api/v1/auth/session succeeds with Cookie alone (F5 / browser reopen restore)
        using (var sessReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/session"))
        {
            sessReq.Headers.Add("Cookie", cookiePair);
            HttpResponseMessage sessResp = await _client!.SendAsync(sessReq);
            sessResp.StatusCode.Should().Be(HttpStatusCode.OK);
            SessionStatusResponse? status = await sessResp.Content.ReadFromJsonAsync<SessionStatusResponse>();
            status.Should().NotBeNull();
            status!.Authenticated.Should().BeTrue();
            status.Username.Should().Be("cookieadmin");
            status.Role.Should().Be(ManagementRbac.RoleSuperAdmin);
            status.SessionTimeoutSeconds.Should().Be(0);
        }

        // 3) State-changing request with Cookie but WITHOUT X-Requested-With or same Origin -> 403 CSRF rejected
        var updatePayload = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10,
            AdminSessionTimeoutSeconds: 300);

        using (var csrfFailReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings"))
        {
            csrfFailReq.Headers.Add("Cookie", cookiePair);
            csrfFailReq.Content = JsonContent.Create(updatePayload);
            HttpResponseMessage csrfFailResp = await _client.SendAsync(csrfFailReq);
            csrfFailResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 4) State-changing request with Cookie + X-Requested-With: JinraiFTPD succeeds & updates timeout
        using (var csrfOkReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings"))
        {
            csrfOkReq.Headers.Add("Cookie", cookiePair);
            csrfOkReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            csrfOkReq.Content = JsonContent.Create(updatePayload);
            HttpResponseMessage csrfOkResp = await _client.SendAsync(csrfOkReq);
            csrfOkResp.StatusCode.Should().Be(HttpStatusCode.OK);
            ServerSettingsDto? saved = await csrfOkResp.Content.ReadFromJsonAsync<ServerSettingsDto>();
            saved.Should().NotBeNull();
            saved!.AdminSessionTimeoutSeconds.Should().Be(300);
        }

        // 5) POST /api/v1/auth/logout deletes server session and clears Cookie; subsequent /auth/session -> 401
        using (var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout"))
        {
            logoutReq.Headers.Add("Cookie", cookiePair);
            logoutReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            HttpResponseMessage logoutResp = await _client.SendAsync(logoutReq);
            logoutResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var afterLogoutReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/session"))
        {
            afterLogoutReq.Headers.Add("Cookie", cookiePair);
            HttpResponseMessage afterLogoutResp = await _client.SendAsync(afterLogoutReq);
            afterLogoutResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }
}

