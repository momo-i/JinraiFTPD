namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class QuotaEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string PrincipalType { get; set; } = "User";

    public Guid PrincipalId { get; set; }

    public Guid? MountId { get; set; }

    public long MaxBytes { get; set; }

    public long UsedBytesCached { get; set; }

    public long ReservedBytes { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public MountEntity? Mount { get; set; }
}

