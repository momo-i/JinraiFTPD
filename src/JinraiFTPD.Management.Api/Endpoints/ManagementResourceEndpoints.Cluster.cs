// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Cluster.cs
// 機能概要   : クラスタ設定・ピア管理・疎通確認・手動同期・同期履歴の管理 API エンドポイント (/api/v1/cluster/*)
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2027-01-02
// ============================================================================

using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API のクラスタ管理エンドポイントを登録します。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapClusterEndpoints] /api/v1/cluster 配下の全 9 管理エンドポイントを登録します。
    /// </summary>
    private static void MapClusterEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/cluster/status", async (
            HttpContext http,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await syncService.GetStatusAsync(ct));
        });

        group.MapPut("/cluster/config", async (
            ClusterConfigUpdateRequest req,
            HttpContext http,
            ClusterConfigService configService,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string actorId = GetActorId(http);
            string sourceIp = AuthEndpoints.GetClientIp(http);
            AdminOperationResult<ClusterNodeConfiguration> result = await configService.UpdateConfigurationAsync(
                req,
                actorId,
                sourceIp,
                ct);

            if (result.StatusCode != StatusCodes.Status200OK || result.Value is null)
            {
                return ToAdminOperationResult(result, Results.Ok);
            }

            if (string.Equals(result.Value.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
            {
                await syncService.RevalidateAndAuditLocalVfsPathsAsync(
                    result.Value,
                    result.Value.AutoCreateMissingVfsSubdirectories,
                    actorId,
                    sourceIp,
                    ct);
            }

            return Results.Ok(await syncService.GetStatusAsync(ct));
        });

        group.MapGet("/cluster/peers", async (
            HttpContext http,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await syncService.ListPeersAsync(ct));
        });

        group.MapPost("/cluster/peers", async (
            ClusterPeerCreateRequest req,
            HttpContext http,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<ClusterPeerCreateResponse> result = await syncService.CreatePeerAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            return ToAdminOperationResult(
                result,
                value => Results.Created($"/api/v1/cluster/peers/{value.Peer.Id}", value));
        });

        group.MapPut("/cluster/peers/{id:guid}", async (
            Guid id,
            ClusterPeerUpdateRequest req,
            HttpContext http,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<ClusterPeerUpdateResponse> result = await syncService.UpdatePeerAsync(
                id,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapDelete("/cluster/peers/{id:guid}", async (
            Guid id,
            HttpContext http,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<bool> result = await syncService.DeletePeerAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);

            return ToAdminOperationResult(result, _ => Results.NoContent());
        });

        group.MapPost("/cluster/peers/{id:guid}/test", async (
            Guid id,
            HttpContext http,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<ClusterPeerTestResponse> result = await syncService.SendHeartbeatTestAsync(id, ct);
            return ToAdminOperationResult(result, Results.Ok);
        });

        group.MapPost("/cluster/sync", async (
            HttpContext http,
            ClusterConfigService configService,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            ClusterNodeConfiguration cfg = await configService.GetConfigurationAsync(ct);
            if (string.Equals(cfg.ClusterRole, ClusterRoles.Standalone, StringComparison.Ordinal))
            {
                return Results.BadRequest(new { error = "クラスタ役割が standalone のため同期を実行できません。" });
            }

            if (string.Equals(cfg.ClusterRole, ClusterRoles.Primary, StringComparison.Ordinal))
            {
                ClusterNodeState state = await configService.IncrementRevisionAsync(ct: ct);
                ClusterSyncTriggerResponse pushResp = await syncService.PushNotifyAllReplicasAsync(
                    ClusterNotifyEventTypes.ManualPush,
                    "manual-sync",
                    ClusterSyncTriggers.Manual,
                    state.SyncRevision,
                    state.LastSnapshotHash,
                    ct);
                return Results.Ok(pushResp);
            }

            ClusterSyncTriggerResponse pullResp = await syncService.PullFromPrimaryAsync(
                ClusterSyncTriggers.Manual,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return Results.Ok(pullResp);
        });

        group.MapGet("/cluster/logs", async (
            int? limit,
            int? page,
            int? pageSize,
            string? result,
            HttpContext http,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            if (limit.HasValue && !page.HasValue && !pageSize.HasValue && string.IsNullOrWhiteSpace(result))
            {
                return Results.Ok(await syncService.ListSyncLogsAsync(limit.Value, ct));
            }

            return Results.Ok(await syncService.QuerySyncLogsPageAsync(page ?? 1, pageSize ?? 20, result, ct));
        });
    }
}

