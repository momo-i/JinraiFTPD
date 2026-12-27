// ============================================================================
// ファイル名 : SshHostKeyEntity.cs
// 機能概要   : SFTP サーバーの SSH ホスト鍵（暗号化秘密鍵 PEM・OpenSSH 公開鍵・SHA256 フィンガープリント）を永続化するエンティティ
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// SFTP サーバーが提示する SSH ホスト鍵を保持するデータベースエンティティです。
/// </summary>
/// <remarks>
/// 注意点：<see cref="EncryptedPrivateKeyPem"/> には必ず <c>CertificateSecretProtector</c> で暗号化した値のみを保存し、平文保存は禁止します。
/// </remarks>
public sealed class SshHostKeyEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Algorithm { get; set; } = string.Empty;

    public string PublicKeyOpenSsh { get; set; } = string.Empty;

    public string FingerprintSha256 { get; set; } = string.Empty;

    public string EncryptedPrivateKeyPem { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

