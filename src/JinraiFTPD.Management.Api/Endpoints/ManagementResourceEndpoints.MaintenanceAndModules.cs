// ============================================================================
// ファイル名 : ManagementResourceEndpoints.MaintenanceAndModules.cs
// 機能概要   : モジュール管理・認証プロバイダ・メンテナンスモード・再起動/停止・一時ファイル GC エンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-26
// ============================================================================
using System.Security.Claims;
using System.Text.Json;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Auth;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Infrastructure.BackgroundServices;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapMaintenanceAndModuleEndpoints] モジュール管理・認証プロバイダ一覧・メンテナンスモード・再起動/停止・一時ファイル GC エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapMaintenanceAndModuleEndpoints(RouteGroupBuilder group)
    {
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

        group.MapPost("/maintenance/gc-temp", async (HttpContext http, TempFileGarbageCollectorService? gc, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            TempFileGcCycleResult res = gc is not null
                ? await gc.RunGarbageCollectionCycleDetailedAsync(ct)
                : new TempFileGcCycleResult(0, 0, DateTimeOffset.UtcNow);
            return Results.Ok(new TempGcRunResponse(res.DeletedFiles, res.FreedBytes, res.ExecutedAtUtc));
        });
    }

    /// <summary>
    /// [HandleSystemRestartAsync] サーバーの安全なインプロセス再起動要求を検証し、受理および監査ログ記録を実行します。
    /// </summary>
    /// <param name="req">再起動要求パラメータ。</param>
    /// <param name="maintenance">メンテナンス状態コーディネータ。</param>
    /// <param name="lifecycle">サーバーライフサイクル状態管理。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="http">HTTP コンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>再起動受理結果またはエラー応答。</returns>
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

        const string acceptMsg = "サーバーの安全な再起動を開始しました。進行中の転送完了後、構成を再読み込みして再起動します。";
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

    /// <summary>
    /// [ToMaintenanceResponse] メンテナンス状態スナップショットを API レスポンス DTO へ変換します。
    /// </summary>
    /// <param name="s">メンテナンス状態スナップショット。</param>
    /// <param name="message">任意の補足メッセージ。</param>
    /// <returns>変換された <see cref="MaintenanceStatusResponse"/>。</returns>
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
            s.LifecycleState.ToString());}
