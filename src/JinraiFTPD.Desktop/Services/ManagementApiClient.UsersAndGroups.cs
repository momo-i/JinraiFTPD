// ============================================================================
// ファイル名 : ManagementApiClient.UsersAndGroups.cs
// 機能概要   : FTP ユーザー・グループ・管理者アカウント・アクティブ管理セッション API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================

using System.Text.Json;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（FTP ユーザー・グループ・管理者アカウント・セッション領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetUsersAsync] 登録されている FTP ユーザーの一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopFtpUser>> GetUsersAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopFtpUser>>(HttpMethod.Get, "/api/v1/users", notifyUnauthorized: false, ct) ?? [];

    /// <summary>
    /// [CreateUserAsync] 最小限のパラメータで新しい FTP ユーザーを作成します。
    /// </summary>
    public Task<bool> CreateUserAsync(string username, string password, string homeVirtualPath, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            "/api/v1/users",
            new
            {
                username,
                password,
                isEnabled = true,
                homeVirtualPath,
                maxConcurrentSessions = 0,
                maxConcurrentTransfers = 0,
                bandwidthLimitBps = 0L,
                groupIds = (Guid[]?)null,
            },
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [CreateUserDetailedAsync] 詳細設定を含む FTP ユーザーを作成し、作成後のユーザー情報を返します。
    /// </summary>
    public Task<DesktopFtpUser?> CreateUserDetailedAsync(DesktopFtpUserUpsert req, CancellationToken ct = default) =>
        SendJsonAsync<DesktopFtpUser>(
            HttpMethod.Post,
            "/api/v1/users",
            BuildFtpUserPayload(req, nullifyEmptyGroups: true),
            ct: ct);

    /// <summary>
    /// [UpdateUserDetailedAsync] 指定された FTP ユーザーの詳細設定を更新します。
    /// </summary>
    public Task<bool> UpdateUserDetailedAsync(Guid userId, DesktopFtpUserUpsert req, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Put,
            $"/api/v1/users/{userId}",
            BuildFtpUserPayload(req, nullifyEmptyGroups: false),
            ct: ct);

    /// <summary>
    /// [BuildFtpUserPayload] FTP ユーザー作成・更新リクエストボディを共通生成します。
    /// </summary>
    private static object BuildFtpUserPayload(DesktopFtpUserUpsert req, bool nullifyEmptyGroups) => new
    {
        username = req.Username,
        password = req.Password,
        isEnabled = req.IsEnabled,
        homeVirtualPath = string.IsNullOrWhiteSpace(req.HomeVirtualPath) ? "/" : req.HomeVirtualPath,
        maxConcurrentSessions = 0,
        maxConcurrentTransfers = 0,
        bandwidthLimitBps = req.BandwidthLimitBps,
        groupIds = nullifyEmptyGroups ? (req.GroupIds is { Count: > 0 } ? req.GroupIds : null) : req.GroupIds,
        userLevel = req.UserLevel,
        expiresAtUtc = req.ExpiresAtUtc,
        uploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
        downloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
        ignoreIpCheck = req.IgnoreIpCheck,
        ignoreMaxUsersLimit = req.IgnoreMaxUsersLimit,
        allowedIpPatterns = req.AllowedIpPatterns,
        maxConcurrentConnections = req.MaxConcurrentConnections,
        ipAccessRules = req.IpAccessRules,
        accessSchedule = req.AccessSchedule,
        memo = req.Memo,
        resetTransferStats = req.ResetTransferStats,
    };

    /// <summary>
    /// [SetUserStatusAsync] 指定された FTP ユーザーの有効・無効状態を切り替えます。
    /// </summary>
    public Task<bool> SetUserStatusAsync(Guid userId, bool isEnabled, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Patch,
            $"/api/v1/users/{userId}/status",
            new { isEnabled },
            ct: ct);

    /// <summary>
    /// [SetUserGroupsAsync] 指定された FTP ユーザーの所属グループ一覧を更新します。
    /// </summary>
    public Task<bool> SetUserGroupsAsync(Guid userId, IReadOnlyList<Guid> groupIds, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Put,
            $"/api/v1/users/{userId}/groups",
            new { groupIds },
            ct: ct);

    /// <summary>
    /// [ResetUserStatsAsync] 指定された FTP ユーザーの累計転送統計（アップロード／ダウンロードバイト数）をリセットします。
    /// </summary>
    public Task<bool> ResetUserStatsAsync(Guid userId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            $"/api/v1/users/{userId}/reset-stats",
            ct: ct);

    /// <summary>
    /// [DeleteUserAsync] 指定された FTP ユーザーを削除します。
    /// </summary>
    public Task<bool> DeleteUserAsync(Guid userId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/users/{userId}",
            ct: ct);

    /// <summary>
    /// [UnlockFtpUserAsync] 指定された FTP ユーザーのアカウントロックを解除します。
    /// </summary>
    public Task<bool> UnlockFtpUserAsync(Guid userId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            $"/api/v1/ftp/users/{userId}/unlock",
            ct: ct);

    /// <summary>
    /// [GetGroupsAsync] 登録されている FTP グループの一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopFtpGroup>> GetGroupsAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopFtpGroup>>(HttpMethod.Get, "/api/v1/groups", notifyUnauthorized: false, ct) ?? [];

    /// <summary>
    /// [CreateGroupAsync] 新しい FTP グループを作成します。
    /// </summary>
    public Task<bool> CreateGroupAsync(
        string name,
        string? description,
        CancellationToken ct = default,
        bool failOnDuplicate = false) =>
        SendNoContentAsync(
            HttpMethod.Post,
            "/api/v1/groups",
            new { name, description, isEnabled = true, failOnDuplicate },
            ct: ct);

    /// <summary>
    /// [CreateGroupReturningAsync] 新しい FTP グループを作成し、作成されたグループ情報を返します。
    /// </summary>
    public Task<DesktopFtpGroup?> CreateGroupReturningAsync(
        string name,
        string? description,
        CancellationToken ct = default,
        bool failOnDuplicate = false) =>
        SendJsonAsync<DesktopFtpGroup>(
            HttpMethod.Post,
            "/api/v1/groups",
            new { name, description, isEnabled = true, failOnDuplicate },
            ct: ct);

    /// <summary>
    /// [UpdateGroupAsync] 指定された FTP グループの基本情報およびアクセス制御設定を更新します。
    /// </summary>
    public Task<DesktopFtpGroup?> UpdateGroupAsync(
        Guid groupId,
        DesktopFtpGroupUpdate req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopFtpGroup>(
            HttpMethod.Put,
            $"/api/v1/groups/{groupId}",
            new
            {
                name = req.Name,
                description = req.Description,
                isEnabled = req.IsEnabled,
                maxConcurrentConnections = req.MaxConcurrentConnections,
                ipAccessRules = req.IpAccessRules ?? [],
                accessSchedule = req.AccessSchedule,
            },
            ct: ct);

    /// <summary>
    /// [DeleteGroupAsync] 指定された FTP グループを削除します。
    /// </summary>
    public Task<bool> DeleteGroupAsync(Guid groupId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/groups/{groupId}",
            ct: ct);

    /// <summary>
    /// [GetAdminUsersAsync] 管理コンソールの管理者ユーザー一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopAdminUser>> GetAdminUsersAsync(CancellationToken ct = default) =>
        await SendJsonOrThrowAsync<List<DesktopAdminUser>>(HttpMethod.Get, "/api/v1/admin-users", notifyUnauthorized: false, ct) ?? [];

    /// <summary>
    /// [CreateAdminUserAsync] 新しい管理コンソール用管理者アカウントを作成します。
    /// </summary>
    public Task<bool> CreateAdminUserAsync(string username, string password, string role, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            "/api/v1/admin-users",
            new
            {
                username,
                password,
                role,
                ed25519PublicKeyBase64 = (string?)null,
                keyIdentifier = (string?)null,
            },
            ct: ct);

    /// <summary>
    /// [ChangeAdminPasswordAsync] 指定された管理者アカウントのパスワードを変更します（SuperAdmin 専用）。
    /// </summary>
    public Task<DesktopAdminPasswordChangeResult?> ChangeAdminPasswordAsync(
        Guid adminId,
        string newPassword,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopAdminPasswordChangeResult>(
            HttpMethod.Put,
            $"/api/v1/admin-users/{adminId}/password",
            new { newPassword, revokeExistingSessions = true },
            ct: ct);

    /// <summary>
    /// [DeleteAdminUserAsync] 指定された管理者アカウントを削除します（SuperAdmin 専用）。
    /// </summary>
    public Task<bool> DeleteAdminUserAsync(Guid adminId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/admin-users/{adminId}",
            ct: ct);

    /// <summary>
    /// [UnlockAdminUserAsync] 指定された管理者アカウントのロックを解除します（SuperAdmin 専用）。
    /// </summary>
    public Task<bool> UnlockAdminUserAsync(Guid adminId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            $"/api/v1/admin/users/{adminId}/unlock",
            ct: ct);

    /// <summary>
    /// [GetActiveSessionsAsync] アクティブな管理セッション一覧を取得します（SuperAdmin は全管理者、それ以外は自分自身のみ）。
    /// </summary>
    public async Task<IReadOnlyList<DesktopActiveAdminSession>> GetActiveSessionsAsync(CancellationToken ct = default) =>
        await SendJsonAsync<List<DesktopActiveAdminSession>>(HttpMethod.Get, "/api/v1/auth/sessions", ct: ct) ?? [];

    /// <summary>
    /// [RevokeSessionAsync] 指定されたセッション ID を強制ログアウトします。
    /// </summary>
    public Task<bool> RevokeSessionAsync(string sessionId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/auth/sessions/{Uri.EscapeDataString(sessionId)}",
            ct: ct);

    /// <summary>
    /// [RevokeOtherSessionsAsync] 現在のセッション以外の対象セッションを一括強制ログアウトし、削除件数を返します。
    /// </summary>
    public async Task<int> RevokeOtherSessionsAsync(CancellationToken ct = default)
    {
        ResetLastErrors();
        using HttpResponseMessage resp = await SendCoreAsync(
            HttpMethod.Post,
            "/api/v1/auth/sessions/revoke-others",
            ct: ct);
        if (!resp.IsSuccessStatusCode)
        {
            await CaptureErrorAsync(resp, fallbackErrorMessage: null, ct);
            return -1;
        }

        await using Stream stream = await resp.Content.ReadAsStreamAsync(ct);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.TryGetProperty("revokedCount", out JsonElement countEl) && countEl.TryGetInt32(out int count))
        {
            return count;
        }

        return 0;
    }
}

