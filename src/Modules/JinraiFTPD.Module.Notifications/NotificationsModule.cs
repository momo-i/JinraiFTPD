// ============================================================================
// ファイル名 : NotificationsModule.cs
// 機能概要   : JinraiFTPD 公式リファレンスモジュール（カスタム Webhook 通知）の IJinraiModule エントリポイント
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-25
// ============================================================================

using System.Globalization;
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
            Name: "カスタム Webhook 通知",
            Version: ResolveAssemblyVersion(),
            Category: "Notification",
            Description: "FTP イベント（ログイン・アップロード・削除・マルウェア検知）発生時に、外部 HTTP(S) エンドポイントへカスタム JSON Webhook（HMAC-SHA256 署名対応）を送信します。",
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
    /// [ValidateSettings] 管理 API からの設定更新時に <c>WebhookUrl</c>・<c>TimeoutSeconds</c> 等の妥当性を事前検証します。
    /// </summary>
    /// <param name="moduleConfig">保存予定の設定セクション。</param>
    /// <param name="enabled">更新後の有効化フラグ。</param>
    /// <returns>検証エラー一覧（妥当な場合は空配列）。</returns>
    public IReadOnlyList<string> ValidateSettings(IConfiguration moduleConfig, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var errors = new List<string>();
        string? rawTimeout = moduleConfig["TimeoutSeconds"];
        if (!string.IsNullOrWhiteSpace(rawTimeout)
            && (!int.TryParse(rawTimeout.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeoutSeconds)
                || timeoutSeconds < WebhookNotificationOptions.MinTimeoutSeconds
                || timeoutSeconds > WebhookNotificationOptions.MaxTimeoutSeconds))
        {
            errors.Add($"TimeoutSeconds は {WebhookNotificationOptions.MinTimeoutSeconds}〜{WebhookNotificationOptions.MaxTimeoutSeconds} の整数で指定してください。");
        }

        string? rawInsecure = moduleConfig["AllowInsecureHttp"];
        if (!string.IsNullOrWhiteSpace(rawInsecure) && !bool.TryParse(rawInsecure.Trim(), out _))
        {
            errors.Add("AllowInsecureHttp は真偽値(true/false)で指定してください。");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        var options = new WebhookNotificationOptions();
        try
        {
            moduleConfig.Bind(options);
        }
        catch (Exception ex)
        {
            return [$"設定値の型が不正です: {ex.Message}"];
        }

        if ((enabled || !string.IsNullOrWhiteSpace(options.WebhookUrl))
            && !WebhookNotificationOptions.TryValidateWebhookUri(options.WebhookUrl, options.AllowInsecureHttp, out _, out string? uriError))
        {
            errors.Add($"WebhookUrl の指定が不正です: {uriError}");
        }

        return errors;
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

