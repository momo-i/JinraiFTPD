// ============================================================================
// ファイル名 : JinraiFtpdE2EFixture.cs
// 機能概要   : C# Host と Rust Engine 実プロセスを起動・管理する E2E テスト用フィクスチャ
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-15
// ============================================================================

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Storage;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Vfs;

namespace JinraiFTPD.IntegrationTests.E2E;

/// <summary>
/// C# Host（管理 API / gRPC IPC）および Rust jinraiftpd-engine プロセスのライフサイクルを管理する E2E テストフィクスチャです。
/// </summary>
public sealed class JinraiFtpdE2EFixture : IAsyncDisposable
{
    private static int _pasvBaseSeed = 51_000;

    public string TestRoot { get; } = Path.Combine(Path.GetTempPath(), $"vftp_e2e_{Guid.NewGuid():N}");
    public string MountRoot { get; }
    public string OutsideRoot { get; }
    public string DbPath { get; }
    public string CertDerPath { get; }
    public string KeyDerPath { get; }
    public string InstanceId { get; } = $"e2e-{Guid.NewGuid():N}";
    public string EngineId { get; } = $"engine-e2e-{Guid.NewGuid():N}";

    public int FtpPort { get; }
    public int ImplicitFtpsPort { get; }
    public int ManagementPort { get; }
    public int PasvStart { get; }
    public int PasvEnd { get; }

    public string IpcEndpoint => OperatingSystem.IsWindows()
        ? $@"\\.\pipe\JinraiFTPD.Engine.{InstanceId}"
        : Path.Combine(TestRoot, "ipc.sock");

    public HttpClient ManagementClient { get; private set; } = null!;
    public WebApplication HostApp { get; private set; } = null!;
    public Process? EngineProcess { get; private set; }

    /// <summary>
    /// [JinraiFtpdE2EFixture] 一意の一時ディレクトリパスと空き TCP ポート群を割り当ててフィクスチャを初期化します。
    /// </summary>
    /// <remarks>
    /// 注意点：PASV ポート範囲は静的シード _pasvBaseSeed を Interlocked.Add で加算して割り当てます。
    /// </remarks>
    public JinraiFtpdE2EFixture()
    {
        MountRoot = Path.Combine(TestRoot, "mount");
        OutsideRoot = Path.Combine(TestRoot, "outside");
        DbPath = Path.Combine(TestRoot, "jinraiftpd.db");
        CertDerPath = Path.Combine(TestRoot, "server.cer");
        KeyDerPath = Path.Combine(TestRoot, "server.key.der");

        FtpPort = AllocateFreeTcpPort();
        ImplicitFtpsPort = AllocateFreeTcpPort();
        ManagementPort = AllocateFreeTcpPort();
        PasvStart = Interlocked.Add(ref _pasvBaseSeed, 30);
        PasvEnd = PasvStart + 25;
    }

