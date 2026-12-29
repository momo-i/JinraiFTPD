// ============================================================================
// ファイル名 : SafeHandleNavigator.cs
// 機能概要   : Windows/Linux ネイティブAPIを用いてリパースポイント・シンボリックリンク越境を防止する安全なパス走査ナビゲーター
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using JinraiFTPD.Core;

namespace JinraiFTPD.Storage.Local;

/// <summary>
/// マウントルート配下のディレクトリ走査・ファイルオープン・削除・移動をシンボリックリンク／リパースポイント追跡なしで実行するナビゲータークラスです。
/// </summary>
internal sealed class SafeHandleNavigator : IDisposable
{
    private readonly SafeFileHandle _rootHandle;
    private readonly string _canonicalRootPath;

    /// <summary>
    /// [SafeHandleNavigator] 検証済みのマウントルートハンドルと正規パスでインスタンスを初期化します。
    /// </summary>
    /// <param name="rootHandle">マウントルートディレクトリの <see cref="SafeFileHandle"/>。</param>
    /// <param name="canonicalRootPath">マウントルートの正規化済みパス。</param>
    /// <remarks>
    /// 注意点：外部からは <see cref="Create(string)"/> を通じて生成してください。
    /// </remarks>
    private SafeHandleNavigator(SafeFileHandle rootHandle, string canonicalRootPath)
    {
        _rootHandle = rootHandle;
        _canonicalRootPath = canonicalRootPath;
    }

    public SafeFileHandle RootHandle => _rootHandle;

    /// <summary>
    /// [ResolvePhysicalPath] マウントルートからの相対パスに対応する正規化済み物理パスを構築します。
    /// </summary>
    /// <param name="relativePath">マウントルートからの相対パス。</param>
    /// <returns>結合された物理ファイルパス。</returns>
    /// <remarks>
    /// 注意点：アップロード確定前フックからの読み取り専用検査パス解決に使用します。
    /// </remarks>
    public string ResolvePhysicalPath(string relativePath)
    {
        string[] segments = SplitRelativeSegments(relativePath);
        if (segments.Length == 0)
        {
            return _canonicalRootPath;
        }

        return Path.Combine([_canonicalRootPath, .. segments]);
    }

    /// <summary>
    /// [Create] マウントルートディレクトリをリパースポイント／シンボリックリンク非追跡で開き、<see cref="SafeHandleNavigator"/> を生成します。
    /// </summary>
    /// <param name="mountRootPath">マウントルートディレクトリのパス。</param>
    /// <returns>生成されたナビゲーターを含む <see cref="VfsResult{SafeHandleNavigator}"/>。</returns>
    /// <remarks>
    /// 注意点：Windows および Linux 以外の OS では失敗を返します。ルートがリパースポイントの場合はアクセス拒否となります。
    /// </remarks>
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

            return VfsResult<SafeHandleNavigator>.Success(new SafeHandleNavigator(handle, NormalizeWindowsCanonicalPath(finalPath)));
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

    /// <summary>
    /// [OpenDirectory] 相対パスで指定されたディレクトリをマウントルートからセグメント単位で安全に開きます。
    /// </summary>
    /// <param name="relativePath">マウントルートからの相対ディレクトリパス。</param>
    /// <param name="createMissing">存在しない中間・末尾ディレクトリを自動作成する場合は true。</param>
    /// <returns>開かれたディレクトリの <see cref="SafeFileHandle"/> を含む結果。</returns>
    /// <remarks>
    /// 注意点：途中経路にリパースポイントやマウント境界外への逸脱がある場合は <see cref="ErrorCode.AccessDenied"/> を返します。
    /// </remarks>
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

    /// <summary>
    /// [OpenParentDirectory] 相対パスの親ディレクトリハンドルと末尾エントリ名を分離して解決します。
    /// </summary>
    /// <param name="relativePath">対象エントリのマウントルートからの相対パス。</param>
    /// <param name="createMissing">親ディレクトリが存在しない場合に自動作成する場合は true。</param>
    /// <returns>親ディレクトリハンドルと末尾エントリ名のタプルを含む結果。</returns>
    /// <remarks>
    /// 注意点：<paramref name="relativePath"/> が空（ルート自身）の場合は <see cref="ErrorCode.PathInvalid"/> を返します。
    /// </remarks>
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

