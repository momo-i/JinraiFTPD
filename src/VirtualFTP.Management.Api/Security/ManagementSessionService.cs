using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace VirtualFTP.Management.Api.Security;

public sealed record AdminSessionInfo(
    string Token,
    Guid AdminUserId,
    string Username,
    string Role,
    DateTimeOffset ExpiresAtUtc);

public sealed record PendingMfaChallenge(
    string MfaToken,
    Guid AdminUserId,
    string Username,
    string Role,
    string? TotpSecret,
    DateTimeOffset ExpiresAtUtc);

public sealed class ManagementSessionService(TimeProvider? timeProvider = null)
{
    private readonly ConcurrentDictionary<string, AdminSessionInfo> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingMfaChallenge> _mfaChallenges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _passkeyChallenges = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private string? _bootstrapToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
    private string? _localBootstrapToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));

    public string? CurrentBootstrapToken => _bootstrapToken;
    public string? CurrentLocalBootstrapToken => _localBootstrapToken;

    public void SetTokensForTesting(string? bootstrapToken, string? localBootstrapToken)
    {
        _bootstrapToken = bootstrapToken;
        _localBootstrapToken = localBootstrapToken;
    }

    public bool TryConsumeBootstrapToken(string token)
    {
        if (string.IsNullOrWhiteSpace(_bootstrapToken) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(_bootstrapToken),
            Encoding.UTF8.GetBytes(token)))
        {
            _bootstrapToken = null;
            return true;
        }

        return false;
    }

    public bool ValidateLocalBootstrapToken(string token)
    {
        if (string.IsNullOrWhiteSpace(_localBootstrapToken) || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(_localBootstrapToken),
            Encoding.UTF8.GetBytes(token));
    }

    public PendingMfaChallenge IssueMfaChallenge(Guid adminUserId, string username, string role, string? totpSecret)
    {
        string mfaToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
        var challenge = new PendingMfaChallenge(
            mfaToken,
            adminUserId,
            username,
            role,
            totpSecret,
            _timeProvider.GetUtcNow().AddSeconds(60));
        _mfaChallenges[mfaToken] = challenge;
        return challenge;
    }

    public bool TryConsumeMfaChallenge(string mfaToken, out PendingMfaChallenge? challenge)
    {
        if (!_mfaChallenges.TryRemove(mfaToken, out challenge))
        {
            return false;
        }

        return _timeProvider.GetUtcNow() <= challenge.ExpiresAtUtc;
    }

    public string IssuePasskeyChallenge()
    {
        string challenge = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        _passkeyChallenges[challenge] = _timeProvider.GetUtcNow().AddSeconds(60);
        return challenge;
    }

    public bool TryConsumePasskeyChallenge(string challenge)
    {
        return _passkeyChallenges.TryRemove(challenge, out DateTimeOffset exp)
            && _timeProvider.GetUtcNow() <= exp;
    }

    public AdminSessionInfo CreateSession(Guid adminUserId, string username, string role)
    {
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var session = new AdminSessionInfo(
            token,
            adminUserId,
            username,
            role,
            _timeProvider.GetUtcNow().AddHours(8));
        _sessions[token] = session;
        return session;
    }

    public bool TryValidateSession(string token, out AdminSessionInfo? session)
    {
        if (string.IsNullOrWhiteSpace(token) || !_sessions.TryGetValue(token, out session))
        {
            session = null;
            return false;
        }

        if (_timeProvider.GetUtcNow() > session.ExpiresAtUtc)
        {
            _sessions.TryRemove(token, out _);
            session = null;
            return false;
        }

        return true;
    }

    public static string HashApiToken(string rawToken)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexStringLower(hash);
    }
}

