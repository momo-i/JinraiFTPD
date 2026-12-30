// ============================================================================
// ファイル名 : ManagementApiClient.SmbShares.cs
// 機能概要   : Windows サービス向け SMB/UNC ネットワーク共有管理および資格情報プロファイル API 通信処理
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（SMB/UNC ネットワーク共有管理領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetSmbSharesAsync] 登録済み SMB/UNC ネットワーク共有一覧（GET /api/v1/storage/smb-shares）を取得します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>登録済み SMB/UNC ネットワーク共有の読み取り専用一覧。</returns>
    public async Task<IReadOnlyList<DesktopSmbShare>> GetSmbSharesAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopSmbShare>>(
            HttpMethod.Get,
            "/api/v1/storage/smb-shares",
            notifyUnauthorized: false,
            ct: ct) ?? [];

    /// <summary>
    /// [CreateSmbShareAsync] SMB/UNC ネットワーク共有を新規登録（POST /api/v1/storage/smb-shares）します。
    /// </summary>
    /// <param name="req">登録リクエスト DTO。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>登録後の共有 DTO（失敗時は null）。</returns>
    public Task<DesktopSmbShare?> CreateSmbShareAsync(DesktopSmbShareUpsertRequest req, CancellationToken ct = default) =>
        SendJsonAsync<DesktopSmbShare>(
            HttpMethod.Post,
            "/api/v1/storage/smb-shares",
            req,
            fallbackError: "ネットワーク共有の登録に失敗しました。",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [UpdateSmbShareAsync] 既存の SMB/UNC ネットワーク共有設定を更新（PUT /api/v1/storage/smb-shares/{id}）します。
    /// </summary>
    /// <param name="shareId">更新対象の共有 ID。</param>
    /// <param name="req">更新リクエスト DTO。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>更新後の共有 DTO（失敗時は null）。</returns>
    public Task<DesktopSmbShare?> UpdateSmbShareAsync(Guid shareId, DesktopSmbShareUpsertRequest req, CancellationToken ct = default) =>
        SendJsonAsync<DesktopSmbShare>(
            HttpMethod.Put,
            $"/api/v1/storage/smb-shares/{shareId:D}",
            req,
            fallbackError: "ネットワーク共有の更新に失敗しました。",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [DeleteSmbShareAsync] 指定 ID の SMB/UNC ネットワーク共有を削除（DELETE /api/v1/storage/smb-shares/{id}）します。
    /// </summary>
    /// <param name="shareId">削除対象の共有 ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>削除成功時は true。</returns>
    public Task<bool> DeleteSmbShareAsync(Guid shareId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/storage/smb-shares/{shareId:D}",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [ConnectSmbShareAsync] 指定 ID の SMB/UNC ネットワーク共有へ接続または再接続（POST .../connect）します。
    /// </summary>
    /// <param name="shareId">接続対象の共有 ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>接続アクション結果 DTO（通信・HTTP 失敗時は null）。</returns>
    public Task<DesktopSmbShareActionResponse?> ConnectSmbShareAsync(Guid shareId, CancellationToken ct = default) =>
        SendJsonAsync<DesktopSmbShareActionResponse>(
            HttpMethod.Post,
            $"/api/v1/storage/smb-shares/{shareId:D}/connect",
            new { },
            fallbackError: "ネットワーク共有への接続に失敗しました。",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [DisconnectSmbShareAsync] 指定 ID の SMB/UNC ネットワーク共有を切断（POST .../disconnect）します。
    /// </summary>
    /// <param name="shareId">切断対象の共有 ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>切断アクション結果 DTO（通信・HTTP 失敗時は null）。</returns>
    public Task<DesktopSmbShareActionResponse?> DisconnectSmbShareAsync(Guid shareId, CancellationToken ct = default) =>
        SendJsonAsync<DesktopSmbShareActionResponse>(
            HttpMethod.Post,
            $"/api/v1/storage/smb-shares/{shareId:D}/disconnect",
            new { },
            fallbackError: "ネットワーク共有の切断に失敗しました。",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [TestSmbShareConnectionAsync] 保存前に指定資格情報・UNC パスへの接続テスト（POST /api/v1/storage/smb-shares/test）を実行します。
    /// </summary>
    /// <param name="req">接続テストリクエスト DTO。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>テスト結果 DTO（通信・HTTP 失敗時は null）。</returns>
    public Task<DesktopSmbShareActionResponse?> TestSmbShareConnectionAsync(DesktopSmbShareTestRequest req, CancellationToken ct = default) =>
        SendJsonAsync<DesktopSmbShareActionResponse>(
            HttpMethod.Post,
            "/api/v1/storage/smb-shares/test",
            req,
            fallbackError: "接続テストに失敗しました。",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [GetSmbCredentialProfilesAsync] 登録済み SMB 資格情報プロファイル一覧（GET /api/v1/storage/smb-credentials）を取得します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>登録済み資格情報プロファイルの読み取り専用一覧。</returns>
    public async Task<IReadOnlyList<DesktopSmbCredentialProfile>> GetSmbCredentialProfilesAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopSmbCredentialProfile>>(
            HttpMethod.Get,
            "/api/v1/storage/smb-credentials",
            notifyUnauthorized: false,
            ct: ct) ?? [];

    /// <summary>
    /// [CreateSmbCredentialProfileAsync] SMB 資格情報プロファイルを新規登録（POST /api/v1/storage/smb-credentials）します。
    /// </summary>
    /// <param name="req">登録リクエスト DTO。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>登録後のプロファイル DTO（失敗時は null）。</returns>
    public Task<DesktopSmbCredentialProfile?> CreateSmbCredentialProfileAsync(
        DesktopSmbCredentialProfileUpsertRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopSmbCredentialProfile>(
            HttpMethod.Post,
            "/api/v1/storage/smb-credentials",
            req,
            fallbackError: "資格情報プロファイルの登録に失敗しました。",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [UpdateSmbCredentialProfileAsync] 既存の SMB 資格情報プロファイルを更新（PUT /api/v1/storage/smb-credentials/{id}）します。
    /// </summary>
    /// <param name="profileId">更新対象のプロファイル ID。</param>
    /// <param name="req">更新リクエスト DTO。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>更新後のプロファイル DTO（失敗時は null）。</returns>
    public Task<DesktopSmbCredentialProfile?> UpdateSmbCredentialProfileAsync(
        Guid profileId,
        DesktopSmbCredentialProfileUpsertRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopSmbCredentialProfile>(
            HttpMethod.Put,
            $"/api/v1/storage/smb-credentials/{profileId:D}",
            req,
            fallbackError: "資格情報プロファイルの更新に失敗しました。",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [DeleteSmbCredentialProfileAsync] 指定 ID の SMB 資格情報プロファイルを削除（DELETE /api/v1/storage/smb-credentials/{id}）します。
    /// </summary>
    /// <param name="profileId">削除対象のプロファイル ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>削除成功時は true。</returns>
    public Task<bool> DeleteSmbCredentialProfileAsync(Guid profileId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/storage/smb-credentials/{profileId:D}",
            notifyUnauthorized: false,
            ct: ct);
}

