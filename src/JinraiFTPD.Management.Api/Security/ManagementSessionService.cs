// ============================================================================
// ファイル名 : ManagementSessionService.cs
// 機能概要   : 管理 API のセッション・MFA/Passkey チャレンジ・ブートストラップトークン管理サービス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [AdminConcurrentSessionPolicies] 管理画面の多重ログイン制御モード定数および正規化・検証ヘルパーを提供します。
/// </summary>
public static class AdminConcurrentSessionPolicies
{
    /// <summary>複数端末・Web UI / Desktop での同時ログインを許可します（既定）。</summary>
    public const string Allow = "Allow";

    /// <summary>新規ログイン成功時に同一管理者の既存セッションをすべて強制切断します（後勝ち）。</summary>
    public const string SingleLatestWins = "SingleLatestWins";

    /// <summary>同一管理者に有効な既存セッションが存在する場合、新規ログインを 409 Conflict で拒否します（先勝ち）。</summary>
    public const string SingleFirstWins = "SingleFirstWins";

    /// <summary>
    /// [IsValid] 指定された文字列が有効な多重ログイン制御モードかどうかを判定します。
    /// </summary>
    /// <param name="value">検証するポリシー文字列。</param>
    /// <returns>有効なモード名（Allow / SingleLatestWins / SingleFirstWins）の場合は true。</returns>
    public static bool IsValid(string? value) =>
        value?.Trim() is Allow or SingleLatestWins or SingleFirstWins;

    /// <summary>
    /// [Normalize] ポリシー文字列を正規化し、未設定または不正値の場合は既定の <see cref="Allow"/> を返します。
    /// </summary>
    /// <param name="value">入力されたポリシー文字列。</param>
    /// <returns>正規化済みポリシー文字列。</returns>
    public static string Normalize(string? value) => value?.Trim() switch
    {
        SingleLatestWins => SingleLatestWins,
        SingleFirstWins => SingleFirstWins,
        _ => Allow,
    };
}

/// <summary>
/// [AdminSessionInfo] 認証済み管理者セッションの公開情報を保持するレコードです。
/// </summary>
public sealed record AdminSessionInfo(
    string Token,
    Guid AdminUserId,
    string Username,
    string Role,
    DateTimeOffset ExpiresAtUtc,
    string SessionId = "",
    string ClientType = "WebUI",
    string RemoteIpAddress = "127.0.0.1",
    DateTimeOffset CreatedAtUtc = default,
    DateTimeOffset LastAccessedAtUtc = default);

/// <summary>
/// [ActiveAdminSessionSummary] アクティブセッション一覧および強制ログアウト監査向けのマスク済みセッション情報レコードです（生トークン非公開）。
/// </summary>
public sealed record ActiveAdminSessionSummary(
    string SessionId,
    Guid AdminUserId,
    string Username,
    string Role,
    string ClientType,
    string RemoteIpAddress,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastAccessedAtUtc,
    bool IsCurrentSession);

