using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using VirtualFTP.Core;

namespace VirtualFTP.Storage.Local;

internal sealed class SafeHandleNavigator : IDisposable
{
    private readonly SafeFileHandle _rootHandle;
    private readonly string _canonicalRootPath;

    private SafeHandleNavigator(SafeFileHandle rootHandle, string canonicalRootPath)
    {
        _rootHandle = rootHandle;
        _canonicalRootPath = canonicalRootPath;
    }

    public SafeFileHandle RootHandle => _rootHandle;

    public static VfsResult<SafeHandleNavigator> Create(string mountRootPath)
    {
        if (string.IsNullOrWhiteSpace(mountRootPath))
        {
            return VfsResult<SafeHandleNavigator>.Failure(ErrorCode.StorageUnavailable, "Mount root path is empty.");
        }

        if (OperatingSystem.IsWindows())
        {
            SafeFileHandle handle = NativeWin32.OpenDirectoryNoReparse(mountRootPath);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                return VfsResult<SafeHandleNavigator>.Failure(ErrorCode.StorageUnavailable, "Failed to open mount root directory.");
            }

            if (NativeWin32.IsReparsePoint(handle))
            {
                handle.Dispose();
                return VfsResult<SafeHandleNavigator>.Failure(ErrorCode.AccessDenied, "Mount root cannot be a reparse point.");
            }

            string? finalPath = NativeWin32.GetFinalPathName(handle);
            if (finalPath is null)
            {
                handle.Dispose();
                return VfsResult<SafeHandleNavigator>.Failure(ErrorCode.StorageUnavailable, "Failed to resolve mount root final path.");
            }

            return VfsResult<SafeHandleNavigator>.Success(new SafeHandleNavigator(handle, finalPath));
        }

        if (OperatingSystem.IsLinux())
        {
            int fd = NativeLinux.open(
                mountRootPath,
                NativeLinux.O_RDONLY | NativeLinux.O_DIRECTORY | NativeLinux.O_NOFOLLOW | NativeLinux.O_CLOEXEC,
                0);
            if (fd < 0)
            {
                return VfsResult<SafeHandleNavigator>.Failure(ErrorCode.StorageUnavailable, "Failed to open Linux mount root.");
            }

            var handle = new SafeFileHandle((nint)fd, ownsHandle: true);
            return VfsResult<SafeHandleNavigator>.Success(new SafeHandleNavigator(handle, mountRootPath));
        }

