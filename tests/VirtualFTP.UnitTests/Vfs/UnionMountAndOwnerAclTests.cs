using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Storage.Local;
using VirtualFTP.Vfs;

namespace VirtualFTP.UnitTests.Vfs;

public sealed class UnionMountAndOwnerAclTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"vftp_union_ut_{Guid.NewGuid():N}");

    public UnionMountAndOwnerAclTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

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

