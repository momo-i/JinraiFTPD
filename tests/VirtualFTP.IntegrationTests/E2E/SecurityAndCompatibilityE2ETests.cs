using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using FluentAssertions;
using Grpc.Net.Client;
using Microsoft.Extensions.DependencyInjection;
using VirtualFTP.Contracts.Ipc.V1;
using VirtualFTP.Core;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using ProtoErrorCode = VirtualFTP.Contracts.Ipc.V1.ErrorCode;

namespace VirtualFTP.IntegrationTests.E2E;

public sealed class SecurityAndCompatibilityE2ETests
{
    [Fact]
    public async Task ST001_SymlinkAndJunctionEscape_IsBlockedInRealE2E()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();

        string linkPath = Path.Combine(fx.MountRoot, "escape");
        if (!TryCreateLink(linkPath, fx.OutsideRoot))
        {
            return;
        }

        string token = await BootstrapAndProvisionAsync(fx, "alice", "AlicePass!123", VfsPermission.Read | VfsPermission.List | VfsPermission.Write);

        await using var ftp = new FtpTestClient();
        await ConnectAndLoginFtpsAsync(ftp, fx.FtpPort, "alice", "AlicePass!123");

        string reply = await ftp.TryDataCommandExpectErrorAsync("127.0.0.1", "RETR /escape/secret.txt");
        reply.Should().StartWith("550");

        _ = token;
    }

    [Fact]
    public async Task ST002_FtpBouncePortWithDifferentIp_IsRejected()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();
        await BootstrapAndProvisionAsync(fx, "alice", "AlicePass!123", VfsPermission.Read | VfsPermission.List);

        await using var ftp = new FtpTestClient();
        await ConnectAndLoginFtpsAsync(ftp, fx.FtpPort, "alice", "AlicePass!123");

        string portReply = await ftp.CommandAsync("PORT 198,51,100,42,195,80");
        portReply.Should().StartWith("501");

        string eprtReply = await ftp.CommandAsync("EPRT |1|198.51.100.42|50000|");
        eprtReply.Should().StartWith("501");
    }

    [Fact]
    public async Task ST003_PasvHijackFromDifferentLocalIp_IsDiscardedAndLegitClientSucceeds()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();
        await BootstrapAndProvisionAsync(fx, "alice", "AlicePass!123", VfsPermission.Read | VfsPermission.List);
        await File.WriteAllTextAsync(Path.Combine(fx.MountRoot, "hello.txt"), "LEGIT-DATA");

        await using var ftp = new FtpTestClient();
        await ConnectAndLoginFtpsAsync(ftp, fx.FtpPort, "alice", "AlicePass!123");

        int dataPort = await ftp.EnterEpsvAndGetPortAsync();

        // Attacker connects first from a different local loopback IP (127.0.0.2)
        try
        {
            using var attacker = new TcpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("127.0.0.2"), 0));
            await attacker.ConnectAsync("127.0.0.1", dataPort);
        }
        catch
        {
            // Some environments may not bind 127.0.0.2; legit client check still proceeds
        }

        // Legitimate client connects from 127.0.0.1, sends RETR, then upgrades data connection to TLS
        using var legitTcp = new TcpClient();
        await legitTcp.ConnectAsync("127.0.0.1", dataPort);

        string r150 = await ftp.CommandAsync("RETR /hello.txt");
        r150.Should().StartWith("150");

        await using var legitSsl = new SslStream(legitTcp.GetStream(), false, static (_, _, _, _) => true);
        await legitSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "127.0.0.1",
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
        });

        using var ms = new MemoryStream();
        await legitSsl.CopyToAsync(ms);
        string r226 = await ftp.ReadReplyAsync();
        r226.Should().StartWith("226");
        Encoding.UTF8.GetString(ms.ToArray()).Should().Be("LEGIT-DATA");
    }

    [Fact]
    public async Task ST004_PlaintextUserAndProtC_AreRejectedByDefault()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync(allowPlaintextFtp: false, requireProtP: true);

        await using var ftp = new FtpTestClient();
        string banner = await ftp.ConnectAsync("127.0.0.1", fx.FtpPort);
        banner.Should().StartWith("220");

        string plainUser = await ftp.CommandAsync("USER alice");
        plainUser.Should().StartWith("530");

        string auth = await ftp.AuthTlsAsync("127.0.0.1");
        auth.Should().StartWith("234");

        string pbsz = await ftp.CommandAsync("PBSZ 0");
        pbsz.Should().StartWith("200");

        string protC = await ftp.CommandAsync("PROT C");
        protC.Should().StartWith("534");
    }

    [Fact]
    public async Task ST005_Tls10AndTls11Downgrade_AreRejectedByRustls()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();

        await using var ftp = new FtpTestClient();
        await ftp.ConnectAsync("127.0.0.1", fx.FtpPort);
        string auth = await ftp.CommandAsync("AUTH TLS");
        auth.Should().StartWith("234");

        // Attempt legacy TLS 1.0/1.1 handshake on Implicit FTPS port directly
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", fx.ImplicitFtpsPort);
        await using var ssl = new SslStream(tcp.GetStream(), false, static (_, _, _, _) => true);

