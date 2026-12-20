// ============================================================================
// ファイル名 : FtpAuthResult.cs
// 機能概要   : 外部 FTP 認証プロバイダの評価結果とファクトリメソッドを定義するレコード
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

namespace JinraiFTPD.Contracts.Auth;

/// <summary>
/// [FtpAuthResult] 外部 <see cref="IFtpAuthProvider"/> による認証評価結果を表します。
/// </summary>
/// <param name="Status">認証ステータス。</param>
/// <param name="Identity">認証成功時の外部ユーザー識別情報（失敗・未検出時は <see langword="null"/>）。</param>
/// <param name="FailureReason">内部監査および診断ログ用の失敗理由（クライアント応答へ機密詳細を漏らさないこと）。</param>
public sealed record FtpAuthResult(
    FtpAuthStatus Status,
    FtpExternalIdentity? Identity = null,
    string? FailureReason = null)
{
    /// <summary>
    /// [Succeeded] 外部認証成功結果を生成します。
    /// </summary>
    /// <param name="identity">確定した外部ユーザー識別情報。</param>
    /// <returns><see cref="FtpAuthStatus.Succeeded"/> を表す結果。</returns>
    /// <remarks>
    /// 注意点：<paramref name="identity"/> が <see langword="null"/> の場合は <see cref="ArgumentNullException"/> を送出します。
    /// </remarks>
    public static FtpAuthResult Succeeded(FtpExternalIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return new FtpAuthResult(FtpAuthStatus.Succeeded, identity, FailureReason: null);
    }

    /// <summary>
    /// [UserNotFound] 対象プロバイダにユーザーが存在しないことを示す結果を生成します。
    /// </summary>
    /// <param name="failureReason">内部診断用の補足メッセージ（任意）。</param>
    /// <returns><see cref="FtpAuthStatus.UserNotFound"/> を表す結果。</returns>
    public static FtpAuthResult UserNotFound(string? failureReason = null) =>
        new(FtpAuthStatus.UserNotFound, Identity: null, failureReason);

    /// <summary>
    /// [InvalidCredentials] 資格情報不一致・アカウント無効等による認証拒否結果を生成します。
    /// </summary>
    /// <param name="failureReason">内部監査・診断用の補足メッセージ（任意、パスワード平文禁止）。</param>
    /// <returns><see cref="FtpAuthStatus.InvalidCredentials"/> を表す結果。</returns>
    public static FtpAuthResult InvalidCredentials(string? failureReason = null) =>
        new(FtpAuthStatus.InvalidCredentials, Identity: null, failureReason);

    /// <summary>
    /// [Unavailable] 外部ディレクトリ障害やタイムアウト等により認証評価不可であることを示す結果を生成します。
    /// </summary>
    /// <param name="failureReason">内部監査・診断用の障害理由（任意、パスワード平文禁止）。</param>
    /// <returns><see cref="FtpAuthStatus.Unavailable"/> を表す結果。</returns>
    public static FtpAuthResult Unavailable(string? failureReason = null) =>
        new(FtpAuthStatus.Unavailable, Identity: null, failureReason);
}

