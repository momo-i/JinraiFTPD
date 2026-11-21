namespace VirtualFTP.Storage.Abstractions;

public sealed record StorageEntryInfo(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset ModifiedAtUtc,
    uint DisplayPermissions = 0x1A4, // 0644 octal
    string OwnerName = "ftp",
    string GroupName = "ftp");

