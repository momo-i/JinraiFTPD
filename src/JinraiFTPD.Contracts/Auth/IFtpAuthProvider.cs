// ============================================================================
// ファイル名 : IFtpAuthProvider.cs
// 機能概要   : 外部モジュールが FTP/FTPS ユーザー認証処理を拡張するためのプロバイダ契約インターフェース
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

namespace JinraiFTPD.Contracts.Auth;

/// <summary>
/// [IFtpAuthProvider] LDAP / Active Directory 等の外部認証モジュールが実装する FTP 認証プロバイダ契約です。
/// </summary>
/// <remarks>
/// 注意点：実装クラスはスレッドセーフである必要があり、資格情報（パスワード等）をログや例外メッセージへ絶対に出力しないでください。
/// ローカル DB 認証（優先度 100）と同名のユーザーが存在する場合、Host 側パイプラインにより外部プロバイダへのフォールバックは遮断されます。
/// </remarks>
public interface IFtpAuthProvider
{
    /// <summary>大文字・小文字を区別しない一意のプロバイダ識別子を取得します（例: <c>ldap</c>）。</summary>
    string ProviderId { get; }

    /// <summary>管理画面・監査ログ等へ表示するプロバイダ名称を取得します。</summary>
    string DisplayName { get; }

    /// <summary>評価順序を表す優先度（昇順評価、ローカル認証は既定 100、外部認証は既定 200）。</summary>
    int Priority => 200;

    /// <summary>1 回の認証呼び出しに適用する個別タイムアウト時間。</summary>
    TimeSpan Timeout => TimeSpan.FromSeconds(5);

    /// <summary>
    /// [AuthenticateAsync] 指定された FTP 認証リクエストを検証し、評価結果を返却します。
    /// </summary>
    /// <param name="request">検証対象のユーザー名・パスワード・接続元情報。</param>
    /// <param name="ct">個別タイムアウトと連動するキャンセルトークン。</param>
    /// <returns>認証結果を表す <see cref="FtpAuthResult"/>。</returns>
    Task<FtpAuthResult> AuthenticateAsync(FtpAuthRequest request, CancellationToken ct);
}

