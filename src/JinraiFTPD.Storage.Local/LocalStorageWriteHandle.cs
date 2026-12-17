// ============================================================================
// ファイル名 : LocalStorageWriteHandle.cs
// 機能概要   : ローカルファイルシステム上の一時ファイルへランダムアクセス書き込みを行うストレージハンドル実装
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using Microsoft.Win32.SafeHandles;
using JinraiFTPD.Core;
using JinraiFTPD.Storage.Abstractions;

namespace JinraiFTPD.Storage.Local;

/// <summary>
/// [LocalStorageWriteHandle] <see cref="SafeFileHandle"/> を用いて一時ファイルへの書き込みを管理する <see cref="IStorageWriteHandle"/> 実装クラスです。
/// </summary>
/// <param name="handle">一時ファイルのオープン済み <see cref="SafeFileHandle"/>。</param>
/// <param name="tempRelativePath">一時ファイルのマウントルートからの相対パス。</param>
/// <param name="targetRelativePath">コミット先ファイルのマウントルートからの相対パス。</param>
/// <param name="mode">書き込みモード。</param>
/// <param name="initialOffset">追記またはレジューム時の初期書き込みオフセット（バイト）。</param>
/// <param name="stagingPhysicalPath">一時ファイルのローカル物理パス（検証フック用、任意）。</param>
/// <remarks>
/// 注意点：ハンドルの所有権を保持します。コミットまたは中止前に <see cref="CloseUnderlyingHandle"/> または <see cref="DisposeAsync"/> で閉じられます。
/// </remarks>
internal sealed class LocalStorageWriteHandle(
    SafeFileHandle handle,
    string tempRelativePath,
    string targetRelativePath,
    WriteMode mode,
    long initialOffset,
    string? stagingPhysicalPath = null) : IStorageWriteHandle
{
    private bool _disposed;
    private long _cachedSizeBytes = initialOffset;

    public string TempRelativePath { get; } = tempRelativePath;

    public string TargetRelativePath { get; } = targetRelativePath;

    public WriteMode Mode { get; } = mode;

    public long InitialOffset { get; } = initialOffset;

    public string? StagingPhysicalPath { get; } = stagingPhysicalPath;

    public long? CurrentSizeBytes => _disposed ? _cachedSizeBytes : SafeGetLength();

    /// <summary>
    /// [WriteAsync] 指定されたファイルオフセットへバッファの内容を非同期で書き込みます。
    /// </summary>
    /// <param name="buffer">書き込むデータを保持する読み取り専用メモリバッファ。</param>
    /// <param name="offset">ファイル先頭からの書き込み開始オフセット（バイト）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>書き込んだバイト数を含む <see cref="VfsResult{Int32}"/>。</returns>
    /// <remarks>
    /// 注意点：キャンセル時は <see cref="ErrorCode.TransferCancelled"/>、その他の例外発生時は <see cref="ErrorCode.StorageUnavailable"/> を返します。
    /// </remarks>
    public async ValueTask<VfsResult<int>> WriteAsync(ReadOnlyMemory<byte> buffer, long offset, CancellationToken ct = default)
    {
        try
        {
            await RandomAccess.WriteAsync(handle, buffer, offset, ct);
            _cachedSizeBytes = Math.Max(_cachedSizeBytes, offset + buffer.Length);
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

    /// <summary>
    /// [PrepareForReadOnlyVerification] コミット直前検証フックが安全に読み取れるよう、内部ハンドルを閉じてサイズを確定させます。
    /// </summary>
    public void PrepareForReadOnlyVerification() => CloseUnderlyingHandle();

    /// <summary>
    /// [CloseUnderlyingHandle] 内部の <see cref="SafeFileHandle"/> を安全にクローズします（冪等）。
    /// </summary>
    /// <remarks>
    /// 注意点：複数回呼び出されても 2 回目以降は何も行いません。スレッドセーフではないため呼び出し元で直列化してください。
    /// </remarks>
    public void CloseUnderlyingHandle()
    {
        if (!_disposed)
        {
            _cachedSizeBytes = SafeGetLength() ?? _cachedSizeBytes;
            _disposed = true;
            handle.Dispose();
        }
    }

    private long? SafeGetLength()
    {
        if (_disposed || handle.IsInvalid || handle.IsClosed)
        {
            return _cachedSizeBytes;
        }

        try
        {
            long len = RandomAccess.GetLength(handle);
            _cachedSizeBytes = len;
            return len;
        }
        catch
        {
            return _cachedSizeBytes;
        }
    }

    /// <summary>
    /// [DisposeAsync] 内部の <see cref="SafeFileHandle"/> を閉じてリソースを解放します。
    /// </summary>
    /// <returns>完了済みの <see cref="ValueTask"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        CloseUnderlyingHandle();
        return ValueTask.CompletedTask;
    }
}

