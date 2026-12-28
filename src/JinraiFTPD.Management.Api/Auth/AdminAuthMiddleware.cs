// ============================================================================
// ファイル名 : AdminAuthMiddleware.cs
// 機能概要   : 管理 API 向けの RBAC 定数定義および Bearer / API トークン / Cookie 認証・CSRF 検証ミドルウェア
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-28
// ============================================================================

using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.Management.Api.Auth;

/// <summary>
/// [ManagementRbac] 管理 API で使用するロール名および認可ポリシー名の定数を定義します。
/// </summary>
public static class ManagementRbac
{
    public const string RoleSuperAdmin = "SuperAdmin";
    public const string RoleOperator = "Operator";
    public const string RoleAuditor = "Auditor";

    public const string PolicyAuditorOrAbove = "AuditorOrAbove";
    public const string PolicyOperatorOrAbove = "OperatorOrAbove";
    public const string PolicySuperAdminOnly = "SuperAdminOnly";
}

/// <summary>
/// [AdminAuthMiddleware] HTTP リクエストの Bearer トークン、API トークン、またはセッション Cookie を検証し、認証済みプリンシパルを設定するミドルウェアです。
/// </summary>
/// <param name="next">次のミドルウェアデリゲート。</param>
/// <remarks>
/// 注意点：Cookie 認証かつ状態変更メソッドの場合は CSRF ヘッダーまたは同一 Origin の検証を行い、失敗時は 403 Forbidden を返却します。
/// </remarks>
public sealed class AdminAuthMiddleware(RequestDelegate next)
{
    public const string SessionTokenItemKey = "JinraiSessionToken";

    /// <summary>
    /// [InvokeAsync] リクエストごとの認証・CSRF 検証を実行し、次のミドルウェアへ処理を引き継ぎます。
    /// </summary>
    /// <param name="context">現在の HTTP コンテキスト。</param>
    /// <param name="sessionService">管理セッション検証サービス。</param>
    /// <param name="dbContext">API トークン照合に使用するデータベースコンテキスト。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：認証成功時は context.User および必要に応じ context.Items[SessionTokenItemKey] を設定します。Cookie 認証で状態変更リクエストかつ CSRF 検証に失敗した場合は後続処理を実行せず 403 応答を返します。
    /// </remarks>
    public async Task InvokeAsync(
        HttpContext context,
        ManagementSessionService sessionService,
        JinraiFtpdDbContext dbContext)
    {
        IMetricsScrapePathMatcher? scrapeMatcher = context.RequestServices.GetService<IMetricsScrapePathMatcher>();
        if (scrapeMatcher is not null && scrapeMatcher.IsEnabledScrapeRequest(context.Request.Method, context.Request.Path.Value))
        {
            await next(context);
            return;
        }

        if (PublicShareEndpoints.IsPublicShareBypassRequest(context.Request)
            || ClusterProtocolEndpoints.IsClusterProtocolRequest(context.Request))
        {
            await next(context);
            return;
        }

        string? rawBearer = ExtractBearerToken(context.Request);
        if (!string.IsNullOrWhiteSpace(rawBearer))
        {
            if (sessionService.TryValidateSession(rawBearer, out AdminSessionInfo? session) && session is not null)
            {
                context.Items[SessionTokenItemKey] = rawBearer;
                context.User = BuildPrincipal(session.AdminUserId, session.Username, session.Role, "JinraiFtpdBearer");
            }
            else
            {
                string tokenHash = ManagementSessionService.HashApiToken(rawBearer);
                AdminCredentialEntity? cred = await dbContext.AdminCredentials
                    .AsNoTracking()
                    .Include(c => c.AdminUser)
                    .FirstOrDefaultAsync(
                        c => c.CredentialType == "ApiToken" && c.PublicKeyOrHash == tokenHash,
                        context.RequestAborted);

                if (cred is not null && (cred.ExpiresAt is null || cred.ExpiresAt > DateTimeOffset.UtcNow))
                {
                    context.User = BuildPrincipal(cred.AdminUser.Id, cred.AdminUser.Username, cred.AdminUser.Role, "JinraiFtpdApiToken");
                }
            }
        }
        else if (context.Request.Cookies.TryGetValue(ManagementSessionService.SessionCookieName, out string? cookieToken)
                 && !string.IsNullOrWhiteSpace(cookieToken))
        {
            if (sessionService.TryValidateSession(cookieToken, out AdminSessionInfo? session) && session is not null)
            {
                if (IsStateChangingMethod(context.Request.Method) && !HasValidCsrfHeaderOrSameOrigin(context.Request))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(
                        new { error = "CSRF 検証に失敗しました。X-Requested-With ヘッダーまたは同一 Origin が必要です。" },
                        context.RequestAborted);
                    return;
                }

                context.Items[SessionTokenItemKey] = cookieToken;
                context.User = BuildPrincipal(session.AdminUserId, session.Username, session.Role, "JinraiSessionCookie");
            }
        }

