// ============================================================================
// ファイル名 : NotificationsModule.cs
// 機能概要   : JinraiFTPD 公式リファレンスモジュール（Webhook 通知）の IJinraiModule エントリポイント
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

using System.Reflection;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Notifications;

/// <summary>
/// [NotificationsModule] FTP 操作イベントを外部 HTTP(S) Webhook へ通知する公式リファレンスモジュールです。
/// </summary>
/// <remarks>
/// 注意点：<c>JinraiFTPD.Contracts</c> のみを参照する疎結合設計とし、既定無効（<c>DefaultEnabled = false</c>）で後方互換性を維持します。
/// </remarks>
public sealed class NotificationsModule : IJinraiModule
{
    /// <summary>モジュールマニフェストの一意識別子。</summary>
    public const string ModuleId = "jinrai.notifications.webhook";

    private readonly ILogger<NotificationsModule>? _logger;
    private WebhookNotificationOptions? _configuredOptions;

    /// <summary>
    /// [NotificationsModule] 規定のパラメータなしでモジュールインスタンスを初期化します。
    /// </summary>
    public NotificationsModule()
        : this(null)
    {
    }

    /// <summary>
    /// [NotificationsModule] 任意の診断ロガーを指定してモジュールインスタンスを初期化します。
    /// </summary>
    /// <param name="logger">起動・停止ログ出力用ロガー（任意）。</param>
    public NotificationsModule(ILogger<NotificationsModule>? logger)
    {
        _logger = logger;
        Manifest = new JinraiModuleManifest(
            Id: ModuleId,
            Name: "Webhook 通知",
            Version: ResolveAssemblyVersion(),
            Category: "Notification",
            Description: "FTP イベント（ログイン・アップロード・削除）発生時に外部 HTTP(S) エンドポイントへ JSON Webhook を送信します。",
            DefaultEnabled: false);
    }

    /// <summary>
    /// [Manifest] 本モジュールの識別情報およびバージョンを含むマニフェストを取得します。
    /// </summary>
    public JinraiModuleManifest Manifest { get; }

    /// <summary>
    /// [ConfigureServices] <c>Modules:jinrai.notifications.webhook:Settings</c> を検証して DI サービスを登録します。
    /// </summary>
    /// <param name="services">ホストのサービスコレクション。</param>
    /// <param name="moduleConfig">モジュール固有の設定セクション。</param>
    /// <remarks>
    /// 注意点：HTTPS ポリシー違反や URL 未設定時は例外を送出し、Host ローダー側で当該モジュールのみ <c>Error</c> 状態へ隔離させます。
    /// </remarks>
    public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var options = new WebhookNotificationOptions();
        moduleConfig.Bind(options);
        options.ValidateAndGetUri();
        _configuredOptions = options;

        services.AddHttpClient(WebhookNotificationOptions.DefaultHttpClientName, client =>
        {
            // 各呼び出し単位で WebhookNotificationOptions.GetEffectiveTimeout() に基づく CTS 制御を行うため無制限とする
            client.Timeout = Timeout.InfiniteTimeSpan;
        });

        services.AddSingleton(options);
        services.AddSingleton<WebhookNotificationChannel>();
        services.AddSingleton<INotificationChannel>(sp => sp.GetRequiredService<WebhookNotificationChannel>());
        services.AddSingleton<IFtpEventHook>(sp => new NotificationFtpEventHook(
            sp.GetRequiredService<WebhookNotificationOptions>(),
            sp.GetRequiredService<WebhookNotificationChannel>(),
            sp.GetRequiredService<ILogger<NotificationFtpEventHook>>()));
    }

    /// <summary>
    /// [StartAsync] モジュール起動サマリを安全なエンドポイント表記（シークレット非出力）でログ出力します。
    /// </summary>
    /// <param name="cancellationToken">起動キャンセル通知用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：<see cref="WebhookNotificationOptions.SigningSecret"/> および URL パス・クエリは一切ログへ出力しません。
    /// </remarks>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_configuredOptions is not null)
        {
            string safeEndpoint = WebhookNotificationOptions.SanitizeUriForLog(_configuredOptions.WebhookUrl);
            string enabledEvents = string.Join(", ", _configuredOptions.GetEffectiveEventSet().OrderBy(static e => e, StringComparer.OrdinalIgnoreCase));
            int timeoutSeconds = _configuredOptions.GetEffectiveTimeoutSeconds();
            bool hasSignature = !string.IsNullOrEmpty(_configuredOptions.SigningSecret);

            _logger?.LogInformation(
                "NotificationsModule started (Endpoint={Endpoint}, Events=[{Events}], TimeoutSeconds={TimeoutSeconds}, SignatureEnabled={SignatureEnabled}).",
                safeEndpoint,
                enabledEvents,
                timeoutSeconds,
                hasSignature);
        }
        else
        {
            _logger?.LogInformation("NotificationsModule started.");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// [StopAsync] モジュール停止をログへ記録します。
    /// </summary>
    /// <param name="cancellationToken">停止キャンセル通知用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger?.LogInformation("NotificationsModule stopped.");
        return Task.CompletedTask;
    }

    private static string ResolveAssemblyVersion()
    {
        Assembly assembly = typeof(NotificationsModule).Assembly;
        string? informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            int plusIndex = informationalVersion.IndexOf('+', StringComparison.Ordinal);
            return plusIndex >= 0 ? informationalVersion[..plusIndex] : informationalVersion;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}

