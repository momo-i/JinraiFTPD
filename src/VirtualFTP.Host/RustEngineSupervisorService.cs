using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Telemetry;
using VirtualFTP.Engine.Ipc;

namespace VirtualFTP.Host;

public sealed record EngineSupervisorOptions(
    string EngineId = "engine-01",
    string ExecutablePath = "virtualftp-engine",
    bool ExternalManualMode = false,
    int FtpPort = 21,
    int? ImplicitFtpsPort = null,
    TimeSpan? InitialBackoff = null,
    TimeSpan? MaxBackoff = null);

public sealed class RustEngineSupervisorService(
    HandleTable handleTable,
    ISessionManager sessionManager,
    IpcTransportOptions ipcOptions,
    ILogger<RustEngineSupervisorService> logger,
    EngineSupervisorOptions? options = null,
    EngineEventHub? eventHub = null,
    IDashboardTelemetryService? telemetry = null) : BackgroundService
{
    private readonly EngineSupervisorOptions _options = options ?? new EngineSupervisorOptions();
    private volatile bool _isShuttingDown;
    private Process? _currentProcess;

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _isShuttingDown = true;
        if (eventHub is not null)
        {
            await eventHub.PublishShutdownAsync(_options.EngineId, graceful: true, drainTimeoutSeconds: 1, CancellationToken.None);
        }

        Process? proc = Volatile.Read(ref _currentProcess);
        if (proc is not null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    waitCts.CancelAfter(TimeSpan.FromMilliseconds(500));
                    try
                    {
                        await proc.WaitForExitAsync(waitCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Grace period elapsed; terminate process tree
                    }
                }

                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    await proc.WaitForExitAsync(CancellationToken.None);
                }
            }
            catch
            {
                // Best-effort process termination during shutdown
            }
        }

        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_options.ExternalManualMode)
        {
            logger.LogInformation(
                "RustEngineSupervisorService running in ExternalManualMode for EngineId={EngineId}.",
                _options.EngineId);
            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown
            }

            return;
        }

        TimeSpan backoff = _options.InitialBackoff ?? TimeSpan.FromSeconds(1);
        TimeSpan maxBackoff = _options.MaxBackoff ?? TimeSpan.FromSeconds(60);

        while (!stoppingToken.IsCancellationRequested && !_isShuttingDown)
        {
            bool cleanExit = await RunSingleEngineProcessAsync(stoppingToken);
            if (stoppingToken.IsCancellationRequested || _isShuttingDown)
            {
                break;
            }

            await handleTable.InvalidateByEngineAsync(_options.EngineId, stoppingToken);
            sessionManager.RevokeEngineSessions(_options.EngineId);
            telemetry?.RecordEngineDisconnected(_options.EngineId);

            if (cleanExit)
            {
                backoff = _options.InitialBackoff ?? TimeSpan.FromSeconds(1);
            }

            logger.LogWarning(
                "Rust engine process exited. Restarting in {BackoffSeconds}s...",
                backoff.TotalSeconds);

            try
            {
                await Task.Delay(backoff, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, maxBackoff.Ticks));
        }
    }

    private async Task<bool> RunSingleEngineProcessAsync(CancellationToken stoppingToken)
    {
        string exePath = ResolveExecutablePath(_options.ExecutablePath);
        string ipcEndpoint = OperatingSystem.IsWindows()
            ? $@"\\.\pipe\VirtualFTP.Engine.{ipcOptions.InstanceId}"
            : ipcOptions.UnixSocketPath;

        (string certDerPath, string keyDerPath) = EnsureFtpsDerCertificates();

        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        startInfo.Environment["VIRTUALFTP_ENGINE_ID"] = _options.EngineId;
        startInfo.Environment["VIRTUALFTP_IPC_ENDPOINT"] = ipcEndpoint;
        startInfo.Environment["VIRTUALFTP_FTP_PORT"] = _options.FtpPort.ToString();
        if (_options.ImplicitFtpsPort.HasValue)
        {
            startInfo.Environment["VIRTUALFTP_IMPLICIT_FTPS_PORT"] = _options.ImplicitFtpsPort.Value.ToString();
        }

        startInfo.Environment["VIRTUALFTP_TLS_CERT_DER"] = certDerPath;
        startInfo.Environment["VIRTUALFTP_TLS_KEY_DER"] = keyDerPath;
        startInfo.Environment["RUST_LOG"] = "info";

        try
        {
            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            Volatile.Write(ref _currentProcess, process);
            process.OutputDataReceived += (_, e) =>
            {
                if (!_isShuttingDown && !stoppingToken.IsCancellationRequested && !string.IsNullOrEmpty(e.Data))
                {
                    logger.LogInformation("[RustEngine] {Line}", e.Data);
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (!_isShuttingDown && !stoppingToken.IsCancellationRequested && !string.IsNullOrEmpty(e.Data))
                {
                    logger.LogWarning("[RustEngine:ERR] {Line}", e.Data);
                }
            };

            logger.LogInformation(
                "Starting Rust engine '{ExecutablePath}' (EngineId={EngineId}, IPC={IpcEndpoint}, FtpPort={FtpPort}).",
                exePath,
                _options.EngineId,
                ipcEndpoint,
                _options.FtpPort);
            telemetry?.AppendLog("SYSTEM", $"Starting Rust engine '{_options.EngineId}' (FTP port {_options.FtpPort}).");

            if (!process.Start())
            {
                Volatile.Write(ref _currentProcess, null);
                logger.LogError("Failed to start Rust engine process '{ExecutablePath}'.", exePath);
                return false;
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await using CancellationTokenRegistration reg = stoppingToken.Register(() =>
            {
                _isShuttingDown = true;
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Best-effort termination on host shutdown
                }
            });

            await process.WaitForExitAsync(stoppingToken);
            Volatile.Write(ref _currentProcess, null);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error running Rust engine process '{ExecutablePath}'.", exePath);
            return false;
        }
    }

    private static (string CertPath, string KeyPath) EnsureFtpsDerCertificates()
    {
        string dataDir = Path.GetFullPath("data");
        if (!Directory.Exists(dataDir))
        {
            Directory.CreateDirectory(dataDir);
        }

        string certPath = Path.Combine(dataDir, "ftps-cert.der");
        string keyPath = Path.Combine(dataDir, "ftps-key.der");
        if (File.Exists(certPath) && File.Exists(keyPath))
        {
            return (certPath, keyPath);
        }

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=VirtualFTP Server", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        req.CertificateExtensions.Add(san.Build());

        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2));
        File.WriteAllBytes(certPath, cert.Export(X509ContentType.Cert));
        File.WriteAllBytes(keyPath, rsa.ExportPkcs8PrivateKey());
        return (certPath, keyPath);
    }

    private static string ResolveExecutablePath(string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath))
        {
            return configuredPath;
        }

        string exeName = OperatingSystem.IsWindows() && !configuredPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? configuredPath + ".exe"
            : configuredPath;

        string sideBySide = Path.Combine(AppContext.BaseDirectory, exeName);
        return File.Exists(sideBySide) ? sideBySide : configuredPath;
    }
}
