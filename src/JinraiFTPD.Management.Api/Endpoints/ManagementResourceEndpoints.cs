// ============================================================================
// ファイル名 : ManagementResourceEndpoints.cs
// 機能概要   : 管理 API の各種リソース（システム状態・ユーザー・マウント・ACL・クォータ・設定・証明書・監査ログ等）のエンドポイント定義と関連ヘルパーを提供する。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-20
// ============================================================================
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Auth;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.BackgroundServices;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapManagementResourceEndpoints] システム状態・ユーザー・グループ・マウント・ACL・クォータ・設定・証明書・監査ログ等の管理 API エンドポイントを登録します。
    /// </summary>
    /// <param name="app">エンドポイントをマッピングする <see cref="IEndpointRouteBuilder"/> インスタンス。</param>
    /// <remarks>
    /// 注意点：各エンドポイント内で RBAC ロール検証および入力バリデーションを実施し、DB 更新や監査ログ記録などの副作用を伴います。
    /// </remarks>
    public static void MapManagementResourceEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1");

        // System status & telemetry
        group.MapGet("/system/status", async (HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            SettingEntity? genSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
            IDashboardTelemetryService? telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            ISessionManager? sessions = http.RequestServices.GetService<ISessionManager>();
            ISystemServiceStatusProvider? svcProvider = http.RequestServices.GetService<ISystemServiceStatusProvider>();
            SystemServiceStatusSnapshot svcStatus = svcProvider?.GetStatus()
                ?? DefaultSystemServiceStatusProvider.CreateFallbackSnapshot();
            EngineTelemetrySnapshot? eng = telemetry?.GetEngineSnapshot();
            int activeConn = Math.Max(eng?.ActiveConnections ?? 0, sessions?.GetActiveSessions().Count ?? 0);

            return Results.Ok(new SystemStatusResponse(
                HostStatus: "Running",
                EngineStatus: eng?.EngineStatus ?? "Connected",
                ActiveConnections: activeConn,
                ActiveTransfers: eng?.ActiveTransfers ?? 0,
                MemoryBytes: eng is { MemoryRssBytes: > 0 } ? eng.MemoryRssBytes : GC.GetTotalMemory(false),
                ConfigGeneration: genSetting?.Generation ?? 1,
                HostingMode: svcStatus.HostingMode,
                IsServiceInstalled: svcStatus.IsServiceInstalled,
                ServiceName: svcStatus.ServiceName,
                OsPlatform: svcStatus.OsPlatform,
                HostExecutablePath: svcStatus.HostExecutablePath,
                ServiceInstallCommand: svcStatus.ServiceInstallCommand));
        });

        group.MapGet("/system/info", (HttpContext http) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            ManagementHostRuntimeInfo? runtimeInfo = http.RequestServices.GetService<ManagementHostRuntimeInfo>();
            IDashboardTelemetryService? telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            return Results.Ok(SystemInfoService.BuildSystemInfo(runtimeInfo, telemetry));
        });

        group.MapGet("/modules", (HttpContext http, IConfiguration configuration) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            IJinraiModuleRegistry? registry = http.RequestServices.GetService<IJinraiModuleRegistry>();
            IModuleConfigurationStore? configStore = http.RequestServices.GetService<IModuleConfigurationStore>();
            IReadOnlyList<ModuleStatusItemResponse> modules = ModuleStatusQueryService.BuildModuleList(registry, configuration, configStore);
            return Results.Ok(modules);
        });

        group.MapPut("/modules/{moduleId}", async (
            string moduleId,
            HttpContext http,
            ModuleConfigurationService configService,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (http.User.Identity?.IsAuthenticated != true)
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            string? role = http.User.FindFirstValue(ClaimTypes.Role);
            if (!string.Equals(role, ManagementRbac.RoleSuperAdmin, StringComparison.Ordinal))
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "MODULE_CONFIG_UPDATE",
                    $"module:{moduleId}",
                    "Denied",
                    JsonSerializer.Serialize(new { reason = "SuperAdminRoleRequired" })), ct);
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            ModuleConfigurationUpdateRequest? req;
            try
            {
                req = await http.Request.ReadFromJsonAsync<ModuleConfigurationUpdateRequest>(ct);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "MODULE_CONFIG_UPDATE",
                    $"module:{moduleId}",
                    "Failed",
                    JsonSerializer.Serialize(new { reason = "MalformedRequestJson" })), ct);
                return Results.BadRequest(new
                {
                    error = "リクエスト JSON の形式が不正です。",
                    errors = new[] { "リクエスト JSON の形式が不正です。" },
                });
            }

            if (req is null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "MODULE_CONFIG_UPDATE",
                    $"module:{moduleId}",
                    "Failed",
                    JsonSerializer.Serialize(new { reason = "EmptyRequestBody" })), ct);
                return Results.BadRequest(new
                {
                    error = "リクエストボディが空です。",
                    errors = new[] { "リクエストボディが空です。" },
                });
            }

            ModuleConfigUpdateResult result = await configService.UpdateAsync(moduleId, req, ct);
            switch (result.Outcome)
            {
                case ModuleConfigUpdateOutcome.NotFound:
                    await audit.RecordAsync(new AuditLogEntryInput(
                        "Admin",
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        "MODULE_CONFIG_UPDATE",
                        $"module:{result.NormalizedModuleId}",
                        "NotFound",
                        JsonSerializer.Serialize(new { moduleId = result.NormalizedModuleId })), ct);
                    return Results.NotFound(new { error = result.Errors[0], errors = result.Errors });

                case ModuleConfigUpdateOutcome.ValidationFailed:
                    await audit.RecordAsync(new AuditLogEntryInput(
                        "Admin",
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        "MODULE_CONFIG_UPDATE",
                        $"module:{result.NormalizedModuleId}",
                        "ValidationFailed",
                        JsonSerializer.Serialize(new
                        {
                            moduleId = result.NormalizedModuleId,
                            previousEnabled = result.PreviousEnabled,
                            attemptedEnabled = result.ConfiguredEnabled,
                            errorCount = result.Errors.Count,
                        })), ct);
                    return Results.BadRequest(new { error = result.Errors[0], errors = result.Errors });

                default:
                    await audit.RecordAsync(new AuditLogEntryInput(
                        "Admin",
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        "MODULE_CONFIG_UPDATE",
                        $"module:{result.NormalizedModuleId}",
                        "Success",
                        JsonSerializer.Serialize(new
                        {
                            moduleId = result.NormalizedModuleId,
                            previousEnabled = result.PreviousEnabled,
                            configuredEnabled = result.ConfiguredEnabled,
                            enabledChanged = result.PreviousEnabled != result.ConfiguredEnabled,
                            changedKeys = result.ChangedKeys,
                            restartRequired = result.RestartRequired,
                        })), ct);
                    return Results.Ok(result.Response);
            }
        });

        // Maintenance mode (drain) & graceful shutdown (SuperAdmin only)
        group.MapGet("/system/maintenance", (
            IMaintenanceCoordinator maintenance,
            HttpContext http) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            MaintenanceStatusSnapshot snap = maintenance.GetSnapshot();
            return Results.Ok(ToMaintenanceResponse(snap));
        });

        group.MapPost("/system/maintenance", async (
            MaintenanceModeUpdateRequest req,
            IMaintenanceCoordinator maintenance,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string trimmedReason = InputSanitizer.TrimText(req.Reason);
            string? cleanReason = trimmedReason.Length > 0 ? trimmedReason : null;
            if (cleanReason is not null && InputSanitizer.ContainsControlCharacters(cleanReason))
            {
                return Results.BadRequest(new { error = "メンテナンス理由に使用できない制御文字が含まれています。" });
            }
            if (cleanReason is { Length: > 200 })
            {
                return Results.BadRequest(new { error = "メンテナンス理由は 200 文字以内で入力してください。" });
            }

            MaintenanceStatusSnapshot snap = await maintenance.SetMaintenanceModeAsync(req.Enabled, cleanReason, ct);
            string actorId = GetActorId(http);
            string sourceIp = AuthEndpoints.GetClientIp(http);
            string action = req.Enabled ? "SYSTEM_MAINTENANCE_ENABLE" : "SYSTEM_MAINTENANCE_DISABLE";
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                actorId,
                sourceIp,
                action,
                "system:maintenance",
                "Success",
                JsonSerializer.Serialize(new { enabled = snap.IsMaintenanceMode, reason = snap.Reason })), ct);

            string msg = snap.IsMaintenanceMode
                ? (string.IsNullOrEmpty(snap.Reason)
                    ? "メンテナンスモードを有効にしました。新規 FTP 接続の受付を停止しています。"
                    : $"メンテナンスモードを有効にしました(理由: {snap.Reason})")
                : "メンテナンスモードを解除しました。新規 FTP 接続の受付を再開しています。";

            IDashboardTelemetryService? telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            telemetry?.AppendLog(snap.IsMaintenanceMode ? JinraiFtpdLogLevel.Warn : JinraiFtpdLogLevel.Notice, "SYSTEM", msg);

            INotificationService? notify = http.RequestServices.GetService<INotificationService>();
            if (notify is not null)
            {
                notify.Publish(new NotificationEvent(
                    EventType: NotificationEventType.ServerLifecycle,
                    Severity: snap.IsMaintenanceMode ? NotificationSeverity.Warning : NotificationSeverity.Info,
                    Title: snap.IsMaintenanceMode ? "メンテナンスモードを開始しました" : "メンテナンスモードを解除しました",
                    Message: msg,
                    TimestampUtc: DateTimeOffset.UtcNow,
                    ServerName: notify.GetConfiguration().ServerName,
                    CooldownKey: $"MaintenanceMode:{snap.IsMaintenanceMode}"));
            }

            return Results.Ok(ToMaintenanceResponse(snap, msg));
        });

        group.MapPost("/system/shutdown", async (
            SystemShutdownRequest req,
            IMaintenanceCoordinator maintenance,
            IServerLifecycleCoordinator lifecycle,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            int timeoutSec = req.TimeoutSeconds ?? maintenance.DefaultShutdownTimeoutSeconds;
            if (timeoutSec is < 0 or > 600)
            {
                return Results.BadRequest(new { error = "最大待機時間は 0〜600 秒の範囲で指定してください。" });
            }

            string trimmedReason = InputSanitizer.TrimText(req.Reason);
            string? cleanReason = trimmedReason.Length > 0 ? trimmedReason : null;
            if (cleanReason is not null && InputSanitizer.ContainsControlCharacters(cleanReason))
            {
                return Results.BadRequest(new { error = "停止理由に使用できない制御文字が含まれています。" });
            }
            if (cleanReason is { Length: > 200 })
            {
                return Results.BadRequest(new { error = "停止理由は 200 文字以内で入力してください。" });
            }

            if (!lifecycle.TryBeginShutdown(out ServerLifecycleState activeState))
            {
                string conflictMsg = activeState == ServerLifecycleState.Restarting
                    ? "すでにサーバーの再起動処理が進行中です。"
                    : "すでにサーバーの停止処理が進行中です。";
                return Results.Conflict(new { error = conflictMsg, lifecycleState = activeState.ToString() });
            }

            MaintenanceStatusSnapshot snap = await maintenance.BeginGracefulShutdownAsync(timeoutSec, cleanReason, ct);
            string actorId = GetActorId(http);
            string sourceIp = AuthEndpoints.GetClientIp(http);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                actorId,
                sourceIp,
                "SYSTEM_GRACEFUL_SHUTDOWN",
                "system:shutdown",
                "Accepted",
                JsonSerializer.Serialize(new { timeoutSeconds = timeoutSec, reason = snap.Reason, bootId = lifecycle.BootId })), ct);

            const string acceptMsg = "グレースフル停止を開始しました。進行中の転送完了後、サーバーを安全に終了します。";
            IDashboardTelemetryService? telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SYSTEM", $"管理 API からグレースフル停止が要求されました(最大待機時間: {timeoutSec} 秒)");

            INotificationService? notify = http.RequestServices.GetService<INotificationService>();
            if (notify is not null)
            {
                notify.Publish(new NotificationEvent(
                    EventType: NotificationEventType.ServerLifecycle,
                    Severity: NotificationSeverity.Warning,
                    Title: "グレースフル停止を開始しました",
                    Message: $"グレースフル停止を開始しました(最大待機時間: {timeoutSec} 秒 / 操作者: {actorId})",
                    TimestampUtc: DateTimeOffset.UtcNow,
                    ServerName: notify.GetConfiguration().ServerName,
                    CooldownKey: "GracefulShutdown"));
            }

            IHostApplicationLifetime? appLifetime = http.RequestServices.GetService<IHostApplicationLifetime>();
            if (appLifetime is not null)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(250);
                        await maintenance.WaitForDrainAsync(TimeSpan.FromSeconds(timeoutSec), CancellationToken.None);
                        appLifetime.StopApplication();
                    }
                    catch
                    {
                        appLifetime.StopApplication();
                    }
                });
            }

            return Results.Accepted(
                uri: "/api/v1/system/maintenance",
                value: new SystemShutdownResponse(
                    Accepted: true,
                    TimeoutSeconds: timeoutSec,
                    Message: acceptMsg,
                    Status: ToMaintenanceResponse(snap, acceptMsg)));
        });

        group.MapPost("/maintenance/restart", (
            SystemRestartRequest req,
            IMaintenanceCoordinator maintenance,
            IServerLifecycleCoordinator lifecycle,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
            HandleSystemRestartAsync(req, maintenance, lifecycle, audit, http, ct));

        group.MapPost("/system/restart", (
            SystemRestartRequest req,
            IMaintenanceCoordinator maintenance,
            IServerLifecycleCoordinator lifecycle,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
            HandleSystemRestartAsync(req, maintenance, lifecycle, audit, http, ct));

        // Backup & Restore (SuperAdmin only)
        group.MapPost("/backup/export", async (
            BackupExportRequest req,
            BackupRestoreService backupService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupExportArtifact> res = await backupService.ExportAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(
                res,
                artifact => Results.File(
                    Encoding.UTF8.GetBytes(artifact.ContentUtf8),
                    "application/octet-stream",
                    artifact.FileName));
        });

        group.MapPost("/backup/preview", async (
            BackupPreviewRequest req,
            BackupRestoreService backupService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupPreviewResponse> res = await backupService.PreviewAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapPost("/backup/restore", async (
            BackupRestoreRequest req,
            BackupRestoreService backupService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupRestoreResponse> res = await backupService.RestoreAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            if (!res.IsSuccess && res.StatusCode >= 500)
            {
                return Results.Json(
                    new { error = string.Join(" / ", res.Errors), errors = res.Errors },
                    statusCode: res.StatusCode);
            }
            return ToAdminOperationResult(res, Results.Ok);
        });

        // Auto Backup & Server Backup File Management (SuperAdmin only)
        group.MapGet("/backup/auto/settings", async (
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AutoBackupSettingsResponse settings = await autoBackup.GetSettingsAsync(ct);
            return Results.Ok(settings);
        });

        group.MapPut("/backup/auto/settings", async (
            AutoBackupSettingsUpdateRequest req,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AutoBackupSettingsResponse> res = await autoBackup.UpdateSettingsAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapPost("/backup/auto/run", async (
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AutoBackupRunResponse> res = await autoBackup.RunBackupNowAsync(
                isManualTrigger: true,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                scheduledSlotKey: null,
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapGet("/backup/files", async (
            int? page,
            int? pageSize,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            BackupFileListResponse res = await autoBackup.ListBackupFilesAsync(page ?? 1, pageSize ?? 20, ct);
            return Results.Ok(res);
        });

        group.MapPost("/backup/files/prune", async (
            BackupFilesPruneRequest req,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupFilesPruneResponse> res = await autoBackup.PruneBackupFilesAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapGet("/backup/files/{fileName}/download", async (
            string fileName,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<(string FileName, byte[] ContentBytes)> res = await autoBackup.DownloadBackupFileAsync(
                fileName,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(
                res,
                file => Results.File(file.ContentBytes, "application/octet-stream", file.FileName));
        });

        group.MapDelete("/backup/files/{fileName}", async (
            string fileName,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupFileDeleteResponse> res = await autoBackup.DeleteBackupFileAsync(
                fileName,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapPost("/backup/files/{fileName}/preview", async (
            string fileName,
            ServerBackupFilePreviewRequest req,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupPreviewResponse> res = await autoBackup.PreviewServerBackupFileAsync(
                fileName,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapPost("/backup/files/{fileName}/restore", async (
            string fileName,
            ServerBackupFileRestoreRequest req,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupRestoreResponse> res = await autoBackup.RestoreServerBackupFileAsync(
                fileName,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapGet("/system/filesystem/browse", (string? path, HttpContext http) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            FilesystemBrowseResult result = FilesystemBrowseService.Browse(path);
            return FilesystemBrowseService.ToHttpResult(result);
        });

        group.MapGet("/dashboard/snapshot", async (long? sinceLogId, string? minLevel, HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            SettingEntity? genSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
            ServerSettingsUpdateRequest cfg = CreateDefaultSettingsRequest();
            if (genSetting is not null)
            {
                try
                {
                    ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(genSetting.Value);
                    if (parsed is not null) cfg = NormalizeSettingsRequest(parsed);
                }
                catch
                {
                    // Use defaults
                }
            }

            IDashboardTelemetryService? telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            ISessionManager? sessionManager = http.RequestServices.GetService<ISessionManager>();
            EngineTelemetrySnapshot? eng = telemetry?.GetEngineSnapshot();
            IReadOnlyList<ActiveSession> activeSessions = sessionManager?.GetActiveSessions() ?? [];
            IReadOnlyList<SessionLiveTelemetrySnapshot> liveSessions = telemetry?.GetSessionSnapshots(activeSessions) ?? [];

            Guid[] activeUserIds = activeSessions.Select(s => s.UserId).Distinct().ToArray();
            Dictionary<Guid, FtpUserEntity> userDbMap = activeUserIds.Length == 0
                ? []
                : await db.FtpUsers
                    .AsNoTracking()
                    .Include(u => u.UserGroups)
                    .ThenInclude(ug => ug.Group)
                    .Where(u => activeUserIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id, ct);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            var clients = new List<DashboardSessionDetailDto>(activeSessions.Count);
            Dictionary<string, SessionLiveTelemetrySnapshot> liveMap = liveSessions.ToDictionary(x => x.SessionToken, StringComparer.Ordinal);
            foreach (ActiveSession sess in activeSessions)
            {
                liveMap.TryGetValue(sess.SessionToken, out SessionLiveTelemetrySnapshot? live);
                userDbMap.TryGetValue(sess.UserId, out FtpUserEntity? dbUser);

                string groupNames = sess.GroupNames is { Count: > 0 }
                    ? string.Join(", ", sess.GroupNames)
                    : (dbUser is not null && dbUser.UserGroups.Count > 0
                        ? string.Join(", ", dbUser.UserGroups.Select(g => g.Group?.Name).Where(n => !string.IsNullOrWhiteSpace(n)))
                        : "-");
                if (string.IsNullOrWhiteSpace(groupNames)) groupNames = "-";

                string memo = dbUser is not null && !string.IsNullOrWhiteSpace(dbUser.Memo)
                    ? dbUser.Memo
                    : (!string.IsNullOrWhiteSpace(sess.Memo) ? sess.Memo : "NOT SET");
                string userLevel = dbUser?.UserLevel ?? sess.UserLevel;
                long dlTotal = dbUser?.DownloadedBytes ?? (sess.InitialDownloadedBytes + (live?.SessionDownloadBytes ?? 0));
                long ulTotal = dbUser?.UploadedBytes ?? (sess.InitialUploadedBytes + (live?.SessionUploadBytes ?? 0));

                int rateKbps = sess.BandwidthLimitBps > 0 ? (int)(sess.BandwidthLimitBps / 1024L) : 0;
                if (dbUser is not null && (dbUser.DownloadSpeedLimitKbps > 0 || dbUser.UploadSpeedLimitKbps > 0))
                {
                    rateKbps = Math.Max(dbUser.DownloadSpeedLimitKbps, dbUser.UploadSpeedLimitKbps);
                }
                string rateDisplay = rateKbps > 0 ? $"{rateKbps} KB/s" : "unlimited";

                string transferDisplay = live is not null && !string.IsNullOrEmpty(live.TransferFileName)
                    ? $"{live.TransferFileName} ({live.TransferBytesDone}/{live.TransferBytesTotal} bytes)"
                    : "0/0 bytes";
                string etaDisplay = live?.EstimatedRemainingSeconds is { } eta ? FormatDurationCompact(TimeSpan.FromSeconds(eta)) : "-";
                DateTimeOffset connectedAt = live?.ConnectedAtUtc ?? sess.CreatedAtUtc ?? now;
                DateTimeOffset lastAct = live?.LastActivityAtUtc ?? connectedAt;

                clients.Add(new DashboardSessionDetailDto(
                    SessionToken: sess.SessionToken,
                    Username: sess.Username,
                    LastCommand: live?.LastCommand ?? "IDLE",
                    ClientIp: string.IsNullOrWhiteSpace(sess.ClientIp) ? (live?.ClientIp ?? "-") : sess.ClientIp,
                    DomainName: string.IsNullOrWhiteSpace(live?.DomainName) ? "N/A" : live.DomainName,
                    Memo: memo,
                    CurrentVirtualDirectory: live?.CurrentVirtualDirectory ?? sess.HomeVirtualPath.Value,
                    LastDownloadSpeedKbps: live?.LastDownloadSpeedKbps ?? 0,
                    LastUploadSpeedKbps: live?.LastUploadSpeedKbps ?? 0,
                    SessionDownloadBytes: live?.SessionDownloadBytes ?? 0,
                    SessionUploadBytes: live?.SessionUploadBytes ?? 0,
                    TransferDisplay: transferDisplay,
                    ClientType: live?.ClientType ?? "Unknown",
                    RealtimeSpeedKbps: live?.RealtimeSpeedKbps ?? 0,
                    EstimatedRemainingDisplay: etaDisplay,
                    ConnectedDurationDisplay: FormatDurationReadable(now - connectedAt),
                    IdleDurationDisplay: FormatDurationReadable(now - lastAct),
                    RateLimitDisplay: rateDisplay,
                    UserDownloadedBytes: dlTotal,
                    UserUploadedBytes: ulTotal,
                    UserLevel: userLevel,
                    GroupNames: groupNames));
            }

            var portParts = new List<string>();
            if (cfg.ExplicitFtpsEnabled) portParts.Add($"{cfg.ExplicitFtpsPort ?? cfg.FtpPort} (Explicit FTPS)");
            if (cfg.ImplicitFtpsEnabled) portParts.Add($"{cfg.ImplicitFtpsPort} (Implicit FTPS)");
            if (cfg.PlainFtpEnabled ?? cfg.AllowPlaintextFtp) portParts.Add($"{cfg.PlainFtpPort} (Plain FTP)");

            ServerBindConfiguration bindCfg = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(
                cfg.BindIpFamily,
                cfg.Ipv4BindMode,
                cfg.Ipv4CustomAddress,
                cfg.Ipv6BindMode,
                cfg.Ipv6CustomAddress,
                cfg.BindAddress);
            IReadOnlyList<IPAddress> bindIps = ServerBindSettingsHelper.ResolveBindIpAddresses(bindCfg);
            int primaryFtpsPort = cfg.ExplicitFtpsPort ?? cfg.FtpPort;
            string endpointsDisplay = ServerBindSettingsHelper.FormatEndpoints(bindIps, primaryFtpsPort);
            string address = !string.IsNullOrWhiteSpace(cfg.PasvExternalIp)
                ? $"{cfg.PasvExternalIp} (Listen: {endpointsDisplay})"
                : endpointsDisplay;
            JinraiFtpdLogLevel floor = JinraiFtpdLogLevelParser.ParseOrDefault(minLevel, JinraiFtpdLogLevel.Info);
            if (floor < JinraiFtpdLogLevel.Info) floor = JinraiFtpdLogLevel.Info;
            IReadOnlyList<LiveLogEntry> logs = telemetry?.GetLogs(sinceLogId ?? 0, floor) ?? [];

            var serverDto = new DashboardServerInfoDto(
                ServerName: cfg.ServerName,
                Address: address,
                LanIps: GetLocalLanIpv4Addresses(),
                PortsDisplay: portParts.Count > 0 ? string.Join(", ", portParts) : "21 (Explicit FTPS)",
                MaxUsers: cfg.MaxNormalUsers ?? cfg.MaxConnections,
                TimeoutSeconds: cfg.IdleTimeoutSeconds,
                StartupTimeUtc: eng?.StartedAtUtc ?? now,
                ServerState: eng is null || eng.IsEngineConnected ? "running" : "stopped",
                OutputBytesTotal: eng?.BytesSentTotal ?? 0,
                InputBytesTotal: eng?.BytesReceivedTotal ?? 0,
                OutSpeedKbps: eng?.OutSpeedKbps ?? 0,
                InSpeedKbps: eng?.InSpeedKbps ?? 0,
                ConfigGeneration: genSetting?.Generation ?? 1,
                ActiveConnections: Math.Max(eng?.ActiveConnections ?? 0, activeSessions.Count),
                ActiveTransfers: eng?.ActiveTransfers ?? 0);

            var logDtos = logs.Select(l => new DashboardLogEntryDto(l.Id, l.TimestampUtc, l.Category, l.Message, l.Level)).ToArray();
            return Results.Ok(new DashboardSnapshotDto(serverDto, clients, logDtos));
        });

        group.MapGet("/dashboard/traffic-history", (
            int? seconds,
            HttpContext http,
            ITrafficMetricsCollector collector) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            int requestedSeconds = Math.Clamp(
                seconds ?? TrafficMetricsCollector.DefaultQuerySeconds,
                TrafficMetricsCollector.MinQuerySeconds,
                TrafficMetricsCollector.MaxSamples);

            TrafficHistorySnapshot snap = collector.GetHistory(requestedSeconds);
            TrafficHistoryPointDto[] points = snap.Points
                .Select(p => new TrafficHistoryPointDto(p.TimestampUtc, p.OutBytesPerSec, p.InBytesPerSec))
                .ToArray();

            return Results.Ok(new TrafficHistoryResponseDto(
                snap.CurrentOutBytesPerSec,
                snap.CurrentInBytesPerSec,
                snap.TotalOutBytes,
                snap.TotalInBytes,
                points));
        });

        group.Map("/ws/telemetry", async (HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            if (!http.WebSockets.IsWebSocketRequest)
                return Results.BadRequest(new { error = "WebSocket connection required." });

            using WebSocket ws = await http.WebSockets.AcceptWebSocketAsync();
            byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
            {
                timestampUtc = DateTimeOffset.UtcNow,
                activeConnections = 0,
                activeTransfers = 0,
                memoryBytes = GC.GetTotalMemory(false),
            }));
            await ws.SendAsync(payload, WebSocketMessageType.Text, true, ct);
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Telemetry snapshot sent", ct);
            return Results.Empty;
        });

        // FTP Users
        group.MapGet("/users", async (HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            List<FtpUserEntity> users = await db.FtpUsers.AsNoTracking().Include(u => u.UserGroups).ToListAsync(ct);
            return Results.Ok(users.Select(ToUserDto));
        });

        group.MapPost("/users", async (
            FtpUserUpsertRequest req,
            IValidator<FtpUserUpsertRequest> validator,
            PasswordHasher hasher,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string normalizedHome = req.HomeVirtualPath is null ? "/" : InputSanitizer.TrimText(req.HomeVirtualPath);
            FtpUserUpsertRequest effectiveReq = req with { HomeVirtualPath = normalizedHome };

            var val = await validator.ValidateAsync(effectiveReq, ct);
            if (!val.IsValid)
            {
                string[] errors = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            if (string.IsNullOrEmpty(req.Password))
                return Results.BadRequest(new { error = "新規作成時はパスワード（8文字以上）が必須です。" });

            string username = InputSanitizer.TrimText(req.Username);
            if (await db.FtpUsers.AsNoTracking().AnyAsync(u => u.Username == username, ct))
                return Results.Conflict(new { error = $"ユーザー名 '{username}' は既に存在します。" });

            var resolvedGroupIds = new List<Guid>();
            if (req.GroupIds is not null)
                resolvedGroupIds.AddRange(req.GroupIds);
            if (req.GroupId is { } singleGid && singleGid != Guid.Empty)
                resolvedGroupIds.Add(singleGid);
            if (resolvedGroupIds.Count == 0 && !string.IsNullOrWhiteSpace(req.GroupName))
            {
                string gName = InputSanitizer.TrimText(req.GroupName);
                FtpGroupEntity? existingGroup = await db.FtpGroups.FirstOrDefaultAsync(g => g.Name == gName, ct);
                if (existingGroup is null)
                {
                    existingGroup = new FtpGroupEntity { Id = Guid.CreateVersion7(), Name = gName, IsEnabled = true };
                    db.FtpGroups.Add(existingGroup);
                }
                resolvedGroupIds.Add(existingGroup.Id);
            }

            DateTimeOffset? expiresAt = req.ExpiresAtUtc ?? req.ExpiresAt;
            bool ignoreMaxUsers = req.IgnoreMaxUsersLimit || (req.IgnoreMaxUsers ?? false);
            long effectiveBps = req.BandwidthLimitBps > 0
                ? req.BandwidthLimitBps
                : Math.Max(req.DownloadSpeedLimitKbps, req.UploadSpeedLimitKbps) * 1024L;

            var entity = new FtpUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = username,
                PasswordHash = hasher.HashPassword(req.Password),
                IsEnabled = req.IsEnabled,
                HomeVirtualPath = normalizedHome,
                MaxConcurrentSessions = req.MaxConcurrentSessions,
                MaxConcurrentTransfers = req.MaxConcurrentTransfers,
                BandwidthLimitBps = effectiveBps,
                UserLevel = string.IsNullOrWhiteSpace(req.UserLevel) ? "Normal" : req.UserLevel.Trim(),
                ExpiresAt = expiresAt,
                UploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
                DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
                IgnoreIpCheck = req.IgnoreIpCheck,
                IgnoreMaxUsersLimit = ignoreMaxUsers,
                AllowedIpPatterns = JoinIpPatterns(req.AllowedIpPatterns),
                Memo = req.Memo?.Trim() ?? string.Empty,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            };

            foreach (Guid gid in resolvedGroupIds.Distinct())
            {
                entity.UserGroups.Add(new FtpUserGroupEntity { UserId = entity.Id, GroupId = gid });
            }

            db.FtpUsers.Add(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", GetActorId(http), AuthEndpoints.GetClientIp(http),
                "USER_CREATE", $"ftpuser:{entity.Username}", "Success", "{}"), ct);

            return Results.Created($"/api/v1/users/{entity.Id}", ToUserDto(entity));
        });

        group.MapPut("/users/{id:guid}", async (
            Guid id,
            FtpUserUpsertRequest req,
            IValidator<FtpUserUpsertRequest> validator,
            PasswordHasher hasher,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string normalizedHome = req.HomeVirtualPath is null ? "/" : InputSanitizer.TrimText(req.HomeVirtualPath);
            FtpUserUpsertRequest effectiveReq = req with { HomeVirtualPath = normalizedHome };

            var val = await validator.ValidateAsync(effectiveReq, ct);
            if (!val.IsValid)
            {
                string[] errors = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            FtpUserEntity? entity = await db.FtpUsers.Include(u => u.UserGroups).FirstOrDefaultAsync(u => u.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            entity.Username = InputSanitizer.TrimText(req.Username);
            if (!string.IsNullOrEmpty(req.Password))
                entity.PasswordHash = hasher.HashPassword(req.Password);
            entity.IsEnabled = req.IsEnabled;
            entity.HomeVirtualPath = normalizedHome;
            entity.MaxConcurrentSessions = req.MaxConcurrentSessions;
            entity.MaxConcurrentTransfers = req.MaxConcurrentTransfers;
            entity.BandwidthLimitBps = req.BandwidthLimitBps;
            entity.UserLevel = string.IsNullOrWhiteSpace(req.UserLevel) ? "Normal" : req.UserLevel.Trim();
            entity.ExpiresAt = req.ExpiresAtUtc ?? req.ExpiresAt;
            entity.UploadSpeedLimitKbps = req.UploadSpeedLimitKbps;
            entity.DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps;
            entity.IgnoreIpCheck = req.IgnoreIpCheck;
            entity.IgnoreMaxUsersLimit = req.IgnoreMaxUsersLimit || (req.IgnoreMaxUsers ?? false);
            if (req.AllowedIpPatterns is not null)
                entity.AllowedIpPatterns = JoinIpPatterns(req.AllowedIpPatterns);
            if (req.Memo is not null)
                entity.Memo = req.Memo.Trim();
            if (req.ResetTransferStats)
            {
                entity.UploadedBytes = 0;
                entity.DownloadedBytes = 0;
            }
            if (req.GroupIds is not null)
            {
                entity.UserGroups.Clear();
                foreach (Guid gid in req.GroupIds.Distinct())
                {
                    entity.UserGroups.Add(new FtpUserGroupEntity { UserId = entity.Id, GroupId = gid });
                }
            }
            entity.UpdatedAt = DateTimeOffset.UtcNow;

            await db.SaveChangesAsync(ct);
            return Results.Ok(ToUserDto(entity));
        });

        group.MapPatch("/users/{id:guid}/status", async (
            Guid id,
            FtpUserStatusUpdateRequest req,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            FtpUserEntity? entity = await db.FtpUsers.Include(u => u.UserGroups).FirstOrDefaultAsync(u => u.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            entity.IsEnabled = req.IsEnabled;
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToUserDto(entity));
        });

        group.MapPut("/users/{id:guid}/groups", async (
            Guid id,
            FtpUserGroupsUpdateRequest req,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            FtpUserEntity? entity = await db.FtpUsers.Include(u => u.UserGroups).FirstOrDefaultAsync(u => u.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            entity.UserGroups.Clear();
            foreach (Guid gid in (req.GroupIds ?? []).Distinct())
            {
                entity.UserGroups.Add(new FtpUserGroupEntity { UserId = entity.Id, GroupId = gid });
            }
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToUserDto(entity));
        });

        group.MapPost("/users/{id:guid}/reset-stats", async (
            Guid id,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            FtpUserEntity? entity = await db.FtpUsers.Include(u => u.UserGroups).FirstOrDefaultAsync(u => u.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            entity.UploadedBytes = 0;
            entity.DownloadedBytes = 0;
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToUserDto(entity));
        });

        group.MapDelete("/users/{id:guid}", async (Guid id, JinraiFtpdDbContext db, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            FtpUserEntity? entity = await db.FtpUsers.FirstOrDefaultAsync(u => u.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            db.FtpUsers.Remove(entity);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // FTP Groups
        group.MapGet("/groups", async (HttpContext http, FtpGroupManagementService groupMgmt, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await groupMgmt.ListAsync(ct));
        });

        group.MapPost("/groups", async (
            FtpGroupUpsertRequest req,
            FtpGroupManagementService groupMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<FtpGroupDto> res = await groupMgmt.CreateAsync(req, ct);
            return ToAdminOperationResult(
                res,
                dto => res.StatusCode == StatusCodes.Status200OK
                    ? Results.Ok(dto)
                    : Results.Created($"/api/v1/groups/{dto.Id}", dto));
        });

        group.MapDelete("/groups/{id:guid}", async (
            Guid id,
            FtpGroupManagementService groupMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<bool> res = await groupMgmt.DeleteAsync(id, ct);
            return ToAdminOperationResult(res, _ => Results.NoContent());
        });

        // Auth Providers (built-in local DB auth + external IFtpAuthProvider modules)
        group.MapGet("/auth/providers", (HttpContext http) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            IFtpAuthProviderRegistry? authRegistry = http.RequestServices.GetService<IFtpAuthProviderRegistry>();
            if (authRegistry is not null)
            {
                return Results.Ok(authRegistry.GetProviderDescriptors());
            }

            var descriptors = new List<FtpAuthProviderDescriptor>
            {
                new("local", "ローカル DB 認証", 100),
            };
            foreach (IFtpAuthProvider provider in http.RequestServices.GetServices<IFtpAuthProvider>())
            {
                if (provider is null) continue;
                string id = (provider.ProviderId ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(id) || string.Equals(id, "local", StringComparison.OrdinalIgnoreCase)) continue;
                string name = string.IsNullOrWhiteSpace(provider.DisplayName) ? id : provider.DisplayName.Trim();
                descriptors.Add(new FtpAuthProviderDescriptor(id, name, provider.Priority));
            }

            return Results.Ok(descriptors
                .OrderBy(d => d.Priority)
                .ThenBy(d => d.ProviderId, StringComparer.Ordinal)
                .ToArray());
        });

        // Storage Providers (available providers registered by Core + enabled Modules)
        group.MapGet("/storage/providers", (HttpContext http, IStorageProviderRegistry storageRegistry) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(storageRegistry.GetRegisteredProviders());
        });

        // Mounts (SuperAdmin only for writes)
        group.MapGet("/mounts", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            IStorageProviderRegistry storageRegistry,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            List<MountEntity> mounts = await db.Mounts.AsNoTracking().ToListAsync(ct);
            return Results.Ok(mounts.Select(m => ToMountDto(m, storageRegistry)));
        });

        group.MapPost("/mounts", async (
            MountUpsertRequest req,
            IValidator<MountUpsertRequest> validator,
            IStorageProviderRegistry storageRegistry,
            IAuditLogService audit,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string requestedProviderType = string.IsNullOrWhiteSpace(req.ProviderType)
                ? LocalStorageProviderFactory.LocalProviderType
                : InputSanitizer.TrimText(req.ProviderType);
            storageRegistry.TryGetFactory(requestedProviderType, out IStorageProviderFactory? factory);

            string normalizedVPath = InputSanitizer.TrimText(req.VirtualPath);
            MountEntity? existingMount = await db.Mounts.FirstOrDefaultAsync(m => m.VirtualPath == normalizedVPath, ct);

            string effectiveConfig = ResolveMountPhysicalConfig(req, factory);
            if (factory is not null && existingMount is not null)
            {
                effectiveConfig = factory.MergeMaskedConfig(effectiveConfig, existingMount.ProviderConfigEnc);
            }

            var val = await validator.ValidateAsync(
                req with { ProviderType = requestedProviderType, RootPathOrConfig = effectiveConfig },
                ct);
            if (!val.IsValid)
            {
                string[] errors = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            if (factory is null)
            {
                return Results.BadRequest(new
                {
                    error = $"ストレージプロバイダ '{requestedProviderType}' は登録されていないか、対応モジュールが無効化されています。",
                });
            }

            string canonicalProviderType = factory.ProviderType;
            if (req.CreateDirectoryIfNotExists &&
                string.Equals(canonicalProviderType, LocalStorageProviderFactory.LocalProviderType, StringComparison.OrdinalIgnoreCase))
            {
                if (!TryEnsurePhysicalDirectories(effectiveConfig, out string? dirError))
                {
                    return Results.BadRequest(new { error = dirError });
                }
            }

            string maskedConfig = factory.MaskConfigForDisplay(effectiveConfig);
            if (existingMount is not null)
            {
                existingMount.ProviderType = canonicalProviderType;
                existingMount.ProviderConfigEnc = effectiveConfig;
                existingMount.IsReadOnly = req.IsReadOnly;
                existingMount.IsEnabled = req.IsEnabled;
                existingMount.OwnerUserId = req.OwnerUserId;
                existingMount.OwnerGroupId = req.OwnerGroupId;
                existingMount.OwnerPermissionsMask = req.OwnerPermissionsMask;
                existingMount.GroupPermissionsMask = req.GroupPermissionsMask;
                existingMount.OtherPermissionsMask = req.OtherPermissionsMask;
                existingMount.DiskQuotaKb = req.DiskQuotaKb;
                existingMount.DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps;
                existingMount.UploadSpeedLimitKbps = req.UploadSpeedLimitKbps;
                existingMount.EnforceReadOnCwdAndList = req.EnforceReadOnCwdAndList;
                await db.SaveChangesAsync(ct);

                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "MOUNT_UPDATE",
                    $"mount:{existingMount.VirtualPath}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        mountId = existingMount.Id,
                        virtualPath = existingMount.VirtualPath,
                        providerType = canonicalProviderType,
                        config = maskedConfig,
                        isReadOnly = existingMount.IsReadOnly,
                        isEnabled = existingMount.IsEnabled,
                    })), ct);

                return Results.Ok(ToMountDto(existingMount, storageRegistry));
            }

            var entity = new MountEntity
            {
                Id = Guid.CreateVersion7(),
                VirtualPath = normalizedVPath,
                ProviderType = canonicalProviderType,
                ProviderConfigEnc = effectiveConfig,
                IsReadOnly = req.IsReadOnly,
                IsEnabled = req.IsEnabled,
                OwnerUserId = req.OwnerUserId,
                OwnerGroupId = req.OwnerGroupId,
                OwnerPermissionsMask = req.OwnerPermissionsMask,
                GroupPermissionsMask = req.GroupPermissionsMask,
                OtherPermissionsMask = req.OtherPermissionsMask,
                DiskQuotaKb = req.DiskQuotaKb,
                DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
                UploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
                EnforceReadOnCwdAndList = req.EnforceReadOnCwdAndList,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.Mounts.Add(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "MOUNT_CREATE",
                $"mount:{entity.VirtualPath}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    mountId = entity.Id,
                    virtualPath = entity.VirtualPath,
                    providerType = canonicalProviderType,
                    config = maskedConfig,
                    isReadOnly = entity.IsReadOnly,
                    isEnabled = entity.IsEnabled,
                })), ct);

            return Results.Created($"/api/v1/mounts/{entity.Id}", ToMountDto(entity, storageRegistry));
        });

        group.MapPut("/mounts/{id:guid}", async (
            Guid id,
            MountUpsertRequest req,
            IValidator<MountUpsertRequest> validator,
            IStorageProviderRegistry storageRegistry,
            IAuditLogService audit,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string requestedProviderType = string.IsNullOrWhiteSpace(req.ProviderType)
                ? LocalStorageProviderFactory.LocalProviderType
                : InputSanitizer.TrimText(req.ProviderType);
            storageRegistry.TryGetFactory(requestedProviderType, out IStorageProviderFactory? factory);

            string normalizedVPath = InputSanitizer.TrimText(req.VirtualPath);
            MountEntity? existingMount = await db.Mounts.FirstOrDefaultAsync(m => m.VirtualPath == normalizedVPath, ct);
            MountEntity? targetForMerge = existingMount ?? await db.Mounts.FirstOrDefaultAsync(m => m.Id == id, ct);

            string effectiveConfig = ResolveMountPhysicalConfig(req, factory);
            if (factory is not null && targetForMerge is not null)
            {
                effectiveConfig = factory.MergeMaskedConfig(effectiveConfig, targetForMerge.ProviderConfigEnc);
            }

            var val = await validator.ValidateAsync(
                req with { ProviderType = requestedProviderType, RootPathOrConfig = effectiveConfig },
                ct);
            if (!val.IsValid)
            {
                string[] errors = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            if (factory is null)
            {
                return Results.BadRequest(new
                {
                    error = $"ストレージプロバイダ '{requestedProviderType}' は登録されていないか、対応モジュールが無効化されています。",
                });
            }

            string canonicalProviderType = factory.ProviderType;
            if (req.CreateDirectoryIfNotExists &&
                string.Equals(canonicalProviderType, LocalStorageProviderFactory.LocalProviderType, StringComparison.OrdinalIgnoreCase))
            {
                if (!TryEnsurePhysicalDirectories(effectiveConfig, out string? dirError))
                {
                    return Results.BadRequest(new { error = dirError });
                }
            }

            string maskedConfig = factory.MaskConfigForDisplay(effectiveConfig);
            if (existingMount is not null)
            {
                existingMount.ProviderType = canonicalProviderType;
                existingMount.ProviderConfigEnc = effectiveConfig;
                existingMount.IsReadOnly = req.IsReadOnly;
                existingMount.IsEnabled = req.IsEnabled;
                existingMount.OwnerUserId = req.OwnerUserId;
                existingMount.OwnerGroupId = req.OwnerGroupId;
                existingMount.OwnerPermissionsMask = req.OwnerPermissionsMask;
                existingMount.GroupPermissionsMask = req.GroupPermissionsMask;
                existingMount.OtherPermissionsMask = req.OtherPermissionsMask;
                existingMount.DiskQuotaKb = req.DiskQuotaKb;
                existingMount.DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps;
                existingMount.UploadSpeedLimitKbps = req.UploadSpeedLimitKbps;
                existingMount.EnforceReadOnCwdAndList = req.EnforceReadOnCwdAndList;
                await db.SaveChangesAsync(ct);

                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "MOUNT_UPDATE",
                    $"mount:{existingMount.VirtualPath}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        mountId = existingMount.Id,
                        virtualPath = existingMount.VirtualPath,
                        providerType = canonicalProviderType,
                        config = maskedConfig,
                        isReadOnly = existingMount.IsReadOnly,
                        isEnabled = existingMount.IsEnabled,
                    })), ct);

                return Results.Ok(ToMountDto(existingMount, storageRegistry));
            }

            MountEntity? entity = await db.Mounts.FirstOrDefaultAsync(m => m.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            entity.VirtualPath = normalizedVPath;
            entity.ProviderType = canonicalProviderType;
            entity.ProviderConfigEnc = effectiveConfig;
            entity.IsReadOnly = req.IsReadOnly;
            entity.IsEnabled = req.IsEnabled;
            entity.OwnerUserId = req.OwnerUserId;
            entity.OwnerGroupId = req.OwnerGroupId;
            entity.OwnerPermissionsMask = req.OwnerPermissionsMask;
            entity.GroupPermissionsMask = req.GroupPermissionsMask;
            entity.OtherPermissionsMask = req.OtherPermissionsMask;
            entity.DiskQuotaKb = req.DiskQuotaKb;
            entity.DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps;
            entity.UploadSpeedLimitKbps = req.UploadSpeedLimitKbps;
            entity.EnforceReadOnCwdAndList = req.EnforceReadOnCwdAndList;
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "MOUNT_UPDATE",
                $"mount:{entity.VirtualPath}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    mountId = entity.Id,
                    virtualPath = entity.VirtualPath,
                    providerType = canonicalProviderType,
                    config = maskedConfig,
                    isReadOnly = entity.IsReadOnly,
                    isEnabled = entity.IsEnabled,
                })), ct);

            return Results.Ok(ToMountDto(entity, storageRegistry));
        });

        group.MapPost("/mounts/test-connection", async (
            MountTestRequest req,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await vfsAclMgmt.TestMountConnectionAsync(req, ct));
        });

        group.MapDelete("/mounts/{id:guid}", async (Guid id, JinraiFtpdDbContext db, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            MountEntity? entity = await db.Mounts.FirstOrDefaultAsync(m => m.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            db.Mounts.Remove(entity);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // ACLs & Quotas
        group.MapGet("/acls", async (HttpContext http, VfsAclManagementService vfsAclMgmt, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await vfsAclMgmt.ListAsync(ct));
        });

        group.MapPost("/acls", async (
            AclUpsertRequest req,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AclEntryDto> res = await vfsAclMgmt.CreateAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                allowOverwrite: false,
                ct);
            return ToAdminOperationResult(res, dto => Results.Created($"/api/v1/acls/{dto.Id}", dto));
        });

        group.MapPut("/acls", async (
            AclUpsertRequest req,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AclEntryDto> res = await vfsAclMgmt.CreateAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                allowOverwrite: !req.FailOnDuplicate,
                ct);
            return ToAdminOperationResult(
                res,
                dto => res.StatusCode == StatusCodes.Status200OK
                    ? Results.Ok(dto)
                    : Results.Created($"/api/v1/acls/{dto.Id}", dto));
        });

        group.MapPut("/acls/{id:guid}", async (
            Guid id,
            AclUpsertRequest req,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AclEntryDto> res = await vfsAclMgmt.UpdateAsync(
                id,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapDelete("/acls/{id:guid}", async (
            Guid id,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<bool> res = await vfsAclMgmt.DeleteAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, _ => Results.NoContent());
        });

        group.MapGet("/quotas", async (HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            List<QuotaEntity> quotas = await db.Quotas
                .AsNoTracking()
                .OrderByDescending(q => q.UpdatedAt)
                .ToListAsync(ct);
            return Results.Ok(quotas.Select(q => new QuotaDto(
                q.Id,
                q.PrincipalType,
                q.PrincipalId,
                q.MountId,
                q.MaxBytes,
                q.UsedBytesCached,
                q.ReservedBytes,
                q.UpdatedAt)));
        });

        group.MapPut("/quotas", async (QuotaUpsertRequest req, JinraiFtpdDbContext db, IAuditLogService audit, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string rawType = InputSanitizer.TrimText(req.PrincipalType);
            string? normalizedType = rawType.ToUpperInvariant() switch
            {
                "USER" => "User",
                "GROUP" => "Group",
                _ => null,
            };
            if (normalizedType is null)
                return Results.BadRequest(new { error = "対象種別 (principalType) は User または Group を指定してください。" });
            if (req.PrincipalId == Guid.Empty)
                return Results.BadRequest(new { error = "有効な対象 (principalId) を選択してください。" });
            if (req.MaxBytes < 0)
                return Results.BadRequest(new { error = "上限バイト数 (maxBytes) は 0 以上を指定してください。" });

            QuotaEntity? existing = await db.Quotas
                .FirstOrDefaultAsync(q =>
                    q.PrincipalType == normalizedType
                    && q.PrincipalId == req.PrincipalId
                    && q.MountId == req.MountId, ct);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            QuotaEntity entity;
            if (existing is not null)
            {
                existing.MaxBytes = req.MaxBytes;
                existing.UpdatedAt = now;
                entity = existing;
            }
            else
            {
                entity = new QuotaEntity
                {
                    Id = Guid.CreateVersion7(),
                    PrincipalType = normalizedType,
                    PrincipalId = req.PrincipalId,
                    MountId = req.MountId,
                    MaxBytes = req.MaxBytes,
                    UpdatedAt = now,
                };
                db.Quotas.Add(entity);
            }

            await db.SaveChangesAsync(ct);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "QUOTA_UPSERT",
                $"{normalizedType}:{req.PrincipalId}",
                "Success",
                $"{{\"maxBytes\":{entity.MaxBytes}}}"), ct);

            return Results.Ok(new QuotaDto(
                entity.Id,
                entity.PrincipalType,
                entity.PrincipalId,
                entity.MountId,
                entity.MaxBytes,
                entity.UsedBytesCached,
                entity.ReservedBytes,
                entity.UpdatedAt));
        });

        group.MapDelete("/quotas/{id:guid}", async (Guid id, JinraiFtpdDbContext db, IAuditLogService audit, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            QuotaEntity? entity = await db.Quotas.FirstOrDefaultAsync(q => q.Id == id, ct);
            if (entity is null)
                return Results.NotFound(new { error = "指定された Quota 設定が見つかりません。" });

            string target = $"{entity.PrincipalType}:{entity.PrincipalId}";
            db.Quotas.Remove(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "QUOTA_DELETE",
                target,
                "Success",
                $"{{\"quotaId\":\"{id:D}\"}}"), ct);

            return Results.NoContent();
        });

        // Network local NIC addresses (for SCR-040 custom bind IP selection)
        group.MapGet("/network/local-addresses", (
            HttpContext http,
            INetworkInterfaceAddressProvider addressProvider) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(addressProvider.GetLocalAddresses());
        });

        // Settings
        group.MapGet("/settings", async (HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string currentClientIp = ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress);
            SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
            if (setting is null)
            {
                return Results.Ok(ToServerSettingsDto(CreateDefaultSettingsRequest(), 1, false, currentClientIp));
            }

            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(setting.Value);
            return parsed is null
                ? Results.Ok(ToServerSettingsDto(CreateDefaultSettingsRequest(), setting.Generation, false, currentClientIp))
                : Results.Ok(ToServerSettingsDto(NormalizeSettingsRequest(parsed), setting.Generation, false, currentClientIp));
        });

        group.MapPut("/settings", async (
            ServerSettingsUpdateRequest req,
            IValidator<ServerSettingsUpdateRequest> validator,
            ManagementAccessControlService accessControl,
            AccountLockoutPolicyService lockoutPolicy,
            CertificateSecretProtector secretProtector,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            var val = await validator.ValidateAsync(req, ct);
            if (!val.IsValid)
            {
                string[] errorList = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errorList), errors = errorList });
            }

            ServerSettingsUpdateRequest normalized = NormalizeSettingsRequest(req);
            IReadOnlyList<string> nextAllowedClients = normalized.ManagementAllowedClients ?? ManagementAccessControlService.DefaultAllowedClients;
            bool nextAlwaysLocal = normalized.ManagementAlwaysAllowLocalhost ?? true;

            if (http.Connection.RemoteIpAddress is not null
                && !await accessControl.IsAllowedAgainstAsync(http.Connection.RemoteIpAddress, nextAllowedClients, nextAlwaysLocal, ct))
            {
                return Results.BadRequest(new { error = "現在の接続元 IP が許可リストに含まれていないため保存できません。" });
            }

            SettingEntity? setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
            ServerSettingsUpdateRequest previousNorm = CreateDefaultSettingsRequest();
            if (setting is not null)
            {
                try
                {
                    ServerSettingsUpdateRequest? prevParsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(setting.Value);
                    if (prevParsed is not null)
                    {
                        previousNorm = NormalizeSettingsRequest(prevParsed);
                    }
                }
                catch
                {
                    // Compare against defaults if existing JSON cannot be parsed
                }
            }

            string? nextSmtpPasswordEnc = !string.IsNullOrEmpty(req.NotificationSmtpPassword)
                ? secretProtector.Protect(req.NotificationSmtpPassword)
                : previousNorm.NotificationSmtpPasswordEnc;
            normalized = normalized with
            {
                NotificationSmtpPassword = null,
                NotificationSmtpPasswordEnc = nextSmtpPasswordEnc,
            };

            IReadOnlyList<string> prevAddrs = previousNorm.ManagementBindAddresses ?? DefaultManagementBindAddresses;
            IReadOnlyList<string> nextAddrs = normalized.ManagementBindAddresses ?? DefaultManagementBindAddresses;
            int prevMgmtPort = previousNorm.ManagementPort ?? previousNorm.ManagementHttpsPort;
            int nextMgmtPort = normalized.ManagementPort ?? normalized.ManagementHttpsPort;
            bool managementEndpointChanged =
                prevMgmtPort != nextMgmtPort
                || !prevAddrs.SequenceEqual(nextAddrs, StringComparer.OrdinalIgnoreCase);

            string json = JsonSerializer.Serialize(normalized);
            if (setting is null)
            {
                setting = new SettingEntity { Key = "ftp.settings", Value = json, Generation = 1, RequiresRestart = managementEndpointChanged };
                db.Settings.Add(setting);
            }
            else
            {
                setting.Value = json;
                setting.Generation++;
                setting.RequiresRestart = managementEndpointChanged;
            }

            await db.SaveChangesAsync(ct);
            accessControl.UpdatePolicy(nextAllowedClients, nextAlwaysLocal);
            lockoutPolicy.Update(
                normalized.AdminLockoutEnabled ?? true,
                normalized.AdminMaxFailedAttempts ?? 5,
                normalized.AdminLockoutDurationHours ?? 0,
                normalized.FtpLockoutEnabled ?? true,
                normalized.FtpMaxFailedAttempts ?? 5,
                normalized.FtpLockoutDurationHours ?? 0);

            var sessionSvc = http.RequestServices.GetService<ManagementSessionService>();
            if (sessionSvc is not null)
            {
                sessionSvc.ConfigureSessionTimeout(normalized.AdminSessionTimeoutSeconds);
                sessionSvc.ConfigureConcurrentSessionPolicy(normalized.AdminConcurrentSessionPolicy);
            }

            var telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            if (telemetry is not null)
            {
                var runtimeInfo = http.RequestServices.GetService<ManagementHostRuntimeInfo>();
                string resolvedLogDir = ResolveEffectiveLogDirectory(normalized.LogDirectory, runtimeInfo);
                telemetry.ConfigureFileLogging(
                    normalized.EnableFileLogging,
                    resolvedLogDir,
                    normalized.FileLogLevel,
                    normalized.MaxLogFileSizeMb,
                    normalized.LogRetentionDays,
                    normalized.LogCompressArchive ?? true);
                telemetry.AppendLog(
                    JinraiFtpdLogLevel.Notice,
                    "SETTINGS",
                    $"Server settings updated by {GetActorId(http)} (Generation={setting.Generation}, FileLogLevel={normalized.FileLogLevel}, LogRetentionDays={normalized.LogRetentionDays}, LogCompressArchive={normalized.LogCompressArchive}, AdminSessionTimeoutSeconds={normalized.AdminSessionTimeoutSeconds}, MgmtPort={nextMgmtPort}, MgmtBind=[{string.Join(", ", nextAddrs)}]).");
            }

            var notifier = http.RequestServices.GetService<IServerSettingsRuntimeNotifier>();
            if (notifier is not null)
            {
                await notifier.NotifySettingsUpdatedAsync(BuildRuntimeSnapshot(normalized, setting.Generation), ct);
            }

            INotificationService? notificationService = http.RequestServices.GetService<INotificationService>();
            notificationService?.UpdateConfiguration(ExtractNotificationConfiguration(json, secretProtector));

            IIpBlockService? ipBlockService = http.RequestServices.GetService<IIpBlockService>();
            ipBlockService?.UpdatePolicy(ExtractIpBlockPolicy(json));

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", GetActorId(http), AuthEndpoints.GetClientIp(http),
                "SETTINGS_UPDATE", "ftp.settings", "Success", $"{{\"generation\":{setting.Generation}}}"), ct);

            return Results.Ok(ToServerSettingsDto(
                normalized,
                setting.Generation,
                managementEndpointChanged,
                ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress)));
        });

        group.MapPost("/settings/notifications/test-webhook", async (
            NotificationWebhookTestRequest req,
            JinraiFtpdDbContext db,
            INotificationService notifications,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string serverName = await ResolveCurrentServerNameAsync(db, ct);
            NotificationDispatchResult result = await notifications.SendTestWebhookAsync(
                new NotificationWebhookTestSettings(req.WebhookType, req.WebhookUrl),
                serverName,
                ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "NOTIFICATION_TEST_WEBHOOK",
                NotificationWebhookTypes.Normalize(req.WebhookType),
                result.Success ? "Success" : "Failure",
                "{}"), ct);

            if (!result.Success)
            {
                return Results.BadRequest(new { error = result.Message });
            }

            return Results.Ok(new NotificationTestResponse(true, result.Message));
        });

        group.MapPost("/settings/notifications/test-email", async (
            NotificationEmailTestRequest req,
            JinraiFtpdDbContext db,
            CertificateSecretProtector secretProtector,
            INotificationService notifications,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string serverName = await ResolveCurrentServerNameAsync(db, ct);
            string? effectivePassword = req.SmtpPassword;
            if (string.IsNullOrEmpty(effectivePassword))
            {
                SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
                if (setting is not null)
                {
                    NotificationRuntimeConfiguration savedCfg = ExtractNotificationConfiguration(setting.Value, secretProtector);
                    effectivePassword = savedCfg.SmtpPassword;
                }
            }

            NotificationDispatchResult result = await notifications.SendTestEmailAsync(
                new NotificationEmailTestSettings(
                    req.SmtpHost,
                    req.SmtpPort,
                    req.SmtpSecurity,
                    req.SmtpUsername,
                    effectivePassword,
                    req.FromAddress,
                    req.ToAddresses),
                serverName,
                ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "NOTIFICATION_TEST_EMAIL",
                req.SmtpHost?.Trim() ?? string.Empty,
                result.Success ? "Success" : "Failure",
                "{}"), ct);

            if (!result.Success)
            {
                return Results.BadRequest(new { error = result.Message });
            }

            return Results.Ok(new NotificationTestResponse(true, result.Message));
        });

        // Security: Automatic / Manual IP Blocking (SCR-040 Section 9)
        group.MapGet("/security/ip-blocks", async (
            IIpBlockService ipBlockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            IReadOnlyList<IpBlockEntry> list = await ipBlockService.GetActiveBlocksAsync(ct);
            IpBlockItemDto[] dto = list
                .Select(x => new IpBlockItemDto(
                    x.Id,
                    x.IpAddress,
                    x.BlockType,
                    x.Source,
                    x.Reason,
                    x.FailureCount,
                    x.BlockedAtUtc,
                    x.ExpiresAtUtc))
                .ToArray();
            return Results.Ok(dto);
        });

        group.MapPost("/security/ip-blocks", async (
            IpBlockCreateRequest req,
            IIpBlockService ipBlockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string clientIp = AuthEndpoints.GetClientIp(http);
            IpBlockMutationResult res = await ipBlockService.AddManualBlockAsync(
                req.IpAddress,
                req.Reason,
                req.DurationMinutes,
                GetActorId(http),
                clientIp,
                ct);

            if (!res.Success || res.Entry is null)
            {
                return Results.BadRequest(new { error = res.Message });
            }

            IpBlockEntry e = res.Entry;
            return Results.Created(
                $"/api/v1/security/ip-blocks/{Uri.EscapeDataString(e.IpAddress)}",
                new
                {
                    message = res.Message,
                    item = new IpBlockItemDto(
                        e.Id,
                        e.IpAddress,
                        e.BlockType,
                        e.Source,
                        e.Reason,
                        e.FailureCount,
                        e.BlockedAtUtc,
                        e.ExpiresAtUtc),
                });
        });

        group.MapDelete("/security/ip-blocks/{*ip}", async (
            string ip,
            IIpBlockService ipBlockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string decodedIp = Uri.UnescapeDataString(ip ?? string.Empty);
            IpBlockMutationResult res = await ipBlockService.RemoveBlockAsync(
                decodedIp,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            if (!res.Success)
            {
                return res.StatusCode == StatusCodes.Status404NotFound
                    ? Results.NotFound(new { error = res.Message })
                    : Results.BadRequest(new { error = res.Message });
            }

            return Results.Ok(new { message = res.Message, ipAddress = decodedIp });
        });

        group.MapDelete("/security/ip-blocks", async (
            IIpBlockService ipBlockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            int count = await ipBlockService.ClearAllBlocksAsync(
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            return Results.Ok(new IpBlockClearResponse(
                count,
                count == 0
                    ? "現在ブロック中の IP アドレスはありません。"
                    : $"{count} 件の IP ブロックをすべて解除しました。"));
        });

        // Session / Transfer / GC Control
        group.MapPost("/sessions/{id}/disconnect", async (string id, IAuditLogService audit, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            ISessionManager? sessionManager = http.RequestServices.GetService<ISessionManager>();
            ISessionKickNotifier? kickNotifier = http.RequestServices.GetService<ISessionKickNotifier>();
            IDashboardTelemetryService? telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();

            ActiveSession? removed = sessionManager?.CloseSessionByToken(id);
            string engineId = removed?.EngineId ?? "engine-01";
            if (kickNotifier is not null)
            {
                await kickNotifier.DisconnectSessionAsync(engineId, id, "Disconnected by administrator", ct);
            }
            telemetry?.RecordSessionClosed(id, "Kicked by administrator");

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", GetActorId(http), AuthEndpoints.GetClientIp(http),
                "SESSION_FORCE_DISCONNECT", $"session:{id}", "Success", "{}"), ct);
            return Results.Ok(new { disconnected = true, sessionId = id });
        });

        group.MapPost("/transfers/{id}/cancel", async (string id, IAuditLogService audit, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", GetActorId(http), AuthEndpoints.GetClientIp(http),
                "TRANSFER_CANCEL", $"transfer:{id}", "Success", "{}"), ct);
            return Results.Ok(new { cancelled = true, transferId = id });
        });

        group.MapPost("/maintenance/gc-temp", async (HttpContext http, TempFileGarbageCollectorService? gc, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            TempFileGcCycleResult res = gc is not null
                ? await gc.RunGarbageCollectionCycleDetailedAsync(ct)
                : new TempFileGcCycleResult(0, 0, DateTimeOffset.UtcNow);
            return Results.Ok(new TempGcRunResponse(res.DeletedFiles, res.FreedBytes, res.ExecutedAtUtc));
        });

        // Certificates (Private key is never returned; SuperAdmin only)
        group.MapGet("/certificates", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                CertificatesOverviewResponse overview = await orchestrator.BuildOverviewWithReconcileAsync(
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "list",
                    ct);
                return Results.Ok(overview.Items);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "証明書一覧の取得中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapGet("/certificates/overview", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                CertificatesOverviewResponse overview = await orchestrator.BuildOverviewWithReconcileAsync(
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "overview",
                    ct);
                return Results.Ok(overview);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "証明書概要情報の取得中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/reconcile", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                CertificatesOverviewResponse overview = await orchestrator.BuildOverviewWithReconcileAsync(
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "reconcile",
                    ct);
                return Results.Ok(overview);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "証明書の整合性チェック中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/preview", (
            CertificatePreviewRequest req,
            HttpContext http,
            TimeProvider timeProvider) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            CertificateMetadataPreview? meta = TlsCertificateHelper.ParseCertificatePem(req.CertPem);
            if (meta is null)
            {
                return Results.Ok(new CertificatePreviewResponse(
                    IsValid: false,
                    ErrorMessage: "有効な PEM 形式の証明書として読み込めませんでした。",
                    Subject: string.Empty,
                    Issuer: string.Empty,
                    Domains: [],
                    NotBeforeUtc: null,
                    NotAfterUtc: null,
                    RemainingDays: 0,
                    Thumbprint: string.Empty,
                    KeyMatched: null));
            }

            bool? keyMatched = null;
            string? keyError = null;
            if (!string.IsNullOrWhiteSpace(req.PrivateKeyPem))
            {
                (bool matched, string? errMsg, _) = TlsCertificateHelper.VerifyCertificateAndKeyMatch(req.CertPem, req.PrivateKeyPem);
                keyMatched = matched;
                keyError = errMsg;
            }

            int remaining = TlsCertificateHelper.CalculateRemainingDays(meta.NotAfterUtc, timeProvider.GetUtcNow());
            return Results.Ok(new CertificatePreviewResponse(
                IsValid: true,
                ErrorMessage: keyError,
                Subject: meta.Subject,
                Issuer: meta.Issuer,
                Domains: meta.Domains,
                NotBeforeUtc: meta.NotBeforeUtc,
                NotAfterUtc: meta.NotAfterUtc,
                RemainingDays: remaining,
                Thumbprint: meta.Thumbprint,
                KeyMatched: keyMatched));
        });

        group.MapPost("/certificates", async (
            CertificateUploadRequest req,
            IValidator<CertificateUploadRequest> validator,
            JinraiFtpdDbContext db,
            CertificateSecretProtector protector,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            var val = await validator.ValidateAsync(req, ct);
            if (!val.IsValid)
            {
                string[] errors = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            string certPem = req.CertPem?.Trim() ?? string.Empty;
            string keyPem = req.PrivateKeyPem?.Trim() ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(req.PfxBase64))
            {
                try
                {
                    byte[] pfxBytes = Convert.FromBase64String(req.PfxBase64.Trim());
                    using System.Security.Cryptography.X509Certificates.X509Certificate2 cert =
                        System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                            pfxBytes,
                            req.PfxPassword,
                            System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable);

                    certPem = cert.ExportCertificatePem();
                    using System.Security.Cryptography.AsymmetricAlgorithm? asym =
                        (System.Security.Cryptography.AsymmetricAlgorithm?)
                        System.Security.Cryptography.X509Certificates.RSACertificateExtensions.GetRSAPrivateKey(cert)
                        ?? System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions.GetECDsaPrivateKey(cert);
                    if (asym is null)
                    {
                        return Results.BadRequest(new { error = "PFX に秘密鍵が含まれていません。" });
                    }
                    keyPem = asym.ExportPkcs8PrivateKeyPem();
                }
                catch (Exception)
                {
                    return Results.BadRequest(new { error = "PFX 証明書の読み込みに失敗しました。パスワードまたは形式を確認してください。" });
                }
            }

            (bool pairOk, string? pairErr, CertificateMetadataPreview? meta) =
                TlsCertificateHelper.VerifyCertificateAndKeyMatch(certPem, keyPem);
            if (!pairOk || meta is null)
            {
                return Results.BadRequest(new { error = pairErr ?? "証明書または秘密鍵の形式が不正です。" });
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            string usage = InputSanitizer.TrimText(req.Usage);
            var entity = new CertificateEntity
            {
                Id = Guid.CreateVersion7(),
                Name = InputSanitizer.TrimText(req.Name),
                Usage = usage,
                CertPem = certPem,
                PrivateKeyEnc = protector.Protect(keyPem),
                NotBeforeUtc = meta.NotBeforeUtc,
                NotAfter = meta.NotAfterUtc,
                Issuer = meta.Issuer,
                Subject = meta.Subject,
                Thumbprint = meta.Thumbprint,
                DomainsJson = JsonSerializer.Serialize(meta.Domains),
                SourceType = "Manual",
                AutoRenewEnabled = false,
                RenewBeforeDays = 30,
                IsActive = req.IsActive,
                Status = req.IsActive ? "Active" : (meta.NotAfterUtc <= now ? "Expired" : "Inactive"),
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };

            if (req.IsActive)
            {
                await orchestrator.SetActiveFlagsExclusiveAsync(db, entity, usage, keyPem, ct);
            }
            else
            {
                db.Certificates.Add(entity);
                await db.SaveChangesAsync(ct);
            }

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "CERT_IMPORT",
                    $"cert:{entity.Id}",
                    "Success",
                    JsonSerializer.Serialize(new { entity.Name, usage, domains = meta.Domains, req.IsActive })),
                ct);

            CertificateDetailDto dto = AcmeCertificateOrchestrator.ToDetailDto(entity, now);
            return Results.Created($"/api/v1/certificates/{entity.Id}", dto);
        });

        group.MapPost("/certificates/{id:guid}/apply", async (
            Guid id,
            CertificateApplyRequest req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                AcmeOperationOutcome<CertificateDetailDto> outcome = await orchestrator.ApplyCertificateAsync(
                    id,
                    req.Usage,
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    ct);

                return outcome.IsSuccess
                    ? Results.Ok(outcome.Data)
                    : ToAcmeErrorResult(outcome.StatusCode, outcome.ErrorMessage, outcome.ErrorDetails);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "証明書の適用処理中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/acme/order", async (
            AcmeOrderRequest req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            AcmeVerificationProgressService progressService,
            IServiceScopeFactory scopeFactory,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                IReadOnlyList<string> normalizedDomains = (req.Domains ?? [])
                    .Select(d => d.Trim().ToLowerInvariant())
                    .Where(d => !string.IsNullOrWhiteSpace(d))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                int renewDays = req.RenewBeforeDays is >= 1 and <= 90 ? req.RenewBeforeDays : 30;
                AcmeValidationResult val = TlsCertificateHelper.ValidateAcmeOrderRequest(
                    req.AcmeProvider,
                    req.CustomDirectoryUrl,
                    req.Email,
                    req.EabKid,
                    req.EabHmacKey,
                    normalizedDomains,
                    req.Usage,
                    req.ChallengeType,
                    req.ChallengeConfig ?? new AcmeChallengeConfigModel(),
                    renewDays);
                if (!val.IsValid)
                {
                    return ToAcmeErrorResult(StatusCodes.Status400BadRequest, string.Join(" / ", val.Errors), null);
                }

                if (string.Equals(req.ChallengeType?.Trim(), "Dns01Manual", StringComparison.Ordinal))
                {
                    AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.OrderOrIssueAsync(
                        req,
                        db,
                        audit,
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        ct);

                    return outcome.IsSuccess && outcome.Data is not null
                        ? Results.Json(outcome.Data, statusCode: outcome.StatusCode)
                        : ToAcmeErrorResult(outcome.StatusCode, outcome.ErrorMessage, outcome.ErrorDetails);
                }

                string actorId = GetActorId(http);
                string sourceIp = AuthEndpoints.GetClientIp(http);
                (_, AcmeVerificationProgressResponse progress) = progressService.StartOrAttachJob(
                    "AcmeOrder",
                    certificateId: null,
                    normalizedDomains.FirstOrDefault(),
                    expectedTxtRecordName: null,
                    expectedTxtValue: null,
                    AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
                    async (reporter, jobCt) =>
                    {
                        using IServiceScope scope = scopeFactory.CreateScope();
                        JinraiFtpdDbContext jobDb = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                        IAuditLogService jobAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                        AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.OrderOrIssueAsync(
                            req,
                            jobDb,
                            jobAudit,
                            actorId,
                            sourceIp,
                            jobCt,
                            reporter);
                        return new AcmeBackgroundJobResult(
                            outcome.IsSuccess,
                            outcome.Data?.Message ?? outcome.ErrorMessage,
                            outcome.ErrorDetails,
                            outcome.Data?.Certificate.Id);
                    });

                return Results.Json(progress, statusCode: StatusCodes.Status202Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "ACME 証明書取得処理中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/zerossl/eab", async (
            ZeroSslEabFetchRequest req,
            JinraiFtpdDbContext db,
            ZeroSslEabService zeroSslEab,
            AcmeWizardDraftService draftService,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                ZeroSslEabFetchResult result = await zeroSslEab.FetchEabAsync(req, ct);
                if (result.IsSuccess && result.Data is not null)
                {
                    await draftService.SaveReusableZeroSslEabAsync(db, result.Data.EabKid, result.Data.EabHmacKey, ct);
                }

                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        "Admin",
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        "CERT_ZEROSSL_EAB_FETCH",
                        "zerossl:eab",
                        result.IsSuccess ? "Success" : "Failure",
                        JsonSerializer.Serialize(new { mode = result.NormalizedMode, statusCode = result.StatusCode })),
                    ct);

                return result.IsSuccess && result.Data is not null
                    ? Results.Ok(result.Data)
                    : ToAcmeErrorResult(result.StatusCode, result.ErrorMessage ?? "ZeroSSL EAB の取得に失敗しました。", null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "ZeroSSL EAB の自動取得中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapGet("/certificates/acme/wizard-draft", async (
            JinraiFtpdDbContext db,
            AcmeWizardDraftService draftService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                AcmeWizardDraftResponse draft = await draftService.GetDraftAsync(db, ct);
                return Results.Ok(draft);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ウィザードドラフトの取得中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPut("/certificates/acme/wizard-draft", async (
            AcmeWizardDraftUpsertRequest req,
            JinraiFtpdDbContext db,
            AcmeWizardDraftService draftService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                AcmeWizardDraftSaveResponse saved = await draftService.UpsertDraftAsync(db, req, ct);
                return Results.Ok(saved);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ウィザードドラフトの保存中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapDelete("/certificates/acme/wizard-draft", async (
            JinraiFtpdDbContext db,
            AcmeWizardDraftService draftService,
            AcmeVerificationProgressService progressService,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                bool progressCleared = progressService.ClearAndCancelIfRunning();
                bool cleared = await draftService.AbortDraftAsync(
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    ct);

                return Results.Ok(new { aborted = true, cleared, progressCleared });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ウィザードの中止処理中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapGet("/certificates/acme/verification-progress", (
            Guid? certificateId,
            AcmeVerificationProgressService progressService,
            HttpContext http) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                return Results.Ok(progressService.GetProgress(certificateId));
            }
            catch (Exception ex)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ACME 検証進捗情報の取得中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapDelete("/certificates/acme/verification-progress", (
            Guid? certificateId,
            AcmeVerificationProgressService progressService,
            HttpContext http) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                bool cleared = progressService.ClearAndCancelIfRunning(certificateId);
                return Results.Ok(new { cleared, progress = progressService.GetProgress(certificateId) });
            }
            catch (Exception ex)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ACME 検証進捗情報のクリア中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/acme/recheck", async (
            Guid id,
            AcmeCompleteDnsRequest? req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            AcmeVerificationProgressService progressService,
            IServiceScopeFactory scopeFactory,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                (bool canStart, int errStatus, AcmeOperationErrorResponse? errDetails, string? targetDomain, string? txtName, string? txtVal) =
                    await orchestrator.ValidateDns01PendingForStartAsync(id, db, ct);
                if (!canStart)
                {
                    return ToAcmeErrorResult(errStatus, errDetails?.Message, errDetails);
                }

                bool applyImmediately = req?.ApplyImmediately ?? true;
                string actorId = GetActorId(http);
                string sourceIp = AuthEndpoints.GetClientIp(http);
                (_, AcmeVerificationProgressResponse progress) = progressService.StartOrAttachJob(
                    "AcmeRecheck",
                    id,
                    targetDomain,
                    txtName,
                    txtVal,
                    AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
                    async (reporter, jobCt) =>
                    {
                        using IServiceScope scope = scopeFactory.CreateScope();
                        JinraiFtpdDbContext jobDb = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                        IAuditLogService jobAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                        AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.RecheckPendingAsync(
                            id,
                            applyImmediately,
                            jobDb,
                            jobAudit,
                            actorId,
                            sourceIp,
                            jobCt,
                            reporter);
                        return new AcmeBackgroundJobResult(
                            outcome.IsSuccess,
                            outcome.Data?.Message ?? outcome.ErrorMessage,
                            outcome.ErrorDetails,
                            outcome.Data?.Certificate.Id ?? id);
                    });

                return Results.Json(progress, statusCode: StatusCodes.Status202Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "認証状況の再確認ジョブ開始中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/acme/complete", async (
            Guid id,
            AcmeCompleteDnsRequest? req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            AcmeVerificationProgressService progressService,
            IServiceScopeFactory scopeFactory,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                (bool canStart, int errStatus, AcmeOperationErrorResponse? errDetails, string? targetDomain, string? txtName, string? txtVal) =
                    await orchestrator.ValidateDns01PendingForStartAsync(id, db, ct);
                if (!canStart)
                {
                    return ToAcmeErrorResult(errStatus, errDetails?.Message, errDetails);
                }

                bool applyImmediately = req?.ApplyImmediately ?? true;
                string actorId = GetActorId(http);
                string sourceIp = AuthEndpoints.GetClientIp(http);
                (_, AcmeVerificationProgressResponse progress) = progressService.StartOrAttachJob(
                    "Dns01Complete",
                    id,
                    targetDomain,
                    txtName,
                    txtVal,
                    AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
                    async (reporter, jobCt) =>
                    {
                        using IServiceScope scope = scopeFactory.CreateScope();
                        JinraiFtpdDbContext jobDb = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                        IAuditLogService jobAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                        AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.CompleteDns01Async(
                            id,
                            applyImmediately,
                            jobDb,
                            jobAudit,
                            actorId,
                            sourceIp,
                            jobCt,
                            reporter);
                        return new AcmeBackgroundJobResult(
                            outcome.IsSuccess,
                            outcome.Data?.Message ?? outcome.ErrorMessage,
                            outcome.ErrorDetails,
                            outcome.Data?.Certificate.Id);
                    });

                return Results.Json(progress, statusCode: StatusCodes.Status202Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "DNS-01 検証完了ジョブの開始中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/revoke", async (
            Guid id,
            CertificateRevokeRequest? req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                AcmeOperationOutcome<CertificateRevokeResponse> outcome = await orchestrator.RevokeAsync(
                    id,
                    req ?? new CertificateRevokeRequest(),
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    ct);

                return outcome.IsSuccess
                    ? Results.Ok(outcome.Data)
                    : ToAcmeErrorResult(outcome.StatusCode, outcome.ErrorMessage, outcome.ErrorDetails);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "証明書の失効処理中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/reissue", async (
            Guid id,
            CertificateReissueRequest? req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            AcmeVerificationProgressService progressService,
            IServiceScopeFactory scopeFactory,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                CertificateEntity? target = await db.Certificates.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
                if (target is null)
                {
                    return ToAcmeErrorResult(StatusCodes.Status404NotFound, "指定された証明書が見つかりません。", null);
                }

                if (!string.Equals(target.SourceType, "Acme", StringComparison.OrdinalIgnoreCase))
                {
                    return ToAcmeErrorResult(StatusCodes.Status400BadRequest, "手動インポート証明書は自動再取得の対象外です。", null);
                }

                if (string.Equals(target.ChallengeType, "Dns01Manual", StringComparison.Ordinal))
                {
                    AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.ReissueAsync(
                        id,
                        req?.ApplyAfterReissue ?? true,
                        isAutoRenew: false,
                        db,
                        audit,
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        ct);

                    return outcome.IsSuccess
                        ? Results.Ok(outcome.Data)
                        : ToAcmeErrorResult(outcome.StatusCode, outcome.ErrorMessage, outcome.ErrorDetails);
                }

                bool applyAfter = req?.ApplyAfterReissue ?? true;
                string actorId = GetActorId(http);
                string sourceIp = AuthEndpoints.GetClientIp(http);
                (_, AcmeVerificationProgressResponse progress) = progressService.StartOrAttachJob(
                    "AcmeReissue",
                    id,
                    target.Subject?.Replace("CN=", string.Empty, StringComparison.OrdinalIgnoreCase),
                    expectedTxtRecordName: null,
                    expectedTxtValue: null,
                    AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
                    async (reporter, jobCt) =>
                    {
                        using IServiceScope scope = scopeFactory.CreateScope();
                        JinraiFtpdDbContext jobDb = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                        IAuditLogService jobAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                        AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.ReissueAsync(
                            id,
                            applyAfter,
                            isAutoRenew: false,
                            jobDb,
                            jobAudit,
                            actorId,
                            sourceIp,
                            jobCt,
                            reporter);
                        return new AcmeBackgroundJobResult(
                            outcome.IsSuccess,
                            outcome.Data?.Message ?? outcome.ErrorMessage,
                            outcome.ErrorDetails,
                            outcome.Data?.Certificate.Id);
                    });

                return Results.Json(progress, statusCode: StatusCodes.Status202Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "証明書の再取得処理中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/renew", async (
            Guid id,
            CertificateReissueRequest? req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.ReissueAsync(
                    id,
                    req?.ApplyAfterReissue ?? true,
                    isAutoRenew: false,
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    ct);

                return outcome.IsSuccess
                    ? Results.Ok(outcome.Data)
                    : ToAcmeErrorResult(outcome.StatusCode, outcome.ErrorMessage, outcome.ErrorDetails);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "証明書の更新処理中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapDelete("/certificates/{id:guid}", async (
            Guid id,
            JinraiFtpdDbContext db,
            AcmeVerificationProgressService progressService,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            CertificateEntity? entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            if ((entity.IsActive || entity.IsActiveForFtps || entity.IsActiveForManagement) &&
                !string.Equals(entity.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "現在適用中の証明書は削除できません。先に別の証明書へ切り替えるか、失効（Revoke）を実行してください。" });
            }

            progressService.ClearAndCancelIfRunning(id);
            db.Certificates.Remove(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "CERT_DELETE",
                    $"cert:{id}",
                    "Success",
                    JsonSerializer.Serialize(new { entity.Name, entity.Usage })),
                ct);

            return Results.NoContent();
        });

        // Admin Users (protect last SuperAdmin; SuperAdmin only)
        group.MapGet("/admin-users", async (HttpContext http, JinraiFtpdDbContext db, TimeProvider timeProvider, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            DateTimeOffset now = timeProvider.GetUtcNow();
            List<AdminUserEntity> admins = await db.AdminUsers.AsNoTracking().ToListAsync(ct);
            return Results.Ok(admins.Select(a => ToAdminUserDto(a, now)));
        });

        group.MapPost("/admin/users/{id:guid}/unlock", async (
            Guid id,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminUserEntity? target = await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == id, ct);
            if (target is null)
                return Results.NotFound();

            target.IsLocked = false;
            target.LockedUntil = null;
            target.FailedLoginCount = 0;
            await db.SaveChangesAsync(ct);

            var telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            telemetry?.AppendLog(JinraiFtpdLogLevel.Notice, "SECURITY", $"管理者 '{target.Username}' のアカウントロックを解除しました（操作者={GetActorId(http)}）。");

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", GetActorId(http), AuthEndpoints.GetClientIp(http),
                "ADMIN_USER_UNLOCK", $"admin:{target.Username}", "Success", "{}"), ct);

            return Results.Ok(ToAdminUserDto(target, DateTimeOffset.UtcNow));
        });

        group.MapPost("/ftp/users/{id:guid}/unlock", async (
            Guid id,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            FtpUserEntity? target = await db.FtpUsers
                .Include(u => u.UserGroups)
                .FirstOrDefaultAsync(u => u.Id == id, ct);
            if (target is null)
                return Results.NotFound();

            target.IsLocked = false;
            target.LockedUntil = null;
            target.FailedLoginCount = 0;
            target.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            var telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            telemetry?.AppendLog(JinraiFtpdLogLevel.Notice, "SECURITY", $"FTP ユーザー '{target.Username}' のアカウントロックを解除しました（操作者={GetActorId(http)}）。");

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", GetActorId(http), AuthEndpoints.GetClientIp(http),
                "FTP_USER_UNLOCK", $"ftp:{target.Username}", "Success", "{}"), ct);

            return Results.Ok(ToUserDto(target));
        });

        group.MapPost("/admin-users", async (
            AdminUserCreateRequest req,
            AdminUserManagementService adminMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AdminUserDto> res = await adminMgmt.CreateAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, dto => Results.Created($"/api/v1/admin-users/{dto.Id}", dto));
        });

        group.MapPut("/admin-users/{id:guid}/password", async (
            Guid id,
            AdminUserChangePasswordRequest req,
            AdminUserManagementService adminMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            Guid? actorAdminId = Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid parsedId)
                ? parsedId
                : null;
            string? currentSessionToken = http.Items.TryGetValue(AdminAuthMiddleware.SessionTokenItemKey, out object? tok) && tok is string s
                ? s
                : null;

            AdminOperationResult<AdminUserChangePasswordResponse> res = await adminMgmt.ChangePasswordAsync(
                id,
                req,
                actorAdminId,
                GetActorId(http),
                currentSessionToken,
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapDelete("/admin-users/{id:guid}", async (
            Guid id,
            AdminUserManagementService adminMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            Guid? actorAdminId = Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid parsedId)
                ? parsedId
                : null;
            string? actorUsername = http.User.FindFirstValue(ClaimTypes.Name);

            AdminOperationResult<bool> res = await adminMgmt.DeleteAsync(
                id,
                actorAdminId,
                actorUsername,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, _ => Results.NoContent());
        });

        group.MapPost("/admin-users/{id:guid}/totp-reissue", async (
            Guid id,
            JinraiFtpdDbContext db,
            TotpService totp,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminUserEntity? target = await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == id, ct);
            if (target is null)
                return Results.NotFound();

            string newSecret = totp.GenerateSecretBase32();
            target.TotpSecretEnc = newSecret;
            target.TotpEnabled = true;
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", http.User.Identity?.Name ?? "superadmin", http.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1",
                "ADMIN_TOTP_REISSUE", $"admin:{target.Username}", "Success", "{}"), ct);

            (string otpauthUri, string qrCodeDataUrl) = TotpQrHelper.CreateOtpauthAndQr(target.Username, newSecret);
            return Results.Ok(new TotpReissueResponse(target.Id, target.Username, newSecret, otpauthUri, qrCodeDataUrl));
        });

        // Audit Logs
        group.MapGet("/audit-logs", async (HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            DateTimeOffset? fromUtc = null;
            if (http.Request.Query.TryGetValue("fromUtc", out Microsoft.Extensions.Primitives.StringValues rawFrom)
                && !string.IsNullOrWhiteSpace(rawFrom.ToString()))
            {
                if (!DateTimeOffset.TryParse(rawFrom.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsedFrom))
                {
                    return Results.BadRequest(new { error = "開始日時 (fromUtc) は有効な UTC ISO 8601 形式で指定してください。" });
                }
                fromUtc = parsedFrom.ToUniversalTime();
            }

            DateTimeOffset? toUtc = null;
            if (http.Request.Query.TryGetValue("toUtc", out Microsoft.Extensions.Primitives.StringValues rawTo)
                && !string.IsNullOrWhiteSpace(rawTo.ToString()))
            {
                if (!DateTimeOffset.TryParse(rawTo.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsedTo))
                {
                    return Results.BadRequest(new { error = "終了日時 (toUtc) は有効な UTC ISO 8601 形式で指定してください。" });
                }
                toUtc = parsedTo.ToUniversalTime();
            }

            if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
            {
                return Results.BadRequest(new { error = "開始日時 (fromUtc) は終了日時 (toUtc) 以前を指定してください。" });
            }

            int page = 1;
            if (http.Request.Query.TryGetValue("page", out Microsoft.Extensions.Primitives.StringValues rawPage)
                && !string.IsNullOrWhiteSpace(rawPage.ToString()))
            {
                if (!int.TryParse(rawPage.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPage) || parsedPage < 1)
                {
                    return Results.BadRequest(new { error = "ページ番号 (page) は 1 以上の整数で指定してください。" });
                }
                page = parsedPage;
            }

            int pageSize = AuditLogQueryService.DefaultPageSize;
            if (http.Request.Query.TryGetValue("pageSize", out Microsoft.Extensions.Primitives.StringValues rawPageSize)
                && !string.IsNullOrWhiteSpace(rawPageSize.ToString()))
            {
                if (!int.TryParse(rawPageSize.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSize))
                {
                    return Results.BadRequest(new { error = "表示件数 (pageSize) は 10〜500 の整数で指定してください。" });
                }
                pageSize = Math.Clamp(parsedSize, AuditLogQueryService.MinPageSize, AuditLogQueryService.MaxPageSize);
            }
            else if (http.Request.Query.TryGetValue("limit", out Microsoft.Extensions.Primitives.StringValues rawLimit)
                && int.TryParse(rawLimit.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLimit))
            {
                pageSize = Math.Clamp(parsedLimit, AuditLogQueryService.MinPageSize, AuditLogQueryService.MaxPageSize);
            }

            string? category = http.Request.Query.TryGetValue("category", out Microsoft.Extensions.Primitives.StringValues rawCategory)
                ? rawCategory.ToString()
                : null;
            string? result = http.Request.Query.TryGetValue("result", out Microsoft.Extensions.Primitives.StringValues rawResult)
                ? rawResult.ToString()
                : null;
            string? keyword = http.Request.Query.TryGetValue("keyword", out Microsoft.Extensions.Primitives.StringValues rawKeyword)
                ? rawKeyword.ToString()
                : (http.Request.Query.TryGetValue("q", out Microsoft.Extensions.Primitives.StringValues rawQ) ? rawQ.ToString() : null);

            AuditLogPageResponse response = await AuditLogQueryService.QueryAsync(
                db,
                new AuditLogQueryParameters(
                    FromUtc: fromUtc,
                    ToUtc: toUtc,
                    Page: page,
                    PageSize: pageSize,
                    Category: category,
                    Result: result,
                    Keyword: keyword),
                ct);
            return Results.Ok(response);
        });

        group.MapPost("/audit-logs/verify-integrity", async (HttpContext http, IAuditLogService audit, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            if (audit is AuditLogService concreteAudit)
            {
                AuditLogService.AuditIntegrityDetailedResult detail = await concreteAudit.VerifyIntegrityDetailedAsync(ct);
                return Results.Ok(new AuditIntegrityResponse(
                    detail.IsValid,
                    detail.CheckedCount,
                    detail.VerifiedAtUtc,
                    detail.FirstEntryHash,
                    detail.LastEntryHash,
                    detail.MismatchRecordId,
                    detail.ExpectedPrevHash,
                    detail.ActualPrevHash));
            }

            VfsResult<bool> valid = await audit.VerifyIntegrityAsync(ct);
            int count = await db.AuditLogs.AsNoTracking().CountAsync(ct);
            return Results.Ok(new AuditIntegrityResponse(valid.IsSuccess && valid.Value, count, DateTimeOffset.UtcNow));
        });

        group.MapGet("/audit-logs/export", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            LogExportService logExport,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string? format = http.Request.Query.TryGetValue("format", out Microsoft.Extensions.Primitives.StringValues rawFmt)
                ? rawFmt.ToString()
                : "csv";
            string? from = http.Request.Query.TryGetValue("from", out Microsoft.Extensions.Primitives.StringValues rawFrom)
                ? rawFrom.ToString()
                : (http.Request.Query.TryGetValue("fromUtc", out Microsoft.Extensions.Primitives.StringValues rawFromUtc) ? rawFromUtc.ToString() : null);
            string? to = http.Request.Query.TryGetValue("to", out Microsoft.Extensions.Primitives.StringValues rawTo)
                ? rawTo.ToString()
                : (http.Request.Query.TryGetValue("toUtc", out Microsoft.Extensions.Primitives.StringValues rawToUtc) ? rawToUtc.ToString() : null);

            AdminOperationResult<ExportFileResult> res = await logExport.ExportAuditLogsAsync(db, format, from, to, ct);
            if (res.StatusCode == StatusCodes.Status200OK && res.Value is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "AUDIT_LOG_EXPORT",
                    "audit_logs",
                    "Success",
                    JsonSerializer.Serialize(new { format = format?.Trim().ToLowerInvariant() ?? "csv", from, to, count = res.Value.ExportedCount })), ct);
                return Results.File(res.Value.ContentBytes, res.Value.ContentType, res.Value.FileName);
            }

            return ToAdminOperationResult(res, _ => Results.Ok());
        });

        group.MapGet("/logs/files", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            LogExportService logExport,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            LogFileListResponse list = await logExport.ListLogFilesAsync(db, ct);
            return Results.Ok(list);
        });

        group.MapGet("/logs/files/{fileName}/download", async (
            string fileName,
            HttpContext http,
            JinraiFtpdDbContext db,
            LogExportService logExport,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<ExportFileResult> res = await logExport.ReadLogFileForDownloadAsync(db, fileName, ct);
            return ToAdminOperationResult(
                res,
                file => Results.File(file.ContentBytes, file.ContentType, file.FileName));
        });
    }

    /// <summary>
    /// [CheckRbac] HTTP コンテキストの認証状態とロールクレームを検証し、許可されていない場合はエラー応答を返します。
    /// </summary>
    /// <param name="http">検証対象の <see cref="HttpContext"/>。</param>
    /// <param name="allowedRoles">アクセスを許可するロール名の配列。</param>
    /// <returns>認証または権限が不足している場合は 401 または 403 の <see cref="IResult"/>、許可される場合は <see langword="null"/>。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。ロールの比較は大文字・小文字を区別する <see cref="StringComparer.Ordinal"/> で行われます。
    /// </remarks>
    private static IResult? CheckRbac(HttpContext http, params string[] allowedRoles)
    {
        if (http.User.Identity?.IsAuthenticated != true)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        string? role = http.User.FindFirstValue(ClaimTypes.Role);
        if (role is null || !allowedRoles.Contains(role, StringComparer.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return null;
    }

    /// <summary>
    /// [GetActorId] 現在のリクエストを実行している管理ユーザーの識別子を取得します。
    /// </summary>
    /// <param name="http">クレームを参照する <see cref="HttpContext"/>。</param>
    /// <returns><see cref="ClaimTypes.NameIdentifier"/> クレームの値。存在しない場合は "unknown"。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。未認証または識別子クレーム欠落時はフォールバック文字列を返します。
    /// </remarks>
    private static async Task<IResult> HandleSystemRestartAsync(
        SystemRestartRequest req,
        IMaintenanceCoordinator maintenance,
        IServerLifecycleCoordinator lifecycle,
        IAuditLogService audit,
        HttpContext http,
        CancellationToken ct)
    {
        if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
            return err;

        int maxWaitSec = req.MaxWaitSeconds ?? req.TimeoutSeconds ?? maintenance.DefaultShutdownTimeoutSeconds;
        if (maxWaitSec is < 0 or > 600)
        {
            return Results.BadRequest(new { error = "最大待機時間は 0〜600 秒の範囲で指定してください。" });
        }

        string trimmedReason = InputSanitizer.TrimText(req.Reason);
        string? cleanReason = trimmedReason.Length > 0 ? trimmedReason : null;
        if (cleanReason is not null && InputSanitizer.ContainsControlCharacters(cleanReason))
        {
            return Results.BadRequest(new { error = "再起動理由に使用できない制御文字が含まれています。" });
        }
        if (cleanReason is { Length: > 200 })
        {
            return Results.BadRequest(new { error = "再起動理由は 200 文字以内で入力してください。" });
        }

        if (!lifecycle.TryBeginRestart(out ServerLifecycleState activeState))
        {
            string conflictMsg = activeState == ServerLifecycleState.Restarting
                ? "すでにサーバーの再起動処理が進行中です。"
                : "すでにサーバーの停止処理が進行中です。";
            return Results.Conflict(new { error = conflictMsg, lifecycleState = activeState.ToString() });
        }

        MaintenanceStatusSnapshot snap = await maintenance.BeginGracefulRestartAsync(maxWaitSec, cleanReason, ct);
        string actorId = GetActorId(http);
        string sourceIp = AuthEndpoints.GetClientIp(http);
        await audit.RecordAsync(new AuditLogEntryInput(
            "Admin",
            actorId,
            sourceIp,
            "SYSTEM_GRACEFUL_RESTART",
            "system:restart",
            "Accepted",
            JsonSerializer.Serialize(new { maxWaitSeconds = maxWaitSec, reason = snap.Reason, bootId = lifecycle.BootId })), ct);

        const string acceptMsg = "サーバーの安全な再起動を開始しました。進行中の転送完了後、構成を再読込して再起動します。";
        IDashboardTelemetryService? telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SYSTEM", $"管理 API から安全なサーバー再起動が要求されました(最大待機時間: {maxWaitSec} 秒 / BootId: {lifecycle.BootId})");

        INotificationService? notify = http.RequestServices.GetService<INotificationService>();
        if (notify is not null)
        {
            notify.Publish(new NotificationEvent(
                EventType: NotificationEventType.ServerLifecycle,
                Severity: NotificationSeverity.Warning,
                Title: "安全なサーバー再起動を開始しました",
                Message: $"安全なサーバー再起動を開始しました(最大待機時間: {maxWaitSec} 秒 / 操作者: {actorId})",
                TimestampUtc: DateTimeOffset.UtcNow,
                ServerName: notify.GetConfiguration().ServerName,
                CooldownKey: "GracefulRestart"));
        }

        IHostApplicationLifetime? appLifetime = http.RequestServices.GetService<IHostApplicationLifetime>();
        if (appLifetime is not null)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(250);
                    await maintenance.WaitForDrainAsync(TimeSpan.FromSeconds(maxWaitSec), CancellationToken.None);
                    appLifetime.StopApplication();
                }
                catch
                {
                    appLifetime.StopApplication();
                }
            });
        }

        return Results.Accepted(
            uri: "/api/v1/system/maintenance",
            value: new SystemRestartResponse(
                Accepted: true,
                Restarting: true,
                BootId: lifecycle.BootId,
                MaxWaitSeconds: maxWaitSec,
                TimeoutSeconds: maxWaitSec,
                Message: acceptMsg,
                Status: ToMaintenanceResponse(snap, acceptMsg)));
    }

    private static MaintenanceStatusResponse ToMaintenanceResponse(MaintenanceStatusSnapshot s, string? message = null) =>
        new(
            s.IsMaintenanceMode,
            s.Reason,
            s.EnteredAtUtc,
            s.IsShuttingDown,
            s.ActiveSessionCount,
            s.ActiveTransferCount,
            s.CanShutdownSafely,
            s.ShutdownTimeoutSeconds,
            s.ShutdownRequestedAtUtc,
            message,
            s.BootId,
            s.StartedAtUtc,
            s.IsRestarting,
            s.LifecycleState.ToString());

    internal static string ResolveEffectiveLogDirectory(string? configuredLogDir, ManagementHostRuntimeInfo? runtimeInfo) =>
        LogExportService.ResolveEffectiveLogDirectory(configuredLogDir, runtimeInfo);

    private static string GetActorId(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";

    /// <summary>
    /// [ToAdminOperationResult] 管理者操作結果レコードを HTTP レスポンス（JSON エラー整形含む）へ変換します。
    /// </summary>
    /// <typeparam name="T">成功時のレスポンスデータ型。</typeparam>
    /// <param name="result">サービス層から返却された結果。</param>
    /// <param name="onSuccess">成功時の結果生成デリゲート。</param>
    /// <returns>生成された <see cref="IResult"/>。</returns>
    private static IResult ToAdminOperationResult<T>(AdminOperationResult<T> result, Func<T, IResult> onSuccess) =>
        result.StatusCode switch
        {
            StatusCodes.Status200OK or StatusCodes.Status201Created when result.Value is not null => onSuccess(result.Value),
            StatusCodes.Status204NoContent => Results.NoContent(),
            StatusCodes.Status404NotFound => Results.NotFound(new { error = string.Join(" / ", result.Errors), errors = result.Errors }),
            StatusCodes.Status409Conflict => Results.Conflict(new { error = string.Join(" / ", result.Errors), errors = result.Errors }),
            _ when result.StatusCode >= 400 => Results.Json(new { error = string.Join(" / ", result.Errors), errors = result.Errors }, statusCode: result.StatusCode),
            _ => Results.BadRequest(new { error = string.Join(" / ", result.Errors), errors = result.Errors }),
        };

    /// <summary>
    /// [TryEnsurePhysicalDirectories] セミコロン区切りの物理パス設定を検証し、存在しないディレクトリを作成します。
    /// </summary>
    /// <param name="config">セミコロン区切りの物理パス設定文字列。</param>
    /// <param name="error">検証または作成に失敗した場合のエラーメッセージ。成功時は <see langword="null"/>。</param>
    /// <returns>すべてのパスが妥当かつ存在（または作成成功）する場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
    /// <remarks>
    /// 注意点：ディレクトリが存在しない場合にファイルシステム上へフォルダを作成する副作用があります。パストラバーサル（..）、制御文字、相対パス、存在しないルートドライブは拒否され、I/O 例外は捕捉してエラーメッセージとして返します。
    /// </remarks>
    private static bool TryEnsurePhysicalDirectories(string config, out string? error)
    {
        string[] paths = config.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (paths.Length == 0)
        {
            error = "物理パスが指定されていません。";
            return false;
        }

        foreach (string rawPath in paths)
        {
            if (InputSanitizer.ContainsControlCharacters(rawPath))
            {
                error = "物理パスに制御文字が含まれています。";
                return false;
            }

            string[] segments = rawPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(s => s == ".."))
            {
                error = "物理パスにパストラバーサル (..) は指定できません。";
                return false;
            }

            if (!Path.IsPathRooted(rawPath))
            {
                error = $"物理パス '{rawPath}' は絶対パスで指定してください。";
                return false;
            }

            string? root = Path.GetPathRoot(rawPath);
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                error = $"ドライブまたはルートパス '{root}' が存在しません。";
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(rawPath);
                if (!Directory.Exists(fullPath))
                {
                    Directory.CreateDirectory(fullPath);
                }
            }
            catch (Exception ex)
            {
                error = $"物理フォルダ '{rawPath}' の作成に失敗しました: {ex.Message}";
                return false;
            }
        }

        error = null;
        return true;
    }

    /// <summary>
    /// [ResolveMountPhysicalConfig] マウント登録・更新リクエストから物理パスまたはプロバイダ設定文字列を解決します。
    /// </summary>
    /// <param name="req">マウント登録・更新リクエスト。</param>
    /// <param name="factory">解決されたプロバイダファクトリ（未登録時は null）。</param>
    /// <returns>正規化された設定文字列。</returns>
    /// <remarks>
    /// 注意点：複数パス対応プロバイダ（<c>Local</c> 等）で <c>PhysicalPaths</c> が指定されている場合はセミコロンで結合し、それ以外は <c>RootPathOrConfig</c> をトリムして返します。
    /// </remarks>
    private static string ResolveMountPhysicalConfig(MountUpsertRequest req, IStorageProviderFactory? factory = null)
    {
        if ((factory is null || factory.SupportsMultiplePaths) && req.PhysicalPaths is { Count: > 0 })
        {
            return string.Join(';', req.PhysicalPaths.Select(p => p.Trim()).Where(p => !string.IsNullOrEmpty(p)));
        }

        return InputSanitizer.TrimText(req.RootPathOrConfig);
    }

    /// <summary>
    /// [ToMountDto] マウントエンティティを API レスポンス用の DTO に変換します。
    /// </summary>
    /// <param name="m">変換元の <see cref="MountEntity"/>。</param>
    /// <param name="storageRegistry">機密値マスキング用ファクトリを解決するレジストリ（任意）。</param>
    /// <returns>変換された <see cref="MountDto"/>。</returns>
    /// <remarks>
    /// 注意点：<c>ProviderConfigEnc</c> は対応ファクトリの <see cref="IStorageProviderFactory.MaskConfigForDisplay"/> でマスクされた上で DTO へ格納されます。
    /// </remarks>
    private static MountDto ToMountDto(MountEntity m, IStorageProviderRegistry? storageRegistry = null)
    {
        IStorageProviderFactory? factory = null;
        storageRegistry?.TryGetFactory(m.ProviderType, out factory);

        string displayConfig = factory is not null
            ? factory.MaskConfigForDisplay(m.ProviderConfigEnc)
            : m.ProviderConfigEnc;

        string[] paths = factory is { SupportsMultiplePaths: false }
            ? (string.IsNullOrWhiteSpace(displayConfig) ? Array.Empty<string>() : [displayConfig])
            : displayConfig.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new MountDto(
            m.Id,
            m.VirtualPath,
            m.ProviderType,
            m.IsReadOnly,
            m.IsEnabled,
            m.CreatedAt,
            displayConfig,
            paths,
            m.OwnerUserId,
            m.OwnerGroupId,
            m.OwnerPermissionsMask,
            m.GroupPermissionsMask,
            m.OtherPermissionsMask,
            m.DiskQuotaKb,
            m.DownloadSpeedLimitKbps,
            m.UploadSpeedLimitKbps,
            m.EnforceReadOnCwdAndList);
    }

    /// <summary>
    /// [JoinIpPatterns] 許可 IP パターン配列を永続化用の改行区切り文字列へ結合します。
    /// </summary>
    /// <param name="patterns">IP パターン文字列の読み取り専用リスト（<see langword="null"/> 許容）。</param>
    /// <returns>改行（\n）区切りで結合された IP パターン文字列。入力が <see langword="null"/> または空の場合は空文字列。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。各要素は前後空白が除去され、空文字列は除外されます。
    /// </remarks>
    private static string JoinIpPatterns(IReadOnlyList<string>? patterns) =>
        patterns is null || patterns.Count == 0
            ? string.Empty
            : string.Join('\n', patterns.Select(p => p.Trim()).Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>
    /// [SplitIpPatterns] 永続化された IP パターン文字列を配列へ分割します。
    /// </summary>
    /// <param name="raw">改行・カンマ・セミコロン等で区切られた IP パターン文字列。</param>
    /// <returns>トリム済み・空要素除外済みの IP パターン文字列配列。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。入力が <see langword="null"/> または空白のみの場合は空配列を返します。
    /// </remarks>
    private static string[] SplitIpPatterns(string raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// [ToUserDto] FTP ユーザーエンティティを API レスポンス用の DTO に変換します。
    /// </summary>
    /// <param name="u">変換元の <see cref="FtpUserEntity"/>。</param>
    /// <returns>変換された <see cref="FtpUserDto"/>。</returns>
    /// <remarks>
    /// 注意点：<c>u.UserGroups</c> があらかじめ読み込まれていることを前提とします。パスワードハッシュは DTO に含めません。
    /// </remarks>
    private static FtpUserDto ToUserDto(FtpUserEntity u)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        bool locked = AccountLockoutPolicyService.IsCurrentlyLocked(u.IsLocked, u.LockedUntil, now);
        return new(
            u.Id,
            u.Username,
            u.IsEnabled,
            u.HomeVirtualPath,
            u.MaxConcurrentSessions,
            u.MaxConcurrentTransfers,
            u.BandwidthLimitBps,
            u.CreatedAt,
            u.UserGroups.Select(g => g.GroupId).ToArray(),
            u.UserLevel,
            u.ExpiresAt,
            u.LastOnlineAt,
            u.UploadedBytes,
            u.DownloadedBytes,
            u.UploadSpeedLimitKbps,
            u.DownloadSpeedLimitKbps,
            u.IgnoreIpCheck,
            u.IgnoreMaxUsersLimit,
            SplitIpPatterns(u.AllowedIpPatterns),
            u.Memo,
            locked ? u.FailedLoginCount : u.FailedLoginCount,
            locked,
            locked ? u.LockedUntil : null,
            u.LastFailedLoginAt);
    }

    /// <summary>
    /// [ToAdminUserDto] 管理者ユーザーエンティティを API レスポンス用の DTO に変換します。
    /// </summary>
    private static AdminUserDto ToAdminUserDto(AdminUserEntity a, DateTimeOffset now)
    {
        bool locked = AccountLockoutPolicyService.IsCurrentlyLocked(a.IsLocked, a.LockedUntil, now);
        return new AdminUserDto(
            a.Id,
            a.Username,
            a.Role,
            a.TotpEnabled,
            a.FailedLoginCount,
            locked ? a.LockedUntil : null,
            locked,
            a.LastFailedLoginAt);
    }

    /// <summary>
    /// [ExtractLockoutPolicy] 設定 JSON 文字列からアカウントロックポリシーを抽出します。
    /// </summary>
    public static AccountLockoutPolicySnapshot ExtractLockoutPolicy(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return new AccountLockoutPolicySnapshot(true, 5, 0, true, 5, 0);
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return new AccountLockoutPolicySnapshot(true, 5, 0, true, 5, 0);
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            return new AccountLockoutPolicySnapshot(
                norm.AdminLockoutEnabled ?? true,
                norm.AdminMaxFailedAttempts ?? 5,
                norm.AdminLockoutDurationHours ?? 0,
                norm.FtpLockoutEnabled ?? true,
                norm.FtpMaxFailedAttempts ?? 5,
                norm.FtpLockoutDurationHours ?? 0);
        }
        catch
        {
            return new AccountLockoutPolicySnapshot(true, 5, 0, true, 5, 0);
        }
    }

    /// <summary>
    /// [CreateDefaultSettingsRequest] サーバー設定の既定値を保持するリクエストモデルを生成します。
    /// </summary>
    /// <returns>既定値が設定された <see cref="ServerSettingsUpdateRequest"/>。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。DB に設定レコードが存在しない場合やデシリアライズ失敗時のフォールバックに使用されます。
    /// </remarks>
    /// <summary>初回起動時の管理用 Web UI / API 既定待受 IP アドレス一覧（ローカルホスト限定）。</summary>
    public static readonly string[] DefaultManagementBindAddresses = ["127.0.0.1", "::1"];

    /// <summary>
    /// [ExtractManagementBindSettings] 設定 JSON 文字列から管理画面用 Web UI / API の待受 IP アドレス一覧およびポート番号を抽出します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された <c>ftp.settings</c> の JSON 文字列。</param>
    /// <param name="fallbackPort">JSON 未設定時に使用する既定ポート番号。</param>
    /// <returns>待受 IP アドレス一覧およびポート番号のタプル。</returns>
    public static (IReadOnlyList<string> BindAddresses, int Port) ExtractManagementBindSettings(string? settingsJson, int fallbackPort = 8443)
    {
        int defaultPort = fallbackPort is >= 1 and <= 65_535 ? fallbackPort : 8443;
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return (DefaultManagementBindAddresses, defaultPort);
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return (DefaultManagementBindAddresses, defaultPort);
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            IReadOnlyList<string> addrs = norm.ManagementBindAddresses is { Count: > 0 }
                ? norm.ManagementBindAddresses
                : DefaultManagementBindAddresses;
            int port = norm.ManagementPort ?? (norm.ManagementHttpsPort is >= 1 and <= 65_535 ? norm.ManagementHttpsPort : defaultPort);
            return (addrs, port);
        }
        catch
        {
            return (DefaultManagementBindAddresses, defaultPort);
        }
    }

    /// <summary>
    /// [ExtractManagementAccessControlSettings] 設定 JSON 文字列から管理用 Web UI / API の接続元 ACL 設定を抽出します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された <c>ftp.settings</c> の JSON 文字列。</param>
    /// <returns>許可クライアント一覧およびローカルホスト常時許可フラグのタプル。</returns>
    public static (IReadOnlyList<string> AllowedClients, bool AlwaysAllowLocalhost) ExtractManagementAccessControlSettings(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return (ManagementAccessControlService.DefaultAllowedClients, true);
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return (ManagementAccessControlService.DefaultAllowedClients, true);
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            return (
                norm.ManagementAllowedClients ?? ManagementAccessControlService.DefaultAllowedClients,
                norm.ManagementAlwaysAllowLocalhost ?? true);
        }
        catch
        {
            return (ManagementAccessControlService.DefaultAllowedClients, true);
        }
    }

    /// <summary>
    /// [CreateInitialSettingsJsonFromPorts] 初回セットアップ済みのポート構成から <c>ftp.settings</c> 初期 JSON を生成します。
    /// </summary>
    /// <param name="ports">初期適用するポート構成。</param>
    /// <returns>シリアライズ済み <c>ftp.settings</c> JSON 文字列。</returns>
    public static string CreateInitialSettingsJsonFromPorts(JinraiFTPD.Core.Configuration.ServerPortConfig ports)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ServerSettingsUpdateRequest initial = NormalizeSettingsRequest(CreateDefaultSettingsRequest() with
        {
            FtpPort = ports.FtpPort,
            ExplicitFtpsPort = ports.FtpPort,
            ImplicitFtpsPort = ports.ImplicitFtpsPort,
            ManagementHttpsPort = ports.ManagementPort,
            ManagementPort = ports.ManagementPort,
            PasvPortMin = ports.PasvMinPort,
            PasvPortMax = ports.PasvMaxPort,
        });
        return JsonSerializer.Serialize(initial);
    }

    private static ServerSettingsUpdateRequest CreateDefaultSettingsRequest() => new(
        FtpPort: 21,
        ImplicitFtpsPort: 990,
        ManagementHttpsPort: 8443,
        PasvPortMin: 50000,
        PasvPortMax: 50100,
        AllowPlaintextFtp: false,
        RequireProtP: true,
        MaxConnections: 100,
        MaxConnectionsPerIp: 10,
        PasvExternalIp: null,
        IdleTimeoutSeconds: 300,
        BindAddress: "0.0.0.0",
        ServerName: "JinraiFTPD",
        TlsVersionPolicy: "Tls12And13",
        ExplicitFtpsEnabled: true,
        ExplicitFtpsPort: 21,
        ImplicitFtpsEnabled: false,
        PlainFtpEnabled: false,
        PlainFtpPort: 2121,
        AutoDetectExternalIp: false,
        IpCheckMode: "Strict",
        MaxNormalUsers: 100,
        ShowHiddenFiles: false,
        CheckDataConnectionIp: true,
        EnableReverseDnsLookup: false,
        DisableNoopCommand: false,
        EnableUploadCrc32Check: false,
        ShowUnauthorizedFiles: false,
        GlobalDownloadSpeedLimitKbps: 0,
        GlobalUploadSpeedLimitKbps: 0,
        InputPacketQuotaEnabled: false,
        InputPacketQuotaMb: 1024,
        InputPacketWindowMinutes: 60,
        OutputPacketQuotaEnabled: false,
        OutputPacketQuotaMb: 1024,
        OutputPacketWindowMinutes: 60,
        AutoMultiIpDataConnection: false,
        AdditionalServerIps: [],
        ExcludedIps: [],
        EnableFileLogging: true,
        LogDirectory: "logs",
        FileLogLevel: "INFO",
        MaxLogFileSizeMb: 50,
        LogRetentionDays: 30,
        AdminSessionTimeoutSeconds: 0,
        ManagementBindAddresses: DefaultManagementBindAddresses,
        ManagementPort: 8443,
        ManagementAllowedClients: ManagementAccessControlService.DefaultAllowedClients,
        ManagementAlwaysAllowLocalhost: true,
        AdminLockoutEnabled: true,
        AdminMaxFailedAttempts: 5,
        AdminLockoutDurationHours: 0,
        FtpLockoutEnabled: true,
        FtpMaxFailedAttempts: 5,
        FtpLockoutDurationHours: 0,
        AdminConcurrentSessionPolicy: AdminConcurrentSessionPolicies.Allow,
        DisplayTimeZone: DisplayTimeZoneHelper.Auto,
        BindIpFamily: BindIpFamilies.Both,
        Ipv4BindMode: IpBindModes.All,
        Ipv4CustomAddress: null,
        Ipv6BindMode: IpBindModes.All,
        Ipv6CustomAddress: null,
        NotifyOnTlsAutoRenewFailure: true,
        NotifyOnTlsCertExpiring: true,
        NotifyOnLoginBruteForce: true,
        NotifyOnServerLifecycle: false,
        NotifyOnStorageWarning: true,
        NotificationCooldownSeconds: 300,
        NotificationWebhookEnabled: false,
        NotificationWebhookType: NotificationWebhookTypes.Discord,
        NotificationWebhookUrl: null,
        NotificationEmailEnabled: false,
        NotificationSmtpHost: null,
        NotificationSmtpPort: 587,
        NotificationSmtpSecurity: NotificationSmtpSecurityModes.StartTls,
        NotificationSmtpUsername: null,
        NotificationSmtpPassword: null,
        NotificationSmtpPasswordEnc: null,
        NotificationEmailFrom: null,
        NotificationEmailTo: null,
        AutoIpBlockEnabled: true,
        AutoIpBlockMaxFailures: 5,
        AutoIpBlockWindowMinutes: 10,
        AutoIpBlockDurationMinutes: 30,
        AutoIpBlockMonitorFtp: true,
        AutoIpBlockMonitorManagement: true,
        AutoIpBlockWhitelist: IpAddressCidrHelper.DefaultWhitelist,
        LogCompressArchive: true);

    /// <summary>
    /// [NormalizeSettingsRequest] サーバー設定更新リクエストの各フィールドと互換エイリアスを正規化します。
    /// </summary>
    /// <param name="req">正規化対象の <see cref="ServerSettingsUpdateRequest"/>。</param>
    /// <returns>正規化済みの <see cref="ServerSettingsUpdateRequest"/>。</returns>
    /// <remarks>
    /// 注意点：ポートやフラグの互換プロパティを同期し、文字列のトリム、IP リストの重複除去、数値範囲（<c>MaxLogFileSizeMb</c> や <c>AdminSessionTimeoutSeconds</c> 等）のクランプを行います。
    /// </remarks>
    private static ServerSettingsUpdateRequest NormalizeSettingsRequest(ServerSettingsUpdateRequest req)
    {
        int explicitPort = req.ExplicitFtpsPort ?? req.FtpPort;
        int mgmtPort = req.ManagementPort ?? (req.ManagementHttpsPort is >= 1 and <= 65_535 ? req.ManagementHttpsPort : 8443);
        bool plainEnabled = req.PlainFtpEnabled ?? req.AllowPlaintextFtp;
        int maxNormal = req.MaxNormalUsers ?? req.MaxConnections;
        string[] addIps = (req.AdditionalServerIps ?? []).Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] exIps = (req.ExcludedIps ?? []).Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] mgmtBindAddrs = req.ManagementBindAddresses is null
            ? DefaultManagementBindAddresses
            : req.ManagementBindAddresses
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .Select(s => IPAddress.TryParse(s, out IPAddress? parsedIp) ? parsedIp.ToString() : s)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        if (mgmtBindAddrs.Length == 0)
        {
            mgmtBindAddrs = DefaultManagementBindAddresses;
        }

        bool alwaysAllowLocalhost = req.ManagementAlwaysAllowLocalhost ?? true;
        string[] allowedClients = req.ManagementAllowedClients is null
            ? ManagementAccessControlService.DefaultAllowedClients
            : req.ManagementAllowedClients
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

        JinraiFtpdLogLevel parsedFileLevel = JinraiFtpdLogLevelParser.ParseOrDefault(req.FileLogLevel, JinraiFtpdLogLevel.Info);
        ServerBindConfiguration bindCfg = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(
            req.BindIpFamily,
            req.Ipv4BindMode,
            req.Ipv4CustomAddress,
            req.Ipv6BindMode,
            req.Ipv6CustomAddress,
            req.BindAddress);

        return req with
        {
            FtpPort = explicitPort,
            ExplicitFtpsPort = explicitPort,
            ManagementHttpsPort = mgmtPort,
            ManagementPort = mgmtPort,
            ManagementBindAddresses = mgmtBindAddrs,
            ManagementAllowedClients = allowedClients,
            ManagementAlwaysAllowLocalhost = alwaysAllowLocalhost,
            AllowPlaintextFtp = plainEnabled,
            PlainFtpEnabled = plainEnabled,
            MaxConnections = maxNormal,
            MaxNormalUsers = maxNormal,
            BindAddress = bindCfg.LegacyBindAddress,
            BindIpFamily = bindCfg.BindIpFamily,
            Ipv4BindMode = bindCfg.Ipv4BindMode,
            Ipv4CustomAddress = bindCfg.Ipv4CustomAddress,
            Ipv6BindMode = bindCfg.Ipv6BindMode,
            Ipv6CustomAddress = bindCfg.Ipv6CustomAddress,
            ServerName = string.IsNullOrWhiteSpace(req.ServerName) ? "JinraiFTPD" : req.ServerName.Trim(),
            TlsVersionPolicy = req.TlsVersionPolicy is "Tls13Only" ? "Tls13Only" : "Tls12And13",
            IpCheckMode = req.IpCheckMode is "AfterLogin" or "None" ? req.IpCheckMode : "Strict",
            PasvExternalIp = string.IsNullOrWhiteSpace(req.PasvExternalIp) ? null : req.PasvExternalIp.Trim(),
            AdditionalServerIps = addIps,
            ExcludedIps = exIps,
            LogDirectory = string.IsNullOrWhiteSpace(req.LogDirectory) ? "logs" : req.LogDirectory.Trim(),
            FileLogLevel = JinraiFtpdLogLevelParser.ToLabel(parsedFileLevel),
            MaxLogFileSizeMb = Math.Clamp(req.MaxLogFileSizeMb, 1, 10_240),
            LogRetentionDays = Math.Clamp(req.LogRetentionDays, 0, 3650),
            LogCompressArchive = req.LogCompressArchive ?? true,
            AdminSessionTimeoutSeconds = req.AdminSessionTimeoutSeconds <= 0 ? 0 : Math.Clamp(req.AdminSessionTimeoutSeconds, 30, 31_536_000),
            AdminLockoutEnabled = req.AdminLockoutEnabled ?? true,
            AdminMaxFailedAttempts = Math.Clamp(req.AdminMaxFailedAttempts ?? 5, 1, 1000),
            AdminLockoutDurationHours = Math.Clamp(req.AdminLockoutDurationHours ?? 0, 0, 87_600),
            FtpLockoutEnabled = req.FtpLockoutEnabled ?? true,
            FtpMaxFailedAttempts = Math.Clamp(req.FtpMaxFailedAttempts ?? 5, 1, 1000),
            FtpLockoutDurationHours = Math.Clamp(req.FtpLockoutDurationHours ?? 0, 0, 87_600),
            AdminConcurrentSessionPolicy = AdminConcurrentSessionPolicies.Normalize(req.AdminConcurrentSessionPolicy),
            DisplayTimeZone = DisplayTimeZoneHelper.Normalize(req.DisplayTimeZone),
            NotifyOnTlsAutoRenewFailure = req.NotifyOnTlsAutoRenewFailure ?? true,
            NotifyOnTlsCertExpiring = req.NotifyOnTlsCertExpiring ?? true,
            NotifyOnLoginBruteForce = req.NotifyOnLoginBruteForce ?? true,
            NotifyOnServerLifecycle = req.NotifyOnServerLifecycle ?? false,
            NotifyOnStorageWarning = req.NotifyOnStorageWarning ?? true,
            NotificationCooldownSeconds = Math.Clamp(req.NotificationCooldownSeconds ?? 300, 0, 86_400),
            NotificationWebhookEnabled = req.NotificationWebhookEnabled ?? false,
            NotificationWebhookType = NotificationWebhookTypes.Normalize(req.NotificationWebhookType),
            NotificationWebhookUrl = string.IsNullOrWhiteSpace(req.NotificationWebhookUrl) ? null : req.NotificationWebhookUrl.Trim(),
            NotificationEmailEnabled = req.NotificationEmailEnabled ?? false,
            NotificationSmtpHost = string.IsNullOrWhiteSpace(req.NotificationSmtpHost) ? null : req.NotificationSmtpHost.Trim(),
            NotificationSmtpPort = req.NotificationSmtpPort is >= 1 and <= 65_535 ? req.NotificationSmtpPort.Value : 587,
            NotificationSmtpSecurity = NotificationSmtpSecurityModes.Normalize(req.NotificationSmtpSecurity),
            NotificationSmtpUsername = string.IsNullOrWhiteSpace(req.NotificationSmtpUsername) ? null : req.NotificationSmtpUsername.Trim(),
            NotificationSmtpPassword = null,
            NotificationSmtpPasswordEnc = req.NotificationSmtpPasswordEnc,
            NotificationEmailFrom = string.IsNullOrWhiteSpace(req.NotificationEmailFrom) ? null : req.NotificationEmailFrom.Trim(),
            NotificationEmailTo = string.IsNullOrWhiteSpace(req.NotificationEmailTo)
                ? null
                : string.Join(", ", NotificationPayloadFormatter.ParseEmailRecipients(req.NotificationEmailTo)),
            AutoIpBlockEnabled = req.AutoIpBlockEnabled ?? true,
            AutoIpBlockMaxFailures = Math.Clamp(req.AutoIpBlockMaxFailures ?? 5, 1, 100),
            AutoIpBlockWindowMinutes = Math.Clamp(req.AutoIpBlockWindowMinutes ?? 10, 1, 1440),
            AutoIpBlockDurationMinutes = Math.Clamp(req.AutoIpBlockDurationMinutes ?? 30, 0, 525_600),
            AutoIpBlockMonitorFtp = req.AutoIpBlockMonitorFtp ?? true,
            AutoIpBlockMonitorManagement = req.AutoIpBlockMonitorManagement ?? true,
            AutoIpBlockWhitelist = IpAddressCidrHelper.NormalizeWhitelistEntries(req.AutoIpBlockWhitelist),
        };
    }

    /// <summary>
    /// [ToServerSettingsDto] サーバー設定リクエストと設定世代番号から API レスポンス用の DTO を構築します。
    /// </summary>
    /// <param name="req">変換元の <see cref="ServerSettingsUpdateRequest"/>。</param>
    /// <param name="generation">現在の設定世代番号。</param>
    /// <param name="requiresRestart">再起動が必要な管理待受アドレス・ポート変更が行われた場合は true。</param>
    /// <param name="currentClientIp">現在の接続元 IP アドレス文字列表現（任意）。</param>
    /// <returns>構築された <see cref="ServerSettingsDto"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static ServerSettingsDto ToServerSettingsDto(
        ServerSettingsUpdateRequest req,
        long generation,
        bool requiresRestart = false,
        string? currentClientIp = null)
    {
        int explicitPort = req.ExplicitFtpsPort ?? req.FtpPort;
        int mgmtPort = req.ManagementPort ?? req.ManagementHttpsPort;
        bool plainEnabled = req.PlainFtpEnabled ?? req.AllowPlaintextFtp;
        int maxNormal = req.MaxNormalUsers ?? req.MaxConnections;

        return new ServerSettingsDto(
            FtpPort: explicitPort,
            ImplicitFtpsPort: req.ImplicitFtpsPort,
            ManagementHttpsPort: mgmtPort,
            PasvPortMin: req.PasvPortMin,
            PasvPortMax: req.PasvPortMax,
            AllowPlaintextFtp: plainEnabled,
            RequireProtP: req.RequireProtP,
            MaxConnections: maxNormal,
            MaxConnectionsPerIp: req.MaxConnectionsPerIp,
            Generation: generation,
            PasvExternalIp: req.PasvExternalIp,
            IdleTimeoutSeconds: req.IdleTimeoutSeconds,
            BindAddress: req.BindAddress,
            ServerName: req.ServerName,
            TlsVersionPolicy: req.TlsVersionPolicy,
            ExplicitFtpsEnabled: req.ExplicitFtpsEnabled,
            ExplicitFtpsPort: explicitPort,
            ImplicitFtpsEnabled: req.ImplicitFtpsEnabled,
            PlainFtpEnabled: plainEnabled,
            PlainFtpPort: req.PlainFtpPort,
            AutoDetectExternalIp: req.AutoDetectExternalIp,
            IpCheckMode: req.IpCheckMode,
            MaxNormalUsers: maxNormal,
            ShowHiddenFiles: req.ShowHiddenFiles,
            CheckDataConnectionIp: req.CheckDataConnectionIp,
            EnableReverseDnsLookup: req.EnableReverseDnsLookup,
            DisableNoopCommand: req.DisableNoopCommand,
            EnableUploadCrc32Check: req.EnableUploadCrc32Check,
            ShowUnauthorizedFiles: req.ShowUnauthorizedFiles,
            GlobalDownloadSpeedLimitKbps: req.GlobalDownloadSpeedLimitKbps,
            GlobalUploadSpeedLimitKbps: req.GlobalUploadSpeedLimitKbps,
            InputPacketQuotaEnabled: req.InputPacketQuotaEnabled,
            InputPacketQuotaMb: req.InputPacketQuotaMb,
            InputPacketWindowMinutes: req.InputPacketWindowMinutes,
            OutputPacketQuotaEnabled: req.OutputPacketQuotaEnabled,
            OutputPacketQuotaMb: req.OutputPacketQuotaMb,
            OutputPacketWindowMinutes: req.OutputPacketWindowMinutes,
            AutoMultiIpDataConnection: req.AutoMultiIpDataConnection,
            AdditionalServerIps: req.AdditionalServerIps ?? [],
            ExcludedIps: req.ExcludedIps ?? [],
            EnableFileLogging: req.EnableFileLogging,
            LogDirectory: req.LogDirectory,
            FileLogLevel: req.FileLogLevel,
            MaxLogFileSizeMb: req.MaxLogFileSizeMb,
            LogRetentionDays: req.LogRetentionDays,
            AdminSessionTimeoutSeconds: req.AdminSessionTimeoutSeconds,
            ManagementBindAddresses: req.ManagementBindAddresses ?? DefaultManagementBindAddresses,
            ManagementPort: mgmtPort,
            RequiresRestart: requiresRestart,
            ManagementAllowedClients: req.ManagementAllowedClients ?? ManagementAccessControlService.DefaultAllowedClients,
            ManagementAlwaysAllowLocalhost: req.ManagementAlwaysAllowLocalhost ?? true,
            CurrentClientIp: currentClientIp,
            AdminLockoutEnabled: req.AdminLockoutEnabled ?? true,
            AdminMaxFailedAttempts: req.AdminMaxFailedAttempts ?? 5,
            AdminLockoutDurationHours: req.AdminLockoutDurationHours ?? 0,
            FtpLockoutEnabled: req.FtpLockoutEnabled ?? true,
            FtpMaxFailedAttempts: req.FtpMaxFailedAttempts ?? 5,
            FtpLockoutDurationHours: req.FtpLockoutDurationHours ?? 0,
            AdminConcurrentSessionPolicy: AdminConcurrentSessionPolicies.Normalize(req.AdminConcurrentSessionPolicy),
            DisplayTimeZone: DisplayTimeZoneHelper.Normalize(req.DisplayTimeZone),
            BindIpFamily: BindIpFamilies.Normalize(req.BindIpFamily),
            Ipv4BindMode: IpBindModes.Normalize(req.Ipv4BindMode),
            Ipv4CustomAddress: req.Ipv4CustomAddress,
            Ipv6BindMode: IpBindModes.Normalize(req.Ipv6BindMode),
            Ipv6CustomAddress: req.Ipv6CustomAddress,
            NotifyOnTlsAutoRenewFailure: req.NotifyOnTlsAutoRenewFailure ?? true,
            NotifyOnTlsCertExpiring: req.NotifyOnTlsCertExpiring ?? true,
            NotifyOnLoginBruteForce: req.NotifyOnLoginBruteForce ?? true,
            NotifyOnServerLifecycle: req.NotifyOnServerLifecycle ?? false,
            NotifyOnStorageWarning: req.NotifyOnStorageWarning ?? true,
            NotificationCooldownSeconds: req.NotificationCooldownSeconds ?? 300,
            NotificationWebhookEnabled: req.NotificationWebhookEnabled ?? false,
            NotificationWebhookType: NotificationWebhookTypes.Normalize(req.NotificationWebhookType),
            NotificationWebhookUrl: req.NotificationWebhookUrl,
            NotificationEmailEnabled: req.NotificationEmailEnabled ?? false,
            NotificationSmtpHost: req.NotificationSmtpHost,
            NotificationSmtpPort: req.NotificationSmtpPort ?? 587,
            NotificationSmtpSecurity: NotificationSmtpSecurityModes.Normalize(req.NotificationSmtpSecurity),
            NotificationSmtpUsername: req.NotificationSmtpUsername,
            NotificationSmtpPasswordConfigured: !string.IsNullOrWhiteSpace(req.NotificationSmtpPasswordEnc),
            NotificationEmailFrom: req.NotificationEmailFrom,
            NotificationEmailTo: req.NotificationEmailTo,
            AutoIpBlockEnabled: req.AutoIpBlockEnabled ?? true,
            AutoIpBlockMaxFailures: req.AutoIpBlockMaxFailures ?? 5,
            AutoIpBlockWindowMinutes: req.AutoIpBlockWindowMinutes ?? 10,
            AutoIpBlockDurationMinutes: req.AutoIpBlockDurationMinutes ?? 30,
            AutoIpBlockMonitorFtp: req.AutoIpBlockMonitorFtp ?? true,
            AutoIpBlockMonitorManagement: req.AutoIpBlockMonitorManagement ?? true,
            AutoIpBlockWhitelist: req.AutoIpBlockWhitelist ?? IpAddressCidrHelper.DefaultWhitelist,
            LogCompressArchive: req.LogCompressArchive ?? true);
    }

    /// <summary>
    /// [ExtractIpBlockPolicy] 保存済み <c>ftp.settings</c> JSON から自動 IP ブロックランタイムポリシーを構築します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された設定 JSON 文字列。</param>
    /// <returns>構築された <see cref="IpBlockPolicyConfiguration"/>。</returns>
    public static IpBlockPolicyConfiguration ExtractIpBlockPolicy(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return new IpBlockPolicyConfiguration(WhitelistEntries: [.. IpAddressCidrHelper.DefaultWhitelist]);
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return new IpBlockPolicyConfiguration(WhitelistEntries: [.. IpAddressCidrHelper.DefaultWhitelist]);
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            return new IpBlockPolicyConfiguration(
                Enabled: norm.AutoIpBlockEnabled ?? true,
                MaxFailedAttempts: norm.AutoIpBlockMaxFailures ?? 5,
                WindowMinutes: norm.AutoIpBlockWindowMinutes ?? 10,
                BlockDurationMinutes: norm.AutoIpBlockDurationMinutes ?? 30,
                MonitorFtpLogin: norm.AutoIpBlockMonitorFtp ?? true,
                MonitorManagementLogin: norm.AutoIpBlockMonitorManagement ?? true,
                WhitelistEntries: norm.AutoIpBlockWhitelist ?? IpAddressCidrHelper.DefaultWhitelist);
        }
        catch
        {
            return new IpBlockPolicyConfiguration(WhitelistEntries: [.. IpAddressCidrHelper.DefaultWhitelist]);
        }
    }

    /// <summary>
    /// [ExtractNotificationConfiguration] 保存済み <c>ftp.settings</c> JSON から復号済みパスワードを含む通知ランタイム設定を構築します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された設定 JSON 文字列。</param>
    /// <param name="secretProtector">SMTP パスワード復号用の <see cref="CertificateSecretProtector"/>。</param>
    /// <returns>構築された <see cref="NotificationRuntimeConfiguration"/>。</returns>
    public static NotificationRuntimeConfiguration ExtractNotificationConfiguration(
        string? settingsJson,
        CertificateSecretProtector secretProtector)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return new NotificationRuntimeConfiguration();
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return new NotificationRuntimeConfiguration();
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            string? decryptedPassword = null;
            if (!string.IsNullOrWhiteSpace(norm.NotificationSmtpPasswordEnc))
            {
                try
                {
                    decryptedPassword = secretProtector.Unprotect(norm.NotificationSmtpPasswordEnc);
                }
                catch
                {
                    decryptedPassword = null;
                }
            }

            return new NotificationRuntimeConfiguration(
                ServerName: string.IsNullOrWhiteSpace(norm.ServerName) ? "JinraiFTPD" : norm.ServerName,
                CooldownSeconds: norm.NotificationCooldownSeconds ?? 300,
                NotifyOnTlsAutoRenewFailure: norm.NotifyOnTlsAutoRenewFailure ?? true,
                NotifyOnTlsCertExpiring: norm.NotifyOnTlsCertExpiring ?? true,
                NotifyOnLoginBruteForce: norm.NotifyOnLoginBruteForce ?? true,
                NotifyOnServerLifecycle: norm.NotifyOnServerLifecycle ?? false,
                NotifyOnStorageWarning: norm.NotifyOnStorageWarning ?? true,
                WebhookEnabled: norm.NotificationWebhookEnabled ?? false,
                WebhookType: NotificationWebhookTypes.Normalize(norm.NotificationWebhookType),
                WebhookUrl: norm.NotificationWebhookUrl,
                EmailEnabled: norm.NotificationEmailEnabled ?? false,
                SmtpHost: norm.NotificationSmtpHost,
                SmtpPort: norm.NotificationSmtpPort ?? 587,
                SmtpSecurity: NotificationSmtpSecurityModes.Normalize(norm.NotificationSmtpSecurity),
                SmtpUsername: norm.NotificationSmtpUsername,
                SmtpPassword: decryptedPassword,
                EmailFrom: norm.NotificationEmailFrom,
                EmailTo: norm.NotificationEmailTo);
        }
        catch
        {
            return new NotificationRuntimeConfiguration();
        }
    }

    private static async Task<string> ResolveCurrentServerNameAsync(JinraiFtpdDbContext db, CancellationToken ct)
    {
        try
        {
            SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
            if (setting is not null && !string.IsNullOrWhiteSpace(setting.Value))
            {
                ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(setting.Value);
                if (!string.IsNullOrWhiteSpace(parsed?.ServerName))
                {
                    return parsed.ServerName.Trim();
                }
            }
        }
        catch
        {
            // Fall back to default product name
        }

        return "JinraiFTPD";
    }

    /// <summary>
    /// [BuildRuntimeSnapshot] 設定 JSON 文字列と世代番号からランタイム通知用の設定スナップショットを構築します。
    /// </summary>
    /// <param name="settingsJson">シリアライズされたサーバー設定 JSON 文字列。</param>
    /// <param name="generation">設定世代番号。</param>
    /// <returns>構築された <see cref="ServerSettingsRuntimeSnapshot"/>。</returns>
    /// <remarks>
    /// 注意点：JSON のデシリアライズ結果が <see langword="null"/> または例外が発生した場合は例外を送出せず、既定値のスナップショットを返します。
    /// </remarks>
    public static ServerSettingsRuntimeSnapshot BuildRuntimeSnapshot(string settingsJson, long generation)
    {
        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            return parsed is null
                ? ServerSettingsRuntimeSnapshot.CreateDefault(generation)
                : BuildRuntimeSnapshot(NormalizeSettingsRequest(parsed), generation);
        }
        catch
        {
            return ServerSettingsRuntimeSnapshot.CreateDefault(generation);
        }
    }

    /// <summary>
    /// [BuildRuntimeSnapshot] 正規化済みサーバー設定リクエストと世代番号からランタイム通知用の設定スナップショットを構築します。
    /// </summary>
    /// <param name="req">設定元となる <see cref="ServerSettingsUpdateRequest"/>。</param>
    /// <param name="generation">設定世代番号。</param>
    /// <returns>構築された <see cref="ServerSettingsRuntimeSnapshot"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static ServerSettingsRuntimeSnapshot BuildRuntimeSnapshot(ServerSettingsUpdateRequest req, long generation)
    {
        int explicitPort = req.ExplicitFtpsPort ?? req.FtpPort;
        bool plainEnabled = req.PlainFtpEnabled ?? req.AllowPlaintextFtp;
        int maxNormal = req.MaxNormalUsers ?? req.MaxConnections;

        return new ServerSettingsRuntimeSnapshot(
            Generation: generation,
            BindAddress: string.IsNullOrWhiteSpace(req.BindAddress) ? "0.0.0.0" : req.BindAddress,
            ServerName: string.IsNullOrWhiteSpace(req.ServerName) ? "JinraiFTPD" : req.ServerName,
            TlsVersionPolicy: req.TlsVersionPolicy,
            ExplicitFtpsEnabled: req.ExplicitFtpsEnabled,
            ExplicitFtpsPort: explicitPort,
            ImplicitFtpsEnabled: req.ImplicitFtpsEnabled,
            ImplicitFtpsPort: req.ImplicitFtpsPort,
            PlainFtpEnabled: plainEnabled,
            PlainFtpPort: req.PlainFtpPort,
            ManagementHttpsPort: req.ManagementHttpsPort,
            RequireProtP: req.RequireProtP,
            PasvExternalIp: req.PasvExternalIp,
            AutoDetectExternalIp: req.AutoDetectExternalIp,
            IpCheckMode: req.IpCheckMode,
            MaxNormalUsers: maxNormal,
            MaxConnectionsPerIp: req.MaxConnectionsPerIp,
            PasvPortMin: req.PasvPortMin,
            PasvPortMax: req.PasvPortMax,
            IdleTimeoutSeconds: req.IdleTimeoutSeconds,
            ShowHiddenFiles: req.ShowHiddenFiles,
            CheckDataConnectionIp: req.CheckDataConnectionIp,
            EnableReverseDnsLookup: req.EnableReverseDnsLookup,
            DisableNoopCommand: req.DisableNoopCommand,
            EnableUploadCrc32Check: req.EnableUploadCrc32Check,
            ShowUnauthorizedFiles: req.ShowUnauthorizedFiles,
            GlobalDownloadSpeedLimitKbps: req.GlobalDownloadSpeedLimitKbps,
            GlobalUploadSpeedLimitKbps: req.GlobalUploadSpeedLimitKbps,
            InputPacketQuotaEnabled: req.InputPacketQuotaEnabled,
            InputPacketQuotaMb: req.InputPacketQuotaMb,
            InputPacketWindowMinutes: req.InputPacketWindowMinutes,
            OutputPacketQuotaEnabled: req.OutputPacketQuotaEnabled,
            OutputPacketQuotaMb: req.OutputPacketQuotaMb,
            OutputPacketWindowMinutes: req.OutputPacketWindowMinutes,
            AutoMultiIpDataConnection: req.AutoMultiIpDataConnection,
            AdditionalServerIps: req.AdditionalServerIps ?? [],
            ExcludedIps: req.ExcludedIps ?? [],
            EnableFileLogging: req.EnableFileLogging,
            LogDirectory: req.LogDirectory,
            FileLogLevel: req.FileLogLevel,
            MaxLogFileSizeMb: req.MaxLogFileSizeMb,
            LogRetentionDays: req.LogRetentionDays,
            AdminSessionTimeoutSeconds: req.AdminSessionTimeoutSeconds,
            AdminLockoutEnabled: req.AdminLockoutEnabled ?? true,
            AdminMaxFailedAttempts: req.AdminMaxFailedAttempts ?? 5,
            AdminLockoutDurationHours: req.AdminLockoutDurationHours ?? 0,
            FtpLockoutEnabled: req.FtpLockoutEnabled ?? true,
            FtpMaxFailedAttempts: req.FtpMaxFailedAttempts ?? 5,
            FtpLockoutDurationHours: req.FtpLockoutDurationHours ?? 0,
            AdminConcurrentSessionPolicy: AdminConcurrentSessionPolicies.Normalize(req.AdminConcurrentSessionPolicy),
            DisplayTimeZone: DisplayTimeZoneHelper.Normalize(req.DisplayTimeZone),
            BindIpFamily: BindIpFamilies.Normalize(req.BindIpFamily),
            Ipv4BindMode: IpBindModes.Normalize(req.Ipv4BindMode),
            Ipv4CustomAddress: req.Ipv4CustomAddress,
            Ipv6BindMode: IpBindModes.Normalize(req.Ipv6BindMode),
            Ipv6CustomAddress: req.Ipv6CustomAddress,
            LogCompressArchive: req.LogCompressArchive ?? true);
    }

    /// <summary>
    /// [GetLocalLanIpv4Addresses] 稼働中の非ループバックネットワークインターフェースからローカル LAN の IPv4 アドレス一覧を取得します。
    /// </summary>
    /// <returns>カンマ区切りの IPv4 アドレス文字列。取得できない場合や例外発生時は "127.0.0.1"。</returns>
    /// <remarks>
    /// 注意点：ネットワーク情報の取得で例外が発生した場合は捕捉し、ループバックアドレスをフォールバックとして返します。
    /// </remarks>
    private static string GetLocalLanIpv4Addresses()
    {
        try
        {
            var ips = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(u.Address))
                .Select(u => u.Address.ToString())
                .Distinct()
                .ToArray();
            return ips.Length > 0 ? string.Join(", ", ips) : "127.0.0.1";
        }
        catch
        {
            return "127.0.0.1";
        }
    }

    /// <summary>
    /// [FormatDurationReadable] 経過時間を人間が読みやすい形式（例: 1hr 2min 3sec）にフォーマットします。
    /// </summary>
    /// <param name="ts">フォーマット対象の時間間隔。</param>
    /// <returns>読みやすい形式の経過時間文字列。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。負の <see cref="TimeSpan"/> が渡された場合は 0 秒として扱います。
    /// </remarks>
    private static string FormatDurationReadable(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        if (ts.TotalHours >= 1)
            return $"{(int)ts.TotalHours}hr {ts.Minutes}min {ts.Seconds}sec";
        if (ts.TotalMinutes >= 1)
            return $"{ts.Minutes}min {ts.Seconds}sec";
        return $"{ts.Seconds}sec";
    }

    /// <summary>
    /// [FormatDurationCompact] 残り時間等をコロン区切りのコンパクト形式（HH:mm:ss または mm:ss）にフォーマットします。
    /// </summary>
    /// <param name="ts">フォーマット対象の時間間隔。</param>
    /// <returns>コンパクト形式の時間文字列。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。負の <see cref="TimeSpan"/> が渡された場合は 0 秒として扱います。
    /// </remarks>
    private static string FormatDurationCompact(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    /// <summary>
    /// [ToAcmeErrorResult] ACME / 証明書管理エンドポイントの失敗結果を構造化 <see cref="AcmeOperationErrorResponse"/> JSON 応答へ変換します。
    /// </summary>
    /// <param name="statusCode">HTTP ステータスコード。</param>
    /// <param name="fallbackMessage">既定のエラーメッセージ。</param>
    /// <param name="details">構造化エラー詳細（存在する場合）。</param>
    /// <param name="exception">キャッチされた未処理例外（任意）。</param>
    /// <returns>JSON 形式の HTTP 応答結果。</returns>
    private static IResult ToAcmeErrorResult(
        int statusCode,
        string? fallbackMessage,
        AcmeOperationErrorResponse? details,
        Exception? exception = null)
    {
        bool isServerError = statusCode >= StatusCodes.Status500InternalServerError;
        string msg = details?.Message is { Length: > 0 } dm
            ? dm
            : (!string.IsNullOrWhiteSpace(fallbackMessage)
                ? fallbackMessage
                : (isServerError ? GlobalExceptionHandlingMiddleware.SafeInternalErrorMessage : "証明書管理操作に失敗しました。"));

        // クライアントへ未処理例外の型名や生メッセージを露出させない
        AcmeOperationErrorResponse payload = details ?? new AcmeOperationErrorResponse(
            Message: msg,
            Error: msg,
            AcmeErrorType: null,
            AcmeErrorDetail: null,
            DiagnosticLogs: null);
        _ = exception;

        return Results.Json(payload, statusCode: statusCode);
    }
}

