// ============================================================================
// ファイル名 : ManagementResourceEndpoints.SmbShares.cs
// 機能概要   : Windows サービス向け SMB/UNC ネットワーク共有の資格情報接続・テスト管理 API エンドポイント
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-30
// ============================================================================

using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapSmbShareEndpoints] SMB/UNC ネットワーク共有の CRUD・接続・切断・テスト API を登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapSmbShareEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/storage/smb-shares", (HttpContext http, SmbShareConnectionService smbShares) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(smbShares.GetAllShares());
        });

        group.MapPost("/storage/smb-shares", async (
            SmbShareUpsertRequest req,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<SmbShareDto> result = await smbShares.CreateAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(result, dto => Results.Created($"/api/v1/storage/smb-shares/{dto.Id}", dto));
        });

        group.MapPut("/storage/smb-shares/{id:guid}", async (
            Guid id,
            SmbShareUpsertRequest req,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<SmbShareDto> result = await smbShares.UpdateAsync(
                id,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapDelete("/storage/smb-shares/{id:guid}", async (
            Guid id,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<bool> result = await smbShares.DeleteAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(result, _ => Results.NoContent());
        });

        group.MapPost("/storage/smb-shares/{id:guid}/connect", async (
            Guid id,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<SmbShareActionResponse> result = await smbShares.ConnectAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapPost("/storage/smb-shares/{id:guid}/disconnect", async (
            Guid id,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<SmbShareActionResponse> result = await smbShares.DisconnectAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapPost("/storage/smb-shares/test", async (
            SmbShareTestRequest req,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<SmbShareActionResponse> result = await smbShares.TestConnectionAsync(req, ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        // SMB 共通資格情報プロファイル管理
        group.MapGet("/storage/smb-credentials", (HttpContext http, SmbShareConnectionService smbShares) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(smbShares.GetAllCredentialProfiles());
        });

        group.MapPost("/storage/smb-credentials", async (
            SmbCredentialProfileUpsertRequest req,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<SmbCredentialProfileDto> result = await smbShares.CreateCredentialProfileAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(result, dto => Results.Created($"/api/v1/storage/smb-credentials/{dto.Id}", dto));
        });

        group.MapPut("/storage/smb-credentials/{id}", async (
            string id,
            SmbCredentialProfileUpsertRequest req,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<SmbCredentialProfileDto> result = await smbShares.UpdateCredentialProfileAsync(
                id,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapDelete("/storage/smb-credentials/{id}", async (
            string id,
            SmbShareConnectionService smbShares,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<bool> result = await smbShares.DeleteCredentialProfileAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(result, _ => Results.NoContent());
        });
    }
}

