// ============================================================================
// ファイル名 : HandleTableTests.cs
// 機能概要   : HandleTable のハンドル所有権検証・アイドルタイムアウト・エンジン失効処理を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Engine.Ipc;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Storage.Local;

namespace VirtualFTP.UnitTests.Engine;

/// <summary>
/// <see cref="HandleTable"/> のセッション検証、有効期限切れ、および一括失効を検証するテストクラスです。
/// </summary>
public sealed class HandleTableTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"vftp_ht_test_{Guid.NewGuid():N}");

    /// <summary>
    /// [HandleTableTests] テスト用の一時作業ディレクトリを作成してテスト環境を初期化します。
    /// </summary>
    /// <remarks>
    /// 注意点：テスト終了時に <see cref="Dispose"/> で一時ディレクトリを削除します。
    /// </remarks>
    public HandleTableTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    /// <summary>
    /// [ST006_ValidateAndTouch_RejectsDifferentEngineOrSessionToken] 異なるエンジン ID またはセッショントークンによるハンドル参照が AccessDenied で拒否されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：テスト終了前に一時書き込みハンドルを明示的に破棄します。
    /// </remarks>
    [Fact]
    public async Task ST006_ValidateAndTouch_RejectsDifferentEngineOrSessionToken()
    {
        var sut = new HandleTable();
        using LocalStorageProvider provider = LocalStorageProvider.Create(_tempDir).Value!;
        IStorageWriteHandle writeHandle = (await provider.OpenWriteAsync("a.txt", "tx-1", WriteMode.CreateNew, 0)).Value!;

        string handleId = sut.RegisterWriteHandle(
            engineId: "engine-1",
            sessionToken: "sess-alice",
            transferId: "tx-1",
            userId: Guid.NewGuid(),
            mountId: Guid.NewGuid(),
            targetRelativePath: "a.txt",
            tempRelativePath: writeHandle.TempRelativePath,
            storageProvider: provider,
            writeHandle: writeHandle);

        handleId.Length.Should().Be(43);

        VfsResult<ActiveHandleContext> wrongEngine = await sut.ValidateAndTouchAsync(
            handleId, HandleKind.Write, "engine-2", "sess-alice");
        wrongEngine.IsSuccess.Should().BeFalse();
        wrongEngine.ErrorCode.Should().Be(ErrorCode.AccessDenied);

        VfsResult<ActiveHandleContext> wrongSession = await sut.ValidateAndTouchAsync(
            handleId, HandleKind.Write, "engine-1", "sess-bob");
        wrongSession.IsSuccess.Should().BeFalse();
        wrongSession.ErrorCode.Should().Be(ErrorCode.AccessDenied);

        await sut.RemoveAndDisposeHandleAsync(handleId, abortWrite: true);
    }

    /// <summary>
    /// [ValidateAndTouch_ExpiresAfterIdleTimeout] アイドルタイムアウト時間を経過したハンドルが HandleExpired エラーとなることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：<see cref="MutableTimeProvider"/> により時刻を仮想的に進めて検証します。
    /// </remarks>
    [Fact]
    public async Task ValidateAndTouch_ExpiresAfterIdleTimeout()
    {
        var time = new MutableTimeProvider(new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero));
        var sut = new HandleTable(new HandleTableOptions(TimeSpan.FromSeconds(300), TimeSpan.FromHours(24)), time);
        using LocalStorageProvider provider = LocalStorageProvider.Create(_tempDir).Value!;
        IStorageWriteHandle writeHandle = (await provider.OpenWriteAsync("b.txt", "tx-2", WriteMode.CreateNew, 0)).Value!;

        string handleId = sut.RegisterWriteHandle(
            "engine-1", "sess-1", "tx-2", Guid.NewGuid(), Guid.NewGuid(),
            "b.txt", writeHandle.TempRelativePath, provider, writeHandle);

        time.Advance(TimeSpan.FromSeconds(301));

        VfsResult<ActiveHandleContext> expired = await sut.ValidateAndTouchAsync(
            handleId, HandleKind.Write, "engine-1", "sess-1");
        expired.IsSuccess.Should().BeFalse();
        expired.ErrorCode.Should().Be(ErrorCode.HandleExpired);
    }

    /// <summary>
    /// [InvalidateByEngine_AbortsAndDeletesInFlightTempFiles] エンジン失効時に対象エンジンの進行中書き込みハンドルが中断され一時ファイルが削除されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ローカルストレージ上に作成された一時ファイルの削除有無を検証します。
    /// </remarks>
    [Fact]
    public async Task InvalidateByEngine_AbortsAndDeletesInFlightTempFiles()
    {
        var sut = new HandleTable();
        using LocalStorageProvider provider = LocalStorageProvider.Create(_tempDir).Value!;
        IStorageWriteHandle writeHandle = (await provider.OpenWriteAsync("c.txt", "tx-3", WriteMode.CreateNew, 0)).Value!;
        string tempFullPath = Path.Combine(_tempDir, writeHandle.TempRelativePath);
        File.Exists(tempFullPath).Should().BeTrue();

        sut.RegisterWriteHandle(
            "engine-1", "sess-1", "tx-3", Guid.NewGuid(), Guid.NewGuid(),
            "c.txt", writeHandle.TempRelativePath, provider, writeHandle);

        int invalidated = await sut.InvalidateByEngineAsync("engine-1");
        invalidated.Should().Be(1);
        File.Exists(tempFullPath).Should().BeFalse();
    }

    /// <summary>
    /// [Dispose] テスト用一時ディレクトリを再帰的に削除してリソースを解放します。
    /// </summary>
    /// <remarks>
    /// 注意点：削除時の例外はベストエフォートで抑制されます。
    /// </remarks>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    /// <summary>
    /// 時刻を任意に進行させることができるテスト用の <see cref="TimeProvider"/> 実装です。
    /// </summary>
    /// <param name="initialUtc">初期 UTC 時刻。</param>
    /// <remarks>
    /// 注意点：スレッドセーフではありません。単一スレッドのテスト内でのみ使用してください。
    /// </remarks>
    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;

        /// <summary>
        /// [GetUtcNow] 現在の仮想 UTC 時刻を取得します。
        /// </summary>
        /// <returns>設定されている現在の UTC 日時オフセット。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        public override DateTimeOffset GetUtcNow() => _now;

        /// <summary>
        /// [Advance] 現在の仮想時刻を指定した時間だけ進めます。
        /// </summary>
        /// <param name="delta">加算する経過時間。</param>
        /// <remarks>
        /// 注意点：内部フィールドを直接更新するため副作用があります。
        /// </remarks>
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}

