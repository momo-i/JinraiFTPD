// ============================================================================
// ファイル名 : ErrorCodeTests.cs
// 機能概要   : VfsResult および ErrorCode の成功・失敗状態表現を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using VirtualFTP.Core;

namespace VirtualFTP.UnitTests.Core;

/// <summary>
/// <see cref="VfsResult{T}"/> および <see cref="ErrorCode"/> の基本動作を検証するテストクラスです。
/// </summary>
public sealed class ErrorCodeTests
{
    /// <summary>
    /// [VfsResult_Success_SetsOkAndValue] 成功結果生成時に IsSuccess が true、ErrorCode が Ok となり値が保持されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void VfsResult_Success_SetsOkAndValue()
    {
        var path = new VirtualPath("/pub/readme.txt");
        var result = VfsResult<VirtualPath>.Success(path);

        Assert.True(result.IsSuccess);
        Assert.Equal(ErrorCode.Ok, result.ErrorCode);
        Assert.Equal("/pub/readme.txt", result.Value.ToString());
    }

    /// <summary>
    /// [VfsResult_Failure_SetsErrorCode] 失敗結果生成時に IsSuccess が false となり指定した ErrorCode が設定されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void VfsResult_Failure_SetsErrorCode()
    {
        var result = VfsResult<VirtualPath>.Failure(ErrorCode.AccessDenied, "denied");

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.AccessDenied, result.ErrorCode);
    }
}

