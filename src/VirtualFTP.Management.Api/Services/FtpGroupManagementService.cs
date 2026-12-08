// ============================================================================
// ファイル名 : FtpGroupManagementService.cs
// 機能概要   : FTP グループの一覧取得・作成（説明永続化・重複検証）・削除を担う管理サービス
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-08
// ============================================================================

using Microsoft.EntityFrameworkCore;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Validation;

namespace VirtualFTP.Management.Api.Services;

/// <summary>
/// [FtpGroupManagementService] SCR-020 グループ変更・グループ管理モーダル向けの FTP グループ操作を提供します。
/// </summary>
public sealed class FtpGroupManagementService(VirtualFtpDbContext db)
{
    /// <summary>
    /// [ListAsync] 登録済み FTP グループ一覧（説明含む）を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>グループ DTO 一覧。</returns>
    public async Task<IReadOnlyList<FtpGroupDto>> ListAsync(CancellationToken ct = default)
    {
        List<FtpGroupEntity> groups = await db.FtpGroups
            .AsNoTracking()
            .OrderBy(g => g.Name)
            .ToListAsync(ct);

        return groups
            .Select(g => new FtpGroupDto(g.Id, g.Name, g.Description, g.IsEnabled))
            .ToArray();
    }

    /// <summary>
    /// [CreateAsync] グループ名・説明を検証し、新規 FTP グループを永続化します。
    /// </summary>
    /// <param name="req">グループ作成リクエスト（<see cref="FtpGroupUpsertRequest.FailOnDuplicate"/> が true の場合は重複時に 409 を返却）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成結果およびエラー一覧。</returns>
    public async Task<AdminOperationResult<FtpGroupDto>> CreateAsync(
        FtpGroupUpsertRequest req,
        CancellationToken ct = default)
    {
        string name = InputSanitizer.TrimText(req.Name);
        string? rawDescription = req.Description;
        string? description = string.IsNullOrWhiteSpace(rawDescription) ? null : rawDescription.Trim();
        var errors = new List<string>();

        if (string.IsNullOrEmpty(name))
        {
            errors.Add("グループ名を入力してください。");
        }
        else
        {
            if (InputSanitizer.ContainsControlCharacters(name))
            {
                errors.Add("グループ名に使用できない制御文字が含まれています。");
            }

            if (name.Length > 128)
            {
                errors.Add("グループ名は 128 文字以内で入力してください。");
            }
        }

        if (description is not null)
        {
            if (InputSanitizer.ContainsControlCharacters(description))
            {
                errors.Add("説明に使用できない制御文字が含まれています。");
            }

            if (description.Length > 512)
            {
                errors.Add("説明は 512 文字以内で入力してください。");
            }
        }

        if (errors.Count > 0)
        {
            return new AdminOperationResult<FtpGroupDto>(
                StatusCodes.Status400BadRequest,
                null,
                errors.Distinct(StringComparer.Ordinal).ToArray());
        }

        string lowerName = name.ToLowerInvariant();
        FtpGroupEntity? existing = await db.FtpGroups
            .AsNoTracking()
            .FirstOrDefaultAsync(g => g.Name.ToLower() == lowerName, ct);
        if (existing is not null)
        {
            if (req.FailOnDuplicate)
            {
                return new AdminOperationResult<FtpGroupDto>(
                    StatusCodes.Status409Conflict,
                    null,
                    [$"グループ名 '{name}' はすでに登録されています。別のグループ名を指定してください。"]);
            }

            return new AdminOperationResult<FtpGroupDto>(
                StatusCodes.Status200OK,
                new FtpGroupDto(existing.Id, existing.Name, existing.Description, existing.IsEnabled),
                []);
        }

        var entity = new FtpGroupEntity
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Description = description,
            IsEnabled = req.IsEnabled,
        };
        db.FtpGroups.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return new AdminOperationResult<FtpGroupDto>(
                StatusCodes.Status409Conflict,
                null,
                [$"グループ名 '{name}' はすでに登録されています。別のグループ名を指定してください。"]);
        }

        return new AdminOperationResult<FtpGroupDto>(
            StatusCodes.Status201Created,
            new FtpGroupDto(entity.Id, entity.Name, entity.Description, entity.IsEnabled),
            []);
    }

    /// <summary>
    /// [DeleteAsync] 指定された ID の FTP グループを削除します。
    /// </summary>
    /// <param name="id">削除対象のグループ GUID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除結果およびエラー一覧。</returns>
    public async Task<AdminOperationResult<bool>> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        FtpGroupEntity? entity = await db.FtpGroups.FirstOrDefaultAsync(g => g.Id == id, ct);
        if (entity is null)
        {
            return new AdminOperationResult<bool>(
                StatusCodes.Status404NotFound,
                false,
                ["対象のグループが見つかりません。"]);
        }

        db.FtpGroups.Remove(entity);
        await db.SaveChangesAsync(ct);
        return new AdminOperationResult<bool>(StatusCodes.Status204NoContent, true, []);
    }
}

