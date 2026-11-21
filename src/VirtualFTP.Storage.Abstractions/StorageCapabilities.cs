namespace VirtualFTP.Storage.Abstractions;

public sealed record StorageCapabilities(
    bool SupportsAtomicRename,
    bool SupportsAppend,
    bool SupportsRandomWriteResume,
    bool SupportsPosixPermissions);

