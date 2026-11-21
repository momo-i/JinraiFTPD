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
    public async Task InvokeAsync(
        HttpContext context,
        ManagementSessionService sessionService,
        VirtualFtpDbContext dbContext)
    {
        string? rawToken = ExtractBearerToken(context.Request);
        if (!string.IsNullOrWhiteSpace(rawToken))
        {
            if (sessionService.TryValidateSession(rawToken, out AdminSessionInfo? session) && session is not null)
            {
                context.User = BuildPrincipal(session.AdminUserId, session.Username, session.Role);
            }
            else
            {
                string tokenHash = ManagementSessionService.HashApiToken(rawToken);
                AdminCredentialEntity? cred = await dbContext.AdminCredentials
                    .AsNoTracking()
                    .Include(c => c.AdminUser)
                    .FirstOrDefaultAsync(
                        c => c.CredentialType == "ApiToken" && c.PublicKeyOrHash == tokenHash,
                        context.RequestAborted);

                if (cred is not null && (cred.ExpiresAt is null || cred.ExpiresAt > DateTimeOffset.UtcNow))
                {
                    context.User = BuildPrincipal(cred.AdminUser.Id, cred.AdminUser.Username, cred.AdminUser.Role);
                }
            }
        }

        await next(context);
    }

    private static string? ExtractBearerToken(HttpRequest request)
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

    private static ClaimsPrincipal BuildPrincipal(Guid adminId, string username, string role)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, adminId.ToString("D")),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, role),
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "VirtualFtpBearer"));
    }
}

