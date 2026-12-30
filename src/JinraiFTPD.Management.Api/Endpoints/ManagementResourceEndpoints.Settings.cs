// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Settings.cs
// 機能概要   : サーバー設定・ネットワーク待受アドレス・通知テスト送信エンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-30
// ============================================================================
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapSettingsEndpoints] サーバー設定・ネットワーク待受アドレス・通知テスト送信エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapSettingsEndpoints(RouteGroupBuilder group)
    {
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
                    $"管理者 '{GetActorDisplayName(http)}' がサーバー設定を更新しました (Generation={setting.Generation}, FileLogLevel={normalized.FileLogLevel}, LogRetentionDays={normalized.LogRetentionDays}, LogCompressArchive={normalized.LogCompressArchive}, AdminSessionTimeoutSeconds={normalized.AdminSessionTimeoutSeconds}, MgmtPort={nextMgmtPort}, MgmtBind=[{string.Join(", ", nextAddrs)}])");
            }

            if (normalized.SftpEnabled == true)
            {
                SshHostKeyService? sshHostKeys = http.RequestServices.GetService<SshHostKeyService>();
                if (sshHostKeys is not null)
                {
                    await sshHostKeys.EnsureActiveHostKeyAsync(ct);
                }
            }

            var notifier = http.RequestServices.GetService<IServerSettingsRuntimeNotifier>();
            if (notifier is not null)
            {
                await notifier.NotifySettingsUpdatedAsync(BuildRuntimeSnapshot(normalized, setting.Generation), ct);
            }

            http.RequestServices.GetService<ManagementTlsPolicyHolder>()?.UpdatePolicy(normalized.TlsVersionPolicy);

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
    }

    /// <summary>
    /// [ResolveCurrentServerNameAsync] 現在の DB 設定からサーバー表示名を取得します。
    /// </summary>
    /// <param name="db">参照対象のデータベースコンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>設定済みサーバー名。未設定または取得失敗時は "JinraiFTPD"。</returns>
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
}
