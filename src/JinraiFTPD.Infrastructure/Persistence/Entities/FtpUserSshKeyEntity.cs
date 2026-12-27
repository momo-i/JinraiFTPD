// ============================================================================
// ファイル名 : FtpUserSshKeyEntity.cs
// 機能概要   : FTP/SFTP ユーザーに紐づく SSH 公開鍵（OpenSSH 形式・正規化 blob・SHA256 フィンガープリント）を永続化するエンティティ
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// FTP/SFTP ユーザー別の登録済み SSH 公開鍵情報を保持するデータベースエンティティです。
/// </summary>
public sealed class FtpUserSshKeyEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid FtpUserId { get; set; }

    public string Label { get; set; } = string.Empty;

    public string Algorithm { get; set; } = string.Empty;

    public string PublicKeyOpenSsh { get; set; } = string.Empty;

    public string PublicKeyBlobBase64 { get; set; } = string.Empty;

    public string FingerprintSha256 { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? LastUsedAtUtc { get; set; }

    public FtpUserEntity? FtpUser { get; set; }
}

