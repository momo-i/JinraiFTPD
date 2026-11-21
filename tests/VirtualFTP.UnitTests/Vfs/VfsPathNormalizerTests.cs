using FluentAssertions;
using VirtualFTP.Core;
using VirtualFTP.Vfs;

namespace VirtualFTP.UnitTests.Vfs;

public sealed class VfsPathNormalizerTests
{
    private readonly VfsPathNormalizer _sut = new();

    [Theory]
    [InlineData("docs\\report.txt", "/pub", "/pub/docs/report.txt")]
    [InlineData("./sub/./file.bin", "/pub", "/pub/sub/file.bin")]
    [InlineData("sub/../other/a.txt", "/pub", "/pub/other/a.txt")]
    [InlineData("\\root\\nested\\", "/pub", "/root/nested")]
    [InlineData("/", "/pub", "/")]
    public void UT001_Normalize_ResolvesRelativeAndSeparators(string rawPath, string cwd, string expected)
    {
        VfsResult<VirtualPath> result = _sut.Normalize(rawPath, new VirtualPath(cwd));

        result.IsSuccess.Should().BeTrue();
        result.Value.Value.Should().Be(expected);
    }

    [Theory]
    [InlineData("/../etc/passwd", "/")]
    [InlineData("../../secret.txt", "/pub")]
    [InlineData("/pub/../../secret.txt", "/")]
    [InlineData("%2e%2e/secret.txt", "/pub")]
    [InlineData("%252e%252e%252fetc%252fpasswd", "/pub")]
    [InlineData("file\0.txt", "/pub")]
    [InlineData("file\x07.txt", "/pub")]
    [InlineData("file\x7f.txt", "/pub")]
    public void UT002_Normalize_RejectsRootTraversalDoubleEncodingAndControlChars(string rawPath, string cwd)
    {
        VfsResult<VirtualPath> result = _sut.Normalize(rawPath, new VirtualPath(cwd));

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCode.PathInvalid);
    }

    [Theory]
    [InlineData("/pub/CON", "/")]
    [InlineData("/pub/prn.txt", "/")]
    [InlineData("/pub/NUL.tar.gz", "/")]
    [InlineData("/pub/COM1", "/")]
    [InlineData("/pub/lpt9.log", "/")]
    [InlineData("/pub/file.txt:zone.identifier", "/")]
    [InlineData("/pub/trailing-dot.", "/")]
    [InlineData("/pub/trailing-space ", "/")]
    public void UT003_Normalize_RejectsReservedDeviceNamesAndAds(string rawPath, string cwd)
    {
        VfsResult<VirtualPath> result = _sut.Normalize(rawPath, new VirtualPath(cwd));

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCode.PathInvalid);
    }

    [Theory]
    [InlineData("/pub/.vftp.part.12345.tmp", "/")]
    [InlineData(".vftp.part.abc-def.tmp", "/upload")]
    [InlineData("/pub/.vftp.part.x.tmp/child", "/")]
    public void UT004_Normalize_RejectsDirectTemporaryFileAccess(string rawPath, string cwd)
    {
        VfsResult<VirtualPath> result = _sut.Normalize(rawPath, new VirtualPath(cwd));

        result.IsSuccess.Should().BeFalse();
        result.ErrorCode.Should().Be(ErrorCode.PathInvalid);
    }

    [Fact]
    public void NormalizeAndResolveMount_UsesLongestPrefixMatch()
    {
        Guid rootMountId = Guid.NewGuid();
        Guid uploadMountId = Guid.NewGuid();
        var mounts = new List<VfsMountDefinition>
        {
            new(rootMountId, new VirtualPath("/"), IsReadOnly: true, IsEnabled: true),
            new(uploadMountId, new VirtualPath("/Upload"), IsReadOnly: false, IsEnabled: true),
        };

        VfsResult<ResolvedMountPath> result = _sut.NormalizeAndResolveMount(
            "2026/data.csv",
            new VirtualPath("/Upload"),
            mounts);

        result.IsSuccess.Should().BeTrue();
        result.Value!.MountId.Should().Be(uploadMountId);
        result.Value.ProviderRelativePath.Should().Be("2026/data.csv");
        result.Value.IsMountReadOnly.Should().BeFalse();
    }
}

