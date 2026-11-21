using VirtualFTP.Core;

namespace VirtualFTP.Storage.Abstractions;

public interface IStorageProvider
{
    string ProviderName { get; }

    StorageCapabilities Capabilities { get; }

    Task<VfsResult<StorageEntryInfo>> GetEntryAsync(string relativePath, CancellationToken ct = default);

    IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(string relativePath, CancellationToken ct = default);

    Task<VfsResult<StorageEntryInfo>> CreateDirectoryAsync(string relativePath, CancellationToken ct = default);

    Task<VfsResult> DeleteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct = default);

    Task<VfsResult<StorageEntryInfo>> MoveEntryAsync(
        string sourceRelativePath,
        string destinationRelativePath,
        CancellationToken ct = default);

    Task<VfsResult<IStorageReadHandle>> OpenReadAsync(string relativePath, long offset, CancellationToken ct = default);

    Task<VfsResult<IStorageWriteHandle>> OpenWriteAsync(
        string relativePath,
        string transferId,
        WriteMode mode,
        long resumeOffset,
        CancellationToken ct = default);

    Task<VfsResult<StorageEntryInfo>> CommitWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default);

    Task<VfsResult> AbortWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default);

    Task<VfsResult<long>> CalculateTempFilesSizeAsync(CancellationToken ct = default);

    IAsyncEnumerable<StorageEntryInfo> EnumerateTempFilesAsync(CancellationToken ct = default);
}
