// ============================================================================
// ファイル名 : AuthEndpoints.cs
// 機能概要   : 管理 API の初期ブートストラップ、パスワード/TOTP/Passkey/公開鍵認証およびセッション管理エンドポイント定義
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// [AuthEndpoints] 管理 API の認証および初期セットアップ関連エンドポイントを登録する静的拡張クラスです。
/// </summary>
public static class AuthEndpoints
{
    /// <summary>
    /// [MapAuthEndpoints] /api/v1 配下にブートストラップ、ログイン、MFA、Passkey、Ed25519 公開鍵認証、セッション状態確認、ログアウトの各エンドポイントをマッピングします。
    /// </summary>
    /// <param name="app">エンドポイントルートビルダー。</param>
    /// <remarks>
    /// 注意点：各エンドポイントは DB 更新・監査ログ記録・HttpOnly Cookie 操作などの副作用を持ちます。
    /// </remarks>
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1");

        group.MapGet("/system/bootstrap-status", async (JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            bool initialized = await db.AdminUsers.AsNoTracking().AnyAsync(ct);
            bool hasPasskeys = initialized && await db.AdminWebAuthnCredentials.AsNoTracking().AnyAsync(ct);
            return Results.Ok(new BootstrapStatusResponse(initialized, hasPasskeys));
        });

        group.MapGet("/system/health", async (JinraiFtpdDbContext db, HttpContext http, CancellationToken ct) =>
        {
            bool initialized = await db.AdminUsers.AsNoTracking().AnyAsync(ct);
            IDashboardTelemetryService? telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
            IMaintenanceCoordinator? maintenance = http.RequestServices.GetService<IMaintenanceCoordinator>();
            EngineTelemetrySnapshot? eng = telemetry?.GetEngineSnapshot();
            bool engineConnected = eng?.IsEngineConnected ?? false;
            string engineStatus = engineConnected ? "Connected" : "Disconnected";
            return Results.Ok(new SystemHealthResponse(
                "Running",
                engineStatus,
                engineConnected,
                initialized,
                IsMaintenanceMode: maintenance?.IsMaintenanceMode ?? false,
                MaintenanceReason: maintenance?.Reason,
                IsShuttingDown: maintenance?.IsShuttingDown ?? false));
        });

