// ============================================================================
// ファイル名 : IStorageWriteHandle.cs
// 機能概要   : ストレージへの非同期書き込みハンドルインターフェースを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using VirtualFTP.Core;

namespace VirtualFTP.Storage.Abstractions;

/// <summary>
/// 一時ファイルを経由してストレージへデータを書き込むための非同期破棄可能ハンドル。
/// </summary>
public interface IStorageWriteHandle : IAsyncDisposable
{
    string TempRelativePath { get; }

    string TargetRelativePath { get; }

    WriteMode Mode { get; }

    long InitialOffset { get; }

    /// <summary>
    /// [WriteAsync] 指定されたオフセット位置へバッファのデータを非同期で書き込みます。
    /// </summary>
    /// <param name="buffer">書き込むデータを保持する読み取り専用メモリ。</param>
    /// <param name="offset">書き込み先の開始オフセット（バイト単位）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>実際に書き込まれたバイト数を含む <see cref="VfsResult{T}"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    ValueTask<VfsResult<int>> WriteAsync(ReadOnlyMemory<byte> buffer, long offset, CancellationToken ct = default);
}