    /// <summary>
    /// [StartAsync] 一時ディレクトリ・証明書・SQLite DB・Host アプリおよび Engine プロセスを順次起動します。
    /// </summary>
    /// <param name="allowPlaintextFtp">平文 FTP ログインを許可する場合は true。</param>
    /// <param name="requireProtP">データチャネルでの PROT P を必須とする場合は true。</param>
    /// <returns>起動および FTP ポート待受確認の完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：Engine バイナリが見つからない場合やポート待受が 15 秒以内に完了しない場合は例外をスローします。
    /// </remarks>
    public async Task StartAsync(bool allowPlaintextFtp = false, bool requireProtP = true)
    {
        Directory.CreateDirectory(MountRoot);
        Directory.CreateDirectory(OutsideRoot);
        await File.WriteAllTextAsync(Path.Combine(OutsideRoot, "secret.txt"), "OUTSIDE-SECRET");

        GenerateSelfSignedCertDer(CertDerPath, KeyDerPath);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        var ipcOptions = new IpcTransportOptions(InstanceId, IpcEndpoint);

        builder.WebHost.ConfigureKestrel(serverOptions =>
        {
            serverOptions.Limits.Http2.InitialStreamWindowSize = IpcTransportConfigurator.Http2InitialStreamWindowSizeBytes;
            serverOptions.Limits.Http2.InitialConnectionWindowSize = IpcTransportConfigurator.Http2InitialConnectionWindowSizeBytes;

            if (OperatingSystem.IsWindows())
            {
                serverOptions.ListenNamedPipe($"JinraiFTPD.Engine.{InstanceId}", o => o.Protocols = HttpProtocols.Http2);
            }
            else
            {
                serverOptions.ListenUnixSocket(IpcEndpoint, o => o.Protocols = HttpProtocols.Http2);
            }

            serverOptions.Listen(IPAddress.Loopback, ManagementPort, o => o.Protocols = HttpProtocols.Http1);
        });

        builder.Services.AddGrpc();
        builder.Services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, $"Data Source={DbPath}"));
        builder.Services.AddJinraiFtpdManagementApi();

        builder.Services.AddSingleton(ipcOptions);
        builder.Services.AddSingleton<VfsPathNormalizer>();
        builder.Services.AddSingleton<AclEvaluator>();
        builder.Services.AddSingleton<VfsService>();
        builder.Services.AddSingleton<QuotaCalculator>();
        builder.Services.AddSingleton<HandleTable>();
        builder.Services.AddSingleton<IActiveHandleRegistry>(sp => sp.GetRequiredService<HandleTable>());
        builder.Services.AddSingleton<EngineEventHub>();
        builder.Services.AddSingleton<IUserAuthenticator, DbUserAuthenticator>();
        builder.Services.AddSingleton<ISessionManager, InMemorySessionManager>();
        builder.Services.AddSingleton<IVfsContextProvider, DbVfsContextProvider>();
        builder.Services.AddScoped<IAuditLogService, AuditLogService>();

        HostApp = builder.Build();
        using (IServiceScope scope = HostApp.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteWalModeAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        HostApp.UseJinraiFtpdManagementApi();
        HostApp.MapGrpcService<EngineIpcService>();
        await HostApp.StartAsync();

        ManagementClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{ManagementPort}") };

        StartEngineProcess(allowPlaintextFtp, requireProtP);
        await WaitForTcpPortAsync("127.0.0.1", FtpPort, TimeSpan.FromSeconds(15));
    }

    /// <summary>
    /// [StartEngineProcess] 環境変数を設定して Rust の jinraiftpd-engine 子プロセスを起動します。
    /// </summary>
    /// <param name="allowPlaintextFtp">平文 FTP ログインを許可する場合は true。</param>
    /// <param name="requireProtP">データチャネルでの PROT P を必須とする場合は true。</param>
    /// <remarks>
    /// 注意点：プロセス起動に失敗した場合は InvalidOperationException をスローします。標準出力および標準エラーを非同期購読します。
    /// </remarks>
    public void StartEngineProcess(bool allowPlaintextFtp = false, bool requireProtP = true)
    {
        string exePath = ResolveEngineBinaryPath();
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.Environment["JINRAIFTPD_ENGINE_ID"] = EngineId;
        psi.Environment["JINRAIFTPD_IPC_ENDPOINT"] = IpcEndpoint;
        psi.Environment["JINRAIFTPD_FTP_PORT"] = FtpPort.ToString();
        psi.Environment["JINRAIFTPD_IMPLICIT_FTPS_PORT"] = ImplicitFtpsPort.ToString();
        psi.Environment["JINRAIFTPD_PASV_START"] = PasvStart.ToString();
        psi.Environment["JINRAIFTPD_PASV_END"] = PasvEnd.ToString();
        psi.Environment["JINRAIFTPD_ALLOW_PLAINTEXT"] = allowPlaintextFtp ? "1" : "0";
        psi.Environment["JINRAIFTPD_REQUIRE_PROT_P"] = requireProtP ? "1" : "0";
        psi.Environment["JINRAIFTPD_TLS_CERT_DER"] = CertDerPath;
        psi.Environment["JINRAIFTPD_TLS_KEY_DER"] = KeyDerPath;
        psi.Environment["RUST_LOG"] = "warn";

        EngineProcess = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start jinraiftpd-engine process.");
        EngineProcess.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.Error.WriteLine("[ENGINE] " + e.Data); };
        EngineProcess.OutputDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine("[ENGINE] " + e.Data); };
        EngineProcess.BeginOutputReadLine();
        EngineProcess.BeginErrorReadLine();
    }

    /// <summary>
    /// [StopHostAsync] C# Host の WebApplication のみを停止および破棄します。
    /// </summary>
    /// <returns>停止および破棄の完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：Engine プロセスは稼働したまま残るため、Host 停止時の縮退動作テストに使用します。
    /// </remarks>
    public async Task StopHostAsync()
    {
        await HostApp.StopAsync();
        await HostApp.DisposeAsync();
    }

    /// <summary>
    /// [DisposeAsync] Engine プロセスの終了、HttpClient と Host の破棄、および一時ディレクトリの削除を行います。
    /// </summary>
    /// <returns>リソース解放処理の完了を表す ValueTask。</returns>
    /// <remarks>
    /// 注意点：プロセス終了や一時ファイル削除時の例外はテスト後処理として握りつぶされます。
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (EngineProcess is { HasExited: false })
            {
                EngineProcess.Kill(entireProcessTree: true);
                await EngineProcess.WaitForExitAsync();
            }

            EngineProcess?.Dispose();
        }
        catch
        {
            // Best-effort process cleanup
        }

        ManagementClient?.Dispose();
        try
        {
            await HostApp.StopAsync();
            await HostApp.DisposeAsync();
        }
        catch
        {
            // Best-effort host shutdown
        }

        try
        {
            if (Directory.Exists(TestRoot))
            {
                Directory.Delete(TestRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup
        }
    }

    /// <summary>
    /// [ResolveEngineBinaryPath] 実行ディレクトリから上位階層を探索してビルド済みの jinraiftpd-engine バイナリパスを解決します。
    /// </summary>
    /// <returns>検出された Engine 実行ファイルの絶対パス。</returns>
    /// <remarks>
    /// 注意点：release を優先し、存在しない場合は debug を探索します。8 階層探索しても見つからない場合は FileNotFoundException をスローします。
    /// </remarks>
    public static string ResolveEngineBinaryPath()
    {
        string binaryName = OperatingSystem.IsWindows() ? "jinraiftpd-engine.exe" : "jinraiftpd-engine";
        string[] candidateSubPaths = OperatingSystem.IsWindows()
            ?
            [
                Path.Combine("rust", "jinraiftpd-engine", "target", "release", binaryName),
                Path.Combine("rust", "jinraiftpd-engine", "target", "x86_64-pc-windows-msvc", "release", binaryName),
                Path.Combine("rust", "jinraiftpd-engine", "target", "debug", binaryName),
                Path.Combine("rust", "jinraiftpd-engine", "target", "x86_64-pc-windows-msvc", "debug", binaryName),
            ]
            :
            [
                Path.Combine("rust", "jinraiftpd-engine", "target", "release", binaryName),
                Path.Combine("rust", "jinraiftpd-engine", "target", "x86_64-unknown-linux-gnu", "release", binaryName),
                Path.Combine("rust", "jinraiftpd-engine", "target", "x86_64-unknown-linux-musl", "release", binaryName),
                Path.Combine("rust", "jinraiftpd-engine", "target", "debug", binaryName),
                Path.Combine("rust", "jinraiftpd-engine", "target", "x86_64-unknown-linux-gnu", "debug", binaryName),
            ];

        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            foreach (string subPath in candidateSubPaths)
            {
                string candidate = Path.Combine(dir, subPath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            dir = Directory.GetParent(dir)?.FullName ?? dir;
        }

        throw new FileNotFoundException("Could not locate compiled jinraiftpd-engine binary.");
    }

    /// <summary>
    /// [AllocateFreeTcpPort] ループバックアドレス上で一時的にリッスンすることで未使用の TCP ポート番号を取得します。
    /// </summary>
    /// <returns>割り当てられた空き TCP ポート番号。</returns>
    /// <remarks>
    /// 注意点：取得直後にリスナーを閉じるため、ごく稀に他プロセスとポート競合する可能性があります。
    /// </remarks>
    private static int AllocateFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>
    /// [WaitForTcpPortAsync] 指定されたホストと TCP ポートが接続可能になるまでポーリング待機します。
    /// </summary>
    /// <param name="host">接続先のホスト名または IP アドレス。</param>
    /// <param name="port">確認対象の TCP ポート番号。</param>
    /// <param name="timeout">待機タイムアウト時間。</param>
    /// <returns>接続成功時に完了するタスク。</returns>
    /// <remarks>
    /// 注意点：タイムアウト経過後も接続できない場合は TimeoutException をスローします。
    /// </remarks>
    private static async Task WaitForTcpPortAsync(string host, int port, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var tcp = new TcpClient();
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

    /// <summary>
    /// [GenerateSelfSignedCertDer] localhost 向けの自己署名 X.509 証明書と PKCS#8 秘密鍵を DER 形式で出力します。
    /// </summary>
    /// <param name="certPath">証明書ファイル（.cer）の出力先パス。</param>
    /// <param name="keyPath">秘密鍵ファイル（.der）の出力先パス。</param>
    /// <remarks>
    /// 注意点：RSA 2048 bit 鍵ペアを生成し、SAN に 127.0.0.1 と localhost を含めます。ファイルが既に存在する場合は上書きされます。
    /// </remarks>
    private static void GenerateSelfSignedCertDer(string certPath, string keyPath)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        sanBuilder.AddDnsName("localhost");
        req.CertificateExtensions.Add(sanBuilder.Build());

        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        File.WriteAllBytes(certPath, cert.Export(X509ContentType.Cert));
        File.WriteAllBytes(keyPath, rsa.ExportPkcs8PrivateKey());
    }
}

