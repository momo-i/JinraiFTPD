// ============================================================================
// ファイル名 : AclEvaluatorTests.cs
// 機能概要   : AclEvaluator の明示的拒否優先・継承および既定拒否の権限評価を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using FluentAssertions;
using JinraiFTPD.Core;
using JinraiFTPD.Vfs;

namespace JinraiFTPD.UnitTests.Vfs;

/// <summary>
/// <see cref="AclEvaluator"/> による VFS アクセス制御評価ルールを検証するテストクラスです。
/// </summary>
public sealed class AclEvaluatorTests
{
    private readonly AclEvaluator _sut = new();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _groupA = Guid.NewGuid();
    private readonly Guid _groupB = Guid.NewGuid();

    /// <summary>
    /// [UT005_EvaluatePermission_ExplicitDenyOverridesAllow] 同一権限に対する明示的な Deny エントリが Allow エントリより優先されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [UT006_EvaluatePermission_InheritsAndUnionsGroupPermissions] 祖先パスのユーザー・複数グループに対する許可権限が継承・合成されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [UT007_EvaluatePermission_DefaultDenyWhenNoMatchingAllow] 該当する Allow エントリが存在しない場合に既定でアクセス拒否となることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

