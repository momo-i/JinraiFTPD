using System.Runtime.CompilerServices;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Vfs;

public sealed class VfsService
{
    public async Task<VfsResult<StorageEntryInfo>> GetEntryAsync(
        IStorageProvider storageProvider,
        string providerRelativePath,
        CancellationToken ct = default)
    {
        VfsResult<StorageEntryInfo> result = await storageProvider.GetEntryAsync(providerRelativePath, ct);
        if (!result.IsSuccess || result.Value is null)
        {
            return result;
        }

        if (TempFileNaming.IsTempFileName(result.Value.Name))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound, "Temporary files are hidden from VFS.");
        }

        return result;
    }

    public async Task<VfsResult<StorageEntryInfo>> GetEntryUnionAsync(
        IReadOnlyList<IStorageProvider> storageProviders,
        string providerRelativePath,
        CancellationToken ct = default)
    {
        VfsResult<StorageEntryInfo>? lastFailure = null;
        foreach (IStorageProvider provider in storageProviders)
        {
            VfsResult<StorageEntryInfo> result = await GetEntryAsync(provider, providerRelativePath, ct);
            if (result.IsSuccess && result.Value is not null)
            {
                return result;
            }

            lastFailure = result;
        }

        return lastFailure ?? VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound, "Entry not found.");
    }

    public async IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(
        IStorageProvider storageProvider,
        string providerRelativePath,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (StorageEntryInfo entry in storageProvider.ListDirectoryAsync(providerRelativePath, ct))
        {
            if (TempFileNaming.IsTempFileName(entry.Name))
            {
                continue;
            }

            yield return entry;
        }
    }

    public async IAsyncEnumerable<StorageEntryInfo> ListDirectoryUnionAsync(
        IReadOnlyList<IStorageProvider> storageProviders,
        string providerRelativePath,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var seen = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (IStorageProvider provider in storageProviders)
        {
            await foreach (StorageEntryInfo entry in provider.ListDirectoryAsync(providerRelativePath, ct))
            {
                if (TempFileNaming.IsTempFileName(entry.Name) || !seen.Add(entry.Name))
                {
                    continue;
                }

                yield return entry;
            }
        }
    }
}

