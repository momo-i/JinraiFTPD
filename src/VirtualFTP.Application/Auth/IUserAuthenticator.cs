using VirtualFTP.Core;

namespace VirtualFTP.Application.Auth;

public sealed record AuthenticatedUser(
    Guid UserId,
    string Username,
    VirtualPath HomeVirtualPath,
    long BandwidthLimitBps,
    IReadOnlyList<Guid> GroupIds,
    string UserLevel = "Normal",
    string Memo = "",
    IReadOnlyList<string>? GroupNames = null,
    long UploadedBytes = 0,
    long DownloadedBytes = 0,
    int UploadSpeedLimitKbps = 0,
    int DownloadSpeedLimitKbps = 0);

public interface IUserAuthenticator
{
    Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        CancellationToken ct = default);

    Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, ct);
}

public interface IUserTransferStatsRecorder
{
    Task RecordUploadAsync(Guid userId, long bytes, CancellationToken ct = default);
    Task RecordDownloadAsync(Guid userId, long bytes, CancellationToken ct = default);
}

