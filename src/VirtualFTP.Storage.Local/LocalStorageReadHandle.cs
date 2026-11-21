using Microsoft.Win32.SafeHandles;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Storage.Local;

internal sealed class LocalStorageReadHandle(
    SafeFileHandle handle,
    string relativePath,
    long totalSizeBytes) : IStorageReadHandle
{
    public string RelativePath { get; } = relativePath;

    public long TotalSizeBytes { get; } = totalSizeBytes;

    public async ValueTask<VfsResult<int>> ReadAsync(Memory<byte> buffer, long offset, CancellationToken ct = default)
    {
        try
        {
            int bytesRead = await RandomAccess.ReadAsync(handle, buffer, offset, ct);
            return VfsResult<int>.Success(bytesRead);
        }
        catch (OperationCanceledException)
        {
            return VfsResult<int>.Failure(ErrorCode.TransferCancelled, "Read cancelled.");
        }
        catch (Exception ex)
        {
            return VfsResult<int>.Failure(ErrorCode.StorageUnavailable, ex.Message);
        }
    }

    public ValueTask DisposeAsync()
    {
        handle.Dispose();
        return ValueTask.CompletedTask;
    }
}

