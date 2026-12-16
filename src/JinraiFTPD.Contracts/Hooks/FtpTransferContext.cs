// ============================================================================
// ファイル名 : FtpTransferContext.cs
// 機能概要   : FTP ファイルアップロード前後イベントフックへ渡されるイミュータブルな転送コンテキスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Hooks;

/// <summary>
/// [FtpTransferContext] <c>OnPreUploadAsync</c> および <c>OnPostUploadAsync</c> へ渡される転送情報です。
/// </summary>
/// <param name="SessionId">操作元 FTP セッション識別子。</param>
/// <param name="Username">操作実行ユーザー名。</param>
/// <param name="RemoteIp">接続元クライアント IP アドレス。</param>
/// <param name="VirtualPath">正規化済みの仮想ファイルパス。</param>
/// <param name="FileSizeBytes">アップロードサイズ（バイト単位。確定前の事前チェック時は 0 または見込み値）。</param>
/// <param name="TransferId">転送セッションを一意に識別する ID。</param>
/// <param name="Succeeded">転送およびコミットが成功したか（<c>OnPostUploadAsync</c> で使用）。</param>
/// <param name="PhysicalPath">ホスト側の一時ファイルまたは保存先物理パス（ローカル検証・スキャン用途、任意）。</param>
public sealed record FtpTransferContext(
    string SessionId,
    string Username,
    string RemoteIp,
    string VirtualPath,
    long FileSizeBytes,
    string TransferId,
    bool Succeeded = false,
    string? PhysicalPath = null);

