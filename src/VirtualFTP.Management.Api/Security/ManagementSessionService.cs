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
    public const string SessionCookieName = "jinrai_session";
    public const string CsrfHeaderName = "X-Requested-With";
    public const string CsrfHeaderExpectedValue = "JinraiFTPD";

    private sealed class SessionEntry(
        string token,
        Guid adminUserId,
        string username,
        string role,
        DateTimeOffset createdAtUtc)
    {
        public string Token { get; } = token;
        public Guid AdminUserId { get; } = adminUserId;
        public string Username { get; } = username;
        public string Role { get; } = role;
        public DateTimeOffset CreatedAtUtc { get; } = createdAtUtc;
        public long LastAccessedTicks = createdAtUtc.UtcTicks;
    }

    private readonly ConcurrentDictionary<string, SessionEntry> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingMfaChallenge> _mfaChallenges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _passkeyChallenges = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private int _sessionTimeoutSeconds;
    private string? _bootstrapToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
    private string? _localBootstrapToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));

    public string? CurrentBootstrapToken => _bootstrapToken;
    public string? CurrentLocalBootstrapToken => _localBootstrapToken;

    /// <summary>
    /// Sliding session idle timeout in seconds. 0 means infinite (valid until explicit logout or server restart).
    /// </summary>
    public int SessionTimeoutSeconds => Volatile.Read(ref _sessionTimeoutSeconds);

    public void ConfigureSessionTimeout(int timeoutSeconds)
    {
        int normalized = timeoutSeconds <= 0 ? 0 : Math.Clamp(timeoutSeconds, 30, 31_536_000);
        Volatile.Write(ref _sessionTimeoutSeconds, normalized);
    }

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
        DateTimeOffset now = _timeProvider.GetUtcNow();
        var entry = new SessionEntry(token, adminUserId, username, role, now);
        _sessions[token] = entry;
        return ToInfo(entry, now);
    }

    public bool TryValidateSession(string token, out AdminSessionInfo? session)
    {
        if (string.IsNullOrWhiteSpace(token) || !_sessions.TryGetValue(token, out SessionEntry? entry))
        {
            session = null;
            return false;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        int timeoutSec = Volatile.Read(ref _sessionTimeoutSeconds);
        if (timeoutSec > 0)
        {
            var lastAccessed = new DateTimeOffset(Interlocked.Read(ref entry.LastAccessedTicks), TimeSpan.Zero);
            if ((now - lastAccessed) > TimeSpan.FromSeconds(timeoutSec))
            {
                _sessions.TryRemove(token, out _);
                session = null;
                return false;
            }
        }

        // Sliding window: refresh last access timestamp on valid request
        Interlocked.Exchange(ref entry.LastAccessedTicks, now.UtcTicks);
        session = ToInfo(entry, now);
        return true;
    }

    public bool RevokeSession(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        return _sessions.TryRemove(token, out _);
    }

    private AdminSessionInfo ToInfo(SessionEntry entry, DateTimeOffset now)
    {
        int timeoutSec = Volatile.Read(ref _sessionTimeoutSeconds);
        DateTimeOffset expiresAt = timeoutSec > 0 ? now.AddSeconds(timeoutSec) : now.AddYears(1);
        return new AdminSessionInfo(entry.Token, entry.AdminUserId, entry.Username, entry.Role, expiresAt);
    }

    public static string HashApiToken(string rawToken)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexStringLower(hash);
    }
}
