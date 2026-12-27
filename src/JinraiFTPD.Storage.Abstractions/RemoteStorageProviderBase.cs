// ============================================================================
// ファイル名 : RemoteStorageProviderBase.cs
// 機能概要   : リモートストレージプロバイダ向けにローカルステージング一時ファイル管理（アップロード検証・ダウンロード・GC）を共通提供する基底クラス
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-27
// ============================================================================

using System.Runtime.CompilerServices;
using JinraiFTPD.Core;

namespace JinraiFTPD.Storage.Abstractions;

/// <summary>
/// [RemoteStorageProviderBase] S3 互換ストレージやメモリバックエンド等の非ローカルプロバイダ向けに、
/// ローカル一時ファイルを介した <see cref="OpenWriteAsync"/> / <see cref="CommitWriteAsync"/> / <see cref="AbortWriteAsync"/> / <see cref="OpenReadAsync"/>
/// および一時ファイル GC 連携を共通実装する抽象基底クラスです。
/// </summary>
public abstract class RemoteStorageProviderBase : IStorageProvider
{
    private readonly string _stagingDirectory;

    /// <summary>
    /// [RemoteStorageProviderBase] 指定された一時ステージングディレクトリを用いてインスタンスを初期化します。
    /// </summary>
    /// <param name="stagingDirectory">一時ステージングファイルの配置先ディレクトリ。空または空白の場合はシステム一時ディレクトリ配下に固有ディレクトリを生成します。</param>
    protected RemoteStorageProviderBase(string? stagingDirectory = null)
    {
        _stagingDirectory = string.IsNullOrWhiteSpace(stagingDirectory)
            ? Path.Combine(Path.GetTempPath(), "jinraiftpd-staging", Guid.NewGuid().ToString("N"))
            : Path.GetFullPath(stagingDirectory);
    }

    /// <summary>リモートプロバイダが使用するローカルステージングディレクトリの絶対パスを取得します。</summary>
    public string StagingDirectory => _stagingDirectory;

    /// <inheritdoc />
    public abstract string ProviderName { get; }

    /// <inheritdoc />
    public abstract StorageCapabilities Capabilities { get; }

    /// <inheritdoc />
    public abstract Task<VfsResult<StorageEntryInfo>> GetEntryAsync(string relativePath, CancellationToken ct = default);

    /// <inheritdoc />
    public abstract IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(string relativePath, CancellationToken ct = default);

    /// <inheritdoc />
    public abstract Task<VfsResult<StorageEntryInfo>> CreateDirectoryAsync(string relativePath, CancellationToken ct = default);

    /// <inheritdoc />
    public abstract Task<VfsResult<StorageEntryInfo>> MoveEntryAsync(
        string sourceRelativePath,
        string destinationRelativePath,
        CancellationToken ct = default);

    /// <inheritdoc />
    public abstract Task<VfsResult> DownloadToFileAsync(
        string relativePath,
        string destinationLocalPath,
        CancellationToken ct = default);

    /// <inheritdoc />
    public abstract Task<VfsResult<StorageEntryInfo>> UploadFromFileAsync(
        string relativePath,
        string sourceLocalPath,
        CancellationToken ct = default);

    /// <inheritdoc />
    public abstract Task<StorageConnectionTestResult> TestConnectionAsync(CancellationToken ct = default);

