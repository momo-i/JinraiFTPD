// ============================================================================
// ファイル名 : VfsPathNormalizerTests.cs
// 機能概要   : VfsPathNormalizer のパス正規化・トラバーサル防御・最長一致マウント解決を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using FluentAssertions;
using JinraiFTPD.Core;
using JinraiFTPD.Vfs;

namespace JinraiFTPD.UnitTests.Vfs;

/// <summary>
/// <see cref="VfsPathNormalizer"/> によるパス正規化およびセキュリティ検証をテストするクラスです。
/// </summary>
public sealed class VfsPathNormalizerTests
{
    private readonly VfsPathNormalizer _sut = new();

    /// <summary>
    /// [UT001_Normalize_ResolvesRelativeAndSeparators] 相対パスやバックスラッシュ区切りが期待どおりの仮想パスに正規化されることを検証します。
    /// </summary>
    /// <param name="rawPath">入力される生の仮想パス文字列。</param>
    /// <param name="cwd">カレント作業ディレクトリの仮想パス文字列。</param>
    /// <param name="expected">期待される正規化後の仮想パス文字列。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [UT002_Normalize_RejectsRootTraversalDoubleEncodingAndControlChars] ルート越境トラバーサル、パーセント二重エンコード、制御文字を含むパスが PathInvalid で拒否されることを検証します。
    /// </summary>
    /// <param name="rawPath">入力される不正な仮想パス文字列。</param>
    /// <param name="cwd">カレント作業ディレクトリの仮想パス文字列。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [UT003_Normalize_RejectsReservedDeviceNamesAndAds] Windows 予約デバイス名、NTFS 代替データストリーム（ADS）、および末尾ドット・空白を含むパスが拒否されることを検証します。
    /// </summary>
    /// <param name="rawPath">入力される不正な仮想パス文字列。</param>
    /// <param name="cwd">カレント作業ディレクトリの仮想パス文字列。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [UT004_Normalize_RejectsDirectTemporaryFileAccess] 一時転送ファイル名パターンへの直接アクセスが PathInvalid で拒否されることを検証します。
    /// </summary>
    /// <param name="rawPath">入力される一時ファイルパス文字列。</param>
    /// <param name="cwd">カレント作業ディレクトリの仮想パス文字列。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [NormalizeAndResolveMount_UsesLongestPrefixMatch] 複数マウント定義から最長プレフィックス一致でターゲットマウントと相対パスが解決されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

