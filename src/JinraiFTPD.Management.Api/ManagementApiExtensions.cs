// ============================================================================
// ファイル名 : ManagementApiExtensions.cs
// 機能概要   : 管理 API の DI サービス登録およびミドルウェア・エンドポイント構成を行う拡張メソッド定義
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================

using FluentValidation;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Storage;
using JinraiFTPD.Infrastructure.Telemetry;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.StaticAssets;
using JinraiFTPD.Management.Api.Validation;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;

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
        services.TryAddSingleton<ISmbNetworkConnector, WindowsSmbNetworkConnector>();
        services.TryAddSingleton<SmbShareConnectionService>();
        services.TryAddSingleton<ISmbVirtualDrivePathResolver>(sp => sp.GetRequiredService<SmbShareConnectionService>());
        services.TryAddSingleton<SshHostKeyService>();
        services.TryAddSingleton<ISshHostKeyRuntimeProvider>(sp => sp.GetRequiredService<SshHostKeyService>());
        services.AddSingleton<AcmeChallengeStore>();
        services.TryAddSingleton<ManagementCertificateHolder>();
        services.TryAddSingleton<ManagementTlsPolicyHolder>();
        services.AddSingleton<TlsCertificateRuntimeService>();
        services.AddSingleton<ZeroSslEabService>();
        services.AddSingleton<AcmeWizardDraftService>();
        services.AddSingleton<AcmeVerificationProgressService>();
        services.AddSingleton<AcmeV2Client>();
        services.AddSingleton<AcmeCertificateOrchestrator>();
        services.TryAddSingleton<INetworkInterfaceAddressProvider, SystemNetworkInterfaceAddressProvider>();
        services.TryAddSingleton<IDashboardTelemetryService>(sp => new DashboardTelemetryService(
            sp.GetService<TimeProvider>(),
            sp.GetService<IDailyRollupStatsRecorder>(),
            sp.GetService<ManagementHostRuntimeInfo>()?.DefaultLogDirectory));
        services.TryAddSingleton<DailyRollupStatsRecorder>();
        services.TryAddSingleton<IDailyRollupStatsRecorder>(sp => sp.GetRequiredService<DailyRollupStatsRecorder>());
        services.AddHostedService(sp => sp.GetRequiredService<DailyRollupStatsRecorder>());
        services.TryAddSingleton<StatsQueryAndExportService>();
        services.TryAddSingleton<IHostResourceProbe, OsHostResourceProbe>();
        services.TryAddSingleton<ISystemTelemetryService, SystemTelemetryService>();
        services.TryAddSingleton<IStorageVolumeProbe, OsStorageVolumeProbe>();
        services.TryAddSingleton<IStorageTelemetryService, StorageTelemetryService>();
        services.TryAddSingleton<DashboardLayoutService>();
        services.TryAddSingleton<ITrafficMetricsCollector, TrafficMetricsCollector>();
        services.TryAddSingleton<INotificationWebhookTransport, HttpNotificationWebhookTransport>();
        services.TryAddSingleton<INotificationEmailTransport, SmtpNotificationEmailTransport>();
        services.TryAddSingleton<EventNotificationService>();
        services.TryAddSingleton<INotificationService>(sp => sp.GetRequiredService<EventNotificationService>());
        services.AddHostedService(sp => sp.GetRequiredService<EventNotificationService>());
        services.TryAddSingleton<IpBlockService>();
        services.TryAddSingleton<IIpBlockService>(sp => sp.GetRequiredService<IpBlockService>());
        services.TryAddSingleton<IServerLifecycleCoordinator, ServerLifecycleCoordinator>();
        services.TryAddSingleton<MaintenanceCoordinator>(sp => new MaintenanceCoordinator(
            sp.GetService<TimeProvider>(),
            sp.GetRequiredService<IServerLifecycleCoordinator>()));
        services.TryAddSingleton<IMaintenanceCoordinator>(sp => sp.GetRequiredService<MaintenanceCoordinator>());
        services.AddHostedService<AcmeAutoRenewalHostedService>();
        services.TryAddSingleton<CertificateFileAutoReloadOptions>(_ => new CertificateFileAutoReloadOptions());
        services.TryAddSingleton<CertificateFileAutoReloadService>();
        services.AddHostedService<CertificateFileAutoReloadHostedService>();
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
        services.TryAddSingleton<UpdateCheckOptions>(sp =>
        {
            IHostEnvironment? env = sp.GetService<IHostEnvironment>();
            string? simulated = env?.IsDevelopment() == true
                ? sp.GetService<IConfiguration>()?[UpdateCheckOptions.DevelopmentSimulatedCurrentVersionConfigKey]
                : null;
            return new UpdateCheckOptions(DevelopmentSimulatedCurrentVersion: simulated);
        });
        services.TryAddSingleton<UpdateCheckService>();
        services.AddHostedService<UpdateCheckBackgroundService>();
        services.TryAddSingleton<VfsRetentionOptions>(_ => new VfsRetentionOptions());
        services.TryAddSingleton<VfsRetentionService>();
        services.AddHostedService<VfsRetentionBackgroundService>();
        services.TryAddSingleton<ShareLinkService>();
        services.TryAddSingleton<ShareLinkTransferService>();
        services.TryAddSingleton<ClusterConfigService>();
        services.TryAddSingleton<ILocalVfsPathResolver, ClusterLocalVfsPathResolver>();
        services.TryAddSingleton<ClusterHttpClientFactory>();
        services.TryAddSingleton<ClusterRequestAuthenticator>();
        services.TryAddSingleton<ClusterSyncService>();
        services.TryAddSingleton<ClusterSyncOptions>(_ => new ClusterSyncOptions());
        services.TryAddSingleton<ClusterSyncHostedService>();
        services.TryAddSingleton<IClusterChangeNotifier>(sp => sp.GetRequiredService<ClusterSyncHostedService>());
        services.AddHostedService(sp => sp.GetRequiredService<ClusterSyncHostedService>());
        services.TryAddSingleton<AccountExpiryMonitorOptions>(_ => new AccountExpiryMonitorOptions());
        services.TryAddSingleton<AccountExpiryMonitorService>();
        services.AddHostedService<AccountExpiryMonitorHostedService>();
        services.TryAddSingleton<HolidayCalendarFetchOptions>(_ => new HolidayCalendarFetchOptions());
        services.TryAddSingleton<HolidayCalendarService>();
        services.TryAddSingleton<IHolidayCalendarProvider>(sp => sp.GetRequiredService<HolidayCalendarService>());
        services.TryAddSingleton<ISystemServiceStatusProvider>(_ => new DefaultSystemServiceStatusProvider());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStorageProviderFactory, LocalStorageProviderFactory>());
        services.TryAddSingleton<IStorageProviderRegistry, StorageProviderRegistry>();
        services.TryAddSingleton<IModuleConfigurationStore>(sp =>
        {
            ManagementHostRuntimeInfo? runtimeInfo = sp.GetService<ManagementHostRuntimeInfo>();
            string filePath = runtimeInfo is not null && !string.IsNullOrWhiteSpace(runtimeInfo.DataDirectory)
                ? Path.Combine(runtimeInfo.DataDirectory, "modules.json")
                : Path.Combine(AppContext.BaseDirectory, "data", "modules.json");
            return new FileModuleConfigurationStore(
                filePath,
                sp.GetRequiredService<IConfiguration>(),
                sp.GetService<ILogger<FileModuleConfigurationStore>>());
        });
        services.TryAddSingleton<ModuleConfigurationService>();

        services.AddScoped<IValidator<BootstrapRequest>, BootstrapRequestValidator>();
        services.AddScoped<IValidator<FtpUserUpsertRequest>, FtpUserUpsertValidator>();
        services.AddScoped<IValidator<FtpGroupUpsertRequest>, FtpGroupUpsertValidator>();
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
        static IResult RedirectIfLocalDocsAvailable(HttpContext httpContext)
        {
            ManagementHostRuntimeInfo? runtimeInfo = httpContext.RequestServices.GetService<ManagementHostRuntimeInfo>();
            LocalDocsResolution docs = LocalDocsService.Resolve(runtimeInfo?.DataDirectory);
            return docs.Available
                ? Results.Redirect(LocalDocsService.LocalDocsEntryUrl, permanent: false)
                : Results.NotFound();
        }

        app.MapGet("/docs", RedirectIfLocalDocsAvailable);
        app.MapGet("/docs/", RedirectIfLocalDocsAvailable);
        app.MapGet("/docs/{**path}", (string? path, HttpContext httpContext) =>
        {
            string? rawTarget = httpContext.Features.Get<IHttpRequestFeature>()?.RawTarget;
            if (LocalDocsService.ContainsEncodedTraversal(rawTarget)
                || LocalDocsService.ContainsEncodedTraversal(httpContext.Request.Path.Value))
            {
                return Results.NotFound();
            }

            ManagementHostRuntimeInfo? runtimeInfo = httpContext.RequestServices.GetService<ManagementHostRuntimeInfo>();
            LocalDocsResolution docs = LocalDocsService.Resolve(runtimeInfo?.DataDirectory);
            if (!docs.Available || string.IsNullOrWhiteSpace(docs.DocsDirectory))
            {
                return Results.NotFound();
            }

            if (!LocalDocsService.TryResolveSafeDocFilePath(
                    docs.DocsDirectory,
                    path,
                    out string fullPath,
                    out string contentType))
            {
                return Results.NotFound();
            }

            httpContext.Response.Headers["Cache-Control"] = "no-cache";
            httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(fullPath, contentType);
        });
        app.UseWebSockets();
        IFileProvider webRootProvider = CreateWebRootFileProvider(
            app.Environment.IsDevelopment(),
            app.Environment.WebRootPath);
        app.UseDefaultFiles(new DefaultFilesOptions
        {
            FileProvider = webRootProvider,
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = webRootProvider,
            OnPrepareResponse = ctx =>
            {
                IHeaderDictionary headers = ctx.Context.Response.Headers;
                headers["Cache-Control"] = "no-cache";
                headers["X-Content-Type-Options"] = "nosniff";
            },
        });
        app.UseMiddleware<AdminAuthMiddleware>();

        app.MapAuthEndpoints();
        app.MapManagementResourceEndpoints();
        app.MapPublicShareEndpoints(webRootProvider);
        app.MapClusterProtocolEndpoints();

        return app;
    }

    /// <summary>
    /// [CreateWebRootFileProvider] 実行環境に応じた <c>wwwroot</c> 静的ファイルプロバイダを生成します。
    /// Production（既定）ではアセンブリ埋め込みリソースのみを使用し、Development かつ物理 <c>wwwroot</c> 存在時のみ物理優先・埋め込みフォールバック構成を返します。
    /// </summary>
    /// <param name="isDevelopment">開発環境（<c>Development</c>）で実行中の場合は <c>true</c>。</param>
    /// <param name="physicalWebRootPath">物理 <c>wwwroot</c> ディレクトリパス（未存在または null 可）。</param>
    /// <returns>構成済みの <see cref="IFileProvider"/>。</returns>
    /// <remarks>
    /// 注意点：本番環境では外部 <c>wwwroot</c> フォルダを意図的に無視し、バイナリ埋め込みアセットのみを配信します。
    /// </remarks>
    public static IFileProvider CreateWebRootFileProvider(bool isDevelopment, string? physicalWebRootPath)
    {
        var embeddedProvider = new EmbeddedWebRootFileProvider(typeof(ManagementApiExtensions).Assembly);
        if (isDevelopment && !string.IsNullOrWhiteSpace(physicalWebRootPath) && Directory.Exists(physicalWebRootPath))
        {
            return new CompositeFileProvider(new PhysicalFileProvider(physicalWebRootPath), embeddedProvider);
        }

        return embeddedProvider;
    }
}

