namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class MountEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string VirtualPath { get; set; } = string.Empty;

    public string ProviderType { get; set; } = "Local";

    public string ProviderConfigEnc { get; set; } = string.Empty;

    public bool IsReadOnly { get; set; }

    public bool IsEnabled { get; set; } = true;

    public Guid? OwnerUserId { get; set; }

    public Guid? OwnerGroupId { get; set; }

    public int OwnerPermissionsMask { get; set; } = 63;

    public int GroupPermissionsMask { get; set; } = 0;

    public int OtherPermissionsMask { get; set; } = 0;

    public long DiskQuotaKb { get; set; }

    public int DownloadSpeedLimitKbps { get; set; }

    public int UploadSpeedLimitKbps { get; set; }

    public bool EnforceReadOnCwdAndList { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