        group.MapPost("/auth/bootstrap", async (
            BootstrapRequest req,
            IValidator<BootstrapRequest> validator,
            ManagementSessionService sessions,
            PasswordHasher hasher,
            TotpService totp,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (await db.AdminUsers.AsNoTracking().AnyAsync(ct))
            {
                return Results.Conflict(new { error = "System is already bootstrapped." });
            }

            var valResult = await validator.ValidateAsync(req, ct);
            if (!valResult.IsValid)
            {
                return Results.BadRequest(new { errors = valResult.Errors.Select(e => e.ErrorMessage) });
            }

            if (!sessions.TryConsumeBootstrapToken(req.BootstrapToken))
            {
                return Results.Unauthorized();
            }

            string username = InputSanitizer.TrimText(req.Username);
            string totpSecret = totp.GenerateSecretBase32();
            var admin = new AdminUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = username,
                PasswordHash = hasher.HashPassword(req.Password),
                Role = ManagementRbac.RoleSuperAdmin,
                TotpSecretEnc = totpSecret,
                TotpEnabled = true,
            };

            db.AdminUsers.Add(admin);

            var recoveryCodes = new List<string>(4);
            for (int i = 0; i < 4; i++)
            {
                string code = Convert.ToHexString(RandomNumberGenerator.GetBytes(5));
                recoveryCodes.Add(code);
                db.AdminCredentials.Add(new AdminCredentialEntity
                {
                    Id = Guid.CreateVersion7(),
                    AdminUserId = admin.Id,
                    CredentialType = "RecoveryCode",
                    KeyIdentifier = $"rc-{i + 1}",
                    PublicKeyOrHash = ManagementSessionService.HashApiToken(code),
                });
            }

            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", admin.Id.ToString("D"), GetClientIp(http),
                "SYSTEM_BOOTSTRAP", $"admin:{admin.Username}", "Success", "{}"), ct);

            (string otpauthUri, string qrCodeDataUrl) = TotpQrHelper.CreateOtpauthAndQr(admin.Username, totpSecret);

            return Results.Ok(new BootstrapResponse(admin.Id, admin.Username, admin.Role, totpSecret, otpauthUri, qrCodeDataUrl, recoveryCodes));
        });

        group.MapPost("/auth/login", async (
            LoginRequest req,
            JinraiFtpdDbContext db,
            PasswordHasher hasher,
            ManagementSessionService sessions,
            AccountLockoutPolicyService lockoutPolicy,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            const string genericFailedMsg = "ユーザー名またはパスワードが正しくありません。";
            const string ipBlockedMsg = "ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。";
            string username = InputSanitizer.TrimText(req.Username);
            if (InputSanitizer.ContainsControlCharacters(username) || string.IsNullOrEmpty(username))
            {
                return Results.BadRequest(new { error = "Invalid username." });
            }

            if (string.IsNullOrEmpty(req.Password) || req.Password.Length > PasswordHasher.MaxPasswordLength)
            {
                return Results.BadRequest(new { error = $"パスワードは {PasswordHasher.MaxPasswordLength} 文字以下で入力してください。" });
            }

            string clientIp = GetClientIp(http);
            IIpBlockService? ipBlockService = http.RequestServices.GetService<IIpBlockService>();
            if (ipBlockService is not null && ipBlockService.CheckBlocked(clientIp).IsBlocked)
            {
                return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
            }

            AdminUserEntity? admin = await db.AdminUsers
                .FirstOrDefaultAsync(a => a.Username == username, ct);

            if (admin is null)
            {
                hasher.VerifyDummyPassword(req.Password);
                if (ipBlockService is not null)
                {
                    IpBlockCheckResult blockRes = await ipBlockService.RecordLoginFailureAsync(
                        clientIp,
                        IpBlockLoginSource.Management,
                        username,
                        ct);
                    if (blockRes.IsBlocked)
                    {
                        return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
                    }
                }

                return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            AccountLockoutPolicySnapshot policy = lockoutPolicy.Current;

            if (AccountLockoutPolicyService.IsExpiredLock(admin.IsLocked, admin.LockedUntil, now))
            {
                admin.IsLocked = false;
                admin.LockedUntil = null;
                admin.FailedLoginCount = 0;
                await db.SaveChangesAsync(ct);
            }
            else if (policy.AdminLockoutEnabled && AccountLockoutPolicyService.IsCurrentlyLocked(admin.IsLocked, admin.LockedUntil, now))
            {
                hasher.VerifyDummyPassword(req.Password);
                RecordAdminLockWarnAndTelemetry(http, $"アカウントロックによる拒否(ユーザー名={admin.Username}, IP={clientIp})");
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", admin.Id.ToString("D"), clientIp,
                    "ADMIN_LOGIN_LOCKED", $"admin:{admin.Username}", "Denied", "{}"), ct);
                return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
            }

            bool passwordMatched = false;
            if (string.IsNullOrEmpty(admin.PasswordHash))
            {
                hasher.VerifyDummyPassword(req.Password);
            }
            else
            {
                passwordMatched = hasher.VerifyPassword(req.Password, admin.PasswordHash);
            }

            if (!passwordMatched)
            {
                if (policy.AdminLockoutEnabled)
                {
                    admin.FailedLoginCount++;
                    admin.LastFailedLoginAt = now;
                    if (admin.FailedLoginCount >= policy.AdminMaxFailedAttempts)
                    {
                        admin.IsLocked = true;
                        admin.LockedUntil = AccountLockoutPolicyService.ComputeLockedUntil(now, policy.AdminLockoutDurationHours);
                        await db.SaveChangesAsync(ct);
                        RecordAdminLockWarnAndTelemetry(http, $"管理者アカウントをロックしました(ユーザー名={admin.Username}, 失敗回数={admin.FailedLoginCount}, IP={clientIp})");
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "Admin", admin.Id.ToString("D"), clientIp,
                            "ADMIN_LOCKOUT", $"admin:{admin.Username}", "Locked",
                            $"{{\"failedCount\":{admin.FailedLoginCount}}}"), ct);
                        INotificationService? notificationService = http.RequestServices.GetService<INotificationService>();
                        notificationService?.Publish(new NotificationEvent(
                            EventType: NotificationEventType.LoginBruteForceDetected,
                            Severity: NotificationSeverity.Warning,
                            Title: "管理者ログイン連続失敗を検知",
                            Message: $"管理者アカウント '{admin.Username}' が連続ログイン失敗({admin.FailedLoginCount} 回, IP={clientIp})によりロックされました。",
                            TimestampUtc: now,
                            ServerName: notificationService.GetConfiguration().ServerName,
                            CooldownKey: $"BruteForce:Admin:{admin.Username}"));
                        return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
                    }

                    await db.SaveChangesAsync(ct);
                }

                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", admin.Id.ToString("D"), clientIp,
                    "ADMIN_LOGIN_FAILED", $"admin:{admin.Username}", "Failure", "{}"), ct);
                if (ipBlockService is not null)
                {
                    IpBlockCheckResult blockRes = await ipBlockService.RecordLoginFailureAsync(
                        clientIp,
                        IpBlockLoginSource.Management,
                        admin.Username,
                        ct);
                    if (blockRes.IsBlocked)
                    {
                        return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
                    }
                }
                return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
            }

            admin.FailedLoginCount = 0;
            admin.IsLocked = false;
            admin.LockedUntil = null;
            await db.SaveChangesAsync(ct);

            bool hasPasskeys = await db.AdminWebAuthnCredentials
                .AsNoTracking()
                .AnyAsync(c => c.AdminUserId == admin.Id, ct);

            if (admin.TotpEnabled || hasPasskeys)
            {
                if (sessions.ConcurrentSessionPolicy == AdminConcurrentSessionPolicies.SingleFirstWins
                    && sessions.HasActiveSessionForAdmin(admin.Id))
                {
                    await audit.RecordAsync(new AuditLogEntryInput(
                        "Admin", admin.Id.ToString("D"), clientIp,
                        "ADMIN_LOGIN_CONFLICT", $"admin:{admin.Username}", "Denied",
                        JsonSerializer.Serialize(new { policy = sessions.ConcurrentSessionPolicy, clientType = ResolveClientType(http) })), ct);
                    return Results.Conflict(new { error = "このアカウントはすでに別の端末でログイン中です。" });
                }

                PendingMfaChallenge mfa = sessions.IssueMfaChallenge(admin.Id, admin.Username, admin.Role, admin.TotpSecretEnc);
                return Results.Ok(new LoginResponse(true, mfa.MfaToken, null, admin.Username, admin.Role, hasPasskeys));
            }

            (AdminSessionInfo? session, IResult? conflictResult) = await IssueSessionWithPolicyAsync(
                http, sessions, audit, admin.Id, admin.Username, admin.Role, clientIp, ct);
            if (conflictResult is not null)
            {
                return conflictResult;
            }

            ipBlockService?.ResetFailures(clientIp);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", admin.Id.ToString("D"), clientIp,
                "ADMIN_LOGIN", $"admin:{admin.Username}", "Success", "{}"), ct);

            return Results.Ok(new LoginResponse(false, null, session!.Token, session.Username, session.Role, false));
        });

        group.MapPost("/auth/totp", async (
            TotpVerifyRequest req,
            ManagementSessionService sessions,
            TotpService totp,
            AccountLockoutPolicyService lockoutPolicy,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            const string genericFailedMsg = "ユーザー名またはパスワードが正しくありません。";
            const string ipBlockedMsg = "ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。";
            string clientIp = GetClientIp(http);
            IIpBlockService? ipBlockService = http.RequestServices.GetService<IIpBlockService>();
            if (ipBlockService is not null && ipBlockService.CheckBlocked(clientIp).IsBlocked)
            {
                return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
            }

            if (!sessions.TryPeekMfaChallenge(req.MfaToken, out PendingMfaChallenge? challenge) || challenge is null)
            {
                return Results.Unauthorized();
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            AccountLockoutPolicySnapshot policy = lockoutPolicy.Current;
            AdminUserEntity? admin = await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == challenge.AdminUserId, ct);

            if (admin is not null && AccountLockoutPolicyService.IsExpiredLock(admin.IsLocked, admin.LockedUntil, now))
            {
                admin.IsLocked = false;
                admin.LockedUntil = null;
                admin.FailedLoginCount = 0;
                await db.SaveChangesAsync(ct);
            }
            else if (admin is not null && policy.AdminLockoutEnabled && AccountLockoutPolicyService.IsCurrentlyLocked(admin.IsLocked, admin.LockedUntil, now))
            {
                sessions.TryConsumeMfaChallenge(req.MfaToken, out _);
                RecordAdminLockWarnAndTelemetry(http, $"MFA アカウントロックによる拒否(ユーザー名={admin.Username}, IP={clientIp})");
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", admin.Id.ToString("D"), clientIp,
                    "ADMIN_LOGIN_LOCKED", $"admin:{admin.Username}", "Denied", "{\"stage\":\"MFA\"}"), ct);
                return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
            }

            bool verified = false;
            if (!string.IsNullOrEmpty(challenge.TotpSecret))
            {
                verified = totp.VerifyCode(challenge.AdminUserId.ToString("D"), challenge.TotpSecret, req.Code.Trim());
            }

            if (!verified)
            {
                string codeHash = ManagementSessionService.HashApiToken(req.Code.Trim());
                AdminCredentialEntity? recovery = await db.AdminCredentials
                    .FirstOrDefaultAsync(
                        c => c.AdminUserId == challenge.AdminUserId
                            && c.CredentialType == "RecoveryCode"
                            && c.PublicKeyOrHash == codeHash,
                        ct);

                if (recovery is not null)
                {
                    db.AdminCredentials.Remove(recovery);
                    await db.SaveChangesAsync(ct);
                    verified = true;
                }
            }

            if (!verified)
            {
                if (admin is not null && policy.AdminLockoutEnabled)
                {
                    admin.FailedLoginCount++;
                    admin.LastFailedLoginAt = now;
                    if (admin.FailedLoginCount >= policy.AdminMaxFailedAttempts)
                    {
                        admin.IsLocked = true;
                        admin.LockedUntil = AccountLockoutPolicyService.ComputeLockedUntil(now, policy.AdminLockoutDurationHours);
                        await db.SaveChangesAsync(ct);
                        sessions.TryConsumeMfaChallenge(req.MfaToken, out _);
                        RecordAdminLockWarnAndTelemetry(http, $"管理者アカウントをロックしました(MFA失敗, ユーザー名={admin.Username}, 失敗回数={admin.FailedLoginCount}, IP={clientIp})");
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "Admin", admin.Id.ToString("D"), clientIp,
                            "ADMIN_LOCKOUT", $"admin:{admin.Username}", "Locked",
                            $"{{\"stage\":\"MFA\",\"failedCount\":{admin.FailedLoginCount}}}"), ct);
                        return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
                    }

                    await db.SaveChangesAsync(ct);
                }

                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", challenge.AdminUserId.ToString("D"), clientIp,
                    "ADMIN_LOGIN_MFA_FAILED", $"admin:{challenge.Username}", "Failure", "{}"), ct);
                if (ipBlockService is not null)
                {
                    IpBlockCheckResult blockRes = await ipBlockService.RecordLoginFailureAsync(
                        clientIp,
                        IpBlockLoginSource.Management,
                        challenge.Username,
                        ct);
                    if (blockRes.IsBlocked)
                    {
                        return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
                    }
                }
                return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
            }

            if (!sessions.TryConsumeMfaChallenge(req.MfaToken, out PendingMfaChallenge? consumed) || consumed is null)
            {
                return Results.Unauthorized();
            }

            if (admin is not null && (admin.FailedLoginCount != 0 || admin.IsLocked || admin.LockedUntil is not null))
            {
                admin.FailedLoginCount = 0;
                admin.IsLocked = false;
                admin.LockedUntil = null;
                await db.SaveChangesAsync(ct);
            }

            (AdminSessionInfo? session, IResult? conflictResult) = await IssueSessionWithPolicyAsync(
                http, sessions, audit, consumed.AdminUserId, consumed.Username, consumed.Role, clientIp, ct);
            if (conflictResult is not null)
            {
                return conflictResult;
            }

            ipBlockService?.ResetFailures(clientIp);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", consumed.AdminUserId.ToString("D"), clientIp,
                "ADMIN_LOGIN_MFA", $"admin:{consumed.Username}", "Success", "{}"), ct);

            return Results.Ok(new AuthTokenResponse(session!.Token, session.Username, session.Role, session.ExpiresAtUtc));
        });

        group.MapPost("/auth/pubkey/challenge", async (
            PubkeyChallengeRequest req,
            JinraiFtpdDbContext db,
            Ed25519Service ed25519,
            CancellationToken ct) =>
        {
            string username = InputSanitizer.TrimText(req.Username);
            string keyId = InputSanitizer.TrimText(req.KeyIdentifier);

            bool hasKey = await db.AdminCredentials
                .AsNoTracking()
                .AnyAsync(c =>
                    c.AdminUser.Username == username
                    && c.CredentialType == "Ed25519PublicKey"
                    && c.KeyIdentifier == keyId, ct);

            if (!hasKey)
            {
                return Results.Unauthorized();
            }

            PubkeyChallengeRecord challenge = ed25519.IssueChallenge(username, keyId);
            return Results.Ok(new PubkeyChallengeResponse(
                challenge.ChallengeId,
                Convert.ToBase64String(challenge.NonceBytes),
                challenge.ExpiresAtUtc));
        });

        group.MapPost("/auth/pubkey/verify", async (
            PubkeyVerifyRequest req,
            JinraiFtpdDbContext db,
            Ed25519Service ed25519,
            ManagementSessionService sessions,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            // Single-use nonce consumption happens inside TryConsumeAndVerify before any DB lookup
            if (!ed25519.TryConsumeAndVerify(
                req.ChallengeId,
                req.PublicKeyBase64,
                req.SignatureBase64,
                out PubkeyChallengeRecord? challenge) || challenge is null)
            {
                return Results.Unauthorized();
            }

            AdminCredentialEntity? cred = await db.AdminCredentials
                .AsNoTracking()
                .Include(c => c.AdminUser)
                .FirstOrDefaultAsync(c =>
                    c.AdminUser.Username == challenge.Username
                    && c.CredentialType == "Ed25519PublicKey"
                    && c.KeyIdentifier == challenge.KeyIdentifier
                    && c.PublicKeyOrHash == req.PublicKeyBase64, ct);

            if (cred is null)
            {
                return Results.Unauthorized();
            }

            string clientIp = GetClientIp(http);
            (AdminSessionInfo? session, IResult? conflictResult) = await IssueSessionWithPolicyAsync(
                http, sessions, audit, cred.AdminUser.Id, cred.AdminUser.Username, cred.AdminUser.Role, clientIp, ct);
            if (conflictResult is not null)
            {
                return conflictResult;
            }

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", cred.AdminUser.Id.ToString("D"), clientIp,
                "ADMIN_LOGIN_PUBKEY", $"admin:{cred.AdminUser.Username}", "Success", "{}"), ct);

            return Results.Ok(new AuthTokenResponse(session!.Token, session.Username, session.Role, session.ExpiresAtUtc));
        });

        group.MapPost("/auth/local-bootstrap", async (
            LocalBootstrapRequest req,
            ManagementSessionService sessions,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            IPAddress? remoteIp = http.Connection.RemoteIpAddress;
            if (remoteIp is not null && !IPAddress.IsLoopback(remoteIp))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (!sessions.ValidateLocalBootstrapToken(req.LocalBootstrapToken))
            {
                return Results.Unauthorized();
            }

            AdminUserEntity? superAdmin = await db.AdminUsers
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Role == ManagementRbac.RoleSuperAdmin, ct);

            Guid adminId = superAdmin?.Id ?? Guid.Empty;
            string username = superAdmin?.Username ?? "local-admin";
            (AdminSessionInfo? session, IResult? conflictResult) = await IssueSessionWithPolicyAsync(
                http, sessions, audit, adminId, username, ManagementRbac.RoleSuperAdmin, GetClientIp(http), ct);
            if (conflictResult is not null)
            {
                return conflictResult;
            }

            return Results.Ok(new AuthTokenResponse(session!.Token, session.Username, session.Role, session.ExpiresAtUtc));
        });

        group.MapGet("/auth/session", (ManagementSessionService sessions, HttpContext http) =>
        {
            if (http.User.Identity?.IsAuthenticated != true)
            {
                if (http.Request.Cookies.ContainsKey(ManagementSessionService.SessionCookieName))
                {
                    DeleteSessionCookie(http);
                }

                return Results.Json(
                    new { error = "セッションが終了しました。タイムアウト、強制ログアウト、またはサーバー再起動が行われました。" },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            string? idRaw = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            Guid adminId = Guid.TryParse(idRaw, out Guid parsed) ? parsed : Guid.Empty;
            string username = http.User.FindFirstValue(ClaimTypes.Name) ?? "admin";
            string role = http.User.FindFirstValue(ClaimTypes.Role) ?? ManagementRbac.RoleAuditor;

            return Results.Ok(new SessionStatusResponse(true, adminId, username, role, sessions.SessionTimeoutSeconds));
        });

        group.MapGet("/auth/sessions", (ManagementSessionService sessions, HttpContext http) =>
        {
            if (http.User.Identity?.IsAuthenticated != true
                || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid requesterId))
            {
                return Results.Unauthorized();
            }

            bool isSuperAdmin = string.Equals(
                http.User.FindFirstValue(ClaimTypes.Role),
                ManagementRbac.RoleSuperAdmin,
                StringComparison.Ordinal);
            string? currentToken = ExtractCurrentRequestSessionToken(http);

            IReadOnlyList<ActiveAdminSessionSummary> list = sessions.GetActiveSessions(requesterId, isSuperAdmin, currentToken);
            ActiveAdminSessionDto[] dtos = list.Select(s => new ActiveAdminSessionDto(
                s.SessionId,
                s.AdminUserId,
                s.Username,
                s.Role,
                s.ClientType,
                s.RemoteIpAddress,
                s.CreatedAtUtc,
                s.LastAccessedAtUtc,
                s.IsCurrentSession,
                AdminUsername: s.Username)).ToArray();

            return Results.Ok(dtos);
        });

        group.MapDelete("/auth/sessions/{sessionId}", async (
            string sessionId,
            ManagementSessionService sessions,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (http.User.Identity?.IsAuthenticated != true
                || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid requesterId))
            {
                return Results.Unauthorized();
            }

            string requesterName = http.User.FindFirstValue(ClaimTypes.Name) ?? "admin";
            bool isSuperAdmin = string.Equals(
                http.User.FindFirstValue(ClaimTypes.Role),
                ManagementRbac.RoleSuperAdmin,
                StringComparison.Ordinal);
            string? currentToken = ExtractCurrentRequestSessionToken(http);
            string? currentSessionId = string.IsNullOrWhiteSpace(currentToken)
                ? null
                : ManagementSessionService.ComputeDisplaySessionId(currentToken);

            bool removed = sessions.RevokeSessionById(
                sessionId,
                requesterId,
                isSuperAdmin,
                out ActiveAdminSessionSummary? revoked,
                out bool forbidden);

            if (forbidden)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            if (!removed || revoked is null)
            {
                return Results.NotFound(new { error = "指定されたセッションが見つかりません。" });
            }

            if (!string.IsNullOrEmpty(currentSessionId)
                && string.Equals(revoked.SessionId, currentSessionId, StringComparison.Ordinal))
            {
                DeleteSessionCookie(http);
            }

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                requesterId.ToString("D"),
                GetClientIp(http),
                "ADMIN_SESSION_REVOKE",
                $"admin:{revoked.Username}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    actor = requesterName,
                    targetUsername = revoked.Username,
                    targetIp = revoked.RemoteIpAddress,
                    clientType = revoked.ClientType,
                    sessionId = revoked.SessionId,
                })), ct);

            return Results.Ok(new RevokeSessionResponse(true, revoked.SessionId));
        });

        group.MapPost("/auth/sessions/revoke-others", async (
            ManagementSessionService sessions,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (http.User.Identity?.IsAuthenticated != true
                || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid requesterId))
            {
                return Results.Unauthorized();
            }

            string requesterName = http.User.FindFirstValue(ClaimTypes.Name) ?? "admin";
            bool isSuperAdmin = string.Equals(
                http.User.FindFirstValue(ClaimTypes.Role),
                ManagementRbac.RoleSuperAdmin,
                StringComparison.Ordinal);
            string? currentToken = ExtractCurrentRequestSessionToken(http);

            IReadOnlyList<ActiveAdminSessionSummary> revokedList =
                sessions.RevokeOtherSessions(requesterId, isSuperAdmin, currentToken);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                requesterId.ToString("D"),
                GetClientIp(http),
                "ADMIN_SESSION_REVOKE_OTHERS",
                isSuperAdmin ? "all-other-sessions" : $"admin:{requesterName}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    actor = requesterName,
                    scope = isSuperAdmin ? "AllAdmins" : "SelfOtherClients",
                    revokedCount = revokedList.Count,
                    targets = revokedList.Select(r => new
                    {
                        r.Username,
                        r.RemoteIpAddress,
                        r.ClientType,
                        r.SessionId,
                    }),
                })), ct);

            return Results.Ok(new RevokeOtherSessionsResponse(revokedList.Count));
        });

        group.MapPost("/auth/logout", async (
            ManagementSessionService sessions,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            string? token = http.Items.TryGetValue(AdminAuthMiddleware.SessionTokenItemKey, out object? item) && item is string s
                ? s
                : AdminAuthMiddleware.ExtractBearerToken(http.Request)
                  ?? (http.Request.Cookies.TryGetValue(ManagementSessionService.SessionCookieName, out string? cookieVal) ? cookieVal : null);

            sessions.RevokeSession(token);
            DeleteSessionCookie(http);

            if (http.User.Identity?.IsAuthenticated == true)
            {
                string actorId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";
                string username = http.User.FindFirstValue(ClaimTypes.Name) ?? "admin";
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", actorId, GetClientIp(http),
                    "ADMIN_LOGOUT", $"admin:{username}", "Success", "{}"), ct);
            }

            return Results.Ok(new { loggedOut = true });
        });

        // WebAuthn / FIDO2 Passkeys (Registration & Management: authenticated admins only)
        group.MapPost("/auth/passkeys/register/options", async (
            WebAuthnPasskeyService passkeys,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (http.User.Identity?.IsAuthenticated != true
                || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid adminId))
            {
                return Results.Unauthorized();
            }

            if (!WebAuthnPasskeyService.TryResolveRpAndOrigin(http.Request, out string rpId, out string origin, out string errMsg))
            {
                return Results.BadRequest(new { error = errMsg });
            }

            string username = http.User.FindFirstValue(ClaimTypes.Name) ?? "admin";
            List<byte[]> existingIds = await db.AdminWebAuthnCredentials
                .AsNoTracking()
                .Where(c => c.AdminUserId == adminId)
                .Select(c => c.CredentialId)
                .ToListAsync(ct);

            (string challengeId, System.Text.Json.JsonElement optionsJson) =
                passkeys.CreateRegistrationOptions(adminId, username, rpId, origin, existingIds);

            return Results.Ok(new PasskeyRegisterOptionsResponse(challengeId, optionsJson));
        });

        group.MapPost("/auth/passkeys/register/verify", async (
            PasskeyRegisterVerifyRequest req,
            WebAuthnPasskeyService passkeys,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (http.User.Identity?.IsAuthenticated != true
                || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid adminId))
            {
                return Results.Unauthorized();
            }

            if (!WebAuthnPasskeyService.TryResolveRpAndOrigin(http.Request, out string rpId, out string origin, out string errMsg))
            {
                return Results.BadRequest(new { error = errMsg });
            }

            string deviceName = InputSanitizer.TrimText(req.DeviceName);
            if (string.IsNullOrEmpty(deviceName) || InputSanitizer.ContainsControlCharacters(deviceName) || deviceName.Length > 128)
            {
                return Results.BadRequest(new { error = "デバイス名は 1〜128 文字の有効な文字列で指定してください。" });
            }

            (bool ok, var cred, string aaguid, string? verifyErr) = await passkeys.VerifyRegistrationAsync(
                req.ChallengeId,
                adminId,
                rpId,
                origin,
                req.AttestationResponse,
                async (credId, token) => !await db.AdminWebAuthnCredentials
                    .AsNoTracking()
                    .AnyAsync(c => c.CredentialId == credId, token),
                ct);

            if (!ok || cred is null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", adminId.ToString("D"), GetClientIp(http),
                    "PASSKEY_REGISTER", $"device:{deviceName}", "Failure",
                    $"{{\"reason\":{System.Text.Json.JsonSerializer.Serialize(verifyErr ?? "verify failed")}}}"), ct);
                return Results.BadRequest(new { error = verifyErr ?? "パスキーの登録検証に失敗しました。" });
            }

            var entity = new AdminWebAuthnCredentialEntity
            {
                Id = Guid.CreateVersion7(),
                AdminUserId = adminId,
                CredentialId = cred.Id,
                PublicKey = cred.PublicKey,
                SignCount = cred.SignCount,
                DeviceName = deviceName,
                Aaguid = aaguid,
                Transports = WebAuthnPasskeyService.FormatTransports(cred.Transports),
                CreatedAt = timeProvider.GetUtcNow(),
                LastUsedAt = null,
            };

            db.AdminWebAuthnCredentials.Add(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", adminId.ToString("D"), GetClientIp(http),
                "PASSKEY_REGISTER", $"passkey:{entity.Id:D}", "Success",
                $"{{\"deviceName\":{System.Text.Json.JsonSerializer.Serialize(entity.DeviceName)},\"aaguid\":\"{entity.Aaguid}\"}}"), ct);

            return Results.Ok(new PasskeyCredentialDto(
                entity.Id,
                entity.DeviceName,
                entity.Aaguid,
                entity.Transports,
                entity.SignCount,
                entity.CreatedAt,
                entity.LastUsedAt));
        });

        group.MapGet("/auth/passkeys", async (
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (http.User.Identity?.IsAuthenticated != true
                || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid adminId))
            {
                return Results.Unauthorized();
            }

            List<AdminWebAuthnCredentialEntity> rows = await db.AdminWebAuthnCredentials
                .AsNoTracking()
                .Where(c => c.AdminUserId == adminId)
                .ToListAsync(ct);

            PasskeyCredentialDto[] result = rows
                .OrderByDescending(c => c.CreatedAt)
                .Select(c => new PasskeyCredentialDto(
                    c.Id,
                    c.DeviceName,
                    c.Aaguid,
                    c.Transports,
                    c.SignCount,
                    c.CreatedAt,
                    c.LastUsedAt))
                .ToArray();

            return Results.Ok(result);
        });

        group.MapDelete("/auth/passkeys/{id:guid}", async (
            Guid id,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (http.User.Identity?.IsAuthenticated != true
                || !Guid.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out Guid adminId))
            {
                return Results.Unauthorized();
            }

            string role = http.User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
            AdminWebAuthnCredentialEntity? entity = await db.AdminWebAuthnCredentials
                .FirstOrDefaultAsync(c => c.Id == id, ct);

            if (entity is null)
            {
                return Results.NotFound();
            }

            if (entity.AdminUserId != adminId && !string.Equals(role, ManagementRbac.RoleSuperAdmin, StringComparison.Ordinal))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            string deletedName = entity.DeviceName;
            db.AdminWebAuthnCredentials.Remove(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", adminId.ToString("D"), GetClientIp(http),
                "PASSKEY_DELETE", $"passkey:{id:D}", "Success",
                $"{{\"deviceName\":{System.Text.Json.JsonSerializer.Serialize(deletedName)}}}"), ct);

            return Results.NoContent();
        });

        // WebAuthn / FIDO2 Passkeys (MFA Login Ceremony)
        group.MapPost("/auth/passkeys/login/options", async (
            PasskeyLoginOptionsRequest req,
            ManagementSessionService sessions,
            WebAuthnPasskeyService passkeys,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (!sessions.TryPeekMfaChallenge(req.MfaToken, out PendingMfaChallenge? challenge) || challenge is null)
            {
                return Results.Unauthorized();
            }

            if (!WebAuthnPasskeyService.TryResolveRpAndOrigin(http.Request, out string rpId, out string origin, out string errMsg))
            {
                return Results.BadRequest(new { error = errMsg });
            }

            List<AdminWebAuthnCredentialEntity> creds = await db.AdminWebAuthnCredentials
                .AsNoTracking()
                .Where(c => c.AdminUserId == challenge.AdminUserId)
                .ToListAsync(ct);

            if (creds.Count == 0)
            {
                return Results.BadRequest(new { error = "この管理者アカウントにはパスキーが登録されていません。TOTP コードでログインしてください。" });
            }

            (string challengeId, System.Text.Json.JsonElement optionsJson) = passkeys.CreateAssertionOptions(
                challenge.AdminUserId,
                rpId,
                origin,
                creds.Select(c => (c.CredentialId, c.Transports)).ToArray());

            return Results.Ok(new PasskeyLoginOptionsResponse(challengeId, optionsJson));
        });

        group.MapPost("/auth/passkeys/login/verify", async (
            PasskeyLoginVerifyRequest req,
            ManagementSessionService sessions,
            WebAuthnPasskeyService passkeys,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (!sessions.TryPeekMfaChallenge(req.MfaToken, out PendingMfaChallenge? challenge) || challenge is null)
            {
                return Results.Unauthorized();
            }

            if (!WebAuthnPasskeyService.TryResolveRpAndOrigin(http.Request, out string rpId, out string origin, out string errMsg))
            {
                return Results.BadRequest(new { error = errMsg });
            }

            List<AdminWebAuthnCredentialEntity> userCreds = await db.AdminWebAuthnCredentials
                .Where(c => c.AdminUserId == challenge.AdminUserId)
                .ToListAsync(ct);

            AdminWebAuthnCredentialEntity? matchedEntity = null;
            (bool ok, byte[]? _, uint newSignCount, string? verifyErr) = await passkeys.VerifyAssertionAsync(
                req.ChallengeId,
                challenge.AdminUserId,
                rpId,
                origin,
                req.AssertionResponse,
                credId =>
                {
                    matchedEntity = userCreds.FirstOrDefault(c => c.CredentialId.AsSpan().SequenceEqual(credId));
                    return matchedEntity is null
                        ? (false, [], 0)
                        : (true, matchedEntity.PublicKey, matchedEntity.SignCount);
                },
                ct);

            if (!ok || matchedEntity is null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", challenge.AdminUserId.ToString("D"), GetClientIp(http),
                    "ADMIN_LOGIN_PASSKEY", $"admin:{challenge.Username}", "Failure",
                    $"{{\"reason\":{System.Text.Json.JsonSerializer.Serialize(verifyErr ?? "assertion failed")}}}"), ct);
                return Results.Json(
                    new { error = verifyErr ?? "パスキー認証に失敗しました。TOTP でログインすることもできます。" },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (!sessions.TryConsumeMfaChallenge(req.MfaToken, out PendingMfaChallenge? consumed) || consumed is null)
            {
                return Results.Unauthorized();
            }

            matchedEntity.SignCount = newSignCount;
            matchedEntity.LastUsedAt = timeProvider.GetUtcNow();
            AdminUserEntity? admin = await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == consumed.AdminUserId, ct);
            if (admin is not null)
            {
                admin.FailedLoginCount = 0;
                admin.IsLocked = false;
                admin.LockedUntil = null;
            }
            await db.SaveChangesAsync(ct);

            string clientIp = GetClientIp(http);
            (AdminSessionInfo? session, IResult? conflictResult) = await IssueSessionWithPolicyAsync(
                http, sessions, audit, consumed.AdminUserId, consumed.Username, consumed.Role, clientIp, ct);
            if (conflictResult is not null)
            {
                return conflictResult;
            }

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", consumed.AdminUserId.ToString("D"), clientIp,
                "ADMIN_LOGIN_PASSKEY", $"admin:{consumed.Username}", "Success",
                $"{{\"deviceName\":{JsonSerializer.Serialize(matchedEntity.DeviceName)}}}"), ct);

            return Results.Ok(new AuthTokenResponse(session!.Token, session.Username, session.Role, session.ExpiresAtUtc));
        });

        // WebAuthn / FIDO2 Passkeys (Passwordless Discoverable Credential Login Ceremony)
        group.MapPost("/auth/passkey/options", async (
            WebAuthnPasskeyService passkeys,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            const string ipBlockedMsg = "ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。";
            string clientIp = GetClientIp(http);
            IIpBlockService? ipBlockService = http.RequestServices.GetService<IIpBlockService>();
            if (ipBlockService is not null && ipBlockService.CheckBlocked(clientIp).IsBlocked)
            {
                return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
            }

            if (!WebAuthnPasskeyService.TryResolveRpAndOrigin(http.Request, out string rpId, out string origin, out string errMsg))
            {
                return Results.BadRequest(new { error = errMsg });
            }

            string? requestedUsername = null;
            if ((http.Request.ContentLength ?? 0) > 0 || http.Request.HasJsonContentType())
            {
                try
                {
                    PasswordlessPasskeyOptionsRequest? body = await JsonSerializer.DeserializeAsync<PasswordlessPasskeyOptionsRequest>(
                        http.Request.Body,
                        new JsonSerializerOptions(JsonSerializerDefaults.Web),
                        ct);
                    if (body is not null && !string.IsNullOrWhiteSpace(body.Username))
                    {
                        requestedUsername = InputSanitizer.TrimText(body.Username);
                    }
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new { error = "リクエストの形式が不正です。" });
                }
            }

            IReadOnlyList<(byte[] CredentialId, string Transports)>? allowedCreds = null;
            if (!string.IsNullOrEmpty(requestedUsername) && !InputSanitizer.ContainsControlCharacters(requestedUsername))
            {
                AdminUserEntity? targetAdmin = await db.AdminUsers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Username == requestedUsername, ct);
                if (targetAdmin is not null)
                {
                    List<(byte[] CredentialId, string Transports)> userCreds = (await db.AdminWebAuthnCredentials
                        .AsNoTracking()
                        .Where(c => c.AdminUserId == targetAdmin.Id)
                        .Select(c => new { c.CredentialId, c.Transports })
                        .ToListAsync(ct))
                        .Select(c => (c.CredentialId, c.Transports))
                        .ToList();
                    if (userCreds.Count > 0)
                    {
                        allowedCreds = userCreds;
                    }
                }
            }

            (string challengeId, JsonElement optionsJson) = passkeys.CreateDiscoverableAssertionOptions(
                rpId,
                origin,
                allowedCreds);

            return Results.Ok(new PasswordlessPasskeyOptionsResponse(challengeId, optionsJson));
        });

        group.MapPost("/auth/passkey/verify", async (
            PasswordlessPasskeyVerifyRequest req,
            ManagementSessionService sessions,
            WebAuthnPasskeyService passkeys,
            AccountLockoutPolicyService lockoutPolicy,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            const string ipBlockedMsg = "ログイン失敗が規定回数に達したため、この IP アドレスは一時的にブロックされています。";
            string clientIp = GetClientIp(http);
            IIpBlockService? ipBlockService = http.RequestServices.GetService<IIpBlockService>();
            if (ipBlockService is not null && ipBlockService.CheckBlocked(clientIp).IsBlocked)
            {
                return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
            }

            if (!WebAuthnPasskeyService.TryResolveRpAndOrigin(http.Request, out string rpId, out string origin, out string errMsg))
            {
                return Results.BadRequest(new { error = errMsg });
            }

            if (string.IsNullOrWhiteSpace(req.ChallengeId) || req.AssertionResponse.ValueKind != JsonValueKind.Object)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", "unknown", clientIp,
                    "ADMIN_LOGIN_PASSKEY_FAILED", "admin:passkey", "Failure",
                    "{\"reason\":\"invalid request\"}"), ct);

                if (ipBlockService is not null)
                {
                    IpBlockCheckResult blockRes = await ipBlockService.RecordLoginFailureAsync(
                        clientIp,
                        IpBlockLoginSource.Management,
                        "passkey",
                        ct);
                    if (blockRes.IsBlocked)
                    {
                        return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
                    }
                }

                return Results.Json(
                    new { error = "パスキー認証情報が不正です。再度お試しいただくか、ID・パスワードでログインしてください。" },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            List<AdminWebAuthnCredentialEntity> allCreds = await db.AdminWebAuthnCredentials
                .Include(c => c.AdminUser)
                .ToListAsync(ct);

            AdminWebAuthnCredentialEntity? matchedEntity = null;
            (bool ok, Guid resolvedAdminId, byte[]? _, uint newSignCount, string? verifyErr) = await passkeys.VerifyDiscoverableAssertionAsync(
                req.ChallengeId,
                rpId,
                origin,
                req.AssertionResponse,
                (credId, userHandle, _) =>
                {
                    matchedEntity = allCreds.FirstOrDefault(c => c.CredentialId.AsSpan().SequenceEqual(credId));
                    if (matchedEntity is null)
                    {
                        return Task.FromResult<(bool, Guid, byte[], uint)>((false, Guid.Empty, [], 0));
                    }

                    if (userHandle is { Length: > 0 }
                        && !userHandle.AsSpan().SequenceEqual(matchedEntity.AdminUserId.ToByteArray()))
                    {
                        return Task.FromResult<(bool, Guid, byte[], uint)>((false, matchedEntity.AdminUserId, [], 0));
                    }

                    return Task.FromResult((true, matchedEntity.AdminUserId, matchedEntity.PublicKey, matchedEntity.SignCount));
                },
                ct);

            DateTimeOffset now = timeProvider.GetUtcNow();
            AccountLockoutPolicySnapshot policy = lockoutPolicy.Current;
            AdminUserEntity? matchedAdmin = matchedEntity?.AdminUser
                ?? (resolvedAdminId != Guid.Empty ? await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == resolvedAdminId, ct) : null);

            if (!ok || matchedEntity is null || matchedAdmin is null)
            {
                if (matchedAdmin is not null && policy.AdminLockoutEnabled && !AccountLockoutPolicyService.IsCurrentlyLocked(matchedAdmin.IsLocked, matchedAdmin.LockedUntil, now))
                {
                    matchedAdmin.FailedLoginCount++;
                    matchedAdmin.LastFailedLoginAt = now;
                    if (matchedAdmin.FailedLoginCount >= policy.AdminMaxFailedAttempts)
                    {
                        matchedAdmin.IsLocked = true;
                        matchedAdmin.LockedUntil = AccountLockoutPolicyService.ComputeLockedUntil(now, policy.AdminLockoutDurationHours);
                        await db.SaveChangesAsync(ct);
                        RecordAdminLockWarnAndTelemetry(http, $"管理者アカウントをロックしました(パスキー失敗, ユーザー名={matchedAdmin.Username}, 失敗回数={matchedAdmin.FailedLoginCount}, IP={clientIp})");
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "Admin", matchedAdmin.Id.ToString("D"), clientIp,
                            "ADMIN_LOCKOUT", $"admin:{matchedAdmin.Username}", "Locked",
                            $"{{\"stage\":\"PasskeyPasswordless\",\"failedCount\":{matchedAdmin.FailedLoginCount}}}"), ct);
                        INotificationService? notificationService = http.RequestServices.GetService<INotificationService>();
                        notificationService?.Publish(new NotificationEvent(
                            EventType: NotificationEventType.LoginBruteForceDetected,
                            Severity: NotificationSeverity.Warning,
                            Title: "管理者ログイン連続失敗を検知",
                            Message: $"管理者アカウント '{matchedAdmin.Username}' がパスキー連続認証失敗({matchedAdmin.FailedLoginCount} 回, IP={clientIp})によりロックされました。",
                            TimestampUtc: now,
                            ServerName: notificationService.GetConfiguration().ServerName,
                            CooldownKey: $"BruteForce:Admin:{matchedAdmin.Username}"));
                    }
                    else
                    {
                        await db.SaveChangesAsync(ct);
                    }
                }

                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    matchedAdmin?.Id.ToString("D") ?? "unknown",
                    clientIp,
                    "ADMIN_LOGIN_PASSKEY_FAILED",
                    matchedAdmin is not null ? $"admin:{matchedAdmin.Username}" : "admin:passkey",
                    "Failure",
                    JsonSerializer.Serialize(new { mode = "passwordless", reason = verifyErr ?? "assertion failed" })), ct);

                if (ipBlockService is not null)
                {
                    IpBlockCheckResult blockRes = await ipBlockService.RecordLoginFailureAsync(
                        clientIp,
                        IpBlockLoginSource.Management,
                        matchedAdmin?.Username ?? "passkey",
                        ct);
                    if (blockRes.IsBlocked)
                    {
                        return Results.Json(new { error = ipBlockedMsg }, statusCode: StatusCodes.Status429TooManyRequests);
                    }
                }

                return Results.Json(
                    new { error = verifyErr ?? "パスキー認証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。" },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (AccountLockoutPolicyService.IsExpiredLock(matchedAdmin.IsLocked, matchedAdmin.LockedUntil, now))
            {
                matchedAdmin.IsLocked = false;
                matchedAdmin.LockedUntil = null;
                matchedAdmin.FailedLoginCount = 0;
            }
            else if (policy.AdminLockoutEnabled && AccountLockoutPolicyService.IsCurrentlyLocked(matchedAdmin.IsLocked, matchedAdmin.LockedUntil, now))
            {
                RecordAdminLockWarnAndTelemetry(http, $"パスキーアカウントロックによる拒否(ユーザー名={matchedAdmin.Username}, IP={clientIp})");
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", matchedAdmin.Id.ToString("D"), clientIp,
                    "ADMIN_LOGIN_LOCKED", $"admin:{matchedAdmin.Username}", "Denied",
                    "{\"stage\":\"PasskeyPasswordless\"}"), ct);
                return Results.Json(
                    new { error = "パスキー認証に失敗しました。アカウントがロックされているか、認証情報が無効です。" },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            matchedEntity.SignCount = newSignCount;
            matchedEntity.LastUsedAt = now;
            matchedAdmin.FailedLoginCount = 0;
            matchedAdmin.IsLocked = false;
            matchedAdmin.LockedUntil = null;
            await db.SaveChangesAsync(ct);

            (AdminSessionInfo? session, IResult? conflictResult) = await IssueSessionWithPolicyAsync(
                http, sessions, audit, matchedAdmin.Id, matchedAdmin.Username, matchedAdmin.Role, clientIp, ct);
            if (conflictResult is not null)
            {
                return conflictResult;
            }

            ipBlockService?.ResetFailures(clientIp);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", matchedAdmin.Id.ToString("D"), clientIp,
                "ADMIN_LOGIN_PASSKEY_PASSWORDLESS", $"admin:{matchedAdmin.Username}", "Success",
                JsonSerializer.Serialize(new { mode = "passwordless", deviceName = matchedEntity.DeviceName })), ct);

            return Results.Ok(new AuthTokenResponse(session!.Token, session.Username, session.Role, session.ExpiresAtUtc));
        });
    }

    /// <summary>
    /// [AppendSessionCookie] HTTP レスポンスに管理セッション用の HttpOnly / Secure / SameSite=Strict Cookie を付与します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <param name="sessionToken">発行された管理セッショントークン。</param>
    /// <remarks>
    /// 注意点：ブラウザ側の永続 Cookie 有効期限は 365 日に設定されます（実際のセッションタイムアウトはサーバー側で管理）。
    /// </remarks>
    internal static void AppendSessionCookie(HttpContext http, string sessionToken)
    {
        http.Response.Cookies.Append(
            ManagementSessionService.SessionCookieName,
            sessionToken,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                IsEssential = true,
                Expires = DateTimeOffset.UtcNow.AddDays(365),
            });
    }

    /// <summary>
    /// [DeleteSessionCookie] HTTP レスポンスから管理セッション用 Cookie を削除します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <remarks>
    /// 注意点：付与時と同一の Cookie 属性（HttpOnly / Secure / SameSite / Path）を指定して削除します。
    /// </remarks>
    internal static void DeleteSessionCookie(HttpContext http)
    {
        http.Response.Cookies.Delete(
            ManagementSessionService.SessionCookieName,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
            });
    }

    /// <summary>
    /// [ResolveClientType] リクエストヘッダー（X-Jinrai-Client / User-Agent）からクライアント種別（Desktop / WebUI）を判定します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <returns>判定されたクライアント種別（Desktop または WebUI）。</returns>
    internal static string ResolveClientType(HttpContext http)
    {
        if (http.Request.Headers.TryGetValue(ManagementSessionService.ClientTypeHeaderName, out var clientHeader))
        {
            string val = clientHeader.ToString().Trim();
            if (string.Equals(val, "Desktop", StringComparison.OrdinalIgnoreCase))
            {
                return "Desktop";
            }

            if (string.Equals(val, "WebUI", StringComparison.OrdinalIgnoreCase))
            {
                return "WebUI";
            }
        }

        string userAgent = http.Request.Headers.UserAgent.ToString();
        if (userAgent.Contains("JinraiFTPD-Desktop", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("JinraiFTPD.Desktop", StringComparison.OrdinalIgnoreCase))
        {
            return "Desktop";
        }

        return "WebUI";
    }

    /// <summary>
    /// [ExtractCurrentRequestSessionToken] 認証済みリクエストから現在の生セッショントークンを抽出します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <returns>生セッショントークン。API トークン認証等で存在しない場合は null。</returns>
    private static string? ExtractCurrentRequestSessionToken(HttpContext http)
    {
        if (http.Items.TryGetValue(AdminAuthMiddleware.SessionTokenItemKey, out object? item) && item is string token && !string.IsNullOrWhiteSpace(token))
        {
            return token;
        }

        return AdminAuthMiddleware.ExtractBearerToken(http.Request)
            ?? (http.Request.Cookies.TryGetValue(ManagementSessionService.SessionCookieName, out string? cookieVal) ? cookieVal : null);
    }

    /// <summary>
    /// [IssueSessionWithPolicyAsync] 多重ログイン制御ポリシーに従ってセッションを発行し、競合拒否（409）や後勝ち自動切断の監査ログ・Cookie 付与を統一処理します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <param name="sessions">管理セッションストアサービス。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="adminUserId">対象管理者 ID。</param>
    /// <param name="username">対象管理者名。</param>
    /// <param name="role">対象ロール。</param>
    /// <param name="clientIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>発行されたセッションと、競合時の HTTP 409 エラー応答。</returns>
    private static async Task<(AdminSessionInfo? Session, IResult? ConflictResult)> IssueSessionWithPolicyAsync(
        HttpContext http,
        ManagementSessionService sessions,
        IAuditLogService audit,
        Guid adminUserId,
        string username,
        string role,
        string clientIp,
        CancellationToken ct)
    {
        string clientType = ResolveClientType(http);
        SessionCreationResult creation = sessions.TryCreateSession(adminUserId, username, role, clientType, clientIp);
        if (!creation.Succeeded || creation.Session is null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                adminUserId.ToString("D"),
                clientIp,
                "ADMIN_LOGIN_CONFLICT",
                $"admin:{username}",
                "Denied",
                JsonSerializer.Serialize(new
                {
                    policy = sessions.ConcurrentSessionPolicy,
                    clientType,
                })), ct);

            return (null, Results.Conflict(new { error = creation.ConflictMessage ?? "このアカウントはすでに別の端末でログイン中です。" }));
        }

        AppendSessionCookie(http, creation.Session.Token);

        if (creation.RevokedSessions.Count > 0)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                adminUserId.ToString("D"),
                clientIp,
                "ADMIN_SESSION_REPLACED",
                $"admin:{username}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    policy = sessions.ConcurrentSessionPolicy,
                    newClientType = clientType,
                    revokedCount = creation.RevokedSessions.Count,
                    revokedSessions = creation.RevokedSessions.Select(r => new
                    {
                        r.SessionId,
                        r.ClientType,
                        r.RemoteIpAddress,
                    }),
                })), ct);
        }

        return (creation.Session, null);
    }

    /// <summary>
    /// [RecordAdminLockWarnAndTelemetry] 管理者アカウントロックおよびロック拒否イベントをサーバーロガーとテレメトリへ WARN レベルで記録します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <param name="message">記録する警告メッセージ。</param>
    private static void RecordAdminLockWarnAndTelemetry(HttpContext http, string message)
    {
        var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("JinraiFTPD.Management.Api.AuthEndpoints");
        logger?.LogWarning("{Message}", message);

        var telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", message);
    }

    /// <summary>
    /// [GetClientIp] HTTP コンテキストからクライアントの接続元 IP アドレス文字列（IPv4-mapped IPv6 正規化済み）を取得します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <returns>クライアント IP アドレス文字列。取得できない場合は "127.0.0.1"。</returns>
    internal static string GetClientIp(HttpContext http) =>
        ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress) ?? "127.0.0.1";
}

