// ============================================================================
// ファイル名 : ShareLinkEntity.cs
// 機能概要   : セキュア共有リンク (share_links テーブル) の EF Core エンティティ定義
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// [ShareLinkEntity] 外部向けセキュア共有リンクのメタデータを保持するエンティティです (生トークンは保存しません)。
/// </summary>
public sealed class ShareLinkEntity
{
    public Guid Id { get; set; }

    public string TokenHashSha256 { get; set; } = string.Empty;

    public string TokenPrefix { get; set; } = string.Empty;

    public string ShareType { get; set; } = "download";

    public Guid OwnerFtpUserId { get; set; }

    public string VirtualPath { get; set; } = "/";

    public string VirtualPathsJson { get; set; } = string.Empty;

    public bool BundleAsZip { get; set; }

    public string DisplayName { get; set; } = string.Empty;

    public string? PasswordHash { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }

    public int MaxUses { get; set; }

    public int UsedCount { get; set; }

    public long MaxUploadSizeBytes { get; set; }

    public bool AllowOverwrite { get; set; }

    public bool IsRevoked { get; set; }

    public DateTimeOffset? RevokedAtUtc { get; set; }

    public Guid? CreatedByAdminId { get; set; }

    public string CreatedByAdminUsername { get; set; } = string.Empty;

    public string Note { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? LastAccessedAtUtc { get; set; }

    public FtpUserEntity OwnerFtpUser { get; set; } = null!;

    public List<ShareLinkAccessLogEntity> AccessLogs { get; set; } = [];
}