/// <summary>
/// [SessionCreationResult] 多重ログイン制御ポリシー適用後のセッション発行結果を表します。
/// </summary>
/// <param name="Succeeded">セッション発行に成功した場合は true、先勝ち競合で拒否された場合は false。</param>
/// <param name="Session">成功時に発行されたセッション情報。</param>
/// <param name="RevokedSessions">後勝ちポリシーにより自動切断された既存セッション一覧。</param>
/// <param name="ConflictMessage">競合拒否時の日本語エラーメッセージ。</param>
public sealed record SessionCreationResult(
    bool Succeeded,
    AdminSessionInfo? Session,
    IReadOnlyList<ActiveAdminSessionSummary> RevokedSessions,
    string? ConflictMessage);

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
    public const string ClientTypeHeaderName = "X-Jinrai-Client";

    /// <summary>
    /// [SessionEntry] メモリ上に保持される内部セッションエントリです。
    /// </summary>
    /// <param name="token">生のセッショントークン（一覧 API へは公開しません）。</param>
    /// <param name="sessionId">トークンの SHA-256 先頭から生成したマスク済み表示・指定用セッション ID。</param>
    /// <param name="adminUserId">管理者ユーザー ID。</param>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="role">ロール名。</param>
    /// <param name="clientType">クライアント種別（WebUI / Desktop）。</param>
    /// <param name="remoteIpAddress">ログイン時接続元 IP アドレス。</param>
    /// <param name="createdAtUtc">セッション作成日時（UTC）。</param>
    /// <remarks>
    /// 注意点：LastAccessedTicks は Interlocked によりスレッドセーフに更新されます。
    /// </remarks>
    private sealed class SessionEntry(
        string token,
        string sessionId,
        Guid adminUserId,
        string username,
        string role,
        string clientType,
        string remoteIpAddress,
        DateTimeOffset createdAtUtc)
    {
        public string Token { get; } = token;
        public string SessionId { get; } = sessionId;
        public Guid AdminUserId { get; } = adminUserId;
        public string Username { get; } = username;
        public string Role { get; } = role;
        public string ClientType { get; } = clientType;
        public string RemoteIpAddress { get; } = remoteIpAddress;
        public DateTimeOffset CreatedAtUtc { get; } = createdAtUtc;
        public long LastAccessedTicks = createdAtUtc.UtcTicks;
    }

    private readonly ConcurrentDictionary<string, SessionEntry> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingMfaChallenge> _mfaChallenges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _passkeyChallenges = new(StringComparer.Ordinal);
    private readonly Lock _sessionPolicyLock = new();
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private int _sessionTimeoutSeconds;
    private string _concurrentSessionPolicy = AdminConcurrentSessionPolicies.Allow;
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
    /// [ConcurrentSessionPolicy] 現在の管理画面多重ログイン制御ポリシー（Allow / SingleLatestWins / SingleFirstWins）を取得します。
    /// </summary>
    public string ConcurrentSessionPolicy => Volatile.Read(ref _concurrentSessionPolicy);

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
    /// [ConfigureConcurrentSessionPolicy] 管理画面の多重ログイン制御ポリシーを構成します。
    /// </summary>
    /// <param name="policy">設定するポリシー（Allow / SingleLatestWins / SingleFirstWins）。未指定・不正値は Allow。</param>
    public void ConfigureConcurrentSessionPolicy(string? policy)
    {
        Volatile.Write(ref _concurrentSessionPolicy, AdminConcurrentSessionPolicies.Normalize(policy));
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
    /// [CreateSession] 指定された管理者情報で新しい管理セッションを発行・登録します（ポリシーに関わらず直接生成する互換メソッド）。
    /// </summary>
    /// <param name="adminUserId">管理者ユーザー ID。</param>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="role">管理者のロール名。</param>
    /// <returns>生成されたセッション情報（AdminSessionInfo）。</returns>
    /// <remarks>
    /// 注意点：テストや単発発行互換用のオーバーロードです。API ログインフローでは <see cref="TryCreateSession"/> を使用してください。
    /// </remarks>
    public AdminSessionInfo CreateSession(Guid adminUserId, string username, string role)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_sessionPolicyLock)
        {
            CleanupExpiredSessionsLocked(now);
            SessionEntry entry = CreateAndStoreEntryLocked(adminUserId, username, role, "WebUI", "127.0.0.1", now);
            return ToInfo(entry, now);
        }
    }

    /// <summary>
    /// [HasActiveSessionForAdmin] 期限切れセッションをクリーンアップした上で、指定管理者の有効な既存セッションが存在するか判定します。
    /// </summary>
    /// <param name="adminUserId">対象管理者ユーザー ID。</param>
    /// <returns>タイムアウト未超過のセッションが存在する場合は true。</returns>
    public bool HasActiveSessionForAdmin(Guid adminUserId)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_sessionPolicyLock)
        {
            CleanupExpiredSessionsLocked(now);
            return _sessions.Values.Any(e => e.AdminUserId == adminUserId);
        }
    }

    /// <summary>
    /// [TryCreateSession] 現在の多重ログイン制御ポリシーを評価して新しい管理セッションを発行します。
    /// </summary>
    /// <param name="adminUserId">管理者ユーザー ID。</param>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="role">管理者ロール名。</param>
    /// <param name="clientType">クライアント種別（WebUI / Desktop）。</param>
    /// <param name="remoteIpAddress">接続元クライアント IP アドレス。</param>
    /// <returns>発行成否・セッション・後勝ちで無効化された旧セッション一覧を含む <see cref="SessionCreationResult"/>。</returns>
    public SessionCreationResult TryCreateSession(
        Guid adminUserId,
        string username,
        string role,
        string clientType = "WebUI",
        string remoteIpAddress = "127.0.0.1")
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string normalizedClient = string.Equals(clientType, "Desktop", StringComparison.OrdinalIgnoreCase)
            ? "Desktop"
            : "WebUI";
        string normalizedIp = string.IsNullOrWhiteSpace(remoteIpAddress) ? "127.0.0.1" : remoteIpAddress.Trim();

        lock (_sessionPolicyLock)
        {
            CleanupExpiredSessionsLocked(now);
            string policy = Volatile.Read(ref _concurrentSessionPolicy);

            if (policy == AdminConcurrentSessionPolicies.SingleFirstWins
                && _sessions.Values.Any(e => e.AdminUserId == adminUserId))
            {
                return new SessionCreationResult(
                    Succeeded: false,
                    Session: null,
                    RevokedSessions: [],
                    ConflictMessage: "このアカウントはすでに別の端末でログイン中です。");
            }

            var revoked = new List<ActiveAdminSessionSummary>();
            if (policy == AdminConcurrentSessionPolicies.SingleLatestWins)
            {
                foreach (SessionEntry existing in _sessions.Values.Where(e => e.AdminUserId == adminUserId).ToArray())
                {
                    if (_sessions.TryRemove(existing.Token, out _))
                    {
                        revoked.Add(ToSummary(existing, isCurrentSession: false));
                    }
                }
            }

            SessionEntry created = CreateAndStoreEntryLocked(
                adminUserId,
                username,
                role,
                normalizedClient,
                normalizedIp,
                now);

            return new SessionCreationResult(
                Succeeded: true,
                Session: ToInfo(created, now),
                RevokedSessions: revoked,
                ConflictMessage: null);
        }
    }

    /// <summary>
    /// [CleanupExpiredSessions] アイドルタイムアウトを超過したセッションをすべてインメモリ辞書から削除します。
    /// </summary>
    /// <returns>削除されたセッション件数。</returns>
    public int CleanupExpiredSessions()
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_sessionPolicyLock)
        {
            return CleanupExpiredSessionsLocked(now);
        }
    }

    /// <summary>
    /// [GetActiveSessions] タイムアウト超過済みセッションを掃除した上で、権限に応じたアクティブセッション一覧（生トークン非公開）を返却します。
    /// </summary>
    /// <param name="requesterAdminId">参照元の管理者ユーザー ID。</param>
    /// <param name="isSuperAdmin">参照元が SuperAdmin（全管理者のセッション閲覧可）かどうか。</param>
    /// <param name="currentSessionToken">現在のリクエスト自身の生セッショントークン（isCurrentSession 判定用）。</param>
    /// <returns>マスク済みセッション情報一覧（最終アクセス日時降順）。</returns>
    public IReadOnlyList<ActiveAdminSessionSummary> GetActiveSessions(
        Guid requesterAdminId,
        bool isSuperAdmin,
        string? currentSessionToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_sessionPolicyLock)
        {
            CleanupExpiredSessionsLocked(now);

            return _sessions.Values
                .Where(e => isSuperAdmin || e.AdminUserId == requesterAdminId)
                .Select(e => ToSummary(
                    e,
                    isCurrentSession: !string.IsNullOrEmpty(currentSessionToken)
                        && string.Equals(e.Token, currentSessionToken, StringComparison.Ordinal)))
                .OrderByDescending(s => s.IsCurrentSession)
                .ThenByDescending(s => s.LastAccessedAtUtc)
                .ToArray();
        }
    }

    /// <summary>
    /// [RevokeSessionById] 表示用セッション ID を指定してセッションを強制ログアウト（削除）します。
    /// </summary>
    /// <param name="sessionId">対象セッションのマスク済み ID。</param>
    /// <param name="requesterAdminId">操作を実行する管理者ユーザー ID。</param>
    /// <param name="isSuperAdmin">操作者が SuperAdmin かどうか。</param>
    /// <param name="revokedSession">削除に成功した場合に出力される対象セッション情報。</param>
    /// <param name="forbidden">権限不足（他者のセッションを指定）で拒否された場合は true。</param>
    /// <returns>削除に成功した場合は true。未存在または権限不足時は false。</returns>
    public bool RevokeSessionById(
        string sessionId,
        Guid requesterAdminId,
        bool isSuperAdmin,
        out ActiveAdminSessionSummary? revokedSession,
        out bool forbidden)
    {
        revokedSession = null;
        forbidden = false;
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        string trimmedId = sessionId.Trim();
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_sessionPolicyLock)
        {
            CleanupExpiredSessionsLocked(now);
            SessionEntry? target = _sessions.Values.FirstOrDefault(e => string.Equals(e.SessionId, trimmedId, StringComparison.Ordinal));
            if (target is null)
            {
                return false;
            }

            if (!isSuperAdmin && target.AdminUserId != requesterAdminId)
            {
                forbidden = true;
                return false;
            }

            if (!_sessions.TryRemove(target.Token, out _))
            {
                return false;
            }

            revokedSession = ToSummary(target, isCurrentSession: false);
            return true;
        }
    }

    /// <summary>
    /// [RevokeOtherSessions] 現在のセッション以外のアクティブセッションを一括強制ログアウトします。
    /// </summary>
    /// <param name="requesterAdminId">操作を実行する管理者ユーザー ID。</param>
    /// <param name="isSuperAdmin">SuperAdmin の場合は自分以外の全管理者の全セッションも対象、それ以外は自分の他端末セッションのみ対象。</param>
    /// <param name="currentSessionToken">維持する現在リクエストのセッショントークン。</param>
    /// <returns>強制ログアウトされたセッション情報の一覧。</returns>
    public IReadOnlyList<ActiveAdminSessionSummary> RevokeOtherSessions(
        Guid requesterAdminId,
        bool isSuperAdmin,
        string? currentSessionToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_sessionPolicyLock)
        {
            CleanupExpiredSessionsLocked(now);

            var revoked = new List<ActiveAdminSessionSummary>();
            foreach (SessionEntry entry in _sessions.Values.ToArray())
            {
                if (!string.IsNullOrEmpty(currentSessionToken)
                    && string.Equals(entry.Token, currentSessionToken, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!isSuperAdmin && entry.AdminUserId != requesterAdminId)
                {
                    continue;
                }

                if (_sessions.TryRemove(entry.Token, out _))
                {
                    revoked.Add(ToSummary(entry, isCurrentSession: false));
                }
            }

            return revoked;
        }
    }

    /// <summary>
    /// [RevokeSessionsByAdminUserId] 指定した管理者ユーザーに紐づくアクティブセッションを強制失効させます。
    /// </summary>
    /// <param name="adminUserId">セッションを失効させる対象管理者ユーザー ID。</param>
    /// <param name="preserveSessionToken">維持する現在リクエストのセッショントークン（省略時は全セッションを失効）。</param>
    /// <returns>失効されたセッション情報一覧。</returns>
    public IReadOnlyList<ActiveAdminSessionSummary> RevokeSessionsByAdminUserId(
        Guid adminUserId,
        string? preserveSessionToken = null)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        lock (_sessionPolicyLock)
        {
            CleanupExpiredSessionsLocked(now);

            var revoked = new List<ActiveAdminSessionSummary>();
            foreach (SessionEntry entry in _sessions.Values.ToArray())
            {
                if (entry.AdminUserId != adminUserId)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(preserveSessionToken)
                    && string.Equals(entry.Token, preserveSessionToken, StringComparison.Ordinal))
                {
                    continue;
                }

                if (_sessions.TryRemove(entry.Token, out _))
                {
                    revoked.Add(ToSummary(entry, isCurrentSession: false));
                }
            }

            return revoked;
        }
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
    /// [CreateAndStoreEntryLocked] ロック保持下で新しいセッショントークンと表示用マスク ID を生成し辞書へ格納します。
    /// </summary>
    /// <param name="adminUserId">管理者ユーザー ID。</param>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="role">ロール名。</param>
    /// <param name="clientType">クライアント種別（WebUI / Desktop）。</param>
    /// <param name="remoteIpAddress">接続元 IP アドレス。</param>
    /// <param name="now">現在の UTC 時刻。</param>
    /// <returns>格納された内部セッションエントリ。</returns>
    private SessionEntry CreateAndStoreEntryLocked(
        Guid adminUserId,
        string username,
        string role,
        string clientType,
        string remoteIpAddress,
        DateTimeOffset now)
    {
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        string displayId = ComputeDisplaySessionId(token);
        var entry = new SessionEntry(token, displayId, adminUserId, username, role, clientType, remoteIpAddress, now);
        _sessions[token] = entry;
        return entry;
    }

    /// <summary>
    /// [CleanupExpiredSessionsLocked] ロック保持下でアイドルタイムアウトを超過したエントリを辞書から削除します。
    /// </summary>
    /// <param name="now">現在の UTC 時刻。</param>
    /// <returns>削除した件数。</returns>
    private int CleanupExpiredSessionsLocked(DateTimeOffset now)
    {
        int timeoutSec = Volatile.Read(ref _sessionTimeoutSeconds);
        if (timeoutSec <= 0)
        {
            return 0;
        }

        TimeSpan timeout = TimeSpan.FromSeconds(timeoutSec);
        int removed = 0;
        foreach (KeyValuePair<string, SessionEntry> kvp in _sessions)
        {
            var lastAccessed = new DateTimeOffset(Interlocked.Read(ref kvp.Value.LastAccessedTicks), TimeSpan.Zero);
            if ((now - lastAccessed) > timeout && _sessions.TryRemove(kvp.Key, out _))
            {
                removed++;
            }
        }

        return removed;
    }

    /// <summary>
    /// [ComputeDisplaySessionId] 生のセッショントークンから非可逆ハッシュ済みの表示用短縮セッション ID を生成します。
    /// </summary>
    /// <param name="rawToken">生のセッショントークン。</param>
    /// <returns><c>sess_</c> プレフィックス付きの 16 文字 16 進ハッシュ ID。</returns>
    internal static string ComputeDisplaySessionId(string rawToken)
    {
        string fullHash = HashApiToken(rawToken);
        return $"sess_{fullHash[..16]}";
    }

    /// <summary>
    /// [ToSummary] 内部セッションエントリから一覧表示用のマスク済み <see cref="ActiveAdminSessionSummary"/> を生成します。
    /// </summary>
    /// <param name="entry">内部セッションエントリ。</param>
    /// <param name="isCurrentSession">現在リクエストのセッションと一致する場合は true。</param>
    /// <returns>生成されたサマリレコード。</returns>
    private static ActiveAdminSessionSummary ToSummary(SessionEntry entry, bool isCurrentSession)
    {
        var lastAccessed = new DateTimeOffset(Interlocked.Read(ref entry.LastAccessedTicks), TimeSpan.Zero);
        return new ActiveAdminSessionSummary(
            entry.SessionId,
            entry.AdminUserId,
            entry.Username,
            entry.Role,
            entry.ClientType,
            entry.RemoteIpAddress,
            entry.CreatedAtUtc,
            lastAccessed,
            isCurrentSession);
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
        var lastAccessed = new DateTimeOffset(Interlocked.Read(ref entry.LastAccessedTicks), TimeSpan.Zero);
        return new AdminSessionInfo(
            entry.Token,
            entry.AdminUserId,
            entry.Username,
            entry.Role,
            expiresAt,
            entry.SessionId,
            entry.ClientType,
            entry.RemoteIpAddress,
            entry.CreatedAtUtc,
            lastAccessed);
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
