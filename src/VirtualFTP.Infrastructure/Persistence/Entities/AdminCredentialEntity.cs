// ============================================================================
// ファイル名 : AdminCredentialEntity.cs
// 機能概要   : 管理者ユーザーに紐づく API キーや公開鍵などの認証資格情報を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Infrastructure.Persistence.Entities;

/// <summary>
/// 管理者の認証資格情報（API トークン、公開鍵など）を表すデータベースエンティティです。
/// </summary>
public sealed class AdminCredentialEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid AdminUserId { get; set; }

    public string CredentialType { get; set; } = string.Empty;

    public string KeyIdentifier { get; set; } = string.Empty;

    public string PublicKeyOrHash { get; set; } = string.Empty;

    public string? Scopes { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public AdminUserEntity AdminUser { get; set; } = null!;
}

