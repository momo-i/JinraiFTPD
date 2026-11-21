using System.Buffers;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Storage.Local;

public sealed class LocalStorageProvider : IStorageProvider, IDisposable
{
    private readonly SafeHandleNavigator _navigator;

    private LocalStorageProvider(SafeHandleNavigator navigator)
    {
        _navigator = navigator;
    }

    public string ProviderName => "Local";

    public StorageCapabilities Capabilities { get; } = new(
        SupportsAtomicRename: true,
        SupportsAppend: true,
        SupportsRandomWriteResume: true,
        SupportsPosixPermissions: OperatingSystem.IsLinux());

    public static VfsResult<LocalStorageProvider> Create(string mountRootPath)
    {
        VfsResult<SafeHandleNavigator> navResult = SafeHandleNavigator.Create(mountRootPath);
        if (!navResult.IsSuccess || navResult.Value is null)
        {
            return VfsResult<LocalStorageProvider>.Failure(navResult.ErrorCode, navResult.DebugMessage);
        }

        return VfsResult<LocalStorageProvider>.Success(new LocalStorageProvider(navResult.Value));
    }

    public Task<VfsResult<StorageEntryInfo>> GetEntryAsync(string relativePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(string.Empty, string.Empty, true, 0, DateTimeOffset.UtcNow)));
        }

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> parentResult = _navigator.OpenParentDirectory(relativePath);
        if (!parentResult.IsSuccess)
        {
            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(parentResult.ErrorCode, parentResult.DebugMessage));
        }

        using SafeFileHandle parentHandle = parentResult.Value.ParentDir;
        string leafName = parentResult.Value.LeafName;

        // Try opening as file first, then as directory via safe handle traversal
        VfsResult<SafeFileHandle> fileResult = _navigator.OpenFileInDirectory(parentHandle, leafName, FileMode.Open, FileAccess.Read);
        if (fileResult.IsSuccess && fileResult.Value is not null)
        {
            using SafeFileHandle fileHandle = fileResult.Value;
            long length = RandomAccess.GetLength(fileHandle);
            DateTimeOffset modified = GetModifiedUtc(fileHandle);
            return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(leafName, NormalizeRelative(relativePath), false, length, modified)));
        }

        if (fileResult.ErrorCode == ErrorCode.AccessDenied)
        {
            // Could be a reparse point or access denied; check directory open as well
            VfsResult<SafeFileHandle> dirCheck = _navigator.OpenDirectory(relativePath);
            if (dirCheck.IsSuccess && dirCheck.Value is not null)
            {
                using SafeFileHandle dirHandle = dirCheck.Value;
                DateTimeOffset modified = GetModifiedUtc(dirHandle);
                return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                    new StorageEntryInfo(leafName, NormalizeRelative(relativePath), true, 0, modified)));
            }

            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(
                dirCheck.ErrorCode == ErrorCode.AccessDenied ? ErrorCode.AccessDenied : fileResult.ErrorCode,
                fileResult.DebugMessage));
        }

        VfsResult<SafeFileHandle> dirResult = _navigator.OpenDirectory(relativePath);
        if (dirResult.IsSuccess && dirResult.Value is not null)
        {
            using SafeFileHandle dirHandle = dirResult.Value;
            DateTimeOffset modified = GetModifiedUtc(dirHandle);
            return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(leafName, NormalizeRelative(relativePath), true, 0, modified)));
        }

        return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound, "Entry not found."));
    }

    public async IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(
        string relativePath,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await Task.CompletedTask;

        VfsResult<SafeFileHandle> dirResult = _navigator.OpenDirectory(relativePath);
        if (!dirResult.IsSuccess || dirResult.Value is null)
        {
            yield break;
        }

        using SafeFileHandle dirHandle = dirResult.Value;
        string? enumPath = ResolveEnumerationPath(dirHandle);
        if (enumPath is null)
        {
            yield break;
        }

        string baseRel = NormalizeRelative(relativePath);
        var entries = new FileSystemEnumerable<StorageEntryInfo>(
            enumPath,
            (ref FileSystemEntry entry) =>
            {
                string name = entry.FileName.ToString();
                string entryRel = string.IsNullOrEmpty(baseRel) ? name : string.Concat(baseRel, "/", name);
                return new StorageEntryInfo(
                    name,
                    entryRel,
                    entry.IsDirectory,
                    entry.IsDirectory ? 0 : entry.Length,
                    entry.LastWriteTimeUtc);
            },
            new EnumerationOptions
            {
                RecurseSubdirectories = false,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
            });

        foreach (StorageEntryInfo item in entries)
        {
            ct.ThrowIfCancellationRequested();
            yield return item;
        }
    }

    public Task<VfsResult<StorageEntryInfo>> CreateDirectoryAsync(string relativePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        VfsResult<SafeFileHandle> existing = _navigator.OpenDirectory(relativePath);
        if (existing.IsSuccess && existing.Value is not null)
        {
            existing.Value.Dispose();
            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathConflict, "Directory already exists."));
        }

        if (existing.ErrorCode == ErrorCode.AccessDenied)
        {
            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(ErrorCode.AccessDenied, existing.DebugMessage));
        }

        VfsResult<SafeFileHandle> created = _navigator.OpenDirectory(relativePath, createMissing: true);
        if (!created.IsSuccess || created.Value is null)
        {
            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(created.ErrorCode, created.DebugMessage));
        }

        using SafeFileHandle handle = created.Value;
        string normalized = NormalizeRelative(relativePath);
        string leafName = normalized.Contains('/') ? normalized[(normalized.LastIndexOf('/') + 1)..] : normalized;
        return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
            new StorageEntryInfo(leafName, normalized, true, 0, DateTimeOffset.UtcNow)));
    }

    public Task<VfsResult> DeleteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> parentResult = _navigator.OpenParentDirectory(relativePath);
        if (!parentResult.IsSuccess)
        {
            return Task.FromResult(VfsResult.Failure(parentResult.ErrorCode, parentResult.DebugMessage));
        }

        using SafeFileHandle parentHandle = parentResult.Value.ParentDir;
        VfsResult result = _navigator.DeleteEntryInDirectory(parentHandle, parentResult.Value.LeafName, directoryOnly);
        return Task.FromResult(result);
    }

    public Task<VfsResult<StorageEntryInfo>> MoveEntryAsync(
        string sourceRelativePath,
        string destinationRelativePath,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> srcParent = _navigator.OpenParentDirectory(sourceRelativePath);
        if (!srcParent.IsSuccess)
        {
            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(srcParent.ErrorCode, srcParent.DebugMessage));
        }

        using SafeFileHandle srcParentHandle = srcParent.Value.ParentDir;

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> dstParent = _navigator.OpenParentDirectory(destinationRelativePath);
        if (!dstParent.IsSuccess)
        {
            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(dstParent.ErrorCode, dstParent.DebugMessage));
        }

        using SafeFileHandle dstParentHandle = dstParent.Value.ParentDir;

        VfsResult moveResult = _navigator.MoveEntryBetweenDirectories(
            srcParentHandle,
            srcParent.Value.LeafName,
            dstParentHandle,
            dstParent.Value.LeafName,
            replaceExisting: false);

        if (!moveResult.IsSuccess)
        {
            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(moveResult.ErrorCode, moveResult.DebugMessage));
        }

        return GetEntryAsync(destinationRelativePath, ct);
    }

    public Task<VfsResult<IStorageReadHandle>> OpenReadAsync(string relativePath, long offset, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (offset < 0)
        {
            return Task.FromResult(VfsResult<IStorageReadHandle>.Failure(ErrorCode.PathInvalid, "Negative offset."));
        }

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> parentResult = _navigator.OpenParentDirectory(relativePath);
        if (!parentResult.IsSuccess)
        {
            return Task.FromResult(VfsResult<IStorageReadHandle>.Failure(parentResult.ErrorCode, parentResult.DebugMessage));
        }

        using SafeFileHandle parentHandle = parentResult.Value.ParentDir;
        VfsResult<SafeFileHandle> fileResult = _navigator.OpenFileInDirectory(
            parentHandle,
            parentResult.Value.LeafName,
            FileMode.Open,
            FileAccess.Read);

        if (!fileResult.IsSuccess || fileResult.Value is null)
        {
            return Task.FromResult(VfsResult<IStorageReadHandle>.Failure(fileResult.ErrorCode, fileResult.DebugMessage));
        }

        long length = RandomAccess.GetLength(fileResult.Value);
        if (offset > length)
        {
            fileResult.Value.Dispose();
            return Task.FromResult(VfsResult<IStorageReadHandle>.Failure(ErrorCode.PathInvalid, "Offset exceeds file size."));
        }

        IStorageReadHandle handle = new LocalStorageReadHandle(fileResult.Value, NormalizeRelative(relativePath), length);
        return Task.FromResult(VfsResult<IStorageReadHandle>.Success(handle));
    }

    public async Task<VfsResult<IStorageWriteHandle>> OpenWriteAsync(
        string relativePath,
        string transferId,
        WriteMode mode,
        long resumeOffset,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (resumeOffset < 0)
        {
            return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathInvalid, "Negative resume offset.");
        }

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> parentResult =
            _navigator.OpenParentDirectory(relativePath, createMissing: true);
        if (!parentResult.IsSuccess)
        {
            return VfsResult<IStorageWriteHandle>.Failure(parentResult.ErrorCode, parentResult.DebugMessage);
        }

        using SafeFileHandle parentHandle = parentResult.Value.ParentDir;
        string targetLeaf = parentResult.Value.LeafName;
        string normalizedTarget = NormalizeRelative(relativePath);
        string parentRel = normalizedTarget.Contains('/')
            ? normalizedTarget[..normalizedTarget.LastIndexOf('/')]
            : string.Empty;

        string tempLeaf = TempFileNaming.CreateTempFileName(transferId);
        string tempRel = string.IsNullOrEmpty(parentRel) ? tempLeaf : string.Concat(parentRel, "/", tempLeaf);

        // Validate target existence for CreateNew / Append / Resume
        long initialOffset = 0;
        VfsResult<SafeFileHandle> existingTarget = _navigator.OpenFileInDirectory(
            parentHandle,
            targetLeaf,
            FileMode.Open,
            FileAccess.Read);

        if (existingTarget.IsSuccess && existingTarget.Value is not null)
        {
            using SafeFileHandle existingHandle = existingTarget.Value;
            if (mode == WriteMode.CreateNew)
            {
                return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathConflict, "Target file already exists.");
            }

            long existingLen = RandomAccess.GetLength(existingHandle);
            if (mode == WriteMode.Resume && resumeOffset > existingLen)
            {
                return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathInvalid, "Resume offset exceeds existing file size.");
            }

            VfsResult<SafeFileHandle> tempCreateResult = _navigator.OpenFileInDirectory(
                parentHandle,
                tempLeaf,
                FileMode.Create,
                FileAccess.ReadWrite);
            if (!tempCreateResult.IsSuccess || tempCreateResult.Value is null)
            {
                return VfsResult<IStorageWriteHandle>.Failure(tempCreateResult.ErrorCode, tempCreateResult.DebugMessage);
            }

            if (mode is WriteMode.Append or WriteMode.Resume)
            {
                long copyLimit = mode == WriteMode.Append ? existingLen : resumeOffset;
                await CopyHandlePrefixAsync(existingHandle, tempCreateResult.Value, copyLimit, ct);
                initialOffset = copyLimit;
            }

            return VfsResult<IStorageWriteHandle>.Success(
                new LocalStorageWriteHandle(tempCreateResult.Value, tempRel, normalizedTarget, mode, initialOffset));
        }

        if (existingTarget.ErrorCode == ErrorCode.AccessDenied)
        {
            return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.AccessDenied, existingTarget.DebugMessage);
        }

        if (mode == WriteMode.Resume && resumeOffset > 0)
        {
            return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathNotFound, "Cannot resume non-existent file with non-zero offset.");
        }

        VfsResult<SafeFileHandle> newTempResult = _navigator.OpenFileInDirectory(
            parentHandle,
            tempLeaf,
            FileMode.Create,
            FileAccess.ReadWrite);
        if (!newTempResult.IsSuccess || newTempResult.Value is null)
        {
            return VfsResult<IStorageWriteHandle>.Failure(newTempResult.ErrorCode, newTempResult.DebugMessage);
        }

        return VfsResult<IStorageWriteHandle>.Success(
            new LocalStorageWriteHandle(newTempResult.Value, tempRel, normalizedTarget, mode, 0));
    }

    public async Task<VfsResult<StorageEntryInfo>> CommitWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (writeHandle is not LocalStorageWriteHandle localHandle)
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.InternalError, "Invalid write handle type.");
        }

        localHandle.CloseUnderlyingHandle();

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> srcParent =
            _navigator.OpenParentDirectory(localHandle.TempRelativePath);
        if (!srcParent.IsSuccess)
        {
            return VfsResult<StorageEntryInfo>.Failure(srcParent.ErrorCode, srcParent.DebugMessage);
        }

        using SafeFileHandle srcParentHandle = srcParent.Value.ParentDir;

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> dstParent =
            _navigator.OpenParentDirectory(localHandle.TargetRelativePath);
        if (!dstParent.IsSuccess)
        {
            return VfsResult<StorageEntryInfo>.Failure(dstParent.ErrorCode, dstParent.DebugMessage);
        }

        using SafeFileHandle dstParentHandle = dstParent.Value.ParentDir;

        bool replaceExisting = localHandle.Mode != WriteMode.CreateNew;
        VfsResult moveResult = _navigator.MoveEntryBetweenDirectories(
            srcParentHandle,
            srcParent.Value.LeafName,
            dstParentHandle,
            dstParent.Value.LeafName,
            replaceExisting);

        if (!moveResult.IsSuccess)
        {
            return VfsResult<StorageEntryInfo>.Failure(moveResult.ErrorCode, moveResult.DebugMessage);
        }

        return await GetEntryAsync(localHandle.TargetRelativePath, ct);
    }

    public Task<VfsResult> AbortWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (writeHandle is not LocalStorageWriteHandle localHandle)
        {
            return Task.FromResult(VfsResult.Failure(ErrorCode.InternalError, "Invalid write handle type."));
        }

        localHandle.CloseUnderlyingHandle();

        VfsResult<(SafeFileHandle ParentDir, string LeafName)> tempParent =
            _navigator.OpenParentDirectory(localHandle.TempRelativePath);
        if (!tempParent.IsSuccess)
        {
            return Task.FromResult(tempParent.ErrorCode == ErrorCode.PathNotFound
                ? VfsResult.Success()
                : VfsResult.Failure(tempParent.ErrorCode, tempParent.DebugMessage));
        }

        using SafeFileHandle parentHandle = tempParent.Value.ParentDir;
        VfsResult deleteResult = _navigator.DeleteEntryInDirectory(parentHandle, tempParent.Value.LeafName, directoryOnly: false);
        return Task.FromResult(deleteResult.ErrorCode == ErrorCode.PathNotFound ? VfsResult.Success() : deleteResult);
    }

    public async Task<VfsResult<long>> CalculateTempFilesSizeAsync(CancellationToken ct = default)
    {
        long total = 0;
        await foreach (StorageEntryInfo entry in EnumerateTempFilesAsync(ct))
        {
            total += entry.SizeBytes;
        }

        return VfsResult<long>.Success(total);
    }

    public async IAsyncEnumerable<StorageEntryInfo> EnumerateTempFilesAsync(
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var pendingDirs = new Queue<string>();
        pendingDirs.Enqueue(string.Empty);

        while (pendingDirs.Count > 0)
        {
            string currentDir = pendingDirs.Dequeue();
            await foreach (StorageEntryInfo entry in ListDirectoryAsync(currentDir, ct))
            {
                if (entry.IsDirectory)
                {
                    pendingDirs.Enqueue(entry.RelativePath);
                }
                else if (TempFileNaming.IsTempFileName(entry.Name))
                {
                    yield return entry;
                }
            }
        }
    }

    private static async Task CopyHandlePrefixAsync(
        SafeFileHandle source,
        SafeFileHandle destination,
        long bytesToCopy,
        CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(131_072);
        try
        {
            long offset = 0;
            while (offset < bytesToCopy)
            {
                int toRead = (int)Math.Min(buffer.Length, bytesToCopy - offset);
                int read = await RandomAccess.ReadAsync(source, buffer.AsMemory(0, toRead), offset, ct);
                if (read <= 0)
                {
                    break;
                }

                await RandomAccess.WriteAsync(destination, buffer.AsMemory(0, read), offset, ct);
                offset += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static string? ResolveEnumerationPath(SafeFileHandle dirHandle)
    {
        if (OperatingSystem.IsWindows())
        {
            return SafeHandleNavigator.GetWindowsFinalPath(dirHandle);
        }

        if (OperatingSystem.IsLinux())
        {
            return $"/proc/self/fd/{dirHandle.DangerousGetHandle()}";
        }

        return null;
    }

    private static DateTimeOffset GetModifiedUtc(SafeFileHandle handle)
    {
        if (SafeHandleNavigator.TryGetWindowsFileInfo(handle, out _, out DateTimeOffset modified, out _))
        {
            return modified;
        }

        return DateTimeOffset.UtcNow;
    }

    private static string NormalizeRelative(string relativePath) =>
        relativePath.Replace('\\', '/').Trim('/');

    public void Dispose()
    {
        _navigator.Dispose();
    }
}
