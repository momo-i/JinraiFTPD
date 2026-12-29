// ============================================================================
// ファイル名 : ManagementResourceEndpoints.SecurityAndLogs.cs
// 機能概要   : IP ブロック管理・監査ログ検索/改ざん検証/エクスポート・ログファイルダウンロードエンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapSecurityAndLogsEndpoints] 自動/手動 IP ブロック・監査ログ検索/検証/エクスポート・ログファイルダウンロードエンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapSecurityAndLogsEndpoints(RouteGroupBuilder group)
    {
        // Security: Automatic / Manual IP Blocking (SCR-040 Section 9)
        group.MapGet("/security/ip-blocks", async (
            IIpBlockService ipBlockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            IReadOnlyList<IpBlockEntry> list = await ipBlockService.GetActiveBlocksAsync(ct);
            IpBlockItemDto[] dto = list
                .Select(x => new IpBlockItemDto(
                    x.Id,
                    x.IpAddress,
                    x.BlockType,
                    x.Source,
                    x.Reason,
                    x.FailureCount,
                    x.BlockedAtUtc,
                    x.ExpiresAtUtc))
                .ToArray();
            return Results.Ok(dto);
        });

        group.MapPost("/security/ip-blocks", async (
            IpBlockCreateRequest req,
            IIpBlockService ipBlockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string clientIp = AuthEndpoints.GetClientIp(http);
            IpBlockMutationResult res = await ipBlockService.AddManualBlockAsync(
                req.IpAddress,
                req.Reason,
                req.DurationMinutes,
                GetActorId(http),
                clientIp,
                ct);

            if (!res.Success || res.Entry is null)
            {
                return Results.BadRequest(new { error = res.Message });
            }

            IpBlockEntry e = res.Entry;
            return Results.Created(
                $"/api/v1/security/ip-blocks/{Uri.EscapeDataString(e.IpAddress)}",
                new
                {
                    message = res.Message,
                    item = new IpBlockItemDto(
                        e.Id,
                        e.IpAddress,
                        e.BlockType,
                        e.Source,
                        e.Reason,
                        e.FailureCount,
                        e.BlockedAtUtc,
                        e.ExpiresAtUtc),
                });
        });

        group.MapDelete("/security/ip-blocks/{*ip}", async (
            string ip,
            IIpBlockService ipBlockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string decodedIp = Uri.UnescapeDataString(ip ?? string.Empty);
            IpBlockMutationResult res = await ipBlockService.RemoveBlockAsync(
                decodedIp,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            if (!res.Success)
            {
                return res.StatusCode == StatusCodes.Status404NotFound
                    ? Results.NotFound(new { error = res.Message })
                    : Results.BadRequest(new { error = res.Message });
            }

            return Results.Ok(new { message = res.Message, ipAddress = decodedIp });
        });

        group.MapDelete("/security/ip-blocks", async (
            IIpBlockService ipBlockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            int count = await ipBlockService.ClearAllBlocksAsync(
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            return Results.Ok(new IpBlockClearResponse(
                count,
                count == 0
                    ? "現在ブロック中の IP アドレスはありません。"
                    : $"{count} 件の IP ブロックをすべて解除しました。"));
        });

        // Audit Logs
        group.MapGet("/audit-logs", async (HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            DateTimeOffset? fromUtc = null;
            if (http.Request.Query.TryGetValue("fromUtc", out Microsoft.Extensions.Primitives.StringValues rawFrom)
                && !string.IsNullOrWhiteSpace(rawFrom.ToString()))
            {
                if (!DateTimeOffset.TryParse(rawFrom.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsedFrom))
                {
                    return Results.BadRequest(new { error = "開始日時 (fromUtc) は有効な UTC ISO 8601 形式で指定してください。" });
                }
                fromUtc = parsedFrom.ToUniversalTime();
            }

            DateTimeOffset? toUtc = null;
            if (http.Request.Query.TryGetValue("toUtc", out Microsoft.Extensions.Primitives.StringValues rawTo)
                && !string.IsNullOrWhiteSpace(rawTo.ToString()))
            {
                if (!DateTimeOffset.TryParse(rawTo.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset parsedTo))
                {
                    return Results.BadRequest(new { error = "終了日時 (toUtc) は有効な UTC ISO 8601 形式で指定してください。" });
                }
                toUtc = parsedTo.ToUniversalTime();
            }

            if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
            {
                return Results.BadRequest(new { error = "開始日時 (fromUtc) は終了日時 (toUtc) 以前を指定してください。" });
            }

            int page = 1;
            if (http.Request.Query.TryGetValue("page", out Microsoft.Extensions.Primitives.StringValues rawPage)
                && !string.IsNullOrWhiteSpace(rawPage.ToString()))
            {
                if (!int.TryParse(rawPage.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPage) || parsedPage < 1)
                {
                    return Results.BadRequest(new { error = "ページ番号 (page) は 1 以上の整数で指定してください。" });
                }
                page = parsedPage;
            }

            int pageSize = AuditLogQueryService.DefaultPageSize;
            if (http.Request.Query.TryGetValue("pageSize", out Microsoft.Extensions.Primitives.StringValues rawPageSize)
                && !string.IsNullOrWhiteSpace(rawPageSize.ToString()))
            {
                if (!int.TryParse(rawPageSize.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSize))
                {
                    return Results.BadRequest(new { error = "表示件数 (pageSize) は 10〜500 の整数で指定してください。" });
                }
                pageSize = Math.Clamp(parsedSize, AuditLogQueryService.MinPageSize, AuditLogQueryService.MaxPageSize);
            }
            else if (http.Request.Query.TryGetValue("limit", out Microsoft.Extensions.Primitives.StringValues rawLimit)
                && int.TryParse(rawLimit.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLimit))
            {
                pageSize = Math.Clamp(parsedLimit, AuditLogQueryService.MinPageSize, AuditLogQueryService.MaxPageSize);
            }

            string? category = http.Request.Query.TryGetValue("category", out Microsoft.Extensions.Primitives.StringValues rawCategory)
                ? rawCategory.ToString()
                : null;
            string? result = http.Request.Query.TryGetValue("result", out Microsoft.Extensions.Primitives.StringValues rawResult)
                ? rawResult.ToString()
                : null;
            string? keyword = http.Request.Query.TryGetValue("keyword", out Microsoft.Extensions.Primitives.StringValues rawKeyword)
                ? rawKeyword.ToString()
                : (http.Request.Query.TryGetValue("q", out Microsoft.Extensions.Primitives.StringValues rawQ) ? rawQ.ToString() : null);

            AuditLogPageResponse response = await AuditLogQueryService.QueryAsync(
                db,
                new AuditLogQueryParameters(
                    FromUtc: fromUtc,
                    ToUtc: toUtc,
                    Page: page,
                    PageSize: pageSize,
                    Category: category,
                    Result: result,
                    Keyword: keyword),
                ct);
            return Results.Ok(response);
        });

        group.MapPost("/audit-logs/verify-integrity", async (HttpContext http, IAuditLogService audit, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            if (audit is AuditLogService concreteAudit)
            {
                AuditLogService.AuditIntegrityDetailedResult detail = await concreteAudit.VerifyIntegrityDetailedAsync(ct);
                return Results.Ok(new AuditIntegrityResponse(
                    detail.IsValid,
                    detail.CheckedCount,
                    detail.VerifiedAtUtc,
                    detail.FirstEntryHash,
                    detail.LastEntryHash,
                    detail.MismatchRecordId,
                    detail.ExpectedPrevHash,
                    detail.ActualPrevHash));
            }

            VfsResult<bool> valid = await audit.VerifyIntegrityAsync(ct);
            int count = await db.AuditLogs.AsNoTracking().CountAsync(ct);
            return Results.Ok(new AuditIntegrityResponse(valid.IsSuccess && valid.Value, count, DateTimeOffset.UtcNow));
        });

        group.MapGet("/audit-logs/export", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            LogExportService logExport,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string? format = http.Request.Query.TryGetValue("format", out Microsoft.Extensions.Primitives.StringValues rawFmt)
                ? rawFmt.ToString()
                : "csv";
            string? from = http.Request.Query.TryGetValue("from", out Microsoft.Extensions.Primitives.StringValues rawFrom)
                ? rawFrom.ToString()
                : (http.Request.Query.TryGetValue("fromUtc", out Microsoft.Extensions.Primitives.StringValues rawFromUtc) ? rawFromUtc.ToString() : null);
            string? to = http.Request.Query.TryGetValue("to", out Microsoft.Extensions.Primitives.StringValues rawTo)
                ? rawTo.ToString()
                : (http.Request.Query.TryGetValue("toUtc", out Microsoft.Extensions.Primitives.StringValues rawToUtc) ? rawToUtc.ToString() : null);

            AdminOperationResult<ExportFileResult> res = await logExport.ExportAuditLogsAsync(db, format, from, to, ct);
            if (res.StatusCode == StatusCodes.Status200OK && res.Value is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "AUDIT_LOG_EXPORT",
                    "audit_logs",
                    "Success",
                    JsonSerializer.Serialize(new { format = format?.Trim().ToLowerInvariant() ?? "csv", from, to, count = res.Value.ExportedCount })), ct);
                return Results.File(res.Value.ContentBytes, res.Value.ContentType, res.Value.FileName);
            }

            return ToAdminOperationResult(res, _ => Results.Ok());
        });

        group.MapGet("/logs/files", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            LogExportService logExport,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            LogFileListResponse list = await logExport.ListLogFilesAsync(db, ct);
            return Results.Ok(list);
        });

        group.MapGet("/logs/files/{fileName}/download", async (
            string fileName,
            HttpContext http,
            JinraiFtpdDbContext db,
            LogExportService logExport,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<ExportFileResult> res = await logExport.ReadLogFileForDownloadAsync(db, fileName, ct);
            return ToAdminOperationResult(
                res,
                file => Results.File(file.ContentBytes, file.ContentType, file.FileName));
        });

        group.MapGet("/logs/files/{fileName}/content", async (
            string fileName,
            HttpContext http,
            JinraiFtpdDbContext db,
            LogExportService logExport,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            int? tailLines = null;
            if (http.Request.Query.TryGetValue("tailLines", out Microsoft.Extensions.Primitives.StringValues rawTail)
                && int.TryParse(rawTail.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedTail))
            {
                tailLines = parsedTail;
            }

            string? query = http.Request.Query.TryGetValue("query", out Microsoft.Extensions.Primitives.StringValues rawQuery)
                ? rawQuery.ToString()
                : null;

            AdminOperationResult<LogFileContentResponse> res = await logExport.ReadLogFileContentAsync(db, fileName, tailLines, query, ct);
            return ToAdminOperationResult(res, Results.Ok);
        });
    }
}
