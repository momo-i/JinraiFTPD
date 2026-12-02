// ============================================================================
// ファイル名 : UnionMountAndOwnerAclTests.cs
// 機能概要   : Union マウントのディレクトリ統合列挙および Owner/Group/Other フォールバック ACL 評価を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Storage.Local;
using VirtualFTP.Vfs;

namespace VirtualFTP.UnitTests.Vfs;

/// <summary>
/// Union マウント列挙および所有者フォールバック付き ACL 評価を検証するテストクラスです。
/// </summary>
public sealed class UnionMountAndOwnerAclTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"vftp_union_ut_{Guid.NewGuid():N}");

    /// <summary>
    /// [UnionMountAndOwnerAclTests] テスト用の一時ルートディレクトリを作成してテスト環境を初期化します。
    /// </summary>
    /// <remarks>
    /// 注意点：テスト終了時に <see cref="Dispose"/> で一時ディレクトリを削除します。
    /// </remarks>
    public UnionMountAndOwnerAclTests()
    {
        Directory.CreateDirectory(_root);
    }

    /// <summary>
    /// [Dispose] テスト用一時ルートディレクトリを再帰的に削除します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// [UT011_ListDirectoryUnion_MergesAndPrefersFirstProvider] 複数ストレージプロバイダのディレクトリ列挙で同名エントリが先頭優先となり、一時ファイルが除外されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：一時ディレクトリ配下にテストファイルを作成して検証します。
    /// </remarks>
    [Fact]
    public async Task UT011_ListDirectoryUnion_MergesAndPrefersFirstProvider()
    {
        string dir1 = Path.Combine(_root, "p1");
        string dir2 = Path.Combine(_root, "p2");
        Directory.CreateDirectory(dir1);
        Directory.CreateDirectory(dir2);

        await File.WriteAllTextAsync(Path.Combine(dir1, "shared.txt"), "from-p1");
        await File.WriteAllTextAsync(Path.Combine(dir1, "only1.txt"), "1");
        await File.WriteAllTextAsync(Path.Combine(dir2, "shared.txt"), "from-p2-should-be-shadowed");
        await File.WriteAllTextAsync(Path.Combine(dir2, "only2.txt"), "2");
        await File.WriteAllTextAsync(Path.Combine(dir2, ".vftp.part.abc.tmp"), "temp");

        LocalStorageProvider p1 = LocalStorageProvider.Create(dir1).Value!;
        LocalStorageProvider p2 = LocalStorageProvider.Create(dir2).Value!;
        var vfs = new VfsService();

        var items = new List<StorageEntryInfo>();
        await foreach (StorageEntryInfo item in vfs.ListDirectoryUnionAsync([p1, p2], string.Empty))
        {
            items.Add(item);
        }

        items.Select(x => x.Name).Should().BeEquivalentTo(["shared.txt", "only1.txt", "only2.txt"]);
        items.Single(x => x.Name == "shared.txt").SizeBytes.Should().Be("from-p1".Length);
    }

    /// <summary>
    /// [UT012_EvaluateWithOwnerFallback_UsesMatrixWhenNoAclAndPrefersExplicitAcl] 明示的 ACL が無い場合は Owner/Group/Other マスクを使用し、明示的 ACL がある場合はそちらを優先することを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void UT012_EvaluateWithOwnerFallback_UsesMatrixWhenNoAclAndPrefersExplicitAcl()
    {
        var sut = new AclEvaluator();
        Guid ownerId = Guid.NewGuid();
        Guid groupId = Guid.NewGuid();
        Guid otherUser = Guid.NewGuid();

        // No explicit ACLs -> owner has Write, group has Read|List, other has List only
        sut.EvaluateWithOwnerFallback(
            ownerId, [], new VirtualPath("/document/a.txt"), VfsPermission.Write, [],
            ownerId, groupId, ownerPermissionsMask: 15, groupPermissionsMask: 3, otherPermissionsMask: 2)
            .Should().BeTrue();

        sut.EvaluateWithOwnerFallback(
            otherUser, [groupId], new VirtualPath("/document/a.txt"), VfsPermission.Write, [],
            ownerId, groupId, ownerPermissionsMask: 15, groupPermissionsMask: 3, otherPermissionsMask: 2)
            .Should().BeFalse();

        sut.EvaluateWithOwnerFallback(
            otherUser, [], new VirtualPath("/document/a.txt"), VfsPermission.Read, [],
            ownerId, groupId, ownerPermissionsMask: 15, groupPermissionsMask: 3, otherPermissionsMask: 2)
            .Should().BeFalse();

        // Explicit ACL overrides Owner/Group/Other fallback
        var explicitAcl = new List<AclEntryRule>
        {
            new("/document", AclPrincipalType.User, otherUser, AclEffect.Allow, VfsPermission.Read | VfsPermission.Write),
        };
        sut.EvaluateWithOwnerFallback(
            otherUser, [], new VirtualPath("/document/a.txt"), VfsPermission.Write, explicitAcl,
            ownerId, groupId, ownerPermissionsMask: 15, groupPermissionsMask: 3, otherPermissionsMask: 0)
            .Should().BeTrue();
    }
}

