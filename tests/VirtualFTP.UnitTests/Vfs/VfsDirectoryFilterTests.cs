// ============================================================================
// ファイル名 : VfsDirectoryFilterTests.cs
// 機能概要   : VfsService のディレクトリ列挙および単一エントリ取得における一時転送ファイル除外動作を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Vfs;

namespace VirtualFTP.UnitTests.Vfs;

/// <summary>
/// <see cref="VfsService"/> の一時ファイルフィルタリング動作を検証するテストクラスです。
/// </summary>
public sealed class VfsDirectoryFilterTests
{
    private readonly VfsService _sut = new();

    /// <summary>
    /// [UT009_ListDirectoryAndGetEntry_HidesTemporaryTransferFiles] ディレクトリ列挙および直接エントリ取得で一時転送ファイルが不可視・PathNotFound となることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ストレージバックエンドには <see cref="StubStorageProvider"/> を使用します。
    /// </remarks>
    [Fact]
    public async Task UT009_ListDirectoryAndGetEntry_HidesTemporaryTransferFiles()
    {
        var stubProvider = new StubStorageProvider(
        [
            new StorageEntryInfo("readme.txt", "pub/readme.txt", false, 128, DateTimeOffset.UtcNow),
            new StorageEntryInfo(".vftp.part.tx-001.tmp", "pub/.vftp.part.tx-001.tmp", false, 4096, DateTimeOffset.UtcNow),
            new StorageEntryInfo("subdir", "pub/subdir", true, 0, DateTimeOffset.UtcNow),
        ]);

        var listed = new List<StorageEntryInfo>();
        await foreach (StorageEntryInfo entry in _sut.ListDirectoryAsync(stubProvider, "pub"))
        {
            listed.Add(entry);
        }

        listed.Select(x => x.Name).Should().BeEquivalentTo(["readme.txt", "subdir"]);

        VfsResult<StorageEntryInfo> directTempGet = await _sut.GetEntryAsync(stubProvider, "pub/.vftp.part.tx-001.tmp");
        directTempGet.IsSuccess.Should().BeFalse();
        directTempGet.ErrorCode.Should().Be(ErrorCode.PathNotFound);
    }

    /// <summary>
    /// 固定のエントリ一覧を返却するテスト用の <see cref="IStorageProvider"/> スタブ実装です。
    /// </summary>
    /// <param name="entries">スタブが保持するストレージエントリ一覧。</param>
    /// <remarks>
    /// 注意点：読み取り・列挙・一時ファイル集計以外の操作は <see cref="NotSupportedException"/> をスローします。
    /// </remarks>
    private sealed class StubStorageProvider(IReadOnlyList<StorageEntryInfo> entries) : IStorageProvider
    {
        public string ProviderName => "Stub";

        public StorageCapabilities Capabilities { get; } = new(true, true, true, false);

        /// <summary>
        /// [GetEntryAsync] 指定された相対パスに一致するエントリ情報を検索して返却します。
        /// </summary>
        /// <param name="relativePath">検索対象の相対パス。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>一致したエントリ情報、または PathNotFound エラー結果。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        public Task<VfsResult<StorageEntryInfo>> GetEntryAsync(string relativePath, CancellationToken ct = default)
        {
            StorageEntryInfo? found = entries.FirstOrDefault(e => e.RelativePath == relativePath);
            return Task.FromResult(found is not null
                ? VfsResult<StorageEntryInfo>.Success(found)
                : VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound));
        }

        /// <summary>
        /// [ListDirectoryAsync] 保持しているすべてのストレージエントリを非同期ストリームとして列挙します。
        /// </summary>
        /// <param name="relativePath">列挙対象の相対ディレクトリパス。</param>
        /// <param name="ct">非同期列挙をキャンセルするためのトークン。</param>
        /// <returns>ストレージエントリ情報の非同期列挙子。</returns>
        /// <remarks>
        /// 注意点：パスによる絞り込みは行わず、コンストラクタで渡された全エントリを返却します。
        /// </remarks>
        public async IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(
            string relativePath,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            foreach (StorageEntryInfo entry in entries)
            {
                yield return entry;
            }
        }

        /// <summary>
        /// [CreateDirectoryAsync] ディレクトリ作成操作（スタブでは未サポート）を呼び出します。
        /// </summary>
        /// <param name="relativePath">作成対象の相対パス。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>作成されたエントリ情報の結果。</returns>
        /// <remarks>
        /// 注意点：常に <see cref="NotSupportedException"/> をスローします。
        /// </remarks>
        public Task<VfsResult<StorageEntryInfo>> CreateDirectoryAsync(string relativePath, CancellationToken ct = default) =>
            throw new NotSupportedException();

