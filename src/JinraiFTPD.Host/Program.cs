// ============================================================================
// ファイル名 : Program.cs
// 機能概要   : JinraiFTPD.Host のエントリーポイント。CLI 引数解析・DI 構成・DB 初期化・gRPC/管理 API 起動を行う。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================

using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting.Systemd;
using Microsoft.Extensions.Hosting.WindowsServices;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Storage;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Auth;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core.Configuration;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Engine.Ipc.Hooks;
using JinraiFTPD.Host;
using JinraiFTPD.Host.Auth;
using JinraiFTPD.Module.Auth.Ldap;
using JinraiFTPD.Module.Notifications;
using JinraiFTPD.Module.Observability.LogForwarder;
using JinraiFTPD.Module.Observability.Metrics;
using JinraiFTPD.Module.Security.ClamAv;
using JinraiFTPD.Module.Storage.S3;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.BackgroundServices;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Logging;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Vfs;

bool isWindowsServiceHost = WindowsServiceHelpers.IsWindowsService();
bool isSystemdServiceHost = HostCli.IsSystemdInvocation(SystemdHelpers.IsSystemdService());
bool isOsServiceHost = HostCli.IsOsServiceHost(isWindowsServiceHost, isSystemdServiceHost);
bool isBackgroundChild = HostBackgroundLauncher.IsBackgroundChildProcess();
bool restrictConsoleOutput = isOsServiceHost || isBackgroundChild;
if (isBackgroundChild)
{
    try { Console.SetIn(TextReader.Null); } catch { }
    try { Console.SetOut(TextWriter.Null); } catch { }
}
HostCliParseResult cli = HostCli.Parse(args, isOsServiceHost: isOsServiceHost);
string hostingMode = isWindowsServiceHost
    ? "WindowsService"
    : (isSystemdServiceHost ? "Systemd" : "Console");
string effectiveContentRoot = HostCli.ResolveEffectiveContentRoot(
    cli.ContentRoot,
    isOsServiceHost);

string bootstrapEnvironmentName = HostCli.ResolveHostEnvironmentName();
bool isDevelopmentEnv = string.Equals(bootstrapEnvironmentName, Environments.Development, StringComparison.OrdinalIgnoreCase);

var bootstrapConfig = new ConfigurationBuilder()
    .SetBasePath(effectiveContentRoot)
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile($"appsettings.{bootstrapEnvironmentName}.json", optional: true)
    .AddEnvironmentVariables()
    .Build();

(string effectiveDataDir, string effectiveLogDir, _) = HostCli.ResolveRuntimeDirectories(
    cli.DataDir,
    cli.LogDir,
    isWindowsServiceHost,
    effectiveContentRoot,
    AppContext.BaseDirectory,
    isSystemdService: isSystemdServiceHost);
if (isDevelopmentEnv && !isWindowsServiceHost && !isSystemdServiceHost)
{
    (effectiveDataDir, effectiveLogDir) = HostCli.ResolveDevelopmentRuntimeDirectories(
        isDevelopment: true,
        cli.DataDir,
        cli.LogDir,
        effectiveDataDir,
        effectiveLogDir,
        effectiveContentRoot,
        AppContext.BaseDirectory);
}
string serverConfigPath = HostCli.ResolveServerConfigPath(
    cli.DataDir,
    effectiveDataDir,
    isWindowsServiceHost,
    isSystemdServiceHost,
    AppContext.BaseDirectory);
var rawEngineOptions = bootstrapConfig.GetSection("Engine").Get<EngineSupervisorOptions>() ?? new EngineSupervisorOptions();
var dbProvider = Enum.TryParse<DatabaseProvider>(
    bootstrapConfig["Database:Provider"],
    ignoreCase: true,
    out DatabaseProvider parsedProvider)
    ? parsedProvider
    : DatabaseProvider.Sqlite;
string rawConnectionString = bootstrapConfig["Database:ConnectionString"] ?? "Data Source=data/jinraiftpd.db";
string connectionString = (!string.IsNullOrWhiteSpace(cli.DataDir) || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(HostCli.DataDirEnvVarName)))
    ? HostCli.ApplyDataDirToSqliteConnectionString(dbProvider, rawConnectionString, effectiveDataDir)
    : ResolveRelativeSqliteConnectionString(dbProvider, rawConnectionString, effectiveDataDir, effectiveContentRoot);

if (cli.Mode != HostCliMode.RunServer)
{
    try
    {
        int exitCode = await HostCli.ExecuteAsync(
            cli,
            dbProvider,
            connectionString,
            rawEngineOptions.ExecutablePath,
            serverConfigPath: serverConfigPath,
            dataDirectory: effectiveDataDir);
        Environment.ExitCode = exitCode;
    }
    finally
    {
        HostCli.TryRestoreLinuxTerminalModes();
    }
    return;
}

LinuxRootStartupCheckResult rootCheck = HostCli.CheckLinuxRootStartup(
    cli.Mode,
    OperatingSystem.IsLinux(),
    HostCli.TryGetLinuxEffectiveUid(),
    cli.AllowRoot,
    Environment.GetEnvironmentVariable(HostCli.AllowRootEnvVarName));
if (rootCheck.IsBlocked)
{
    if (!string.IsNullOrWhiteSpace(rootCheck.Message))
    {
        await Console.Error.WriteLineAsync(rootCheck.Message);
    }
    HostCli.TryRestoreLinuxTerminalModes();
    Environment.ExitCode = 1;
    return;
}

if (rootCheck.IsAllowedWithWarning && !string.IsNullOrWhiteSpace(rootCheck.Message))
{
    await Console.Error.WriteLineAsync(rootCheck.Message);
}

if (cli.RunInBackground && !isOsServiceHost)
{
    int launchExit = await HostBackgroundLauncher.StartDetachedAsync(
        cli,
        effectiveDataDir,
        effectiveLogDir);
    HostCli.TryRestoreLinuxTerminalModes();
    Environment.ExitCode = launchExit;
    return;
}

