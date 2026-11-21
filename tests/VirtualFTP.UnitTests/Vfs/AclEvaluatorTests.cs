using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Vfs;

namespace VirtualFTP.UnitTests.Vfs;

public sealed class AclEvaluatorTests
{
    private readonly AclEvaluator _sut = new();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _groupA = Guid.NewGuid();
    private readonly Guid _groupB = Guid.NewGuid();

    [Fact]
    public void UT005_EvaluatePermission_ExplicitDenyOverridesAllow()
    {
        var entries = new List<AclEntryRule>
        {
            new("/", AclPrincipalType.User, _userId, AclEffect.Allow, VfsPermission.Read | VfsPermission.Write),
            new("/Upload", AclPrincipalType.Group, _groupA, AclEffect.Deny, VfsPermission.Write),
        };

        bool canWrite = _sut.EvaluatePermission(
            _userId,
            [_groupA],
            new VirtualPath("/Upload/report.pdf"),
            VfsPermission.Write,
            entries);

        bool canRead = _sut.EvaluatePermission(
            _userId,
            [_groupA],
            new VirtualPath("/Upload/report.pdf"),
            VfsPermission.Read,
            entries);

        canWrite.Should().BeFalse();
        canRead.Should().BeTrue();
    }

    [Fact]
    public void UT006_EvaluatePermission_InheritsAndUnionsGroupPermissions()
    {
        var entries = new List<AclEntryRule>
        {
            new("/", AclPrincipalType.Group, _groupA, AclEffect.Allow, VfsPermission.List),
            new("/Shared", AclPrincipalType.Group, _groupB, AclEffect.Allow, VfsPermission.Read),
            new("/Shared/Team", AclPrincipalType.User, _userId, AclEffect.Allow, VfsPermission.Write),
        };

        bool allowed = _sut.EvaluatePermission(
            _userId,
            [_groupA, _groupB],
            new VirtualPath("/Shared/Team/notes.txt"),
            VfsPermission.List | VfsPermission.Read | VfsPermission.Write,
            entries);

        allowed.Should().BeTrue();
    }

    [Fact]
    public void UT007_EvaluatePermission_DefaultDenyWhenNoMatchingAllow()
    {
        Guid otherUser = Guid.NewGuid();
        var entries = new List<AclEntryRule>
        {
            new("/", AclPrincipalType.User, otherUser, AclEffect.Allow, VfsPermission.Read | VfsPermission.List),
        };

        bool allowed = _sut.EvaluatePermission(
            _userId,
            [_groupA],
            new VirtualPath("/pub/file.txt"),
            VfsPermission.Read,
            entries);

        allowed.Should().BeFalse();
    }
}

