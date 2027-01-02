// ============================================================================
// ファイル名 : ManagementApiClient.Dashboard.cs
// 機能概要   : ヘルスチェック・システム状態/情報・ダッシュボード・トラフィック履歴・WebSocket テレメトリ・セッション/転送制御 API
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2027-01-02
// ============================================================================

using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Text;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（ダッシュボード・ステータス・テレメトリ領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetHealthAsync] 軽量ヘルスチェックエンドポイント（<c>/api/v1/system/health</c>）を呼び出し、Host / Engine 接続状態と初期化状態を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>応答正常時は <see cref="DesktopSystemHealth"/>。通信断・タイムアウト・5xx 時は null。</returns>
    public async Task<DesktopSystemHealth?> GetHealthAsync(CancellationToken ct = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
            using HttpResponseMessage resp = await httpClient.GetAsync("/api/v1/system/health", timeoutCts.Token);
            if (IsDisconnectStatusCode(resp.StatusCode))
            {
                OnDisconnected?.Invoke($"HTTP {(int)resp.StatusCode}");
                return null;
            }

            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                bool? init = await GetBootstrapStatusAsync(timeoutCts.Token);
                return init.HasValue ? new DesktopSystemHealth("Running", "Connected", true, init.Value) : null;
            }

            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopSystemHealth>(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or AuthenticationException)
        {
            NotifyDisconnected(ex);
            return null;
        }
    }

    /// <summary>
    /// [GetSystemStatusAsync] サーバーおよびエンジンの現在の稼働ステータスを取得します。
    /// </summary>
    public Task<DesktopSystemStatus?> GetSystemStatusAsync(CancellationToken ct = default) =>
        SendJsonOrThrowAsync<DesktopSystemStatus>(
            HttpMethod.Get,
            "/api/v1/system/status",
            notifyUnauthorized: false,
            ct);

    /// <summary>
    /// [GetSystemInfoAsync] 認証済み管理者向けにサーバー環境・バージョン情報（GET /api/v1/system/info）を取得します。
    /// </summary>
    public Task<DesktopSystemInfo?> GetSystemInfoAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopSystemInfo>(
            HttpMethod.Get,
            "/api/v1/system/info",
            ct: ct);

    /// <summary>
    /// [GetUpdateStatusAsync] 現在のアップデート確認状態（GET /api/v1/system/update-status）を取得します。
    /// </summary>
    public Task<DesktopUpdateStatus?> GetUpdateStatusAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopUpdateStatus>(
            HttpMethod.Get,
            "/api/v1/system/update-status",
            fallbackError: "アップデート情報の取得に失敗しました。",
            ct: ct);

    /// <summary>
    /// [TriggerUpdateCheckAsync] 手動アップデート確認（POST /api/v1/system/update-check）を実行します。
    /// </summary>
    public Task<DesktopUpdateStatus?> TriggerUpdateCheckAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopUpdateStatus>(
            HttpMethod.Post,
            "/api/v1/system/update-check",
            fallbackError: "アップデート確認の実行に失敗しました。",
            ct: ct);

    /// <summary>
    /// [SaveUpdateCheckSettingsAsync] アップデート確認設定（PUT /api/v1/system/update-settings）を保存します。
    /// </summary>
    public Task<DesktopUpdateStatus?> SaveUpdateCheckSettingsAsync(
        bool enabled,
        int checkIntervalHours,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopUpdateStatus>(
            HttpMethod.Put,
            "/api/v1/system/update-settings",
            requestBody: new DesktopUpdateCheckSettingsRequest(enabled, checkIntervalHours),
            fallbackError: "アップデート確認設定の保存に失敗しました。",
            ct: ct);

    /// <summary>
    /// [SaveUpdateNotificationPreferenceAsync] スキップ／スヌーズ／解除設定（PUT /api/v1/system/update-notification-preference）を保存します。
    /// </summary>
    public Task<DesktopUpdateStatus?> SaveUpdateNotificationPreferenceAsync(
        string action,
        string? version = null,
        int? snoozeDays = null,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopUpdateStatus>(
            HttpMethod.Put,
            "/api/v1/system/update-notification-preference",
            requestBody: new DesktopUpdateNotificationPreferenceRequest(action, version, snoozeDays),
            fallbackError: "通知抑制設定の更新に失敗しました。",
            ct: ct);

    /// <summary>
    /// [GetSystemTelemetryAsync] ホスト全体および JinraiFTPD (Host / Engine) の軽量 CPU・メモリテレメトリを取得します。
    /// </summary>
    public Task<DesktopSystemTelemetry?> GetSystemTelemetryAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopSystemTelemetry>(
            HttpMethod.Get,
            "/api/v1/system/telemetry",
            ct: ct);

    /// <summary>
    /// [GetStorageTelemetryAsync] 物理ドライブおよび VFS マウントの容量・到達可否を取得します。
    /// </summary>
    public Task<DesktopStorageTelemetry?> GetStorageTelemetryAsync(bool refresh = false, CancellationToken ct = default) =>
        SendJsonAsync<DesktopStorageTelemetry>(
            HttpMethod.Get,
            refresh ? "/api/v1/system/telemetry/storage?refresh=true" : "/api/v1/system/telemetry/storage",
            ct: ct);

    /// <summary>
    /// [GetDashboardLayoutAsync] 保存済みのダッシュボード動的レイアウトを取得します。
    /// </summary>
    public Task<DesktopDashboardLayout?> GetDashboardLayoutAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopDashboardLayout>(
            HttpMethod.Get,
            "/api/v1/dashboard/layout",
            ct: ct);

    /// <summary>
    /// [SaveDashboardLayoutAsync] ダッシュボード動的レイアウトをサーバーへ保存します。
    /// </summary>
    public Task<DesktopDashboardLayout?> SaveDashboardLayoutAsync(DesktopDashboardLayout layout, CancellationToken ct = default) =>
        SendJsonAsync<DesktopDashboardLayout>(
            HttpMethod.Put,
            "/api/v1/dashboard/layout",
            requestBody: layout,
            fallbackError: "ダッシュボードレイアウトの保存に失敗しました。",
            ct: ct);

    /// <summary>
    /// [ResetDashboardLayoutAsync] ダッシュボード動的レイアウトを初期配置へ戻します。
    /// </summary>
    public Task<DesktopDashboardLayout?> ResetDashboardLayoutAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopDashboardLayout>(
            HttpMethod.Delete,
            "/api/v1/dashboard/layout",
            fallbackError: "ダッシュボードレイアウトの初期化に失敗しました。",
            ct: ct);

    /// <summary>
    /// [GetDashboardSnapshotAsync] ダッシュボード表示用のサーバー統計・接続中セッション・差分ログを取得します。
    /// </summary>
    public Task<DesktopDashboardSnapshot?> GetDashboardSnapshotAsync(long sinceLogId = 0, CancellationToken ct = default) =>
        SendJsonAsync<DesktopDashboardSnapshot>(
            HttpMethod.Get,
            $"/api/v1/dashboard/snapshot?sinceLogId={sinceLogId}",
            ct: ct);

    /// <summary>
    /// [GetExpiringUsersAsync] 有効期限切れまたは期限間近の FTP アカウント一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopExpiringFtpUser>> GetExpiringUsersAsync(int? withinDays = null, CancellationToken ct = default)
    {
        string url = withinDays is int d
            ? $"/api/v1/ftp-users/expiring?withinDays={Math.Clamp(d, 1, 365)}"
            : "/api/v1/ftp-users/expiring";
        return await SendJsonAsync<List<DesktopExpiringFtpUser>>(HttpMethod.Get, url, ct: ct) ?? [];
    }

    /// <summary>
    /// [GetTrafficHistoryAsync] 指定された秒数分のトラフィック時系列履歴を取得します。
    /// </summary>
    public Task<DesktopTrafficHistory?> GetTrafficHistoryAsync(int seconds = 300, CancellationToken ct = default) =>
        SendJsonAsync<DesktopTrafficHistory>(
            HttpMethod.Get,
            $"/api/v1/dashboard/traffic-history?seconds={Math.Clamp(seconds, 60, 600)}",
            ct: ct);

    /// <summary>
    /// [DisconnectSessionAsync] 指定された FTP クライアントセッションを強制切断します。
    /// </summary>
    public Task<bool> DisconnectSessionAsync(string sessionId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            $"/api/v1/sessions/{Uri.EscapeDataString(sessionId)}/disconnect",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [CancelTransferAsync] 指定された進行中のファイル転送をキャンセルします。
    /// </summary>
    public Task<bool> CancelTransferAsync(string transferId, CancellationToken ct = default) =>
        SendNoContentAsync(
            HttpMethod.Post,
            $"/api/v1/transfers/{Uri.EscapeDataString(transferId)}/cancel",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [FetchTelemetrySnapshotAsync] WebSocket テレメトリエンドポイントへ接続し、初回のスナップショット JSON 文字列を受信します。
    /// </summary>
    /// <param name="wsUri">接続先の WebSocket URI。</param>
    /// <param name="allowSelfSignedCertificate">自己署名証明書を許可する場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>受信した UTF-8 文字列。切断された場合は null または空文字列。</returns>
    public async Task<string?> FetchTelemetrySnapshotAsync(Uri wsUri, bool allowSelfSignedCertificate = false, CancellationToken ct = default)
    {
        using var ws = new ClientWebSocket();
        if (allowSelfSignedCertificate)
        {
            ws.Options.RemoteCertificateValidationCallback = static (_, _, _, _) => true;
        }

        if (!string.IsNullOrEmpty(_bearerToken))
        {
            ws.Options.SetRequestHeader("Authorization", $"Bearer {_bearerToken}");
        }

        await ws.ConnectAsync(wsUri, ct);
        byte[] buffer = new byte[4096];
        WebSocketReceiveResult result = await ws.ReceiveAsync(buffer, ct);
        return Encoding.UTF8.GetString(buffer, 0, result.Count);
    }
}

