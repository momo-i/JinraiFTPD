// ============================================================================
// ファイル名 : IpBlockEntity.cs
// 機能概要   : 自動および手動でブロックされた接続元 IP アドレスを永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// [IpBlockEntity] ブルートフォース対策の自動ブロックおよび管理者による手動 IP ブロック情報を保持する DB エンティティです。
/// </summary>
public sealed class IpBlockEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string IpAddress { get; set; } = string.Empty;

    public string BlockType { get; set; } = "Auto";

    public string Source { get; set; } = "Ftp";

    public string Reason { get; set; } = string.Empty;

    public int FailureCount { get; set; }

    public DateTimeOffset BlockedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? ExpiresAtUtc { get; set; }

    public string? CreatedBy { get; set; }
}

