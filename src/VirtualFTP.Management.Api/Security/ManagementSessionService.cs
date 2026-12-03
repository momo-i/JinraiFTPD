// ============================================================================
// ファイル名 : ManagementSessionService.cs
// 機能概要   : 管理 API のセッション・MFA/Passkey チャレンジ・ブートストラップトークン管理サービス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-03
// ============================================================================

using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace VirtualFTP.Management.Api.Security;

/// <summary>
/// [AdminSessionInfo] 認証済み管理者セッションの公開情報を保持するレコードです。
/// </summary>
public sealed record AdminSessionInfo(
    string Token,
    Guid AdminUserId,
    string Username,
    string Role,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// [PendingMfaChallenge] 一次認証後に発行される保留中の MFA チャレンジ情報を保持するレコードです。
/// </summary>
public sealed record PendingMfaChallenge(
    string MfaToken,
    Guid AdminUserId,
    string Username,
    string Role,
    string? TotpSecret,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// [ManagementSessionService] 管理画面および管理 API のセッションライフサイクル・各種ワンタイムトークン・API トークンハッシュを管理するサービスです。
/// </summary>
/// <param name="timeProvider">現在時刻の取得に使用する TimeProvider。null の場合はシステム時刻を使用します。</param>
/// <remarks>
/// 注意点：ConcurrentDictionary および Volatile/Interlocked によりスレッドセーフに動作します。セッションはメモリ上に保持されるためサーバー再起動で失効します。
/// </remarks>
public sealed class ManagementSessionService(TimeProvider? timeProvider = null)
{
    public const string SessionCookieName = "jinrai_session";
    public const string CsrfHeaderName = "X-Requested-With";
    public const string CsrfHeaderExpectedValue = "JinraiFTPD";

    /// <summary>
    /// [SessionEntry] メモリ上に保持される内部セッションエントリです。
    /// </summary>
    /// <param name="token">セッショントークン。</param>
    /// <param name="adminUserId">管理者ユーザー ID。</param>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="role">ロール名。</param>
    /// <param name="createdAtUtc">セッション作成日時（UTC）。</param>
    /// <remarks>
    /// 注意点：LastAccessedTicks は Interlocked によりスレッドセーフに更新されます。
    /// </remarks>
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
    /// [SessionTimeoutSeconds] スライディングセッションのアイドルタイムアウト秒数を取得します。0 は無期限（明示的ログアウトまたはサーバー再起動まで有効）を意味します。
    /// </summary>
    /// <remarks>
    /// 注意点：Volatile.Read によりスレッドセーフに読み取られます。
    /// </remarks>
    public int SessionTimeoutSeconds => Volatile.Read(ref _sessionTimeoutSeconds);

    /// <summary>
    /// [ConfigureSessionTimeout] 管理セッションのアイドルタイムアウト秒数を構成します。
    /// </summary>
    /// <param name="timeoutSeconds">タイムアウト秒数。0 以下の場合は無期限（0）、正の値の場合は 30〜31,536,000 秒の範囲にクランプされます。</param>
    /// <remarks>
    /// 注意点：Volatile.Write により既存セッションを含むタイムアウト判定値へ即時反映されます。
    /// </remarks>
    public void ConfigureSessionTimeout(int timeoutSeconds)
    {
        int normalized = timeoutSeconds <= 0 ? 0 : Math.Clamp(timeoutSeconds, 30, 31_536_000);
        Volatile.Write(ref _sessionTimeoutSeconds, normalized);
    }

    /// <summary>
    /// [SetTokensForTesting] 自動テスト用にブートストラップトークンおよびローカルブートストラップトークンを上書き設定します。
    /// </summary>
    /// <param name="bootstrapToken">設定するブートストラップトークン（null 可）。</param>
    /// <param name="localBootstrapToken">設定するローカルブートストラップトークン（null 可）。</param>
    /// <remarks>
    /// 注意点：テスト用途専用のメソッドであり、内部トークン状態を直接書き換えます。
    /// </remarks>
    public void SetTokensForTesting(string? bootstrapToken, string? localBootstrapToken)
    {
        _bootstrapToken = bootstrapToken;
        _localBootstrapToken = localBootstrapToken;
    }

    /// <summary>
    /// [TryConsumeBootstrapToken] ブートストラップトークンを定数時間比較で検証し、一致した場合は使い捨てとして無効化します。
    /// </summary>
    /// <param name="token">検証対象のブートストラップトークン。</param>
    /// <returns>トークンが有効かつ一致した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：検証成功時は _bootstrapToken を null に設定し、再利用を防止します。
    /// </remarks>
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

    /// <summary>
    /// [ValidateLocalBootstrapToken] ローカルブートストラップトークンを定数時間比較で検証します。
    /// </summary>
    /// <param name="token">検証対象のローカルブートストラップトークン。</param>
    /// <returns>トークンが有効かつ一致した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：ブートストラップトークンとは異なり、この検証ではトークンを消費しません。
    /// </remarks>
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

    /// <summary>
    /// [IssueMfaChallenge] 管理者向けの一次認証完了後 MFA チャレンジを発行し、有効期限 60 秒で登録します。
    /// </summary>
    /// <param name="adminUserId">管理者ユーザー ID。</param>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="role">管理者のロール名。</param>
    /// <param name="totpSecret">TOTP シークレット文字列（未設定の場合は null）。</param>
    /// <returns>発行された PendingMfaChallenge。</returns>
    /// <remarks>
    /// 注意点：発行されたチャレンジはメモリ上の辞書に保存され、60 秒後に期限切れとなります。
    /// </remarks>
    public PendingMfaChallenge IssueMfaChallenge(Guid adminUserId, string username, string role, string? totpSecret)
    {
        string mfaToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));
        var challenge = new PendingMfaChallenge(
            mfaToken,
            adminUserId,
            username,
            role,
            totpSecret,
            _timeProvider.GetUtcNow().AddMinutes(5));
        _mfaChallenges[mfaToken] = challenge;
        return challenge;
    }

    /// <summary>
    /// [TryPeekMfaChallenge] MFA トークンを消費せずに存在および有効期限を検証します（パスキー開始時の TOTP フォールバック保持用）。
    /// </summary>
    /// <param name="mfaToken">検証対象の MFA トークン。</param>
    /// <param name="challenge">トークンが有効な場合に出力されるチャレンジ情報。無効または期限切れ時は null。</param>
    /// <returns>トークンが存在し有効期限内であれば true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：有効期限切れの場合はメモリから削除して false を返します。有効な場合は消費しないため、後から TOTP またはパスキー検証へ進めます。
    /// </remarks>
    public bool TryPeekMfaChallenge(string mfaToken, out PendingMfaChallenge? challenge)
    {
        if (string.IsNullOrWhiteSpace(mfaToken) || !_mfaChallenges.TryGetValue(mfaToken, out challenge))
        {
            challenge = null;
            return false;
        }

        if (_timeProvider.GetUtcNow() > challenge.ExpiresAtUtc)
        {
            _mfaChallenges.TryRemove(mfaToken, out _);
            challenge = null;
            return false;
        }

        return true;
    }

    /// <summary>
    /// [TryConsumeMfaChallenge] MFA トークンを単一使用として消費し、有効期限内であるかを検証します。
    /// </summary>
    /// <param name="mfaToken">検証対象の MFA トークン。</param>
    /// <param name="challenge">トークンが存在した場合に出力されるチャレンジ情報。存在しない場合は null。</param>
    /// <returns>トークンが存在し有効期限内であれば true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：TryRemove により期限切れの場合も含めて即座に破棄されます。
    /// </remarks>
    public bool TryConsumeMfaChallenge(string mfaToken, out PendingMfaChallenge? challenge)
    {
        if (!_mfaChallenges.TryRemove(mfaToken, out challenge))
        {
            return false;
        }

        return _timeProvider.GetUtcNow() <= challenge.ExpiresAtUtc;
    }

    /// <summary>
    /// [IssuePasskeyChallenge] Passkey（WebAuthn）認証用のランダムチャレンジを発行し、有効期限 60 秒で登録します。
    /// </summary>
    /// <returns>Base64Url エンコードされたチャレンジ文字列。</returns>
    /// <remarks>
    /// 注意点：発行されたチャレンジは 60 秒で期限切れとなります。
    /// </remarks>
    public string IssuePasskeyChallenge()
    {
        string challenge = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        _passkeyChallenges[challenge] = _timeProvider.GetUtcNow().AddSeconds(60);
        return challenge;
    }

    /// <summary>
    /// [TryConsumePasskeyChallenge] Passkey チャレンジを単一使用として消費し、有効期限内であるかを検証します。
    /// </summary>
    /// <param name="challenge">検証対象のチャレンジ文字列。</param>
    /// <returns>チャレンジが存在し有効期限内であれば true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：TryRemove により検証時にチャレンジは破棄されます。
    /// </remarks>
    public bool TryConsumePasskeyChallenge(string challenge)
    {
        return _passkeyChallenges.TryRemove(challenge, out DateTimeOffset exp)
            && _timeProvider.GetUtcNow() <= exp;
    }

    /// <summary>
    /// [CreateSession] 指定された管理者情報で新しい管理セッションを発行・登録します。
    /// </summary>
    /// <param name="adminUserId">管理者ユーザー ID。</param>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="role">管理者のロール名。</param>
    /// <returns>生成されたセッション情報（AdminSessionInfo）。</returns>
    /// <remarks>
    /// 注意点：32 バイトの暗号論的乱数からトークンを生成し、セッション辞書に登録します。
    /// </remarks>
    public AdminSessionInfo CreateSession(Guid adminUserId, string username, string role)
    {
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        DateTimeOffset now = _timeProvider.GetUtcNow();
        var entry = new SessionEntry(token, adminUserId, username, role, now);
        _sessions[token] = entry;
        return ToInfo(entry, now);
    }

    /// <summary>
    /// [TryValidateSession] セッショントークンの有効性とアイドルタイムアウトを検証し、有効であれば最終アクセス時刻を更新します。
    /// </summary>
    /// <param name="token">検証対象のセッショントークン。</param>
    /// <param name="session">有効な場合に出力されるセッション情報。無効または期限切れの場合は null。</param>
    /// <returns>セッションが有効であれば true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：アイドルタイムアウト超過時はセッション辞書から自動削除されます。有効時はスライディングウィンドウとして最終アクセス時刻が更新されます。
    /// </remarks>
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

    /// <summary>
    /// [RevokeSession] 指定されたセッショントークンをセッション辞書から削除して無効化します。
    /// </summary>
    /// <param name="token">無効化するセッショントークン（null または空白の場合は false を返却）。</param>
    /// <returns>該当セッションが存在し削除できた場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public bool RevokeSession(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        return _sessions.TryRemove(token, out _);
    }

    /// <summary>
    /// [ToInfo] 内部セッションエントリと現在時刻から公開用の AdminSessionInfo を生成します。
    /// </summary>
    /// <param name="entry">内部セッションエントリ。</param>
    /// <param name="now">現在の UTC 時刻。</param>
    /// <returns>生成された AdminSessionInfo。</returns>
    /// <remarks>
    /// 注意点：タイムアウトが 0（無期限）の場合、表示上の有効期限は現在時刻の 1 年後として算出されます。
    /// </remarks>
    private AdminSessionInfo ToInfo(SessionEntry entry, DateTimeOffset now)
    {
        int timeoutSec = Volatile.Read(ref _sessionTimeoutSeconds);
        DateTimeOffset expiresAt = timeoutSec > 0 ? now.AddSeconds(timeoutSec) : now.AddYears(1);
        return new AdminSessionInfo(entry.Token, entry.AdminUserId, entry.Username, entry.Role, expiresAt);
    }

    /// <summary>
    /// [HashApiToken] 生の API トークンまたはリカバリーコードを SHA-256 でハッシュ化し、小文字 16 進文字列として返します。
    /// </summary>
    /// <param name="rawToken">ハッシュ化対象の生トークン文字列。</param>
    /// <returns>小文字 16 進数形式の SHA-256 ハッシュ文字列。</returns>
    /// <remarks>
    /// 注意点：DB 保存時および照合時の両方でこの静的メソッドを使用します。
    /// </remarks>
    public static string HashApiToken(string rawToken)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexStringLower(hash);
    }
}
