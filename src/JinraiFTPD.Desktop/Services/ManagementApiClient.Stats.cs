// ============================================================================
// ファイル名 : ManagementApiClient.Stats.cs
// 機能概要   : Desktop UI 向け統計情報・本日サマリー・CSV/JSON エクスポート API クライアント
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（統計情報領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetTodayStatsSummaryAsync] 本日の統計サマリー（GET /api/v1/stats/today）を取得します。
    /// </summary>
    public Task<DesktopTodayStatsSummary?> GetTodayStatsSummaryAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopTodayStatsSummary>(HttpMethod.Get, "/api/v1/stats/today", ct: ct);

    /// <summary>
    /// [GetTransferStatsAsync] ユーザー別転送統計（GET /api/v1/stats/transfers）を取得します。
    /// </summary>
    public Task<DesktopTransferStatsResponse?> GetTransferStatsAsync(
        string granularity,
        string? fromDate,
        string? toDate,
        string? user = null,
        string? group = null,
        string? protocol = null,
        CancellationToken ct = default)
    {
        var q = new List<string> { $"granularity={Uri.EscapeDataString(granularity)}" };
        if (!string.IsNullOrWhiteSpace(fromDate)) q.Add($"from={Uri.EscapeDataString(fromDate)}");
        if (!string.IsNullOrWhiteSpace(toDate)) q.Add($"to={Uri.EscapeDataString(toDate)}");
        if (!string.IsNullOrWhiteSpace(user)) q.Add($"user={Uri.EscapeDataString(user)}");
        if (!string.IsNullOrWhiteSpace(group) && group != "ALL") q.Add($"group={Uri.EscapeDataString(group)}");
        if (!string.IsNullOrWhiteSpace(protocol) && protocol != "ALL") q.Add($"protocol={Uri.EscapeDataString(protocol)}");
        return SendJsonAsync<DesktopTransferStatsResponse>(
            HttpMethod.Get,
            $"/api/v1/stats/transfers?{string.Join("&", q)}",
            fallbackError: "転送統計の取得に失敗しました。",
            ct: ct);
    }

    /// <summary>
    /// [GetLogStatsAsync] アクセスログおよびシステムログ統計（GET /api/v1/stats/logs）を取得します。
    /// </summary>
    public Task<DesktopLogStatsResponse?> GetLogStatsAsync(
        string granularity,
        string? fromDate,
        string? toDate,
        string? keyword = null,
        string? level = null,
        CancellationToken ct = default)
    {
        var q = new List<string> { $"granularity={Uri.EscapeDataString(granularity)}" };
        if (!string.IsNullOrWhiteSpace(fromDate)) q.Add($"from={Uri.EscapeDataString(fromDate)}");
        if (!string.IsNullOrWhiteSpace(toDate)) q.Add($"to={Uri.EscapeDataString(toDate)}");
        if (!string.IsNullOrWhiteSpace(keyword)) q.Add($"keyword={Uri.EscapeDataString(keyword)}");
        if (!string.IsNullOrWhiteSpace(level) && level != "ALL") q.Add($"level={Uri.EscapeDataString(level)}");
        return SendJsonAsync<DesktopLogStatsResponse>(
            HttpMethod.Get,
            $"/api/v1/stats/logs?{string.Join("&", q)}",
            fallbackError: "ログ統計の取得に失敗しました。",
            ct: ct);
    }

    /// <summary>
    /// [ExportStatsAsync] 現在のフィルタ条件で統計データを CSV (UTF-8 BOM 付) または JSON 形式でダウンロードします。
    /// </summary>
    public Task<DesktopBinaryDownloadResult?> ExportStatsAsync(
        string format,
        string tab,
        string granularity,
        string? fromDate,
        string? toDate,
        string? user = null,
        string? group = null,
        string? protocol = null,
        string? keyword = null,
        string? level = null,
        CancellationToken ct = default)
    {
        string ext = string.Equals(format, "json", StringComparison.OrdinalIgnoreCase) ? "json" : "csv";
        var q = new List<string>
        {
            $"format={Uri.EscapeDataString(ext)}",
            $"tab={Uri.EscapeDataString(tab)}",
            $"granularity={Uri.EscapeDataString(granularity)}",
        };
        if (!string.IsNullOrWhiteSpace(fromDate)) q.Add($"from={Uri.EscapeDataString(fromDate)}");
        if (!string.IsNullOrWhiteSpace(toDate)) q.Add($"to={Uri.EscapeDataString(toDate)}");
        if (tab == "transfers")
        {
            if (!string.IsNullOrWhiteSpace(user)) q.Add($"user={Uri.EscapeDataString(user)}");
            if (!string.IsNullOrWhiteSpace(group) && group != "ALL") q.Add($"group={Uri.EscapeDataString(group)}");
            if (!string.IsNullOrWhiteSpace(protocol) && protocol != "ALL") q.Add($"protocol={Uri.EscapeDataString(protocol)}");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(keyword)) q.Add($"keyword={Uri.EscapeDataString(keyword)}");
            if (tab == "system" && !string.IsNullOrWhiteSpace(level) && level != "ALL") q.Add($"level={Uri.EscapeDataString(level)}");
        }

        return SendBinaryDownloadAsync(
            HttpMethod.Get,
            $"/api/v1/stats/export?{string.Join("&", q)}",
            $"jinraiftpd-stats-{tab}.{ext}",
            ct: ct);
    }
}

