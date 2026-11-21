namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class AclEntryEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string VirtualPathPrefix { get; set; } = "/";

    public string PrincipalType { get; set; } = "User";

    public Guid PrincipalId { get; set; }

    public string Effect { get; set; } = "Allow";

    public int PermissionsMask { get; set; }

    public bool InheritToChildren { get; set; } = true;
}

