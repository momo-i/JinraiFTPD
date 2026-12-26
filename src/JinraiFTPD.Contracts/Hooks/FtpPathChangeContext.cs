// ============================================================================
// ファイル名 : FtpPathChangeContext.cs
// 機能概要   : FTP パス変更（MKDIR / RENAME 等）完了後にイベントフックへ渡されるイミュータブルなコンテキスト
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

namespace JinraiFTPD.Contracts.Hooks;

/// <summary>
/// [FtpPathChangeContext] <c>OnPostPathChangeAsync</c> へ渡されるディレクトリ作成・リネーム等のパス変更情報です。
/// </summary>
/// <param name="SessionId">操作元 FTP セッション識別子。</param>
/// <param name="Username">操作実行ユーザー名。</param>
/// <param name="RemoteIp">接続元クライアント IP アドレス。</param>
/// <param name="Operation">操作種別（例: <c>Mkdir</c> / <c>Rename</c>）。</param>
/// <param name="VirtualPath">正規化済みの対象仮想パス（リネーム時は移動元）。</param>
/// <param name="DestinationVirtualPath">リネーム・移動先の正規化済み仮想パス（任意）。</param>
/// <param name="Succeeded">操作が成功したか。</param>
public sealed record FtpPathChangeContext(
    string SessionId,
    string Username,
    string RemoteIp,
    string Operation,
    string VirtualPath,
    string? DestinationVirtualPath = null,
    bool Succeeded = false);