#pragma warning disable SYSLIB0039 // Intentionally testing legacy TLS 1.0/1.1 rejection
        Func<Task> act = () => ssl.AuthenticateAsClientAsync("127.0.0.1", null, SslProtocols.Tls | SslProtocols.Tls11, false);
#pragma warning restore SYSLIB0039
        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task ST006_CrossUserHandleHijack_IsRejectedWithAccessDenied()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();
        await BootstrapAndProvisionAsync(fx, "alice", "AlicePass!123", VfsPermission.Read | VfsPermission.List);
        await CreateFtpUserAsync(fx, "bob", "BobPass!123", VfsPermission.Read | VfsPermission.List);
        await File.WriteAllTextAsync(Path.Combine(fx.MountRoot, "alice.txt"), "ALICE-ONLY");

        using GrpcChannel channel = CreateIpcChannel(fx.IpcEndpoint);
        var client = new EngineControlService.EngineControlServiceClient(channel);

        AuthenticateResponse authA = await client.AuthenticateAsync(new AuthenticateRequest
        {
            EngineId = fx.EngineId,
            Username = "alice",
            Password = "AlicePass!123",
            ClientIp = "127.0.0.1",
            IsTls = true,
            Protocol = "FTPS",
        });

        AuthenticateResponse authB = await client.AuthenticateAsync(new AuthenticateRequest
        {
            EngineId = fx.EngineId,
            Username = "bob",
            Password = "BobPass!123",
            ClientIp = "127.0.0.1",
            IsTls = true,
            Protocol = "FTPS",
        });

        OpenReadResponse openA = await client.OpenReadAsync(new OpenReadRequest
        {
            EngineId = fx.EngineId,
            SessionToken = authA.SessionToken,
            TransferId = "tx-st006",
            CurrentVirtualCwd = "/",
            TargetPath = "/alice.txt",
        });
        openA.Status.Code.Should().Be(ProtoErrorCode.Ok);

        CloseReadResponse hijackClose = await client.CloseReadAsync(new CloseReadRequest
        {
            EngineId = fx.EngineId,
            SessionToken = authB.SessionToken,
            ReadHandle = openA.ReadHandle,
        });
        hijackClose.Status.Code.Should().Be(ProtoErrorCode.AccessDenied);
    }

    [Fact]
    public async Task CT001_CT002_IT006_ExplicitAndImplicitFtps_Utf8JapaneseAndRestResume()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();
        await BootstrapAndProvisionAsync(fx, "alice", "AlicePass!123", VfsPermission.Read | VfsPermission.List | VfsPermission.Write);

        byte[] payload = Encoding.UTF8.GetBytes("前半データ_後半データ_VirtualFTP_日本語テスト_1234567890");
        string jpFile = "/テスト文書_日本語.txt";

        // CT-001: Explicit FTPS upload + MLSD + REST download
        await using (var explicitFtp = new FtpTestClient())
        {
            await ConnectAndLoginFtpsAsync(explicitFtp, fx.FtpPort, "alice", "AlicePass!123");

            string uploadReply = await explicitFtp.UploadAsync("127.0.0.1", jpFile, payload, useTls: true);
            uploadReply.Should().StartWith("226");

            // MLSD listing
            (TcpClient listTcp, Stream listStream) = await explicitFtp.OpenDataAfterCommandAsync("127.0.0.1", "MLSD /", useTls: true);
            using (listTcp)
            await using (listStream)
            {
                using var sr = new StreamReader(listStream, Encoding.UTF8);
                string listing = await sr.ReadToEndAsync();
                (await explicitFtp.ReadReplyAsync()).Should().StartWith("226");
                listing.Should().Contain("テスト文書_日本語.txt");
            }

            // IT-006: REST offset resume download
            int splitOffset = 15;
            string restReply = await explicitFtp.CommandAsync($"REST {splitOffset}");
            restReply.Should().StartWith("350");

            byte[] tail = await explicitFtp.DownloadAsync("127.0.0.1", jpFile, useTls: true);
            tail.Should().Equal(payload[splitOffset..]);
        }

        // CT-002: Implicit FTPS (Port 990 equivalent)
        await using (var implicitFtp = new FtpTestClient())
        {
            string banner = await implicitFtp.ConnectAsync("127.0.0.1", fx.ImplicitFtpsPort, implicitTls: true);
            banner.Should().StartWith("220");

            (await implicitFtp.CommandAsync("PBSZ 0")).Should().StartWith("200");
            (await implicitFtp.CommandAsync("PROT P")).Should().StartWith("200");
            (await implicitFtp.CommandAsync("USER alice")).Should().StartWith("331");
            (await implicitFtp.CommandAsync("PASS AlicePass!123")).Should().StartWith("230");

            byte[] downloaded = await implicitFtp.DownloadAsync("127.0.0.1", jpFile, useTls: true);
            downloaded.Should().Equal(payload);
        }
    }

    [Fact]
    public async Task UI001_UI004_ManagementApiChanges_TakeEffectImmediatelyOnFtps()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();

        string adminToken = await BootstrapAndProvisionAsync(fx, "alice", "AlicePass!123", VfsPermission.Read | VfsPermission.List | VfsPermission.Write);

        // First upload succeeds
        await using var ftp = new FtpTestClient();
        await ConnectAndLoginFtpsAsync(ftp, fx.FtpPort, "alice", "AlicePass!123");
        string firstUpload = await ftp.UploadAsync("127.0.0.1", "/allowed.txt", Encoding.UTF8.GetBytes("ok"), useTls: true);
        firstUpload.Should().StartWith("226");

        // Admin applies Explicit Deny(Write) on / via Management API (SCR-031)
        Guid aliceId;
        using (IServiceScope scope = fx.HostApp.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            aliceId = db.FtpUsers.Single(u => u.Username == "alice").Id;
        }

        using var aclReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/acls");
        aclReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        aclReq.Content = JsonContent.Create(new AclUpsertRequest("/", "User", aliceId, "Deny", (int)VfsPermission.Write, true));
        HttpResponseMessage aclResp = await fx.ManagementClient.SendAsync(aclReq);
        aclResp.IsSuccessStatusCode.Should().BeTrue();

        // Subsequent STOR is immediately denied with 550
        string deniedReply = await ftp.TryDataCommandExpectErrorAsync("127.0.0.1", "STOR /blocked.txt");
        deniedReply.Should().StartWith("550");
    }

    private static async Task<string> BootstrapAndProvisionAsync(
        VirtualFtpE2EFixture fx,
        string ftpUser,
        string ftpPass,
        VfsPermission permissions)
    {
        var sessions = fx.HostApp.Services.GetRequiredService<ManagementSessionService>();
        string bsToken = sessions.CurrentBootstrapToken!;

        HttpResponseMessage bsResp = await fx.ManagementClient.PostAsJsonAsync(
            "/api/v1/auth/bootstrap",
            new BootstrapRequest(bsToken, "superadmin", "SuperPass!1234"));
        bsResp.EnsureSuccessStatusCode();
        BootstrapResponse bsData = (await bsResp.Content.ReadFromJsonAsync<BootstrapResponse>())!;

        HttpResponseMessage loginResp = await fx.ManagementClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("superadmin", "SuperPass!1234"));
        LoginResponse loginData = (await loginResp.Content.ReadFromJsonAsync<LoginResponse>())!;

        HttpResponseMessage totpResp = await fx.ManagementClient.PostAsJsonAsync(
            "/api/v1/auth/totp",
            new TotpVerifyRequest(loginData.MfaToken!, bsData.RecoveryCodes[0]));
        totpResp.EnsureSuccessStatusCode();
        AuthTokenResponse authToken = (await totpResp.Content.ReadFromJsonAsync<AuthTokenResponse>())!;

        using var mountReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mounts");
        mountReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken.AccessToken);
        mountReq.Content = JsonContent.Create(new MountUpsertRequest("/", "Local", fx.MountRoot, false, true));
        (await fx.ManagementClient.SendAsync(mountReq)).EnsureSuccessStatusCode();

        await CreateFtpUserWithTokenAsync(fx, authToken.AccessToken, ftpUser, ftpPass, permissions);
        return authToken.AccessToken;
    }

    private static async Task CreateFtpUserAsync(VirtualFtpE2EFixture fx, string username, string password, VfsPermission permissions)
    {
        var sessions = fx.HostApp.Services.GetRequiredService<ManagementSessionService>();
        Guid adminId;
        using (IServiceScope scope = fx.HostApp.Services.CreateScope())
        {
            adminId = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>().AdminUsers.First().Id;
        }

        string token = sessions.CreateSession(adminId, "superadmin", "SuperAdmin").Token;
        await CreateFtpUserWithTokenAsync(fx, token, username, password, permissions);
    }

    private static async Task CreateFtpUserWithTokenAsync(
        VirtualFtpE2EFixture fx,
        string adminToken,
        string username,
        string password,
        VfsPermission permissions)
    {
        using var userReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users");
        userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        userReq.Content = JsonContent.Create(new FtpUserUpsertRequest(username, password, true, "/", 0, 0, 0, null));
        HttpResponseMessage userResp = await fx.ManagementClient.SendAsync(userReq);
        userResp.EnsureSuccessStatusCode();
        FtpUserDto createdUser = (await userResp.Content.ReadFromJsonAsync<FtpUserDto>())!;

        using var aclReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/acls");
        aclReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        aclReq.Content = JsonContent.Create(new AclUpsertRequest("/", "User", createdUser.Id, "Allow", (int)permissions, true));
        (await fx.ManagementClient.SendAsync(aclReq)).EnsureSuccessStatusCode();
    }

    private static async Task ConnectAndLoginFtpsAsync(FtpTestClient ftp, int port, string user, string pass)
    {
        (await ftp.ConnectAsync("127.0.0.1", port)).Should().StartWith("220");
        (await ftp.AuthTlsAsync("127.0.0.1")).Should().StartWith("234");
        (await ftp.CommandAsync("PBSZ 0")).Should().StartWith("200");
        (await ftp.CommandAsync("PROT P")).Should().StartWith("200");
        (await ftp.CommandAsync($"USER {user}")).Should().StartWith("331");
        (await ftp.CommandAsync($"PASS {pass}")).Should().StartWith("230");
    }

    private static GrpcChannel CreateIpcChannel(string endpoint)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                if (OperatingSystem.IsWindows())
                {
                    string pipeName = endpoint.Replace(@"\\.\pipe\", string.Empty, StringComparison.OrdinalIgnoreCase);
                    var pipe = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
                    await pipe.ConnectAsync(ct);
                    return pipe;
                }

                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(endpoint), ct);
                return new NetworkStream(socket, ownsSocket: true);
            },
        };
        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = handler });
    }

    private static bool TryCreateLink(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            proc?.WaitForExit(5000);
            return proc?.ExitCode == 0;
        }

        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

