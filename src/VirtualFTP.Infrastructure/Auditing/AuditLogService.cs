// ============================================================================
// ファイル名 : AuditLogService.cs
// 機能概要   : ハッシュチェーンを用いた改ざん検知対応の監査ログ記録・整合性検証サービス実装
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Core;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;

namespace VirtualFTP.Infrastructure.Auditing;

/// <summary>
/// [AuditLogService] 監査ログの永続化および SHA-256 ハッシュチェーン検証を提供する <see cref="IAuditLogService"/> 実装クラスです。
/// </summary>
/// <param name="dbContext">監査ログを永続化するデータベースコンテキスト。</param>
/// <param name="timeProvider">発生時刻の取得に使用するタイムプロバイダ（省略時は <see cref="TimeProvider.System"/>）。</param>
/// <remarks>
/// 注意点：ハッシュチェーンの連続性を保つため、同一 DB に対する同時書き込み時は直列化やトランザクション管理に留意してください。
/// </remarks>
public sealed class AuditLogService(VirtualFtpDbContext dbContext, TimeProvider? timeProvider = null) : IAuditLogService
{
    public static readonly string GenesisHash = new('0', 64);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// [RecordAsync] 直前エントリのハッシュを連結した新しい監査ログエントリをデータベースに記録します。
    /// </summary>
    /// <param name="entry">記録する監査ログの入力データ。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期記録処理を表す <see cref="Task"/>。</returns>
    /// <remarks>
    /// 注意点：データベースへの挿入および SaveChangesAsync を実行する副作用があります。初回エントリの前段ハッシュには <see cref="GenesisHash"/> を使用します。
    /// </remarks>
    public async Task RecordAsync(AuditLogEntryInput entry, CancellationToken ct = default)
    {
        AuditLogEntity? previous = await dbContext.AuditLogs
            .AsNoTracking()
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

        string prevHash = previous is null ? GenesisHash : ComputeEntryHash(previous);

        var entity = new AuditLogEntity
        {
            Id = Guid.CreateVersion7(),
            OccurredAt = _timeProvider.GetUtcNow(),
            ActorType = entry.ActorType,
            ActorId = entry.ActorId,
            SourceIp = entry.SourceIp,
            Action = entry.Action,
            TargetResource = entry.TargetResource,
            Result = entry.Result,
            DetailJson = entry.DetailJson,
            PrevHash = prevHash,
        };

        dbContext.AuditLogs.Add(entity);
        await dbContext.SaveChangesAsync(ct);
    }

    /// <summary>
    /// [VerifyIntegrityAsync] 保存されている全監査ログのハッシュチェーン整合性を先頭から検証します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>すべてのエントリが改ざんなく連結されている場合は true、不整合がある場合は false を含む <see cref="VfsResult{Boolean}"/>。</returns>
    /// <remarks>
    /// 注意点：全件を Id 昇順で読み込むため、ログ件数が多い場合はメモリ使用量に注意してください。
    /// </remarks>
    public async Task<VfsResult<bool>> VerifyIntegrityAsync(CancellationToken ct = default)
    {
        List<AuditLogEntity> logs = await dbContext.AuditLogs
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(ct);

        string expectedPrevHash = GenesisHash;
        foreach (AuditLogEntity log in logs)
        {
            if (!string.Equals(log.PrevHash, expectedPrevHash, StringComparison.Ordinal))
            {
                return VfsResult<bool>.Success(false);
            }

            expectedPrevHash = ComputeEntryHash(log);
        }

        return VfsResult<bool>.Success(true);
    }

    /// <summary>
    /// [ComputeEntryHash] 監査ログエンティティの各フィールドから SHA-256 ハッシュ（小文字 16 進文字列）を算出します。
    /// </summary>
    /// <param name="entry">ハッシュ計算対象の <see cref="AuditLogEntity"/>。</param>
    /// <returns>64 文字の小文字 16 進数 SHA-256 ダイジェスト文字列。</returns>
    /// <remarks>
    /// 注意点：<paramref name="entry"/> が null の場合は <see cref="NullReferenceException"/> が発生します。
    /// </remarks>
    public static string ComputeEntryHash(AuditLogEntity entry)
    {
        string payload = string.Join(
            '|',
            entry.Id.ToString("D"),
            entry.OccurredAt.ToUniversalTime().ToString("O"),
            entry.ActorType,
            entry.ActorId,
            entry.SourceIp,
            entry.Action,
            entry.TargetResource,
            entry.Result,
            entry.DetailJson,
            entry.PrevHash);

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(hash);
    }
}

