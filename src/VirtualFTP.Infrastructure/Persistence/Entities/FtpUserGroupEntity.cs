// ============================================================================
// ファイル名 : FtpUserGroupEntity.cs
// 機能概要   : FTP ユーザーと FTP グループの多対多関連を永続化する中間エンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Infrastructure.Persistence.Entities;

/// <summary>
/// <see cref="FtpUserEntity"/> と <see cref="FtpGroupEntity"/> の所属関係を表す中間データベースエンティティです。
/// </summary>
public sealed class FtpUserGroupEntity
{
    public Guid UserId { get; set; }

    public Guid GroupId { get; set; }

    public DateTimeOffset AssignedAt { get; set; } = DateTimeOffset.UtcNow;

    public FtpUserEntity User { get; set; } = null!;

    public FtpGroupEntity Group { get; set; } = null!;
}

