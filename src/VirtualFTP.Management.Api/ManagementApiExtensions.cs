using FluentValidation;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Management.Api.Auth;
using VirtualFTP.Management.Api.Endpoints;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Validation;

namespace VirtualFTP.Management.Api;

public static class ManagementApiExtensions
{
    public static IServiceCollection AddVirtualFtpManagementApi(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PasswordHasher>();
        services.AddSingleton<TotpService>();
        services.AddSingleton<Ed25519Service>();
        services.AddSingleton<ManagementSessionService>();
        services.AddScoped<IAuditLogService, AuditLogService>();

        services.AddScoped<IValidator<BootstrapRequest>, BootstrapRequestValidator>();
        services.AddScoped<IValidator<FtpUserUpsertRequest>, FtpUserUpsertValidator>();
        services.AddScoped<IValidator<MountUpsertRequest>, MountUpsertValidator>();
        services.AddScoped<IValidator<ServerSettingsUpdateRequest>, ServerSettingsValidator>();
        services.AddScoped<IValidator<CertificateUploadRequest>, CertificateUploadValidator>();

        return services;
    }

    public static WebApplication UseVirtualFtpManagementApi(this WebApplication app)
    {
        app.UseWebSockets();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseMiddleware<AdminAuthMiddleware>();

        app.MapAuthEndpoints();
        app.MapManagementResourceEndpoints();

        return app;
    }
}

