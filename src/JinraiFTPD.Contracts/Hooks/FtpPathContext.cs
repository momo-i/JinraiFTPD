// ============================================================================
// ファイル名 : FtpPathContext.cs
// 機能概要   : FTP パス削除前後イベントフックへ渡されるイミュータブルなパス操作コンテキスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Hooks;

/// <summary>
/// [FtpPathContext] <c>OnPreDeleteAsync</c> および <c>OnPostDeleteAsync</c> へ渡される削除対象パス情報です。
/// </summary>
/// <param name="SessionId">操作元 FTP セッション識別子。</param>
/// <param name="Username">操作実行ユーザー名。</param>
/// <param name="RemoteIp">接続元クライアント IP アドレス。</param>
/// <param name="VirtualPath">正規化済みの対象仮想パス。</param>
/// <param name="Succeeded">削除処理が成功したか（<c>OnPostDeleteAsync</c> で使用）。</param>
/// <param name="DirectoryOnly">ディレクトリ削除（RMD 等）の場合は <see langword="true"/>。</param>
public sealed record FtpPathContext(
    string SessionId,
    string Username,
    string RemoteIp,
    string VirtualPath,
    bool Succeeded = false,
    bool DirectoryOnly = false);

