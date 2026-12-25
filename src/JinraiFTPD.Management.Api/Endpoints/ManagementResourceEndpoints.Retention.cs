// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Retention.cs
// 機能概要   : VFS ファイル保持ポリシー（定期アーカイブ設定・ポリシー CRUD・Dry-Run・手動実行・履歴）API エンドポイント
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

using JinraiFTPD.Core;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// VFS ファイル保持ポリシー管理 API エンドポイントをマッピングする partial クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapRetentionEndpoints] <c>/api/v1/retention/*</c> 配下の全 10 エンドポイントを登録します。
    /// </summary>
    private static void MapRetentionEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/retention/settings", async (
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await retentionService.GetSettingsAsync(ct));
        });

        group.MapPut("/retention/settings", async (
            VfsRetentionSettingsDto req,
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            VfsRetentionOperationResult<VfsRetentionSettingsDto> res = await retentionService.UpdateSettingsAsync(
                req,
                GetActorId(http),
                ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                ct);
            return ToRetentionResult(res);
        });

        group.MapGet("/retention/policies", async (
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await retentionService.ListPoliciesWithMountsAsync(ct));
        });

        group.MapPost("/retention/policies", async (
            VfsRetentionPolicyUpsertRequest req,
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            VfsRetentionOperationResult<VfsRetentionPolicyDto> res = await retentionService.CreatePolicyAsync(
                req,
                GetActorId(http),
                ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                ct);
            return ToRetentionResult(res);
        });

        group.MapPut("/retention/policies/{id}", async (
            string id,
            VfsRetentionPolicyUpsertRequest req,
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            VfsRetentionOperationResult<VfsRetentionPolicyDto> res = await retentionService.UpdatePolicyAsync(
                id,
                req,
                GetActorId(http),
                ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                ct);
            return ToRetentionResult(res);
        });

        group.MapDelete("/retention/policies/{id}", async (
            string id,
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            VfsRetentionOperationResult<bool> res = await retentionService.DeletePolicyAsync(
                id,
                GetActorId(http),
                ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                ct);
            return ToRetentionResult(res);
        });

        group.MapPost("/retention/policies/{id}/dry-run", async (
            string id,
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            VfsRetentionOperationResult<VfsRetentionRunResultDto> res = await retentionService.RunPolicyAsync(
                id,
                isDryRun: true,
                trigger: VfsRetentionTriggers.Manual,
                confirmDelete: false,
                GetActorId(http),
                ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                ct);
            return ToRetentionResult(res);
        });

        group.MapPost("/retention/policies/{id}/run", async (
            string id,
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            bool confirmDelete = false;
            if (http.Request.ContentLength is > 0 || http.Request.HasJsonContentType())
            {
                try
                {
                    VfsRetentionRunRequest? req = await http.Request.ReadFromJsonAsync<VfsRetentionRunRequest>(ct);
                    confirmDelete = req?.ConfirmDelete == true;
                }
                catch (System.Text.Json.JsonException)
                {
                    return Results.BadRequest(new { error = "リクエスト JSON の形式が不正です。" });
                }
            }

            VfsRetentionOperationResult<VfsRetentionRunResultDto> res = await retentionService.RunPolicyAsync(
                id,
                isDryRun: false,
                trigger: VfsRetentionTriggers.Manual,
                confirmDelete: confirmDelete,
                GetActorId(http),
                ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                ct);
            return ToRetentionResult(res);
        });

        group.MapPost("/retention/run-all", async (
            bool? dryRun,
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            bool bodyDryRun = false;
            if (http.Request.ContentLength is > 0 || http.Request.HasJsonContentType())
            {
                try
                {
                    VfsRetentionRunAllRequest? req = await http.Request.ReadFromJsonAsync<VfsRetentionRunAllRequest>(ct);
                    bodyDryRun = req?.DryRun == true;
                }
                catch (System.Text.Json.JsonException)
                {
                    return Results.BadRequest(new { error = "リクエスト JSON の形式が不正です。" });
                }
            }

            bool isDryRun = dryRun ?? bodyDryRun;
            VfsRetentionOperationResult<IReadOnlyList<VfsRetentionRunResultDto>> res = await retentionService.RunAllArchivePoliciesAsync(
                isDryRun,
                VfsRetentionTriggers.Manual,
                GetActorId(http),
                ManagementAccessControlService.FormatClientIp(http.Connection.RemoteIpAddress),
                ct);
            return ToRetentionResult(res);
        });

        group.MapGet("/retention/history", async (
            int? limit,
            HttpContext http,
            VfsRetentionService retentionService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await retentionService.GetHistoryAsync(limit ?? 50, ct));
        });
    }

    private static IResult ToRetentionResult<T>(VfsRetentionOperationResult<T> result) => result.StatusCode switch
    {
        StatusCodes.Status200OK => Results.Ok(result.Value),
        StatusCodes.Status201Created => Results.Json(result.Value, statusCode: StatusCodes.Status201Created),
        StatusCodes.Status204NoContent => Results.NoContent(),
        StatusCodes.Status404NotFound => Results.NotFound(new { error = result.ErrorMessage ?? "対象が見つかりません。" }),
        StatusCodes.Status409Conflict => Results.Conflict(new { error = result.ErrorMessage ?? "処理が競合しています。" }),
        _ => Results.BadRequest(new { error = result.ErrorMessage ?? "リクエストが不正です。" }),
    };
}
