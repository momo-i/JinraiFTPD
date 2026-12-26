// ============================================================================
// ファイル名 : ManagementApiClient.MaintenanceAndModules.cs
// 機能概要   : メンテナンスモード・再起動/停止・一時ファイル GC・モジュール管理・ClamAV/LDAP 疎通確認 API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-26
// ============================================================================

using System.Text.Json;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（メンテナンス・再起動・停止・モジュール管理領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetMaintenanceStatusAsync] 現在のメンテナンスモード状態およびアクティブ接続・転送数を取得します。
    /// </summary>
    public Task<DesktopMaintenanceStatus?> GetMaintenanceStatusAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopMaintenanceStatus>(
            HttpMethod.Get,
            "/api/v1/system/maintenance",
            ct: ct);

    /// <summary>
    /// [SetMaintenanceModeAsync] メンテナンスモード(ドレイン)の ON / OFF を切り替えます。
    /// </summary>
    public Task<DesktopMaintenanceStatus?> SetMaintenanceModeAsync(
        bool enabled,
        string? reason,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopMaintenanceStatus>(
            HttpMethod.Post,
            "/api/v1/system/maintenance",
            new { enabled, reason },
            ct: ct);

    /// <summary>
    /// [RequestGracefulShutdownAsync] 進行中転送完了を待つグレースフル停止(POST /api/v1/system/shutdown)を要求します。
    /// </summary>
    public Task<DesktopSystemShutdownResult?> RequestGracefulShutdownAsync(
        int timeoutSeconds,
        string? reason,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopSystemShutdownResult>(
            HttpMethod.Post,
            "/api/v1/system/shutdown",
            new { timeoutSeconds, reason },
            ct: ct);

    /// <summary>
    /// [RestartServerAsync] 進行中転送完了を待つインプロセス・グレースフル再起動(POST /api/v1/maintenance/restart)を要求します。
    /// </summary>
    public Task<DesktopSystemRestartResult?> RestartServerAsync(
        int maxWaitSeconds,
        CancellationToken ct = default) =>
        RestartServerAsync(maxWaitSeconds, reason: null, ct);

    /// <summary>
    /// [RestartServerAsync] 理由付きでインプロセス・グレースフル再起動(POST /api/v1/maintenance/restart)を要求します。
    /// </summary>
    public Task<DesktopSystemRestartResult?> RestartServerAsync(
        int maxWaitSeconds,
        string? reason,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopSystemRestartResult>(
            HttpMethod.Post,
            "/api/v1/maintenance/restart",
            new { maxWaitSeconds, reason },
            ct: ct);

    /// <summary>
    /// [PollMaintenanceStatusForRestartAsync] 再起動完了ポーリング用にメンテナンス状態を取得します（切断・401 時にグローバル切断/ログアウトイベントを即時発火させません）。
    /// </summary>
    public async Task<DesktopRestartPollResult> PollMaintenanceStatusForRestartAsync(CancellationToken ct = default)
    {
        try
        {
            using HttpResponseMessage resp = await httpClient.GetAsync("/api/v1/system/maintenance", ct);
            int code = (int)resp.StatusCode;
            if (!resp.IsSuccessStatusCode)
            {
                return new DesktopRestartPollResult(NetworkError: false, StatusCode: code, Status: null);
            }

            string body = await resp.Content.ReadAsStringAsync(ct);
            DesktopMaintenanceStatus? status = JsonSerializer.Deserialize<DesktopMaintenanceStatus>(body, s_jsonOpts);
            return new DesktopRestartPollResult(NetworkError: false, StatusCode: code, Status: status);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            return new DesktopRestartPollResult(NetworkError: true, StatusCode: 0, Status: null);
        }
    }

    /// <summary>
    /// [RunTempGcDetailedAsync] サーバーの一時アップロードファイルガベージコレクションを即時実行し、削除件数・解放サイズ・実行時刻を取得します。
    /// </summary>
    public Task<DesktopTempGcResult?> RunTempGcDetailedAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopTempGcResult>(
            HttpMethod.Post,
            "/api/v1/maintenance/gc-temp",
            ct: ct);

    /// <summary>
    /// [RunTempGcAsync] サーバーの一時アップロードファイルガベージコレクションを即時実行します。
    /// </summary>
    public async Task<bool> RunTempGcAsync(CancellationToken ct = default) =>
        (await RunTempGcDetailedAsync(ct)) is not null;

    /// <summary>
    /// [GetModulesAsync] 組み込み拡張モジュール一覧（マニフェスト・状態・マスク済み設定）を管理 API から取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopModuleStatusItem>?> GetModulesAsync(CancellationToken ct = default) =>
        await SendJsonAsync<List<DesktopModuleStatusItem>>(
            HttpMethod.Get,
            "/api/v1/modules",
            ct: ct);

    /// <summary>
    /// [GetClamAvHealthAsync] ClamAV (<c>clamd</c>) 疎通確認エンドポイントを管理 API から呼び出します。
    /// </summary>
    public Task<DesktopClamAvHealthResult?> GetClamAvHealthAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopClamAvHealthResult>(
            HttpMethod.Get,
            "/api/v1/modules/clamav/health",
            ct: ct);

    /// <summary>
    /// [GetLdapHealthAsync] LDAP 疎通確認エンドポイント（<c>GET /api/v1/modules/ldap/health</c>）を管理 API から呼び出します。
    /// </summary>
    public Task<DesktopLdapHealthResult?> GetLdapHealthAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopLdapHealthResult>(
            HttpMethod.Get,
            "/api/v1/modules/ldap/health",
            ct: ct);

    /// <summary>
    /// [TestLogForwarderAsync] SIEM &amp; ログ転送接続テスト（<c>POST /api/v1/modules/jinrai.observability.logforwarder/test</c>）を呼び出します。
    /// </summary>
    public Task<DesktopLogForwarderTestResult?> TestLogForwarderAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopLogForwarderTestResult>(
            HttpMethod.Post,
            "/api/v1/modules/jinrai.observability.logforwarder/test",
            new { },
            ct: ct);

    /// <summary>
    /// [TestMetricsAsync] 監視メトリクス連携接続テスト（<c>POST /api/v1/modules/jinrai.observability.metrics/test</c>）を呼び出します。
    /// </summary>
    public Task<DesktopMetricsTestResult?> TestMetricsAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopMetricsTestResult>(
            HttpMethod.Post,
            "/api/v1/modules/jinrai.observability.metrics/test",
            new { },
            ct: ct);

    /// <summary>
    /// [UpdateModuleAsync] 指定モジュールの有効化状態および設定（<c>PUT /api/v1/modules/{id}</c>）を管理 API へ保存します。
    /// </summary>
    public Task<DesktopModuleUpdateResult?> UpdateModuleAsync(
        string moduleId,
        DesktopModuleUpdateRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(request);

        string path = $"/api/v1/modules/{Uri.EscapeDataString(moduleId.Trim())}";
        return SendJsonAsync<DesktopModuleUpdateResult>(
            HttpMethod.Put,
            path,
            request,
            ct: ct,
            requestJsonOptions: s_jsonOpts);
    }
}