    /// <summary>
    /// [DeleteRemoteEntryAsync] リモートバックエンド上のファイルまたはディレクトリを削除します。
    /// </summary>
    /// <param name="relativePath">マウントルートからの正規化済み相対パス。</param>
    /// <param name="directoryOnly">ディレクトリ削除のみを許可する場合は <see langword="true"/>。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>削除結果。</returns>
    protected abstract Task<VfsResult> DeleteRemoteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct);

    /// <inheritdoc />
    public virtual Task<VfsResult> DeleteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        // 一時ファイル GC からステージングディレクトリ直下の一時ファイル削除が要求された場合はローカル一時ファイルを削除する
        string normalized = NormalizeRelativePath(relativePath);
        if (!directoryOnly && !normalized.Contains('/') && TempFileNaming.IsTempFileName(normalized))
        {
            string localTemp = Path.Combine(_stagingDirectory, normalized);
            if (File.Exists(localTemp))
            {
                TryDeleteLocalFile(localTemp);
                return Task.FromResult(VfsResult.Success());
            }
        }

        if (Capabilities.IsReadOnly)
        {
            return Task.FromResult(VfsResult.Failure(ErrorCode.AccessDenied, "Storage provider is read-only."));
        }

        return DeleteRemoteEntryAsync(normalized, directoryOnly, ct);
    }

    /// <inheritdoc />
    public virtual async Task<VfsResult<IStorageReadHandle>> OpenReadAsync(string relativePath, long offset, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (offset < 0)
        {
            return VfsResult<IStorageReadHandle>.Failure(ErrorCode.PathInvalid, "Negative offset.");
        }

        if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normalized))
        {
            return VfsResult<IStorageReadHandle>.Failure(ErrorCode.PathInvalid, "Invalid relative path.");
        }

        Directory.CreateDirectory(_stagingDirectory);
        string tempName = TempFileNaming.CreateTempFileName($"dl-{Guid.NewGuid():N}");
        string stagingPath = Path.Combine(_stagingDirectory, tempName);

        bool handedOver = false;
        try
        {
            VfsResult downloadResult = await DownloadToFileAsync(normalized, stagingPath, ct);
            if (!downloadResult.IsSuccess)
            {
                return VfsResult<IStorageReadHandle>.Failure(downloadResult.ErrorCode, downloadResult.DebugMessage);
            }

            if (!File.Exists(stagingPath))
            {
                return VfsResult<IStorageReadHandle>.Failure(ErrorCode.InternalError, "Staging download file was not produced.");
            }

            var fs = new FileStream(stagingPath, FileMode.Open, FileAccess.Read, FileShare.Read, 131_072, useAsync: true);
            long totalLength = fs.Length;
            if (offset > totalLength)
            {
                await fs.DisposeAsync();
                return VfsResult<IStorageReadHandle>.Failure(ErrorCode.PathInvalid, "Offset exceeds file size.");
            }

            handedOver = true;
            return VfsResult<IStorageReadHandle>.Success(new StagingReadHandle(fs, stagingPath, normalized, totalLength));
        }
        finally
        {
            if (!handedOver)
            {
                TryDeleteLocalFile(stagingPath);
            }
        }
    }

    /// <inheritdoc />
    public virtual async Task<VfsResult<IStorageWriteHandle>> OpenWriteAsync(
        string relativePath,
        string transferId,
        WriteMode mode,
        long resumeOffset,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (Capabilities.IsReadOnly)
        {
            return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.AccessDenied, "Storage provider is read-only.");
        }

        if (resumeOffset < 0)
        {
            return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathInvalid, "Negative resume offset.");
        }

        if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normalizedTarget))
        {
            return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathInvalid, "Invalid relative path.");
        }

        VfsResult<StorageEntryInfo> existingRes = await GetEntryAsync(normalizedTarget, ct);
        long initialOffset = 0;

        Directory.CreateDirectory(_stagingDirectory);
        string safeTransferToken = SanitizeTransferToken(transferId);
        string tempRel = TempFileNaming.CreateTempFileName(safeTransferToken);
        string stagingPath = Path.Combine(_stagingDirectory, tempRel);

        bool initialized = false;
        try
        {
            if (existingRes.IsSuccess && existingRes.Value is not null)
            {
                if (existingRes.Value.IsDirectory)
                {
                    return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathConflict, "Target path is a directory.");
                }

                if (mode == WriteMode.CreateNew)
                {
                    return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathConflict, "Target file already exists.");
                }

                if (mode == WriteMode.Resume && resumeOffset > existingRes.Value.SizeBytes)
                {
                    return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathInvalid, "Resume offset exceeds existing file size.");
                }

                if (mode is WriteMode.Append or WriteMode.Resume or WriteMode.PartialWrite)
                {
                    VfsResult dlRes = await DownloadToFileAsync(normalizedTarget, stagingPath, ct);
                    if (!dlRes.IsSuccess)
                    {
                        return VfsResult<IStorageWriteHandle>.Failure(dlRes.ErrorCode, dlRes.DebugMessage);
                    }

                    var stagingStream = new FileStream(stagingPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, 131_072, useAsync: true);
                    if (mode == WriteMode.PartialWrite)
                    {
                        initialized = true;
                        return VfsResult<IStorageWriteHandle>.Success(
                            new StagingWriteHandle(stagingStream, tempRel, normalizedTarget, mode, initialOffset: 0, stagingPath));
                    }

                    long targetPrefixLen = mode == WriteMode.Append ? existingRes.Value.SizeBytes : resumeOffset;
                    if (stagingStream.Length > targetPrefixLen)
                    {
                        stagingStream.SetLength(targetPrefixLen);
                    }

                    initialOffset = Math.Min(stagingStream.Length, targetPrefixLen);
                    initialized = true;
                    return VfsResult<IStorageWriteHandle>.Success(
                        new StagingWriteHandle(stagingStream, tempRel, normalizedTarget, mode, initialOffset, stagingPath));
                }
            }
            else if (existingRes.ErrorCode != ErrorCode.PathNotFound)
            {
                return VfsResult<IStorageWriteHandle>.Failure(existingRes.ErrorCode, existingRes.DebugMessage);
            }
            else if (mode == WriteMode.Resume && resumeOffset > 0)
            {
                return VfsResult<IStorageWriteHandle>.Failure(ErrorCode.PathNotFound, "Cannot resume non-existent file with non-zero offset.");
            }

            var newStream = new FileStream(stagingPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 131_072, useAsync: true);
            initialized = true;
            return VfsResult<IStorageWriteHandle>.Success(
                new StagingWriteHandle(newStream, tempRel, normalizedTarget, mode, initialOffset: 0, stagingPath));
        }
        finally
        {
            if (!initialized)
            {
                TryDeleteLocalFile(stagingPath);
            }
        }
    }

    /// <inheritdoc />
    public virtual async Task<VfsResult<StorageEntryInfo>> CommitWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (writeHandle is not StagingWriteHandle stagingHandle)
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.InternalError, "Invalid staging write handle type.");
        }

        if (Capabilities.IsReadOnly)
        {
            TryDeleteLocalFile(stagingHandle.StagingPhysicalPath);
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.AccessDenied, "Storage provider is read-only.");
        }

        stagingHandle.PrepareForReadOnlyVerification();

        try
        {
            if (string.IsNullOrWhiteSpace(stagingHandle.StagingPhysicalPath) || !File.Exists(stagingHandle.StagingPhysicalPath))
            {
                return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound, "Staging temp file not found.");
            }

            return await UploadFromFileAsync(stagingHandle.TargetRelativePath, stagingHandle.StagingPhysicalPath, ct);
        }
        finally
        {
            TryDeleteLocalFile(stagingHandle.StagingPhysicalPath);
        }
    }

    /// <inheritdoc />
    public virtual Task<VfsResult> AbortWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (writeHandle is StagingWriteHandle stagingHandle)
        {
            stagingHandle.PrepareForReadOnlyVerification();
            TryDeleteLocalFile(stagingHandle.StagingPhysicalPath);
        }
        else if (!string.IsNullOrWhiteSpace(writeHandle.StagingPhysicalPath))
        {
            writeHandle.PrepareForReadOnlyVerification();
            TryDeleteLocalFile(writeHandle.StagingPhysicalPath);
        }

        return Task.FromResult(VfsResult.Success());
    }

    /// <inheritdoc />
    public virtual Task<VfsResult<long>> CalculateTempFilesSizeAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        long totalBytes = 0;
        if (Directory.Exists(_stagingDirectory))
        {
            foreach (string file in Directory.EnumerateFiles(_stagingDirectory))
            {
                string name = Path.GetFileName(file);
                if (!TempFileNaming.IsTempFileName(name))
                {
                    continue;
                }

                try
                {
                    totalBytes += new FileInfo(file).Length;
                }
                catch
                {
                    // Ignore concurrent delete race during temp file size calculation
                }
            }
        }

        return Task.FromResult(VfsResult<long>.Success(totalBytes));
    }

    /// <inheritdoc />
    public virtual async IAsyncEnumerable<StorageEntryInfo> EnumerateTempFilesAsync(
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        if (!Directory.Exists(_stagingDirectory))
        {
            yield break;
        }

        foreach (string file in Directory.EnumerateFiles(_stagingDirectory))
        {
            ct.ThrowIfCancellationRequested();
            string name = Path.GetFileName(file);
            if (!TempFileNaming.IsTempFileName(name))
            {
                continue;
            }

            FileInfo fi;
            try
            {
                fi = new FileInfo(file);
                if (!fi.Exists)
                {
                    continue;
                }
            }
            catch
            {
                continue;
            }

            yield return new StorageEntryInfo(
                Name: name,
                RelativePath: name,
                IsDirectory: false,
                SizeBytes: fi.Length,
                ModifiedAtUtc: fi.LastWriteTimeUtc);
        }
    }

    /// <summary>
    /// [NormalizeRelativePath] 相対パス文字列をスラッシュ区切りの正規化表現へ変換します。
    /// </summary>
    /// <param name="relativePath">入力相対パス。</param>
    /// <returns>先頭・末尾スラッシュを除いた正規化済み相対パス。</returns>
    protected static string NormalizeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return string.Empty;
        }

        return relativePath.Replace('\\', '/').Trim().Trim('/');
    }

    /// <summary>
    /// [TryNormalizeValidRelativePath] パストラバーサルを含まない安全な相対パスへ正規化できるかを検証します。
    /// </summary>
    /// <param name="relativePath">入力相対パス。</param>
    /// <param name="allowRoot">ルートパス（空文字または <c>/</c>）を許可する場合は <see langword="true"/>。</param>
    /// <param name="normalized">正規化後の相対パス。</param>
    /// <returns>妥当な相対パスである場合は <see langword="true"/>。</returns>
    protected static bool TryNormalizeValidRelativePath(string? relativePath, bool allowRoot, out string normalized)
    {
        string raw = (relativePath ?? string.Empty).Replace('\\', '/').Trim();
        if (raw.IndexOf('\0') >= 0)
        {
            normalized = string.Empty;
            return false;
        }

        string trimmed = raw.Trim('/');
        if (string.IsNullOrEmpty(trimmed))
        {
            normalized = string.Empty;
            return allowRoot;
        }

        string[] segments = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string seg in segments)
        {
            if (seg is "." or ".." || seg.IndexOfAny(['\r', '\n']) >= 0)
            {
                normalized = string.Empty;
                return false;
            }
        }

        normalized = string.Join('/', segments);
        return true;
    }

    private static string SanitizeTransferToken(string transferId)
    {
        if (string.IsNullOrWhiteSpace(transferId))
        {
            return Guid.NewGuid().ToString("N");
        }

        char[] chars = transferId.Trim().ToCharArray();
        char[] invalid = Path.GetInvalidFileNameChars();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (c is '/' or '\\' or ':' || Array.IndexOf(invalid, c) >= 0)
            {
                chars[i] = '_';
            }
        }

        string token = new string(chars);
        return $"{token}.{Guid.NewGuid():N}";
    }

    private static void TryDeleteLocalFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of local staging file
        }
    }

    private sealed class StagingReadHandle : IStorageReadHandle
    {
        private readonly FileStream _stream;
        private readonly string _stagingPath;
        private int _disposed;

        public StagingReadHandle(FileStream stream, string stagingPath, string relativePath, long totalSizeBytes)
        {
            _stream = stream;
            _stagingPath = stagingPath;
            RelativePath = relativePath;
            TotalSizeBytes = totalSizeBytes;
        }

        public string RelativePath { get; }

        public long TotalSizeBytes { get; }

        public async ValueTask<VfsResult<int>> ReadAsync(Memory<byte> buffer, long offset, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _disposed) != 0)
            {
                return VfsResult<int>.Failure(ErrorCode.HandleExpired, "Staging read handle already disposed.");
            }

            if (offset < 0)
            {
                return VfsResult<int>.Failure(ErrorCode.PathInvalid, "Negative read offset.");
            }

            try
            {
                int read = await RandomAccess.ReadAsync(_stream.SafeFileHandle, buffer, offset, ct);
                return VfsResult<int>.Success(read);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return VfsResult<int>.Failure(ErrorCode.StorageUnavailable, $"Failed to read staging file: {ex.Message}");
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            await _stream.DisposeAsync();
            TryDeleteLocalFile(_stagingPath);
        }
    }

    private sealed class StagingWriteHandle : IStorageWriteHandle
    {
        private FileStream? _stream;
        private readonly object _streamLock = new();
        private long _currentSizeBytes;
        private int _disposed;

        public StagingWriteHandle(
            FileStream stream,
            string tempRelativePath,
            string targetRelativePath,
            WriteMode mode,
            long initialOffset,
            string stagingPhysicalPath)
        {
            _stream = stream;
            TempRelativePath = tempRelativePath;
            TargetRelativePath = targetRelativePath;
            Mode = mode;
            InitialOffset = initialOffset;
            StagingPhysicalPath = stagingPhysicalPath;
            long streamLen = 0;
            try
            {
                streamLen = stream.Length;
            }
            catch
            {
                streamLen = 0;
            }

            _currentSizeBytes = Math.Max(initialOffset, streamLen);
        }

        public string TempRelativePath { get; }

        public string TargetRelativePath { get; }

        public WriteMode Mode { get; }

        public long InitialOffset { get; }

        public string? StagingPhysicalPath { get; }

        public long? CurrentSizeBytes => Interlocked.Read(ref _currentSizeBytes);

        public void PrepareForReadOnlyVerification()
        {
            FileStream? streamToClose;
            lock (_streamLock)
            {
                streamToClose = _stream;
                _stream = null;
            }

            if (streamToClose is not null)
            {
                try
                {
                    streamToClose.Flush();
                    Interlocked.Exchange(ref _currentSizeBytes, streamToClose.Length);
                }
                catch
                {
                    // Ignore flush errors on close
                }
                finally
                {
                    streamToClose.Dispose();
                }
            }
        }

        public async ValueTask<VfsResult<int>> WriteAsync(ReadOnlyMemory<byte> buffer, long offset, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _disposed) != 0)
            {
                return VfsResult<int>.Failure(ErrorCode.HandleExpired, "Staging write handle already disposed.");
            }

            if (offset < 0)
            {
                return VfsResult<int>.Failure(ErrorCode.PathInvalid, "Negative write offset.");
            }

            FileStream? active;
            lock (_streamLock)
            {
                active = _stream;
            }

            if (active is null)
            {
                return VfsResult<int>.Failure(ErrorCode.HandleExpired, "Staging write stream is already finalized.");
            }

            try
            {
                await RandomAccess.WriteAsync(active.SafeFileHandle, buffer, offset, ct);
                long endOffset = offset + buffer.Length;
                long current;
                do
                {
                    current = Interlocked.Read(ref _currentSizeBytes);
                    if (endOffset <= current)
                    {
                        break;
                    }
                }
                while (Interlocked.CompareExchange(ref _currentSizeBytes, endOffset, current) != current);

                return VfsResult<int>.Success(buffer.Length);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return VfsResult<int>.Failure(ErrorCode.StorageUnavailable, $"Failed to write staging file: {ex.Message}");
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            FileStream? streamToClose;
            lock (_streamLock)
            {
                streamToClose = _stream;
                _stream = null;
            }

            if (streamToClose is not null)
            {
                await streamToClose.DisposeAsync();
            }
        }
    }
}

