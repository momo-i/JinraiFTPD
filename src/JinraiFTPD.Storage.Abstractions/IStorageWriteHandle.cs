// ============================================================================
// ファイル名 : IStorageWriteHandle.cs
// 機能概要   : ストレージへの非同期書き込みハンドルインターフェースを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using JinraiFTPD.Core;

namespace JinraiFTPD.Storage.Abstractions;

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
    /// [StagingPhysicalPath] ローカルストレージ上の一時ファイル実体パスを取得します（該当しないバックエンドでは <see langword="null"/>）。
    /// </summary>
    string? StagingPhysicalPath => null;

    /// <summary>
    /// [CurrentSizeBytes] 一時ファイルへ現在書き込まれている合計バイト数を取得します（取得不可時は <see langword="null"/>）。
    /// </summary>
    long? CurrentSizeBytes => null;

    /// <summary>
    /// [PrepareForReadOnlyVerification] コミット直前検証のため一時ファイルへの書き込みハンドルをフラッシュ・クローズし、読み取り共有可能な状態へ確定させます。
    /// </summary>
    /// <remarks>
    /// 注意点：複数回呼び出されても安全（冪等）である必要があります。
    /// </remarks>
    void PrepareForReadOnlyVerification() { }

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