bool hasExplicitLogDirOverride = !string.IsNullOrWhiteSpace(cli.LogDir)
    || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(HostCli.LogDirEnvVarName));

// サイクルごとに構成ファイル (appsettings.json / server-config.json / modules.json) を再読込して内側 WebApplication を構築・起動する
async Task<ServerRestartCycle> BuildAndStartCycleAsync(int cycleNumber, CancellationToken cycleOuterStopToken)
{
    var cycleBootstrapConfig = new ConfigurationBuilder()
        .SetBasePath(effectiveContentRoot)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile($"appsettings.{bootstrapEnvironmentName}.json", optional: true)
        .AddEnvironmentVariables()
        .Build();

    var cycleRawIpcOptions = cycleBootstrapConfig.GetSection("Ipc").Get<IpcTransportOptions>() ?? new IpcTransportOptions();
    string cycleResolvedInstanceId = string.IsNullOrWhiteSpace(cycleRawIpcOptions.InstanceId) || cycleRawIpcOptions.InstanceId == "default"
        ? $"inst-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..8]}"
        : cycleRawIpcOptions.InstanceId;
    var cycleIpcOptions = cycleRawIpcOptions with { InstanceId = cycleResolvedInstanceId };

    var cycleRawEngineOptions = cycleBootstrapConfig.GetSection("Engine").Get<EngineSupervisorOptions>() ?? new EngineSupervisorOptions();
    var cycleRawMgmtOptions = cycleBootstrapConfig.GetSection("ManagementApi").Get<ManagementHttpsOptions>() ?? new ManagementHttpsOptions();
    string cycleResolvedMgmtCertPath = !string.IsNullOrWhiteSpace(cli.DataDir)
        ? Path.Combine(effectiveDataDir, "management-https.pfx")
        : ResolveCertificatePath(cycleRawMgmtOptions.CertificatePath, effectiveDataDir, effectiveContentRoot);

    string cycleLoadServerConfigPath = HostCli.ResolveServerConfigPathForLoad(
        cli.DataDir,
        effectiveDataDir,
        isWindowsServiceHost,
        isSystemdServiceHost,
        AppContext.BaseDirectory);
    ServerPortConfig? filePortConfig = ServerPortConfigStore.TryLoad(cycleLoadServerConfigPath, out ServerPortConfig? loadedFilePorts)
        ? loadedFilePorts
        : null;
    var appSettingsDefaults = new ServerPortConfig(
        FtpPort: cycleRawEngineOptions.FtpPort is >= 1 and <= 65_535 ? cycleRawEngineOptions.FtpPort : 21,
        ImplicitFtpsPort: cycleRawEngineOptions.ImplicitFtpsPort is >= 1 and <= 65_535 ? cycleRawEngineOptions.ImplicitFtpsPort.Value : 990,
        ManagementPort: cycleRawMgmtOptions.HttpsPort is >= 1 and <= 65_535 ? cycleRawMgmtOptions.HttpsPort : 8443,
        PasvMinPort: cycleRawEngineOptions.PasvMinPort is >= 1 and <= 65_535 ? cycleRawEngineOptions.PasvMinPort : 50000,
        PasvMaxPort: cycleRawEngineOptions.PasvMaxPort is >= 1 and <= 65_535 ? cycleRawEngineOptions.PasvMaxPort : 50100);
    ServerPortResolutionResult resolvedPorts = ServerPortConfigStore.ResolveWithPriority(
        cliFtpPort: cli.FtpPort,
        cliImplicitFtpsPort: cli.ImplicitFtpsPort,
        cliManagementPort: cli.ManagementPort,
        cliPasvMinPort: cli.PasvMinPort,
        cliPasvMaxPort: cli.PasvMaxPort,
        fileConfig: filePortConfig,
        appSettingsDefaults: appSettingsDefaults,
        serverConfigFilePath: cycleLoadServerConfigPath);

    var engineOptions = cycleRawEngineOptions with
    {
        DataDirectory = effectiveDataDir,
        FtpPort = resolvedPorts.Config.FtpPort,
        ImplicitFtpsPort = resolvedPorts.Config.ImplicitFtpsPort,
        PasvMinPort = resolvedPorts.Config.PasvMinPort,
        PasvMaxPort = resolvedPorts.Config.PasvMaxPort,
    };
    var baseMgmtOptions = cycleRawMgmtOptions with
    {
        CertificatePath = cycleResolvedMgmtCertPath,
        HttpsPort = resolvedPorts.Config.ManagementPort,
    };

    ManagementAccessSeedApplyResult? seedResult = await TryApplyStartupManagementAccessSeedAsync(
        effectiveDataDir,
        dbProvider,
        connectionString,
        resolvedPorts.Config,
        restrictConsoleOutput,
        cycleOuterStopToken);

    (IReadOnlyList<string> configuredBindAddresses, int configuredMgmtPort) =
        await ReadStartupManagementBindSettingsAsync(dbProvider, connectionString, resolvedPorts.Config.ManagementPort);
    if (seedResult?.Status == ManagementAccessSeedApplyStatus.Applied
        && seedResult.AppliedBindAddresses is { Count: > 0 } seededBindAddresses)
    {
        configuredBindAddresses = seededBindAddresses;
    }

    if (resolvedPorts.HasExplicitManagementPortOverride)
    {
        configuredMgmtPort = resolvedPorts.Config.ManagementPort;
    }

    ManagementBindResolution bindResolution = IpcTransportConfigurator.ResolveManagementEndpointsWithFallback(
        configuredBindAddresses,
        configuredMgmtPort);

    WebApplication app = await BuildAndInitializeHostAsync(
        cycleIpcOptions,
        engineOptions,
        baseMgmtOptions,
        dbProvider,
        connectionString,
        effectiveDataDir,
        effectiveLogDir,
        hasExplicitLogDirOverride,
        effectiveContentRoot,
        hostingMode,
        bootstrapEnvironmentName,
        restrictConsoleOutput,
        bindResolution,
        resolvedPorts);

    try
    {
        await app.StartAsync(cycleOuterStopToken);
    }
    catch (Exception ex) when (!bindResolution.UsedFallback && IsBindFailureException(ex))
    {
        await app.DisposeAsync();
        bindResolution = new ManagementBindResolution(
            [IpcTransportConfigurator.FallbackManagementEndpoint],
            true,
            ex.Message);
        app = await BuildAndInitializeHostAsync(
            cycleIpcOptions,
            engineOptions,
            baseMgmtOptions,
            dbProvider,
            connectionString,
            effectiveDataDir,
            effectiveLogDir,
            hasExplicitLogDirOverride,
            effectiveContentRoot,
            hostingMode,
            bootstrapEnvironmentName,
            restrictConsoleOutput,
            bindResolution,
            resolvedPorts);
        try
        {
            await app.StartAsync(cycleOuterStopToken);
        }
        catch (Exception fallbackEx) when (IsBindFailureException(fallbackEx))
        {
            string guidance = HostCli.FormatConsolePortConflictGuidance(
                resolvedPorts.LoadedFromServerConfigFile,
                fallbackEx.Message,
                OperatingSystem.IsWindows());
            app.Logger.LogCritical(fallbackEx, "{Guidance}", guidance);
            await Console.Error.WriteLineAsync(guidance);
            await app.DisposeAsync();
            throw;
        }
        catch
        {
            try
            {
                await app.DisposeAsync();
            }
            catch
            {
                // Best-effort cleanup on startup failure
            }
            throw;
        }
    }
    catch (Exception ex) when (IsBindFailureException(ex))
    {
        string guidance = HostCli.FormatConsolePortConflictGuidance(
            resolvedPorts.LoadedFromServerConfigFile,
            ex.Message,
            OperatingSystem.IsWindows());
        app.Logger.LogCritical(ex, "{Guidance}", guidance);
        await Console.Error.WriteLineAsync(guidance);
        await app.DisposeAsync();
        throw;
    }
    catch
    {
        try
        {
            await app.DisposeAsync();
        }
        catch
        {
            // Best-effort cleanup on startup failure
        }
        throw;
    }

    IpcTransportConfigurator.ApplyLinuxSocketPermissions(cycleIpcOptions);
    string listenedUrls = string.Join(", ", bindResolution.Endpoints.Select(ep =>
        ep.AddressFamily == AddressFamily.InterNetworkV6
            ? $"https://[{ep.Address}]:{ep.Port}"
            : $"https://{ep.Address}:{ep.Port}"));
    var lifecycle = app.Services.GetRequiredService<IServerLifecycleCoordinator>();
    app.Logger.LogInformation(
        "JinraiFTPD Management Web UI & API listening on {Urls} (Cycle={Cycle}, BootId={BootId})",
        listenedUrls,
        cycleNumber,
        lifecycle.BootId);
    return new ServerRestartCycle(app, lifecycle);
}

