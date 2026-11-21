namespace VirtualFTP.Core;

public readonly record struct VfsResult(ErrorCode ErrorCode, string? DebugMessage = null)
{
    public bool IsSuccess => ErrorCode == ErrorCode.Ok;

    public static VfsResult Success() => new(ErrorCode.Ok);

    public static VfsResult Failure(ErrorCode errorCode, string? debugMessage = null) =>
        new(errorCode, debugMessage);
}

public readonly record struct VfsResult<T>(ErrorCode ErrorCode, T? Value, string? DebugMessage = null)
{
    public bool IsSuccess => ErrorCode == ErrorCode.Ok;

    public static VfsResult<T> Success(T value) => new(ErrorCode.Ok, value);

    public static VfsResult<T> Failure(ErrorCode errorCode, string? debugMessage = null) =>
        new(errorCode, default, debugMessage);
}
