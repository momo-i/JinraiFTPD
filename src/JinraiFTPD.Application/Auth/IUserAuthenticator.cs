// ============================================================================
// ファイル名 : IUserAuthenticator.cs
// 機能概要   : ユーザー認証および転送量統計記録のインターフェースを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-27
// ============================================================================

using JinraiFTPD.Core;

namespace JinraiFTPD.Application.Auth;

/// <summary>
/// 認証に成功したユーザーの基本情報・権限属性・転送統計を表すレコード。
/// </summary>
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
    int DownloadSpeedLimitKbps = 0,
    string AuthProviderId = "local",
    int MaxConcurrentConnections = 0,
    IReadOnlyDictionary<Guid, int>? GroupMaxConcurrentConnections = null);

/// <summary>
/// ユーザー資格情報の認証を行う認証プロバイダーインターフェース。
/// </summary>
public interface IUserAuthenticator
{
    /// <summary>
    /// [AuthenticateAsync] ユーザー名とパスワードを用いて認証を非同期で実行します。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="password">平文パスワード。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>認証成功時はユーザー情報を含む <see cref="VfsResult{T}"/>、失敗時はエラーコード付きの結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        CancellationToken ct = default);

    /// <summary>
    /// [AuthenticateAsync] クライアント IP アドレスを考慮してユーザー認証を非同期で実行します。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="password">平文パスワード。</param>
    /// <param name="clientIp">接続元クライアント IP アドレス（省略または null 可）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>認証成功時はユーザー情報を含む <see cref="VfsResult{T}"/>、失敗時はエラーコード付きの結果。</returns>
    /// <remarks>
    /// 注意点：既定実装では <paramref name="clientIp"/> を無視してオーバーロードメソッドへ委譲します。<paramref name="clientIp"/> は null を許容します。
    /// </remarks>
    Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, ct);

    /// <summary>
    /// [AuthenticateAsync] クライアント IP アドレスおよび TLS 暗号化有無を考慮してユーザー認証を非同期で実行します。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="password">平文パスワード。</param>
    /// <param name="clientIp">接続元クライアント IP アドレス（省略または null 可）。</param>
    /// <param name="isTlsEncrypted">制御接続が TLS で保護されている場合は <see langword="true"/>。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>認証成功時はユーザー情報を含む <see cref="VfsResult{T}"/>、失敗時はエラーコード付きの結果。</returns>
    /// <remarks>
    /// 注意点：既定実装では <paramref name="isTlsEncrypted"/> を無視して 3 引数オーバーロードへ委譲します。
    /// </remarks>
    Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        bool isTlsEncrypted,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, clientIp, ct);

    /// <summary>
    /// [AuthenticateAsync] 鍵交換アルゴリズム情報を含めてユーザー認証を非同期で実行します。
    /// </summary>
    Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        bool isTlsEncrypted,
        string? keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, clientIp, isTlsEncrypted, ct);

    /// <summary>
    /// [AuthenticatePublicKeyAsync] SFTP 等の SSH 公開鍵認証を非同期で実行します。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="publicKeyBlob">SSH wire format の公開鍵バイト列。</param>
    /// <param name="algorithm">クライアント申告のアルゴリズム名（任意）。</param>
    /// <param name="clientIp">接続元クライアント IP アドレス（任意）。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>認証成功時はユーザー情報を含む <see cref="VfsResult{T}"/>、失敗時はエラーコード付きの結果。</returns>
    Task<VfsResult<AuthenticatedUser>> AuthenticatePublicKeyAsync(
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string? clientIp,
        CancellationToken ct = default) =>
        Task.FromResult(VfsResult<AuthenticatedUser>.Failure(
            ErrorCode.AuthInvalidCredentials,
            "Public key authentication is not supported."));

    /// <summary>
    /// [AuthenticatePublicKeyAsync] SSH KEX アルゴリズム情報を含めて公開鍵認証を非同期で実行します。
    /// </summary>
    Task<VfsResult<AuthenticatedUser>> AuthenticatePublicKeyAsync(
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string? clientIp,
        string? keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct = default) =>
        AuthenticatePublicKeyAsync(username, publicKeyBlob, algorithm, clientIp, ct);
}

/// <summary>
/// ユーザーごとの累計アップロード／ダウンロード転送バイト数を記録するインターフェース。
/// </summary>
public interface IUserTransferStatsRecorder
{
    /// <summary>
    /// [RecordUploadAsync] 指定ユーザーの累計アップロードバイト数を非同期で加算記録します。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="bytes">加算するアップロードバイト数。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>非同期記録処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task RecordUploadAsync(Guid userId, long bytes, CancellationToken ct = default);

    /// <summary>
    /// [RecordDownloadAsync] 指定ユーザーの累計ダウンロードバイト数を非同期で加算記録します。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="bytes">加算するダウンロードバイト数。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>非同期記録処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task RecordDownloadAsync(Guid userId, long bytes, CancellationToken ct = default);
}

