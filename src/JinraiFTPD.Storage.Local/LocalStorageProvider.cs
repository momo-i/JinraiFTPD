// ============================================================================
// ファイル名 : LocalStorageProvider.cs
// 機能概要   : ローカルファイルシステム上のマウントルートに対する安全な読み書き・一覧・移動・削除を提供するストレージプロバイダ実装
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-27
// ============================================================================

using System.Buffers;
using System.IO.Enumeration;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;
using JinraiFTPD.Core;
using JinraiFTPD.Storage.Abstractions;

namespace JinraiFTPD.Storage.Local;

/// <summary>
/// ローカルディスク上のマウントルート配下を SafeFileHandle ベースで安全に操作する <see cref="ILocalPathStorageProvider"/> 実装クラスです。
/// </summary>
public sealed class LocalStorageProvider : ILocalPathStorageProvider, IDisposable
{
    private readonly SafeHandleNavigator _navigator;
    private readonly string _mountRootPath;

    /// <summary>
    /// [LocalStorageProvider] 指定されたナビゲーターおよびマウントルートパスを使用して <see cref="LocalStorageProvider"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="navigator">マウントルート配下の安全なハンドル解決を行うナビゲーター。</param>
    /// <param name="mountRootPath">マウントルートディレクトリの絶対パス。</param>
    /// <remarks>
    /// 注意点：インスタンスの生成には <see cref="Create(string)"/> を使用してください。
    /// </remarks>
    private LocalStorageProvider(SafeHandleNavigator navigator, string mountRootPath)
    {
        _navigator = navigator;
        _mountRootPath = mountRootPath;
    }

    public string ProviderName => LocalStorageProviderFactory.LocalProviderType;

    /// <inheritdoc />
    public string MountRootPath => _mountRootPath;

    public StorageCapabilities Capabilities { get; } = new(
        SupportsAtomicRename: true,
        SupportsAppend: true,
        SupportsRandomWriteResume: true,
        SupportsPosixPermissions: OperatingSystem.IsLinux(),
        SupportsDirectLocalPath: true,
        SupportsDirectoryCreation: true,
        SupportsRename: true,
        IsReadOnly: false);

    /// <summary>
    /// [Create] 指定されたマウントルートパスを検証・オープンし、<see cref="LocalStorageProvider"/> を生成します。
    /// </summary>
    /// <param name="mountRootPath">ローカルファイルシステム上のマウントルートディレクトリパス。</param>
    /// <returns>生成に成功した場合はプロバイダを含む成功結果、失敗した場合はエラーコードを含む失敗結果。</returns>
    /// <remarks>
    /// 注意点：マウントルートがリパースポイントやシンボリックリンクの場合はアクセス拒否となります。
    /// </remarks>
    public static VfsResult<LocalStorageProvider> Create(string mountRootPath)
    {
        VfsResult<SafeHandleNavigator> navResult = SafeHandleNavigator.Create(mountRootPath);
        if (!navResult.IsSuccess || navResult.Value is null)
        {
            return VfsResult<LocalStorageProvider>.Failure(navResult.ErrorCode, navResult.DebugMessage);
        }

        return VfsResult<LocalStorageProvider>.Success(new LocalStorageProvider(navResult.Value, Path.GetFullPath(mountRootPath)));
    }

