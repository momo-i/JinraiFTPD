// ============================================================================
// ファイル名 : ManagementApiSecurityTests.cs
// 機能概要   : 管理 API の認証ロックアウト・RBAC・Ed25519 リプレイ防止・Cookie/CSRF 検証テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Buffers.Binary;
using System.Buffers.Text;
using System.Formats.Cbor;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.IntegrationTests.Management;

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
        builder.Logging.ConfigureTestLogging("integration-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(_sqliteConn));
        builder.Services.AddJinraiFtpdManagementApi();

        _app = builder.Build();
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        _app.UseJinraiFtpdManagementApi();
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
    /// [ST007_FiveConsecutiveFailedLogins_LockOutAdminAndRecordAuditLog] 5 回連続のログイン失敗で管理者アカウントがロックアウトされ、ユーザー列挙防止のため 401 が返され監査ログが記録されることを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ロックアウト中も攻撃者へロック状態を知られないよう、通常の認証失敗と同じ HTTP 401 応答を返します。
    /// </remarks>
    [Fact]
    public async Task ST007_FiveConsecutiveFailedLogins_LockOutAdminAndRecordAuditLog()
    {
        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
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
        fifthFail.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Even correct password is rejected with indistinguishable 401 while locked out
        HttpResponseMessage duringLock = await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("locktest", "CorrectPass!123"));
        duringLock.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        string duringLockBody = await duringLock.Content.ReadAsStringAsync();
        duringLockBody.Should().Contain("ユーザー名またはパスワードが正しくありません");

        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            AdminUserEntity? lockedAdmin = await db.AdminUsers.FirstOrDefaultAsync(a => a.Username == "locktest");
            lockedAdmin.Should().NotBeNull();
            lockedAdmin!.IsLocked.Should().BeTrue();
            lockedAdmin.FailedLoginCount.Should().Be(5);

            bool hasLockAudit = await db.AuditLogs.AnyAsync(a => a.Action == "ADMIN_LOCKOUT");
            hasLockAudit.Should().BeTrue();
            bool hasLockedAttemptAudit = await db.AuditLogs.AnyAsync(a => a.Action == "ADMIN_LOGIN_LOCKED");
            hasLockedAttemptAudit.Should().BeTrue();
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
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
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
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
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
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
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

    /// <summary>
    /// [ST011_WebAuthnPasskey_RegisterLoginCloneDetectionDeleteAndTotpFallback] パスキーの登録・一覧取得・IP拒否・パスキーMFAログイン・クローン検知・TOTPフォールバック・削除および監査ログ記録を検証します。
    /// </summary>
    [Fact]
    public async Task ST011_WebAuthnPasskey_RegisterLoginCloneDetectionDeleteAndTotpFallback()
    {
        Guid adminId = Guid.CreateVersion7();
        Guid expectedAaguid = Guid.Parse("7f4f9c2a-1122-4333-8444-5566778899aa");
        string totpSecret;

        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            var totp = scope.ServiceProvider.GetRequiredService<TotpService>();
            totpSecret = totp.GenerateSecretBase32();

            db.AdminUsers.Add(new AdminUserEntity
            {
                Id = adminId,
                Username = "passkeyadmin",
                PasswordHash = hasher.HashPassword("PasskeyPass!123"),
                Role = ManagementRbac.RoleSuperAdmin,
                TotpEnabled = true,
                TotpSecretEnc = totpSecret,
            });
            await db.SaveChangesAsync();
        }

        int port = _client!.BaseAddress!.Port;
        string localhostHost = $"localhost:{port}";
        string localhostOrigin = $"http://localhost:{port}";

        // 1) Initial login via TOTP (using step - 1 so step + 1 remains strictly newer for TOTP fallback check)
        HttpResponseMessage initLoginResp = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("passkeyadmin", "PasskeyPass!123"));
        initLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        LoginResponse? initLogin = await initLoginResp.Content.ReadFromJsonAsync<LoginResponse>();
        initLogin.Should().NotBeNull();
        initLogin!.RequiresMfa.Should().BeTrue();
        initLogin.HasPasskeys.Should().BeFalse();

        string stepMinusOneCode;
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var totp = scope.ServiceProvider.GetRequiredService<TotpService>();
            long step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
            stepMinusOneCode = totp.ComputeCode(totpSecret, step - 1);
        }

        HttpResponseMessage initTotpResp = await _client.PostAsJsonAsync(
            "/api/v1/auth/totp",
            new TotpVerifyRequest(initLogin.MfaToken!, stepMinusOneCode));
        initTotpResp.StatusCode.Should().Be(HttpStatusCode.OK);
        AuthTokenResponse? initToken = await initTotpResp.Content.ReadFromJsonAsync<AuthTokenResponse>();
        string adminBearer = initToken!.AccessToken;

        // 2) IP host direct access (127.0.0.1) must be rejected for passkey registration options
        using (var ipReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/passkeys/register/options"))
        {
            ipReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminBearer);
            ipReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            ipReq.Content = JsonContent.Create(new PasskeyRegisterOptionsRequest("IP Test"));
            HttpResponseMessage ipResp = await _client.SendAsync(ipReq);
            ipResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 3) Register Passkey via localhost host + matching Origin
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] credId = RandomNumberGenerator.GetBytes(32);

        PasskeyRegisterOptionsResponse? regOpts;
        using (var optReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/passkeys/register/options"))
        {
            optReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminBearer);
            optReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            optReq.Headers.Host = localhostHost;
            optReq.Headers.Add("Origin", localhostOrigin);
            optReq.Content = JsonContent.Create(new PasskeyRegisterOptionsRequest("Test YubiKey 5C"));
            HttpResponseMessage optResp = await _client.SendAsync(optReq);
            optResp.StatusCode.Should().Be(HttpStatusCode.OK);
            regOpts = await optResp.Content.ReadFromJsonAsync<PasskeyRegisterOptionsResponse>();
        }

        JsonElement attestationJson = BuildAttestationResponse(regOpts!.Options, localhostOrigin, expectedAaguid, credId, ecdsa, 0);
        PasskeyCredentialDto? registeredCred;
        using (var verifyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/passkeys/register/verify"))
        {
            verifyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminBearer);
            verifyReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            verifyReq.Headers.Host = localhostHost;
            verifyReq.Headers.Add("Origin", localhostOrigin);
            verifyReq.Content = JsonContent.Create(new PasskeyRegisterVerifyRequest(
                regOpts.ChallengeId,
                "Test YubiKey 5C",
                attestationJson));
            HttpResponseMessage verifyResp = await _client.SendAsync(verifyReq);
            verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);
            registeredCred = await verifyResp.Content.ReadFromJsonAsync<PasskeyCredentialDto>();
        }

        registeredCred.Should().NotBeNull();
        registeredCred!.DeviceName.Should().Be("Test YubiKey 5C");
        registeredCred.Aaguid.Should().Be(expectedAaguid.ToString("D"));

        // Verify GET /api/v1/auth/passkeys lists it
        using (var listReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/passkeys"))
        {
            listReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminBearer);
            HttpResponseMessage listResp = await _client.SendAsync(listReq);
            listResp.StatusCode.Should().Be(HttpStatusCode.OK);
            List<PasskeyCredentialDto>? listed = await listResp.Content.ReadFromJsonAsync<List<PasskeyCredentialDto>>();
            listed.Should().NotBeNull();
            listed!.Should().ContainSingle(p => p.Id == registeredCred.Id && p.DeviceName == "Test YubiKey 5C");
        }

        // 4) Login now returns requiresMfa=true AND hasPasskeys=true
        HttpResponseMessage passkeyLoginInitResp = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("passkeyadmin", "PasskeyPass!123"));
        passkeyLoginInitResp.StatusCode.Should().Be(HttpStatusCode.OK);
        LoginResponse? passkeyLoginInit = await passkeyLoginInitResp.Content.ReadFromJsonAsync<LoginResponse>();
        passkeyLoginInit.Should().NotBeNull();
        passkeyLoginInit!.RequiresMfa.Should().BeTrue();
        passkeyLoginInit.HasPasskeys.Should().BeTrue();
        string mfaToken = passkeyLoginInit.MfaToken!;

        // 5) Complete MFA with Passkey Assertion (signCount = 1) -> issues Bearer + jinrai_session Cookie
        PasskeyLoginOptionsResponse? loginOpts;
        using (var loReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/passkeys/login/options"))
        {
            loReq.Headers.Host = localhostHost;
            loReq.Headers.Add("Origin", localhostOrigin);
            loReq.Content = JsonContent.Create(new PasskeyLoginOptionsRequest(mfaToken));
            HttpResponseMessage loResp = await _client.SendAsync(loReq);
            loResp.StatusCode.Should().Be(HttpStatusCode.OK);
            loginOpts = await loResp.Content.ReadFromJsonAsync<PasskeyLoginOptionsResponse>();
        }

        JsonElement assertion1 = BuildAssertionResponse(loginOpts!.Options, localhostOrigin, credId, ecdsa, 1, adminId.ToByteArray());
        using (var lvReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/passkeys/login/verify"))
        {
            lvReq.Headers.Host = localhostHost;
            lvReq.Headers.Add("Origin", localhostOrigin);
            lvReq.Content = JsonContent.Create(new PasskeyLoginVerifyRequest(loginOpts.ChallengeId, mfaToken, assertion1));
            HttpResponseMessage lvResp = await _client.SendAsync(lvReq);
            lvResp.StatusCode.Should().Be(HttpStatusCode.OK);
            AuthTokenResponse? passkeyAuth = await lvResp.Content.ReadFromJsonAsync<AuthTokenResponse>();
            passkeyAuth.Should().NotBeNull();
            passkeyAuth!.AccessToken.Should().NotBeNullOrWhiteSpace();
            lvResp.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies).Should().BeTrue();
            cookies!.Should().Contain(c => c.StartsWith($"{ManagementSessionService.SessionCookieName}=", StringComparison.Ordinal));
        }

        // 6) Replay/clone assertion with signCount = 1 again -> 401 Unauthorized
        HttpResponseMessage cloneInitResp = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("passkeyadmin", "PasskeyPass!123"));
        LoginResponse? cloneInit = await cloneInitResp.Content.ReadFromJsonAsync<LoginResponse>();

        PasskeyLoginOptionsResponse? cloneOpts;
        using (var coReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/passkeys/login/options"))
        {
            coReq.Headers.Host = localhostHost;
            coReq.Headers.Add("Origin", localhostOrigin);
            coReq.Content = JsonContent.Create(new PasskeyLoginOptionsRequest(cloneInit!.MfaToken!));
            HttpResponseMessage coResp = await _client.SendAsync(coReq);
            coResp.StatusCode.Should().Be(HttpStatusCode.OK);
            cloneOpts = await coResp.Content.ReadFromJsonAsync<PasskeyLoginOptionsResponse>();
        }

        JsonElement cloneAssertion = BuildAssertionResponse(cloneOpts!.Options, localhostOrigin, credId, ecdsa, 1, adminId.ToByteArray());
        using (var cvReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/passkeys/login/verify"))
        {
            cvReq.Headers.Host = localhostHost;
            cvReq.Headers.Add("Origin", localhostOrigin);
            cvReq.Content = JsonContent.Create(new PasskeyLoginVerifyRequest(cloneOpts.ChallengeId, cloneInit!.MfaToken!, cloneAssertion));
            HttpResponseMessage cvResp = await _client.SendAsync(cvReq);
            cvResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 7) Verify TOTP fallback remains operational while passkey is registered
        HttpResponseMessage fallbackLoginResp = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("passkeyadmin", "PasskeyPass!123"));
        LoginResponse? fallbackInit = await fallbackLoginResp.Content.ReadFromJsonAsync<LoginResponse>();
        fallbackInit!.HasPasskeys.Should().BeTrue();

        string stepPlusOneCode;
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var totp = scope.ServiceProvider.GetRequiredService<TotpService>();
            long step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
            stepPlusOneCode = totp.ComputeCode(totpSecret, step + 1);
        }

        HttpResponseMessage fallbackTotpResp = await _client.PostAsJsonAsync(
            "/api/v1/auth/totp",
            new TotpVerifyRequest(fallbackInit.MfaToken!, stepPlusOneCode));
        fallbackTotpResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 8) Delete passkey & verify audit log records
        using (var delReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/auth/passkeys/{registeredCred.Id}"))
        {
            delReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminBearer);
            delReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            HttpResponseMessage delResp = await _client.SendAsync(delReq);
            delResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        using (var listAfterReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/passkeys"))
        {
            listAfterReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminBearer);
            HttpResponseMessage listAfterResp = await _client.SendAsync(listAfterReq);
            listAfterResp.StatusCode.Should().Be(HttpStatusCode.OK);
            List<PasskeyCredentialDto>? emptyList = await listAfterResp.Content.ReadFromJsonAsync<List<PasskeyCredentialDto>>();
            emptyList!.Should().BeEmpty();
        }

        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<AuditLogEntity> audits = await db.AuditLogs.OrderBy(a => a.Id).ToListAsync();
            audits.Should().Contain(a => a.Action == "PASSKEY_REGISTER" && a.Result == "Success");
            audits.Should().Contain(a => a.Action == "ADMIN_LOGIN_PASSKEY" && a.Result == "Success");
            audits.Should().Contain(a => a.Action == "ADMIN_LOGIN_PASSKEY" && a.Result == "Failure");
            audits.Should().Contain(a => a.Action == "PASSKEY_DELETE" && a.Result == "Success");
        }
    }

    /// <summary>
    /// [BuildAttestationResponse] 統合テスト用の none アテステーション応答 JSON を生成します。
    /// </summary>
    private static JsonElement BuildAttestationResponse(
        JsonElement options,
        string origin,
        Guid aaguid,
        byte[] credId,
        ECDsa ecdsa,
        uint initialSignCount)
    {
        string rpId = options.GetProperty("rp").GetProperty("id").GetString()!;
        string challenge = options.GetProperty("challenge").GetString()!;
        byte[] clientDataJson = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            type = "webauthn.create",
            challenge,
            origin,
            crossOrigin = false,
        }));

        ECParameters ec = ecdsa.ExportParameters(includePrivateParameters: false);
        var coseWriter = new CborWriter();
        coseWriter.WriteStartMap(5);
        coseWriter.WriteInt32(1);
        coseWriter.WriteInt32(2);
        coseWriter.WriteInt32(3);
        coseWriter.WriteInt32(-7);
        coseWriter.WriteInt32(-1);
        coseWriter.WriteInt32(1);
        coseWriter.WriteInt32(-2);
        coseWriter.WriteByteString(ec.Q.X!);
        coseWriter.WriteInt32(-3);
        coseWriter.WriteByteString(ec.Q.Y!);
        coseWriter.WriteEndMap();
        byte[] coseKey = coseWriter.Encode();

        byte[] authData = new byte[55 + credId.Length + coseKey.Length];
        SHA256.HashData(Encoding.UTF8.GetBytes(rpId), authData.AsSpan(0, 32));
        authData[32] = 0x45;
        BinaryPrimitives.WriteUInt32BigEndian(authData.AsSpan(33, 4), initialSignCount);
        aaguid.TryWriteBytes(authData.AsSpan(37, 16), bigEndian: true, out _);
        BinaryPrimitives.WriteUInt16BigEndian(authData.AsSpan(53, 2), (ushort)credId.Length);
        credId.CopyTo(authData.AsSpan(55));
        coseKey.CopyTo(authData.AsSpan(55 + credId.Length));

        var attObjWriter = new CborWriter();
        attObjWriter.WriteStartMap(3);
        attObjWriter.WriteTextString("fmt");
        attObjWriter.WriteTextString("none");
        attObjWriter.WriteTextString("attStmt");
        attObjWriter.WriteStartMap(0);
        attObjWriter.WriteEndMap();
        attObjWriter.WriteTextString("authData");
        attObjWriter.WriteByteString(authData);
        attObjWriter.WriteEndMap();

        string credIdB64 = Base64Url.EncodeToString(credId);
        return JsonSerializer.SerializeToElement(new
        {
            id = credIdB64,
            rawId = credIdB64,
            type = "public-key",
            response = new
            {
                attestationObject = Base64Url.EncodeToString(attObjWriter.Encode()),
                clientDataJSON = Base64Url.EncodeToString(clientDataJson),
                transports = new[] { "usb", "internal" },
            },
        });
    }

    /// <summary>
    /// [BuildAssertionResponse] 統合テスト用の ECDSA P-256 アサーション署名応答 JSON を生成します。
    /// </summary>
    private static JsonElement BuildAssertionResponse(
        JsonElement options,
        string origin,
        byte[] credId,
        ECDsa ecdsa,
        uint signCount,
        byte[]? userHandle)
    {
        string rpId = options.GetProperty("rpId").GetString()!;
        string challenge = options.GetProperty("challenge").GetString()!;
        byte[] clientDataJson = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            type = "webauthn.get",
            challenge,
            origin,
            crossOrigin = false,
        }));

        byte[] authData = new byte[37];
        SHA256.HashData(Encoding.UTF8.GetBytes(rpId), authData.AsSpan(0, 32));
        authData[32] = 0x05;
        BinaryPrimitives.WriteUInt32BigEndian(authData.AsSpan(33, 4), signCount);

        byte[] clientDataHash = SHA256.HashData(clientDataJson);
        byte[] signedBytes = new byte[authData.Length + clientDataHash.Length];
        authData.CopyTo(signedBytes, 0);
        clientDataHash.CopyTo(signedBytes, authData.Length);

        byte[] signature = ecdsa.SignData(signedBytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        string credIdB64 = Base64Url.EncodeToString(credId);
        return JsonSerializer.SerializeToElement(new
        {
            id = credIdB64,
            rawId = credIdB64,
            type = "public-key",
            response = new
            {
                authenticatorData = Base64Url.EncodeToString(authData),
                clientDataJSON = Base64Url.EncodeToString(clientDataJson),
                signature = Base64Url.EncodeToString(signature),
                userHandle = userHandle is { Length: > 0 } ? Base64Url.EncodeToString(userHandle) : null,
            },
        });
    }

    /// <summary>
    /// [ST012_ManagementBindAddresses_ValidationSettingsPersistenceAndFallback] 管理画面待受アドレス設定の既定値・検証（空/不正IP拒否）・永続化/RequiresRestart応答・バインド失敗時フォールバックを検証します。
    /// </summary>
    [Fact]
    public async Task ST012_ManagementBindAddresses_ValidationSettingsPersistenceAndFallback()
    {
        Guid adminId = Guid.CreateVersion7();
        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            db.AdminUsers.Add(new AdminUserEntity
            {
                Id = adminId,
                Username = "bindadmin",
                PasswordHash = hasher.HashPassword("BindAdmin!1234"),
                Role = ManagementRbac.RoleSuperAdmin,
                TotpEnabled = false,
            });
            await db.SaveChangesAsync();
        }

        HttpResponseMessage loginResp = await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("bindadmin", "BindAdmin!1234"));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        LoginResponse? login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>();
        string token = login!.AccessToken!;

        // 1) GET /api/v1/settings returns Secure-by-Default localhost bind addresses & port 8443
        ServerSettingsDto? initial;
        using (var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/settings"))
        {
            getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage getResp = await _client!.SendAsync(getReq);
            getResp.StatusCode.Should().Be(HttpStatusCode.OK);
            initial = await getResp.Content.ReadFromJsonAsync<ServerSettingsDto>();
        }

        initial.Should().NotBeNull();
        initial!.ManagementBindAddresses.Should().BeEquivalentTo(["127.0.0.1", "::1"]);
        initial.ManagementPort.Should().Be(8443);
        initial.RequiresRestart.Should().BeFalse();

        // 2) PUT /api/v1/settings rejects empty managementBindAddresses and invalid IP strings
        var baseUpdate = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10);

        foreach (string[] badAddrs in new[] { Array.Empty<string>(), ["127.0.0.1", "not-an-ip"] })
        {
            using var badReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings");
            badReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            badReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            badReq.Content = JsonContent.Create(baseUpdate with { ManagementBindAddresses = badAddrs, ManagementPort = 8443 });
            HttpResponseMessage badResp = await _client.SendAsync(badReq);
            badResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 3) PUT /api/v1/settings persists custom/all addresses + custom port and sets requiresRestart = true
        using (var putReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings"))
        {
            putReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            putReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            putReq.Content = JsonContent.Create(baseUpdate with
            {
                ManagementBindAddresses = ["0.0.0.0"],
                ManagementPort = 9443,
                ManagementHttpsPort = 9443,
            });
            HttpResponseMessage putResp = await _client.SendAsync(putReq);
            putResp.StatusCode.Should().Be(HttpStatusCode.OK);
            ServerSettingsDto? saved = await putResp.Content.ReadFromJsonAsync<ServerSettingsDto>();
            saved.Should().NotBeNull();
            saved!.ManagementBindAddresses.Should().Equal("0.0.0.0");
            saved.ManagementPort.Should().Be(9443);
            saved.RequiresRestart.Should().BeTrue();
        }

        // 4) Non-existent bind IP falls back safely to 127.0.0.1:8443 with UsedFallback = true
        ManagementBindResolution missingIpRes = IpcTransportConfigurator.ResolveManagementEndpointsWithFallback(["203.0.113.250"], 9443);
        missingIpRes.UsedFallback.Should().BeTrue();
        missingIpRes.Endpoints.Should().ContainSingle().Which.Should().Be(IpcTransportConfigurator.FallbackManagementEndpoint);

        // 5) Port conflict also falls back safely to 127.0.0.1:8443 with UsedFallback = true
        using var occupied = new TcpListener(IPAddress.Loopback, 0);
        occupied.Start();
        int conflictPort = ((IPEndPoint)occupied.LocalEndpoint).Port;
        ManagementBindResolution conflictRes = IpcTransportConfigurator.ResolveManagementEndpointsWithFallback(["127.0.0.1"], conflictPort);
        conflictRes.UsedFallback.Should().BeTrue();
        conflictRes.Endpoints.Should().ContainSingle().Which.Should().Be(IpcTransportConfigurator.FallbackManagementEndpoint);
    }

    /// <summary>
    /// [ST013_ManagementAccessControl_SelfLockoutPreventionLiveReloadAnd403Audit] 管理画面 ACL の既定値、自己ロックアウト防止（400）、即時反映、および非許可アクセス時の 403 拒否と監査ログ記録を検証します。
    /// </summary>
    [Fact]
    public async Task ST013_ManagementAccessControl_SelfLockoutPreventionLiveReloadAnd403Audit()
    {
        Guid adminId = Guid.CreateVersion7();
        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            db.AdminUsers.Add(new AdminUserEntity
            {
                Id = adminId,
                Username = "acladmin",
                PasswordHash = hasher.HashPassword("AclAdmin!1234"),
                Role = ManagementRbac.RoleSuperAdmin,
                TotpEnabled = false,
            });
            await db.SaveChangesAsync();
        }

        HttpResponseMessage loginResp = await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("acladmin", "AclAdmin!1234"));
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        LoginResponse? login = await loginResp.Content.ReadFromJsonAsync<LoginResponse>();
        string token = login!.AccessToken!;

        // 1) Initial GET /api/v1/settings returns default ACL & currentClientIp = 127.0.0.1
        ServerSettingsDto? initial;
        using (var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/settings"))
        {
            getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage getResp = await _client!.SendAsync(getReq);
            getResp.StatusCode.Should().Be(HttpStatusCode.OK);
            initial = await getResp.Content.ReadFromJsonAsync<ServerSettingsDto>();
        }

        initial!.ManagementAllowedClients.Should().BeEquivalentTo(["127.0.0.1", "::1"]);
        initial.ManagementAlwaysAllowLocalhost.Should().BeTrue();
        initial.CurrentClientIp.Should().Be("127.0.0.1");

        var baseUpdate = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10);

        // 2) Self-lockout attempt (excluding 127.0.0.1 while alwaysAllowLocalhost = false) -> 400 BadRequest
        using (var lockoutReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings"))
        {
            lockoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            lockoutReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            lockoutReq.Content = JsonContent.Create(baseUpdate with
            {
                ManagementAllowedClients = ["192.168.99.0/24"],
                ManagementAlwaysAllowLocalhost = false,
            });
            HttpResponseMessage lockoutResp = await _client.SendAsync(lockoutReq);
            lockoutResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            string errBody = await lockoutResp.Content.ReadAsStringAsync();
            errBody.Should().Contain("現在の接続元 IP が許可リストに含まれていないため保存できません");
        }

        // 3) Valid PUT including loopback CIDR + custom host updates live policy without restart
        using (var validPut = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings"))
        {
            validPut.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            validPut.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            validPut.Content = JsonContent.Create(baseUpdate with
            {
                ManagementAllowedClients = ["127.0.0.0/8", "192.168.1.50", "admin-pc.local"],
                ManagementAlwaysAllowLocalhost = false,
            });
            HttpResponseMessage validResp = await _client.SendAsync(validPut);
            validResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var accessControl = _app.Services.GetRequiredService<ManagementAccessControlService>();
        accessControl.CurrentAlwaysAllowLocalhost.Should().BeFalse();
        accessControl.CurrentAllowedClients.Should().Contain("127.0.0.0/8");

        // 4) When active middleware policy rejects 127.0.0.1, both static "/" and "/api/v1/settings" return 403 & record audit log
        accessControl.UpdatePolicy(["203.0.113.10"], alwaysAllowLocalhost: false);

        HttpResponseMessage staticDenied = await _client.GetAsync("/");
        staticDenied.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using (var apiDeniedReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/settings"))
        {
            apiDeniedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage apiDenied = await _client.SendAsync(apiDeniedReq);
            apiDenied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<AuditLogEntity> deniedAudits = await db.AuditLogs
                .Where(a => a.Action == "MANAGEMENT_ACCESS_DENIED")
                .ToListAsync();
            deniedAudits.Should().HaveCountGreaterThanOrEqualTo(2);
            deniedAudits.Should().Contain(a => a.TargetResource == "/api/v1/settings" && a.Result == "Denied");
        }
    }

    /// <summary>
    /// [ST014_AccountLockout_AdminMfaFtpUnlockAndCliRecovery] 管理画面 TOTP ロックアウト、時間経過自動解除、UI ロック解除 RBAC、FTPS 認証ロックアウト/即時解除、および CLI リカバリーを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    [Fact]
    public async Task ST014_AccountLockout_AdminMfaFtpUnlockAndCliRecovery()
    {
        Guid superAdminId = Guid.CreateVersion7();
        Guid operatorId = Guid.CreateVersion7();
        Guid mfaAdminId = Guid.CreateVersion7();
        Guid ftpUserId = Guid.CreateVersion7();
        string totpSecret;

        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            var totp = scope.ServiceProvider.GetRequiredService<TotpService>();
            totpSecret = totp.GenerateSecretBase32();

            db.AdminUsers.AddRange(
                new AdminUserEntity
                {
                    Id = superAdminId,
                    Username = "super_lock",
                    PasswordHash = hasher.HashPassword("SuperLock!123"),
                    Role = ManagementRbac.RoleSuperAdmin,
                    TotpEnabled = false,
                },
                new AdminUserEntity
                {
                    Id = operatorId,
                    Username = "op_lock",
                    PasswordHash = hasher.HashPassword("OpLock!12345"),
                    Role = ManagementRbac.RoleOperator,
                    TotpEnabled = false,
                },
                new AdminUserEntity
                {
                    Id = mfaAdminId,
                    Username = "mfa_lock",
                    PasswordHash = hasher.HashPassword("MfaLock!1234"),
                    Role = ManagementRbac.RoleOperator,
                    TotpSecretEnc = totpSecret,
                    TotpEnabled = true,
                });

            db.FtpUsers.Add(new FtpUserEntity
            {
                Id = ftpUserId,
                Username = "ftplockuser",
                PasswordHash = hasher.HashPassword("FtpUser!1234"),
                IsEnabled = true,
                HomeVirtualPath = "/",
            });

            await db.SaveChangesAsync();
        }

        // Login SuperAdmin & Operator
        LoginResponse superLogin = (await (await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("super_lock", "SuperLock!123"))).Content.ReadFromJsonAsync<LoginResponse>())!;
        LoginResponse opLogin = (await (await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("op_lock", "OpLock!12345"))).Content.ReadFromJsonAsync<LoginResponse>())!;

        // 1) Configure lockout threshold = 2 (admin: 24h auto-unlock, ftp: permanent) via PUT /api/v1/settings
        var settingsUpdate = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10,
            AdminLockoutEnabled: true,
            AdminMaxFailedAttempts: 2,
            AdminLockoutDurationHours: 24,
            FtpLockoutEnabled: true,
            FtpMaxFailedAttempts: 2,
            FtpLockoutDurationHours: 0);

        using (var putReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings"))
        {
            putReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superLogin.AccessToken);
            putReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            putReq.Content = JsonContent.Create(settingsUpdate);
            HttpResponseMessage putResp = await _client!.SendAsync(putReq);
            putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 2) TOTP consecutive failures lock mfa_lock and return generic 401
        HttpResponseMessage mfaPwOk = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("mfa_lock", "MfaLock!1234"));
        mfaPwOk.StatusCode.Should().Be(HttpStatusCode.OK);
        LoginResponse mfaChallenge = (await mfaPwOk.Content.ReadFromJsonAsync<LoginResponse>())!;
        mfaChallenge.RequiresMfa.Should().BeTrue();
        string mfaToken = mfaChallenge.MfaToken!;

        string wrongCode;
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var totp = scope.ServiceProvider.GetRequiredService<TotpService>();
            long step = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30;
            HashSet<string> validWindow =
            [
                totp.ComputeCode(totpSecret, step - 1),
                totp.ComputeCode(totpSecret, step),
                totp.ComputeCode(totpSecret, step + 1),
            ];
            wrongCode = Enumerable.Range(0, 100)
                .Select(i => i.ToString("000000"))
                .First(c => !validWindow.Contains(c));
        }

        HttpResponseMessage totpFail1 = await _client.PostAsJsonAsync("/api/v1/auth/totp", new TotpVerifyRequest(mfaToken, wrongCode));
        totpFail1.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        HttpResponseMessage totpFail2 = await _client.PostAsJsonAsync("/api/v1/auth/totp", new TotpVerifyRequest(mfaToken, wrongCode));
        totpFail2.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Next password attempt is denied with generic 401 while locked
        HttpResponseMessage mfaDuringLock = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("mfa_lock", "MfaLock!1234"));
        mfaDuringLock.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3) Admin unlock RBAC: Operator -> 403, SuperAdmin -> 200
        using (var opUnlockReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/users/{mfaAdminId}/unlock"))
        {
            opUnlockReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opLogin.AccessToken);
            opUnlockReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            HttpResponseMessage opUnlockResp = await _client.SendAsync(opUnlockReq);
            opUnlockResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using (var superUnlockReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/admin/users/{mfaAdminId}/unlock"))
        {
            superUnlockReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superLogin.AccessToken);
            superUnlockReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            HttpResponseMessage superUnlockResp = await _client.SendAsync(superUnlockReq);
            superUnlockResp.StatusCode.Should().Be(HttpStatusCode.OK);
            AdminUserDto? unlockedDto = await superUnlockResp.Content.ReadFromJsonAsync<AdminUserDto>();
            unlockedDto!.IsLocked.Should().BeFalse();
            unlockedDto.FailedLoginCount.Should().Be(0);
        }

        // Verify valid login + TOTP works cleanly after unlock
        LoginResponse mfaChallenge2 = (await (await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("mfa_lock", "MfaLock!1234"))).Content.ReadFromJsonAsync<LoginResponse>())!;
        string validCode;
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var totp = scope.ServiceProvider.GetRequiredService<TotpService>();
            validCode = totp.ComputeCode(totpSecret, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        }
        HttpResponseMessage totpOk = await _client.PostAsJsonAsync(
            "/api/v1/auth/totp",
            new TotpVerifyRequest(mfaChallenge2.MfaToken!, validCode));
        totpOk.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4) Expired LockedUntil auto-unlocks on next login
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            AdminUserEntity opEntity = await db.AdminUsers.FirstAsync(a => a.Id == operatorId);
            opEntity.IsLocked = true;
            opEntity.FailedLoginCount = 5;
            opEntity.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-10);
            await db.SaveChangesAsync();
        }

        HttpResponseMessage expiredUnlockLogin = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("op_lock", "OpLock!12345"));
        expiredUnlockLogin.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5) FTPS DbUserAuthenticator lockout -> HTTP 530 mapped ErrorCode -> Operator unlock -> immediate success
        var scopeFactory = _app.Services.GetRequiredService<IServiceScopeFactory>();
        var pwHasher = _app.Services.GetRequiredService<PasswordHasher>();
        var lockoutSvc = _app.Services.GetRequiredService<AccountLockoutPolicyService>();
        var telemetrySvc = _app.Services.GetService<IDashboardTelemetryService>();
        var ftpAuth = new DbUserAuthenticator(scopeFactory, pwHasher, lockoutSvc, telemetrySvc);

        (await ftpAuth.AuthenticateAsync("ftplockuser", "WrongPass1", "10.1.2.3")).IsSuccess.Should().BeFalse();
        (await ftpAuth.AuthenticateAsync("ftplockuser", "WrongPass2", "10.1.2.3")).IsSuccess.Should().BeFalse();

        var ftpWhileLocked = await ftpAuth.AuthenticateAsync("ftplockuser", "FtpUser!1234", "10.1.2.3");
        ftpWhileLocked.IsSuccess.Should().BeFalse();
        ftpWhileLocked.ErrorCode.Should().Be(ErrorCode.AuthInvalidCredentials);

        using (var ftpUnlockReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/ftp/users/{ftpUserId}/unlock"))
        {
            ftpUnlockReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opLogin.AccessToken);
            ftpUnlockReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            HttpResponseMessage ftpUnlockResp = await _client.SendAsync(ftpUnlockReq);
            ftpUnlockResp.StatusCode.Should().Be(HttpStatusCode.OK);
            FtpUserDto? unlockedFtp = await ftpUnlockResp.Content.ReadFromJsonAsync<FtpUserDto>();
            unlockedFtp!.IsLocked.Should().BeFalse();
            unlockedFtp.FailedLoginCount.Should().Be(0);
        }

        var ftpAfterUnlock = await ftpAuth.AuthenticateAsync("ftplockuser", "FtpUser!1234", "10.1.2.3");
        ftpAfterUnlock.IsSuccess.Should().BeTrue();

        // 6) CLI Recovery subcommands (reject plaintext --password flag, unlock, and reset-password)
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

            AdminUserEntity superEntity = await db.AdminUsers.FirstAsync(a => a.Id == superAdminId);
            superEntity.IsLocked = true;
            superEntity.FailedLoginCount = 5;
            superEntity.LockedUntil = null;
            await db.SaveChangesAsync();

            using var errWriter = new StringWriter();
            using var outWriter = new StringWriter();
            int rejectExit = await AdminRecoveryCli.ExecuteWithContextAsync(
                ["admin", "reset-password", "--user", "super_lock", "--password", "Plaintext!123"],
                db,
                hasher,
                audit,
                _ => "Ignored!12345",
                outWriter,
                errWriter);
            rejectExit.Should().Be(1);
            errWriter.ToString().Should().Contain("コマンドライン引数で平文パスワードを渡すことは禁止されています");

            int unlockExit = await AdminRecoveryCli.ExecuteWithContextAsync(
                ["admin", "unlock", "--user", "super_lock"],
                db,
                hasher,
                audit,
                null,
                outWriter,
                errWriter);
            unlockExit.Should().Be(0);

            int resetExit = await AdminRecoveryCli.ExecuteWithContextAsync(
                ["admin", "reset-password", "--user", "super_lock"],
                db,
                hasher,
                audit,
                _ => "RecoveredPass!2026",
                outWriter,
                errWriter);
            resetExit.Should().Be(0);

            bool hasCliAudit = await db.AuditLogs.AnyAsync(a => a.Action == "CLI_RECOVERY" && a.ActorType == "CLI");
            hasCliAudit.Should().BeTrue();
        }

        HttpResponseMessage recoveredLogin = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("super_lock", "RecoveredPass!2026"));
        recoveredLogin.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// [ST015_ConcurrentSessionPolicies_ActiveSessionListAndForceLogout] 多重ログイン制御（Allow / SingleLatestWins / SingleFirstWins）、クライアント種別判定、権限制御付きセッション一覧取得・強制ログアウト・一括切断を検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    [Fact]
    public async Task ST015_ConcurrentSessionPolicies_ActiveSessionListAndForceLogout()
    {
        Guid superId = Guid.CreateVersion7();
        Guid opId = Guid.CreateVersion7();

        using (IServiceScope scope = _app!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();

            db.AdminUsers.AddRange(
                new AdminUserEntity
                {
                    Id = superId,
                    Username = "conc_super",
                    PasswordHash = hasher.HashPassword("ConcSuper!123"),
                    Role = ManagementRbac.RoleSuperAdmin,
                    TotpEnabled = false,
                },
                new AdminUserEntity
                {
                    Id = opId,
                    Username = "conc_op",
                    PasswordHash = hasher.HashPassword("ConcOp!123456"),
                    Role = ManagementRbac.RoleOperator,
                    TotpEnabled = false,
                });
            await db.SaveChangesAsync();
        }

        // 1) Allow (default): same operator logs in from WebUI and Desktop concurrently
        LoginResponse opWeb = (await (await _client!.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("conc_op", "ConcOp!123456"))).Content.ReadFromJsonAsync<LoginResponse>())!;

        string opDesktopToken;
        using (var desktopLoginReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login"))
        {
            desktopLoginReq.Headers.Add(ManagementSessionService.ClientTypeHeaderName, "Desktop");
            desktopLoginReq.Content = JsonContent.Create(new LoginRequest("conc_op", "ConcOp!123456"));
            HttpResponseMessage desktopResp = await _client!.SendAsync(desktopLoginReq);
            desktopResp.StatusCode.Should().Be(HttpStatusCode.OK);
            opDesktopToken = (await desktopResp.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken!;
        }

        LoginResponse superLogin = (await (await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("conc_super", "ConcSuper!123"))).Content.ReadFromJsonAsync<LoginResponse>())!;

        // 2) Active sessions listing: Operator sees own 2 only; SuperAdmin sees all 3; raw tokens are never leaked
        List<ActiveAdminSessionDto>? opSessions;
        using (var opListReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/sessions"))
        {
            opListReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opWeb.AccessToken);
            HttpResponseMessage opListResp = await _client.SendAsync(opListReq);
            opListResp.StatusCode.Should().Be(HttpStatusCode.OK);
            opSessions = await opListResp.Content.ReadFromJsonAsync<List<ActiveAdminSessionDto>>();
        }
        opSessions!.Should().HaveCount(2);
        opSessions.All(s => s.Username == "conc_op").Should().BeTrue();
        opSessions.Should().ContainSingle(s => s.IsCurrentSession && s.ClientType == "WebUI");
        opSessions.Should().ContainSingle(s => !s.IsCurrentSession && s.ClientType == "Desktop");
        opSessions.Select(s => s.SessionId).Should().NotContain([opWeb.AccessToken!, opDesktopToken]);

        List<ActiveAdminSessionDto>? superSessions;
        using (var superListReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/sessions"))
        {
            superListReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superLogin.AccessToken);
            HttpResponseMessage superListResp = await _client.SendAsync(superListReq);
            superListResp.StatusCode.Should().Be(HttpStatusCode.OK);
            superSessions = await superListResp.Content.ReadFromJsonAsync<List<ActiveAdminSessionDto>>();
        }
        superSessions!.Should().HaveCountGreaterThanOrEqualTo(3);

        // 3) Operator cannot revoke SuperAdmin's session (403), but CAN revoke own other session -> 401 on revoked token
        ActiveAdminSessionDto superSelfSession = superSessions.Single(s => s.IsCurrentSession);
        using (var opRevokeSuperReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/auth/sessions/{superSelfSession.SessionId}"))
        {
            opRevokeSuperReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opWeb.AccessToken);
            opRevokeSuperReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            HttpResponseMessage forbiddenResp = await _client.SendAsync(opRevokeSuperReq);
            forbiddenResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        ActiveAdminSessionDto opDesktopSession = opSessions.Single(s => !s.IsCurrentSession);
        using (var opRevokeOwnReq = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/auth/sessions/{opDesktopSession.SessionId}"))
        {
            opRevokeOwnReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opWeb.AccessToken);
            opRevokeOwnReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            HttpResponseMessage revokeOk = await _client.SendAsync(opRevokeOwnReq);
            revokeOk.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // Revoked Desktop token receives 401 Unauthorized on next call
        using (var kickedCheck = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/session"))
        {
            kickedCheck.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opDesktopToken);
            HttpResponseMessage kickedResp = await _client.SendAsync(kickedCheck);
            kickedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 4) Switch policy to SingleLatestWins via PUT /api/v1/settings -> new conc_op login kicks opWeb automatically
        var baseSettings = new ServerSettingsUpdateRequest(21, 990, 8443, 50000, 50100, false, true, 100, 10);
        using (var putLatest = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings"))
        {
            putLatest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superLogin.AccessToken);
            putLatest.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            putLatest.Content = JsonContent.Create(baseSettings with { AdminConcurrentSessionPolicy = AdminConcurrentSessionPolicies.SingleLatestWins });
            (await _client.SendAsync(putLatest)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        LoginResponse opLatest = (await (await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("conc_op", "ConcOp!123456"))).Content.ReadFromJsonAsync<LoginResponse>())!;

        using (var oldWebCheck = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/session"))
        {
            oldWebCheck.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opWeb.AccessToken);
            (await _client.SendAsync(oldWebCheck)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 5) Switch policy to SingleFirstWins -> second login receives 409 Conflict with message
        using (var putFirst = new HttpRequestMessage(HttpMethod.Put, "/api/v1/settings"))
        {
            putFirst.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superLogin.AccessToken);
            putFirst.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            putFirst.Content = JsonContent.Create(baseSettings with { AdminConcurrentSessionPolicy = AdminConcurrentSessionPolicies.SingleFirstWins });
            (await _client.SendAsync(putFirst)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        HttpResponseMessage conflictResp = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("conc_op", "ConcOp!123456"));
        conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await conflictResp.Content.ReadAsStringAsync()).Should().Contain("すでに別の端末でログイン中です");

        // 6) SuperAdmin revoke-others disconnects conc_op, allowing conc_op to login again even under SingleFirstWins
        using (var revokeOthersReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/sessions/revoke-others"))
        {
            revokeOthersReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superLogin.AccessToken);
            revokeOthersReq.Headers.Add(ManagementSessionService.CsrfHeaderName, ManagementSessionService.CsrfHeaderExpectedValue);
            HttpResponseMessage roResp = await _client.SendAsync(revokeOthersReq);
            roResp.StatusCode.Should().Be(HttpStatusCode.OK);
            RevokeOtherSessionsResponse? roDto = await roResp.Content.ReadFromJsonAsync<RevokeOtherSessionsResponse>();
            roDto!.RevokedCount.Should().BeGreaterThanOrEqualTo(1);
        }

        using (var latestAfterRevokeCheck = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/session"))
        {
            latestAfterRevokeCheck.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opLatest.AccessToken);
            (await _client.SendAsync(latestAfterRevokeCheck)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        HttpResponseMessage reloginOk = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("conc_op", "ConcOp!123456"));
        reloginOk.StatusCode.Should().Be(HttpStatusCode.OK);

        using (IServiceScope scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<AuditLogEntity> audits = await db.AuditLogs.ToListAsync();
            audits.Should().Contain(a => a.Action == "ADMIN_SESSION_REVOKE");
            audits.Should().Contain(a => a.Action == "ADMIN_SESSION_REPLACED");
            audits.Should().Contain(a => a.Action == "ADMIN_LOGIN_CONFLICT");
            audits.Should().Contain(a => a.Action == "ADMIN_SESSION_REVOKE_OTHERS");
        }
    }
}

