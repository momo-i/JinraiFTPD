// ============================================================================
// ファイル名 : AccountExpiryNotificationEntity.cs
// 機能概要   : アカウント有効期限通知の重複送信抑止履歴を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// [AccountExpiryNotificationEntity] ユーザー ID × 有効期限日時 × 通知種別ごとの送信済み履歴を保持します。
/// </summary>
public sealed class AccountExpiryNotificationEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid FtpUserId { get; set; }

    public DateTimeOffset ExpiresAtUtc { get; set; }

    public string NotificationKind { get; set; } = string.Empty;

    public DateTimeOffset NotifiedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public FtpUserEntity? FtpUser { get; set; }
}