if (isWindowsServiceHost || isSystemdServiceHost)
{
    HostApplicationBuilder outerBuilder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = Array.Empty<string>(),
        ContentRootPath = effectiveContentRoot,
    });
    outerBuilder.Logging.ConfigureWindowsEventLog(isWindowsServiceHost);
    outerBuilder.Logging.ConfigureHostConsoleLogging(restrictToWarningsAndErrors: true);
    if (isWindowsServiceHost)
    {
        outerBuilder.Services.AddWindowsService(o => o.ServiceName = OsServiceManager.WindowsServiceName);
    }
    else
    {
        outerBuilder.Services.AddSystemd();
    }

    outerBuilder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o =>
    {
        o.ShutdownTimeout = TimeSpan.FromSeconds(630);
    });
    outerBuilder.Services.AddSingleton<OuterServiceHostSupervisor>(sp => new OuterServiceHostSupervisor(
        BuildAndStartCycleAsync,
        sp.GetRequiredService<IHostApplicationLifetime>(),
        sp.GetRequiredService<ILogger<OuterServiceHostSupervisor>>()));
    outerBuilder.Services.AddHostedService(sp => sp.GetRequiredService<OuterServiceHostSupervisor>());

    using IHost outerHost = outerBuilder.Build();
    OuterServiceHostSupervisor supervisor = outerHost.Services.GetRequiredService<OuterServiceHostSupervisor>();
    try
    {
        await outerHost.RunAsync();
        Environment.ExitCode = supervisor.ExitCode;
    }
    catch (Exception ex)
    {
        await Console.Error.WriteLineAsync($"[Host][FATAL] サービスホストの実行中に致命的エラーが発生しました: {ex.Message}");
        Environment.ExitCode = supervisor.ExitCode != 0 ? supervisor.ExitCode : 1;
    }
    return;
}

using var consoleStopCts = new CancellationTokenSource();
ConsoleCancelEventHandler cancelHandler = (_, e) =>
{
    e.Cancel = true;
    HostCli.TryRestoreLinuxTerminalModes();
    try
    {
        consoleStopCts.Cancel();
    }
    catch (ObjectDisposedException)
    {
        // Already exiting
    }
};
EventHandler processExitHandler = (_, _) =>
{
    HostCli.TryRestoreLinuxTerminalModes();
    try
    {
        consoleStopCts.Cancel();
    }
    catch (ObjectDisposedException)
    {
        // Already exiting
    }
};
Console.CancelKeyPress += cancelHandler;
AppDomain.CurrentDomain.ProcessExit += processExitHandler;
try
{
    int exitCode = await ServerRestartHostRunner.RunLoopAsync(
        BuildAndStartCycleAsync,
        ServerRestartHostRunner.DefaultRestartDelay,
        maxConsecutiveStartupFailures: 2,
        logInfo: restrictConsoleOutput ? null : msg => Console.WriteLine($"[Host] {msg}"),
        logError: (ex, msg) => Console.Error.WriteLine($"[Host][ERROR] {msg} {ex}"),
        outerStopToken: consoleStopCts.Token);
    Environment.ExitCode = exitCode;
}
finally
{
    Console.CancelKeyPress -= cancelHandler;
    AppDomain.CurrentDomain.ProcessExit -= processExitHandler;
    HostCli.TryRestoreLinuxTerminalModes();
}

