// ============================================================================
// ファイル名 : ManagementApiSecurityTests.cs
// 機能概要   : 管理 API の認証ロックアウト・RBAC・Ed25519 リプレイ防止・Cookie/CSRF 検証テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-03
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
using VirtualFTP.Host;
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
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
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
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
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
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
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
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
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
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            List<AuditLogEntity> deniedAudits = await db.AuditLogs
                .Where(a => a.Action == "MANAGEMENT_ACCESS_DENIED")
                .ToListAsync();
            deniedAudits.Should().HaveCountGreaterThanOrEqualTo(2);
            deniedAudits.Should().Contain(a => a.TargetResource == "/api/v1/settings" && a.Result == "Denied");
        }
    }
}

