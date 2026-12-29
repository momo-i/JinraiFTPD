// ============================================================================
// ファイル名 : PasswordlessPasskeyLoginTests.cs
// 機能概要   : 管理画面ログインのパスキーによるパスワードレス認証(Discoverable Credential)および Desktop 互換性の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [PasswordlessPasskeyLoginTests] パスキーによるパスワードレスログイン API・情報露出制御・ロックアウト連携・Desktop 互換性を検証するテストクラスです。
/// </summary>
public sealed class PasswordlessPasskeyLoginTests
{
    /// <summary>
    /// [UT_PASSKEY_001_BootstrapStatus_ExposesOnlyHasPasskeysBoolean]
    /// <c>GET /api/v1/system/bootstrap-status</c> がパスキー登録有無(<c>hasPasskeys</c>)のみを公開し、登録件数や管理者名を含めないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_PASSKEY_001_BootstrapStatus_ExposesOnlyHasPasskeysBoolean()
    {
        await using var host = await PasskeyTestHost.CreateAsync();

        HttpResponseMessage respBefore = await host.Client.GetAsync("/api/v1/system/bootstrap-status");
        respBefore.StatusCode.Should().Be(HttpStatusCode.OK);
        string rawBefore = await respBefore.Content.ReadAsStringAsync();
        using (JsonDocument doc = JsonDocument.Parse(rawBefore))
        {
            doc.RootElement.GetProperty("isInitialized").GetBoolean().Should().BeTrue();
            doc.RootElement.GetProperty("hasPasskeys").GetBoolean().Should().BeFalse();
            doc.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("isInitialized", "hasPasskeys");
        }
        rawBefore.Should().NotContain(host.AdminUsername);

        using var auth = await host.RegisterPasskeyAsync(host.AdminUserId, "Hello Key");

        HttpResponseMessage respAfter = await host.Client.GetAsync("/api/v1/system/bootstrap-status");
        respAfter.StatusCode.Should().Be(HttpStatusCode.OK);
        string rawAfter = await respAfter.Content.ReadAsStringAsync();
        using (JsonDocument doc = JsonDocument.Parse(rawAfter))
        {
            doc.RootElement.GetProperty("isInitialized").GetBoolean().Should().BeTrue();
            doc.RootElement.GetProperty("hasPasskeys").GetBoolean().Should().BeTrue();
            doc.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("isInitialized", "hasPasskeys");
        }
        rawAfter.Should().NotContain(host.AdminUsername);
    }

    /// <summary>
    /// [UT_PASSKEY_002_PasswordlessOptionsAndVerify_SucceedsWithoutUsername_IssuesSessionAndAudits]
    /// ユーザー名未指定でのオプション発行(<c>allowCredentials: []</c>・32バイト以上チャレンジ)および有効な署名によるログイン成功・Cookie/トークン発行・SignCount 更新・監査ログ記録を検証します。
    /// </summary>
    [Fact]
    public async Task UT_PASSKEY_002_PasswordlessOptionsAndVerify_SucceedsWithoutUsername_IssuesSessionAndAudits()
    {
        await using var host = await PasskeyTestHost.CreateAsync();
        using var auth = await host.RegisterPasskeyAsync(host.AdminUserId, "YubiKey 5");

        using var optReq = host.CreateLocalhostRequest(HttpMethod.Post, "/api/v1/auth/passkey/options", new { });
        HttpResponseMessage optResp = await host.Client.SendAsync(optReq);
        optResp.StatusCode.Should().Be(HttpStatusCode.OK);

        PasswordlessPasskeyOptionsResponse? optPayload = await optResp.Content.ReadFromJsonAsync<PasswordlessPasskeyOptionsResponse>();
        optPayload.Should().NotBeNull();
        optPayload!.ChallengeId.Should().NotBeNullOrWhiteSpace();
        optPayload.Options.GetProperty("allowCredentials").GetArrayLength().Should().Be(0);
        byte[] challengeBytes = Base64Url.DecodeFromChars(optPayload.Options.GetProperty("challenge").GetString()!);
        challengeBytes.Length.Should().BeGreaterThanOrEqualTo(32);

        JsonElement assertion = auth.CreateAssertionResponse(
            optPayload.Options,
            host.Origin,
            signCount: 5,
            userHandle: host.AdminUserId.ToByteArray());

        using var verifyReq = host.CreateLocalhostRequest(
            HttpMethod.Post,
            "/api/v1/auth/passkey/verify",
            new PasswordlessPasskeyVerifyRequest(optPayload.ChallengeId, assertion));
        HttpResponseMessage verifyResp = await host.Client.SendAsync(verifyReq);
        verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        AuthTokenResponse? tokenPayload = await verifyResp.Content.ReadFromJsonAsync<AuthTokenResponse>();
        tokenPayload.Should().NotBeNull();
        tokenPayload!.AccessToken.Should().NotBeNullOrWhiteSpace();
        tokenPayload.Username.Should().Be(host.AdminUsername);
        tokenPayload.Role.Should().Be(ManagementRbac.RoleSuperAdmin);

        verifyResp.Headers.TryGetValues("Set-Cookie", out var cookies).Should().BeTrue();
        string.Join(";", cookies!).Should().Contain(ManagementSessionService.SessionCookieName);

        using IServiceScope scope = host.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        AdminWebAuthnCredentialEntity storedCred = await db.AdminWebAuthnCredentials.FirstAsync();
        storedCred.SignCount.Should().Be(5u);
        storedCred.LastUsedAt.Should().NotBeNull();

        AuditLogEntity? auditEntry = await db.AuditLogs
            .OrderByDescending(a => a.OccurredAt)
            .FirstOrDefaultAsync(a => a.Action == "ADMIN_LOGIN_PASSKEY_PASSWORDLESS");
        auditEntry.Should().NotBeNull();
        auditEntry!.Result.Should().Be("Success");
        auditEntry.DetailJson.Should().Contain("passwordless");
    }

