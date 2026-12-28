// ============================================================================
// ファイル名 : SessionManager.cs
// 機能概要   : FTP/FTPS セッションの認証・検証・失効管理を行うコンポーネントを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-27
// ============================================================================

using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using JinraiFTPD.Core;

namespace JinraiFTPD.Application.Auth;

/// <summary>
/// 認証済みアクティブセッションの状態と属性を保持するレコード。
/// </summary>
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
    long InitialDownloadedBytes = 0,
    string AuthProviderId = "local",
    string Protocol = "FTPS",
    string KeyExchangeAlgorithm = "",
    bool IsPostQuantumKeyExchange = false);

/// <summary>
/// [ConcurrentLimitCheckResult] ユーザーおよびグループ単位の同時接続上限評価結果を表します。
/// </summary>
/// <param name="IsAllowed">接続を許可する場合は <see langword="true"/>。</param>
/// <param name="Scope">拒否時の超過スコープ(<c>User</c> または <c>Group</c>)。</param>
/// <param name="GroupId">グループ超過時の対象グループ ID。</param>
/// <param name="ConfiguredLimit">超過した上限設定値。</param>
/// <param name="ActiveCount">評価時点のアクティブセッション数。</param>
public sealed record ConcurrentLimitCheckResult(
    bool IsAllowed,
    string? Scope = null,
    Guid? GroupId = null,
    int ConfiguredLimit = 0,
    int ActiveCount = 0);

/// <summary>
/// [IConcurrentLimitDenialRecorder] セッション登録時の同時接続上限超過拒否を監査ログ・テレメトリへ記録する契約です。
/// </summary>
public interface IConcurrentLimitDenialRecorder
{
    /// <summary>
    /// [RecordConcurrentLimitDeniedAsync] 同時接続上限超過によるログイン拒否を記録します。
    /// </summary>
    /// <param name="user">認証済みユーザー情報。</param>
    /// <param name="clientIp">接続元クライアント IP。</param>
    /// <param name="protocol">プロトコル名(FTPS / FTP / SFTP)。</param>
    /// <param name="checkResult">上限超過チェック結果。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期記録完了タスク。</returns>
    Task RecordConcurrentLimitDeniedAsync(
        AuthenticatedUser user,
        string clientIp,
        string protocol,
        ConcurrentLimitCheckResult checkResult,
        CancellationToken ct = default);
}

/// <summary>
/// [ActiveSessionStore] アクティブセッション辞書とユーザー/グループ別同時接続上限のアトミック検証・登録を共有するスレッドセーフストアです。
/// </summary>
public sealed class ActiveSessionStore
{
    private readonly ConcurrentDictionary<string, ActiveSession> _sessions = new(StringComparer.Ordinal);
    private readonly object _limitLock = new();

    /// <summary>内部のアクティブセッション辞書を取得します。</summary>
    internal ConcurrentDictionary<string, ActiveSession> Sessions => _sessions;

    /// <summary>
    /// [CheckConcurrentLimits] 期限切れセッションを整理したうえで、ユーザーおよび全所属グループの同時接続上限を検証します。
    /// </summary>
    /// <param name="userId">対象ユーザー ID。</param>
    /// <param name="userMaxConcurrentConnections">ユーザー個別上限(0 は無制限)。</param>
    /// <param name="groupMaxConcurrentConnections">所属グループ ID と上限値のマップ(0 以下は無制限)。</param>
    /// <param name="now">現在時刻(UTC)。</param>
    /// <returns>上限評価結果。</returns>
    public ConcurrentLimitCheckResult CheckConcurrentLimits(
        Guid userId,
        int userMaxConcurrentConnections,
        IReadOnlyDictionary<Guid, int>? groupMaxConcurrentConnections,
        DateTimeOffset now)
    {
        lock (_limitLock)
        {
            PurgeExpiredNoLock(now);
            return CheckConcurrentLimitsNoLock(userId, userMaxConcurrentConnections, groupMaxConcurrentConnections);
        }
    }

