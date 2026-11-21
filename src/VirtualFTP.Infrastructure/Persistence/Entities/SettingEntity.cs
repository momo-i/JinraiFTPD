namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class SettingEntity
{
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    public long Generation { get; set; } = 1;

    public bool RequiresRestart { get; set; }
}

