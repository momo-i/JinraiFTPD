using VirtualFTP.Core;

namespace VirtualFTP.Storage.Abstractions;

public interface IStorageWriteHandle : IAsyncDisposable
{
    string TempRelativePath { get; }

    string TargetRelativePath { get; }

    WriteMode Mode { get; }

    long InitialOffset { get; }

    ValueTask<VfsResult<int>> WriteAsync(ReadOnlyMemory<byte> buffer, long offset, CancellationToken ct = default);
}

