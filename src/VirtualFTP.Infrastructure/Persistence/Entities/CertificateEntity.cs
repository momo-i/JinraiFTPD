// ============================================================================
// ファイル名 : CertificateEntity.cs
// 機能概要   : FTPS 等で使用する TLS 証明書および暗号化秘密鍵を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Infrastructure.Persistence.Entities;

/// <summary>
/// サーバー証明書（PEM）と保護された秘密鍵および有効期限を管理するデータベースエンティティです。
/// </summary>
public sealed class CertificateEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public string Usage { get; set; } = "Ftps";

    public string CertPem { get; set; } = string.Empty;

    public string PrivateKeyEnc { get; set; } = string.Empty;

    public DateTimeOffset NotAfter { get; set; }

    public bool IsActive { get; set; }
}