/// <summary>
/// [TryApplyStartupManagementAccessSeedAsync] Kestrel 待受アドレス解決および管理アクセス制御初期化の前に、
/// データディレクトリ内のワンタイムシードファイル（<c>management-access.seed.json</c>）を DB へ反映します。
/// </summary>
static async Task<ManagementAccessSeedApplyResult?> TryApplyStartupManagementAccessSeedAsync(
    string dataDir,
    DatabaseProvider provider,
    string connectionString,
    ServerPortConfig fallbackPorts,
    bool suppressStdout,
    CancellationToken ct)
{
    string seedPath = ManagementAccessSeedService.GetSeedFilePath(dataDir);
    if (!File.Exists(seedPath))
    {
        return null;
    }

    if (provider == DatabaseProvider.Sqlite)
    {
        try
        {
            var csb = new SqliteConnectionStringBuilder(connectionString);
            if (!string.IsNullOrWhiteSpace(csb.DataSource)
                && !string.Equals(csb.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase))
            {
                string? parent = Path.GetDirectoryName(Path.GetFullPath(csb.DataSource));
                if (!string.IsNullOrWhiteSpace(parent) && !Directory.Exists(parent))
                {
                    Directory.CreateDirectory(parent);
                }
            }
        }
        catch
        {
            // Ignore path creation error here; DB initialization below will report details
        }
    }

    try
    {
        var services = new ServiceCollection();
        services.AddJinraiFtpdPersistence(new DatabaseOptions(provider, connectionString));
        services.AddScoped<IAuditLogService, AuditLogService>();
        await using ServiceProvider sp = services.BuildServiceProvider();
        using IServiceScope scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var auditSvc = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

        await db.Database.EnsureCreatedAsync(ct);
        await db.EnsureSqliteWalModeAsync(ct);
        await db.EnsureSqliteSchemaColumnsAsync(ct);

        return await ManagementAccessSeedService.TryApplyPendingSeedAsync(
            dataDir,
            db,
            auditSvc,
            fallbackPorts,
            logInfo: suppressStdout ? null : msg => Console.WriteLine($"[Host] {msg}"),
            logError: msg => Console.Error.WriteLine($"[Host][ERROR] {msg}"),
            ct: ct);
    }
    catch (Exception ex)
    {
        await Console.Error.WriteLineAsync($"[Host][ERROR] 起動時ワンタイムシードの反映に失敗しました: {ex.Message}");
        return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.Error, ex.Message);
    }
}

/// <summary>
/// [ReadStartupManagementBindSettingsAsync] Kestrel 構成前に既存 DB から管理用 Web UI / API の待受アドレスおよびポート番号を読み込みます。
/// </summary>
static async Task<(IReadOnlyList<string> BindAddresses, int Port)> ReadStartupManagementBindSettingsAsync(
    DatabaseProvider provider,
    string connectionString,
    int fallbackPort)
{
    int safeFallbackPort = fallbackPort is >= 1 and <= 65_535 ? fallbackPort : 8443;
    if (provider != DatabaseProvider.Sqlite)
    {
        return (ManagementResourceEndpoints.DefaultManagementBindAddresses, safeFallbackPort);
    }

    try
    {
        var csb = new SqliteConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(csb.DataSource)
            || string.Equals(csb.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return (ManagementResourceEndpoints.DefaultManagementBindAddresses, safeFallbackPort);
        }

        string dbPath = Path.GetFullPath(csb.DataSource);
        if (!File.Exists(dbPath))
        {
            return (ManagementResourceEndpoints.DefaultManagementBindAddresses, safeFallbackPort);
        }

        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
        }.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT \"value\" FROM \"settings\" WHERE \"key\" = 'ftp.settings' LIMIT 1;";
        object? scalar = await cmd.ExecuteScalarAsync();
        return ManagementResourceEndpoints.ExtractManagementBindSettings(scalar as string, safeFallbackPort);
    }
    catch
    {
        return (ManagementResourceEndpoints.DefaultManagementBindAddresses, safeFallbackPort);
    }
}

