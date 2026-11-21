namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class FtpGroupEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsEnabled { get; set; } = true;

    public ICollection<FtpUserGroupEntity> UserGroups { get; set; } = [];
}

