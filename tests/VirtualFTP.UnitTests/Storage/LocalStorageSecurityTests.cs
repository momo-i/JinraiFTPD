// ============================================================================
// ファイル名 : LocalStorageSecurityTests.cs
// 機能概要   : LocalStorageProvider のシンボリックリンク・ジャンクション脱出防止と原子的書き込みを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using System.Diagnostics;
using System.Text;
using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Storage.Local;

namespace VirtualFTP.UnitTests.Storage;

/// <summary>
/// <see cref="LocalStorageProvider"/> のパス脱出防御および 3 フェーズ書き込みを検証するテストクラスです。
/// </summary>
public sealed class LocalStorageSecurityTests : IDisposable
{
    private readonly string _testRoot = Path.Combine(Path.GetTempPath(), $"vftp_local_test_{Guid.NewGuid():N}");
    private readonly string _mountRoot;
    private readonly string _outsideRoot;

    /// <summary>
    /// [LocalStorageSecurityTests] マウントルートおよびマウント外ディレクトリを作成し、機密テストファイルを配置します。
    /// </summary>
    /// <remarks>
    /// 注意点：テスト終了時に <see cref="Dispose"/> でテスト用ルートディレクトリを削除します。
    /// </remarks>
    public LocalStorageSecurityTests()
    {
        _mountRoot = Path.Combine(_testRoot, "mount");
        _outsideRoot = Path.Combine(_testRoot, "outside");
        Directory.CreateDirectory(_mountRoot);
        Directory.CreateDirectory(_outsideRoot);
        File.WriteAllText(Path.Combine(_outsideRoot, "secret.txt"), "top-secret");
    }

    /// <summary>
    /// [ST001_LocalStorageProvider_BlocksSymlinkAndJunctionEscape] マウント配下のジャンクションやシンボリックリンク経由のマウント外アクセスが AccessDenied で遮断されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：リンク作成権限がない環境ではテストを早期終了します。
    /// </remarks>
    [Fact]
    public async Task ST001_LocalStorageProvider_BlocksSymlinkAndJunctionEscape()
    {
        string escapeLinkPath = Path.Combine(_mountRoot, "escape");
        bool linkCreated = TryCreateDirectoryLink(escapeLinkPath, _outsideRoot);
        if (!linkCreated)
        {
            return;
        }

        VfsResult<LocalStorageProvider> providerResult = LocalStorageProvider.Create(_mountRoot);
        providerResult.IsSuccess.Should().BeTrue();
        using LocalStorageProvider provider = providerResult.Value!;

        VfsResult<StorageEntryInfo> entryResult = await provider.GetEntryAsync("escape/secret.txt");
        entryResult.IsSuccess.Should().BeFalse();
        entryResult.ErrorCode.Should().Be(ErrorCode.AccessDenied);

        VfsResult<IStorageReadHandle> readResult = await provider.OpenReadAsync("escape/secret.txt", 0);
        readResult.IsSuccess.Should().BeFalse();
        readResult.ErrorCode.Should().Be(ErrorCode.AccessDenied);
    }

    /// <summary>
    /// [LocalStorageProvider_SupportsThreePhaseWriteAndAtomicCommit] 一時書き込み・コミット・再読込の 3 フェーズ原子的書き込みフローが正常動作することを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public async Task LocalStorageProvider_SupportsThreePhaseWriteAndAtomicCommit()
    {
        VfsResult<LocalStorageProvider> providerResult = LocalStorageProvider.Create(_mountRoot);
        providerResult.IsSuccess.Should().BeTrue();
        using LocalStorageProvider provider = providerResult.Value!;

        VfsResult<IStorageWriteHandle> writeOpen = await provider.OpenWriteAsync(
            "docs/hello.txt",
            "tx-100",
            WriteMode.CreateNew,
            0);
        writeOpen.IsSuccess.Should().BeTrue();

        await using IStorageWriteHandle writeHandle = writeOpen.Value!;
        byte[] payload = Encoding.UTF8.GetBytes("Hello VirtualFTP!");
        VfsResult<int> writeRes = await writeHandle.WriteAsync(payload, 0);
        writeRes.IsSuccess.Should().BeTrue();

        VfsResult<StorageEntryInfo> commitRes = await provider.CommitWriteAsync(writeHandle);
        commitRes.IsSuccess.Should().BeTrue();
        commitRes.Value!.SizeBytes.Should().Be(payload.Length);

        VfsResult<IStorageReadHandle> readOpen = await provider.OpenReadAsync("docs/hello.txt", 0);
        readOpen.IsSuccess.Should().BeTrue();
        await using IStorageReadHandle readHandle = readOpen.Value!;
        byte[] buffer = new byte[64];
        VfsResult<int> readRes = await readHandle.ReadAsync(buffer, 0);
        readRes.IsSuccess.Should().BeTrue();
        Encoding.UTF8.GetString(buffer, 0, readRes.Value).Should().Be("Hello VirtualFTP!");
    }

    /// <summary>
    /// [TryCreateDirectoryLink] OS に応じてジャンクション（Windows）またはディレクトリシンボリックリンクの作成を試行します。
    /// </summary>
    /// <param name="linkPath">作成するリンクのパス。</param>
    /// <param name="targetPath">リンク先の対象ディレクトリパス。</param>
    /// <returns>リンクの作成に成功した場合は true、失敗または権限不足の場合は false。</returns>
    /// <remarks>
    /// 注意点：Windows では cmd.exe の mklink /J を外部プロセスとして起動します。
    /// </remarks>
    private static bool TryCreateDirectoryLink(string linkPath, string targetPath)
    {
        if (OperatingSystem.IsWindows())
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            proc?.WaitForExit(5000);
            return proc?.ExitCode == 0;
        }

        try
        {
            Directory.CreateSymbolicLink(linkPath, targetPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [Dispose] テスト用ルートディレクトリを再帰的に削除して後始末を行います。
    /// </summary>
    /// <remarks>
    /// 注意点：削除時の例外はベストエフォートで抑制されます。
    /// </remarks>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testRoot))
            {
                Directory.Delete(_testRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}

