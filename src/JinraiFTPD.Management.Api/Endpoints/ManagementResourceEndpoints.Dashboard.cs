// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Dashboard.cs
// 機能概要   : ダッシュボード・システム状態・トラフィック統計・テレメトリ WebSocket・セッション/転送制御エンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2027-01-03
// ============================================================================
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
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
    /// [MapDashboardEndpoints] ダッシュボード・システム状態・トラフィック統計・テレメトリ WebSocket・セッション/転送制御エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapDashboardEndpoints(RouteGroupBuilder group)
    {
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

        group.MapGet("/system/telemetry", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            ISystemTelemetryService telemetryService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await telemetryService.GetTelemetryAsync(db, ct));
        });

        group.MapGet("/system/telemetry/storage", async (
            bool? refresh,
            HttpContext http,
            JinraiFtpdDbContext db,
            IStorageTelemetryService storageService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await storageService.GetStorageTelemetryAsync(db, forceRefresh: refresh == true, ct));
        });

        group.MapGet("/dashboard/layout", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            DashboardLayoutService layoutService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await layoutService.GetLayoutAsync(db, ct));
        });

        group.MapPut("/dashboard/layout", async (
            DashboardLayoutUpdateRequest req,
            HttpContext http,
            JinraiFtpdDbContext db,
            DashboardLayoutService layoutService,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            DashboardLayoutDto saved = await layoutService.SaveLayoutAsync(db, req, ct);
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: GetActorId(http),
                    SourceIp: ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                    Action: "DASHBOARD_LAYOUT_UPDATED",
                    TargetResource: DashboardLayoutService.SettingsKey,
                    Result: "Success",
                    DetailJson: JsonSerializer.Serialize(new
                    {
                        schemaVersion = saved.SchemaVersion,
                        widgetCount = saved.Widgets.Count,
                        visibleCount = saved.Widgets.Count(static w => w.Visible),
                        ignoredStorageMountsCount = saved.IgnoredStorageMounts?.Count ?? 0,
                    })),
                ct);
            return Results.Ok(saved);
        });

        group.MapDelete("/dashboard/layout", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            DashboardLayoutService layoutService,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            DashboardLayoutDto reset = await layoutService.ResetLayoutAsync(db, ct);
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: GetActorId(http),
                    SourceIp: ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                    Action: "DASHBOARD_LAYOUT_RESET",
                    TargetResource: DashboardLayoutService.SettingsKey,
                    Result: "Success",
                    DetailJson: JsonSerializer.Serialize(new { schemaVersion = reset.SchemaVersion })),
                ct);
            return Results.Ok(reset);
        });

        group.MapGet("/system/update-status", async (
            HttpContext http,
            UpdateCheckService updateCheckService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await updateCheckService.GetStatusAsync(ct));
        });

        group.MapPost("/system/update-check", async (
            HttpContext http,
            UpdateCheckService updateCheckService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await updateCheckService.CheckForUpdatesAsync(isManual: true, ct));
        });

        group.MapPut("/system/update-settings", async (
            UpdateCheckSettingsRequest req,
            HttpContext http,
            UpdateCheckService updateCheckService,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            if (req.CheckIntervalHours is < UpdateCheckSettings.MinIntervalHours or > UpdateCheckSettings.MaxIntervalHours)
            {
                return Results.BadRequest(new
                {
                    error = $"確認間隔は {UpdateCheckSettings.MinIntervalHours}〜{UpdateCheckSettings.MaxIntervalHours} 時間の範囲で指定してください。",
                });
            }

            UpdateStatusResponse updated = await updateCheckService.UpdateSettingsAsync(req.Enabled, req.CheckIntervalHours, ct);
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: GetActorId(http),
                    SourceIp: ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                    Action: "UPDATE_CHECK_SETTINGS_UPDATED",
                    TargetResource: UpdateCheckSettings.SettingsKey,
                    Result: "Success",
                    DetailJson: JsonSerializer.Serialize(new
                    {
                        enabled = updated.Enabled,
                        checkIntervalHours = updated.CheckIntervalHours,
                    })),
                ct);
            return Results.Ok(updated);
        });

        group.MapPut("/system/update-notification-preference", async (
            UpdateNotificationPreferenceRequest req,
            HttpContext http,
            UpdateCheckService updateCheckService,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            UpdateStatusResponse updated;
            try
            {
                updated = await updateCheckService.UpdateNotificationPreferenceAsync(
                    req.Action,
                    req.Version,
                    req.SnoozeDays,
                    ct);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: GetActorId(http),
                    SourceIp: ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                    Action: "UPDATE_NOTIFICATION_PREFERENCE_UPDATED",
                    TargetResource: UpdateCheckSettings.SettingsKey,
                    Result: "Success",
                    DetailJson: JsonSerializer.Serialize(new
                    {
                        action = req.Action,
                        skippedVersion = updated.SkippedVersion,
                        snoozedUntilUtc = updated.SnoozedUntilUtc,
                        isSkipped = updated.IsSkipped,
                        isSnoozed = updated.IsSnoozed,
                        shouldShowBanner = updated.ShouldShowBanner,
                    })),
                ct);
            return Results.Ok(updated);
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
                    GroupNames: groupNames,
                    Protocol: string.IsNullOrWhiteSpace(sess.Protocol) ? "FTPS" : sess.Protocol,
                    KeyExchangeAlgorithm: !string.IsNullOrWhiteSpace(live?.KeyExchangeAlgorithm)
                        ? live.KeyExchangeAlgorithm
                        : sess.KeyExchangeAlgorithm,
                    IsPostQuantumKeyExchange: !string.IsNullOrWhiteSpace(live?.KeyExchangeAlgorithm)
                        ? live.IsPostQuantumKeyExchange
                        : sess.IsPostQuantumKeyExchange));
            }

            var portParts = new List<string>();
            if (cfg.ExplicitFtpsEnabled) portParts.Add($"{cfg.ExplicitFtpsPort ?? cfg.FtpPort} (Explicit FTPS)");
            if (cfg.ImplicitFtpsEnabled) portParts.Add($"{cfg.ImplicitFtpsPort} (Implicit FTPS)");
            if (cfg.PlainFtpEnabled ?? cfg.AllowPlaintextFtp) portParts.Add($"{cfg.PlainFtpPort} (Plain FTP)");
            if (cfg.SftpEnabled == true) portParts.Add($"{cfg.SftpPort ?? 2222} (SFTP)");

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

            int[] warningDays = AccountExpirySettingsHelper.NormalizeWarningDays(cfg.AccountExpiryWarningDays);
            int maxWarningDays = warningDays.Length > 0 ? warningDays.Max() : AccountExpirySettingsHelper.FallbackExpiringQueryDays;
            List<FtpUserEntity> expiryCandidates = await db.FtpUsers
                .AsNoTracking()
                .Where(u => u.IsEnabled && u.ExpiresAt != null)
                .ToListAsync(ct);
            IReadOnlyList<ExpiringFtpUserDto> expiringList = AccountExpiryMonitorService.BuildExpiringUsersList(
                expiryCandidates,
                now,
                maxWarningDays);
            int expiredUsersCount = expiringList.Count(static x => x.Status == "expired");
            int expiringUsersCount = expiringList.Count(static x => x.Status == "expiring_soon");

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
                ActiveTransfers: eng?.ActiveTransfers ?? 0,
                ExpiringUsersCount: expiringUsersCount,
                ExpiredUsersCount: expiredUsersCount,
                PreferPostQuantumKeyExchange: cfg.PreferPostQuantumKeyExchange ?? true,
                PostQuantumSessionCount: clients.Count(static c => c.IsPostQuantumKeyExchange));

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
}
