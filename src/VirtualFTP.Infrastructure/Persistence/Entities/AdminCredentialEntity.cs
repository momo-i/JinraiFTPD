namespace VirtualFTP.Infrastructure.Persistence.Entities;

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

