// ============================================================================
// ファイル名 : AclEntryEntity.cs
// 機能概要   : 仮想パスごとのアクセス制御エントリ（ACL）を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Infrastructure.Persistence.Entities;

/// <summary>
/// 仮想パスプレフィックス単位のアクセス許可・拒否ルールを表すデータベースエンティティです。
/// </summary>
public sealed class AclEntryEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string VirtualPathPrefix { get; set; } = "/";

    public string PrincipalType { get; set; } = "User";

    public Guid PrincipalId { get; set; }

    public string Effect { get; set; } = "Allow";

    public int PermissionsMask { get; set; }

    public bool InheritToChildren { get; set; } = true;
}

