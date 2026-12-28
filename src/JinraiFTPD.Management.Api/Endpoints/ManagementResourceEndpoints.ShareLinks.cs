// ============================================================================
// ファイル名 : ManagementResourceEndpoints.ShareLinks.cs
// 機能概要   : セキュア共有リンクの管理 API エンドポイント (一覧・作成・詳細・失効・削除)
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Security.Claims;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API のセキュア共有リンク管理エンドポイントを登録します。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapShareLinkEndpoints] /api/v1/share-links 配下の管理エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapShareLinkEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/share-links", async (
            HttpContext http,
            ShareLinkService shareLinkService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            IReadOnlyList<ShareLinkDto> items = await shareLinkService.ListAsync(ct);
            return Results.Ok(items);
        });

        group.MapGet("/share-links/vfs-browse", async (
            Guid ownerUserId,
            string? path,
            HttpContext http,
            ShareLinkTransferService transferService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<ShareLinkVfsBrowseResponse> result = await transferService.BrowseOwnerVfsAsync(
                ownerUserId,
                path,
                ct);

            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapPost("/share-links", async (
            ShareLinkCreateRequest req,
            HttpContext http,
            ShareLinkService shareLinkService,
            ShareLinkTransferService transferService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string actorId = GetActorId(http);
            string actorUsername = http.User.FindFirstValue(ClaimTypes.Name) ?? actorId;
            string sourceIp = AuthEndpoints.GetClientIp(http);
            string requestBaseUrl = $"{http.Request.Scheme}://{http.Request.Host}";

            AdminOperationResult<ShareLinkCreateResponse> result = await shareLinkService.CreateAsync(
                req,
                actorId,
                actorUsername,
                sourceIp,
                requestBaseUrl,
                transferService,
                ct);

            return ToAdminOperationResult(
                result,
                value => Results.Created($"/api/v1/share-links/{value.Link.Id}", value));
        });

        group.MapGet("/share-links/{id:guid}", async (
            Guid id,
            HttpContext http,
            ShareLinkService shareLinkService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            ShareLinkDetailResponse? detail = await shareLinkService.GetDetailAsync(id, ct);
            return detail is null
                ? Results.NotFound(new { error = "共有リンクが見つかりません。" })
                : Results.Ok(detail);
        });

        group.MapPost("/share-links/{id:guid}/revoke", async (
            Guid id,
            HttpContext http,
            ShareLinkService shareLinkService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<ShareLinkDto> result = await shareLinkService.RevokeAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapDelete("/share-links/{id:guid}", async (
            Guid id,
            HttpContext http,
            ShareLinkService shareLinkService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<bool> result = await shareLinkService.DeleteAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            return ToAdminOperationResult(result, _ => Results.NoContent());
        });
    }
}