    /// <summary>
    /// [OpenFileInDirectory] 指定された親ディレクトリハンドル直下のファイルを安全にオープンします。
    /// </summary>
    /// <param name="parentDirHandle">検証済み親ディレクトリの <see cref="SafeFileHandle"/>。</param>
    /// <param name="fileName">親ディレクトリ直下のファイル名（区切り文字不可）。</param>
    /// <param name="mode">ファイルのオープンモード。</param>
    /// <param name="access">ファイルへのアクセス種別。</param>
    /// <returns>オープンされたファイルの <see cref="SafeFileHandle"/> を含む結果。</returns>
    /// <remarks>
    /// 注意点：Windows ではファイナルパス検証とリパースポイント検査を、Linux では O_NOFOLLOW 付き openat を実行します。
    /// </remarks>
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

            string targetPath = JoinWindowsPath(parentFinalPath, fileName);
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

    /// <summary>
    /// [IsWithinRoot] 解決済みのファイナルパスがマウントルート配下に収まっているかを判定します。
    /// </summary>
    /// <param name="finalPath">検証対象の正規化済みファイナルパス。</param>
    /// <returns>マウントルート自身またはその配下である場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：大文字小文字を区別しない比較（Windows パス想定）を行います。
    /// </remarks>
    public bool IsWithinRoot(string finalPath)
    {
        return IsWindowsPathWithinRoot(_canonicalRootPath, finalPath);
    }