        return VfsResult<SafeHandleNavigator>.Failure(ErrorCode.StorageUnavailable, "Unsupported OS platform.");
    }

    public VfsResult<SafeFileHandle> OpenDirectory(string relativePath, bool createMissing = false)
    {
        string[] segments = SplitRelativeSegments(relativePath);
        if (OperatingSystem.IsWindows())
        {
            return OpenDirectoryWindows(segments, createMissing);
        }

        if (OperatingSystem.IsLinux())
        {
            return OpenDirectoryLinux(segments, createMissing);
        }

        return VfsResult<SafeFileHandle>.Failure(ErrorCode.StorageUnavailable, "Unsupported OS platform.");
    }

    public VfsResult<(SafeFileHandle ParentDir, string LeafName)> OpenParentDirectory(string relativePath, bool createMissing = false)
    {
        string[] segments = SplitRelativeSegments(relativePath);
        if (segments.Length == 0)
        {
            return VfsResult<(SafeFileHandle, string)>.Failure(ErrorCode.PathInvalid, "Relative path must specify an entry name.");
        }

        string[] parentSegments = segments[..^1];
        string leafName = segments[^1];

        VfsResult<SafeFileHandle> parentResult = OperatingSystem.IsWindows()
            ? OpenDirectoryWindows(parentSegments, createMissing)
            : OperatingSystem.IsLinux()
                ? OpenDirectoryLinux(parentSegments, createMissing)
                : VfsResult<SafeFileHandle>.Failure(ErrorCode.StorageUnavailable, "Unsupported OS platform.");

        if (!parentResult.IsSuccess || parentResult.Value is null)
        {
            return VfsResult<(SafeFileHandle, string)>.Failure(parentResult.ErrorCode, parentResult.DebugMessage);
        }

        return VfsResult<(SafeFileHandle, string)>.Success((parentResult.Value, leafName));
    }

    public VfsResult<SafeFileHandle> OpenFileInDirectory(
        SafeFileHandle parentDirHandle,
        string fileName,
        FileMode mode,
        FileAccess access)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains('/') || fileName.Contains('\\'))
        {
            return VfsResult<SafeFileHandle>.Failure(ErrorCode.PathInvalid, "Invalid leaf file name.");
        }

        if (OperatingSystem.IsWindows())
        {
            string? parentFinalPath = NativeWin32.GetFinalPathName(parentDirHandle);
            if (parentFinalPath is null || !IsWithinRoot(parentFinalPath))
            {
                return VfsResult<SafeFileHandle>.Failure(ErrorCode.AccessDenied, "Parent directory escaped mount boundary.");
            }

            string targetPath = string.Concat(parentFinalPath, "\\", fileName);
            SafeFileHandle fileHandle = NativeWin32.OpenFileNoReparse(targetPath, mode, access);
            if (fileHandle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                fileHandle.Dispose();
                return VfsResult<SafeFileHandle>.Failure(MapWin32Error(err), $"Win32 CreateFileW failed with {err}.");
            }

            if (NativeWin32.IsReparsePoint(fileHandle))
            {
                fileHandle.Dispose();
                return VfsResult<SafeFileHandle>.Failure(ErrorCode.AccessDenied, "Reparse point traversal is prohibited.");
            }

            string? fileFinalPath = NativeWin32.GetFinalPathName(fileHandle);
            if (fileFinalPath is null || !IsWithinRoot(fileFinalPath))
            {
                fileHandle.Dispose();
                return VfsResult<SafeFileHandle>.Failure(ErrorCode.AccessDenied, "File handle escaped mount boundary.");
            }

            return VfsResult<SafeFileHandle>.Success(fileHandle);
        }

        if (OperatingSystem.IsLinux())
        {
            int flags = NativeLinux.O_NOFOLLOW | NativeLinux.O_CLOEXEC;
            flags |= access switch
            {
                FileAccess.Read => NativeLinux.O_RDONLY,
                FileAccess.Write => NativeLinux.O_WRONLY,
                _ => NativeLinux.O_RDWR,
            };

            flags |= mode switch
            {
                FileMode.CreateNew => NativeLinux.O_CREAT | NativeLinux.O_EXCL,
                FileMode.Create => NativeLinux.O_CREAT | NativeLinux.O_TRUNC,
                FileMode.OpenOrCreate => NativeLinux.O_CREAT,
                FileMode.Truncate => NativeLinux.O_TRUNC,
                _ => 0,
            };

            int dirFd = (int)parentDirHandle.DangerousGetHandle();
            int fd = NativeLinux.openat(dirFd, fileName, flags, 0x1A4); // 0644
            if (fd < 0)
            {
                int errno = Marshal.GetLastPInvokeError();
                return VfsResult<SafeFileHandle>.Failure(MapLinuxErrno(errno), $"openat failed with errno {errno}.");
            }

            return VfsResult<SafeFileHandle>.Success(new SafeFileHandle((nint)fd, ownsHandle: true));
        }

        return VfsResult<SafeFileHandle>.Failure(ErrorCode.StorageUnavailable, "Unsupported OS platform.");
    }

    public bool IsWithinRoot(string finalPath)
    {
        return finalPath.Equals(_canonicalRootPath, StringComparison.OrdinalIgnoreCase)
            || finalPath.StartsWith(_canonicalRootPath + "\\", StringComparison.OrdinalIgnoreCase);
    }

    public static string? GetWindowsFinalPath(SafeFileHandle handle) =>
        OperatingSystem.IsWindows() ? NativeWin32.GetFinalPathName(handle) : null;

    public static bool TryGetWindowsFileInfo(SafeFileHandle handle, out long sizeBytes, out DateTimeOffset modifiedAtUtc, out bool isDirectory)
    {
        if (OperatingSystem.IsWindows() && NativeWin32.TryGetFileInfo(handle, out NativeWin32.ByHandleFileInfo info))
        {
            isDirectory = (info.FileAttributes & NativeWin32.FileAttributeDirectory) != 0;
            sizeBytes = isDirectory ? 0 : ((long)info.FileSizeHigh << 32) | info.FileSizeLow;
            long fileTime = ((long)info.LastWriteTimeHigh << 32) | info.LastWriteTimeLow;
            modifiedAtUtc = DateTimeOffset.FromFileTime(fileTime).ToUniversalTime();
            return true;
        }

        sizeBytes = 0;
        modifiedAtUtc = DateTimeOffset.MinValue;
        isDirectory = false;
        return false;
    }

    public VfsResult DeleteEntryInDirectory(SafeFileHandle parentDirHandle, string leafName, bool directoryOnly)
    {
        if (OperatingSystem.IsWindows())
        {
            string? parentFinalPath = NativeWin32.GetFinalPathName(parentDirHandle);
            if (parentFinalPath is null || !IsWithinRoot(parentFinalPath))
            {
                return VfsResult.Failure(ErrorCode.AccessDenied, "Parent directory escaped mount boundary.");
            }

            string targetPath = string.Concat(parentFinalPath, "\\", leafName);
            SafeFileHandle entryHandle = NativeWin32.OpenEntryNoReparse(targetPath);
            if (entryHandle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                entryHandle.Dispose();
                return VfsResult.Failure(MapWin32Error(err), $"Target not accessible ({err}).");
            }

            bool isReparse = NativeWin32.IsReparsePoint(entryHandle);
            bool isDir = NativeWin32.IsDirectory(entryHandle);
            entryHandle.Dispose();

            if (isReparse)
            {
                return VfsResult.Failure(ErrorCode.AccessDenied, "Deleting reparse points is prohibited.");
            }

            if (directoryOnly && !isDir)
            {
                return VfsResult.Failure(ErrorCode.PathInvalid, "Target is not a directory.");
            }

            if (!directoryOnly && isDir)
            {
                return VfsResult.Failure(ErrorCode.PathInvalid, "Target is a directory.");
            }

            bool ok = isDir
                ? NativeWin32.RemoveDirectoryW(targetPath)
                : NativeWin32.DeleteFileW(targetPath);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                return VfsResult.Failure(MapWin32Error(err), $"Delete failed with Win32 error {err}.");
            }

            return VfsResult.Success();
        }

        if (OperatingSystem.IsLinux())
        {
            int dirFd = (int)parentDirHandle.DangerousGetHandle();
            int flags = directoryOnly ? NativeLinux.AT_REMOVEDIR : 0;
            if (NativeLinux.unlinkat(dirFd, leafName, flags) < 0)
            {
                int errno = Marshal.GetLastPInvokeError();
                return VfsResult.Failure(MapLinuxErrno(errno), $"unlinkat failed with errno {errno}.");
            }

            return VfsResult.Success();
        }

        return VfsResult.Failure(ErrorCode.StorageUnavailable, "Unsupported OS platform.");
    }

    public VfsResult MoveEntryBetweenDirectories(
        SafeFileHandle sourceParentHandle,
        string sourceLeafName,
        SafeFileHandle destParentHandle,
        string destLeafName,
        bool replaceExisting)
    {
        if (OperatingSystem.IsWindows())
        {
            string? srcParentPath = NativeWin32.GetFinalPathName(sourceParentHandle);
            string? dstParentPath = NativeWin32.GetFinalPathName(destParentHandle);
            if (srcParentPath is null || dstParentPath is null || !IsWithinRoot(srcParentPath) || !IsWithinRoot(dstParentPath))
            {
                return VfsResult.Failure(ErrorCode.AccessDenied, "Directory escaped mount boundary.");
            }

            string srcPath = string.Concat(srcParentPath, "\\", sourceLeafName);
            string dstPath = string.Concat(dstParentPath, "\\", destLeafName);

            SafeFileHandle srcHandle = NativeWin32.OpenEntryNoReparse(srcPath);
            if (srcHandle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                srcHandle.Dispose();
                return VfsResult.Failure(MapWin32Error(err), $"Source entry not found ({err}).");
            }

            bool isReparse = NativeWin32.IsReparsePoint(srcHandle);
            srcHandle.Dispose();
            if (isReparse)
            {
                return VfsResult.Failure(ErrorCode.AccessDenied, "Moving reparse points is prohibited.");
            }

            uint flags = replaceExisting ? NativeWin32.MoveFileReplaceExisting : 0u;
            if (!NativeWin32.MoveFileExW(srcPath, dstPath, flags))
            {
                int err = Marshal.GetLastWin32Error();
                return VfsResult.Failure(MapWin32Error(err), $"MoveFileExW failed with {err}.");
            }

            return VfsResult.Success();
        }

        if (OperatingSystem.IsLinux())
        {
            int srcFd = (int)sourceParentHandle.DangerousGetHandle();
            int dstFd = (int)destParentHandle.DangerousGetHandle();
            if (NativeLinux.renameat(srcFd, sourceLeafName, dstFd, destLeafName) < 0)
            {
                int errno = Marshal.GetLastPInvokeError();
                return VfsResult.Failure(MapLinuxErrno(errno), $"renameat failed with errno {errno}.");
            }

            return VfsResult.Success();
        }

        return VfsResult.Failure(ErrorCode.StorageUnavailable, "Unsupported OS platform.");
    }

    private VfsResult<SafeFileHandle> OpenDirectoryWindows(string[] segments, bool createMissing)
    {
        string currentPath = _canonicalRootPath;
        SafeFileHandle currentHandle = NativeWin32.OpenDirectoryNoReparse(currentPath);
        if (currentHandle.IsInvalid)
        {
            currentHandle.Dispose();
            return VfsResult<SafeFileHandle>.Failure(ErrorCode.StorageUnavailable, "Failed to re-open mount root.");
        }

        foreach (string segment in segments)
        {
            string nextPath = string.Concat(currentPath, "\\", segment);
            SafeFileHandle nextHandle = NativeWin32.OpenDirectoryNoReparse(nextPath);
            if (nextHandle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                nextHandle.Dispose();

                if (createMissing && (err == NativeWin32.ErrorFileNotFound || err == NativeWin32.ErrorPathNotFound))
                {
                    if (!NativeWin32.CreateDirectoryW(nextPath, nint.Zero))
                    {
                        int createErr = Marshal.GetLastWin32Error();
                        currentHandle.Dispose();
                        return VfsResult<SafeFileHandle>.Failure(MapWin32Error(createErr), $"CreateDirectoryW failed ({createErr}).");
                    }

                    nextHandle = NativeWin32.OpenDirectoryNoReparse(nextPath);
                    if (nextHandle.IsInvalid)
                    {
                        int reopenErr = Marshal.GetLastWin32Error();
                        nextHandle.Dispose();
                        currentHandle.Dispose();
                        return VfsResult<SafeFileHandle>.Failure(MapWin32Error(reopenErr), $"Failed to open created directory ({reopenErr}).");
                    }
                }
                else
                {
                    currentHandle.Dispose();
                    return VfsResult<SafeFileHandle>.Failure(MapWin32Error(err), $"Directory segment '{segment}' open failed ({err}).");
                }
            }

            currentHandle.Dispose();

            if (NativeWin32.IsReparsePoint(nextHandle))
            {
                nextHandle.Dispose();
                return VfsResult<SafeFileHandle>.Failure(ErrorCode.AccessDenied, $"Reparse point detected at segment '{segment}'.");
            }

            string? verifiedPath = NativeWin32.GetFinalPathName(nextHandle);
            if (verifiedPath is null || !IsWithinRoot(verifiedPath))
            {
                nextHandle.Dispose();
                return VfsResult<SafeFileHandle>.Failure(ErrorCode.AccessDenied, $"Directory segment '{segment}' escaped mount root.");
            }

            currentHandle = nextHandle;
            currentPath = verifiedPath;
        }

        return VfsResult<SafeFileHandle>.Success(currentHandle);
    }

    private VfsResult<SafeFileHandle> OpenDirectoryLinux(string[] segments, bool createMissing)
    {
        int rootFd = (int)_rootHandle.DangerousGetHandle();
        int currentFd = NativeLinux.openat(
            rootFd,
            ".",
            NativeLinux.O_RDONLY | NativeLinux.O_DIRECTORY | NativeLinux.O_NOFOLLOW | NativeLinux.O_CLOEXEC,
            0);
        if (currentFd < 0)
        {
            return VfsResult<SafeFileHandle>.Failure(ErrorCode.StorageUnavailable, "Failed to duplicate Linux root fd.");
        }

        var currentHandle = new SafeFileHandle((nint)currentFd, ownsHandle: true);

        foreach (string segment in segments)
        {
            int dirFd = (int)currentHandle.DangerousGetHandle();
            int nextFd = NativeLinux.openat(
                dirFd,
                segment,
                NativeLinux.O_RDONLY | NativeLinux.O_DIRECTORY | NativeLinux.O_NOFOLLOW | NativeLinux.O_CLOEXEC,
                0);

            if (nextFd < 0)
            {
                int errno = Marshal.GetLastPInvokeError();
                if (createMissing && errno == NativeLinux.ENOENT)
                {
                    if (NativeLinux.mkdirat(dirFd, segment, 0x1ED) < 0) // 0755
                    {
                        int mkdirErr = Marshal.GetLastPInvokeError();
                        currentHandle.Dispose();
                        return VfsResult<SafeFileHandle>.Failure(MapLinuxErrno(mkdirErr), $"mkdirat failed ({mkdirErr}).");
                    }

                    nextFd = NativeLinux.openat(
                        dirFd,
                        segment,
                        NativeLinux.O_RDONLY | NativeLinux.O_DIRECTORY | NativeLinux.O_NOFOLLOW | NativeLinux.O_CLOEXEC,
                        0);
                    if (nextFd < 0)
                    {
                        int reopenErr = Marshal.GetLastPInvokeError();
                        currentHandle.Dispose();
                        return VfsResult<SafeFileHandle>.Failure(MapLinuxErrno(reopenErr), $"openat after mkdirat failed ({reopenErr}).");
                    }
                }
                else
                {
                    currentHandle.Dispose();
                    return VfsResult<SafeFileHandle>.Failure(MapLinuxErrno(errno), $"openat failed for '{segment}' ({errno}).");
                }
            }

            currentHandle.Dispose();
            currentHandle = new SafeFileHandle((nint)nextFd, ownsHandle: true);
        }

        return VfsResult<SafeFileHandle>.Success(currentHandle);
    }

    private static string[] SplitRelativeSegments(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return [];
        }

        return relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
    }

    public static ErrorCode MapWin32Error(int error) => error switch
    {
        NativeWin32.ErrorFileNotFound or NativeWin32.ErrorPathNotFound => ErrorCode.PathNotFound,
        NativeWin32.ErrorAccessDenied or NativeWin32.ErrorSharingViolation => ErrorCode.AccessDenied,
        NativeWin32.ErrorFileExists or NativeWin32.ErrorAlreadyExists => ErrorCode.PathConflict,
        _ => ErrorCode.InternalError,
    };

    private static ErrorCode MapLinuxErrno(int errno) => errno switch
    {
        NativeLinux.ENOENT => ErrorCode.PathNotFound,
        NativeLinux.EACCES or NativeLinux.EPERM or NativeLinux.ELOOP => ErrorCode.AccessDenied,
        NativeLinux.EEXIST or NativeLinux.ENOTEMPTY => ErrorCode.PathConflict,
        NativeLinux.ENOTDIR or NativeLinux.EISDIR => ErrorCode.PathInvalid,
        _ => ErrorCode.InternalError,
    };

    public void Dispose()
    {
        _rootHandle.Dispose();
    }

    private static class NativeWin32
    {
        public const uint GenericRead = 0x80000000;
        public const uint GenericWrite = 0x40000000;
        public const uint FileShareReadWriteDelete = 0x00000001 | 0x00000002 | 0x00000004;
        public const uint OpenExisting = 3;
        public const uint CreateNew = 1;
        public const uint CreateAlways = 2;
        public const uint OpenAlways = 4;
        public const uint TruncateExisting = 5;
        public const uint FileFlagBackupSemantics = 0x02000000;
        public const uint FileFlagOpenReparsePoint = 0x00200000;
        public const uint FileAttributeDirectory = 0x00000010;
        public const uint FileAttributeReparsePoint = 0x00000400;
        public const uint MoveFileReplaceExisting = 0x00000001;

        public const int ErrorFileNotFound = 2;
        public const int ErrorPathNotFound = 3;
        public const int ErrorAccessDenied = 5;
        public const int ErrorSharingViolation = 32;
        public const int ErrorFileExists = 80;
        public const int ErrorAlreadyExists = 183;

        [StructLayout(LayoutKind.Sequential)]
        public struct ByHandleFileInfo
        {
            public uint FileAttributes;
            public uint CreationTimeLow;
            public uint CreationTimeHigh;
            public uint LastAccessTimeLow;
            public uint LastAccessTimeHigh;
            public uint LastWriteTimeLow;
            public uint LastWriteTimeHigh;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        public static SafeFileHandle OpenDirectoryNoReparse(string path)
        {
            return CreateFileW(
                path,
                0,
                FileShareReadWriteDelete,
                nint.Zero,
                OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint,
                nint.Zero);
        }

        public static SafeFileHandle OpenEntryNoReparse(string path)
        {
            return CreateFileW(
                path,
                0,
                FileShareReadWriteDelete,
                nint.Zero,
                OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint,
                nint.Zero);
        }

        public static SafeFileHandle OpenFileNoReparse(string path, FileMode mode, FileAccess access)
        {
            uint desiredAccess = access switch
            {
                FileAccess.Read => GenericRead,
                FileAccess.Write => GenericWrite,
                _ => GenericRead | GenericWrite,
            };

            uint disposition = mode switch
            {
                FileMode.CreateNew => CreateNew,
                FileMode.Create => CreateAlways,
                FileMode.Open => OpenExisting,
                FileMode.OpenOrCreate => OpenAlways,
                FileMode.Truncate => TruncateExisting,
                _ => OpenExisting,
            };

            return CreateFileW(
                path,
                desiredAccess,
                FileShareReadWriteDelete,
                nint.Zero,
                disposition,
                FileFlagOpenReparsePoint,
                nint.Zero);
        }

        public static bool IsReparsePoint(SafeFileHandle handle)
        {
            return TryGetFileInfo(handle, out ByHandleFileInfo info)
                && (info.FileAttributes & FileAttributeReparsePoint) != 0;
        }

        public static bool IsDirectory(SafeFileHandle handle)
        {
            return TryGetFileInfo(handle, out ByHandleFileInfo info)
                && (info.FileAttributes & FileAttributeDirectory) != 0;
        }

        public static bool TryGetFileInfo(SafeFileHandle handle, out ByHandleFileInfo info) =>
            GetFileInformationByHandle(handle, out info);

        public static string? GetFinalPathName(SafeFileHandle handle)
        {
            char[] buffer = new char[1024];
            uint len = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
            if (len == 0)
            {
                return null;
            }

            if (len >= buffer.Length)
            {
                buffer = new char[len + 1];
                len = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
                if (len == 0 || len >= buffer.Length)
                {
                    return null;
                }
            }

            return new string(buffer, 0, (int)len);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            nint lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            nint hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(
            SafeFileHandle hFile,
            out ByHandleFileInfo lpFileInformation);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            SafeFileHandle hFile,
            [Out] char[] lpszFilePath,
            uint cchFilePath,
            uint dwFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateDirectoryW(string lpPathName, nint lpSecurityAttributes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteFileW(string lpFileName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveDirectoryW(string lpPathName);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);
    }

    private static class NativeLinux
    {
        public const int O_RDONLY = 0;
        public const int O_WRONLY = 1;
        public const int O_RDWR = 2;
        public const int O_CREAT = 0x40;
        public const int O_EXCL = 0x80;
        public const int O_TRUNC = 0x200;
        public const int O_DIRECTORY = 0x10000;
        public const int O_NOFOLLOW = 0x20000;
        public const int O_CLOEXEC = 0x80000;
        public const int AT_REMOVEDIR = 0x200;

        public const int EPERM = 1;
        public const int ENOENT = 2;
        public const int EACCES = 13;
        public const int EEXIST = 17;
        public const int ENOTDIR = 20;
        public const int EISDIR = 21;
        public const int ENOTEMPTY = 39;
        public const int ELOOP = 40;

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int open(string pathname, int flags, int mode);

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int openat(int dirfd, string pathname, int flags, int mode);

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int mkdirat(int dirfd, string pathname, int mode);

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int unlinkat(int dirfd, string pathname, int flags);

        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int renameat(int olddirfd, string oldpath, int newdirfd, string newpath);
    }
}