    /// <summary>
    /// [UT_PASSKEY_003_PasswordlessVerify_RejectsReplayAndForgedSignature_AndIntegratesIpBlock]
    /// チャレンジ単回使用(リプレイ防止)・偽造署名拒否(401)・失敗監査ログ・自動 IP ブロック発動(429)を検証します。
    /// </summary>
    [Fact]
    public async Task UT_PASSKEY_003_PasswordlessVerify_RejectsReplayAndForgedSignature_AndIntegratesIpBlock()
    {
        await using var host = await PasskeyTestHost.CreateAsync();
        using var auth = await host.RegisterPasskeyAsync(host.AdminUserId, "ReplayTestKey");

        // 1) 正当ログインを 1 回完了してチャレンジを消費
        using var optReq1 = host.CreateLocalhostRequest(HttpMethod.Post, "/api/v1/auth/passkey/options", new { username = "" });
        PasswordlessPasskeyOptionsResponse opt1 = (await (await host.Client.SendAsync(optReq1)).Content.ReadFromJsonAsync<PasswordlessPasskeyOptionsResponse>())!;
        JsonElement assertion1 = auth.CreateAssertionResponse(opt1.Options, host.Origin, signCount: 1, userHandle: host.AdminUserId.ToByteArray());

        using var verifyOkReq = host.CreateLocalhostRequest(
            HttpMethod.Post,
            "/api/v1/auth/passkey/verify",
            new PasswordlessPasskeyVerifyRequest(opt1.ChallengeId, assertion1));
        (await host.Client.SendAsync(verifyOkReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        // 2) 同じ challengeId でのリプレイは 401
        using var replayReq = host.CreateLocalhostRequest(
            HttpMethod.Post,
            "/api/v1/auth/passkey/verify",
            new PasswordlessPasskeyVerifyRequest(opt1.ChallengeId, assertion1));
        (await host.Client.SendAsync(replayReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 3) 失敗しきい値=2 に設定し、非ループバック IP からの偽造署名連続送信で 401 -> 自動 IP ブロック(429) が発動することを確認
        var ipBlock = host.App.Services.GetRequiredService<IIpBlockService>();
        ipBlock.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 2,
            WindowMinutes: 10,
            BlockDurationMinutes: 30,
            MonitorFtpLogin: true,
            MonitorManagementLogin: true,
            WhitelistEntries: []));

        JsonElement forgedAssertion = JsonSerializer.SerializeToElement(new
        {
            id = Base64Url.EncodeToString(auth.CredentialId),
            rawId = Base64Url.EncodeToString(auth.CredentialId),
            type = "public-key",
            response = new
            {
                authenticatorData = Base64Url.EncodeToString(new byte[37]),
                clientDataJSON = Base64Url.EncodeToString(Encoding.UTF8.GetBytes("{\"type\":\"webauthn.get\",\"challenge\":\"bad\",\"origin\":\"http://localhost\"}")),
                signature = Base64Url.EncodeToString(new byte[64]),
                userHandle = Base64Url.EncodeToString(host.AdminUserId.ToByteArray()),
            },
        });

        using var optReq2 = host.CreateLocalhostRequest(HttpMethod.Post, "/api/v1/auth/passkey/options", new { }, "203.0.113.50");
        PasswordlessPasskeyOptionsResponse opt2 = (await (await host.Client.SendAsync(optReq2)).Content.ReadFromJsonAsync<PasswordlessPasskeyOptionsResponse>())!;
        using var badVerifyReq1 = host.CreateLocalhostRequest(
            HttpMethod.Post,
            "/api/v1/auth/passkey/verify",
            new PasswordlessPasskeyVerifyRequest(opt2.ChallengeId, forgedAssertion),
            "203.0.113.50");
        (await host.Client.SendAsync(badVerifyReq1)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var optReq3 = host.CreateLocalhostRequest(HttpMethod.Post, "/api/v1/auth/passkey/options", new { }, "203.0.113.50");
        PasswordlessPasskeyOptionsResponse opt3 = (await (await host.Client.SendAsync(optReq3)).Content.ReadFromJsonAsync<PasswordlessPasskeyOptionsResponse>())!;
        using var badVerifyReq2 = host.CreateLocalhostRequest(
            HttpMethod.Post,
            "/api/v1/auth/passkey/verify",
            new PasswordlessPasskeyVerifyRequest(opt3.ChallengeId, forgedAssertion),
            "203.0.113.50");
        (await host.Client.SendAsync(badVerifyReq2)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        using IServiceScope scope = host.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        (await db.AuditLogs.AnyAsync(a => a.Action == "ADMIN_LOGIN_PASSKEY_FAILED" && a.Result == "Failure")).Should().BeTrue();
    }

    /// <summary>
    /// [UT_PASSKEY_004_PasswordlessVerify_RejectsLockedAdminAccount_EvenWithValidSignature]
    /// ロック中の管理者アカウントは有効なパスキー署名であっても 401 で拒否され監査ログへ記録されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_PASSKEY_004_PasswordlessVerify_RejectsLockedAdminAccount_EvenWithValidSignature()
    {
        await using var host = await PasskeyTestHost.CreateAsync();
        using var auth = await host.RegisterPasskeyAsync(host.AdminUserId, "LockedUserKey");

        using (IServiceScope scope = host.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            AdminUserEntity admin = await db.AdminUsers.FirstAsync(a => a.Id == host.AdminUserId);
            admin.IsLocked = true;
            admin.LockedUntil = DateTimeOffset.UtcNow.AddHours(1);
            await db.SaveChangesAsync();
        }

        using var optReq = host.CreateLocalhostRequest(HttpMethod.Post, "/api/v1/auth/passkey/options", new { });
        PasswordlessPasskeyOptionsResponse opt = (await (await host.Client.SendAsync(optReq)).Content.ReadFromJsonAsync<PasswordlessPasskeyOptionsResponse>())!;
        JsonElement assertion = auth.CreateAssertionResponse(opt.Options, host.Origin, signCount: 1, userHandle: host.AdminUserId.ToByteArray());

        using var verifyReq = host.CreateLocalhostRequest(
            HttpMethod.Post,
            "/api/v1/auth/passkey/verify",
            new PasswordlessPasskeyVerifyRequest(opt.ChallengeId, assertion));
        HttpResponseMessage resp = await host.Client.SendAsync(verifyReq);
        resp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using (IServiceScope scope = host.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            (await db.AuditLogs.AnyAsync(a => a.Action == "ADMIN_LOGIN_LOCKED")).Should().BeTrue();
        }
    }

    /// <summary>
    /// [UT_PASSKEY_005_DesktopManagementApiClient_BootstrapStatusWithHasPasskeys_DeserializesCleanly]
    /// Desktop アプリの <see cref="ManagementApiClient.GetBootstrapStatusAsync"/> が <c>hasPasskeys</c> を含む JSON 応答と後方互換性を保つことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_PASSKEY_005_DesktopManagementApiClient_BootstrapStatusWithHasPasskeys_DeserializesCleanly()
    {
        await using var host = await PasskeyTestHost.CreateAsync();
        using var _ = await host.RegisterPasskeyAsync(host.AdminUserId, "DesktopCompatKey");

        using var desktopHttp = new HttpClient { BaseAddress = host.Client.BaseAddress };
        var apiClient = new ManagementApiClient(desktopHttp);
        bool? initialized = await apiClient.GetBootstrapStatusAsync();
        initialized.Should().BeTrue();
    }

    private sealed class PasskeyTestHost : IAsyncDisposable
    {
        private readonly SqliteConnection _sqlite;
        public WebApplication App { get; }
        public HttpClient Client { get; }
        public Guid AdminUserId { get; }
        public string AdminUsername { get; }
        public int Port { get; }
        public string Origin => $"http://localhost:{Port}";

        private PasskeyTestHost(
            SqliteConnection sqlite,
            WebApplication app,
            HttpClient client,
            Guid adminUserId,
            string adminUsername,
            int port)
        {
            _sqlite = sqlite;
            App = app;
            Client = client;
            AdminUserId = adminUserId;
            AdminUsername = adminUsername;
            Port = port;
        }

        public HttpRequestMessage CreateLocalhostRequest(HttpMethod method, string path, object body, string? remoteIpOverride = null)
        {
            var req = new HttpRequestMessage(method, path);
            req.Headers.Host = $"localhost:{Port}";
            req.Headers.TryAddWithoutValidation("Origin", Origin);
            if (!string.IsNullOrWhiteSpace(remoteIpOverride))
            {
                req.Headers.TryAddWithoutValidation("X-Test-Client-Ip", remoteIpOverride);
            }
            req.Content = JsonContent.Create(body);
            return req;
        }

        public async Task<WebAuthnPasskeyTests.SoftwareWebAuthnAuthenticator> RegisterPasskeyAsync(Guid adminId, string deviceName)
        {
            var passkeys = App.Services.GetRequiredService<WebAuthnPasskeyService>();
            var auth = new WebAuthnPasskeyTests.SoftwareWebAuthnAuthenticator(Guid.Parse("12345678-1234-1234-1234-1234567890ab"));
            (string regChallengeId, JsonElement regOptions) = passkeys.CreateRegistrationOptions(
                adminId,
                AdminUsername,
                "localhost",
                Origin,
                Array.Empty<byte[]>());
            JsonElement att = auth.CreateAttestationResponse(regOptions, Origin, initialSignCount: 0);
            var regRes = await passkeys.VerifyRegistrationAsync(
                regChallengeId,
                adminId,
                "localhost",
                Origin,
                att,
                (_, _) => Task.FromResult(true),
                CancellationToken.None);
            regRes.Success.Should().BeTrue(regRes.ErrorMessage);

            using IServiceScope scope = App.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            db.AdminWebAuthnCredentials.Add(new AdminWebAuthnCredentialEntity
            {
                Id = Guid.CreateVersion7(),
                AdminUserId = adminId,
                CredentialId = regRes.Credential!.Id,
                PublicKey = regRes.Credential.PublicKey,
                SignCount = regRes.Credential.SignCount,
                DeviceName = deviceName,
                Aaguid = regRes.Aaguid,
                Transports = "internal",
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            return auth;
        }

        public static async Task<PasskeyTestHost> CreateAsync()
        {
            var sqlite = new SqliteConnection("Data Source=:memory:");
            await sqlite.OpenAsync();

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-tests");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            Guid adminId = Guid.CreateVersion7();
            const string adminUser = "passkey-superadmin";
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = adminId,
                    Username = adminUser,
                    PasswordHash = hasher.HashPassword("Str0ng!PasskeyAdm1n"),
                    Role = ManagementRbac.RoleSuperAdmin,
                    TotpEnabled = false,
                    IsLocked = false,
                });
                await db.SaveChangesAsync();
            }

            var accessControl = app.Services.GetRequiredService<ManagementAccessControlService>();
            accessControl.UpdatePolicy(["127.0.0.1", "::1", "203.0.113.50"], alwaysAllowLocalhost: true);

            app.Use(async (ctx, next) =>
            {
                if (ctx.Request.Headers.TryGetValue("X-Test-Client-Ip", out var ipHeader)
                    && IPAddress.TryParse(ipHeader.ToString(), out IPAddress? parsedIp))
                {
                    ctx.Connection.RemoteIpAddress = parsedIp;
                }
                await next();
            });

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            var baseUri = new Uri(app.Urls.First());
            var client = new HttpClient { BaseAddress = baseUri };
            return new PasskeyTestHost(sqlite, app, client, adminId, adminUser, baseUri.Port);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            await _sqlite.DisposeAsync();
        }
    }
}