        await next(context);
    }

    /// <summary>
    /// [ExtractBearerToken] Authorization ヘッダーまたはクエリパラメータ access_token から Bearer トークンを抽出します。
    /// </summary>
    /// <param name="request">HTTP リクエスト。</param>
    /// <returns>抽出されたトークン文字列。存在しない場合は null。</returns>
    /// <remarks>
    /// 注意点：WebSocket 接続時のフォールバックとしてクエリ文字列の access_token も参照します。
    /// </remarks>
    internal static string? ExtractBearerToken(HttpRequest request)
    {
        string auth = request.Headers.Authorization.ToString();
        if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return auth["Bearer ".Length..].Trim();
        }

        // Allow WebSocket query token fallback
        if (request.Query.TryGetValue("access_token", out var qToken))
        {
            return qToken.ToString().Trim();
        }

        return null;
    }

    /// <summary>
    /// [IsStateChangingMethod] HTTP メソッドが状態変更を伴うメソッド（POST / PUT / DELETE / PATCH）かを判定します。
    /// </summary>
    /// <param name="method">HTTP メソッド名。</param>
    /// <returns>状態変更を伴うメソッドの場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static bool IsStateChangingMethod(string method) =>
        HttpMethods.IsPost(method)
        || HttpMethods.IsPut(method)
        || HttpMethods.IsDelete(method)
        || HttpMethods.IsPatch(method);

    /// <summary>
    /// [HasValidCsrfHeaderOrSameOrigin] 期待される CSRF 防止ヘッダーまたはリクエストと同一の Origin ヘッダーが含まれているかを検証します。
    /// </summary>
    /// <param name="request">検証対象の HTTP リクエスト。</param>
    /// <returns>有効な CSRF ヘッダーまたは同一 Origin の場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：Origin ヘッダー比較時はスキーム・ホスト・ポート（デフォルトポート補完含む）の一致を厳密に確認します。
    /// </remarks>
    private static bool HasValidCsrfHeaderOrSameOrigin(HttpRequest request)
    {
        if (request.Headers.TryGetValue(ManagementSessionService.CsrfHeaderName, out var xrw))
        {
            string val = xrw.ToString().Trim();
            if (string.Equals(val, ManagementSessionService.CsrfHeaderExpectedValue, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (request.Headers.TryGetValue("Origin", out var originValues))
        {
            string originRaw = originValues.ToString().Trim();
            if (Uri.TryCreate(originRaw, UriKind.Absolute, out Uri? originUri))
            {
                string expectedScheme = request.Scheme;
                string expectedHost = request.Host.Host;
                int expectedPort = request.Host.Port ?? (string.Equals(expectedScheme, "https", StringComparison.OrdinalIgnoreCase) ? 443 : 80);

                if (string.Equals(originUri.Scheme, expectedScheme, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(originUri.Host, expectedHost, StringComparison.OrdinalIgnoreCase)
                    && originUri.Port == expectedPort)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// [BuildPrincipal] 管理者 ID・ユーザー名・ロール・認証種別から ClaimsPrincipal を構築します。
    /// </summary>
    /// <param name="adminId">管理者ユーザー ID。</param>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="role">割り当てられたロール名。</param>
    /// <param name="authType">認証方式を表す識別文字列。</param>
    /// <returns>構築された ClaimsPrincipal インスタンス。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static ClaimsPrincipal BuildPrincipal(Guid adminId, string username, string role, string authType)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, adminId.ToString("D")),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, role),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authType));
    }
}
