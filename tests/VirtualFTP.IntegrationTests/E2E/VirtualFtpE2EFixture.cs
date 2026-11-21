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
using VirtualFTP.Application.Auditing;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Quota;
using VirtualFTP.Application.Storage;
using VirtualFTP.Application.Vfs;
using VirtualFTP.Engine.Ipc;
using VirtualFTP.Host;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Management.Api;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Vfs;

namespace VirtualFTP.IntegrationTests.E2E;

public sealed class VirtualFtpE2EFixture : IAsyncDisposable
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
        ? $@"\\.\pipe\VirtualFTP.Engine.{InstanceId}"
        : Path.Combine(TestRoot, "ipc.sock");

    public HttpClient ManagementClient { get; private set; } = null!;
    public WebApplication HostApp { get; private set; } = null!;
    public Process? EngineProcess { get; private set; }

    public VirtualFtpE2EFixture()
    {
        MountRoot = Path.Combine(TestRoot, "mount");
        OutsideRoot = Path.Combine(TestRoot, "outside");
        DbPath = Path.Combine(TestRoot, "virtualftp.db");
        CertDerPath = Path.Combine(TestRoot, "server.cer");
        KeyDerPath = Path.Combine(TestRoot, "server.key.der");

        FtpPort = AllocateFreeTcpPort();
        ImplicitFtpsPort = AllocateFreeTcpPort();
        ManagementPort = AllocateFreeTcpPort();
        PasvStart = Interlocked.Add(ref _pasvBaseSeed, 30);
        PasvEnd = PasvStart + 25;
    }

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
                serverOptions.ListenNamedPipe($"VirtualFTP.Engine.{InstanceId}", o => o.Protocols = HttpProtocols.Http2);
            }
            else
            {
                serverOptions.ListenUnixSocket(IpcEndpoint, o => o.Protocols = HttpProtocols.Http2);
            }

            serverOptions.Listen(IPAddress.Loopback, ManagementPort, o => o.Protocols = HttpProtocols.Http1);
        });

        builder.Services.AddGrpc();
        builder.Services.AddVirtualFtpPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, $"Data Source={DbPath}"));
        builder.Services.AddVirtualFtpManagementApi();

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
            var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteWalModeAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        HostApp.UseVirtualFtpManagementApi();
        HostApp.MapGrpcService<EngineIpcService>();
        await HostApp.StartAsync();

        ManagementClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{ManagementPort}") };

        StartEngineProcess(allowPlaintextFtp, requireProtP);
        await WaitForTcpPortAsync("127.0.0.1", FtpPort, TimeSpan.FromSeconds(15));
    }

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
        psi.Environment["VIRTUALFTP_ENGINE_ID"] = EngineId;
        psi.Environment["VIRTUALFTP_IPC_ENDPOINT"] = IpcEndpoint;
        psi.Environment["VIRTUALFTP_FTP_PORT"] = FtpPort.ToString();
        psi.Environment["VIRTUALFTP_IMPLICIT_FTPS_PORT"] = ImplicitFtpsPort.ToString();
        psi.Environment["VIRTUALFTP_PASV_START"] = PasvStart.ToString();
        psi.Environment["VIRTUALFTP_PASV_END"] = PasvEnd.ToString();
        psi.Environment["VIRTUALFTP_ALLOW_PLAINTEXT"] = allowPlaintextFtp ? "1" : "0";
        psi.Environment["VIRTUALFTP_REQUIRE_PROT_P"] = requireProtP ? "1" : "0";
        psi.Environment["VIRTUALFTP_TLS_CERT_DER"] = CertDerPath;
        psi.Environment["VIRTUALFTP_TLS_KEY_DER"] = KeyDerPath;
        psi.Environment["RUST_LOG"] = "warn";

        EngineProcess = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start virtualftp-engine process.");
        EngineProcess.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.Error.WriteLine("[ENGINE] " + e.Data); };
        EngineProcess.OutputDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine("[ENGINE] " + e.Data); };
        EngineProcess.BeginOutputReadLine();
        EngineProcess.BeginErrorReadLine();
    }

    public async Task StopHostAsync()
    {
        await HostApp.StopAsync();
        await HostApp.DisposeAsync();
    }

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

    public static string ResolveEngineBinaryPath()
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8; i++)
        {
            string releaseCandidate = Path.Combine(dir, "rust", "virtualftp-engine", "target", "release", OperatingSystem.IsWindows() ? "virtualftp-engine.exe" : "virtualftp-engine");
            if (File.Exists(releaseCandidate))
            {
                return releaseCandidate;
            }

            string debugCandidate = Path.Combine(dir, "rust", "virtualftp-engine", "target", "debug", OperatingSystem.IsWindows() ? "virtualftp-engine.exe" : "virtualftp-engine");
            if (File.Exists(debugCandidate))
            {
                return debugCandidate;
            }

            dir = Directory.GetParent(dir)?.FullName ?? dir;
        }

        throw new FileNotFoundException("Could not locate compiled virtualftp-engine binary.");
    }

    private static int AllocateFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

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

