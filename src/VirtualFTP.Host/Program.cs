// ============================================================================
// ファイル名 : Program.cs
// 機能概要   : VirtualFTP.Host のエントリーポイント。DI 構成・DB 初期化・gRPC/管理 API 起動を行う。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-26
// ============================================================================

using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Quota;
using VirtualFTP.Application.Settings;
using VirtualFTP.Application.Storage;
using VirtualFTP.Application.Telemetry;
using VirtualFTP.Application.Vfs;
using VirtualFTP.Engine.Ipc;
using VirtualFTP.Host;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.BackgroundServices;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Management.Api;
using VirtualFTP.Management.Api.Endpoints;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Vfs;

var builder = WebApplication.CreateBuilder(args);

var rawIpcOptions = builder.Configuration.GetSection("Ipc").Get<IpcTransportOptions>() ?? new IpcTransportOptions();
string resolvedInstanceId = string.IsNullOrWhiteSpace(rawIpcOptions.InstanceId) || rawIpcOptions.InstanceId == "default"
    ? $"inst-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..8]}"
    : rawIpcOptions.InstanceId;
var ipcOptions = rawIpcOptions with { InstanceId = resolvedInstanceId };
var engineOptions = builder.Configuration.GetSection("Engine").Get<EngineSupervisorOptions>() ?? new EngineSupervisorOptions();
var mgmtOptions = builder.Configuration.GetSection("ManagementApi").Get<ManagementHttpsOptions>() ?? new ManagementHttpsOptions();
var dbProvider = Enum.TryParse<DatabaseProvider>(
    builder.Configuration["Database:Provider"],
    ignoreCase: true,
    out DatabaseProvider parsedProvider)
    ? parsedProvider
    : DatabaseProvider.Sqlite;
string connectionString = builder.Configuration["Database:ConnectionString"] ?? "Data Source=data/virtualftp.db";

IpcTransportConfigurator.ConfigureIpcKestrel(builder, ipcOptions, mgmtOptions);

builder.Services.AddGrpc();
builder.Services.AddVirtualFtpPersistence(new DatabaseOptions(dbProvider, connectionString));
builder.Services.AddVirtualFtpManagementApi();

builder.Services.AddSingleton(ipcOptions);
builder.Services.AddSingleton(engineOptions);
builder.Services.AddSingleton<VfsPathNormalizer>();
builder.Services.AddSingleton<AclEvaluator>();
builder.Services.AddSingleton<VfsService>();
builder.Services.AddSingleton<QuotaCalculator>();
builder.Services.AddSingleton<HandleTable>();
builder.Services.AddSingleton<IActiveHandleRegistry>(sp => sp.GetRequiredService<HandleTable>());
builder.Services.AddSingleton<EngineEventHub>();
builder.Services.AddSingleton<ISessionKickNotifier>(sp => sp.GetRequiredService<EngineEventHub>());
builder.Services.AddSingleton<IDashboardTelemetryService, DashboardTelemetryService>();
builder.Services.AddSingleton<EngineRuntimeSettingsStore>();
builder.Services.AddSingleton<IServerSettingsRuntimeNotifier>(sp => sp.GetRequiredService<EngineRuntimeSettingsStore>());
builder.Services.AddSingleton<IUserAuthenticator, DbUserAuthenticator>();
builder.Services.AddSingleton<IUserTransferStatsRecorder, DbUserTransferStatsRecorder>();
builder.Services.AddSingleton<ISessionManager, InMemorySessionManager>();
builder.Services.AddSingleton<IVfsContextProvider, DbVfsContextProvider>();
builder.Services.AddSingleton<IMountStorageAccessor, DbMountStorageAccessor>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();

builder.Services.AddHostedService<TempFileGarbageCollectorService>();
builder.Services.AddHostedService<RustEngineSupervisorService>();

var app = builder.Build();

string dataDir = Path.GetFullPath("data");
if (!Directory.Exists(dataDir))
{
    Directory.CreateDirectory(dataDir);
}

using (IServiceScope scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
    var telemetrySvc = scope.ServiceProvider.GetRequiredService<IDashboardTelemetryService>();
    try
    {
        await db.Database.EnsureCreatedAsync();
        await db.EnsureSqliteWalModeAsync();
        await db.EnsureSqliteSchemaColumnsAsync();
    }
    catch (Exception ex)
    {
        telemetrySvc.AppendLog(VirtualFtpLogLevel.Fatal, "DB", $"Database initialization failed: {ex.Message}");
        throw;
    }

    var settingRow = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings");
    var sessionSvcForStartup = scope.ServiceProvider.GetRequiredService<ManagementSessionService>();
    if (settingRow is not null)
    {
        var store = scope.ServiceProvider.GetRequiredService<EngineRuntimeSettingsStore>();
        var snapshot = ManagementResourceEndpoints.BuildRuntimeSnapshot(settingRow.Value, settingRow.Generation);
        store.Initialize(snapshot);
        sessionSvcForStartup.ConfigureSessionTimeout(snapshot.AdminSessionTimeoutSeconds);
        telemetrySvc.ConfigureFileLogging(
            snapshot.EnableFileLogging,
            snapshot.LogDirectory,
            snapshot.FileLogLevel,
            snapshot.MaxLogFileSizeMb,
            snapshot.LogRetentionDays);
    }
    else
    {
        sessionSvcForStartup.ConfigureSessionTimeout(0);
        telemetrySvc.ConfigureFileLogging(true, "logs", "INFO", 50, 0);
    }

    telemetrySvc.AppendLog(VirtualFtpLogLevel.Notice, "SYSTEM", $"VirtualFTP Host started (Management HTTPS Port={mgmtOptions.HttpsPort}).");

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

app.UseVirtualFtpManagementApi();
app.MapGrpcService<EngineIpcService>();

await app.StartAsync();
IpcTransportConfigurator.ApplyLinuxSocketPermissions(ipcOptions);
app.Logger.LogInformation("JinraiFTPD Management Web UI & API listening on https://0.0.0.0:{Port}", mgmtOptions.HttpsPort);
await app.WaitForShutdownAsync();
