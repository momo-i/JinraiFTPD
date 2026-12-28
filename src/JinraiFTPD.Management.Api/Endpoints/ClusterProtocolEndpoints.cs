// ============================================================================
// ファイル名 : ClusterProtocolEndpoints.cs
// 機能概要   : ノード間専用暗号化プロトコル API (/api/cluster/v1/*) エンドポイント定義
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Text.Json;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// [ClusterProtocolEndpoints] 管理画面認証・IP 制限とは独立した HMAC-SHA256 署名＋暗号化エンベロープ必須のノード間 API を登録します。
/// </summary>
public static class ClusterProtocolEndpoints
{
    private const string ClusterProtocolPrefix = "/api/cluster/v1";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [IsClusterProtocolRequest] リクエストがノード間プロトコル API 経路 (<c>/api/cluster/v1/*</c>) かを判定します。
    /// </summary>
    internal static bool IsClusterProtocolRequest(HttpRequest request) =>
        request.Path.StartsWithSegments(ClusterProtocolPrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// [MapClusterProtocolEndpoints] /api/cluster/v1 配下の Heartbeat / Snapshot / Notify エンドポイントを登録します。
    /// </summary>
    public static void MapClusterProtocolEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup(ClusterProtocolPrefix);

        group.AddEndpointFilter(async (invocationContext, next) =>
        {
            IHeaderDictionary headers = invocationContext.HttpContext.Response.Headers;
            headers["Cache-Control"] = "no-store";
            headers["X-Content-Type-Options"] = "nosniff";
            return await next(invocationContext);
        });

        group.MapPost("/heartbeat", async (
            HttpContext http,
            ClusterRequestAuthenticator authenticator,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            ClusterAuthResult auth = await authenticator.AuthenticateAsync(http.Request, requiredPeerRole: null, ct);
            if (auth.StatusCode != StatusCodes.Status200OK || auth.Peer is null || auth.PlainSharedSecret is null)
            {
                return Results.Json(new { error = auth.ErrorMessage }, statusCode: auth.StatusCode);
            }

            if (auth.BodyBytes is { Length: > 0 })
            {
                try
                {
                    ClusterEncryptedEnvelope? reqEnv = JsonSerializer.Deserialize<ClusterEncryptedEnvelope>(auth.BodyBytes, JsonOpts);
                    if (reqEnv is null || !string.Equals(reqEnv.EnvelopeType, ClusterSyncService.EnvelopeTypeHeartbeat, StringComparison.Ordinal))
                    {
                        return Results.BadRequest(new { error = "ハートビート暗号化エンベロープの形式が不正です。" });
                    }

                    _ = ClusterCryptoHelper.DecryptEnvelope(
                        auth.PlainSharedSecret,
                        reqEnv.EnvelopeType,
                        reqEnv.SenderNodeId,
                        reqEnv.Revision,
                        reqEnv.EncryptedPayload,
                        reqEnv.Nonce,
                        reqEnv.Tag);
                }
                catch
                {
                    return Results.Json(new { error = "ハートビート暗号化エンベロープの復号検証に失敗しました。" }, statusCode: StatusCodes.Status401Unauthorized);
                }
            }

            ClusterEncryptedEnvelope respEnv = await syncService.BuildHeartbeatResponseEnvelopeAsync(auth.Peer, auth.PlainSharedSecret, ct);
            return Results.Ok(respEnv);
        });

        group.MapGet("/snapshot", async (
            long? currentRevision,
            string? currentHash,
            HttpContext http,
            ClusterConfigService configService,
            ClusterRequestAuthenticator authenticator,
            ClusterSyncService syncService,
            CancellationToken ct) =>
        {
            ClusterAuthResult auth = await authenticator.AuthenticateAsync(http.Request, requiredPeerRole: ClusterRoles.Replica, ct);
            if (auth.StatusCode != StatusCodes.Status200OK || auth.Peer is null || auth.PlainSharedSecret is null)
            {
                return Results.Json(new { error = auth.ErrorMessage }, statusCode: auth.StatusCode);
            }

            ClusterNodeConfiguration cfg = await configService.GetConfigurationAsync(ct);
            if (!string.Equals(cfg.ClusterRole, ClusterRoles.Primary, StringComparison.Ordinal))
            {
                return Results.NotFound(new { error = "このノードは Primary 役割ではありません。" });
            }

            ClusterSnapshotApiResponse snapshotResp = await syncService.BuildSnapshotResponseAsync(
                auth.Peer,
                auth.PlainSharedSecret,
                currentRevision,
                currentHash,
                ct);

            return snapshotResp.UpToDate
                ? Results.StatusCode(StatusCodes.Status304NotModified)
                : Results.Ok(snapshotResp);
        });

        group.MapPost("/notify", async (
            HttpContext http,
            ClusterConfigService configService,
            ClusterRequestAuthenticator authenticator,
            ClusterSyncHostedService hostedService,
            CancellationToken ct) =>
        {
            ClusterAuthResult auth = await authenticator.AuthenticateAsync(http.Request, requiredPeerRole: ClusterRoles.Primary, ct);
            if (auth.StatusCode != StatusCodes.Status200OK || auth.Peer is null || auth.PlainSharedSecret is null)
            {
                return Results.Json(new { error = auth.ErrorMessage }, statusCode: auth.StatusCode);
            }

            ClusterNodeConfiguration cfg = await configService.GetConfigurationAsync(ct);
            if (!string.Equals(cfg.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
            {
                return Results.NotFound(new { error = "このノードは Replica 役割ではありません。" });
            }

            if (auth.BodyBytes is null || auth.BodyBytes.Length == 0)
            {
                return Results.BadRequest(new { error = "分散通知エンベロープが空です。" });
            }

            ClusterNotifyPayload? payload;
            try
            {
                ClusterEncryptedEnvelope? env = JsonSerializer.Deserialize<ClusterEncryptedEnvelope>(auth.BodyBytes, JsonOpts);
                if (env is null || !string.Equals(env.EnvelopeType, ClusterSyncService.EnvelopeTypeNotify, StringComparison.Ordinal))
                {
                    return Results.BadRequest(new { error = "分散通知エンベロープの形式が不正です。" });
                }

                byte[] plain = ClusterCryptoHelper.DecryptEnvelope(
                    auth.PlainSharedSecret,
                    env.EnvelopeType,
                    env.SenderNodeId,
                    env.Revision,
                    env.EncryptedPayload,
                    env.Nonce,
                    env.Tag);
                payload = JsonSerializer.Deserialize<ClusterNotifyPayload>(plain, JsonOpts);
                if (payload is null)
                {
                    return Results.BadRequest(new { error = "分散通知ペイロードの解析に失敗しました。" });
                }
            }
            catch
            {
                return Results.Json(new { error = "分散通知エンベロープの復号検証に失敗しました。" }, statusCode: StatusCodes.Status401Unauthorized);
            }

            hostedService.EnqueueReplicaPull(
                string.Equals(payload.EventType, ClusterNotifyEventTypes.ManualPush, StringComparison.Ordinal)
                    ? ClusterSyncTriggers.Manual
                    : ClusterSyncTriggers.Push);

            return Results.Accepted(value: new { accepted = true, revision = payload.Revision, eventType = payload.EventType });
        });
    }
}

