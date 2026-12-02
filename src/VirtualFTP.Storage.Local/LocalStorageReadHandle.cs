// ============================================================================
// ファイル名 : LocalStorageReadHandle.cs
// 機能概要   : ローカルファイルシステム上の SafeFileHandle をラップする読み取り専用ストレージハンドル実装
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using Microsoft.Win32.SafeHandles;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Storage.Local;

/// <summary>
/// [LocalStorageReadHandle] <see cref="SafeFileHandle"/> を用いてランダムアクセス読み取りを行う <see cref="IStorageReadHandle"/> 実装クラスです。
/// </summary>
/// <param name="handle">読み取り対象ファイルのオープン済み <see cref="SafeFileHandle"/>。</param>
/// <param name="relativePath">マウントルートからの正規化済み相対パス。</param>
/// <param name="totalSizeBytes">ファイル全体のバイトサイズ。</param>
/// <remarks>
/// 注意点：ハンドルの所有権を保持し、<see cref="DisposeAsync"/> 時に <paramref name="handle"/> を破棄します。
/// </remarks>
internal sealed class LocalStorageReadHandle(
    SafeFileHandle handle,
    string relativePath,
    long totalSizeBytes) : IStorageReadHandle
{
    public string RelativePath { get; } = relativePath;

    public long TotalSizeBytes { get; } = totalSizeBytes;

    /// <summary>
    /// [ReadAsync] 指定されたファイルオフセットからバッファへ非同期でデータを読み込みます。
    /// </summary>
    /// <param name="buffer">読み込んだデータを格納するメモリバッファ。</param>
    /// <param name="offset">ファイル先頭からの読み取り開始オフセット（バイト）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>実際に読み込んだバイト数を含む <see cref="VfsResult{Int32}"/>。</returns>
    /// <remarks>
    /// 注意点：キャンセル時は <see cref="ErrorCode.TransferCancelled"/>、その他の例外発生時は <see cref="ErrorCode.StorageUnavailable"/> を返します。
    /// </remarks>
    public async ValueTask<VfsResult<int>> ReadAsync(Memory<byte> buffer, long offset, CancellationToken ct = default)
    {
        try
        {
            int bytesRead = await RandomAccess.ReadAsync(handle, buffer, offset, ct);
            return VfsResult<int>.Success(bytesRead);
        }
        catch (OperationCanceledException)
        {
            return VfsResult<int>.Failure(ErrorCode.TransferCancelled, "Read cancelled.");
        }
        catch (Exception ex)
        {
            return VfsResult<int>.Failure(ErrorCode.StorageUnavailable, ex.Message);
        }
    }

    /// <summary>
    /// [DisposeAsync] 保持している <see cref="SafeFileHandle"/> を解放します。
    /// </summary>
    /// <returns>完了済みの <see cref="ValueTask"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        handle.Dispose();
        return ValueTask.CompletedTask;
    }
}

