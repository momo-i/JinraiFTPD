// ============================================================================
// ファイル名 : CertificateEntity.cs
// 機能概要   : FTPS 等で使用する TLS 証明書および暗号化秘密鍵を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-29
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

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

    public string SourceType { get; set; } = "Manual";

    public string? AcmeProvider { get; set; }

    public string? AcmeDirectoryUrl { get; set; }

    public string? AcmeAccountEmail { get; set; }

    public string? AcmeAccountKeyPem { get; set; }

    public string? AcmeAccountUrl { get; set; }

    public string? AcmeEabKid { get; set; }

    public string? AcmeEabHmacKey { get; set; }

    public string DomainsJson { get; set; } = "[]";

    public string? ChallengeType { get; set; }

    public string? ChallengeConfigJson { get; set; }

    public string? PendingOrderJson { get; set; }

    public bool AutoRenewEnabled { get; set; }

    public int RenewBeforeDays { get; set; } = 30;

    public string Status { get; set; } = "Inactive";

    public DateTimeOffset? RevokedAtUtc { get; set; }

    public string? RevokeReason { get; set; }

    public string Issuer { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public DateTimeOffset? NotBeforeUtc { get; set; }

    public string Thumbprint { get; set; } = string.Empty;

    public bool IsActiveForFtps { get; set; }

    public bool IsActiveForManagement { get; set; }

    public DateTimeOffset? CreatedAtUtc { get; set; }

    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public bool AutoReloadEnabled { get; set; }

    public string? SourceCertFilePath { get; set; }

    public string? SourceKeyFilePath { get; set; }

    public DateTimeOffset? LastAutoReloadCheckAt { get; set; }

    public string? LastAutoReloadError { get; set; }
}

