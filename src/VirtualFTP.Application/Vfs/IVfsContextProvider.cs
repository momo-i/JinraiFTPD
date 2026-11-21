using VirtualFTP.Application.Quota;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Vfs;

namespace VirtualFTP.Application.Vfs;

public sealed record MountContext(
    Guid MountId,
    VirtualPath VirtualPath,
    bool IsReadOnly,
    bool IsEnabled,
    IStorageProvider StorageProvider,
    IReadOnlyList<IStorageProvider>? AdditionalProviders = null,
    Guid? OwnerUserId = null,
    Guid? OwnerGroupId = null,
    int OwnerPermissionsMask = 63,
    int GroupPermissionsMask = 0,
    int OtherPermissionsMask = 0,
    long DiskQuotaKb = 0,
    int DownloadSpeedLimitKbps = 0,
    int UploadSpeedLimitKbps = 0,
    bool EnforceReadOnCwdAndList = false)
{
    public IReadOnlyList<IStorageProvider> AllProviders =>
        AdditionalProviders is { Count: > 0 }
            ? [StorageProvider, .. AdditionalProviders]
            : [StorageProvider];
}

public interface IVfsContextProvider
{
    Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default);

    Task<QuotaDefinition?> GetEffectiveQuotaAsync(
        Guid userId,
        IReadOnlyList<Guid> groupIds,
        Guid mountId,
        CancellationToken ct = default);
}

