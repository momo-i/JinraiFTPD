// ============================================================================
// ファイル名 : ManagementAccessControlMiddleware.cs
// 機能概要   : 管理用 Web UI / API へのアクセス元を認証や静的配信より前に IP/CIDR/ホスト名 ACL で検証するミドルウェア
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-06
// ============================================================================

using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Application.Telemetry;
using VirtualFTP.Core;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Services;

namespace VirtualFTP.Management.Api.Auth;

/// <summary>
/// [ManagementAccessControlMiddleware] Kestrel パイプライン最前段で接続元 IP を評価し、非許可クライアントに 403 Forbidden と WARN/監査ログ記録を行うミドルウェアです。
/// </summary>
public sealed class ManagementAccessControlMiddleware(RequestDelegate next)
{
    /// <summary>
    /// [InvokeAsync] 内部 gRPC IPC 通信を除外した上で接続元 IP を ACL 判定し、拒否時は即座に 403 Forbidden を返却します。
    /// </summary>
    /// <param name="context">現在の HTTP コンテキスト。</param>
    /// <param name="accessControl">管理アクセス制御サービス。</param>
    /// <returns>ミドルウェア処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：Named Pipe / Unix ドメインソケット上の内部 gRPC IPC（RemoteIpAddress/LocalIpAddress が null かつ gRPC パス）は対象外として通過させます。
    /// </remarks>
    public async Task InvokeAsync(HttpContext context, ManagementAccessControlService accessControl)
    {
        if (IsInternalIpcRequest(context) || IsPendingAcmeHttpChallengeRequest(context))
        {
            await next(context);
            return;
        }

        IPAddress? remoteIp = context.Connection.RemoteIpAddress;
        if (await accessControl.IsAllowedAsync(remoteIp, context.RequestAborted))
        {
            await next(context);
            return;
        }

        string clientIp = ManagementAccessControlService.FormatClientIp(remoteIp);
        string path = context.Request.Path.ToString();

        var logger = context.RequestServices.GetService<ILogger<ManagementAccessControlMiddleware>>();
        logger?.LogWarning(
            "Management UI/API access denied (403) from {ClientIp} to {RequestPath}.",
            clientIp,
            path);

        var telemetry = context.RequestServices.GetService<IDashboardTelemetryService>();
        telemetry?.AppendLog(
            VirtualFtpLogLevel.Warn,
            "ACCESS",
            $"管理画面アクセス拒否 (403 Forbidden): ClientIP={clientIp}, Path={path}");

        var audit = context.RequestServices.GetService<IAuditLogService>();
        if (audit is not null)
        {
            try
            {
                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        "Anonymous",
                        clientIp,
                        clientIp,
                        "MANAGEMENT_ACCESS_DENIED",
                        path,
                        "Denied",
                        JsonSerializer.Serialize(new { path, method = context.Request.Method })),
                    context.RequestAborted);
            }
            catch
            {
                // Do not suppress 403 response if audit persistence fails
            }
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(
            new
            {
                error = "この接続元からの管理画面アクセスは許可されていません。",
                clientIp,
            },
            context.RequestAborted);
    }

    private static bool IsInternalIpcRequest(HttpContext context) =>
        context.Connection.RemoteIpAddress is null
        && context.Connection.LocalIpAddress is null
        && (context.Request.Path.StartsWithSegments("/virtualftp.ipc.v1", StringComparison.OrdinalIgnoreCase)
            || (context.Request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) ?? false));

    /// <summary>
    /// [IsPendingAcmeHttpChallengeRequest] 検証待機中の有効トークンに一致する ACME HTTP-01 リクエストかを判定します。
    /// </summary>
    /// <param name="context">現在の HTTP コンテキスト。</param>
    /// <returns>登録済みチャレンジトークンへの GET リクエストであれば <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：未登録トークンや GET 以外のメソッドは ACL バイパスを許可しません。
    /// </remarks>
    private static bool IsPendingAcmeHttpChallengeRequest(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        const string Prefix = "/.well-known/acme-challenge/";
        string pathValue = context.Request.Path.Value ?? string.Empty;
        if (!pathValue.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string token = pathValue[Prefix.Length..];
        if (string.IsNullOrWhiteSpace(token) || token.Contains('/'))
        {
            return false;
        }

        AcmeChallengeStore? store = context.RequestServices.GetService<AcmeChallengeStore>();
        return store is not null && store.TryGet(token, out _);
    }
}