    /// <inheritdoc />
    public Task<StorageConnectionTestResult> TestConnectionAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Directory.Exists(_mountRootPath)
            ? StorageConnectionTestResult.Ok($"接続テストに成功しました。ローカルパス({_mountRootPath})に到達可能です。")
            : StorageConnectionTestResult.Fail($"接続テストに失敗しました。ローカルパス({_mountRootPath})が見つからないか到達できません。"));
    }

    /// <summary>
    /// [GetEntryAsync] 指定された相対パスに対応するファイルまたはディレクトリのメタデータを非同期で取得します。
    /// </summary>
    /// <param name="relativePath">マウントルートからの相対パス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>エントリ情報を含む <see cref="VfsResult{StorageEntryInfo}"/>。</returns>
    /// <remarks>
    /// 注意点：キャンセル要求時は <see cref="OperationCanceledException"/> をスローします。リパースポイントやマウント境界外へのアクセスは拒否されます。
    /// </remarks>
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

    /// <summary>
    /// [ListDirectoryAsync] 指定されたディレクトリ直下のエントリ一覧を非同期ストリームとして列挙します。
    /// </summary>
    /// <param name="relativePath">列挙対象ディレクトリのマウントルートからの相対パス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ディレクトリ内の <see cref="StorageEntryInfo"/> を順次返す非同期ストリーム。</returns>
    /// <remarks>
    /// 注意点：再帰列挙は行わず、アクセス不可エントリおよびリパースポイントはスキップされます。対象ディレクトリが開けない場合は空のストリームとなります。
    /// </remarks>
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

    /// <summary>
    /// [CreateDirectoryAsync] 指定された相対パスにディレクトリを作成します（必要な親ディレクトリも再帰的に作成します）。
    /// </summary>
    /// <param name="relativePath">作成するディレクトリのマウントルートからの相対パス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成されたディレクトリ情報、または競合・アクセス拒否などの失敗結果。</returns>
    /// <remarks>
    /// 注意点：既に同名のディレクトリが存在する場合は <see cref="ErrorCode.PathConflict"/> を返します。副作用としてディスク上にディレクトリを作成します。
    /// </remarks>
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

    /// <summary>
    /// [DeleteEntryAsync] 指定された相対パスのファイルまたは空ディレクトリを削除します。
    /// </summary>
    /// <param name="relativePath">削除対象エントリのマウントルートからの相対パス。</param>
    /// <param name="directoryOnly">ディレクトリのみを削除対象とする場合は true、ファイルのみの場合は false。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除結果を表す <see cref="VfsResult"/>。</returns>
    /// <remarks>
    /// 注意点：リパースポイントの削除は禁止されています。directoryOnly の指定と実体の種別が一致しない場合は失敗します。
    /// </remarks>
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

    /// <summary>
    /// [MoveEntryAsync] ファイルまたはディレクトリを別の相対パスへ移動またはリネームします。
    /// </summary>
    /// <param name="sourceRelativePath">移動元エントリの相対パス。</param>
    /// <param name="destinationRelativePath">移動先エントリの相対パス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>移動後のエントリ情報を含む <see cref="VfsResult{StorageEntryInfo}"/>。</returns>
    /// <remarks>
    /// 注意点：既存エントリの上書きは行いません（replaceExisting: false）。リパースポイントの移動は禁止されています。
    /// </remarks>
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

    /// <summary>
    /// [OpenReadAsync] 指定されたファイルの読み取りハンドルを非同期でオープンします。
    /// </summary>
    /// <param name="relativePath">読み取り対象ファイルのマウントルートからの相対パス。</param>
    /// <param name="offset">読み取り開始予定のオフセット（バイト）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>読み取りハンドルを含む <see cref="VfsResult{IStorageReadHandle}"/>。</returns>
    /// <remarks>
    /// 注意点：offset が負数またはファイルサイズを超過する場合は <see cref="ErrorCode.PathInvalid"/> を返します。呼び出し側は返却されたハンドルを破棄する責務があります。
    /// </remarks>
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

    /// <summary>
    /// [OpenWriteAsync] 一時ファイルを利用した安全な書き込みハンドルを非同期でオープンします。
    /// </summary>
    /// <param name="relativePath">最終コミット先ファイルのマウントルートからの相対パス。</param>
    /// <param name="transferId">一時ファイル名生成に使用する転送識別子。</param>
    /// <param name="mode">書き込みモード（新規作成・上書き・追記・再開）。</param>
    /// <param name="resumeOffset">レジューム開始オフセット（バイト）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>書き込みハンドルを含む <see cref="VfsResult{IStorageWriteHandle}"/>。</returns>
    /// <remarks>
    /// 注意点：親ディレクトリが存在しない場合は自動作成されます。追記・レジューム時は既存ファイルから一時ファイルへプレフィックスをコピーする副作用があります。
    /// </remarks>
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

            if (mode is WriteMode.Append or WriteMode.Resume or WriteMode.PartialWrite)
            {
                long copyLimit = mode switch
                {
                    WriteMode.Append => existingLen,
                    WriteMode.Resume => resumeOffset,
                    _ => existingLen,
                };
                await CopyHandlePrefixAsync(existingHandle, tempCreateResult.Value, copyLimit, ct);
                initialOffset = mode == WriteMode.PartialWrite ? 0 : copyLimit;
            }

            return VfsResult<IStorageWriteHandle>.Success(
                new LocalStorageWriteHandle(
                    tempCreateResult.Value,
                    tempRel,
                    normalizedTarget,
                    mode,
                    initialOffset,
                    _navigator.ResolvePhysicalPath(tempRel)));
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
            new LocalStorageWriteHandle(
                newTempResult.Value,
                tempRel,
                normalizedTarget,
                mode,
                0,
                _navigator.ResolvePhysicalPath(tempRel)));
    }

    /// <summary>
    /// [CommitWriteAsync] 一時ファイルへの書き込みを確定し、対象パスへアトミックに置換・移動します。
    /// </summary>
    /// <param name="writeHandle">オープン済みの書き込みハンドル。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>確定後ファイルのエントリ情報を含む <see cref="VfsResult{StorageEntryInfo}"/>。</returns>
    /// <remarks>
    /// 注意点：<see cref="LocalStorageWriteHandle"/> 以外のハンドルが渡された場合は失敗します。内部ハンドルを閉じた上で移動を行います。
    /// </remarks>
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

    /// <summary>
    /// [AbortWriteAsync] 進行中の書き込みを中止し、一時ファイルをクローズおよび削除します。
    /// </summary>
    /// <param name="writeHandle">中止対象の書き込みハンドル。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>中止処理の結果を表す <see cref="VfsResult"/>。</returns>
    /// <remarks>
    /// 注意点：一時ファイルが既に存在しない場合でも成功として扱われます。
    /// </remarks>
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

    /// <summary>
    /// [CalculateTempFilesSizeAsync] マウントルート配下に残存している全一時ファイルの合計サイズを算出します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>合計バイト数を含む <see cref="VfsResult{Int64}"/>。</returns>
    /// <remarks>
    /// 注意点：全ディレクトリを幅優先で走査するため、ファイル数が多い環境では I/O 負荷が発生します。
    /// </remarks>
    public async Task<VfsResult<long>> CalculateTempFilesSizeAsync(CancellationToken ct = default)
    {
        long total = 0;
        await foreach (StorageEntryInfo entry in EnumerateTempFilesAsync(ct))
        {
            total += entry.SizeBytes;
        }

        return VfsResult<long>.Success(total);
    }

    /// <summary>
    /// [EnumerateTempFilesAsync] マウントルート配下のすべての一時ファイルを非同期ストリームとして列挙します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>一時ファイルの <see cref="StorageEntryInfo"/> を順次返す非同期ストリーム。</returns>
    /// <remarks>
    /// 注意点：ディレクトリ構造を幅優先探索し、<see cref="TempFileNaming.IsTempFileName(string)"/> に一致するファイルのみを返します。
    /// </remarks>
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

    /// <summary>
    /// [CopyHandlePrefixAsync] コピー元ハンドルの先頭から指定バイト数をコピー先ハンドルへ非同期で複製します。
    /// </summary>
    /// <param name="source">コピー元ファイルの <see cref="SafeFileHandle"/>。</param>
    /// <param name="destination">コピー先ファイルの <see cref="SafeFileHandle"/>。</param>
    /// <param name="bytesToCopy">コピーする最大バイト数。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期コピー処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：<see cref="ArrayPool{T}.Shared"/> から 128KiB バッファを借り出して使用し、finally で必ず返却します。
    /// </remarks>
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

    /// <summary>
    /// [ResolveEnumerationPath] OS に応じてディレクトリ列挙に利用可能なパス文字列をハンドルから解決します。
    /// </summary>
    /// <param name="dirHandle">列挙対象ディレクトリの <see cref="SafeFileHandle"/>。</param>
    /// <returns>列挙用パス文字列。未対応 OS または解決失敗時は null。</returns>
    /// <remarks>
    /// 注意点：Windows ではファイナルパスを、Linux では /proc/self/fd パスを返します。
    /// </remarks>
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

    /// <summary>
    /// [GetModifiedUtc] ハンドルが指すエントリの最終更新日時（UTC）を取得します。
    /// </summary>
    /// <param name="handle">対象の <see cref="SafeFileHandle"/>。</param>
    /// <returns>最終更新日時（UTC）。取得できない場合は現在 UTC 時刻。</returns>
    /// <remarks>
    /// 注意点：現在は Windows のみハンドルから直接取得し、非 Windows 環境では <see cref="DateTimeOffset.UtcNow"/> にフォールバックします。
    /// </remarks>
    private static DateTimeOffset GetModifiedUtc(SafeFileHandle handle)
    {
        if (SafeHandleNavigator.TryGetWindowsFileInfo(handle, out _, out DateTimeOffset modified, out _))
        {
            return modified;
        }

        return DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// [NormalizeRelative] 相対パスの区切り文字をスラッシュに統一し、前後のスラッシュを除去します。
    /// </summary>
    /// <param name="relativePath">正規化対象の相対パス文字列。</param>
    /// <returns>正規化された相対パス文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static string NormalizeRelative(string relativePath) =>
        relativePath.Replace('\\', '/').Trim('/');

    /// <summary>
    /// [Dispose] 内部の <see cref="SafeHandleNavigator"/> とマウントルートハンドルを破棄します。
    /// </summary>
    /// <remarks>
    /// 注意点：破棄後はこのプロバイダに対するすべての操作が失敗します。
    /// </remarks>
    public void Dispose()
    {
        _navigator.Dispose();
    }
}
