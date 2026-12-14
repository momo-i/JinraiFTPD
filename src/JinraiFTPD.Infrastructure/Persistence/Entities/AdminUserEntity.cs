// ============================================================================
// ファイル名 : AdminUserEntity.cs
// 機能概要   : 管理UIおよび管理APIの管理者アカウント情報を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// 管理者ユーザーアカウントおよび TOTP・ロックアウト状態を保持するデータベースエンティティです。
/// </summary>
public sealed class AdminUserEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Username { get; set; } = string.Empty;

    public string? PasswordHash { get; set; }

    public string Role { get; set; } = "Operator";

    public string? TotpSecretEnc { get; set; }

    public bool TotpEnabled { get; set; }

    public int FailedLoginCount { get; set; }

    public bool IsLocked { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset? LastFailedLoginAt { get; set; }

    public ICollection<AdminCredentialEntity> Credentials { get; set; } = [];

    public ICollection<AdminWebAuthnCredentialEntity> WebAuthnCredentials { get; set; } = [];
}

