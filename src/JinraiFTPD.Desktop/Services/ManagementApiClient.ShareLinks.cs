// ============================================================================
// ファイル名 : ManagementApiClient.ShareLinks.cs
// 機能概要   : セキュア共有リンク管理 API (一覧・詳細・作成・失効・削除) 通信クライアント
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（セキュア共有リンク管理領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [BrowseShareLinkVfsAsync] 指定オーナーユーザーの VFS 権限範囲内でディレクトリ一覧を取得します。
    /// </summary>
    /// <param name="ownerUserId">オーナー FTP ユーザー ID。</param>
    /// <param name="path">参照対象の仮想ディレクトリパス。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>VFS 一覧応答（失敗時は <see langword="null"/>）。</returns>
    public Task<DesktopShareLinkVfsBrowseResponse?> BrowseShareLinkVfsAsync(
        Guid ownerUserId,
        string? path = null,
        CancellationToken ct = default)
    {
        string encodedPath = Uri.EscapeDataString(string.IsNullOrWhiteSpace(path) ? "/" : path.Trim());
        return SendJsonAsync<DesktopShareLinkVfsBrowseResponse>(
            HttpMethod.Get,
            $"/api/v1/share-links/vfs-browse?ownerUserId={ownerUserId:D}&path={encodedPath}",
            ct: ct);
    }

    /// <summary>
    /// [GetShareLinksAsync] 登録されているセキュア共有リンク一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>共有リンク一覧（取得失敗時は空リスト）。</returns>
    public async Task<IReadOnlyList<DesktopShareLink>> GetShareLinksAsync(CancellationToken ct = default) =>
        await SendJsonAsync<List<DesktopShareLink>>(
            HttpMethod.Get,
            "/api/v1/share-links",
            ct: ct) ?? [];

    /// <summary>
    /// [GetShareLinkDetailAsync] 指定された共有リンクの詳細情報および直近アクセス履歴を取得します。
    /// </summary>
    /// <param name="id">共有リンク ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>共有リンク詳細（失敗時は <see langword="null"/>）。</returns>
    public Task<DesktopShareLinkDetail?> GetShareLinkDetailAsync(Guid id, CancellationToken ct = default) =>
        SendJsonAsync<DesktopShareLinkDetail>(
            HttpMethod.Get,
            $"/api/v1/share-links/{id:D}",
            ct: ct);

    /// <summary>
    /// [CreateShareLinkAsync] 新規セキュア共有リンクを作成し、1 回限りの公開 URL を受け取ります。
    /// </summary>
    /// <param name="req">作成リクエスト DTO。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>作成応答（失敗時は <see langword="null"/>）。</returns>
    public Task<DesktopShareLinkCreateResponse?> CreateShareLinkAsync(
        DesktopShareLinkCreateRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopShareLinkCreateResponse>(
            HttpMethod.Post,
            "/api/v1/share-links",
            req,
            ct: ct);

    /// <summary>
    /// [RevokeShareLinkAsync] 指定された共有リンクを即時失効します。
    /// </summary>
    /// <param name="id">共有リンク ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>失効後の共有リンク情報（失敗時は <see langword="null"/>）。</returns>
    public Task<DesktopShareLink?> RevokeShareLinkAsync(Guid id, CancellationToken ct = default) =>
        SendJsonAsync<DesktopShareLink>(
            HttpMethod.Post,
            $"/api/v1/share-links/{id:D}/revoke",
            ct: ct);

    /// <summary>
    /// [DeleteShareLinkAsync] 指定された共有リンクおよび関連アクセス履歴を削除します。
    /// </summary>
    /// <param name="id">共有リンク ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>削除成功時は <see langword="true"/>。</returns>
    public Task<bool> DeleteShareLinkAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/share-links/{id:D}",
            ct: ct);
}

