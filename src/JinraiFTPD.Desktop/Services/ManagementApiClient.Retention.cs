// ============================================================================
// ファイル名 : ManagementApiClient.Retention.cs
// 機能概要   : VFS ファイル保持ポリシー（定期アーカイブ設定・ポリシー CRUD・Dry-Run・手動実行・履歴）管理 API クライアント
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（VFS ファイル保持ポリシー領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>[GetRetentionSettingsAsync] 定期アーカイブスケジュール設定を取得します。</summary>
    public Task<DesktopVfsRetentionSettings?> GetRetentionSettingsAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopVfsRetentionSettings>(
            HttpMethod.Get,
            "/api/v1/retention/settings",
            fallbackError: "保持ポリシースケジュール設定の取得に失敗しました。",
            ct: ct);

    /// <summary>[SaveRetentionSettingsAsync] 定期アーカイブスケジュール設定を保存します。</summary>
    public Task<DesktopVfsRetentionSettings?> SaveRetentionSettingsAsync(
        DesktopVfsRetentionSettings settings,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopVfsRetentionSettings>(
            HttpMethod.Put,
            "/api/v1/retention/settings",
            requestBody: settings,
            fallbackError: "保持ポリシースケジュール設定の保存に失敗しました。",
            ct: ct);

    /// <summary>[GetRetentionPoliciesAsync] 保持ポリシー一覧と利用可能なマウント候補を取得します。</summary>
    public Task<DesktopVfsRetentionPoliciesResponse?> GetRetentionPoliciesAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopVfsRetentionPoliciesResponse>(
            HttpMethod.Get,
            "/api/v1/retention/policies",
            fallbackError: "保持ポリシー一覧の取得に失敗しました。",
            ct: ct);

    /// <summary>[CreateRetentionPolicyAsync] 保持ポリシーを新規作成します。</summary>
    public Task<DesktopVfsRetentionPolicy?> CreateRetentionPolicyAsync(
        DesktopVfsRetentionPolicyUpsertRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopVfsRetentionPolicy>(
            HttpMethod.Post,
            "/api/v1/retention/policies",
            requestBody: req,
            fallbackError: "保持ポリシーの作成に失敗しました。",
            ct: ct);

    /// <summary>[UpdateRetentionPolicyAsync] 保持ポリシーを更新します。</summary>
    public Task<DesktopVfsRetentionPolicy?> UpdateRetentionPolicyAsync(
        string id,
        DesktopVfsRetentionPolicyUpsertRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopVfsRetentionPolicy>(
            HttpMethod.Put,
            $"/api/v1/retention/policies/{Uri.EscapeDataString(id)}",
            requestBody: req,
            fallbackError: "保持ポリシーの更新に失敗しました。",
            ct: ct);

    /// <summary>[DeleteRetentionPolicyAsync] 保持ポリシー定義を削除します。</summary>
    public Task<bool> DeleteRetentionPolicyAsync(string id, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/retention/policies/{Uri.EscapeDataString(id)}",
            fallbackError: "保持ポリシーの削除に失敗しました。",
            ct: ct);

    /// <summary>[DryRunRetentionPolicyAsync] 指定ポリシーの Dry-Run シミュレーションを実行します。</summary>
    public Task<DesktopVfsRetentionRunResult?> DryRunRetentionPolicyAsync(string id, CancellationToken ct = default) =>
        SendJsonAsync<DesktopVfsRetentionRunResult>(
            HttpMethod.Post,
            $"/api/v1/retention/policies/{Uri.EscapeDataString(id)}/dry-run",
            fallbackError: "保持ポリシーのテスト実行 (Dry-Run) に失敗しました。",
            ct: ct);

    /// <summary>[RunRetentionPolicyAsync] 指定ポリシーを手動本番実行します（Delete 時は confirmDelete=true 必須）。</summary>
    public Task<DesktopVfsRetentionRunResult?> RunRetentionPolicyAsync(
        string id,
        bool confirmDelete,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopVfsRetentionRunResult>(
            HttpMethod.Post,
            $"/api/v1/retention/policies/{Uri.EscapeDataString(id)}/run",
            requestBody: new DesktopVfsRetentionRunRequest(confirmDelete),
            fallbackError: "保持ポリシーの手動実行に失敗しました。",
            ct: ct);

    /// <summary>[RunAllArchiveRetentionPoliciesAsync] 有効なアーカイブ系ポリシーのみを一括実行します。</summary>
    public Task<List<DesktopVfsRetentionRunResult>?> RunAllArchiveRetentionPoliciesAsync(
        bool dryRun = false,
        CancellationToken ct = default) =>
        SendJsonAsync<List<DesktopVfsRetentionRunResult>>(
            HttpMethod.Post,
            "/api/v1/retention/run-all",
            requestBody: new DesktopVfsRetentionRunAllRequest(dryRun),
            fallbackError: "アーカイブ一括実行に失敗しました。",
            ct: ct);

    /// <summary>[GetRetentionHistoryAsync] 直近の保持ポリシー実行履歴一覧を取得します。</summary>
    public Task<List<DesktopVfsRetentionRunResult>?> GetRetentionHistoryAsync(int limit = 50, CancellationToken ct = default) =>
        SendJsonAsync<List<DesktopVfsRetentionRunResult>>(
            HttpMethod.Get,
            $"/api/v1/retention/history?limit={Math.Clamp(limit, 1, 200)}",
            fallbackError: "保持ポリシー実行履歴の取得に失敗しました。",
            ct: ct);
}

