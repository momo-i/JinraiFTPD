// ============================================================================
// ファイル名 : FtpAuthRequest.cs
// 機能概要   : 外部 FTP 認証プロバイダへ渡されるイミュータブルな認証リクエストレコード
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

namespace JinraiFTPD.Contracts.Auth;

/// <summary>
/// [FtpAuthRequest] 外部 <see cref="IFtpAuthProvider"/> 実装が資格情報検証時に受け取る認証リクエストです。
/// </summary>
/// <param name="Username">正規化済みの FTP ユーザー名。</param>
/// <param name="Password">クライアントから送信された平文パスワード（ログ・監査出力禁止）。</param>
/// <param name="RemoteIp">接続元クライアントの IP アドレス。</param>
/// <param name="IsTlsEncrypted">制御接続が TLS で暗号化されている場合は <see langword="true"/>。</param>
/// <remarks>
/// 注意点：<paramref name="Password"/> はいかなる場合もログ・トレース・例外メッセージ・監査ログへ出力しないでください。
/// </remarks>
public sealed record FtpAuthRequest(
    string Username,
    string Password,
    string RemoteIp,
    bool IsTlsEncrypted);

