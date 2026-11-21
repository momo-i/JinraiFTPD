namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class FtpUserGroupEntity
{
    public Guid UserId { get; set; }

    public Guid GroupId { get; set; }

    public DateTimeOffset AssignedAt { get; set; } = DateTimeOffset.UtcNow;

    public FtpUserEntity User { get; set; } = null!;

    public FtpGroupEntity Group { get; set; } = null!;
}

