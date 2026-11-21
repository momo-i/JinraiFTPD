using Microsoft.Win32.SafeHandles;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Storage.Local;

internal sealed class LocalStorageWriteHandle(
    SafeFileHandle handle,
    string tempRelativePath,
    string targetRelativePath,
    WriteMode mode,
    long initialOffset) : IStorageWriteHandle
{
    private bool _disposed;

    public string TempRelativePath { get; } = tempRelativePath;

    public string TargetRelativePath { get; } = targetRelativePath;

    public WriteMode Mode { get; } = mode;

    public long InitialOffset { get; } = initialOffset;

    public async ValueTask<VfsResult<int>> WriteAsync(ReadOnlyMemory<byte> buffer, long offset, CancellationToken ct = default)
    {
        try
        {
            await RandomAccess.WriteAsync(handle, buffer, offset, ct);
            return VfsResult<int>.Success(buffer.Length);
        }
        catch (OperationCanceledException)
        {
            return VfsResult<int>.Failure(ErrorCode.TransferCancelled, "Write cancelled.");
        }
        catch (Exception ex)
        {
            return VfsResult<int>.Failure(ErrorCode.StorageUnavailable, ex.Message);
        }
    }

    public void CloseUnderlyingHandle()
    {
        if (!_disposed)
        {
            _disposed = true;
            handle.Dispose();
        }
    }

    public ValueTask DisposeAsync()
    {
        CloseUnderlyingHandle();
        return ValueTask.CompletedTask;
    }
}

