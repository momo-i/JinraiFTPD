namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class FtpUserEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Username { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public string HomeVirtualPath { get; set; } = "/";

    public int MaxConcurrentSessions { get; set; }

    public int MaxConcurrentTransfers { get; set; }

    public long BandwidthLimitBps { get; set; }

    public string UserLevel { get; set; } = "Normal";

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? LastOnlineAt { get; set; }

    public long UploadedBytes { get; set; }

    public long DownloadedBytes { get; set; }

    public int UploadSpeedLimitKbps { get; set; }

    public int DownloadSpeedLimitKbps { get; set; }

    public bool IgnoreIpCheck { get; set; }

    public bool IgnoreMaxUsersLimit { get; set; }

    public string AllowedIpPatterns { get; set; } = string.Empty;

    public string Memo { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<FtpUserGroupEntity> UserGroups { get; set; } = [];
}

