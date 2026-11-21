using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using VirtualFTP.Core;

namespace VirtualFTP.Application.Auth;

public sealed record ActiveSession(
    string SessionToken,
    string EngineId,
    Guid UserId,
    string Username,
    VirtualPath HomeVirtualPath,
    long BandwidthLimitBps,
    IReadOnlyList<Guid> GroupIds,
    DateTimeOffset ExpiresAtUtc,
    string ClientIp = "",
    DateTimeOffset? CreatedAtUtc = null,
    string UserLevel = "Normal",
    string Memo = "",
    IReadOnlyList<string>? GroupNames = null,
    long InitialUploadedBytes = 0,
    long InitialDownloadedBytes = 0);

public interface ISessionManager
{
    Task<VfsResult<ActiveSession>> AuthenticateAsync(
        string engineId,
        string username,
        string password,
        string clientIp,
        uint clientPort,
        bool isTls,
        string protocol,
        CancellationToken ct = default);

    VfsResult<ActiveSession> ValidateSession(string engineId, string sessionToken);

    VfsResult CloseSession(string engineId, string sessionToken);

    int RevokeEngineSessions(string engineId);

    IReadOnlyList<ActiveSession> GetActiveSessions() => [];

    ActiveSession? CloseSessionByToken(string sessionToken) => null;
}

public interface ISessionKickNotifier
{
    Task<bool> DisconnectSessionAsync(string engineId, string sessionToken, string reason, CancellationToken ct = default);
}

public sealed class InMemorySessionManager(
    IUserAuthenticator authenticator,
    TimeProvider? timeProvider = null,
    TimeSpan? sessionLifetime = null) : ISessionManager
{
    private readonly ConcurrentDictionary<string, ActiveSession> _sessions = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly TimeSpan _sessionLifetime = sessionLifetime ?? TimeSpan.FromHours(12);

    public async Task<VfsResult<ActiveSession>> AuthenticateAsync(
        string engineId,
        string username,
        string password,
        string clientIp,
        uint clientPort,
        bool isTls,
        string protocol,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(engineId))
        {
            return VfsResult<ActiveSession>.Failure(ErrorCode.AccessDenied, "Engine ID is required.");
        }

        VfsResult<AuthenticatedUser> authResult = await authenticator.AuthenticateAsync(username, password, clientIp, ct);
        if (!authResult.IsSuccess || authResult.Value is null)
        {
            return VfsResult<ActiveSession>.Failure(
                authResult.ErrorCode == ErrorCode.Unspecified ? ErrorCode.AuthInvalidCredentials : authResult.ErrorCode,
                authResult.DebugMessage);
        }

        AuthenticatedUser user = authResult.Value;
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        DateTimeOffset expiresAt = _timeProvider.GetUtcNow().Add(_sessionLifetime);

        var session = new ActiveSession(
            token,
            engineId,
            user.UserId,
            user.Username,
            user.HomeVirtualPath,
            user.BandwidthLimitBps,
            user.GroupIds,
            expiresAt,
            clientIp,
            _timeProvider.GetUtcNow(),
            user.UserLevel,
            user.Memo,
            user.GroupNames,
            user.UploadedBytes,
            user.DownloadedBytes);

        _sessions[token] = session;
        return VfsResult<ActiveSession>.Success(session);
    }

    public VfsResult<ActiveSession> ValidateSession(string engineId, string sessionToken)
    {
        if (string.IsNullOrWhiteSpace(sessionToken) || !_sessions.TryGetValue(sessionToken, out ActiveSession? session))
        {
            return VfsResult<ActiveSession>.Failure(ErrorCode.SessionExpired, "Session not found.");
        }

        if (!string.Equals(session.EngineId, engineId, StringComparison.Ordinal))
        {
            return VfsResult<ActiveSession>.Failure(ErrorCode.AccessDenied, "Session bound to another engine.");
        }

        if (_timeProvider.GetUtcNow() >= session.ExpiresAtUtc)
        {
            _sessions.TryRemove(sessionToken, out _);
            return VfsResult<ActiveSession>.Failure(ErrorCode.SessionExpired, "Session expired.");
        }

        return VfsResult<ActiveSession>.Success(session);
    }

    public VfsResult CloseSession(string engineId, string sessionToken)
    {
        if (_sessions.TryGetValue(sessionToken, out ActiveSession? session)
            && string.Equals(session.EngineId, engineId, StringComparison.Ordinal))
        {
            _sessions.TryRemove(sessionToken, out _);
        }

        return VfsResult.Success();
    }

    public int RevokeEngineSessions(string engineId)
    {
        int removed = 0;
        foreach (KeyValuePair<string, ActiveSession> kvp in _sessions)
        {
            if (string.Equals(kvp.Value.EngineId, engineId, StringComparison.Ordinal)
                && _sessions.TryRemove(kvp.Key, out _))
            {
                removed++;
            }
        }

        return removed;
    }

    public IReadOnlyList<ActiveSession> GetActiveSessions()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        var list = new List<ActiveSession>();
        foreach (KeyValuePair<string, ActiveSession> kvp in _sessions)
        {
            if (now >= kvp.Value.ExpiresAtUtc)
            {
                _sessions.TryRemove(kvp.Key, out _);
                continue;
            }
            list.Add(kvp.Value);
        }
        return list;
    }

    public ActiveSession? CloseSessionByToken(string sessionToken)
    {
        return _sessions.TryRemove(sessionToken, out ActiveSession? removed) ? removed : null;
    }
}