    /// <summary>
    /// [NormalizeWindowsCanonicalPath] Windows の拡張パス（<c>\\?\UNC\server\share\</c> 等）を含む正規化済みパスの末尾区切りを整えます。
    /// </summary>
    /// <param name="path">正規化対象の Windows パス。</param>
    /// <returns>末尾区切り（ドライブルート除く）を除去したパス。</returns>
    internal static string NormalizeWindowsCanonicalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string p = path.Trim().Replace('/', '\\');
        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            string rest = p[8..].TrimEnd('\\');
            return @"\\?\UNC\" + CollapseBackslashes(rest);
        }

        if (p.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
        {
            string rest = p[4..];
            if (rest.Length == 3 && char.IsAsciiLetter(rest[0]) && rest[1] == ':' && rest[2] == '\\')
            {
                return @"\\?\" + rest;
            }

            return @"\\?\" + CollapseBackslashes(rest).TrimEnd('\\');
        }

        if (p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return @"\\" + CollapseBackslashes(p[2..]).TrimEnd('\\');
        }

        string collapsed = CollapseBackslashes(p);
        if (collapsed.Length == 3 && char.IsAsciiLetter(collapsed[0]) && collapsed[1] == ':' && collapsed[2] == '\\')
        {
            return collapsed;
        }

        return collapsed.TrimEnd('\\');
    }

    /// <summary>
    /// [JoinWindowsPath] 末尾区切りを重複させずに Windows パスと子エントリ名を結合します。
    /// </summary>
    internal static string JoinWindowsPath(string parentPath, string childName)
    {
        string normalizedParent = NormalizeWindowsCanonicalPath(parentPath);
        if (normalizedParent.EndsWith('\\'))
        {
            return normalizedParent + childName;
        }

        return string.Concat(normalizedParent, "\\", childName);
    }

    /// <summary>
    /// [IsWindowsPathWithinRoot] 通常 UNC パス（<c>\\server\share</c>）と <c>GetFinalPathNameByHandleW</c> の
    /// <c>\\?\UNC\server\share</c> を同一形式へ揃えてセグメント境界で包含判定を行います。
    /// </summary>
    internal static bool IsWindowsPathWithinRoot(string canonicalRoot, string candidatePath)
    {
        string rootKey = ToWindowsComparisonKey(canonicalRoot);
        string candidateKey = ToWindowsComparisonKey(candidatePath);
        if (string.IsNullOrEmpty(rootKey) || string.IsNullOrEmpty(candidateKey))
        {
            return false;
        }

        if (candidateKey.Equals(rootKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string prefix = rootKey.EndsWith('\\') ? rootKey : rootKey + "\\";
        return candidateKey.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string ToWindowsComparisonKey(string path)
    {
        string norm = NormalizeWindowsCanonicalPath(path);
        if (norm.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return norm;
        }

        if (norm.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
        {
            return norm[4..];
        }

        if (norm.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return @"\\?\UNC\" + norm[2..];
        }

        return norm;
    }

    private static string CollapseBackslashes(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length);
        bool prevSlash = false;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                if (!prevSlash)
                {
                    sb.Append(c);
                    prevSlash = true;
                }
            }
            else
            {
                sb.Append(c);
                prevSlash = false;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// [GetWindowsFinalPath] 指定されたハンドルの Windows ファイナルパスを取得します。
    /// </summary>
    /// <param name="handle">対象の <see cref="SafeFileHandle"/>。</param>
    /// <returns>ファイナルパス文字列。非 Windows 環境または取得失敗時は null。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static string? GetWindowsFinalPath(SafeFileHandle handle) =>
        OperatingSystem.IsWindows() ? NativeWin32.GetFinalPathName(handle) : null;

    /// <summary>
    /// [TryGetWindowsFileInfo] Windows ハンドルからサイズ・最終更新日時・ディレクトリ種別を取得します。
    /// </summary>
    /// <param name="handle">対象の <see cref="SafeFileHandle"/>。</param>
    /// <param name="sizeBytes">取得されたファイルサイズ（ディレクトリの場合は 0）。</param>
    /// <param name="modifiedAtUtc">取得された最終更新日時（UTC）。</param>
    /// <param name="isDirectory">ディレクトリである場合は true。</param>
    /// <returns>情報取得に成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：非 Windows 環境では常に false を返します。
    /// </remarks>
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

    /// <summary>
    /// [DeleteEntryInDirectory] 親ディレクトリ直下のファイルまたは空ディレクトリを削除します。
    /// </summary>
    /// <param name="parentDirHandle">検証済み親ディレクトリの <see cref="SafeFileHandle"/>。</param>
    /// <param name="leafName">削除対象のエントリ名。</param>
    /// <param name="directoryOnly">ディレクトリのみ削除する場合は true、ファイルのみの場合は false。</param>
    /// <returns>削除結果を表す <see cref="VfsResult"/>。</returns>
    /// <remarks>
    /// 注意点：リパースポイントの削除は禁止されています。ディスク上のエントリを削除する副作用があります。
    /// </remarks>
    public VfsResult DeleteEntryInDirectory(SafeFileHandle parentDirHandle, string leafName, bool directoryOnly)
    {
        if (OperatingSystem.IsWindows())
        {
            string? parentFinalPath = NativeWin32.GetFinalPathName(parentDirHandle);
            if (parentFinalPath is null || !IsWithinRoot(parentFinalPath))
            {
                return VfsResult.Failure(ErrorCode.AccessDenied, "Parent directory escaped mount boundary.");
            }

            string targetPath = JoinWindowsPath(parentFinalPath, leafName);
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

    /// <summary>
    /// [MoveEntryBetweenDirectories] 親ディレクトリ間でファイルまたはディレクトリを安全に移動・リネームします。
    /// </summary>
    /// <param name="sourceParentHandle">移動元親ディレクトリの <see cref="SafeFileHandle"/>。</param>
    /// <param name="sourceLeafName">移動元エントリ名。</param>
    /// <param name="destParentHandle">移動先親ディレクトリの <see cref="SafeFileHandle"/>。</param>
    /// <param name="destLeafName">移動先エントリ名。</param>
    /// <param name="replaceExisting">移動先に同名ファイルが存在する場合に置換するなら true。</param>
    /// <returns>移動結果を表す <see cref="VfsResult"/>。</returns>
    /// <remarks>
    /// 注意点：移動元がリパースポイントの場合は移動を拒否します。
    /// </remarks>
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

            string srcPath = JoinWindowsPath(srcParentPath, sourceLeafName);
            string dstPath = JoinWindowsPath(dstParentPath, destLeafName);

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

    /// <summary>
    /// [OpenDirectoryWindows] Windows 環境でセグメント配列を順にたどり、リパースポイントを拒否しながらディレクトリハンドルを取得します。
    /// </summary>
    /// <param name="segments">マウントルートからのパスセグメント配列。</param>
    /// <param name="createMissing">存在しないディレクトリを作成する場合は true。</param>
    /// <returns>最終セグメントのディレクトリ <see cref="SafeFileHandle"/> を含む結果。</returns>
    /// <remarks>
    /// 注意点：各セグメントで <see cref="NativeWin32.IsReparsePoint"/> と <see cref="IsWithinRoot"/> を検証します。
    /// </remarks>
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
            string nextPath = JoinWindowsPath(currentPath, segment);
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
            currentPath = NormalizeWindowsCanonicalPath(verifiedPath);
        }

        return VfsResult<SafeFileHandle>.Success(currentHandle);
    }

    /// <summary>
    /// [OpenDirectoryLinux] Linux 環境で openat と O_NOFOLLOW を用いてセグメント単位でディレクトリを開きます。
    /// </summary>
    /// <param name="segments">マウントルートからのパスセグメント配列。</param>
    /// <param name="createMissing">存在しないディレクトリを mkdirat で作成する場合は true。</param>
    /// <returns>最終セグメントのディレクトリ <see cref="SafeFileHandle"/> を含む結果。</returns>
    /// <remarks>
    /// 注意点：シンボリックリンクは O_NOFOLLOW により ELOOP で拒否されます。
    /// </remarks>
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

    /// <summary>
    /// [SplitRelativeSegments] 相対パス文字列をスラッシュ区切りで分割し、空要素を除いたセグメント配列を返します。
    /// </summary>
    /// <param name="relativePath">分割対象の相対パス文字列。</param>
    /// <returns>パスセグメントの配列。</returns>
    /// <remarks>
    /// 注意点：空白のみまたは null の場合は空配列を返します。
    /// </remarks>
    private static string[] SplitRelativeSegments(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return [];
        }

        return relativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// [MapWin32Error] Win32 エラーコードを内部の <see cref="ErrorCode"/> へ変換します。
    /// </summary>
    /// <param name="error">Win32 エラーコード。</param>
    /// <returns>対応する <see cref="ErrorCode"/>。</returns>
    /// <remarks>
    /// 注意点：未マッピングのエラーコードは <see cref="ErrorCode.InternalError"/> にフォールバックします。
    /// </remarks>
    public static ErrorCode MapWin32Error(int error) => error switch
    {
        NativeWin32.ErrorFileNotFound or NativeWin32.ErrorPathNotFound => ErrorCode.PathNotFound,
        NativeWin32.ErrorAccessDenied or NativeWin32.ErrorSharingViolation => ErrorCode.AccessDenied,
        NativeWin32.ErrorFileExists or NativeWin32.ErrorAlreadyExists => ErrorCode.PathConflict,
        _ => ErrorCode.InternalError,
    };

    /// <summary>
    /// [MapLinuxErrno] Linux の errno 値を内部の <see cref="ErrorCode"/> へ変換します。
    /// </summary>
    /// <param name="errno">POSIX errno 値。</param>
    /// <returns>対応する <see cref="ErrorCode"/>。</returns>
    /// <remarks>
    /// 注意点：未マッピングの errno は <see cref="ErrorCode.InternalError"/> にフォールバックします。
    /// </remarks>
    private static ErrorCode MapLinuxErrno(int errno) => errno switch
    {
        NativeLinux.ENOENT => ErrorCode.PathNotFound,
        NativeLinux.EACCES or NativeLinux.EPERM or NativeLinux.ELOOP => ErrorCode.AccessDenied,
        NativeLinux.EEXIST or NativeLinux.ENOTEMPTY => ErrorCode.PathConflict,
        NativeLinux.ENOTDIR or NativeLinux.EISDIR => ErrorCode.PathInvalid,
        _ => ErrorCode.InternalError,
    };

    /// <summary>
    /// [Dispose] マウントルートの <see cref="SafeFileHandle"/> を破棄します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public void Dispose()
    {
        _rootHandle.Dispose();
    }

    /// <summary>
    /// Windows カーネル API（kernel32.dll）の P/Invoke 定義およびヘルパーを提供する内部静的クラスです。
    /// </summary>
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

        /// <summary>
        /// GetFileInformationByHandle API が返却するファイル属性およびサイズ情報のネイティブ構造体です。
        /// </summary>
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

        /// <summary>
        /// [OpenDirectoryNoReparse] リパースポイントを追跡せずに既存ディレクトリを開きます。
        /// </summary>
        /// <param name="path">対象ディレクトリのパス。</param>
        /// <returns>取得された <see cref="SafeFileHandle"/>。</returns>
        /// <remarks>
        /// 注意点：失敗時は無効なハンドルが返されるため、呼び出し側で IsInvalid を確認して破棄してください。
        /// </remarks>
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

        /// <summary>
        /// [OpenEntryNoReparse] リパースポイントを追跡せずに既存ファイルまたはディレクトリを開きます。
        /// </summary>
        /// <param name="path">対象エントリのパス。</param>
        /// <returns>取得された <see cref="SafeFileHandle"/>。</returns>
        /// <remarks>
        /// 注意点：メタデータ確認目的（DesiredAccess = 0）でオープンします。
        /// </remarks>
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

        /// <summary>
        /// [OpenFileNoReparse] リパースポイントを追跡せずにファイルを開きます。
        /// </summary>
        /// <param name="path">対象ファイルのパス。</param>
        /// <param name="mode">オープン時の作成・既存ファイル処理モード。</param>
        /// <param name="access">要求するアクセス権限。</param>
        /// <returns>取得された <see cref="SafeFileHandle"/>。</returns>
        /// <remarks>
        /// 注意点：共有モードとして読み取り・書き込み・削除を許可します。
        /// </remarks>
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

        /// <summary>
        /// [IsReparsePoint] ハンドルがリパースポイント属性を持つかどうかを判定します。
        /// </summary>
        /// <param name="handle">検査対象の <see cref="SafeFileHandle"/>。</param>
        /// <returns>リパースポイントである場合は true、それ以外は false。</returns>
        /// <remarks>
        /// 注意点：情報取得に失敗した場合は false を返します。
        /// </remarks>
        public static bool IsReparsePoint(SafeFileHandle handle)
        {
            return TryGetFileInfo(handle, out ByHandleFileInfo info)
                && (info.FileAttributes & FileAttributeReparsePoint) != 0;
        }

        /// <summary>
        /// [IsDirectory] ハンドルがディレクトリ属性を持つかどうかを判定します。
        /// </summary>
        /// <param name="handle">検査対象の <see cref="SafeFileHandle"/>。</param>
        /// <returns>ディレクトリである場合は true、それ以外は false。</returns>
        /// <remarks>
        /// 注意点：情報取得に失敗した場合は false を返します。
        /// </remarks>
        public static bool IsDirectory(SafeFileHandle handle)
        {
            return TryGetFileInfo(handle, out ByHandleFileInfo info)
                && (info.FileAttributes & FileAttributeDirectory) != 0;
        }

        /// <summary>
        /// [TryGetFileInfo] ハンドルから <see cref="ByHandleFileInfo"/> を取得します。
        /// </summary>
        /// <param name="handle">対象の <see cref="SafeFileHandle"/>。</param>
        /// <param name="info">取得されたファイル情報。</param>
        /// <returns>取得に成功した場合は true。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        public static bool TryGetFileInfo(SafeFileHandle handle, out ByHandleFileInfo info) =>
            GetFileInformationByHandle(handle, out info);

        /// <summary>
        /// [GetFinalPathName] GetFinalPathNameByHandleW を呼び出してハンドルのファイナルパスを取得します。
        /// </summary>
        /// <param name="handle">対象の <see cref="SafeFileHandle"/>。</param>
        /// <returns>解決されたファイナルパス文字列。失敗時は null。</returns>
        /// <remarks>
        /// 注意点：初期バッファ長 1024 文字で不足した場合は必要サイズを再割り当てしてリトライします。
        /// </remarks>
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

        /// <summary>
        /// [CreateFileW] Windows API CreateFileW を呼び出してファイルまたはディレクトリを開きます。
        /// </summary>
        /// <param name="lpFileName">対象パス。</param>
        /// <param name="dwDesiredAccess">要求アクセスフラグ。</param>
        /// <param name="dwShareMode">共有モードフラグ。</param>
        /// <param name="lpSecurityAttributes">セキュリティ属性ポインタ。</param>
        /// <param name="dwCreationDisposition">作成・オープン方法フラグ。</param>
        /// <param name="dwFlagsAndAttributes">ファイル属性およびフラグ。</param>
        /// <param name="hTemplateFile">テンプレートファイルハンドル。</param>
        /// <returns>オープンされた <see cref="SafeFileHandle"/>。</returns>
        /// <remarks>
        /// 注意点：Win32 エラーは <see cref="Marshal.GetLastWin32Error"/> で取得してください。
        /// </remarks>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            nint lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            nint hTemplateFile);

        /// <summary>
        /// [GetFileInformationByHandle] Windows API GetFileInformationByHandle を呼び出してファイル情報を取得します。
        /// </summary>
        /// <param name="hFile">対象の <see cref="SafeFileHandle"/>。</param>
        /// <param name="lpFileInformation">出力先 <see cref="ByHandleFileInfo"/> 構造体。</param>
        /// <returns>成功した場合は true。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandle(
            SafeFileHandle hFile,
            out ByHandleFileInfo lpFileInformation);

        /// <summary>
        /// [GetFinalPathNameByHandleW] Windows API GetFinalPathNameByHandleW を呼び出してファイナルパスを取得します。
        /// </summary>
        /// <param name="hFile">対象の <see cref="SafeFileHandle"/>。</param>
        /// <param name="lpszFilePath">パスを受け取る文字バッファ。</param>
        /// <param name="cchFilePath">バッファ長（文字数）。</param>
        /// <param name="dwFlags">パス形式フラグ。</param>
        /// <returns>書き込まれた文字数、または必要なバッファ長。失敗時は 0。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            SafeFileHandle hFile,
            [Out] char[] lpszFilePath,
            uint cchFilePath,
            uint dwFlags);

        /// <summary>
        /// [CreateDirectoryW] Windows API CreateDirectoryW を呼び出してディレクトリを作成します。
        /// </summary>
        /// <param name="lpPathName">作成するディレクトリのパス。</param>
        /// <param name="lpSecurityAttributes">セキュリティ属性ポインタ。</param>
        /// <returns>成功した場合は true。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateDirectoryW(string lpPathName, nint lpSecurityAttributes);

        /// <summary>
        /// [DeleteFileW] Windows API DeleteFileW を呼び出してファイルを削除します。
        /// </summary>
        /// <param name="lpFileName">削除するファイルのパス。</param>
        /// <returns>成功した場合は true。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeleteFileW(string lpFileName);

        /// <summary>
        /// [RemoveDirectoryW] Windows API RemoveDirectoryW を呼び出して空ディレクトリを削除します。
        /// </summary>
        /// <param name="lpPathName">削除するディレクトリのパス。</param>
        /// <returns>成功した場合は true。</returns>
        /// <remarks>
        /// 注意点：空でないディレクトリでは失敗します。
        /// </remarks>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveDirectoryW(string lpPathName);

        /// <summary>
        /// [MoveFileExW] Windows API MoveFileExW を呼び出してファイルまたはディレクトリを移動・置換します。
        /// </summary>
        /// <param name="lpExistingFileName">移動元パス。</param>
        /// <param name="lpNewFileName">移動先パス。</param>
        /// <param name="dwFlags">移動オプションフラグ。</param>
        /// <returns>成功した場合は true。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);
    }

    /// <summary>
    /// Linux libc のファイルシステム関連システムコール P/Invoke 定義を提供する内部静的クラスです。
    /// </summary>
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

        /// <summary>
        /// [open] POSIX open システムコールを呼び出してパスを開きます。
        /// </summary>
        /// <param name="pathname">対象パス。</param>
        /// <param name="flags">オープンフラグ。</param>
        /// <param name="mode">新規作成時のパーミッションモード。</param>
        /// <returns>ファイル記述子。失敗時は -1。</returns>
        /// <remarks>
        /// 注意点：エラー詳細は <see cref="Marshal.GetLastPInvokeError"/> で取得してください。
        /// </remarks>
        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int open(string pathname, int flags, int mode);

        /// <summary>
        /// [openat] POSIX openat システムコールを呼び出してディレクトリ fd 相対でエントリを開きます。
        /// </summary>
        /// <param name="dirfd">基準ディレクトリのファイル記述子。</param>
        /// <param name="pathname">相対パスまたはファイル名。</param>
        /// <param name="flags">オープンフラグ。</param>
        /// <param name="mode">新規作成時のパーミッションモード。</param>
        /// <returns>ファイル記述子。失敗時は -1。</returns>
        /// <remarks>
        /// 注意点：エラー詳細は <see cref="Marshal.GetLastPInvokeError"/> で取得してください。
        /// </remarks>
        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int openat(int dirfd, string pathname, int flags, int mode);

        /// <summary>
        /// [mkdirat] POSIX mkdirat システムコールを呼び出してディレクトリ fd 相対でディレクトリを作成します。
        /// </summary>
        /// <param name="dirfd">基準ディレクトリのファイル記述子。</param>
        /// <param name="pathname">作成するディレクトリ名。</param>
        /// <param name="mode">パーミッションモード。</param>
        /// <returns>成功時は 0、失敗時は -1。</returns>
        /// <remarks>
        /// 注意点：エラー詳細は <see cref="Marshal.GetLastPInvokeError"/> で取得してください。
        /// </remarks>
        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int mkdirat(int dirfd, string pathname, int mode);

        /// <summary>
        /// [unlinkat] POSIX unlinkat システムコールを呼び出してファイルまたは空ディレクトリを削除します。
        /// </summary>
        /// <param name="dirfd">基準ディレクトリのファイル記述子。</param>
        /// <param name="pathname">削除対象のエントリ名。</param>
        /// <param name="flags">AT_REMOVEDIR などのフラグ。</param>
        /// <returns>成功時は 0、失敗時は -1。</returns>
        /// <remarks>
        /// 注意点：エラー詳細は <see cref="Marshal.GetLastPInvokeError"/> で取得してください。
        /// </remarks>
        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int unlinkat(int dirfd, string pathname, int flags);

        /// <summary>
        /// [renameat] POSIX renameat システムコールを呼び出してディレクトリ fd 間でエントリを移動・リネームします。
        /// </summary>
        /// <param name="olddirfd">移動元親ディレクトリのファイル記述子。</param>
        /// <param name="oldpath">移動元エントリ名。</param>
        /// <param name="newdirfd">移動先親ディレクトリのファイル記述子。</param>
        /// <param name="newpath">移動先エントリ名。</param>
        /// <returns>成功時は 0、失敗時は -1。</returns>
        /// <remarks>
        /// 注意点：エラー詳細は <see cref="Marshal.GetLastPInvokeError"/> で取得してください。
        /// </remarks>
        [DllImport("libc", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern int renameat(int olddirfd, string oldpath, int newdirfd, string newpath);
    }
}

