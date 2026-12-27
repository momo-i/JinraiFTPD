// ============================================================================
// ファイル名 : ShareLinkAccessLogEntity.cs
// 機能概要   : セキュア共有リンクのアクセス履歴 (share_link_access_logs テーブル) の EF Core エンティティ定義
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// [ShareLinkAccessLogEntity] 公開共有リンクに対するアクセス・認証失敗・ダウンロード・アップロード履歴を保持するエンティティです。
/// </summary>
public sealed class ShareLinkAccessLogEntity
{
    public Guid Id { get; set; }

    public Guid ShareLinkId { get; set; }

    public DateTimeOffset AccessedAtUtc { get; set; }

    public string ClientIp { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string? FileName { get; set; }

    public long BytesTransferred { get; set; }

    public bool Succeeded { get; set; }

    public string? FailureReason { get; set; }

    public ShareLinkEntity ShareLink { get; set; } = null!;
}

