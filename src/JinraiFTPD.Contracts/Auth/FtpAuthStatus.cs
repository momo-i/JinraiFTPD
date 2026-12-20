// ============================================================================
// ファイル名 : FtpAuthStatus.cs
// 機能概要   : 外部 FTP 認証プロバイダの評価結果ステータスを表す列挙型
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

namespace JinraiFTPD.Contracts.Auth;

/// <summary>
/// [FtpAuthStatus] 単一の <see cref="IFtpAuthProvider"/> が返す認証評価結果を表します。
/// </summary>
public enum FtpAuthStatus
{
    /// <summary>認証に成功し、外部ユーザー識別情報が確定しました。</summary>
    Succeeded = 0,

    /// <summary>該当プロバイダにユーザーが存在しますが、パスワード不一致・無効・ロック中などにより拒否されました（次優先度のプロバイダへフォールバックしません）。</summary>
    InvalidCredentials = 1,

    /// <summary>該当プロバイダにユーザーが存在しません（次優先度のプロバイダへフォールバック可能です）。</summary>
    UserNotFound = 2,

    /// <summary>外部ディレクトリの接続障害やタイムアウト等により評価を完了できませんでした。</summary>
    Unavailable = 3,
}

