using VirtualFTP.Core;

namespace VirtualFTP.Storage.Abstractions;

public interface IStorageReadHandle : IAsyncDisposable
{
    string RelativePath { get; }

    long TotalSizeBytes { get; }

    ValueTask<VfsResult<int>> ReadAsync(Memory<byte> buffer, long offset, CancellationToken ct = default);
}

