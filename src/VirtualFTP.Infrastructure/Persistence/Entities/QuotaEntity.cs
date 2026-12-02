// ============================================================================
// ファイル名 : QuotaEntity.cs
// 機能概要   : プリンシパルおよびマウント単位のディスク容量クォータと使用量キャッシュを永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Infrastructure.Persistence.Entities;

/// <summary>
/// ユーザーまたはグループに対する最大容量・使用済みキャッシュ・予約済み容量を管理するデータベースエンティティです。
/// </summary>
public sealed class QuotaEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string PrincipalType { get; set; } = "User";

    public Guid PrincipalId { get; set; }

    public Guid? MountId { get; set; }

    public long MaxBytes { get; set; }

    public long UsedBytesCached { get; set; }

    public long ReservedBytes { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public MountEntity? Mount { get; set; }
}