/// <summary>
/// [BuildAndInitializeHostAsync] 指定された管理待受エンドポイント一覧およびデータディレクトリを用いて WebApplication ホストを構築・初期化します。
/// </summary>
static async Task<WebApplication> BuildAndInitializeHostAsync(
    IpcTransportOptions ipcOptions,
    EngineSupervisorOptions engineOptions,
    ManagementHttpsOptions baseMgmtOptions,
    DatabaseProvider dbProvider,
    string connectionString,
    string dataDir,
    string defaultLogDir,
    bool hasExplicitLogDirOverride,
    string contentRoot,
    string hostingMode,
    string environmentName,
    bool restrictConsoleOutput,
    ManagementBindResolution bindResolution,
    ServerPortResolutionResult resolvedPorts)
{
    if (!Directory.Exists(dataDir))
    {
        Directory.CreateDirectory(dataDir);
    }

    if (!Directory.Exists(defaultLogDir))
    {
        Directory.CreateDirectory(defaultLogDir);
    }

    bool isDevelopment = string.Equals(environmentName, Environments.Development, StringComparison.OrdinalIgnoreCase);
    string? resolvedWebRootPath = HostCli.ResolveWebRootPathOption(
        isDevelopment,
        contentRoot,
        AppContext.BaseDirectory);
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = Array.Empty<string>(),
        EnvironmentName = environmentName,
        ContentRootPath = contentRoot,
        WebRootPath = resolvedWebRootPath,
    });
    builder.Logging.ConfigureWindowsEventLog(string.Equals(hostingMode, "WindowsService", StringComparison.Ordinal));
    builder.Logging.ConfigureHostConsoleLogging(restrictConsoleOutput);
    if (!string.IsNullOrWhiteSpace(resolvedPorts.ServerConfigFilePath))
    {
        builder.Configuration.AddJsonFile(resolvedPorts.ServerConfigFilePath, optional: true, reloadOnChange: false);
    }

    builder.Configuration.AddJsonFile(Path.Combine(contentRoot, "modules.json"), optional: true, reloadOnChange: false);
    string dataModulesPath = Path.Combine(dataDir, "modules.json");
    if (!string.Equals(Path.GetFullPath(dataModulesPath), Path.GetFullPath(Path.Combine(contentRoot, "modules.json")), StringComparison.OrdinalIgnoreCase))
    {
        builder.Configuration.AddJsonFile(dataModulesPath, optional: true, reloadOnChange: false);
    }

    builder.Configuration.AddEnvironmentVariables();

    IpcTransportConfigurator.ConfigureIpcKestrel(
        builder,
        ipcOptions,
        baseMgmtOptions,
        bindResolution.Endpoints);

    builder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(o =>
    {
        o.ShutdownTimeout = TimeSpan.FromSeconds(615);
    });
    builder.Services.AddGrpc();
    builder.Services.AddJinraiFtpdPersistence(new DatabaseOptions(dbProvider, connectionString));
    builder.Services.AddSingleton<ISystemServiceStatusProvider>(_ => new DefaultSystemServiceStatusProvider(
        hostingMode,
        () => OperatingSystem.IsWindows()
            ? OsServiceManager.IsWindowsServiceInstalled()
            : OsServiceManager.IsLinuxServiceInstalled()));
    builder.Services.AddJinraiFtpdManagementApi();

    builder.Services.AddSingleton<IServerLifecycleCoordinator, ServerLifecycleCoordinator>();
    builder.Services.AddSingleton(ipcOptions);
    builder.Services.AddSingleton(engineOptions);
    string normalizedDefaultLogDir = Path.GetFullPath(defaultLogDir);
    builder.Services.AddSingleton(new ManagementHostRuntimeInfo(
        ProductName: "JinraiFTPD",
        HostVersion: SystemInfoService.ResolveAssemblyVersion(typeof(HostCli).Assembly),
        DataDirectory: Path.GetFullPath(dataDir),
        ServerStartedAtUtc: DateTimeOffset.UtcNow,
        FallbackEngineVersion: HostCli.TryProbeRustEngineVersion(engineOptions.ExecutablePath, isDevelopment, contentRoot),
        DefaultLogDirectory: normalizedDefaultLogDir,
        HasExplicitLogDirectoryOverride: hasExplicitLogDirOverride));
    builder.Services.AddSingleton<VfsPathNormalizer>();
    builder.Services.AddSingleton<AclEvaluator>();
    builder.Services.AddSingleton<VfsService>();
    builder.Services.AddSingleton<QuotaCalculator>();
    builder.Services.AddSingleton<HandleTable>();
    builder.Services.AddSingleton<IActiveHandleRegistry>(sp => sp.GetRequiredService<HandleTable>());
    builder.Services.AddSingleton<EngineEventHub>();
    builder.Services.AddSingleton<ISessionKickNotifier>(sp => sp.GetRequiredService<EngineEventHub>());
    builder.Services.AddSingleton<IDashboardTelemetryService>(sp => new DashboardTelemetryService(
        sp.GetService<TimeProvider>(),
        sp.GetService<IDailyRollupStatsRecorder>(),
        normalizedDefaultLogDir));
    builder.Services.AddSingleton<EngineRuntimeSettingsStore>();
    builder.Services.AddSingleton<IServerSettingsRuntimeNotifier>(sp => sp.GetRequiredService<EngineRuntimeSettingsStore>());
    builder.Services.TryAddSingleton<IFtpAuthProviderRegistry, FtpAuthProviderRegistry>();
    builder.Services.AddSingleton<ActiveSessionStore>();
    builder.Services.AddSingleton<IConcurrentLimitDenialRecorder, HostConcurrentLimitDenialRecorder>();
    builder.Services.AddSingleton<IUserAuthenticator, DbUserAuthenticator>();
    builder.Services.AddSingleton<IUserTransferStatsRecorder, DbUserTransferStatsRecorder>();
    builder.Services.AddSingleton<ISessionManager, InMemorySessionManager>();
    builder.Services.AddSingleton<IVfsContextProvider, DbVfsContextProvider>();
    builder.Services.AddSingleton<IMountStorageAccessor, DbMountStorageAccessor>();
    builder.Services.AddScoped<IAuditLogService, AuditLogService>();
    builder.Services.AddSingleton<IFtpEventHookDispatcher, FtpEventHookDispatcher>();
    builder.Services.AddSingleton<JinraiFTPD.Contracts.Notifications.INotificationChannel, CoreNotificationChannelBridge>();
    builder.Services.AddSingleton<IMetricsSnapshotProvider, HostMetricsSnapshotProvider>();

    JinraiModuleLoadResult moduleLoadResult = JinraiModuleLoader.LoadAndConfigure(
        DiscoverBuiltInModules(),
        builder.Services,
        builder.Configuration);
    builder.Services.AddSingleton(moduleLoadResult);
    builder.Services.AddSingleton<IJinraiModuleRegistry>(moduleLoadResult.Registry);
    builder.Services.AddSingleton<IModuleConfigurationStore>(sp => new FileModuleConfigurationStore(
        dataModulesPath,
        builder.Configuration,
        sp.GetService<ILogger<FileModuleConfigurationStore>>()));
    builder.Services.AddHostedService<JinraiModuleLifecycleService>();

    builder.Services.AddHostedService<TempFileGarbageCollectorService>();
    builder.Services.AddHostedService<RustEngineSupervisorService>();

    WebApplication app = builder.Build();
    try
    {
    foreach (JinraiModuleStatus modStatus in moduleLoadResult.Registry.GetModules())
    {
        if (modStatus.State == ModuleState.Error)
        {
            app.Logger.LogError("JinraiFTPD module '{ModuleId}' failed during configuration: {Error}", modStatus.Manifest.Id, modStatus.ErrorMessage);
        }
    }

    using (IServiceScope scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var telemetrySvc = scope.ServiceProvider.GetRequiredService<IDashboardTelemetryService>();
        if (telemetrySvc is DashboardTelemetryService concreteTelemetry)
        {
            concreteTelemetry.SetRollupRecorder(scope.ServiceProvider.GetService<IDailyRollupStatsRecorder>());
        }
        try
        {
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteWalModeAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }
        catch (Exception ex)
        {
            telemetrySvc.AppendLog(JinraiFtpdLogLevel.Fatal, "DB", $"データベースの初期化に失敗しました: {ex.Message}");
            throw;
        }

        try
        {
            HolidayCalendarService holidayCalendarSvc = scope.ServiceProvider.GetRequiredService<HolidayCalendarService>();
            await holidayCalendarSvc.InitializeFromDatabaseAsync();
        }
        catch (Exception ex)
        {
            telemetrySvc.AppendLog(JinraiFtpdLogLevel.Warn, "SYSTEM", $"祝日カレンダー設定の初期化に失敗しました: {ex.Message}");
        }

        try
        {
            SshHostKeyService sshHostKeys = scope.ServiceProvider.GetRequiredService<SshHostKeyService>();
            await sshHostKeys.EnsureActiveHostKeyAsync();
        }
        catch (Exception ex)
        {
            telemetrySvc.AppendLog(JinraiFtpdLogLevel.Warn, "SFTP", $"SSH ホスト鍵の初期化に失敗しました: {ex.Message}");
        }

        var settingRow = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings");
        var sessionSvcForStartup = scope.ServiceProvider.GetRequiredService<ManagementSessionService>();
        var accessControlForStartup = scope.ServiceProvider.GetRequiredService<ManagementAccessControlService>();
        var lockoutPolicyForStartup = scope.ServiceProvider.GetRequiredService<AccountLockoutPolicyService>();
        var notificationSvcForStartup = scope.ServiceProvider.GetService<INotificationService>();
        var secretProtectorForStartup = scope.ServiceProvider.GetService<CertificateSecretProtector>();
        var ipBlockSvcForStartup = scope.ServiceProvider.GetService<IIpBlockService>();
        if (settingRow is not null)
        {
            var store = scope.ServiceProvider.GetRequiredService<EngineRuntimeSettingsStore>();
            var snapshot = ManagementResourceEndpoints.BuildRuntimeSnapshot(settingRow.Value, settingRow.Generation);
            store.Initialize(snapshot);
            scope.ServiceProvider.GetService<ManagementTlsPolicyHolder>()?.UpdatePolicy(snapshot.TlsVersionPolicy);
            if (notificationSvcForStartup is not null && secretProtectorForStartup is not null)
            {
                notificationSvcForStartup.UpdateConfiguration(
                    ManagementResourceEndpoints.ExtractNotificationConfiguration(settingRow.Value, secretProtectorForStartup));
            }
            ipBlockSvcForStartup?.UpdatePolicy(ManagementResourceEndpoints.ExtractIpBlockPolicy(settingRow.Value));
            sessionSvcForStartup.ConfigureSessionTimeout(snapshot.AdminSessionTimeoutSeconds);
            sessionSvcForStartup.ConfigureConcurrentSessionPolicy(snapshot.AdminConcurrentSessionPolicy);
            (IReadOnlyList<string> allowedClients, bool alwaysLocal) =
                ManagementResourceEndpoints.ExtractManagementAccessControlSettings(settingRow.Value);
            accessControlForStartup.UpdatePolicy(allowedClients, alwaysLocal);
            AccountLockoutPolicySnapshot lockPolicy = ManagementResourceEndpoints.ExtractLockoutPolicy(settingRow.Value);
            lockoutPolicyForStartup.Update(
                lockPolicy.AdminLockoutEnabled,
                lockPolicy.AdminMaxFailedAttempts,
                lockPolicy.AdminLockoutDurationHours,
                lockPolicy.FtpLockoutEnabled,
                lockPolicy.FtpMaxFailedAttempts,
                lockPolicy.FtpLockoutDurationHours);
            string resolvedLogDir = HostCli.ResolveConfiguredLogDirectory(
                snapshot.LogDirectory,
                defaultLogDir,
                contentRoot,
                hasExplicitLogDirOverride);
            telemetrySvc.ConfigureFileLogging(
                snapshot.EnableFileLogging,
                resolvedLogDir,
                snapshot.FileLogLevel,
                snapshot.MaxLogFileSizeMb,
                snapshot.LogRetentionDays,
                snapshot.LogCompressArchive);
        }
        else
        {
            var runtimeStoreInit = scope.ServiceProvider.GetRequiredService<EngineRuntimeSettingsStore>();
            if (resolvedPorts.LoadedFromServerConfigFile)
            {
                string initialJson = ManagementResourceEndpoints.CreateInitialSettingsJsonFromPorts(resolvedPorts.Config);
                db.Settings.Add(new JinraiFTPD.Infrastructure.Persistence.Entities.SettingEntity
                {
                    Key = "ftp.settings",
                    Value = initialJson,
                    Generation = 1,
                });
                await db.SaveChangesAsync();
                var initialSnapshot = ManagementResourceEndpoints.BuildRuntimeSnapshot(initialJson, 1);
                runtimeStoreInit.Initialize(initialSnapshot);
                scope.ServiceProvider.GetService<ManagementTlsPolicyHolder>()?.UpdatePolicy(initialSnapshot.TlsVersionPolicy);
            }
            else
            {
                runtimeStoreInit.Initialize(ServerSettingsRuntimeSnapshot.CreateDefault() with
                {
                    ExplicitFtpsPort = resolvedPorts.Config.FtpPort,
                    ImplicitFtpsPort = resolvedPorts.Config.ImplicitFtpsPort,
                    ManagementHttpsPort = resolvedPorts.Config.ManagementPort,
                    PasvPortMin = resolvedPorts.Config.PasvMinPort,
                    PasvPortMax = resolvedPorts.Config.PasvMaxPort,
                });
            }

            ipBlockSvcForStartup?.UpdatePolicy(new IpBlockPolicyConfiguration(WhitelistEntries: [.. IpAddressCidrHelper.DefaultWhitelist]));
            sessionSvcForStartup.ConfigureSessionTimeout(0);
            sessionSvcForStartup.ConfigureConcurrentSessionPolicy(AdminConcurrentSessionPolicies.Allow);
            accessControlForStartup.UpdatePolicy(ManagementAccessControlService.DefaultAllowedClients, true);
            lockoutPolicyForStartup.Update(true, 5, 0, true, 5, 0);
            telemetrySvc.ConfigureFileLogging(true, Path.GetFullPath(defaultLogDir), "INFO", 50, 30, true);
        }

        if (ipBlockSvcForStartup is not null)
        {
            try
            {
                await ipBlockSvcForStartup.InitializeFromDatabaseAsync();
            }
            catch (Exception ex)
            {
                telemetrySvc.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", $"IP ブロック一覧の初期化に失敗しました: {ex.Message}");
            }
        }

        try
        {
            SmbShareConnectionService? smbShares = scope.ServiceProvider.GetService<SmbShareConnectionService>();
            if (smbShares is not null)
            {
                await smbShares.InitializeAndAutoConnectAsync();
                app.Lifetime.ApplicationStopping.Register(() =>
                {
                    try
                    {
                        smbShares.DisconnectAllOnShutdownAsync(CancellationToken.None).GetAwaiter().GetResult();
                    }
                    catch
                    {
                        // Best-effort SMB disconnect during host shutdown
                    }
                });
            }
        }
        catch (Exception ex)
        {
            telemetrySvc.AppendLog(JinraiFtpdLogLevel.Warn, "STORAGE", $"SMB ネットワーク共有の起動時自動接続処理で例外が発生しました: {ex.Message}");
        }

        try
        {
            var certOrchestrator = scope.ServiceProvider.GetRequiredService<AcmeCertificateOrchestrator>();
            var startupAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
            CertificateReconcileResult reconcileResult = await certOrchestrator.ReconcileActiveCertificatesAsync(
                db,
                startupAudit,
                actorId: "system:startup",
                sourceIp: "127.0.0.1",
                trigger: "startup");
            if (reconcileResult.FallbackTriggered && !string.IsNullOrWhiteSpace(reconcileResult.Message))
            {
                app.Logger.LogWarning("{WarningMessage}", reconcileResult.Message);
            }
        }
        catch (Exception ex)
        {
            telemetrySvc.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"起動時アクティブ証明書整合性チェックに失敗しました: {ex.Message}");
        }

        if (bindResolution.UsedFallback)
        {
            string warnMsg = $"指定された管理待受アドレスのバインドに失敗したため 127.0.0.1:8443 へフォールバックしました ({bindResolution.FallbackReason})";
            app.Logger.LogWarning("{WarningMessage}", warnMsg);
            telemetrySvc.AppendLog(JinraiFtpdLogLevel.Warn, "SYSTEM", warnMsg);
        }

        string endpointsSummary = string.Join(", ", bindResolution.Endpoints.Select(ep => ep.ToString()));
        var runtimeStore = scope.ServiceProvider.GetRequiredService<EngineRuntimeSettingsStore>();
        var maintCoordinator = scope.ServiceProvider.GetService<IMaintenanceCoordinator>();
        var sessionMgrForMaint = scope.ServiceProvider.GetRequiredService<ISessionManager>();
        var handlesForMaint = scope.ServiceProvider.GetRequiredService<HandleTable>();
        if (maintCoordinator is not null)
        {
            maintCoordinator.RegisterStateNotifier(runtimeStore);
            maintCoordinator.RegisterMetricsProvider(
                new HostMaintenanceMetricsProvider(sessionMgrForMaint, handlesForMaint, telemetrySvc));
        }

        ServerSettingsRuntimeSnapshot currentSnap = runtimeStore.GetCurrentSnapshot() ?? ServerSettingsRuntimeSnapshot.CreateDefault();
        JinraiFTPD.Core.ServerBindConfiguration ftpsBindCfg = JinraiFTPD.Core.ServerBindSettingsHelper.ResolveWithBackwardCompatibility(
            currentSnap.BindIpFamily,
            currentSnap.Ipv4BindMode,
            currentSnap.Ipv4CustomAddress,
            currentSnap.Ipv6BindMode,
            currentSnap.Ipv6CustomAddress,
            currentSnap.BindAddress);
        IReadOnlyList<IPAddress> ftpsIps = JinraiFTPD.Core.ServerBindSettingsHelper.ResolveBindIpAddresses(ftpsBindCfg);
        string ftpsEndpointsSummary = JinraiFTPD.Core.ServerBindSettingsHelper.FormatEndpoints(ftpsIps, currentSnap.ExplicitFtpsPort);
        telemetrySvc.AppendLog(JinraiFtpdLogLevel.Notice, "SYSTEM", $"JinraiFTPD Host を起動しました (Management Endpoints=[{endpointsSummary}], FTPS Endpoints=[{ftpsEndpointsSummary}])");

        if (notificationSvcForStartup is not null)
        {
            string activeServerName = notificationSvcForStartup.GetConfiguration().ServerName;
            notificationSvcForStartup.Publish(new NotificationEvent(
                EventType: NotificationEventType.ServerLifecycle,
                Severity: NotificationSeverity.Info,
                Title: "JinraiFTPD サーバーが起動しました",
                Message: $"JinraiFTPD Host が起動しました(Management=[{endpointsSummary}], FTPS=[{ftpsEndpointsSummary}])。",
                TimestampUtc: DateTimeOffset.UtcNow,
                ServerName: activeServerName,
                CooldownKey: "ServerLifecycle:Startup"));

            app.Lifetime.ApplicationStopping.Register(() =>
            {
                string currentName = notificationSvcForStartup.GetConfiguration().ServerName;
                notificationSvcForStartup.PublishAndWaitBestEffortAsync(
                    new NotificationEvent(
                        EventType: NotificationEventType.ServerLifecycle,
                        Severity: NotificationSeverity.Warning,
                        Title: "JinraiFTPD サーバーが停止します",
                        Message: "JinraiFTPD Host の停止シーケンスが開始されました。",
                        TimestampUtc: DateTimeOffset.UtcNow,
                        ServerName: currentName,
                        CooldownKey: "ServerLifecycle:Shutdown"),
                    TimeSpan.FromSeconds(2.5)).GetAwaiter().GetResult();
            });
        }

        if (!await db.AdminUsers.AsNoTracking().AnyAsync())
        {
            var sessionSvc = scope.ServiceProvider.GetRequiredService<ManagementSessionService>();
            if (!string.IsNullOrWhiteSpace(sessionSvc.CurrentBootstrapToken))
            {
                string tokenPath = Path.Combine(dataDir, "bootstrap.token");
                await File.WriteAllTextAsync(tokenPath, sessionSvc.CurrentBootstrapToken);
                app.Logger.LogInformation("System is uninitialized. Bootstrap token written to: {TokenPath}", tokenPath);
            }
        }
    }

    app.UseJinraiFtpdManagementApi();
    moduleLoadResult.MapAllEndpoints(app, app.Logger);
    app.MapGrpcService<EngineIpcService>();
    return app;
    }
    catch
    {
        try
        {
            await app.DisposeAsync();
        }
        catch
        {
            // Best-effort cleanup when host initialization fails before returning app
        }
        throw;
    }
}

