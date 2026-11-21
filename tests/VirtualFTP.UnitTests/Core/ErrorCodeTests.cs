using VirtualFTP.Core;

namespace VirtualFTP.UnitTests.Core;

public sealed class ErrorCodeTests
{
    [Fact]
    public void VfsResult_Success_SetsOkAndValue()
    {
        var path = new VirtualPath("/pub/readme.txt");
        var result = VfsResult<VirtualPath>.Success(path);

        Assert.True(result.IsSuccess);
        Assert.Equal(ErrorCode.Ok, result.ErrorCode);
        Assert.Equal("/pub/readme.txt", result.Value.ToString());
    }

    [Fact]
    public void VfsResult_Failure_SetsErrorCode()
    {
        var result = VfsResult<VirtualPath>.Failure(ErrorCode.AccessDenied, "denied");

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCode.AccessDenied, result.ErrorCode);
    }
}

