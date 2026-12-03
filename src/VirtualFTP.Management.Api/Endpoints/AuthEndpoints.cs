// ============================================================================
// ファイル名 : AuthEndpoints.cs
// 機能概要   : 管理 API の初期ブートストラップ、パスワード/TOTP/Passkey/公開鍵認証およびセッション管理エンドポイント定義
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-03
// ============================================================================

using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Application.Telemetry;
using VirtualFTP.Core;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Auth;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Validation;

namespace VirtualFTP.Management.Api.Endpoints;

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

        group.MapGet("/system/bootstrap-status", async (VirtualFtpDbContext db, CancellationToken ct) =>
        {
            bool initialized = await db.AdminUsers.AsNoTracking().AnyAsync(ct);
            return Results.Ok(new BootstrapStatusResponse(initialized));
        });

        group.MapPost("/auth/bootstrap", async (
            BootstrapRequest req,
            IValidator<BootstrapRequest> validator,
            ManagementSessionService sessions,
            PasswordHasher hasher,
            TotpService totp,
            VirtualFtpDbContext db,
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
            VirtualFtpDbContext db,
            PasswordHasher hasher,
            ManagementSessionService sessions,
            AccountLockoutPolicyService lockoutPolicy,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            const string genericFailedMsg = "ユーザー名またはパスワードが正しくありません。";
            string username = InputSanitizer.TrimText(req.Username);
            if (InputSanitizer.ContainsControlCharacters(username) || string.IsNullOrEmpty(username))
            {
                return Results.BadRequest(new { error = "Invalid username." });
            }

            string clientIp = GetClientIp(http);
            AdminUserEntity? admin = await db.AdminUsers
                .FirstOrDefaultAsync(a => a.Username == username, ct);

            if (admin is null)
            {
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
                RecordAdminLockWarnAndTelemetry(http, $"アカウントロックによる拒否（ユーザー名={admin.Username}, IP={clientIp}）");
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", admin.Id.ToString("D"), clientIp,
                    "ADMIN_LOGIN_LOCKED", $"admin:{admin.Username}", "Denied", "{}"), ct);
                return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
            }

            if (string.IsNullOrEmpty(admin.PasswordHash) || !hasher.VerifyPassword(req.Password, admin.PasswordHash))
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
                        RecordAdminLockWarnAndTelemetry(http, $"管理者アカウントをロックしました（ユーザー名={admin.Username}, 失敗回数={admin.FailedLoginCount}, IP={clientIp}）");
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "Admin", admin.Id.ToString("D"), clientIp,
                            "ADMIN_LOCKOUT", $"admin:{admin.Username}", "Locked",
                            $"{{\"failedCount\":{admin.FailedLoginCount}}}"), ct);
                        return Results.Json(new { error = genericFailedMsg }, statusCode: StatusCodes.Status401Unauthorized);
                    }

                    await db.SaveChangesAsync(ct);
                }

                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin", admin.Id.ToString("D"), clientIp,
                    "ADMIN_LOGIN_FAILED", $"admin:{admin.Username}", "Failure", "{}"), ct);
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
                PendingMfaChallenge mfa = sessions.IssueMfaChallenge(admin.Id, admin.Username, admin.Role, admin.TotpSecretEnc);
                return Results.Ok(new LoginResponse(true, mfa.MfaToken, null, admin.Username, admin.Role, hasPasskeys));
            }

            AdminSessionInfo session = sessions.CreateSession(admin.Id, admin.Username, admin.Role);
            AppendSessionCookie(http, session.Token);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", admin.Id.ToString("D"), clientIp,
                "ADMIN_LOGIN", $"admin:{admin.Username}", "Success", "{}"), ct);

            return Results.Ok(new LoginResponse(false, null, session.Token, session.Username, session.Role, false));
        });

        group.MapPost("/auth/totp", async (
            TotpVerifyRequest req,
            ManagementSessionService sessions,
            TotpService totp,
            AccountLockoutPolicyService lockoutPolicy,
            VirtualFtpDbContext db,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            const string genericFailedMsg = "ユーザー名またはパスワードが正しくありません。";
            if (!sessions.TryPeekMfaChallenge(req.MfaToken, out PendingMfaChallenge? challenge) || challenge is null)
            {
                return Results.Unauthorized();
            }

            string clientIp = GetClientIp(http);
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
                RecordAdminLockWarnAndTelemetry(http, $"MFA アカウントロックによる拒否（ユーザー名={admin.Username}, IP={clientIp}）");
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
                        RecordAdminLockWarnAndTelemetry(http, $"管理者アカウントをロックしました（MFA失敗, ユーザー名={admin.Username}, 失敗回数={admin.FailedLoginCount}, IP={clientIp}）");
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

            AdminSessionInfo session = sessions.CreateSession(consumed.AdminUserId, consumed.Username, consumed.Role);
            AppendSessionCookie(http, session.Token);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", consumed.AdminUserId.ToString("D"), clientIp,
                "ADMIN_LOGIN_MFA", $"admin:{consumed.Username}", "Success", "{}"), ct);

            return Results.Ok(new AuthTokenResponse(session.Token, session.Username, session.Role, session.ExpiresAtUtc));
        });

        group.MapPost("/auth/passkey/options", async (
            PasskeyOptionsRequest req,
            VirtualFtpDbContext db,
            ManagementSessionService sessions,
            HttpContext http,
            CancellationToken ct) =>
        {
            string username = InputSanitizer.TrimText(req.Username);
            bool exists = await db.AdminUsers.AsNoTracking().AnyAsync(a => a.Username == username, ct);
            if (!exists)
            {
                return Results.Unauthorized();
            }

            string challenge = sessions.IssuePasskeyChallenge();
            return Results.Ok(new PasskeyOptionsResponse(challenge, http.Request.Host.Host, 60_000));
        });

        group.MapPost("/auth/passkey/verify", async (
            PasskeyVerifyRequest req,
            VirtualFtpDbContext db,
            ManagementSessionService sessions,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (!sessions.TryConsumePasskeyChallenge(req.Challenge))
            {
                return Results.Unauthorized();
            }

            string username = InputSanitizer.TrimText(req.Username);
            AdminCredentialEntity? cred = await db.AdminCredentials
                .AsNoTracking()
                .Include(c => c.AdminUser)
                .FirstOrDefaultAsync(
                    c => c.AdminUser.Username == username
                        && c.CredentialType == "WebAuthnPasskey"
                        && c.KeyIdentifier == req.CredentialId,
                    ct);

            if (cred is null || string.IsNullOrWhiteSpace(req.SignatureBase64))
            {
                return Results.Unauthorized();
            }

            AdminSessionInfo session = sessions.CreateSession(cred.AdminUser.Id, cred.AdminUser.Username, cred.AdminUser.Role);
            AppendSessionCookie(http, session.Token);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", cred.AdminUser.Id.ToString("D"), GetClientIp(http),
                "ADMIN_LOGIN_PASSKEY", $"admin:{cred.AdminUser.Username}", "Success", "{}"), ct);

            return Results.Ok(new AuthTokenResponse(session.Token, session.Username, session.Role, session.ExpiresAtUtc));
        });

        group.MapPost("/auth/pubkey/challenge", async (
            PubkeyChallengeRequest req,
            VirtualFtpDbContext db,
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
            VirtualFtpDbContext db,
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

            AdminSessionInfo session = sessions.CreateSession(cred.AdminUser.Id, cred.AdminUser.Username, cred.AdminUser.Role);
            AppendSessionCookie(http, session.Token);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", cred.AdminUser.Id.ToString("D"), GetClientIp(http),
                "ADMIN_LOGIN_PUBKEY", $"admin:{cred.AdminUser.Username}", "Success", "{}"), ct);

            return Results.Ok(new AuthTokenResponse(session.Token, session.Username, session.Role, session.ExpiresAtUtc));
        });

        group.MapPost("/auth/local-bootstrap", async (
            LocalBootstrapRequest req,
            ManagementSessionService sessions,
            VirtualFtpDbContext db,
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
            AdminSessionInfo session = sessions.CreateSession(adminId, username, ManagementRbac.RoleSuperAdmin);
            AppendSessionCookie(http, session.Token);

            return Results.Ok(new AuthTokenResponse(session.Token, session.Username, session.Role, session.ExpiresAtUtc));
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
                    new { error = "セッションがタイムアウトしたか、サーバーが再起動されました。" },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            string? idRaw = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            Guid adminId = Guid.TryParse(idRaw, out Guid parsed) ? parsed : Guid.Empty;
            string username = http.User.FindFirstValue(ClaimTypes.Name) ?? "admin";
            string role = http.User.FindFirstValue(ClaimTypes.Role) ?? ManagementRbac.RoleAuditor;

            return Results.Ok(new SessionStatusResponse(true, adminId, username, role, sessions.SessionTimeoutSeconds));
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
            VirtualFtpDbContext db,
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
            VirtualFtpDbContext db,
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
            VirtualFtpDbContext db,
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
            VirtualFtpDbContext db,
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
            VirtualFtpDbContext db,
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
            VirtualFtpDbContext db,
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

            AdminSessionInfo session = sessions.CreateSession(consumed.AdminUserId, consumed.Username, consumed.Role);
            AppendSessionCookie(http, session.Token);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin", consumed.AdminUserId.ToString("D"), GetClientIp(http),
                "ADMIN_LOGIN_PASSKEY", $"admin:{consumed.Username}", "Success",
                $"{{\"deviceName\":{System.Text.Json.JsonSerializer.Serialize(matchedEntity.DeviceName)}}}"), ct);

            return Results.Ok(new AuthTokenResponse(session.Token, session.Username, session.Role, session.ExpiresAtUtc));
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
    /// [GetClientIp] HTTP コンテキストからクライアントの接続元 IP アドレス文字列を取得します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <returns>クライアント IP アドレス文字列。取得できない場合は "127.0.0.1"。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    /// <summary>
    /// [RecordAdminLockWarnAndTelemetry] 管理者アカウントロックおよびロック拒否イベントをサーバーロガーとテレメトリへ WARN レベルで記録します。
    /// </summary>
    private static void RecordAdminLockWarnAndTelemetry(HttpContext http, string message)
    {
        var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("VirtualFTP.Management.Api.AuthEndpoints");
        logger?.LogWarning("{Message}", message);

        var telemetry = http.RequestServices.GetService<IDashboardTelemetryService>();
        telemetry?.AppendLog(VirtualFtpLogLevel.Warn, "SECURITY", message);
    }

    internal static string GetClientIp(HttpContext http) =>
        http.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
}

