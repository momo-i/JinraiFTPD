// ============================================================================
// ファイル名 : ManagementApiClient.Cluster.cs
// 機能概要   : クラスタ設定・ピア管理・疎通確認・手動同期・同期履歴の管理 API クライアント (/api/v1/cluster/*)
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2027-01-02
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

public sealed partial class ManagementApiClient
{
    /// <summary>[GetClusterStatusAsync] 自ノードのクラスタ稼働状態・構成サマリーを取得します。</summary>
    public Task<DesktopClusterStatus?> GetClusterStatusAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopClusterStatus>(
            HttpMethod.Get,
            "/api/v1/cluster/status",
            fallbackError: "クラスタ状態の取得に失敗しました。",
            ct: ct);

    /// <summary>[UpdateClusterConfigAsync] 自ノードのクラスタ構成設定を更新します。</summary>
    public Task<DesktopClusterStatus?> UpdateClusterConfigAsync(
        DesktopClusterConfigUpdateRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopClusterStatus>(
            HttpMethod.Put,
            "/api/v1/cluster/config",
            requestBody: req,
            fallbackError: "クラスタ設定の保存に失敗しました。",
            ct: ct);

    /// <summary>[GetClusterPeersAsync] 登録済みピアノード一覧を取得します。</summary>
    public Task<List<DesktopClusterPeer>?> GetClusterPeersAsync(CancellationToken ct = default) =>
        SendJsonAsync<List<DesktopClusterPeer>>(
            HttpMethod.Get,
            "/api/v1/cluster/peers",
            fallbackError: "ピアノード一覧の取得に失敗しました。",
            ct: ct);

    /// <summary>[CreateClusterPeerAsync] ピアノードを新規登録します。</summary>
    public Task<DesktopClusterPeerCreateResponse?> CreateClusterPeerAsync(
        DesktopClusterPeerCreateRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopClusterPeerCreateResponse>(
            HttpMethod.Post,
            "/api/v1/cluster/peers",
            requestBody: req,
            fallbackError: "ピアノードの登録に失敗しました。",
            ct: ct);

    /// <summary>[UpdateClusterPeerAsync] 既存ピアノード設定を更新します。</summary>
    public Task<DesktopClusterPeerUpdateResponse?> UpdateClusterPeerAsync(
        Guid id,
        DesktopClusterPeerUpdateRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopClusterPeerUpdateResponse>(
            HttpMethod.Put,
            $"/api/v1/cluster/peers/{id:D}",
            requestBody: req,
            fallbackError: "ピアノードの更新に失敗しました。",
            ct: ct);

    /// <summary>[DeleteClusterPeerAsync] 指定ピアノードを削除します。</summary>
    public Task<bool> DeleteClusterPeerAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Delete,
            $"/api/v1/cluster/peers/{id:D}",
            fallbackError: "ピアノードの削除に失敗しました。",
            ct: ct);

    /// <summary>[TestClusterPeerAsync] 指定ピアノードへの署名付き Heartbeat 疎通確認を実行します。</summary>
    public Task<DesktopClusterPeerTestResponse?> TestClusterPeerAsync(Guid id, CancellationToken ct = default) =>
        SendJsonAsync<DesktopClusterPeerTestResponse>(
            HttpMethod.Post,
            $"/api/v1/cluster/peers/{id:D}/test",
            fallbackError: "ピアの疎通確認に失敗しました。",
            ct: ct);

    /// <summary>[TriggerClusterSyncAsync] 役割に応じて即時 Push 通知または Pull 同期を実行します。</summary>
    public Task<DesktopClusterSyncTriggerResponse?> TriggerClusterSyncAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopClusterSyncTriggerResponse>(
            HttpMethod.Post,
            "/api/v1/cluster/sync",
            fallbackError: "手動同期の実行に失敗しました。",
            ct: ct);

    /// <summary>[GetClusterLogsAsync] 直近のクラスタ同期・分散通知履歴を取得します。</summary>
    public Task<List<DesktopClusterSyncLog>?> GetClusterLogsAsync(int limit = 100, CancellationToken ct = default) =>
        SendJsonAsync<List<DesktopClusterSyncLog>>(
            HttpMethod.Get,
            $"/api/v1/cluster/logs?limit={Math.Clamp(limit, 1, 200)}",
            fallbackError: "同期履歴の取得に失敗しました。",
            ct: ct);

    /// <summary>[GetClusterLogsPageAsync] ページング・結果フィルタ指定付きでクラスタ同期履歴を取得します（旧配列応答互換対応）。</summary>
    public async Task<DesktopClusterSyncLogPage?> GetClusterLogsPageAsync(
        int page = 1,
        int pageSize = 20,
        string result = "all",
        CancellationToken ct = default)
    {
        int safePage = Math.Max(1, page);
        int safePageSize = Math.Clamp(pageSize, 1, 200);
        string safeResult = string.IsNullOrWhiteSpace(result) ? "all" : result.Trim().ToLowerInvariant();
        string path = $"/api/v1/cluster/logs?page={safePage}&pageSize={safePageSize}&result={Uri.EscapeDataString(safeResult)}";
        System.Text.Json.JsonElement? json = await SendJsonAsync<System.Text.Json.JsonElement?>(
            HttpMethod.Get,
            path,
            fallbackError: "同期履歴の取得に失敗しました。",
            ct: ct);
        if (json is not { ValueKind: var kind })
        {
            return null;
        }

        if (kind == System.Text.Json.JsonValueKind.Array)
        {
            List<DesktopClusterSyncLog> arr = System.Text.Json.JsonSerializer.Deserialize<List<DesktopClusterSyncLog>>(json.Value.GetRawText(), s_jsonOpts) ?? [];
            return new DesktopClusterSyncLogPage(arr, arr.Count, 1, safePageSize, arr.Count == 0 ? 0 : 1, false, false);
        }

        return System.Text.Json.JsonSerializer.Deserialize<DesktopClusterSyncLogPage>(json.Value.GetRawText(), s_jsonOpts);
    }
}

