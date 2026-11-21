using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using VirtualFTP.Core;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;

namespace VirtualFTP.IntegrationTests.E2E;

public sealed class LoadAndRecoveryE2ETests
{
    [Fact]
    public async Task PT001_PT002_ConcurrentFtpsUploadsAndDownloads_ZeroDataCorruption()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();
        await ProvisionBasicAsync(fx, "alice", "AlicePass!123");

        const int concurrency = 12;
        Task[] tasks = Enumerable.Range(0, concurrency).Select(async i =>
        {
            byte[] payload = new byte[128 * 1024];
            Random.Shared.NextBytes(payload);
            byte[] expectedHash = SHA256.HashData(payload);

            await using var ftp = new FtpTestClient();
            await ConnectAndLoginAsync(ftp, fx.FtpPort, "alice", "AlicePass!123");

            string path = $"/concurrent_{i}.bin";
            string upReply = await ftp.UploadAsync("127.0.0.1", path, payload, useTls: true);
            upReply.Should().StartWith("226");

            byte[] downloaded = await ftp.DownloadAsync("127.0.0.1", path, useTls: true);
            SHA256.HashData(downloaded).Should().Equal(expectedHash);
        }).ToArray();

        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task PT003_SlowClientDownload_BackpressureBoundsHostMemory()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();
        await ProvisionBasicAsync(fx, "alice", "AlicePass!123");

        // 100 MiB sparse/patterned file on mount
        string largeFile = Path.Combine(fx.MountRoot, "large100mb.bin");
        const long fileSize = 100L * 1024 * 1024;
        await using (FileStream fs = File.Create(largeFile))
        {
            fs.SetLength(fileSize);
        }

        long memoryBefore = GC.GetTotalMemory(forceFullCollection: true);

        await using var ftp = new FtpTestClient();
        await ConnectAndLoginAsync(ftp, fx.FtpPort, "alice", "AlicePass!123");

        // Slow throttled client reads in 256 KiB chunks with 1 ms delay per MiB and discards payload
        long downloadedBytes = await ftp.DownloadAndDiscardAsync("127.0.0.1", "/large100mb.bin", useTls: true, throttleBytesPerRead: 262_144, throttleDelayMs: 1);
        downloadedBytes.Should().Be(fileSize);

        long memoryAfter = GC.GetTotalMemory(forceFullCollection: true);
        // Backpressure ensures Host managed heap does not buffer the entire 100 MiB file
        (memoryAfter - memoryBefore).Should().BeLessThan(64L * 1024 * 1024);
    }

    [Fact]
    public async Task PT004_KilledEngineProcess_IsRestartedAndAcceptsNewConnections()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();
        await ProvisionBasicAsync(fx, "alice", "AlicePass!123");

        await using (var ftp1 = new FtpTestClient())
        {
            await ConnectAndLoginAsync(ftp1, fx.FtpPort, "alice", "AlicePass!123");
        }

        // Simulate abrupt crash of virtualftp-engine
        fx.EngineProcess!.Kill(entireProcessTree: true);
        await fx.EngineProcess.WaitForExitAsync();

        // Restart engine process (simulating supervisor recovery)
        fx.StartEngineProcess();
        await WaitForPortAsync("127.0.0.1", fx.FtpPort, TimeSpan.FromSeconds(15));

        await using var ftp2 = new FtpTestClient();
        await ConnectAndLoginAsync(ftp2, fx.FtpPort, "alice", "AlicePass!123");
    }

    [Fact]
    public async Task PT005_HostStopped_EngineDegradesSafelyWith421()
    {
        await using var fx = new VirtualFtpE2EFixture();
        await fx.StartAsync();

        // Stop C# Host while Rust Engine remains running
        await fx.StopHostAsync();
        await Task.Delay(300);

        await using var ftp = new FtpTestClient();
        string reply = await ftp.ConnectAsync("127.0.0.1", fx.FtpPort);
        if (reply.StartsWith("220", StringComparison.Ordinal))
        {
            string afterAuthOrUser = await ftp.CommandAsync("AUTH TLS");
            // Either immediate 421 or 421 on IPC-dependent command
            if (afterAuthOrUser.StartsWith("234", StringComparison.Ordinal))
            {
                await using var ftp2 = new FtpTestClient();
                await ftp2.ConnectAsync("127.0.0.1", fx.FtpPort);
                await ftp2.AuthTlsAsync("127.0.0.1");
                await ftp2.CommandAsync("USER alice");
                string passReply = await ftp2.CommandAsync("PASS secret");
                passReply.Should().StartWith("421");
            }
            else
            {
                afterAuthOrUser.Should().StartWith("421");
            }
        }
        else
        {
            reply.Should().StartWith("421");
        }
    }

    private static async Task ProvisionBasicAsync(VirtualFtpE2EFixture fx, string user, string pass)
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
        AuthTokenResponse authToken = (await totpResp.Content.ReadFromJsonAsync<AuthTokenResponse>())!;

        using var mountReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mounts");
        mountReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken.AccessToken);
        mountReq.Content = JsonContent.Create(new MountUpsertRequest("/", "Local", fx.MountRoot, false, true));
        (await fx.ManagementClient.SendAsync(mountReq)).EnsureSuccessStatusCode();

        using var userReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/users");
        userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken.AccessToken);
        userReq.Content = JsonContent.Create(new FtpUserUpsertRequest(user, pass, true, "/", 0, 0, 0, null));
        HttpResponseMessage userResp = await fx.ManagementClient.SendAsync(userReq);
        userResp.EnsureSuccessStatusCode();
        FtpUserDto createdUser = (await userResp.Content.ReadFromJsonAsync<FtpUserDto>())!;

        using var aclReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/acls");
        aclReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authToken.AccessToken);
        aclReq.Content = JsonContent.Create(new AclUpsertRequest("/", "User", createdUser.Id, "Allow",
            (int)(VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.Delete), true));
        (await fx.ManagementClient.SendAsync(aclReq)).EnsureSuccessStatusCode();
    }

    private static async Task ConnectAndLoginAsync(FtpTestClient ftp, int port, string user, string pass)
    {
        (await ftp.ConnectAsync("127.0.0.1", port)).Should().StartWith("220");
        (await ftp.AuthTlsAsync("127.0.0.1")).Should().StartWith("234");
        (await ftp.CommandAsync("PBSZ 0")).Should().StartWith("200");
        (await ftp.CommandAsync("PROT P")).Should().StartWith("200");
        (await ftp.CommandAsync($"USER {user}")).Should().StartWith("331");
        (await ftp.CommandAsync($"PASS {pass}")).Should().StartWith("230");
    }

    private static async Task WaitForPortAsync(string host, int port, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var tcp = new System.Net.Sockets.TcpClient();
                await tcp.ConnectAsync(host, port);
                return;
            }
            catch
            {
                await Task.Delay(100);
            }
        }
        throw new TimeoutException($"Timed out waiting for {host}:{port}");
    }
}

