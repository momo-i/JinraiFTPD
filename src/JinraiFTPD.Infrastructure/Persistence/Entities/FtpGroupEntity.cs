// ============================================================================
// ファイル名 : FtpGroupEntity.cs
// 機能概要   : FTP ユーザーを束ねるグループ情報を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-27
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// FTP ユーザーの所属グループおよび有効状態を管理するデータベースエンティティです。
/// </summary>
public sealed class FtpGroupEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsEnabled { get; set; } = true;

    public int MaxConcurrentConnections { get; set; }

    public string IpAccessRulesJson { get; set; } = string.Empty;

    public string AccessScheduleJson { get; set; } = string.Empty;

    public ICollection<FtpUserGroupEntity> UserGroups { get; set; } = [];
}

