// ============================================================================
// ファイル名 : HookResult.cs
// 機能概要   : FTP Pre-* イベントフックがディスパッチャへ返す許可・拒否判定結果レコード
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Hooks;

/// <summary>
/// [HookResult] 事前イベントフック（<c>OnPre*</c>）の評価結果（続行許可または FTP 応答付き拒否）を表します。
/// </summary>
/// <param name="Allow">操作の続行を許可する場合は <see langword="true"/>、拒否する場合は <see langword="false"/>。</param>
/// <param name="FtpStatusCode">拒否時にクライアントへ返却する FTP ステータスコード（例: <c>550</c>、<c>553</c>）。</param>
/// <param name="Message">拒否時にクライアントへ返却するメッセージ。</param>
public sealed record HookResult(
    bool Allow,
    int? FtpStatusCode = null,
    string? Message = null)
{
    /// <summary>
    /// [Ok] 操作を許可する既定の <see cref="HookResult"/> インスタンスを生成します。
    /// </summary>
    /// <returns><see cref="Allow"/> が <see langword="true"/> の許可結果。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static HookResult Ok() => new(true);

    /// <summary>
    /// [Deny] 指定した FTP ステータスコードとメッセージで操作を拒否する <see cref="HookResult"/> インスタンスを生成します。
    /// </summary>
    /// <param name="statusCode">クライアントへ返す FTP ステータスコード。</param>
    /// <param name="message">クライアントへ返す拒否理由メッセージ。</param>
    /// <returns><see cref="Allow"/> が <see langword="false"/> の拒否結果。</returns>
    /// <remarks>
    /// 注意点：クライアント応答へそのまま露出するため、機密情報を含めないメッセージを指定してください。
    /// </remarks>
    public static HookResult Deny(int statusCode, string message) => new(false, statusCode, message);
}

