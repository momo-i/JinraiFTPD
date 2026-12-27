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
    string Protocol = "FTPS");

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
public sealed class InMemorySessionManager(
    IUserAuthenticator authenticator,
    TimeProvider? timeProvider = null,
    TimeSpan? sessionLifetime = null) : ISessionManager
{
    private readonly ConcurrentDictionary<string, ActiveSession> _sessions = new(StringComparer.Ordinal);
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

        VfsResult<AuthenticatedUser> authResult = await authenticator.AuthenticateAsync(username, password, clientIp, isTls, ct);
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
            user.DownloadedBytes,
            string.IsNullOrWhiteSpace(user.AuthProviderId) ? "local" : user.AuthProviderId,
            NormalizeProtocol(protocol, isTls));

        _sessions[token] = session;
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
    public async Task<VfsResult<ActiveSession>> AuthenticatePublicKeyAsync(
        string engineId,
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string clientIp,
        uint clientPort,
        string protocol = "SFTP",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(engineId))
        {
            return VfsResult<ActiveSession>.Failure(ErrorCode.AccessDenied, "Engine ID is required.");
        }

        VfsResult<AuthenticatedUser> authResult = await authenticator.AuthenticatePublicKeyAsync(
            username,
            publicKeyBlob,
            algorithm,
            clientIp,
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
            NormalizeProtocol(protocol, isTls: true));

        _sessions[token] = session;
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
}

