using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Vfs;

namespace VirtualFTP.UnitTests.Vfs;

public sealed class VfsDirectoryFilterTests
{
    private readonly VfsService _sut = new();

    [Fact]
    public async Task UT009_ListDirectoryAndGetEntry_HidesTemporaryTransferFiles()
    {
        var stubProvider = new StubStorageProvider(
        [
            new StorageEntryInfo("readme.txt", "pub/readme.txt", false, 128, DateTimeOffset.UtcNow),
            new StorageEntryInfo(".vftp.part.tx-001.tmp", "pub/.vftp.part.tx-001.tmp", false, 4096, DateTimeOffset.UtcNow),
            new StorageEntryInfo("subdir", "pub/subdir", true, 0, DateTimeOffset.UtcNow),
        ]);

        var listed = new List<StorageEntryInfo>();
        await foreach (StorageEntryInfo entry in _sut.ListDirectoryAsync(stubProvider, "pub"))
        {
            listed.Add(entry);
        }

        listed.Select(x => x.Name).Should().BeEquivalentTo(["readme.txt", "subdir"]);

        VfsResult<StorageEntryInfo> directTempGet = await _sut.GetEntryAsync(stubProvider, "pub/.vftp.part.tx-001.tmp");
        directTempGet.IsSuccess.Should().BeFalse();
        directTempGet.ErrorCode.Should().Be(ErrorCode.PathNotFound);
    }

    private sealed class StubStorageProvider(IReadOnlyList<StorageEntryInfo> entries) : IStorageProvider
    {
        public string ProviderName => "Stub";

        public StorageCapabilities Capabilities { get; } = new(true, true, true, false);

        public Task<VfsResult<StorageEntryInfo>> GetEntryAsync(string relativePath, CancellationToken ct = default)
        {
            StorageEntryInfo? found = entries.FirstOrDefault(e => e.RelativePath == relativePath);
            return Task.FromResult(found is not null
                ? VfsResult<StorageEntryInfo>.Success(found)
                : VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound));
        }

        public async IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(
            string relativePath,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (StorageEntryInfo entry in entries)
            {
                yield return entry;
            }
        }

        public Task<VfsResult<StorageEntryInfo>> CreateDirectoryAsync(string relativePath, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VfsResult> DeleteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VfsResult<StorageEntryInfo>> MoveEntryAsync(string sourceRelativePath, string destinationRelativePath, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VfsResult<IStorageReadHandle>> OpenReadAsync(string relativePath, long offset, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VfsResult<IStorageWriteHandle>> OpenWriteAsync(string relativePath, string transferId, WriteMode mode, long resumeOffset, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VfsResult<StorageEntryInfo>> CommitWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VfsResult> AbortWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<VfsResult<long>> CalculateTempFilesSizeAsync(CancellationToken ct = default) =>
            Task.FromResult(VfsResult<long>.Success(0));

        public async IAsyncEnumerable<StorageEntryInfo> EnumerateTempFilesAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}

