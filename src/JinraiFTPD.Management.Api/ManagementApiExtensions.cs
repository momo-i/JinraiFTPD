// ============================================================================
// ファイル名 : ManagementApiExtensions.cs
// 機能概要   : 管理 API の DI サービス登録およびミドルウェア・エンドポイント構成を行う拡張メソッド定義
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using FluentValidation;
using Microsoft.Extensions.DependencyInjection.Extensions;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api;

/// <summary>
/// [ManagementApiExtensions] JinraiFTPD 管理 API のサービス登録および HTTP パイプライン構成を提供する静的拡張クラスです。
/// </summary>
public static class ManagementApiExtensions
{
    /// <summary>
    /// [AddJinraiFtpdManagementApi] 管理 API に必要な認証・セッション・監査・FluentValidation バリデーター等のサービスを DI コンテナへ登録します。
    /// </summary>
    /// <param name="services">サービスコレクション。</param>
    /// <returns>サービス登録後の IServiceCollection。</returns>
    /// <remarks>
    /// 注意点：TimeProvider は既存登録がない場合のみ System をシングルトン登録します。
    /// </remarks>
    public static IServiceCollection AddJinraiFtpdManagementApi(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PasswordHasher>();
        services.AddSingleton<TotpService>();
        services.AddSingleton<Ed25519Service>();
        services.AddSingleton<WebAuthnPasskeyService>();
        services.AddSingleton<ManagementAccessControlService>();
        services.AddSingleton<AccountLockoutPolicyService>();
        services.AddSingleton<ManagementSessionService>();
        services.AddSingleton<CertificateSecretProtector>();
        services.AddSingleton<AcmeChallengeStore>();
        services.TryAddSingleton<ManagementCertificateHolder>();
        services.AddSingleton<TlsCertificateRuntimeService>();
        services.AddSingleton<ZeroSslEabService>();
        services.AddSingleton<AcmeWizardDraftService>();
        services.AddSingleton<AcmeVerificationProgressService>();
        services.AddSingleton<AcmeV2Client>();
        services.AddSingleton<AcmeCertificateOrchestrator>();
        services.TryAddSingleton<INetworkInterfaceAddressProvider, SystemNetworkInterfaceAddressProvider>();
        services.TryAddSingleton<IDashboardTelemetryService, DashboardTelemetryService>();
        services.TryAddSingleton<ITrafficMetricsCollector, TrafficMetricsCollector>();
        services.TryAddSingleton<INotificationWebhookTransport, HttpNotificationWebhookTransport>();
        services.TryAddSingleton<INotificationEmailTransport, SmtpNotificationEmailTransport>();
        services.TryAddSingleton<EventNotificationService>();
        services.TryAddSingleton<INotificationService>(sp => sp.GetRequiredService<EventNotificationService>());
        services.AddHostedService(sp => sp.GetRequiredService<EventNotificationService>());
        services.TryAddSingleton<IpBlockService>();
        services.TryAddSingleton<IIpBlockService>(sp => sp.GetRequiredService<IpBlockService>());
        services.TryAddSingleton<MaintenanceCoordinator>();
        services.TryAddSingleton<IMaintenanceCoordinator>(sp => sp.GetRequiredService<MaintenanceCoordinator>());
        services.AddHostedService<AcmeAutoRenewalHostedService>();
        services.AddHostedService<TrafficMetricsSamplerHostedService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<AdminUserManagementService>();
        services.AddScoped<FtpGroupManagementService>();
        services.AddScoped<VfsAclManagementService>();
        services.AddScoped<BackupRestoreService>();
        services.AddScoped<LogExportService>();
        services.AddHostedService<LogRotationHostedService>();
        services.TryAddSingleton<IDriveCapacityChecker, SystemDriveCapacityChecker>();
        services.TryAddSingleton<AutoBackupRunLock>();
        services.AddScoped<AutoBackupService>();
        services.AddHostedService<AutoBackupSchedulerHostedService>();

        services.AddScoped<IValidator<BootstrapRequest>, BootstrapRequestValidator>();
        services.AddScoped<IValidator<FtpUserUpsertRequest>, FtpUserUpsertValidator>();
        services.AddScoped<IValidator<MountUpsertRequest>, MountUpsertValidator>();
        services.AddScoped<IValidator<ServerSettingsUpdateRequest>, ServerSettingsValidator>();
        services.AddScoped<IValidator<CertificateUploadRequest>, CertificateUploadValidator>();

        return services;
    }

    /// <summary>
    /// [UseJinraiFtpdManagementApi] WebSocket・静的ファイル配信・管理者認証ミドルウェアおよび各種管理 API エンドポイントをパイプラインへ登録します。
    /// </summary>
    /// <param name="app">WebApplication インスタンス。</param>
    /// <returns>構成後の WebApplication。</returns>
    /// <remarks>
    /// 注意点：最前段で SecurityHeadersMiddleware と GlobalExceptionHandlingMiddleware、続けて ManagementAccessControlMiddleware を適用し、その後静的配信・AdminAuthMiddleware を通過させて各エンドポイントを実行します。
    /// </remarks>
    public static WebApplication UseJinraiFtpdManagementApi(this WebApplication app)
    {
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseMiddleware<GlobalExceptionHandlingMiddleware>();
        app.UseMiddleware<ManagementAccessControlMiddleware>();
        app.MapGet("/.well-known/acme-challenge/{token}", (string token, AcmeChallengeStore store) =>
        {
            return store.TryGet(token, out string keyAuth)
                ? Results.Text(keyAuth, "text/plain")
                : Results.NotFound();
        });
        app.UseWebSockets();
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseMiddleware<AdminAuthMiddleware>();

        app.MapAuthEndpoints();
        app.MapManagementResourceEndpoints();

        return app;
    }
}

