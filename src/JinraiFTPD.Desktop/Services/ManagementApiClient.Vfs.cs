// ============================================================================
// ファイル名 : ManagementApiClient.Vfs.cs
// 機能概要   : フォルダ参照・ストレージプロバイダ・仮想マウント・ACL・クォータ管理 API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Net.Http.Json;
using System.Text.Json;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（VFS・マウント・ACL・クォータ領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [BrowseFilesystemAsync] サーバー側ドライブおよびサブディレクトリ一覧（GET /api/v1/system/filesystem/browse）を取得します。
    /// </summary>
    public Task<DesktopFilesystemBrowseResponse?> BrowseFilesystemAsync(
        string? path = null,
        CancellationToken ct = default,
        bool excludeSystemDirs = false)
    {
        List<string> qs = [];
        if (!string.IsNullOrWhiteSpace(path))
        {
            qs.Add($"path={Uri.EscapeDataString(path)}");
        }
        if (excludeSystemDirs)
        {
            qs.Add("excludeSystemDirs=true");
        }

        string url = qs.Count == 0
            ? "/api/v1/system/filesystem/browse"
            : $"/api/v1/system/filesystem/browse?{string.Join("&", qs)}";
        return SendJsonAsync<DesktopFilesystemBrowseResponse>(HttpMethod.Get, url, ct: ct);
    }

    /// <summary>
    /// [GetStorageProvidersAsync] サーバーへ登録されている利用可能ストレージプロバイダ一覧（<c>GET /api/v1/storage/providers</c>）を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopStorageProvider>> GetStorageProvidersAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopStorageProvider>>(HttpMethod.Get, "/api/v1/storage/providers", notifyUnauthorized: false, ct) ?? [];

    /// <summary>
    /// [GetMountsAsync] 登録されている仮想マウントポイントの一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopMount>> GetMountsAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopMount>>(HttpMethod.Get, "/api/v1/mounts", notifyUnauthorized: false, ct) ?? [];

    /// <summary>
    /// [CreateMountAsync] 基本パラメータを指定してローカルプロバイダのマウントポイントを作成します。
    /// </summary>
    public Task<bool> CreateMountAsync(string virtualPath, string rootPath, bool isReadOnly, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            "/api/v1/mounts",
            new
            {
                virtualPath,
                providerType = "Local",
                rootPathOrConfig = rootPath,
                isReadOnly,
                isEnabled = true,
            },
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [CreateMountDetailedAsync] 権限マスクやクォータ等の詳細設定を含むマウントポイントを作成します。
    /// </summary>
    public Task<DesktopMount?> CreateMountDetailedAsync(DesktopMountUpsert req, CancellationToken ct = default) =>
        SendJsonAsync<DesktopMount>(
            HttpMethod.Post,
            "/api/v1/mounts",
            BuildMountPayload(req),
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [UpdateMountDetailedAsync] 指定されたマウントポイントの詳細設定を更新します。
    /// </summary>
    public Task<bool> UpdateMountDetailedAsync(Guid mountId, DesktopMountUpsert req, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Put,
            $"/api/v1/mounts/{mountId}",
            BuildMountPayload(req),
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [BuildMountPayload] マウント作成・更新リクエストボディを共通生成します。
    /// </summary>
    private static object BuildMountPayload(DesktopMountUpsert req)
    {
        string providerType = string.IsNullOrWhiteSpace(req.ProviderType) ? "Local" : req.ProviderType.Trim();
        bool isLocal = string.Equals(providerType, "Local", StringComparison.OrdinalIgnoreCase);
        string[] paths = isLocal
            ? req.RootPathOrConfig.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        string effectiveConfig = isLocal ? string.Join(';', paths) : req.RootPathOrConfig;

        return new
        {
            virtualPath = req.VirtualPath,
            providerType,
            rootPathOrConfig = effectiveConfig,
            physicalPaths = paths,
            isReadOnly = req.IsReadOnly,
            isEnabled = req.IsEnabled,
            ownerUserId = req.OwnerUserId,
            ownerGroupId = req.OwnerGroupId,
            ownerPermissionsMask = req.OwnerPermissionsMask,
            groupPermissionsMask = req.GroupPermissionsMask,
            otherPermissionsMask = req.OtherPermissionsMask,
            diskQuotaKb = req.DiskQuotaKb,
            downloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
            uploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
            enforceReadOnCwdAndList = req.EnforceReadOnCwdAndList,
            createDirectoryIfNotExists = isLocal && req.CreateDirectoryIfNotExists,
        };
    }

    /// <summary>
    /// [TestMountConnectionDetailedAsync] 指定されたプロバイダ設定または物理パスの接続テストを実行し、構造化結果と日本語メッセージを返します。
    /// </summary>
    public async Task<DesktopMountTestResult> TestMountConnectionDetailedAsync(
        string rootPathOrConfig,
        CancellationToken ct = default,
        string providerType = "Local",
        Guid? mountId = null)
    {
        ResetLastErrors();
        string effectiveType = string.IsNullOrWhiteSpace(providerType) ? "Local" : providerType.Trim();
        using HttpResponseMessage resp = await SendCoreAsync(
            HttpMethod.Post,
            "/api/v1/mounts/test-connection",
            JsonContent.Create(new { providerType = effectiveType, rootPathOrConfig, mountId }),
            notifyUnauthorized: false,
            ct: ct);
        if (!resp.IsSuccessStatusCode)
        {
            string err = await CaptureErrorAsync(resp, "接続テストに失敗しました。", ct);
            return new DesktopMountTestResult(false, err);
        }

        string body = await resp.Content.ReadAsStringAsync(ct);
        try
        {
            DesktopMountTestResult? dto = JsonSerializer.Deserialize<DesktopMountTestResult>(body, s_jsonOpts);
            if (dto is not null)
            {
                if (!dto.Success && !string.IsNullOrWhiteSpace(dto.Message))
                {
                    LastErrorMessage = dto.Message;
                    LastErrorMessages = [dto.Message];
                }

                return dto;
            }
        }
        catch (JsonException)
        {
            // Fall through to generic failure result below.
        }

        return new DesktopMountTestResult(false, "接続テスト結果の解析に失敗しました。");
    }

    /// <summary>
    /// [TestMountConnectionAsync] 指定された物理パスのアクセス・接続テストを実行します。
    /// </summary>
    public async Task<bool> TestMountConnectionAsync(string rootPathOrConfig, CancellationToken ct = default) =>
        (await TestMountConnectionDetailedAsync(rootPathOrConfig, ct)).Success;

    /// <summary>
    /// [DeleteMountAsync] 指定されたマウントポイントを削除します。
    /// </summary>
    public Task<bool> DeleteMountAsync(Guid mountId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/mounts/{mountId}",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [GetAclsAsync] 登録されている ACL ルールの一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopAclEntry>> GetAclsAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopAclEntry>>(HttpMethod.Get, "/api/v1/acls", notifyUnauthorized: false, ct) ?? [];

    /// <summary>
    /// [CreateAclAsync] 重複検査付きで新規 ACL ルールを作成します（POST /api/v1/acls）。
    /// </summary>
    public Task<bool> CreateAclAsync(
        string virtualPathPrefix,
        string principalType,
        Guid principalId,
        string effect,
        int permissionsMask,
        CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            "/api/v1/acls",
            new
            {
                virtualPathPrefix,
                principalType,
                principalId,
                effect,
                permissionsMask,
                inheritToChildren = true,
            },
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [UpdateAclAsync] 指定された ID の ACL ルールを更新します（PUT /api/v1/acls/{id}）。
    /// </summary>
    public Task<bool> UpdateAclAsync(
        Guid aclId,
        string virtualPathPrefix,
        string principalType,
        Guid principalId,
        string effect,
        int permissionsMask,
        CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Put,
            $"/api/v1/acls/{aclId:D}",
            new
            {
                virtualPathPrefix,
                principalType,
                principalId,
                effect,
                permissionsMask,
                inheritToChildren = true,
            },
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [DeleteAclAsync] 指定された ID の ACL ルールを削除します（DELETE /api/v1/acls/{id}）。
    /// </summary>
    public Task<bool> DeleteAclAsync(Guid aclId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/acls/{aclId:D}",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [UpsertAclAsync] 仮想パスとプリンシパルに対する ACL ルールを作成または更新します。
    /// </summary>
    public Task<bool> UpsertAclAsync(
        string virtualPathPrefix,
        string principalType,
        Guid principalId,
        string effect,
        int permissionsMask,
        CancellationToken ct = default,
        bool failOnDuplicate = false) =>
        SendNoContentAsync(
            HttpMethod.Put,
            "/api/v1/acls",
            new
            {
                virtualPathPrefix,
                principalType,
                principalId,
                effect,
                permissionsMask,
                inheritToChildren = true,
                failOnDuplicate,
            },
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [GetQuotasAsync] 設定されているクォータの一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopQuota>> GetQuotasAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopQuota>>(HttpMethod.Get, "/api/v1/quotas", notifyUnauthorized: false, ct) ?? [];

    /// <summary>
    /// [UpsertQuotaAsync] 指定されたプリンシパルに対するディスククォータ上限を作成または更新します。
    /// </summary>
    public Task<bool> UpsertQuotaAsync(string principalType, Guid principalId, long maxBytes, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Put,
            "/api/v1/quotas",
            new { principalType, principalId, mountId = (Guid?)null, maxBytes },
            ct: ct);

    /// <summary>
    /// [DeleteQuotaAsync] 指定された識別子の Quota 設定を削除します。
    /// </summary>
    public Task<bool> DeleteQuotaAsync(Guid quotaId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/quotas/{quotaId}",
            ct: ct);
}

