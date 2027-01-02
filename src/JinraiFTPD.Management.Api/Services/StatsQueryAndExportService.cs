// ============================================================================
// ファイル名 : StatsQueryAndExportService.cs
// 機能概要   : daily_rollup_stats を displayTimeZone 境界で日/月/年別集約し、UTF-8 BOM 付き CSV / JSON でエクスポートするサービス
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [StatsQueryAndExportService] 統計情報一覧 (<c>SCR-048</c>) とダッシュボードサマリーの集約クエリおよびエクスポート機能を提供します。
/// </summary>
public sealed class StatsQueryAndExportService(
    IDailyRollupStatsRecorder rollupRecorder,
    TimeProvider? timeProvider = null)
{
    private static readonly JsonSerializerOptions PrettyJsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// [GetTodaySummaryAsync] 現在の表示タイムゾーンにおける「本日」の統計サマリーを返します。
    /// </summary>
    public async Task<TodayStatsSummaryResponse> GetTodaySummaryAsync(JinraiFtpdDbContext db, CancellationToken ct = default)
    {
        await rollupRecorder.FlushAsync(ct);

        string displayTimeZone = await LoadDisplayTimeZoneAsync(db, ct);
        TimeZoneInfo tz = DisplayTimeZoneHelper.ResolveTimeZone(displayTimeZone);
        DateOnly today = DisplayTimeZoneHelper.GetTodayDate(_time.GetUtcNow(), displayTimeZone);

        List<DailyRollupStatEntity> rows = await QueryRollupRowsForLocalDateRangeAsync(db, today, today, ct);

        long uploadBytes = 0;
        long downloadBytes = 0;
        long transferCount = 0;
        long transferErrorCount = 0;
        long loginSuccess = 0;
        long loginFailure = 0;
        long ipBlockCount = 0;
        long warnErrorLogCount = 0;

        foreach (DailyRollupStatEntity r in rows)
        {
            if (ResolveLocalDate(r, tz) != today)
            {
                continue;
            }

            switch (r.Category)
            {
                case DailyRollupCategories.Transfer:
                    uploadBytes += r.UploadBytes;
                    downloadBytes += r.DownloadBytes;
                    transferCount += r.TransferCount;
                    transferErrorCount += r.ErrorCount;
                    break;
                case DailyRollupCategories.Access:
                {
                    (string eventType, _) = DailyRollupCategories.DecodeAccessKey(r.DimensionKey);
                    if (eventType == "LOGIN_SUCCESS") loginSuccess += r.EventCount;
                    else if (eventType == "LOGIN_FAILURE") loginFailure += r.EventCount;
                    else if (eventType == "IP_BLOCK") ipBlockCount += r.EventCount;
                    break;
                }
                case DailyRollupCategories.System:
                {
                    string lvl = r.DimensionKey.Trim().ToUpperInvariant();
                    if (lvl is "WARN" or "ERROR" or "FATAL")
                    {
                        warnErrorLogCount += r.EventCount;
                    }
                    break;
                }
            }
        }

        return new TodayStatsSummaryResponse(
            DateDisplay: today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DisplayTimeZone: displayTimeZone,
            UploadBytes: uploadBytes,
            DownloadBytes: downloadBytes,
            TransferCount: transferCount,
            TransferErrorCount: transferErrorCount,
            LoginSuccessCount: loginSuccess,
            LoginFailureCount: loginFailure,
            IpBlockCount: ipBlockCount,
            WarnErrorLogCount: warnErrorLogCount);
    }

    /// <summary>
    /// [GetTransferStatsAsync] 年 / 月 / 日別のユーザー別転送統計を集約して返します。
    /// </summary>
    public async Task<AdminOperationResult<TransferStatsResponse>> GetTransferStatsAsync(
        JinraiFtpdDbContext db,
        string? granularity,
        string? rawFrom,
        string? rawTo,
        string? userFilter,
        string? groupFilter,
        string? protocolFilter,
        CancellationToken ct = default)
    {
        await rollupRecorder.FlushAsync(ct);

        string displayTimeZone = await LoadDisplayTimeZoneAsync(db, ct);
        if (!TryResolvePeriodFilter(granularity, rawFrom, rawTo, displayTimeZone, out string normGranularity, out DateOnly fromDate, out DateOnly toDate, out string? err))
        {
            return new AdminOperationResult<TransferStatsResponse>(StatusCodes.Status400BadRequest, null, [err!]);
        }

        TimeZoneInfo tz = DisplayTimeZoneHelper.ResolveTimeZone(displayTimeZone);
        List<DailyRollupStatEntity> rawRows = await QueryRollupRowsForLocalDateRangeAsync(
            db, fromDate, toDate, ct, DailyRollupCategories.Transfer);

        string userNeedle = userFilter?.Trim() ?? string.Empty;
        string groupNeedle = groupFilter?.Trim() ?? string.Empty;
        string protoNeedle = protocolFilter?.Trim().ToUpperInvariant() ?? string.Empty;

        var availableGroups = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var rowAgg = new Dictionary<(string Period, string User, string Group, string Proto), (long Dl, long Ul, long Count, long Err)>();
        var seriesAgg = new SortedDictionary<string, (long Dl, long Ul, long Count, long Err)>(StringComparer.Ordinal);
        var uniqueUsers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalUl = 0;
        long totalDl = 0;
        long totalCount = 0;
        long totalErr = 0;

        foreach (DailyRollupStatEntity r in rawRows)
        {
            DateOnly localDate = ResolveLocalDate(r, tz);
            if (localDate < fromDate || localDate > toDate)
            {
                continue;
            }

            (string proto, string grp) = DailyRollupCategories.DecodeTransferSub(r.DimensionSub);
            if (!string.IsNullOrWhiteSpace(grp) && grp != "-")
            {
                availableGroups.Add(grp);
            }

            if (!string.IsNullOrEmpty(userNeedle) && !r.DimensionKey.Contains(userNeedle, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!string.IsNullOrEmpty(groupNeedle) && !string.Equals(groupNeedle, "ALL", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(grp, groupNeedle, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!string.IsNullOrEmpty(protoNeedle) && protoNeedle != "ALL"
                && !string.Equals(proto, protoNeedle, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string period = FormatPeriodBucket(localDate, normGranularity);
            var key = (period, r.DimensionKey, grp, proto);
            if (rowAgg.TryGetValue(key, out var existing))
            {
                rowAgg[key] = (existing.Dl + r.DownloadBytes, existing.Ul + r.UploadBytes, existing.Count + r.TransferCount, existing.Err + r.ErrorCount);
            }
            else
            {
                rowAgg[key] = (r.DownloadBytes, r.UploadBytes, r.TransferCount, r.ErrorCount);
            }

            if (seriesAgg.TryGetValue(period, out var sExisting))
            {
                seriesAgg[period] = (sExisting.Dl + r.DownloadBytes, sExisting.Ul + r.UploadBytes, sExisting.Count + r.TransferCount, sExisting.Err + r.ErrorCount);
            }
            else
            {
                seriesAgg[period] = (r.DownloadBytes, r.UploadBytes, r.TransferCount, r.ErrorCount);
            }

            uniqueUsers.Add(r.DimensionKey);
            totalDl += r.DownloadBytes;
            totalUl += r.UploadBytes;
            totalCount += r.TransferCount;
            totalErr += r.ErrorCount;
        }

        TransferStatRowDto[] items = rowAgg
            .OrderByDescending(static kv => kv.Key.Period, StringComparer.Ordinal)
            .ThenByDescending(static kv => kv.Value.Dl + kv.Value.Ul)
            .ThenBy(static kv => kv.Key.User, StringComparer.OrdinalIgnoreCase)
            .Select(static kv => new TransferStatRowDto(
                kv.Key.Period, kv.Key.User, kv.Key.Group, kv.Key.Proto,
                kv.Value.Dl, kv.Value.Ul, kv.Value.Count, kv.Value.Err))
            .ToArray();

        TransferStatsSeriesPointDto[] series = seriesAgg
            .Select(static kv => new TransferStatsSeriesPointDto(kv.Key, kv.Value.Ul, kv.Value.Dl, kv.Value.Count, kv.Value.Err))
            .ToArray();

        DateTimeOffset nowUtc = _time.GetUtcNow();
        return new AdminOperationResult<TransferStatsResponse>(
            StatusCodes.Status200OK,
            new TransferStatsResponse(
                Granularity: normGranularity,
                DisplayTimeZone: displayTimeZone,
                FromDate: fromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ToDate: toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                GeneratedAtUtc: nowUtc,
                GeneratedAtDisplay: DisplayTimeZoneHelper.FormatTimestamp(nowUtc, displayTimeZone),
                Summary: new TransferStatsSummaryDto(totalUl, totalDl, totalCount, totalErr, uniqueUsers.Count),
                Series: series,
                Items: items,
                AvailableGroups: availableGroups.ToArray()),
            []);
    }

    /// <summary>
    /// [GetLogStatsAsync] 年 / 月 / 日別のアクセスログ統計およびシステムログ統計を集約して返します。
    /// </summary>
    public async Task<AdminOperationResult<LogStatsResponse>> GetLogStatsAsync(
        JinraiFtpdDbContext db,
        string? granularity,
        string? rawFrom,
        string? rawTo,
        string? keywordFilter,
        string? levelFilter,
        CancellationToken ct = default)
    {
        await rollupRecorder.FlushAsync(ct);

        string displayTimeZone = await LoadDisplayTimeZoneAsync(db, ct);
        if (!TryResolvePeriodFilter(granularity, rawFrom, rawTo, displayTimeZone, out string normGranularity, out DateOnly fromDate, out DateOnly toDate, out string? err))
        {
            return new AdminOperationResult<LogStatsResponse>(StatusCodes.Status400BadRequest, null, [err!]);
        }

        TimeZoneInfo tz = DisplayTimeZoneHelper.ResolveTimeZone(displayTimeZone);
        List<DailyRollupStatEntity> rawRows = await QueryRollupRowsForLocalDateRangeAsync(db, fromDate, toDate, ct);

        string keyword = keywordFilter?.Trim() ?? string.Empty;
        string levelNeedle = levelFilter?.Trim().ToUpperInvariant() ?? string.Empty;

        var accessRowAgg = new Dictionary<(string Period, string EventType, string Target, string Component), (long Events, long Errors)>();
        var accessSeriesAgg = new SortedDictionary<string, (long Ok, long Fail, long Block, long Acl, long Total)>(StringComparer.Ordinal);
        long accOk = 0, accFail = 0, accBlock = 0, accAcl = 0, accTotal = 0;

        var sysRowAgg = new Dictionary<(string Period, string Level, string Component), (long Events, long Errors)>();
        var sysSeriesAgg = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
        long[] sysTotals = new long[7]; // TRACE, DEBUG, INFO, NOTICE, WARN, ERROR, FATAL

        foreach (DailyRollupStatEntity r in rawRows)
        {
            DateOnly localDate = ResolveLocalDate(r, tz);
            if (localDate < fromDate || localDate > toDate)
            {
                continue;
            }

            string period = FormatPeriodBucket(localDate, normGranularity);

            if (r.Category == DailyRollupCategories.Access)
            {
                (string eventType, string target) = DailyRollupCategories.DecodeAccessKey(r.DimensionKey);
                string comp = string.IsNullOrWhiteSpace(r.DimensionSub) ? "System" : r.DimensionSub;
                if (!string.IsNullOrEmpty(keyword)
                    && !eventType.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    && !target.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    && !comp.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var key = (period, eventType, target, comp);
                if (accessRowAgg.TryGetValue(key, out var existing))
                {
                    accessRowAgg[key] = (existing.Events + r.EventCount, existing.Errors + r.ErrorCount);
                }
                else
                {
                    accessRowAgg[key] = (r.EventCount, r.ErrorCount);
                }

                if (!accessSeriesAgg.TryGetValue(period, out var s))
                {
                    s = default;
                }

                long okAdd = eventType == "LOGIN_SUCCESS" ? r.EventCount : 0;
                long failAdd = eventType == "LOGIN_FAILURE" ? r.EventCount : 0;
                long blockAdd = eventType == "IP_BLOCK" ? r.EventCount : 0;
                long aclAdd = eventType == "ACL_DENIED" ? r.EventCount : 0;
                accessSeriesAgg[period] = (s.Ok + okAdd, s.Fail + failAdd, s.Block + blockAdd, s.Acl + aclAdd, s.Total + r.EventCount);

                accOk += okAdd;
                accFail += failAdd;
                accBlock += blockAdd;
                accAcl += aclAdd;
                accTotal += r.EventCount;
            }
            else if (r.Category == DailyRollupCategories.System)
            {
                string lvl = r.DimensionKey.Trim().ToUpperInvariant();
                string comp = string.IsNullOrWhiteSpace(r.DimensionSub) ? "SYSTEM" : r.DimensionSub;
                if (!string.IsNullOrEmpty(levelNeedle) && levelNeedle != "ALL" && !string.Equals(lvl, levelNeedle, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(keyword)
                    && !lvl.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    && !comp.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var key = (period, lvl, comp);
                if (sysRowAgg.TryGetValue(key, out var existing))
                {
                    sysRowAgg[key] = (existing.Events + r.EventCount, existing.Errors + r.ErrorCount);
                }
                else
                {
                    sysRowAgg[key] = (r.EventCount, r.ErrorCount);
                }

                int lvlIdx = LevelToIndex(lvl);
                if (!sysSeriesAgg.TryGetValue(period, out long[]? buckets))
                {
                    buckets = new long[7];
                    sysSeriesAgg[period] = buckets;
                }

                if (lvlIdx >= 0)
                {
                    buckets[lvlIdx] += r.EventCount;
                    sysTotals[lvlIdx] += r.EventCount;
                }
            }
        }

        AccessStatRowDto[] accessItems = accessRowAgg
            .OrderByDescending(static kv => kv.Key.Period, StringComparer.Ordinal)
            .ThenByDescending(static kv => kv.Value.Events)
            .Select(static kv => new AccessStatRowDto(
                kv.Key.Period, kv.Key.EventType, kv.Key.Target, kv.Key.Component, kv.Value.Events, kv.Value.Errors))
            .ToArray();

        AccessStatsSeriesPointDto[] accessSeries = accessSeriesAgg
            .Select(static kv => new AccessStatsSeriesPointDto(kv.Key, kv.Value.Ok, kv.Value.Fail, kv.Value.Block, kv.Value.Acl, kv.Value.Total))
            .ToArray();

        SystemStatRowDto[] sysItems = sysRowAgg
            .OrderByDescending(static kv => kv.Key.Period, StringComparer.Ordinal)
            .ThenByDescending(static kv => LevelToIndex(kv.Key.Level))
            .ThenByDescending(static kv => kv.Value.Events)
            .Select(static kv => new SystemStatRowDto(kv.Key.Period, kv.Key.Level, kv.Key.Component, kv.Value.Events, kv.Value.Errors))
            .ToArray();

        SystemStatsSeriesPointDto[] sysSeries = sysSeriesAgg
            .Select(static kv => new SystemStatsSeriesPointDto(
                kv.Key, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3], kv.Value[4], kv.Value[5], kv.Value[6]))
            .ToArray();

        long sysAllTotal = sysTotals.Sum();
        DateTimeOffset nowUtc = _time.GetUtcNow();
        return new AdminOperationResult<LogStatsResponse>(
            StatusCodes.Status200OK,
            new LogStatsResponse(
                Granularity: normGranularity,
                DisplayTimeZone: displayTimeZone,
                FromDate: fromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ToDate: toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                GeneratedAtUtc: nowUtc,
                GeneratedAtDisplay: DisplayTimeZoneHelper.FormatTimestamp(nowUtc, displayTimeZone),
                AccessSummary: new AccessStatsSummaryDto(accOk, accFail, accBlock, accAcl, accTotal),
                AccessSeries: accessSeries,
                AccessItems: accessItems,
                SystemSummary: new SystemStatsSummaryDto(
                    sysTotals[0], sysTotals[1], sysTotals[2], sysTotals[3], sysTotals[4], sysTotals[5], sysTotals[6], sysAllTotal),
                SystemSeries: sysSeries,
                SystemItems: sysItems),
            []);
    }

    /// <summary>
    /// [ExportAsync] 現在のフィルタ条件そのままを UTF-8 BOM 付き CSV または整形 JSON で出力します。
    /// </summary>
    public async Task<AdminOperationResult<ExportFileResult>> ExportAsync(
        JinraiFtpdDbContext db,
        string? format,
        string? tab,
        string? granularity,
        string? rawFrom,
        string? rawTo,
        string? userFilter,
        string? groupFilter,
        string? protocolFilter,
        string? keywordFilter,
        string? levelFilter,
        CancellationToken ct = default)
    {
        string normFormat = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant();
        if (normFormat is not ("csv" or "json"))
        {
            return new AdminOperationResult<ExportFileResult>(
                StatusCodes.Status400BadRequest,
                null,
                ["出力形式は csv または json を指定してください。"]);
        }

        string normTab = string.IsNullOrWhiteSpace(tab) ? "transfers" : tab.Trim().ToLowerInvariant();
        if (normTab is not ("transfers" or "access" or "system"))
        {
            return new AdminOperationResult<ExportFileResult>(
                StatusCodes.Status400BadRequest,
                null,
                ["出力対象タブは transfers / access / system のいずれかを指定してください。"]);
        }

        string stamp = _time.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        if (normTab == "transfers")
        {
            AdminOperationResult<TransferStatsResponse> stats = await GetTransferStatsAsync(
                db, granularity, rawFrom, rawTo, userFilter, groupFilter, protocolFilter, ct);
            if (stats.StatusCode != StatusCodes.Status200OK || stats.Value is null)
            {
                return new AdminOperationResult<ExportFileResult>(stats.StatusCode, null, stats.Errors);
            }

            if (normFormat == "json")
            {
                byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(stats.Value, PrettyJsonOpts));
                return new AdminOperationResult<ExportFileResult>(
                    StatusCodes.Status200OK,
                    new ExportFileResult(json, "application/json; charset=utf-8", $"jinraiftpd-stats-transfers-{stamp}.json", stats.Value.Items.Count),
                    []);
            }

            var sb = new StringBuilder();
            sb.Append("期間,ユーザー名,グループ,プロトコル,ダウンロード(Bytes),アップロード(Bytes),転送回数,エラー/中断件数,タイムゾーン,出力日時\r\n");
            foreach (TransferStatRowDto row in stats.Value.Items)
            {
                sb.Append(EscapeCsvCell(row.Period)).Append(',')
                    .Append(EscapeCsvCell(row.Username)).Append(',')
                    .Append(EscapeCsvCell(row.GroupName)).Append(',')
                    .Append(EscapeCsvCell(row.Protocol)).Append(',')
                    .Append(row.DownloadBytes.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(row.UploadBytes.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(row.TransferCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(row.ErrorCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(EscapeCsvCell(stats.Value.DisplayTimeZone)).Append(',')
                    .Append(EscapeCsvCell(stats.Value.GeneratedAtDisplay)).Append("\r\n");
            }

            return new AdminOperationResult<ExportFileResult>(
                StatusCodes.Status200OK,
                new ExportFileResult(EncodeUtf8WithBom(sb.ToString()), "text/csv; charset=utf-8", $"jinraiftpd-stats-transfers-{stamp}.csv", stats.Value.Items.Count),
                []);
        }

        AdminOperationResult<LogStatsResponse> logStats = await GetLogStatsAsync(
            db, granularity, rawFrom, rawTo, keywordFilter, levelFilter, ct);
        if (logStats.StatusCode != StatusCodes.Status200OK || logStats.Value is null)
        {
            return new AdminOperationResult<ExportFileResult>(logStats.StatusCode, null, logStats.Errors);
        }

        if (normTab == "access")
        {
            if (normFormat == "json")
            {
                var payload = new
                {
                    logStats.Value.Granularity,
                    logStats.Value.DisplayTimeZone,
                    logStats.Value.FromDate,
                    logStats.Value.ToDate,
                    logStats.Value.GeneratedAtUtc,
                    logStats.Value.GeneratedAtDisplay,
                    summary = logStats.Value.AccessSummary,
                    series = logStats.Value.AccessSeries,
                    items = logStats.Value.AccessItems,
                };
                byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, PrettyJsonOpts));
                return new AdminOperationResult<ExportFileResult>(
                    StatusCodes.Status200OK,
                    new ExportFileResult(json, "application/json; charset=utf-8", $"jinraiftpd-stats-access-{stamp}.json", logStats.Value.AccessItems.Count),
                    []);
            }

            var sb = new StringBuilder();
            sb.Append("期間,イベント種別,対象(IP/パス),コンポーネント,件数,エラー件数,タイムゾーン,出力日時\r\n");
            foreach (AccessStatRowDto row in logStats.Value.AccessItems)
            {
                sb.Append(EscapeCsvCell(row.Period)).Append(',')
                    .Append(EscapeCsvCell(row.EventType)).Append(',')
                    .Append(EscapeCsvCell(row.Target)).Append(',')
                    .Append(EscapeCsvCell(row.Component)).Append(',')
                    .Append(row.EventCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(row.ErrorCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(EscapeCsvCell(logStats.Value.DisplayTimeZone)).Append(',')
                    .Append(EscapeCsvCell(logStats.Value.GeneratedAtDisplay)).Append("\r\n");
            }

            return new AdminOperationResult<ExportFileResult>(
                StatusCodes.Status200OK,
                new ExportFileResult(EncodeUtf8WithBom(sb.ToString()), "text/csv; charset=utf-8", $"jinraiftpd-stats-access-{stamp}.csv", logStats.Value.AccessItems.Count),
                []);
        }

        if (normFormat == "json")
        {
            var payload = new
            {
                logStats.Value.Granularity,
                logStats.Value.DisplayTimeZone,
                logStats.Value.FromDate,
                logStats.Value.ToDate,
                logStats.Value.GeneratedAtUtc,
                logStats.Value.GeneratedAtDisplay,
                summary = logStats.Value.SystemSummary,
                series = logStats.Value.SystemSeries,
                items = logStats.Value.SystemItems,
            };
            byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, PrettyJsonOpts));
            return new AdminOperationResult<ExportFileResult>(
                StatusCodes.Status200OK,
                new ExportFileResult(json, "application/json; charset=utf-8", $"jinraiftpd-stats-system-{stamp}.json", logStats.Value.SystemItems.Count),
                []);
        }

        var sysSb = new StringBuilder();
        sysSb.Append("期間,ログレベル,カテゴリ,件数,警告/エラー件数,タイムゾーン,出力日時\r\n");
        foreach (SystemStatRowDto row in logStats.Value.SystemItems)
        {
            sysSb.Append(EscapeCsvCell(row.Period)).Append(',')
                .Append(EscapeCsvCell(row.Level)).Append(',')
                .Append(EscapeCsvCell(row.Component)).Append(',')
                .Append(row.EventCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(row.ErrorCount.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(EscapeCsvCell(logStats.Value.DisplayTimeZone)).Append(',')
                .Append(EscapeCsvCell(logStats.Value.GeneratedAtDisplay)).Append("\r\n");
        }

        return new AdminOperationResult<ExportFileResult>(
            StatusCodes.Status200OK,
            new ExportFileResult(EncodeUtf8WithBom(sysSb.ToString()), "text/csv; charset=utf-8", $"jinraiftpd-stats-system-{stamp}.csv", logStats.Value.SystemItems.Count),
            []);
    }

    private async Task<List<DailyRollupStatEntity>> QueryRollupRowsForLocalDateRangeAsync(
        JinraiFtpdDbContext db,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken ct,
        string? category = null)
    {
        // UTC±14 オフセット境界を漏れなくカバーするため前後 1 日の余裕を持ってインデックス検索する
        string minUtc = fromDate.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string maxUtc = toDate.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        IQueryable<DailyRollupStatEntity> q = db.DailyRollupStats
            .AsNoTracking()
            .Where(x => string.Compare(x.StatDateUtc, minUtc) >= 0 && string.Compare(x.StatDateUtc, maxUtc) <= 0);
        if (!string.IsNullOrEmpty(category))
        {
            q = q.Where(x => x.Category == category);
        }

        return await q.ToListAsync(ct);
    }

    private bool TryResolvePeriodFilter(
        string? granularity,
        string? rawFrom,
        string? rawTo,
        string displayTimeZone,
        out string normGranularity,
        out DateOnly fromDate,
        out DateOnly toDate,
        out string? error)
    {
        error = null;
        normGranularity = string.IsNullOrWhiteSpace(granularity) ? "day" : granularity.Trim().ToLowerInvariant();
        if (normGranularity is not ("day" or "month" or "year"))
        {
            fromDate = default;
            toDate = default;
            error = "集計粒度は day / month / year のいずれかを指定してください。";
            return false;
        }

        DateOnly today = DisplayTimeZoneHelper.GetTodayDate(_time.GetUtcNow(), displayTimeZone);
        if (string.IsNullOrWhiteSpace(rawTo))
        {
            toDate = today;
        }
        else if (!DateOnly.TryParseExact(rawTo.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out toDate))
        {
            fromDate = default;
            error = "終了日は yyyy-MM-dd 形式で指定してください。";
            return false;
        }

        if (string.IsNullOrWhiteSpace(rawFrom))
        {
            fromDate = normGranularity switch
            {
                "year" => toDate.AddYears(-4),
                "month" => toDate.AddMonths(-11),
                _ => toDate.AddDays(-29),
            };
        }
        else if (!DateOnly.TryParseExact(rawFrom.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out fromDate))
        {
            error = "開始日は yyyy-MM-dd 形式で指定してください。";
            return false;
        }

        if (fromDate > toDate)
        {
            error = "開始日は終了日以前を指定してください。";
            return false;
        }

        return true;
    }

    private static DateOnly ResolveLocalDate(DailyRollupStatEntity row, TimeZoneInfo tz)
    {
        DateTimeOffset utcAnchor;
        if (DateOnly.TryParseExact(row.StatDateUtc, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsedDate))
        {
            DateTimeOffset updatedUtc = row.UpdatedAt.ToUniversalTime();
            if (DateOnly.FromDateTime(updatedUtc.UtcDateTime) == parsedDate)
            {
                utcAnchor = updatedUtc;
            }
            else
            {
                utcAnchor = new DateTimeOffset(parsedDate.Year, parsedDate.Month, parsedDate.Day, 0, 0, 0, TimeSpan.Zero);
            }
        }
        else
        {
            utcAnchor = row.UpdatedAt.ToUniversalTime();
        }

        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcAnchor, tz).DateTime);
    }

    private static string FormatPeriodBucket(DateOnly localDate, string granularity) =>
        granularity switch
        {
            "year" => localDate.ToString("yyyy", CultureInfo.InvariantCulture),
            "month" => localDate.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            _ => localDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };

    private static int LevelToIndex(string level) =>
        level.ToUpperInvariant() switch
        {
            "TRACE" => 0,
            "DEBUG" => 1,
            "INFO" => 2,
            "NOTICE" => 3,
            "WARN" => 4,
            "ERROR" => 5,
            "FATAL" => 6,
            _ => 2,
        };

    private static async Task<string> LoadDisplayTimeZoneAsync(JinraiFtpdDbContext db, CancellationToken ct)
    {
        try
        {
            SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
            if (setting is not null && !string.IsNullOrWhiteSpace(setting.Value))
            {
                using JsonDocument doc = JsonDocument.Parse(setting.Value);
                if (doc.RootElement.TryGetProperty("displayTimeZone", out JsonElement tzEl)
                    && tzEl.ValueKind == JsonValueKind.String)
                {
                    return DisplayTimeZoneHelper.Normalize(tzEl.GetString());
                }
            }
        }
        catch
        {
            // Fallback to auto
        }

        return DisplayTimeZoneHelper.Auto;
    }

    private static byte[] EncodeUtf8WithBom(string text)
    {
        byte[] preamble = Encoding.UTF8.GetPreamble();
        byte[] body = Encoding.UTF8.GetBytes(text);
        byte[] result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    private static string EscapeCsvCell(string? value)
    {
        string raw = value ?? string.Empty;
        if (raw.Length > 0 && raw != "-" && (raw[0] == '=' || raw[0] == '+' || raw[0] == '@' || raw[0] == '\t'))
        {
            raw = "'" + raw;
        }

        if (raw.Contains('"') || raw.Contains(',') || raw.Contains('\r') || raw.Contains('\n'))
        {
            return "\"" + raw.Replace("\"", "\"\"") + "\"";
        }

        return raw;
    }
}

