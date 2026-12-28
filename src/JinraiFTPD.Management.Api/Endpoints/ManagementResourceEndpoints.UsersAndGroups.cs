// ============================================================================
// ファイル名 : ManagementResourceEndpoints.UsersAndGroups.cs
// 機能概要   : FTP ユーザー・グループ・管理者アカウント・ロック解除・TOTP 再発行エンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================
using System.Security.Claims;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapUsersAndGroupsEndpoints] FTP ユーザー・グループ・管理者アカウント・ロック解除・TOTP 再発行エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapUsersAndGroupsEndpoints(RouteGroupBuilder group)
    {
        // FTP Users
        group.MapGet("/users", async (HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            List<FtpUserEntity> users = await db.FtpUsers.AsNoTracking().Include(u => u.UserGroups).ToListAsync(ct);
            return Results.Ok(users.Select(ToUserDto));
        });

        group.MapGet("/ftp-users/expiring", async (
            int? withinDays,
            HttpContext http,
            JinraiFtpdDbContext db,
            TimeProvider timeProvider,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            if (withinDays.HasValue
                && withinDays.Value is < AccountExpirySettingsHelper.MinWarningDay or > AccountExpirySettingsHelper.MaxWarningDay)
            {
                return Results.BadRequest(new
                {
                    error = $"withinDays は {AccountExpirySettingsHelper.MinWarningDay}〜{AccountExpirySettingsHelper.MaxWarningDay} の範囲で指定してください。",
                });
            }

            int effectiveWithinDays = withinDays ?? await ResolveMaxWarningDaysForQueryAsync(db, ct);
            List<FtpUserEntity> users = await db.FtpUsers
                .AsNoTracking()
                .Where(u => u.IsEnabled && u.ExpiresAt != null)
                .ToListAsync(ct);

            return Results.Ok(AccountExpiryMonitorService.BuildExpiringUsersList(
                users,
                timeProvider.GetUtcNow(),
                effectiveWithinDays));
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
                return Results.BadRequest(new { error = "新規作成時はパスワード(8文字以上)が必須です。" });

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
                MaxConcurrentConnections = req.MaxConcurrentConnections ?? 0,
                IpAccessRulesJson = IpCidrRuleEvaluator.SerializeRules(
                    IpCidrRuleEvaluator.ValidateRules(req.IpAccessRules, "ユーザー").NormalizedRules),
                AccessScheduleJson = AccessScheduleEvaluator.SerializeSchedule(
                    AccessScheduleEvaluator.ValidateSchedule(req.AccessSchedule).NormalizedSchedule),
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
            if (req.MaxConcurrentConnections.HasValue)
                entity.MaxConcurrentConnections = req.MaxConcurrentConnections.Value;
            if (req.IpAccessRules is not null)
            {
                IReadOnlyList<IpAccessRule> normRules = IpCidrRuleEvaluator.ValidateRules(req.IpAccessRules, "ユーザー").NormalizedRules;
                entity.IpAccessRulesJson = IpCidrRuleEvaluator.SerializeRules(normRules);
                if (req.AllowedIpPatterns is null && normRules.Count == 0)
                {
                    entity.AllowedIpPatterns = string.Empty;
                }
            }
            if (req.AccessSchedule is not null)
            {
                AccessTimeSchedule? normSchedule = AccessScheduleEvaluator.ValidateSchedule(req.AccessSchedule).NormalizedSchedule;
                entity.AccessScheduleJson = AccessScheduleEvaluator.SerializeSchedule(normSchedule);
            }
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

        group.MapPut("/groups/{id:guid}", async (
            Guid id,
            FtpGroupUpsertRequest req,
            FtpGroupManagementService groupMgmt,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<FtpGroupDto> res = await groupMgmt.UpdateAsync(id, req, ct);
            if (res.Value is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", GetActorId(http), AuthEndpoints.GetClientIp(http),
                    "GROUP_UPDATE", $"group:{res.Value.Name}", "Success", "{}"), ct);
            }

            return ToAdminOperationResult(res, Results.Ok);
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
            telemetry?.AppendLog(JinraiFtpdLogLevel.Notice, "SECURITY", $"管理者 '{target.Username}' のアカウントロックを解除しました。操作者: {GetActorDisplayName(http)}");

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
            telemetry?.AppendLog(JinraiFtpdLogLevel.Notice, "SECURITY", $"FTP ユーザー '{target.Username}' のアカウントロックを解除しました。操作者: {GetActorDisplayName(http)}");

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
                ct,
                actorDisplayName: GetActorDisplayName(http));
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
                ct,
                actorDisplayName: GetActorDisplayName(http));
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
                ct,
                actorDisplayName: GetActorDisplayName(http));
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
            u.LastFailedLoginAt,
            u.MaxConcurrentConnections,
            IpCidrRuleEvaluator.DeserializeRules(u.IpAccessRulesJson),
            AccessScheduleEvaluator.DeserializeSchedule(u.AccessScheduleJson));
    }

    private static async Task<int> ResolveMaxWarningDaysForQueryAsync(JinraiFtpdDbContext db, CancellationToken ct)
    {
        SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
        if (setting is null || string.IsNullOrWhiteSpace(setting.Value))
        {
            return AccountExpirySettingsHelper.FallbackExpiringQueryDays;
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(setting.Value);
            int[] normalized = AccountExpirySettingsHelper.NormalizeWarningDays(parsed?.AccountExpiryWarningDays);
            return normalized.Length > 0 ? normalized.Max() : AccountExpirySettingsHelper.FallbackExpiringQueryDays;
        }
        catch (JsonException)
        {
            return AccountExpirySettingsHelper.FallbackExpiringQueryDays;
        }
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
}
