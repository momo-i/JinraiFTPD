// ============================================================================
// ファイル名 : VfsAclManagementService.cs
// 機能概要   : VFS マウント接続テストおよび ACL ルールの一覧・作成・編集・削除・重複検証・監査記録サービス
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-18
// ============================================================================

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Infrastructure.Storage;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Validation;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [VfsAclManagementService] SCR-030 向けのマウント接続テストおよび個別 ACL ルールの CRUD 操作・重複防止・監査ログ記録を提供します。
/// </summary>
public sealed class VfsAclManagementService(
    JinraiFtpdDbContext db,
    IAuditLogService audit,
    IStorageProviderRegistry? storageProviderRegistry = null)
{
    private const string DuplicateAclMessage =
        "同じ仮想パスと対象ユーザー・グループの ACL はすでに登録されています。変更する場合は一覧から「編集」を行ってください。";

    private readonly IStorageProviderRegistry _storageProviderRegistry =
        storageProviderRegistry ?? new StorageProviderRegistry([new LocalStorageProviderFactory()]);

    /// <summary>
    /// [TestMountConnection] ストレージプロバイダ種別および設定文字列を検証し、接続・到達可能性を日本語メッセージで返します。
    /// </summary>
    /// <param name="req">接続テスト対象リクエスト。</param>
    /// <returns>接続テスト結果と日本語メッセージを含む <see cref="MountTestResponse"/>。</returns>
    /// <remarks>
    /// 注意点：実際のストレージへの到達性・認証確認を行います。
    /// </remarks>
    public MountTestResponse TestMountConnection(MountTestRequest req) =>
        TestMountConnectionAsync(req, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// [TestMountConnectionAsync] 指定されたプロバイダ種別に対応する <see cref="IStorageProviderFactory"/> を用いて接続テストを非同期実行します。
    /// </summary>
    /// <param name="req">接続テスト対象リクエスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>接続テスト結果と日本語メッセージを含む <see cref="MountTestResponse"/>。</returns>
    public async Task<MountTestResponse> TestMountConnectionAsync(
        MountTestRequest req,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);

        string requestedType = string.IsNullOrWhiteSpace(req.ProviderType)
            ? LocalStorageProviderFactory.LocalProviderType
            : InputSanitizer.TrimText(req.ProviderType);

        if (!_storageProviderRegistry.TryGetFactory(requestedType, out IStorageProviderFactory? factory) || factory is null)
        {
            return new MountTestResponse(
                false,
                $"ストレージプロバイダ '{requestedType}' は登録されていないか、対応モジュールが無効化されています。");
        }

        string effectiveConfig = req.RootPathOrConfig ?? string.Empty;
        if (req.MountId is { } mountId && mountId != Guid.Empty)
        {
            MountEntity? existingMount = await db.Mounts
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == mountId, ct);
            if (existingMount is not null)
            {
                effectiveConfig = factory.MergeMaskedConfig(effectiveConfig, existingMount.ProviderConfigEnc);
            }
        }

        var mountContext = new StorageMountContext(
            MountId: req.MountId ?? Guid.Empty,
            VirtualPath: "/",
            ProviderType: factory.ProviderType,
            RootPathOrConfig: effectiveConfig,
            IsReadOnly: false,
            IsEnabled: true);

        try
        {
            StorageConnectionTestResult result = await factory.TestConnectionAsync(mountContext, ct);
            return new MountTestResponse(result.Success, result.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new MountTestResponse(false, $"接続テストに失敗しました({factory.ProviderType}): {ex.Message}");
        }
    }

    /// <summary>
    /// [ListAsync] 登録済み ACL エントリ一覧を仮想パス順で取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ACL エントリ DTO の一覧。</returns>
    public async Task<IReadOnlyList<AclEntryDto>> ListAsync(CancellationToken ct = default)
    {
        List<AclEntryEntity> acls = await db.AclEntries
            .AsNoTracking()
            .OrderBy(a => a.VirtualPathPrefix)
            .ThenBy(a => a.PrincipalType)
            .ThenBy(a => a.PrincipalId)
            .ToListAsync(ct);

        return acls.Select(ToDto).ToArray();
    }

    /// <summary>
    /// [CreateAsync] ACL ルールを検証し、同一の仮想パスと対象ユーザー・グループの重複を検査したうえで新規登録します。
    /// </summary>
    /// <param name="req">ACL 登録リクエスト。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="sourceIp">操作元の IP アドレス。</param>
    /// <param name="allowOverwrite">重複時に既存ルールを上書き更新するかどうか（初回ウィザード向け）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>登録・更新結果またはバリデーション／重複エラー。</returns>
    public async Task<AdminOperationResult<AclEntryDto>> CreateAsync(
        AclUpsertRequest req,
        string actorId,
        string sourceIp,
        bool allowOverwrite,
        CancellationToken ct = default)
    {
        if (!TryValidateAndNormalize(req, out NormalizedAclInput? normalized, out List<string> errors) || normalized is null)
        {
            return new AdminOperationResult<AclEntryDto>(StatusCodes.Status400BadRequest, null, errors);
        }

        AclEntryEntity? duplicate = await FindDuplicateAsync(
            normalized.VirtualPathPrefix,
            normalized.PrincipalType,
            req.PrincipalId,
            excludeId: null,
            ct);

        if (duplicate is not null)
        {
            if (!allowOverwrite)
            {
                return new AdminOperationResult<AclEntryDto>(
                    StatusCodes.Status409Conflict,
                    null,
                    [DuplicateAclMessage]);
            }

            duplicate.VirtualPathPrefix = normalized.VirtualPathPrefix;
            duplicate.PrincipalType = normalized.PrincipalType;
            duplicate.Effect = normalized.Effect;
            duplicate.PermissionsMask = req.PermissionsMask;
            duplicate.InheritToChildren = req.InheritToChildren;
            await db.SaveChangesAsync(ct);

            await RecordAclAuditAsync("ACL_UPDATE", duplicate, actorId, sourceIp, ct);
            return new AdminOperationResult<AclEntryDto>(StatusCodes.Status200OK, ToDto(duplicate), []);
        }

        var entity = new AclEntryEntity
        {
            Id = Guid.CreateVersion7(),
            VirtualPathPrefix = normalized.VirtualPathPrefix,
            PrincipalType = normalized.PrincipalType,
            PrincipalId = req.PrincipalId,
            Effect = normalized.Effect,
            PermissionsMask = req.PermissionsMask,
            InheritToChildren = req.InheritToChildren,
        };
        db.AclEntries.Add(entity);
        await db.SaveChangesAsync(ct);

        await RecordAclAuditAsync("ACL_CREATE", entity, actorId, sourceIp, ct);
        return new AdminOperationResult<AclEntryDto>(StatusCodes.Status201Created, ToDto(entity), []);
    }

    /// <summary>
    /// [UpdateAsync] 指定された ID の ACL ルールを検証・重複確認のうえ更新し、監査ログを記録します。
    /// </summary>
    /// <param name="id">更新対象の ACL ルール ID。</param>
    /// <param name="req">更新内容を含むリクエスト。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="sourceIp">操作元の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後の ACL エントリ DTO またはエラー一覧。</returns>
    public async Task<AdminOperationResult<AclEntryDto>> UpdateAsync(
        Guid id,
        AclUpsertRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!TryValidateAndNormalize(req, out NormalizedAclInput? normalized, out List<string> errors) || normalized is null)
        {
            return new AdminOperationResult<AclEntryDto>(StatusCodes.Status400BadRequest, null, errors);
        }

        AclEntryEntity? entity = await db.AclEntries.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (entity is null)
        {
            return new AdminOperationResult<AclEntryDto>(
                StatusCodes.Status404NotFound,
                null,
                ["指定された ACL ルールが見つかりません。"]);
        }

        AclEntryEntity? duplicate = await FindDuplicateAsync(
            normalized.VirtualPathPrefix,
            normalized.PrincipalType,
            req.PrincipalId,
            excludeId: id,
            ct);

        if (duplicate is not null)
        {
            return new AdminOperationResult<AclEntryDto>(
                StatusCodes.Status409Conflict,
                null,
                [DuplicateAclMessage]);
        }

        entity.VirtualPathPrefix = normalized.VirtualPathPrefix;
        entity.PrincipalType = normalized.PrincipalType;
        entity.PrincipalId = req.PrincipalId;
        entity.Effect = normalized.Effect;
        entity.PermissionsMask = req.PermissionsMask;
        entity.InheritToChildren = req.InheritToChildren;
        await db.SaveChangesAsync(ct);

        await RecordAclAuditAsync("ACL_UPDATE", entity, actorId, sourceIp, ct);
        return new AdminOperationResult<AclEntryDto>(StatusCodes.Status200OK, ToDto(entity), []);
    }

    /// <summary>
    /// [DeleteAsync] 指定された ID の ACL ルールを削除し、監査ログを記録します。
    /// </summary>
    /// <param name="id">削除対象の ACL ルール ID。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="sourceIp">操作元の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除結果またはエラー一覧。</returns>
    public async Task<AdminOperationResult<bool>> DeleteAsync(
        Guid id,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        AclEntryEntity? entity = await db.AclEntries.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (entity is null)
        {
            return new AdminOperationResult<bool>(
                StatusCodes.Status404NotFound,
                false,
                ["指定された ACL ルールが見つかりません。"]);
        }

        db.AclEntries.Remove(entity);
        await db.SaveChangesAsync(ct);

        await RecordAclAuditAsync("ACL_DELETE", entity, actorId, sourceIp, ct);
        return new AdminOperationResult<bool>(StatusCodes.Status204NoContent, true, []);
    }

    /// <summary>
    /// [NormalizeVirtualPath] 仮想パスの重複スラッシュ・末尾スラッシュを正規化します。不正な場合は <see langword="null"/> を返します。
    /// </summary>
    /// <param name="value">入力仮想パス文字列。</param>
    /// <returns>正規化済み仮想パス。形式不正時は <see langword="null"/>。</returns>
    public static string? NormalizeVirtualPath(string? value)
    {
        if (!InputSanitizer.IsValidVirtualPath(value))
        {
            return null;
        }

        string trimmed = InputSanitizer.TrimText(value);
        string[] segments = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length == 0 ? "/" : "/" + string.Join('/', segments);
    }

    private async Task<AclEntryEntity?> FindDuplicateAsync(
        string normalizedVirtualPath,
        string normalizedPrincipalType,
        Guid principalId,
        Guid? excludeId,
        CancellationToken ct)
    {
        List<AclEntryEntity> candidates = await db.AclEntries
            .Where(a => a.PrincipalId == principalId)
            .ToListAsync(ct);

        foreach (AclEntryEntity candidate in candidates)
        {
            if (excludeId.HasValue && candidate.Id == excludeId.Value)
            {
                continue;
            }

            if (!string.Equals(candidate.PrincipalType.Trim(), normalizedPrincipalType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string candidatePath = NormalizeVirtualPath(candidate.VirtualPathPrefix)
                ?? InputSanitizer.TrimText(candidate.VirtualPathPrefix);
            if (string.Equals(candidatePath, normalizedVirtualPath, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return null;
    }

    private async Task RecordAclAuditAsync(
        string action,
        AclEntryEntity entity,
        string actorId,
        string sourceIp,
        CancellationToken ct)
    {
        await audit.RecordAsync(new AuditLogEntryInput(
            "Admin",
            actorId,
            sourceIp,
            action,
            $"acl:{entity.Id:D}",
            "Success",
            JsonSerializer.Serialize(new
            {
                virtualPathPrefix = entity.VirtualPathPrefix,
                principalType = entity.PrincipalType,
                principalId = entity.PrincipalId,
                effect = entity.Effect,
                permissionsMask = entity.PermissionsMask,
            })), ct);
    }

    private static bool TryValidateAndNormalize(
        AclUpsertRequest req,
        out NormalizedAclInput? normalized,
        out List<string> errors)
    {
        errors = [];
        normalized = null;

        string? normalizedPath = NormalizeVirtualPath(req.VirtualPathPrefix);
        if (normalizedPath is null)
        {
            errors.Add("対象仮想パスは \"/\" から始まる有効なパスを指定してください。");
        }

        string rawType = InputSanitizer.TrimText(req.PrincipalType);
        string? normalizedType = rawType.ToLowerInvariant() switch
        {
            "user" => "User",
            "group" => "Group",
            _ => null,
        };
        if (normalizedType is null)
        {
            errors.Add("対象種別は User または Group を指定してください。");
        }

        if (req.PrincipalId == Guid.Empty)
        {
            errors.Add("対象ユーザー・グループを選択してください。");
        }

        string rawEffect = InputSanitizer.TrimText(req.Effect);
        string? normalizedEffect = rawEffect.ToLowerInvariant() switch
        {
            "allow" => "Allow",
            "deny" => "Deny",
            _ => null,
        };
        if (normalizedEffect is null)
        {
            errors.Add("効果は Allow または Deny を指定してください。");
        }

        if (req.PermissionsMask < 0 || req.PermissionsMask > 63)
        {
            errors.Add("権限マスクは 0〜63 の範囲で指定してください。");
        }

        if (errors.Count > 0 || normalizedPath is null || normalizedType is null || normalizedEffect is null)
        {
            return false;
        }

        normalized = new NormalizedAclInput(normalizedPath, normalizedType, normalizedEffect);
        return true;
    }

    private static AclEntryDto ToDto(AclEntryEntity entity) =>
        new(
            entity.Id,
            entity.VirtualPathPrefix,
            entity.PrincipalType,
            entity.PrincipalId,
            entity.Effect,
            entity.PermissionsMask,
            entity.InheritToChildren);

    private sealed record NormalizedAclInput(
        string VirtualPathPrefix,
        string PrincipalType,
        string Effect);
}