/// <summary>
/// [DiscoverBuiltInModules] ホストに組み込まれた公式モジュール（モジュラーモノリス）の一覧を返します。
/// </summary>
static IReadOnlyList<IJinraiModule> DiscoverBuiltInModules() =>
[
    new NotificationsModule(),
    new ClamAvModule(),
    new S3StorageModule(),
    new LdapModule(),
    new LogForwarderModule(),
    new MetricsModule(),
];

/// <summary>
/// [IsBindFailureException] 例外チェーン内にソケットバインド失敗（SocketException / IOException / AddressInUseException）が含まれるか判定します。
/// </summary>
static bool IsBindFailureException(Exception ex)
{
    for (Exception? cur = ex; cur is not null; cur = cur.InnerException)
    {
        if (cur is SocketException or IOException)
        {
            return true;
        }
    }

    return false;
}

/// <summary>
/// [ResolveCertificatePath] 相対設定された管理 HTTPS 証明書パスを data ディレクトリまたはコンテンツルート基準で解決します。
/// </summary>
static string ResolveCertificatePath(string configuredPath, string effectiveDataDir, string contentRoot)
{
    if (string.IsNullOrWhiteSpace(configuredPath))
    {
        return Path.Combine(effectiveDataDir, "management-https.pfx");
    }

    if (Path.IsPathRooted(configuredPath))
    {
        return Path.GetFullPath(configuredPath);
    }

    string trimmed = configuredPath.Trim().TrimStart('.', '/', '\\');
    if (trimmed.StartsWith("data/", StringComparison.OrdinalIgnoreCase)
        || trimmed.StartsWith(@"data\", StringComparison.OrdinalIgnoreCase))
    {
        return Path.GetFullPath(trimmed[5..], effectiveDataDir);
    }

    return Path.GetFullPath(configuredPath, contentRoot);
}

/// <summary>
/// [ResolveRelativeSqliteConnectionString] SQLite 接続文字列内の相対パスをデータディレクトリまたは基準コンテンツルートで絶対パスへ解決します。
/// </summary>
static string ResolveRelativeSqliteConnectionString(
    DatabaseProvider provider,
    string connectionString,
    string effectiveDataDir,
    string contentRoot)
{
    if (provider != DatabaseProvider.Sqlite)
    {
        return connectionString;
    }

    var csb = new SqliteConnectionStringBuilder(connectionString);
    if (string.IsNullOrWhiteSpace(csb.DataSource)
        || string.Equals(csb.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
        || Path.IsPathRooted(csb.DataSource))
    {
        return connectionString;
    }

    string trimmed = csb.DataSource.Trim().TrimStart('.', '/', '\\');
    if (trimmed.StartsWith("data/", StringComparison.OrdinalIgnoreCase)
        || trimmed.StartsWith(@"data\", StringComparison.OrdinalIgnoreCase))
    {
        csb.DataSource = Path.GetFullPath(trimmed[5..], effectiveDataDir);
    }
    else
    {
        csb.DataSource = Path.GetFullPath(csb.DataSource, contentRoot);
    }

    return csb.ConnectionString;
}
