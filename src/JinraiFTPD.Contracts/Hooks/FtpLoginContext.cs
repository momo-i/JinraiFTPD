// ============================================================================
// ファイル名 : FtpLoginContext.cs
// 機能概要   : FTP ログイン前後イベントフックへ渡されるイミュータブルな接続・認証コンテキスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Hooks;

/// <summary>
/// [FtpLoginContext] <c>OnPreLoginAsync</c> および <c>OnPostLoginAsync</c> へ渡されるログイン試行情報です。
/// </summary>
/// <param name="SessionId">発行済みセッション識別子（認証前フックまたは認証失敗時は <see langword="null"/>）。</param>
/// <param name="Username">認証対象の FTP ユーザー名。</param>
/// <param name="RemoteIp">接続元クライアント IP アドレス。</param>
/// <param name="IsTls">制御接続が TLS で保護されている場合は <see langword="true"/>。</param>
/// <param name="Succeeded">認証が成功したか（<c>OnPostLoginAsync</c> で使用）。</param>
/// <param name="Protocol">接続プロトコル種別（例: <c>ExplicitFTPS</c> / <c>ImplicitFTPS</c> / <c>FTP</c>）。</param>
/// <param name="RemotePort">接続元クライアントポート番号（取得可能な場合）。</param>
public sealed record FtpLoginContext(
    string? SessionId,
    string Username,
    string RemoteIp,
    bool IsTls,
    bool Succeeded = false,
    string? Protocol = null,
    int? RemotePort = null);

