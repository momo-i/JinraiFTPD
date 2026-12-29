// ============================================================================
// ファイル名 : ManagementApiClient.SecurityAndLogs.cs
// 機能概要   : IP ブロック管理・監査ログ検索/改ざん検証/エクスポート・ログファイルダウンロード API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（セキュリティ・監査ログ・ログファイル領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetIpBlocksAsync] 現在ブロック中の IP アドレス一覧(GET /api/v1/security/ip-blocks)を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopIpBlockItem>?> GetIpBlocksAsync(CancellationToken ct = default) =>
        await SendJsonAsync<DesktopIpBlockItem[]>(
            HttpMethod.Get,
            "/api/v1/security/ip-blocks",
            ct: ct);

    /// <summary>
    /// [AddManualIpBlockAsync] 指定 IP アドレスを手動ブロック一覧(POST /api/v1/security/ip-blocks)へ追加します。
    /// </summary>
    public Task<string?> AddManualIpBlockAsync(
        string ipAddress,
        string? reason,
        int durationMinutes,
        CancellationToken ct = default) =>
        SendIpBlockMessageAsync(
            HttpMethod.Post,
            "/api/v1/security/ip-blocks",
            new { ipAddress, reason, durationMinutes },
            $"IP '{ipAddress}' をブロックしました。",
            ct);

    /// <summary>
    /// [RemoveIpBlockAsync] 指定された IP アドレスのブロックを解除(DELETE /api/v1/security/ip-blocks/{ip})します。
    /// </summary>
    public Task<string?> RemoveIpBlockAsync(string ipAddress, CancellationToken ct = default) =>
        SendIpBlockMessageAsync(
            HttpMethod.Delete,
            $"/api/v1/security/ip-blocks/{Uri.EscapeDataString(ipAddress)}",
            requestBody: null,
            $"IP '{ipAddress}' のブロックを解除しました。",
            ct);

    /// <summary>
    /// [SendIpBlockMessageAsync] IP ブロック追加・解除 API の共通実行および応答 message 抽出ヘルパーです。
    /// </summary>
    private async Task<string?> SendIpBlockMessageAsync(
        HttpMethod method,
        string relativeUrl,
        object? requestBody,
        string defaultSuccessMessage,
        CancellationToken ct)
    {
        ResetLastErrors();
        using JsonContent? content = requestBody is null ? null : JsonContent.Create(requestBody);
        using HttpResponseMessage resp = await SendCoreAsync(method, relativeUrl, content, notifyUnauthorized: true, ct);
        if (!resp.IsSuccessStatusCode)
        {
            await CaptureErrorAsync(resp, fallbackErrorMessage: null, ct);
            return null;
        }

        try
        {
            await using Stream stream = await resp.Content.ReadAsStreamAsync(ct);
            using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("message", out JsonElement msgEl))
            {
                return msgEl.GetString() ?? defaultSuccessMessage;
            }
        }
        catch
        {
            // Fall back to default message
        }

        return defaultSuccessMessage;
    }

    /// <summary>
    /// [ClearAllIpBlocksAsync] ブロック中の全 IP を一括解除(DELETE /api/v1/security/ip-blocks)します。
    /// </summary>
    public async Task<DesktopIpBlockClearResult?> ClearAllIpBlocksAsync(CancellationToken ct = default)
    {
        ResetLastErrors();
        using HttpResponseMessage resp = await SendCoreAsync(
            HttpMethod.Delete,
            "/api/v1/security/ip-blocks",
            ct: ct);
        if (!resp.IsSuccessStatusCode)
        {
            await CaptureErrorAsync(resp, fallbackErrorMessage: null, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopIpBlockClearResult>(s_jsonOpts, ct)
            ?? new DesktopIpBlockClearResult(0, "すべての IP ブロックを解除しました。");
    }

    /// <summary>
    /// [GetAuditLogsPagedAsync] 期間・カテゴリ・結果・キーワードおよびページング条件を指定して監査ログ一覧を取得します。
    /// </summary>
    public async Task<DesktopAuditLogPage?> GetAuditLogsPagedAsync(
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int page = 1,
        int pageSize = 50,
        string? category = null,
        string? result = null,
        string? keyword = null,
        CancellationToken ct = default)
    {
        ResetLastErrors();
        int normalizedPage = Math.Max(1, page);
        int normalizedSize = Math.Clamp(pageSize, 10, 500);

        var queryParts = new List<string>(7)
        {
            $"page={normalizedPage}",
            $"pageSize={normalizedSize}",
        };

        if (fromUtc.HasValue)
        {
            queryParts.Add($"fromUtc={Uri.EscapeDataString(fromUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))}");
        }

        if (toUtc.HasValue)
        {
            queryParts.Add($"toUtc={Uri.EscapeDataString(toUtc.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture))}");
        }

        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            queryParts.Add($"category={Uri.EscapeDataString(category.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(result) && !string.Equals(result, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            queryParts.Add($"result={Uri.EscapeDataString(result.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            queryParts.Add($"keyword={Uri.EscapeDataString(keyword.Trim())}");
        }

        string url = "/api/v1/audit-logs?" + string.Join("&", queryParts);
        using HttpResponseMessage resp = await SendCoreAsync(HttpMethod.Get, url, ct: ct);
        if (!resp.IsSuccessStatusCode)
        {
            await CaptureErrorAsync(resp, fallbackErrorMessage: null, ct);
            return null;
        }

        await using Stream stream = await resp.Content.ReadAsStreamAsync(ct);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            List<DesktopAuditLog> items = doc.RootElement.Deserialize<List<DesktopAuditLog>>(s_jsonOpts) ?? [];
            return new DesktopAuditLogPage(items, items.Count, 1, normalizedSize, items.Count > 0 ? 1 : 0, false, false);
        }

        return doc.RootElement.Deserialize<DesktopAuditLogPage>(s_jsonOpts);
    }

    /// <summary>
    /// [GetAuditLogsAsync] サーバーの監査ログ一覧（既定 50 件）を取得します。
    /// </summary>
    public Task<IReadOnlyList<DesktopAuditLog>> GetAuditLogsAsync(CancellationToken ct = default) =>
        GetAuditLogsAsync(50, ct);

    /// <summary>
    /// [GetAuditLogsAsync] 指定した上限件数でサーバーの監査ログ一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<DesktopAuditLog>> GetAuditLogsAsync(int limit, CancellationToken ct = default)
    {
        DesktopAuditLogPage? page = await GetAuditLogsPagedAsync(
            page: 1,
            pageSize: Math.Clamp(limit, 10, 500),
            ct: ct);
        return page?.Items ?? [];
    }

    /// <summary>
    /// [VerifyAuditIntegrityAsync] 監査ログのハッシュチェーン整合性検証をサーバーへ要求します。
    /// </summary>
    public Task<DesktopAuditIntegrity?> VerifyAuditIntegrityAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopAuditIntegrity>(
            HttpMethod.Post,
            "/api/v1/audit-logs/verify-integrity",
            notifyUnauthorized: false,
            ct: ct);

    /// <summary>
    /// [ExportAuditLogsAsync] 指定された期間・形式で監査ログファイル(CSV / JSON)をダウンロードします。
    /// </summary>
    public Task<DesktopBinaryDownloadResult?> ExportAuditLogsAsync(
        string format = "csv",
        string? from = null,
        string? to = null,
        CancellationToken ct = default)
    {
        string normalizedFormat = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant();
        List<string> q = [$"format={Uri.EscapeDataString(normalizedFormat)}"];
        if (!string.IsNullOrWhiteSpace(from)) q.Add($"from={Uri.EscapeDataString(from.Trim())}");
        if (!string.IsNullOrWhiteSpace(to)) q.Add($"to={Uri.EscapeDataString(to.Trim())}");
        string url = $"/api/v1/audit-logs/export?{string.Join("&", q)}";
        string ext = string.Equals(format, "json", StringComparison.OrdinalIgnoreCase) ? "json" : "csv";
        return SendBinaryDownloadAsync(HttpMethod.Get, url, $"jinraiftpd-audit-logs.{ext}", ct: ct);
    }

    /// <summary>
    /// [GetLogFilesAsync] サーバー側ログディレクトリ内のアクセスログ・システムログファイル一覧を取得します。
    /// </summary>
    public Task<DesktopLogFileList?> GetLogFilesAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopLogFileList>(
            HttpMethod.Get,
            "/api/v1/logs/files",
            ct: ct);

    /// <summary>
    /// [DownloadLogFileAsync] 指定したログファイル(.log / .gz)のバイト列をダウンロードします。
    /// </summary>
    public Task<DesktopBinaryDownloadResult?> DownloadLogFileAsync(
        string fileName,
        CancellationToken ct = default) =>
        SendBinaryDownloadAsync(
            HttpMethod.Get,
            $"/api/v1/logs/files/{Uri.EscapeDataString(fileName)}/download",
            fileName,
            ct: ct);

    /// <summary>
    /// [GetLogFileContentAsync] 指定したログファイル(.log / .gz)の透過プレビュー内容を取得します。
    /// </summary>
    /// <param name="fileName">プレビュー対象のファイル名。</param>
    /// <param name="tailLines">取得する末尾行数(既定 500、サーバー側で 50〜2000 にクランプ)。</param>
    /// <param name="query">行絞り込みキーワード(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ログファイル内容プレビューレスポンス。失敗時は null。</returns>
    public Task<DesktopLogFileContentResponse?> GetLogFileContentAsync(
        string fileName,
        int tailLines = 500,
        string? query = null,
        CancellationToken ct = default)
    {
        List<string> qs = [$"tailLines={tailLines}"];
        if (!string.IsNullOrWhiteSpace(query))
        {
            qs.Add($"query={Uri.EscapeDataString(query.Trim())}");
        }

        string url = $"/api/v1/logs/files/{Uri.EscapeDataString(fileName)}/content?{string.Join("&", qs)}";
        return SendJsonAsync<DesktopLogFileContentResponse>(
            HttpMethod.Get,
            url,
            ct: ct);
    }
}

