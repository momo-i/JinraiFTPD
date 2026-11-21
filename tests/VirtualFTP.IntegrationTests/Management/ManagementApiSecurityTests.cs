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

public sealed class ManagementApiSecurityTests : IAsyncLifetime
{
    private SqliteConnection? _sqliteConn;
    private WebApplication? _app;
    private HttpClient? _client;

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
}

