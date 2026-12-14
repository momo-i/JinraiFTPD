// ============================================================================
// ファイル名 : AdminWebAuthnCredentialEntity.cs
// 機能概要   : 管理者の WebAuthn / FIDO2 パスキー資格情報および署名カウンタを永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// 管理者ユーザーに紐づく WebAuthn / FIDO2 パスキー（Windows Hello・物理セキュリティキー等）を保持するデータベースエンティティです。
/// </summary>
public sealed class AdminWebAuthnCredentialEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid AdminUserId { get; set; }

    public byte[] CredentialId { get; set; } = [];

    public byte[] PublicKey { get; set; } = [];

    public uint SignCount { get; set; }

    public string DeviceName { get; set; } = string.Empty;

    public string Aaguid { get; set; } = "00000000-0000-0000-0000-000000000000";

    public string Transports { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? LastUsedAt { get; set; }

    public AdminUserEntity AdminUser { get; set; } = null!;
}

