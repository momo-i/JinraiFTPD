// ============================================================================
// ファイル名 : IStorageReadHandle.cs
// 機能概要   : ストレージからの非同期読み取りハンドルインターフェースを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using VirtualFTP.Core;

namespace VirtualFTP.Storage.Abstractions;

/// <summary>
/// ストレージ上のファイルからオフセット指定でデータを読み取るための非同期破棄可能ハンドル。
/// </summary>
public interface IStorageReadHandle : IAsyncDisposable
{
    string RelativePath { get; }

    long TotalSizeBytes { get; }

    /// <summary>
    /// [ReadAsync] 指定されたオフセット位置からバッファへデータを非同期で読み込みます。
    /// </summary>
    /// <param name="buffer">読み込んだデータを格納するメモリバッファ。</param>
    /// <param name="offset">ファイル先頭からの読み取り開始オフセット（バイト単位）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>読み込んだバイト数（EOF 時は 0）を含む <see cref="VfsResult{T}"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    ValueTask<VfsResult<int>> ReadAsync(Memory<byte> buffer, long offset, CancellationToken ct = default);
}