    /// <summary>
    /// [TryRegisterSession] 同時接続上限検証とセッション辞書登録を単一ロック内でアトミックに実行します。
    /// </summary>
    /// <param name="user">認証済みユーザー情報。</param>
    /// <param name="session">登録対象のセッション。</param>
    /// <param name="now">現在時刻(UTC)。</param>
    /// <param name="limitCheck">上限評価結果。</param>
    /// <returns>登録成功時は <see langword="true"/>、上限超過時は <see langword="false"/>。</returns>
    public bool TryRegisterSession(
        AuthenticatedUser user,
        ActiveSession session,
        DateTimeOffset now,
        out ConcurrentLimitCheckResult limitCheck)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(session);

        lock (_limitLock)
        {
            PurgeExpiredNoLock(now);
            limitCheck = CheckConcurrentLimitsNoLock(
                user.UserId,
                user.MaxConcurrentConnections,
                user.GroupMaxConcurrentConnections);
            if (!limitCheck.IsAllowed)
            {
                return false;
            }

            _sessions[session.SessionToken] = session;
            return true;
        }
    }

    /// <summary>
    /// [GetActiveSessionCountByUser] 指定ユーザーの現在有効なセッション合計数(全プロトコル合算)を返します。
    /// </summary>
    /// <param name="userId">対象ユーザー ID。</param>
    /// <param name="now">現在時刻(UTC)。</param>
    /// <returns>有効セッション数。</returns>
    public int GetActiveSessionCountByUser(Guid userId, DateTimeOffset now)
    {
        lock (_limitLock)
        {
            PurgeExpiredNoLock(now);
            int count = 0;
            foreach (ActiveSession s in _sessions.Values)
            {
                if (s.UserId == userId)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>
    /// [GetActiveSessionCountByGroup] 指定グループに所属する全ユーザーの現在有効なセッション合計数(全プロトコル合算)を返します。
    /// </summary>
    /// <param name="groupId">対象グループ ID。</param>
    /// <param name="now">現在時刻(UTC)。</param>
    /// <returns>有効セッション数。</returns>
    public int GetActiveSessionCountByGroup(Guid groupId, DateTimeOffset now)
    {
        lock (_limitLock)
        {
            PurgeExpiredNoLock(now);
            int count = 0;
            foreach (ActiveSession s in _sessions.Values)
            {
                if (ContainsGroupId(s.GroupIds, groupId))
                {
                    count++;
                }
            }

            return count;
        }
    }

    private void PurgeExpiredNoLock(DateTimeOffset now)
    {
        foreach (KeyValuePair<string, ActiveSession> kvp in _sessions)
        {
            if (now >= kvp.Value.ExpiresAtUtc)
            {
                _sessions.TryRemove(kvp.Key, out _);
            }
        }
    }

    private ConcurrentLimitCheckResult CheckConcurrentLimitsNoLock(
        Guid userId,
        int userMaxConcurrentConnections,
        IReadOnlyDictionary<Guid, int>? groupMaxConcurrentConnections)
    {
        if (userMaxConcurrentConnections > 0)
        {
            int userActive = 0;
            foreach (ActiveSession s in _sessions.Values)
            {
                if (s.UserId == userId)
                {
                    userActive++;
                }
            }

            if (userActive >= userMaxConcurrentConnections)
            {
                return new ConcurrentLimitCheckResult(false, "User", null, userMaxConcurrentConnections, userActive);
            }
        }

        if (groupMaxConcurrentConnections is { Count: > 0 })
        {
            foreach (KeyValuePair<Guid, int> kvp in groupMaxConcurrentConnections)
            {
                if (kvp.Value <= 0)
                {
                    continue;
                }

                Guid groupId = kvp.Key;
                int groupActive = 0;
                foreach (ActiveSession s in _sessions.Values)
                {
                    if (ContainsGroupId(s.GroupIds, groupId))
                    {
                        groupActive++;
                    }
                }

                if (groupActive >= kvp.Value)
                {
                    return new ConcurrentLimitCheckResult(false, "Group", groupId, kvp.Value, groupActive);
                }
            }
        }

        return new ConcurrentLimitCheckResult(true);
    }

    private static bool ContainsGroupId(IReadOnlyList<Guid>? groupIds, Guid target)
    {
        if (groupIds is null || groupIds.Count == 0)
        {
            return false;
        }

        for (int i = 0; i < groupIds.Count; i++)
        {
            if (groupIds[i] == target)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// クライアントセッションの発行・検証・終了・強制切断を管理するインターフェース。
/// </summary>
public interface ISessionManager
{
    /// <summary>
    /// [AuthenticateAsync] クライアントの認証を実行し、成功時に新しいセッションを発行します。
    /// </summary>
    /// <param name="engineId">認証を要求した FTP エンジンの識別子。</param>
    /// <param name="username">ユーザー名。</param>
    /// <param name="password">パスワード。</param>
    /// <param name="clientIp">クライアントの IP アドレス。</param>
    /// <param name="clientPort">クライアントの接続ポート番号。</param>
    /// <param name="isTls">TLS 保護された接続かどうか。</param>
    /// <param name="protocol">使用プロトコル名（FTP / FTPS など）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>発行された <see cref="ActiveSession"/> を含む処理結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult<ActiveSession>> AuthenticateAsync(
        string engineId,
        string username,
        string password,
        string clientIp,
        uint clientPort,
        bool isTls,
        string protocol,
        CancellationToken ct = default);

    /// <summary>
    /// [AuthenticateAsync] 鍵交換アルゴリズム情報を含めてユーザー認証を実行し、成功時に新しいセッションを発行します。
    /// </summary>
    Task<VfsResult<ActiveSession>> AuthenticateAsync(
        string engineId,
        string username,
        string password,
        string clientIp,
        uint clientPort,
        bool isTls,
        string protocol,
        string keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct = default) =>
        AuthenticateAsync(engineId, username, password, clientIp, clientPort, isTls, protocol, ct);

    /// <summary>
    /// [AuthenticatePublicKeyAsync] SSH 公開鍵認証を実行し、成功時に新しいセッションを発行します。
    /// </summary>
    /// <param name="engineId">認証を要求したエンジンの識別子。</param>
    /// <param name="username">ユーザー名。</param>
    /// <param name="publicKeyBlob">SSH wire format の公開鍵バイト列。</param>
    /// <param name="algorithm">クライアント申告のアルゴリズム名（任意）。</param>
    /// <param name="clientIp">クライアントの IP アドレス。</param>
    /// <param name="clientPort">クライアントの接続ポート番号。</param>
    /// <param name="protocol">使用プロトコル名（既定: <c>SFTP</c>）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>発行された <see cref="ActiveSession"/> を含む処理結果。</returns>
    Task<VfsResult<ActiveSession>> AuthenticatePublicKeyAsync(
        string engineId,
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string clientIp,
        uint clientPort,
        string protocol = "SFTP",
        CancellationToken ct = default) =>
        Task.FromResult(VfsResult<ActiveSession>.Failure(
            ErrorCode.AuthInvalidCredentials,
            "Public key authentication is not supported."));

    /// <summary>
    /// [AuthenticatePublicKeyAsync] SSH KEX アルゴリズム情報を含めて公開鍵認証を実行します。
    /// </summary>
    Task<VfsResult<ActiveSession>> AuthenticatePublicKeyAsync(
        string engineId,
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string clientIp,
        uint clientPort,
        string protocol,
        string keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct = default) =>
        AuthenticatePublicKeyAsync(engineId, username, publicKeyBlob, algorithm, clientIp, clientPort, protocol, ct);

    /// <summary>
    /// [ValidateSession] 指定されたエンジン ID とセッショントークンの有効性を検証します。
    /// </summary>
    /// <param name="engineId">検証対象のエンジン識別子。</param>
    /// <param name="sessionToken">検証対象のセッショントークン。</param>
    /// <returns>有効な場合は <see cref="ActiveSession"/> を含む成功結果、無効または期限切れの場合は失敗結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    VfsResult<ActiveSession> ValidateSession(string engineId, string sessionToken);

    /// <summary>
    /// [CloseSession] 指定されたエンジン ID に紐づくセッションを明示的に終了します。
    /// </summary>
    /// <param name="engineId">対象エンジンの識別子。</param>
    /// <param name="sessionToken">終了するセッショントークン。</param>
    /// <returns>終了処理の結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    VfsResult CloseSession(string engineId, string sessionToken);

    /// <summary>
    /// [RevokeEngineSessions] 指定されたエンジン ID に紐づくすべてのアクティブセッションを無効化します。
    /// </summary>
    /// <param name="engineId">対象エンジンの識別子。</param>
    /// <returns>無効化されたセッション数。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    int RevokeEngineSessions(string engineId);

    /// <summary>
    /// [GetActiveSessions] 現在有効なすべてのアクティブセッション一覧を取得します。
    /// </summary>
    /// <returns>アクティブセッションの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：既定実装では空のリストを返却します。
    /// </remarks>
    IReadOnlyList<ActiveSession> GetActiveSessions() => [];

    /// <summary>
    /// [CloseSessionByToken] セッショントークンを指定してセッションを削除・終了します。
    /// </summary>
    /// <param name="sessionToken">終了するセッショントークン。</param>
    /// <returns>削除されたセッション情報。該当セッションが存在しない場合は null。</returns>
    /// <remarks>
    /// 注意点：既定実装では常に null を返却します。
    /// </remarks>
    ActiveSession? CloseSessionByToken(string sessionToken) => null;

    /// <summary>
    /// [GetActiveSessionCountByUser] 指定ユーザーの現在有効なセッション合計数(全プロトコル合算)を返します。
    /// </summary>
    /// <param name="userId">対象ユーザー ID。</param>
    /// <returns>有効セッション数。</returns>
    int GetActiveSessionCountByUser(Guid userId) =>
        GetActiveSessions().Count(s => s.UserId == userId);

    /// <summary>
    /// [GetActiveSessionCountByGroup] 指定グループに所属する全ユーザーの現在有効なセッション合計数(全プロトコル合算)を返します。
    /// </summary>
    /// <param name="groupId">対象グループ ID。</param>
    /// <returns>有効セッション数。</returns>
    int GetActiveSessionCountByGroup(Guid groupId) =>
        GetActiveSessions().Count(s => s.GroupIds.Contains(groupId));
}

/// <summary>
/// 管理画面などからの要求により、対象セッションをエンジン側へ切断通知するためのインターフェース。
/// </summary>
public interface ISessionKickNotifier
{
    /// <summary>
    /// [DisconnectSessionAsync] 指定されたセッションの強制切断をエンジンへ非同期で通知します。
    /// </summary>
    /// <param name="engineId">セッションを保持するエンジンの識別子。</param>
    /// <param name="sessionToken">切断対象のセッショントークン。</param>
    /// <param name="reason">切断理由の説明文字列。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>切断通知が受理・実行された場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<bool> DisconnectSessionAsync(string engineId, string sessionToken, string reason, CancellationToken ct = default);
}

/// <summary>
/// <see cref="ConcurrentDictionary{TKey, TValue}"/> を用いてセッションをメモリ上で管理する <see cref="ISessionManager"/> 実装クラス。
/// </summary>
/// <param name="authenticator">ユーザー資格情報の検証に使用する認証プロバイダー。</param>
/// <param name="timeProvider">現在時刻の取得に使用するタイムプロバイダー（省略時はシステム時刻）。</param>
/// <param name="sessionLifetime">セッションの有効期限（省略時は 12 時間）。</param>
/// <param name="sessionStore">アクティブセッション共有ストア（省略時は内部生成）。</param>
/// <param name="limitDenialRecorder">同時接続上限超過時の監査記録サービス（省略可）。</param>
public sealed class InMemorySessionManager(
    IUserAuthenticator authenticator,
    TimeProvider? timeProvider = null,
    TimeSpan? sessionLifetime = null,
    ActiveSessionStore? sessionStore = null,
    IConcurrentLimitDenialRecorder? limitDenialRecorder = null) : ISessionManager
{
    private readonly ActiveSessionStore _store = sessionStore ?? new ActiveSessionStore();
    private ConcurrentDictionary<string, ActiveSession> _sessions => _store.Sessions;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly TimeSpan _sessionLifetime = sessionLifetime ?? TimeSpan.FromHours(12);

    /// <summary>
    /// [AuthenticateAsync] ユーザー認証を実行し、成功時に暗号学的に安全なランダムトークンを持つセッションを生成・登録します。
    /// </summary>
    /// <param name="engineId">認証を要求した FTP エンジンの識別子。</param>
    /// <param name="username">ユーザー名。</param>
    /// <param name="password">パスワード。</param>
    /// <param name="clientIp">クライアントの IP アドレス。</param>
    /// <param name="clientPort">クライアントの接続ポート番号。</param>
    /// <param name="isTls">TLS 保護された接続かどうか。</param>
    /// <param name="protocol">使用プロトコル名。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>生成された <see cref="ActiveSession"/> を含む成功結果、または失敗結果。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。<paramref name="engineId"/> が空白の場合は <see cref="ErrorCode.AccessDenied"/> を返します。
    /// </remarks>
    public Task<VfsResult<ActiveSession>> AuthenticateAsync(
        string engineId,
        string username,
        string password,
        string clientIp,
        uint clientPort,
        bool isTls,
        string protocol,
        CancellationToken ct = default) =>
        AuthenticateAsync(engineId, username, password, clientIp, clientPort, isTls, protocol, string.Empty, false, ct);

    /// <summary>
    /// [AuthenticateAsync] 鍵交換アルゴリズム情報を含めてユーザー認証を実行し、セッションを生成・登録します。
    /// </summary>
    public async Task<VfsResult<ActiveSession>> AuthenticateAsync(
        string engineId,
        string username,
        string password,
        string clientIp,
        uint clientPort,
        bool isTls,
        string protocol,
        string keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(engineId))
        {
            return VfsResult<ActiveSession>.Failure(ErrorCode.AccessDenied, "Engine ID is required.");
        }

        string normalizedKex = (keyExchangeAlgorithm ?? string.Empty).Trim();
        VfsResult<AuthenticatedUser> authResult = await authenticator.AuthenticateAsync(
            username,
            password,
            clientIp,
            isTls,
            normalizedKex,
            isPostQuantumKeyExchange,
            ct);
        if (!authResult.IsSuccess || authResult.Value is null)
        {
            return VfsResult<ActiveSession>.Failure(
                authResult.ErrorCode == ErrorCode.Unspecified ? ErrorCode.AuthInvalidCredentials : authResult.ErrorCode,
                authResult.DebugMessage);
        }

        AuthenticatedUser user = authResult.Value;
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset expiresAt = now.Add(_sessionLifetime);
        string normalizedProtocol = NormalizeProtocol(protocol, isTls);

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
            now,
            user.UserLevel,
            user.Memo,
            user.GroupNames,
            user.UploadedBytes,
            user.DownloadedBytes,
            string.IsNullOrWhiteSpace(user.AuthProviderId) ? "local" : user.AuthProviderId,
            normalizedProtocol,
            normalizedKex,
            isPostQuantumKeyExchange);

        if (!_store.TryRegisterSession(user, session, now, out ConcurrentLimitCheckResult limitCheck))
        {
            if (limitDenialRecorder is not null)
            {
                await limitDenialRecorder.RecordConcurrentLimitDeniedAsync(user, clientIp, normalizedProtocol, limitCheck, ct);
            }

            return VfsResult<ActiveSession>.Failure(ErrorCode.RateLimited, "Maximum concurrent connections limit reached.");
        }

        return VfsResult<ActiveSession>.Success(session);
    }

    /// <summary>
    /// [AuthenticatePublicKeyAsync] SSH 公開鍵認証を実行し、成功時に暗号学的に安全なランダムトークンを持つセッションを生成・登録します。
    /// </summary>
    /// <param name="engineId">認証を要求したエンジンの識別子。</param>
    /// <param name="username">ユーザー名。</param>
    /// <param name="publicKeyBlob">SSH wire format の公開鍵バイト列。</param>
    /// <param name="algorithm">クライアント申告のアルゴリズム名（任意）。</param>
    /// <param name="clientIp">クライアントの IP アドレス。</param>
    /// <param name="clientPort">クライアントの接続ポート番号。</param>
    /// <param name="protocol">使用プロトコル名（既定: <c>SFTP</c>）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>生成された <see cref="ActiveSession"/> を含む成功結果、または失敗結果。</returns>
    public Task<VfsResult<ActiveSession>> AuthenticatePublicKeyAsync(
        string engineId,
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string clientIp,
        uint clientPort,
        string protocol = "SFTP",
        CancellationToken ct = default) =>
        AuthenticatePublicKeyAsync(engineId, username, publicKeyBlob, algorithm, clientIp, clientPort, protocol, string.Empty, false, ct);

    /// <summary>
    /// [AuthenticatePublicKeyAsync] SSH KEX アルゴリズム情報を含めて公開鍵認証を実行し、セッションを生成・登録します。
    /// </summary>
    public async Task<VfsResult<ActiveSession>> AuthenticatePublicKeyAsync(
        string engineId,
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string clientIp,
        uint clientPort,
        string protocol,
        string keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(engineId))
        {
            return VfsResult<ActiveSession>.Failure(ErrorCode.AccessDenied, "Engine ID is required.");
        }

        string normalizedKex = (keyExchangeAlgorithm ?? string.Empty).Trim();
        VfsResult<AuthenticatedUser> authResult = await authenticator.AuthenticatePublicKeyAsync(
            username,
            publicKeyBlob,
            algorithm,
            clientIp,
            normalizedKex,
            isPostQuantumKeyExchange,
            ct);
        if (!authResult.IsSuccess || authResult.Value is null)
        {
            return VfsResult<ActiveSession>.Failure(
                authResult.ErrorCode == ErrorCode.Unspecified ? ErrorCode.AuthInvalidCredentials : authResult.ErrorCode,
                authResult.DebugMessage);
        }

        AuthenticatedUser user = authResult.Value;
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        DateTimeOffset now = _timeProvider.GetUtcNow();
        string normalizedProtocol = NormalizeProtocol(protocol, isTls: true);
        var session = new ActiveSession(
            token,
            engineId,
            user.UserId,
            user.Username,
            user.HomeVirtualPath,
            user.BandwidthLimitBps,
            user.GroupIds,
            now.Add(_sessionLifetime),
            clientIp,
            now,
            user.UserLevel,
            user.Memo,
            user.GroupNames,
            user.UploadedBytes,
            user.DownloadedBytes,
            string.IsNullOrWhiteSpace(user.AuthProviderId) ? "local" : user.AuthProviderId,
            normalizedProtocol,
            normalizedKex,
            isPostQuantumKeyExchange);

        if (!_store.TryRegisterSession(user, session, now, out ConcurrentLimitCheckResult limitCheck))
        {
            if (limitDenialRecorder is not null)
            {
                await limitDenialRecorder.RecordConcurrentLimitDeniedAsync(user, clientIp, normalizedProtocol, limitCheck, ct);
            }

            return VfsResult<ActiveSession>.Failure(ErrorCode.RateLimited, "Maximum concurrent connections limit reached.");
        }

        return VfsResult<ActiveSession>.Success(session);
    }

    /// <summary>
    /// [NormalizeProtocol] プロトコル表記を <c>SFTP</c> / <c>FTPS</c> / <c>FTP</c> の正規大文字形式へ統一します。
    /// </summary>
    private static string NormalizeProtocol(string? protocol, bool isTls)
    {
        if (string.IsNullOrWhiteSpace(protocol))
        {
            return isTls ? "FTPS" : "FTP";
        }

        string upper = protocol.Trim().ToUpperInvariant();
        if (upper.Contains("SFTP", StringComparison.Ordinal))
        {
            return "SFTP";
        }

        if (upper.Contains("FTPS", StringComparison.Ordinal) || isTls)
        {
            return "FTPS";
        }

        return "FTP";
    }

    /// <summary>
    /// [ValidateSession] セッショントークンの存在・エンジン ID の一致・有効期限を検証します。
    /// </summary>
    /// <param name="engineId">検証元のエンジン識別子。</param>
    /// <param name="sessionToken">検証対象のセッショントークン。</param>
    /// <returns>有効な場合は <see cref="ActiveSession"/> を含む成功結果、それ以外は失敗結果。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。期限切れを検出した場合は内部辞書から対象セッションを自動削除します。
    /// </remarks>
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

    /// <summary>
    /// [CloseSession] 指定されたエンジン ID に一致するセッションを辞書から削除します。
    /// </summary>
    /// <param name="engineId">対象エンジンの識別子。</param>
    /// <param name="sessionToken">終了するセッショントークン。</param>
    /// <returns>常に成功を示す <see cref="VfsResult.Success"/>。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。別エンジンのトークンが指定された場合は削除しません。
    /// </remarks>
    public VfsResult CloseSession(string engineId, string sessionToken)
    {
        if (_sessions.TryGetValue(sessionToken, out ActiveSession? session)
            && string.Equals(session.EngineId, engineId, StringComparison.Ordinal))
        {
            _sessions.TryRemove(sessionToken, out _);
        }

        return VfsResult.Success();
    }

    /// <summary>
    /// [RevokeEngineSessions] 指定されたエンジン ID に紐づく全セッションを一括削除します。
    /// </summary>
    /// <param name="engineId">対象エンジンの識別子。</param>
    /// <returns>削除されたセッション数。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。列挙と並行して他の操作が行われる可能性があります。
    /// </remarks>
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

    /// <summary>
    /// [GetActiveSessions] 期限切れセッションを掃除しつつ、現在有効なセッション一覧を取得します。
    /// </summary>
    /// <returns>有効な <see cref="ActiveSession"/> のリスト。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。呼び出し時に期限切れと判定されたセッションを辞書から除去する副作用があります。
    /// </remarks>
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

    /// <summary>
    /// [CloseSessionByToken] エンジン ID を問わず、指定されたトークンのセッションを強制削除します。
    /// </summary>
    /// <param name="sessionToken">削除対象のセッショントークン。</param>
    /// <returns>削除された <see cref="ActiveSession"/>。存在しない場合は null。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフ。管理 UI からのセッション強制切断時などに使用します。
    /// </remarks>
    public ActiveSession? CloseSessionByToken(string sessionToken)
    {
        return _sessions.TryRemove(sessionToken, out ActiveSession? removed) ? removed : null;
    }

    /// <summary>
    /// [GetActiveSessionCountByUser] 指定ユーザーの現在有効なセッション合計数(全プロトコル合算)を返します。
    /// </summary>
    /// <param name="userId">対象ユーザー ID。</param>
    /// <returns>有効セッション数。</returns>
    public int GetActiveSessionCountByUser(Guid userId) =>
        _store.GetActiveSessionCountByUser(userId, _timeProvider.GetUtcNow());

    /// <summary>
    /// [GetActiveSessionCountByGroup] 指定グループに所属する全ユーザーの現在有効なセッション合計数(全プロトコル合算)を返します。
    /// </summary>
    /// <param name="groupId">対象グループ ID。</param>
    /// <returns>有効セッション数。</returns>
    public int GetActiveSessionCountByGroup(Guid groupId) =>
        _store.GetActiveSessionCountByGroup(groupId, _timeProvider.GetUtcNow());
}