        /// <summary>
        /// [DeleteEntryAsync] エントリ削除操作（スタブでは未サポート）を呼び出します。
        /// </summary>
        /// <param name="relativePath">削除対象の相対パス。</param>
        /// <param name="directoryOnly">ディレクトリのみ削除するかどうかのフラグ。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>削除結果。</returns>
        /// <remarks>
        /// 注意点：常に <see cref="NotSupportedException"/> をスローします。
        /// </remarks>
        public Task<VfsResult> DeleteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct = default) =>
            throw new NotSupportedException();

        /// <summary>
        /// [MoveEntryAsync] エントリ移動操作（スタブでは未サポート）を呼び出します。
        /// </summary>
        /// <param name="sourceRelativePath">移動元の相対パス。</param>
        /// <param name="destinationRelativePath">移動先の相対パス。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>移動後のエントリ情報の結果。</returns>
        /// <remarks>
        /// 注意点：常に <see cref="NotSupportedException"/> をスローします。
        /// </remarks>
        public Task<VfsResult<StorageEntryInfo>> MoveEntryAsync(string sourceRelativePath, string destinationRelativePath, CancellationToken ct = default) =>
            throw new NotSupportedException();

        /// <summary>
        /// [OpenReadAsync] 読み取りハンドルを開く操作（スタブでは未サポート）を呼び出します。
        /// </summary>
        /// <param name="relativePath">読み取り対象の相対パス。</param>
        /// <param name="offset">読み取り開始バイトオフセット。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>読み取りハンドル取得結果。</returns>
        /// <remarks>
        /// 注意点：常に <see cref="NotSupportedException"/> をスローします。
        /// </remarks>
        public Task<VfsResult<IStorageReadHandle>> OpenReadAsync(string relativePath, long offset, CancellationToken ct = default) =>
            throw new NotSupportedException();

        /// <summary>
        /// [OpenWriteAsync] 書き込みハンドルを開く操作（スタブでは未サポート）を呼び出します。
        /// </summary>
        /// <param name="relativePath">書き込み対象の相対パス。</param>
        /// <param name="transferId">転送識別子。</param>
        /// <param name="mode">書き込みモード。</param>
        /// <param name="resumeOffset">再開時のオフセット位置。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>書き込みハンドル取得結果。</returns>
        /// <remarks>
        /// 注意点：常に <see cref="NotSupportedException"/> をスローします。
        /// </remarks>
        public Task<VfsResult<IStorageWriteHandle>> OpenWriteAsync(string relativePath, string transferId, WriteMode mode, long resumeOffset, CancellationToken ct = default) =>
            throw new NotSupportedException();

        /// <summary>
        /// [CommitWriteAsync] 書き込みコミット操作（スタブでは未サポート）を呼び出します。
        /// </summary>
        /// <param name="writeHandle">コミット対象の書き込みハンドル。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>確定されたエントリ情報の結果。</returns>
        /// <remarks>
        /// 注意点：常に <see cref="NotSupportedException"/> をスローします。
        /// </remarks>
        public Task<VfsResult<StorageEntryInfo>> CommitWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default) =>
            throw new NotSupportedException();

        /// <summary>
        /// [AbortWriteAsync] 書き込み中断操作（スタブでは未サポート）を呼び出します。
        /// </summary>
        /// <param name="writeHandle">中断対象の書き込みハンドル。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>中断結果。</returns>
        /// <remarks>
        /// 注意点：常に <see cref="NotSupportedException"/> をスローします。
        /// </remarks>
        public Task<VfsResult> AbortWriteAsync(IStorageWriteHandle writeHandle, CancellationToken ct = default) =>
            throw new NotSupportedException();

        /// <summary>
        /// [CalculateTempFilesSizeAsync] 一時ファイル合計サイズ（スタブでは固定値 0）を返却します。
        /// </summary>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>合計バイト数 0 を含む成功結果。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        public Task<VfsResult<long>> CalculateTempFilesSizeAsync(CancellationToken ct = default) =>
            Task.FromResult(VfsResult<long>.Success(0));

        /// <summary>
        /// [EnumerateTempFilesAsync] 空の一時ファイル非同期ストリームを返却します。
        /// </summary>
        /// <param name="ct">非同期列挙をキャンセルするためのトークン。</param>
        /// <returns>空のストレージエントリ非同期列挙子。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        public async IAsyncEnumerable<StorageEntryInfo> EnumerateTempFilesAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}

