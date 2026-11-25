using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Security;

namespace VirtualFTP.Management.Api.Auth;

public static class ManagementRbac
{
    public const string RoleSuperAdmin = "SuperAdmin";
    public const string RoleOperator = "Operator";
    public const string RoleAuditor = "Auditor";

    public const string PolicyAuditorOrAbove = "AuditorOrAbove";
    public const string PolicyOperatorOrAbove = "OperatorOrAbove";
    public const string PolicySuperAdminOnly = "SuperAdminOnly";
}

public sealed class AdminAuthMiddleware(RequestDelegate next)
{
    public const string SessionTokenItemKey = "JinraiSessionToken";

    public async Task InvokeAsync(
        HttpContext context,
        ManagementSessionService sessionService,
        VirtualFtpDbContext dbContext)
    {
        string? rawBearer = ExtractBearerToken(context.Request);
        if (!string.IsNullOrWhiteSpace(rawBearer))
        {
            if (sessionService.TryValidateSession(rawBearer, out AdminSessionInfo? session) && session is not null)
            {
                context.Items[SessionTokenItemKey] = rawBearer;
                context.User = BuildPrincipal(session.AdminUserId, session.Username, session.Role, "VirtualFtpBearer");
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
                    context.User = BuildPrincipal(cred.AdminUser.Id, cred.AdminUser.Username, cred.AdminUser.Role, "VirtualFtpApiToken");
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
                        new { error = "CSRF 検証に失敗しました（X-Requested-With ヘッダーまたは同一 Origin が必要です）。" },
                        context.RequestAborted);
                    return;
                }

                context.Items[SessionTokenItemKey] = cookieToken;
                context.User = BuildPrincipal(session.AdminUserId, session.Username, session.Role, "JinraiSessionCookie");
            }
        }

        await next(context);
    }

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

    private static bool IsStateChangingMethod(string method) =>
        HttpMethods.IsPost(method)
        || HttpMethods.IsPut(method)
        || HttpMethods.IsDelete(method)
        || HttpMethods.IsPatch(method);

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
