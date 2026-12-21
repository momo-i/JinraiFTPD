// ============================================================================
// ファイル名 : LoadAndRecoveryE2ETests.cs
// 機能概要   : 負荷・バックプレッシャー・障害復旧に関する E2E テスト（PT-001〜PT-007）
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-21
// ============================================================================

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.IntegrationTests.E2E;

/// <summary>
/// 負荷耐性、バックプレッシャー制御、およびプロセス障害復旧を検証する E2E テストクラスです。
/// </summary>
public sealed class LoadAndRecoveryE2ETests
{
    /// <summary>
    /// [PT001_PT002_ConcurrentFtpsUploadsAndDownloads_ZeroDataCorruption] 複数クライアントによる FTPS 並列アップロードとダウンロードでデータ破損が発生しないことを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：実プロセス（Engine）および一時ディレクトリを起動するため、実行環境で Rust エンジンバイナリがビルド済みである必要があります。
    /// </remarks>
    [Fact]
    public async Task PT001_PT002_ConcurrentFtpsUploadsAndDownloads_ZeroDataCorruption()
    {
        await using var fx = new JinraiFtpdE2EFixture();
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

    /// <summary>
    /// [PT003_SlowClientDownload_BackpressureBoundsHostMemory] 低速クライアントへの大容量ファイル配信時にバックプレッシャーにより Host ヒープ増加が抑制されることを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：100 MiB の一時ファイルを生成し、GC.GetTotalMemory によりメモリ増加量を計測します。
    /// </remarks>
    [Fact]
    public async Task PT003_SlowClientDownload_BackpressureBoundsHostMemory()
    {
        await using var fx = new JinraiFtpdE2EFixture();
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

    /// <summary>
    /// [PT004_KilledEngineProcess_IsRestartedAndAcceptsNewConnections] Engine プロセス強制終了後に再起動することで新規接続を正常に受け付けることを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：副作用としてテストフィクスチャ内の Engine プロセスを強制終了および再起動します。
    /// </remarks>
    [Fact]
    public async Task PT004_KilledEngineProcess_IsRestartedAndAcceptsNewConnections()
    {
        await using var fx = new JinraiFtpdE2EFixture();
        await fx.StartAsync();
        await ProvisionBasicAsync(fx, "alice", "AlicePass!123");

        await using (var ftp1 = new FtpTestClient())
        {
            await ConnectAndLoginAsync(ftp1, fx.FtpPort, "alice", "AlicePass!123");
        }

        // Simulate abrupt crash of jinraiftpd-engine
        fx.EngineProcess!.Kill(entireProcessTree: true);
        await fx.EngineProcess.WaitForExitAsync();

        // Restart engine process (simulating supervisor recovery)
        fx.StartEngineProcess();
        await WaitForPortAsync("127.0.0.1", fx.FtpPort, TimeSpan.FromSeconds(15));

        await using var ftp2 = new FtpTestClient();
        await ConnectAndLoginAsync(ftp2, fx.FtpPort, "alice", "AlicePass!123");
    }

    /// <summary>
    /// [PT005_HostStopped_EngineDegradesSafelyWith421] Host 停止時に Engine が IPC 依存コマンドに対して 421 応答で安全に縮退することを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：Host 停止後に短時間の待機を行い、即時 421 またはコマンド実行時 421 のいずれかを許容します。
    /// </remarks>
    [Fact]
    public async Task PT005_HostStopped_EngineDegradesSafelyWith421()
    {
        await using var fx = new JinraiFtpdE2EFixture();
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

    /// <summary>
    /// [PT006_LargeFtpsUpload_MultiMegabyteStreamsWithoutDeadlockAndMatchesSha256]
    /// 3 MiB の Explicit FTPS アップロード（STOR）がデッドロックせず完了し、ファイル内容・再ダウンロード・テレメトリー RX が一致すること、および一時ファイルが残存しないことを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    [Fact]
    public async Task PT006_LargeFtpsUpload_MultiMegabyteStreamsWithoutDeadlockAndMatchesSha256()
    {
        await using var fx = new JinraiFtpdE2EFixture();
        await fx.StartAsync();
        await ProvisionBasicAsync(fx, "alice", "AlicePass!123");

        const int payloadSize = 3 * 1024 * 1024;
        byte[] payload = new byte[payloadSize];
        Random.Shared.NextBytes(payload);
        byte[] expectedHash = SHA256.HashData(payload);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var ftp = new FtpTestClient();
        await ConnectAndLoginAsync(ftp, fx.FtpPort, "alice", "AlicePass!123");

        string upReply = await ftp.UploadAsync("127.0.0.1", "/large3mb.bin", payload, useTls: true, ct: cts.Token);
        upReply.Should().StartWith("226");

        string uploadedPath = Path.Combine(fx.MountRoot, "large3mb.bin");
        File.Exists(uploadedPath).Should().BeTrue();
        new FileInfo(uploadedPath).Length.Should().Be(payloadSize);
        SHA256.HashData(await File.ReadAllBytesAsync(uploadedPath, cts.Token)).Should().Equal(expectedHash);

        Directory.GetFiles(fx.MountRoot, "*.vftp.part.*.tmp", SearchOption.AllDirectories).Should().BeEmpty();

        byte[] downloaded = await ftp.DownloadAsync("127.0.0.1", "/large3mb.bin", useTls: true, ct: cts.Token);
        SHA256.HashData(downloaded).Should().Equal(expectedHash);

        var telemetry = fx.HostApp.Services.GetRequiredService<IDashboardTelemetryService>();
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        long bytesReceived = 0;
        while (DateTime.UtcNow < deadline)
        {
            bytesReceived = telemetry.GetEngineSnapshot().BytesReceivedTotal;
            if (bytesReceived >= payloadSize)
            {
                break;
            }

            await Task.Delay(100, cts.Token);
        }

        bytesReceived.Should().BeGreaterThanOrEqualTo(payloadSize);
    }

    /// <summary>
    /// [PT007_AbortedFtpsUpload_CleansUpTempFileAndReleasesSession]
    /// Explicit FTPS の STOR アップロード途中でデータチャネルを TCP RST 切断し制御チャネルも破棄した場合に、一時ファイル・対象ファイル・アクティブセッション・アクティブハンドルが解放されることを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    [Fact]
    public async Task PT007_AbortedFtpsUpload_CleansUpTempFileAndReleasesSession()
    {
        await using var fx = new JinraiFtpdE2EFixture();
        await fx.StartAsync();
        await ProvisionBasicAsync(fx, "alice", "AlicePass!123");

        byte[] partialPayload = new byte[512 * 1024];
        Random.Shared.NextBytes(partialPayload);

        var ftp = new FtpTestClient();
        try
        {
            await ConnectAndLoginAsync(ftp, fx.FtpPort, "alice", "AlicePass!123");
            (TcpClient dataTcp, Stream dataStream) = await ftp.OpenDataAfterCommandAsync("127.0.0.1", "STOR /aborted_upload.bin", useTls: true);
            await dataStream.WriteAsync(partialPayload);
            await dataStream.FlushAsync();

            // Simulate abrupt TCP RST on data connection
            dataTcp.Client.LingerState = new LingerOption(true, 0);
            dataTcp.Close();
        }
        finally
        {
            await ftp.DisposeAsync();
        }

        var sessionManager = fx.HostApp.Services.GetRequiredService<ISessionManager>();
        var handleTable = fx.HostApp.Services.GetRequiredService<HandleTable>();
        string targetPath = Path.Combine(fx.MountRoot, "aborted_upload.bin");

        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        string[] leftoverTmps = [];
        int activeSessions = -1;
        int activeHandles = -1;

        while (DateTime.UtcNow < deadline)
        {
            leftoverTmps = Directory.GetFiles(fx.MountRoot, "*.vftp.part.*.tmp", SearchOption.AllDirectories);
            activeSessions = sessionManager.GetActiveSessions().Count;
            activeHandles = handleTable.ActiveHandleCount;
            if (leftoverTmps.Length == 0 && !File.Exists(targetPath) && activeSessions == 0 && activeHandles == 0)
            {
                break;
            }

            await Task.Delay(150);
        }

        leftoverTmps.Should().BeEmpty();
        File.Exists(targetPath).Should().BeFalse();
        activeSessions.Should().Be(0);
        activeHandles.Should().Be(0);
    }

    /// <summary>
    /// [ProvisionBasicAsync] 管理 API を通じて管理者ブートストラップ、マウント作成、FTP ユーザーおよびフル権限 ACL の初期設定を行います。
    /// </summary>
    /// <param name="fx">テスト実行中の E2E フィクスチャ。</param>
    /// <param name="user">作成する FTP ユーザー名。</param>
    /// <param name="pass">作成する FTP ユーザーのパスワード。</param>
    /// <returns>プロビジョニング処理の完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：HTTP 応答が失敗ステータスコードの場合は EnsureSuccessStatusCode により例外がスローされます。
    /// </remarks>
    private static async Task ProvisionBasicAsync(JinraiFtpdE2EFixture fx, string user, string pass)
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

    /// <summary>
    /// [ConnectAndLoginAsync] 指定した FTP ポートへ接続し、Explicit FTPS（AUTH TLS / PBSZ 0 / PROT P）でログインします。
    /// </summary>
    /// <param name="ftp">接続に使用するテスト用 FTP クライアント。</param>
    /// <param name="port">接続先 FTP ポート番号。</param>
    /// <param name="user">ログインユーザー名。</param>
    /// <param name="pass">ログインパスワード。</param>
    /// <returns>ログイン完了までの非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：各コマンドの応答コードが期待値と一致しない場合はテストアサーションにより失敗します。
    /// </remarks>
    private static async Task ConnectAndLoginAsync(FtpTestClient ftp, int port, string user, string pass)
    {
        (await ftp.ConnectAsync("127.0.0.1", port)).Should().StartWith("220");
        (await ftp.AuthTlsAsync("127.0.0.1")).Should().StartWith("234");
        (await ftp.CommandAsync("PBSZ 0")).Should().StartWith("200");
        (await ftp.CommandAsync("PROT P")).Should().StartWith("200");
        (await ftp.CommandAsync($"USER {user}")).Should().StartWith("331");
        (await ftp.CommandAsync($"PASS {pass}")).Should().StartWith("230");
    }

    /// <summary>
    /// [WaitForPortAsync] 指定されたホストおよびポートが TCP 接続を受け付ける状態になるまで待機します。
    /// </summary>
    /// <param name="host">接続先ホスト名または IP アドレス。</param>
    /// <param name="port">待機対象の TCP ポート番号。</param>
    /// <param name="timeout">待機タイムアウト時間。</param>
    /// <returns>接続可能になった時点で完了するタスク。</returns>
    /// <remarks>
    /// 注意点：タイムアウト時間内に接続できない場合は TimeoutException をスローします。
    /// </remarks>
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

