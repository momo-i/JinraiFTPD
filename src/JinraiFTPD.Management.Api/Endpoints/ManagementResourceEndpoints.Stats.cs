// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Stats.cs
// 機能概要   : SCR-048 統計情報一覧・SCR-010 本日の統計サマリー・CSV/JSON エクスポート管理 API エンドポイント
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Text.Json;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の統計情報エンドポイントを定義する partial クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapStatsEndpoints] 統計サマリー・転送統計・ログ統計・CSV/JSON エクスポート API を登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapStatsEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/stats/today", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            StatsQueryAndExportService statsService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await statsService.GetTodaySummaryAsync(db, ct));
        });

        group.MapGet("/stats/transfers", async (
            string? granularity,
            string? from,
            string? to,
            string? user,
            string? groupName,
            string? protocol,
            HttpContext http,
            JinraiFtpdDbContext db,
            StatsQueryAndExportService statsService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string? resolvedGroup = string.IsNullOrWhiteSpace(groupName)
                ? http.Request.Query["group"].FirstOrDefault()
                : groupName;

            AdminOperationResult<TransferStatsResponse> res = await statsService.GetTransferStatsAsync(
                db, granularity, from, to, user, resolvedGroup, protocol, ct);
            return res.StatusCode == StatusCodes.Status200OK
                ? Results.Ok(res.Value)
                : Results.Json(new { error = res.Errors.FirstOrDefault() ?? "統計情報の取得に失敗しました。", errors = res.Errors }, statusCode: res.StatusCode);
        });

        group.MapGet("/stats/logs", async (
            string? granularity,
            string? from,
            string? to,
            string? keyword,
            string? level,
            HttpContext http,
            JinraiFtpdDbContext db,
            StatsQueryAndExportService statsService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<LogStatsResponse> res = await statsService.GetLogStatsAsync(
                db, granularity, from, to, keyword, level, ct);
            return res.StatusCode == StatusCodes.Status200OK
                ? Results.Ok(res.Value)
                : Results.Json(new { error = res.Errors.FirstOrDefault() ?? "ログ統計の取得に失敗しました。", errors = res.Errors }, statusCode: res.StatusCode);
        });

        group.MapGet("/stats/export", async (
            string? format,
            string? tab,
            string? granularity,
            string? from,
            string? to,
            string? user,
            string? groupName,
            string? protocol,
            string? keyword,
            string? level,
            HttpContext http,
            JinraiFtpdDbContext db,
            StatsQueryAndExportService statsService,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string? resolvedGroup = string.IsNullOrWhiteSpace(groupName)
                ? http.Request.Query["group"].FirstOrDefault()
                : groupName;

            AdminOperationResult<ExportFileResult> res = await statsService.ExportAsync(
                db, format, tab, granularity, from, to, user, resolvedGroup, protocol, keyword, level, ct);
            if (res.StatusCode != StatusCodes.Status200OK || res.Value is null)
            {
                return Results.Json(new { error = res.Errors.FirstOrDefault() ?? "エクスポートに失敗しました。", errors = res.Errors }, statusCode: res.StatusCode);
            }

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: GetActorId(http),
                    SourceIp: ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                    Action: "STATS_EXPORT",
                    TargetResource: $"stats:{(string.IsNullOrWhiteSpace(tab) ? "transfers" : tab.Trim().ToLowerInvariant())}",
                    Result: "Success",
                    DetailJson: JsonSerializer.Serialize(new
                    {
                        format = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant(),
                        granularity = string.IsNullOrWhiteSpace(granularity) ? "day" : granularity.Trim().ToLowerInvariant(),
                        exportedCount = res.Value.ExportedCount,
                    })),
                ct);

            return Results.File(res.Value.ContentBytes, res.Value.ContentType, res.Value.FileName);
        });
    }
}

