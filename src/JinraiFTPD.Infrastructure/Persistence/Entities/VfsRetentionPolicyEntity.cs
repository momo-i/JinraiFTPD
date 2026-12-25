// ============================================================================
// ファイル名 : VfsRetentionPolicyEntity.cs
// 機能概要   : VFS ファイル保持ポリシー（自動アーカイブ・手動削除専用）を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// VFS マウント配下のファイルに対する保持期限・対象パターン・アーカイブ/手動削除アクションを保持するエンティティです。
/// </summary>
public sealed class VfsRetentionPolicyEntity
{
    public string Id { get; set; } = Guid.CreateVersion7().ToString("D");

    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; }

    public string TargetVirtualPath { get; set; } = "/";

    public bool IncludeSubdirectories { get; set; } = true;

    public string FilePattern { get; set; } = "*";

    public string ExcludePatterns { get; set; } = string.Empty;

    public string AgeBasis { get; set; } = "LastWriteTimeUtc";

    public int RetentionDays { get; set; } = 30;

    public string Action { get; set; } = "ArchiveZip";

    public string? ArchiveDestinationPath { get; set; }

    public bool DeleteEmptyDirectories { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

