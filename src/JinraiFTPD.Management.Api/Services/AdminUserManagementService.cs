// ============================================================================
// ファイル名 : AdminUserManagementService.cs
// 機能概要   : 管理者アカウントの作成・パスワード変更・削除に関する検証・重複チェック・セッション失効・監査ログ記録サービス
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-29
// ============================================================================

using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [AdminOperationResult] 管理者アカウント管理操作の HTTP ステータス・結果値・日本語エラー一覧を表すレコードです。
/// </summary>
/// <typeparam name="T">成功時のレスポンスデータ型。</typeparam>
/// <param name="StatusCode">HTTP ステータスコード。</param>
/// <param name="Value">成功時のレスポンス値。</param>
/// <param name="Errors">エラー発生時の日本語メッセージ一覧。</param>
public sealed record AdminOperationResult<T>(
    int StatusCode,
    T? Value,
    IReadOnlyList<string> Errors)
{
    /// <summary>処理が成功（2xx）したかどうかを取得します。</summary>
    public bool IsSuccess => StatusCode is >= 200 and < 300;
}

/// <summary>
/// [AdminUserManagementService] SCR-042 の管理者アカウント作成・パスワード変更・削除を統一的に処理するサービスです。
/// </summary>
public sealed partial class AdminUserManagementService(
    JinraiFtpdDbContext db,
    PasswordHasher hasher,
    ManagementSessionService sessions,
    IAuditLogService audit,
    TimeProvider timeProvider,
    IDashboardTelemetryService? telemetry = null)
{
    [GeneratedRegex(@"^[a-zA-Z0-9._@-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex UsernamePattern();

    /// <summary>
    /// [CreateAsync] ユーザー名・ロール・パスワードポリシー・重複チェックを検証し、新規管理者アカウントを作成します。
    /// </summary>
    /// <param name="req">作成リクエスト。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="clientIp">操作元の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="actorDisplayName">システムログ表示用の操作者ユーザー名（任意）。</param>
    /// <returns>作成結果およびエラー一覧。</returns>
    public async Task<AdminOperationResult<AdminUserDto>> CreateAsync(
        AdminUserCreateRequest req,
        string actorId,
        string clientIp,
        CancellationToken ct = default,
        string? actorDisplayName = null)
    {
        string username = InputSanitizer.TrimText(req.Username);
        string role = InputSanitizer.TrimText(req.Role);
        var errors = new List<string>();

        if (string.IsNullOrEmpty(username))
        {
            errors.Add("ユーザー名を入力してください。");
        }
        else
        {
            if (InputSanitizer.ContainsControlCharacters(username))
            {
                errors.Add("ユーザー名に使用できない制御文字が含まれています。");
            }

            if (username.Length > 128)
            {
                errors.Add("ユーザー名は 128 文字以内で入力してください。");
            }

            if (!UsernamePattern().IsMatch(username))
            {
                errors.Add("ユーザー名は半角英数字および記号 (._@-) のみ使用できます。");
            }
        }

        if (!AdminRoleHelper.IsValidRole(role))
        {
            errors.Add("ロールは 最高管理者・運用管理者・監査閲覧者 のいずれかを選択してください。");
        }

        bool hasPublicKey = !string.IsNullOrWhiteSpace(req.Ed25519PublicKeyBase64);
        if (!hasPublicKey || !string.IsNullOrEmpty(req.Password))
        {
            errors.AddRange(AdminPasswordPolicy.Validate(req.Password, username));
        }

        if (errors.Count > 0)
        {
            return new AdminOperationResult<AdminUserDto>(
                StatusCodes.Status400BadRequest,
                null,
                errors.Distinct(StringComparer.Ordinal).ToArray());
        }

        string lowerUsername = username.ToLowerInvariant();
        bool duplicateExists = await db.AdminUsers
            .AsNoTracking()
            .AnyAsync(a => a.Username.ToLower() == lowerUsername, ct);
        if (duplicateExists)
        {
            return new AdminOperationResult<AdminUserDto>(
                StatusCodes.Status409Conflict,
                null,
                [$"ユーザー名 '{username}' はすでに登録されています。別のユーザー名を指定してください。"]);
        }

        var admin = new AdminUserEntity
        {
            Id = Guid.CreateVersion7(),
            Username = username,
            PasswordHash = string.IsNullOrEmpty(req.Password) ? null : hasher.HashPassword(req.Password),
            Role = role,
            TotpEnabled = false,
        };

        if (hasPublicKey)
        {
            admin.Credentials.Add(new AdminCredentialEntity
            {
                Id = Guid.CreateVersion7(),
                AdminUserId = admin.Id,
                CredentialType = "Ed25519PublicKey",
                KeyIdentifier = InputSanitizer.TrimText(req.KeyIdentifier ?? "default"),
                PublicKeyOrHash = req.Ed25519PublicKeyBase64!.Trim(),
            });
        }

        db.AdminUsers.Add(admin);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return new AdminOperationResult<AdminUserDto>(
                StatusCodes.Status409Conflict,
                null,
                [$"ユーザー名 '{username}' はすでに登録されています。別のユーザー名を指定してください。"]);
        }

        telemetry?.AppendLog(
            JinraiFtpdLogLevel.Notice,
            "SECURITY",
            $"管理者アカウント '{admin.Username}' ({AdminRoleHelper.ToDisplayName(admin.Role)}) を作成しました。操作者: {(string.IsNullOrWhiteSpace(actorDisplayName) ? actorId : actorDisplayName)}");

        await audit.RecordAsync(new AuditLogEntryInput(
            "Admin",
            actorId,
            clientIp,
            "ADMIN_USER_CREATE",
            $"admin:{admin.Username}",
            "Success",
            JsonSerializer.Serialize(new { targetAdminId = admin.Id, role = admin.Role })), ct);

        _ = timeProvider;
        var dto = new AdminUserDto(
            admin.Id,
            admin.Username,
            admin.Role,
            admin.TotpEnabled,
            admin.FailedLoginCount,
            admin.LockedUntil,
            false,
            admin.LastFailedLoginAt);
        return new AdminOperationResult<AdminUserDto>(StatusCodes.Status201Created, dto, []);
    }

    /// <summary>
    /// [ChangePasswordAsync] 指定された管理者アカウントのパスワードを検証のうえ更新し、既存セッションを失効・監査ログを記録します。
    /// </summary>
    /// <param name="targetAdminId">対象管理者の GUID。</param>
    /// <param name="req">パスワード変更リクエスト。</param>
    /// <param name="actorAdminId">操作を実行している管理者の GUID。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="currentSessionToken">操作者自身の現在リクエストセッショントークン（自アカウント変更時は維持）。</param>
    /// <param name="clientIp">操作元の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="actorDisplayName">システムログ表示用の操作者ユーザー名（任意）。</param>
    /// <returns>更新結果およびエラー一覧。</returns>
    public async Task<AdminOperationResult<AdminUserChangePasswordResponse>> ChangePasswordAsync(
        Guid targetAdminId,
        AdminUserChangePasswordRequest req,
        Guid? actorAdminId,
        string actorId,
        string? currentSessionToken,
        string clientIp,
        CancellationToken ct = default,
        string? actorDisplayName = null)
    {
        AdminUserEntity? target = await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == targetAdminId, ct);
        if (target is null)
        {
            return new AdminOperationResult<AdminUserChangePasswordResponse>(
                StatusCodes.Status404NotFound,
                null,
                ["対象の管理者アカウントが見つかりません。"]);
        }

        IReadOnlyList<string> policyErrors = AdminPasswordPolicy.Validate(req.NewPassword, target.Username);
        if (policyErrors.Count > 0)
        {
            return new AdminOperationResult<AdminUserChangePasswordResponse>(
                StatusCodes.Status400BadRequest,
                null,
                policyErrors);
        }

        target.PasswordHash = hasher.HashPassword(req.NewPassword);
        await db.SaveChangesAsync(ct);

        int revokedCount = 0;
        if (req.RevokeExistingSessions)
        {
            string? preserveToken = actorAdminId.HasValue && actorAdminId.Value == target.Id
                ? currentSessionToken
                : null;
            revokedCount = sessions.RevokeSessionsByAdminUserId(target.Id, preserveToken).Count;
        }

        telemetry?.AppendLog(
            JinraiFtpdLogLevel.Notice,
            "SECURITY",
            $"管理者 '{target.Username}' のパスワードを変更しました。失効セッション: {revokedCount}、操作者: {(string.IsNullOrWhiteSpace(actorDisplayName) ? actorId : actorDisplayName)}");

        await audit.RecordAsync(new AuditLogEntryInput(
            "Admin",
            actorId,
            clientIp,
            "ADMIN_USER_PASSWORD_CHANGE",
            $"admin:{target.Username}",
            "Success",
            JsonSerializer.Serialize(new { targetAdminId = target.Id, revokedSessions = revokedCount })), ct);

        return new AdminOperationResult<AdminUserChangePasswordResponse>(
            StatusCodes.Status200OK,
            new AdminUserChangePasswordResponse(target.Id, target.Username, revokedCount),
            []);
    }

    /// <summary>
    /// [DeleteAsync] 自分自身・最後の最高管理者保護を検証したうえで管理者アカウントを削除し、全セッション失効と監査ログ記録を行います。
    /// </summary>
    /// <param name="targetAdminId">削除対象管理者の GUID。</param>
    /// <param name="actorAdminId">操作を実行している管理者の GUID。</param>
    /// <param name="actorUsername">操作を実行している管理者のユーザー名。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="clientIp">操作元の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="actorDisplayName">システムログ表示用の操作者ユーザー名（任意）。</param>
    /// <returns>削除結果およびエラー一覧。</returns>
    public async Task<AdminOperationResult<bool>> DeleteAsync(
        Guid targetAdminId,
        Guid? actorAdminId,
        string? actorUsername,
        string actorId,
        string clientIp,
        CancellationToken ct = default,
        string? actorDisplayName = null)
    {
        AdminUserEntity? target = await db.AdminUsers.FirstOrDefaultAsync(a => a.Id == targetAdminId, ct);
        if (target is null)
        {
            return new AdminOperationResult<bool>(
                StatusCodes.Status404NotFound,
                false,
                ["対象の管理者アカウントが見つかりません。"]);
        }

        bool isSelf = (actorAdminId.HasValue && actorAdminId.Value == target.Id)
            || (!string.IsNullOrWhiteSpace(actorUsername)
                && string.Equals(actorUsername.Trim(), target.Username, StringComparison.OrdinalIgnoreCase));
        if (isSelf)
        {
            return new AdminOperationResult<bool>(
                StatusCodes.Status400BadRequest,
                false,
                ["現在ログイン中の自分自身のアカウントは削除できません。"]);
        }

        if (string.Equals(target.Role, ManagementRbac.RoleSuperAdmin, StringComparison.OrdinalIgnoreCase))
        {
            int superCount = await db.AdminUsers.CountAsync(a => a.Role == ManagementRbac.RoleSuperAdmin, ct);
            if (superCount <= 1)
            {
                return new AdminOperationResult<bool>(
                    StatusCodes.Status400BadRequest,
                    false,
                    ["最高管理者が 1 名のみのため削除できません。"]);
            }
        }

        string deletedUsername = target.Username;
        string deletedRole = target.Role;
        db.AdminUsers.Remove(target);
        await db.SaveChangesAsync(ct);

        int revokedCount = sessions.RevokeSessionsByAdminUserId(targetAdminId).Count;

        string resolvedActorDisplay = !string.IsNullOrWhiteSpace(actorDisplayName)
            ? actorDisplayName
            : (!string.IsNullOrWhiteSpace(actorUsername) ? actorUsername.Trim() : actorId);
        telemetry?.AppendLog(
            JinraiFtpdLogLevel.Notice,
            "SECURITY",
            $"管理者アカウント '{deletedUsername}' を削除しました。失効セッション: {revokedCount}、操作者: {resolvedActorDisplay}");

        await audit.RecordAsync(new AuditLogEntryInput(
            "Admin",
            actorId,
            clientIp,
            "ADMIN_USER_DELETE",
            $"admin:{deletedUsername}",
            "Success",
            JsonSerializer.Serialize(new { targetAdminId, role = deletedRole, revokedSessions = revokedCount })), ct);

        return new AdminOperationResult<bool>(StatusCodes.Status204NoContent, true, []);
    }
}
