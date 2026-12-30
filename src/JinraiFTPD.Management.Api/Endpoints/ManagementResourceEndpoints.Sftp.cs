// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Sftp.cs
// 機能概要   : SFTP SSH ホスト鍵一覧／ローテーションおよび FTP ユーザー別 SSH 公開鍵 CRUD 管理 API エンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-30
// ============================================================================

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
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
    /// <summary>1 ユーザーあたり登録できる SSH 公開鍵の最大件数。</summary>
    public const int MaxSshKeysPerUser = 32;

    /// <summary>SSH 公開鍵ラベルの最大文字数。</summary>
    public const int MaxSshKeyLabelLength = 128;

    /// <summary>
    /// [MapSftpEndpoints] SSH ホスト鍵管理および FTP ユーザー別 SSH 公開鍵管理エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapSftpEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/sftp/host-keys", async (
            HttpContext http,
            SshHostKeyService hostKeyService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            IReadOnlyList<SshHostKeyDto> keys = await hostKeyService.ListActiveHostKeysAsync(ct);
            return Results.Ok(keys);
        });

        group.MapPost("/sftp/host-keys/rotate", async (
            HttpContext http,
            SshHostKeyService hostKeyService,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string? requestedAlgorithm = null;
            if (http.Request.ContentLength is > 0 || http.Request.HasJsonContentType())
            {
                try
                {
                    using var reader = new StreamReader(http.Request.Body);
                    string rawBody = await reader.ReadToEndAsync(ct);
                    if (!string.IsNullOrWhiteSpace(rawBody))
                    {
                        SshHostKeyRotateRequest? payload = JsonSerializer.Deserialize<SshHostKeyRotateRequest>(
                            rawBody,
                            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                        requestedAlgorithm = payload?.Algorithm;
                    }
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new { error = "リクエスト JSON が不正です。" });
                }
            }

            SshHostKeyDto rotated;
            try
            {
                rotated = await hostKeyService.RotateHostKeyAsync(requestedAlgorithm, ct);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }

            IServerSettingsRuntimeNotifier? notifier = http.RequestServices.GetService<IServerSettingsRuntimeNotifier>();
            if (notifier is not null)
            {
                await notifier.NotifySshHostKeysUpdatedAsync(ct);
            }

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "SFTP_HOST_KEY_ROTATE",
                $"sftp-host-key:{rotated.Id:D}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    algorithm = rotated.Algorithm,
                    fingerprintSha256 = rotated.FingerprintSha256,
                })), ct);

            return Results.Ok(rotated);
        });

        group.MapGet("/ftp-users/{userId:guid}/ssh-keys", async (
            Guid userId,
            HttpContext http,
            JinraiFtpdDbContext db,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            bool userExists = await db.FtpUsers.AsNoTracking().AnyAsync(u => u.Id == userId, ct);
            if (!userExists)
            {
                return Results.NotFound(new { error = "指定されたユーザーが見つかりません。" });
            }

            List<FtpUserSshKeyEntity> keys = await db.FtpUserSshKeys
                .AsNoTracking()
                .Where(k => k.FtpUserId == userId)
                .OrderBy(k => k.CreatedAtUtc)
                .ToListAsync(ct);

            return Results.Ok(keys.Select(ToFtpUserSshKeyDto));
        });

        group.MapPost("/ftp-users/{userId:guid}/ssh-keys", async (
            Guid userId,
            FtpUserSshKeyCreateRequest req,
            HttpContext http,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            TimeProvider timeProvider,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            FtpUserEntity? user = await db.FtpUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null)
            {
                return Results.NotFound(new { error = "指定されたユーザーが見つかりません。" });
            }

            string rawLabel = (req.Label ?? string.Empty).Trim();
            if (rawLabel.Length > MaxSshKeyLabelLength)
            {
                return Results.BadRequest(new { error = $"ラベルは {MaxSshKeyLabelLength} 文字以内で入力してください。" });
            }

            if (InputSanitizer.ContainsControlCharacters(rawLabel))
            {
                return Results.BadRequest(new { error = "ラベルに制御文字は使用できません。" });
            }

            if (!SshPublicKeyHelper.TryParse(req.PublicKeyOpenSsh, out ParsedSshPublicKey? parsed, out string? parseError) || parsed is null)
            {
                return Results.BadRequest(new { error = parseError ?? "SSH 公開鍵の形式が不正です。" });
            }

            int currentCount = await db.FtpUserSshKeys.AsNoTracking().CountAsync(k => k.FtpUserId == userId, ct);
            if (currentCount >= MaxSshKeysPerUser)
            {
                return Results.BadRequest(new { error = $"1 ユーザーあたり登録できる SSH 公開鍵は最大 {MaxSshKeysPerUser} 件です。" });
            }

            bool duplicate = await db.FtpUserSshKeys
                .AsNoTracking()
                .AnyAsync(k => k.FtpUserId == userId && k.FingerprintSha256 == parsed.FingerprintSha256, ct);
            if (duplicate)
            {
                return Results.Conflict(new { error = "同じフィンガープリントの SSH 公開鍵は既に登録されています。" });
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            string effectiveLabel = rawLabel.Length > 0
                ? rawLabel
                : (!string.IsNullOrWhiteSpace(parsed.Comment) ? parsed.Comment[..Math.Min(parsed.Comment.Length, MaxSshKeyLabelLength)] : parsed.Algorithm);

            var entity = new FtpUserSshKeyEntity
            {
                Id = Guid.CreateVersion7(now),
                FtpUserId = userId,
                Label = effectiveLabel,
                Algorithm = parsed.Algorithm,
                PublicKeyOpenSsh = parsed.NormalizedOpenSsh,
                PublicKeyBlobBase64 = parsed.KeyBlobBase64,
                FingerprintSha256 = parsed.FingerprintSha256,
                CreatedAtUtc = now,
                LastUsedAtUtc = null,
            };

            db.FtpUserSshKeys.Add(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "FTP_USER_SSH_KEY_ADD",
                $"ftpuser:{user.Username}/ssh-key:{entity.Id:D}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    userId,
                    label = entity.Label,
                    algorithm = entity.Algorithm,
                    fingerprintSha256 = entity.FingerprintSha256,
                })), ct);

            return Results.Created($"/api/v1/ftp-users/{userId:D}/ssh-keys/{entity.Id:D}", ToFtpUserSshKeyDto(entity));
        });

        group.MapDelete("/ftp-users/{userId:guid}/ssh-keys/{keyId:guid}", async (
            Guid userId,
            Guid keyId,
            HttpContext http,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            FtpUserEntity? user = await db.FtpUsers.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null)
            {
                return Results.NotFound(new { error = "指定されたユーザーが見つかりません。" });
            }

            FtpUserSshKeyEntity? key = await db.FtpUserSshKeys
                .FirstOrDefaultAsync(k => k.Id == keyId && k.FtpUserId == userId, ct);
            if (key is null)
            {
                return Results.NotFound(new { error = "指定された SSH 公開鍵が見つかりません。" });
            }

            db.FtpUserSshKeys.Remove(key);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "FTP_USER_SSH_KEY_DELETE",
                $"ftpuser:{user.Username}/ssh-key:{key.Id:D}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    userId,
                    label = key.Label,
                    algorithm = key.Algorithm,
                    fingerprintSha256 = key.FingerprintSha256,
                })), ct);

            return Results.NoContent();
        });
    }

    /// <summary>
    /// [ToFtpUserSshKeyDto] ユーザー別 SSH 公開鍵エンティティを API レスポンス DTO へ変換します。
    /// </summary>
    private static FtpUserSshKeyDto ToFtpUserSshKeyDto(FtpUserSshKeyEntity entity) => new(
        entity.Id,
        entity.FtpUserId,
        entity.Label,
        entity.Algorithm,
        entity.PublicKeyOpenSsh,
        entity.FingerprintSha256,
        entity.CreatedAtUtc,
        entity.LastUsedAtUtc);
}

