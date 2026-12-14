// ============================================================================
// ファイル名 : IStorageProvider.cs
// 機能概要   : バックエンドストレージ操作（列挙・読み書き・移動・一時ファイル管理）の抽象化契約を定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using JinraiFTPD.Core;

namespace JinraiFTPD.Storage.Abstractions;

/// <summary>
/// ローカル FS や各種リモートバックエンドを統一的に扱うストレージプロバイダーインターフェース。
/// </summary>
public interface IStorageProvider
{
    string ProviderName { get; }

    StorageCapabilities Capabilities { get; }

    /// <summary>
    /// [GetEntryAsync] 指定された相対パスのファイルまたはディレクトリ情報を非同期で取得します。
    /// </summary>
    /// <param name="relativePath">マウントルートからの相対パス。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>エントリ情報を含む <see cref="VfsResult{T}"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult<StorageEntryInfo>> GetEntryAsync(string relativePath, CancellationToken ct = default);

    /// <summary>
    /// [ListDirectoryAsync] 指定された相対ディレクトリの直下エントリ一覧を非同期ストリームで列挙します。
    /// </summary>
    /// <param name="relativePath">マウントルートからの相対ディレクトリパス。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>ディレクトリ内の <see cref="StorageEntryInfo"/> 非同期シーケンス。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(string relativePath, CancellationToken ct = default);

    /// <summary>
    /// [CreateDirectoryAsync] 指定された相対パスにディレクトリを非同期で作成します。
    /// </summary>
    /// <param name="relativePath">作成するディレクトリの相対パス。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>作成されたディレクトリの <see cref="StorageEntryInfo"/> を含む結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult<StorageEntryInfo>> CreateDirectoryAsync(string relativePath, CancellationToken ct = default);

    /// <summary>
    /// [DeleteEntryAsync] 指定された相対パスのファイルまたはディレクトリを非同期で削除します。
    /// </summary>
    /// <param name="relativePath">削除対象の相対パス。</param>
    /// <param name="directoryOnly">ディレクトリ削除（RMD 等）のみを許可する場合は true。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>削除処理の結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult> DeleteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct = default);

    /// <summary>
    /// [MoveEntryAsync] 指定されたエントリを別パスへ移動またはリネームします。
    /// </summary>
    /// <param name="sourceRelativePath">移動元の相対パス。</param>
    /// <param name="destinationRelativePath">移動先の相対パス。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>移動後のエントリ情報を含む結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult<StorageEntryInfo>> MoveEntryAsync(
        string sourceRelativePath,
        string destinationRelativePath,
        CancellationToken ct = default);

    /// <summary>
    /// [OpenReadAsync] 指定されたファイルの読み取りハンドルを指定オフセットから非同期で開きます。
    /// </summary>
    /// <param name="relativePath">読み取り対象ファイルの相対パス。</param>
    /// <param name="offset">読み取り開始オフセット（バイト単位）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>開かれた <see cref="IStorageReadHandle"/> を含む結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult<IStorageReadHandle>> OpenReadAsync(string relativePath, long offset, CancellationToken ct = default);

    /// <summary>
    /// [OpenWriteAsync] 指定されたファイルに対する一時ファイル経由の書き込みハンドルを非同期で開きます。
    /// </summary>
    /// <param name="relativePath">最終保存先ファイルの相対パス。</param>
    /// <param name="transferId">転送を識別する一意の ID。</param>
    /// <param name="mode">書き込みオープンモード。</param>
    /// <param name="resumeOffset">レジューム時の開始オフセット（バイト単位）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>開かれた <see cref="IStorageWriteHandle"/> を含む結果。</returns>
    /// <remarks>
    /// 注意点：書き込み完了後は <see cref="CommitWriteAsync"/> または <see cref="AbortWriteAsync"/> を呼び出す必要があります。
    /// </remarks>
    Task<VfsResult<IStorageWriteHandle>> OpenWriteAsync(
        string relativePath,
        string transferId,
        WriteMode mode,
        long resumeOffset,
        CancellationToken ct = default);

    /// <summary>
    /// [CommitWriteAsync] 書き込みハンドルの一時ファイルをフラッシュし、正式パスへアトミックに確定します。
    /// </summary>
    /// <param name="writeHandle">確定対象の書き込みハンドル。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>確定後のエントリ情報を含む結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult<StorageEntryInfo>> CommitWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default);

    /// <summary>
    /// [AbortWriteAsync] 進行中の書き込みを破棄し、関連する一時ファイルをクリーンアップします。
    /// </summary>
    /// <param name="writeHandle">破棄対象の書き込みハンドル。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>中断処理の結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult> AbortWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default);

    /// <summary>
    /// [CalculateTempFilesSizeAsync] ストレージ上に残存する一時ファイルの合計バイト数を非同期で計算します。
    /// </summary>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>一時ファイル合計バイト数を含む結果。</returns>
    /// <remarks>
    /// 注意点：クォータ評価時の保留中容量算出に使用されます。
    /// </remarks>
    Task<VfsResult<long>> CalculateTempFilesSizeAsync(CancellationToken ct = default);

    /// <summary>
    /// [EnumerateTempFilesAsync] ストレージ上に存在するすべての一時ファイルエントリを非同期ストリームで列挙します。
    /// </summary>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>一時ファイルの <see cref="StorageEntryInfo"/> 非同期シーケンス。</returns>
    /// <remarks>
    /// 注意点：孤立一時ファイル GC による期限切れファイル検出に使用されます。
    /// </remarks>
    IAsyncEnumerable<StorageEntryInfo> EnumerateTempFilesAsync(CancellationToken ct = default);
}
