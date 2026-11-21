namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class AdminUserEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Username { get; set; } = string.Empty;

    public string? PasswordHash { get; set; }

    public string Role { get; set; } = "Operator";

    public string? TotpSecretEnc { get; set; }

    public bool TotpEnabled { get; set; }

    public int FailedLoginCount { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public ICollection<AdminCredentialEntity> Credentials { get; set; } = [];
}

