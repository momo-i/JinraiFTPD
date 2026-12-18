// ============================================================================
// ファイル名 : S3StorageModule.cs
// 機能概要   : S3 互換ストレージモジュール (jinrai.storage.s3) の IJinraiModule エントリポイントおよび設定検証定義
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Globalization;
using System.Reflection;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Storage.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Storage.S3;

/// <summary>
/// [S3StorageModule] AWS S3 / MinIO / Cloudflare R2 等の S3 互換オブジェクトストレージを VFS マウントバックエンドとして登録する公式ストレージモジュールです。
/// </summary>
/// <remarks>
/// 注意点：既定無効（<c>DefaultEnabled = false</c>）で提供され、<c>JinraiFTPD.Contracts</c> と <c>JinraiFTPD.Storage.Abstractions</c> のみを参照します。
/// </remarks>
public sealed class S3StorageModule : IJinraiModule
{
    /// <summary>モジュールマニフェストの一意識別子。</summary>
    public const string ModuleId = "jinrai.storage.s3";

    private readonly ILogger<S3StorageModule>? _logger;
    private S3ModuleOptions? _configuredOptions;

    /// <summary>
    /// [S3StorageModule] 既定パラメータなしでモジュールインスタンスを初期化します。
    /// </summary>
    public S3StorageModule()
        : this(null)
    {
    }

    /// <summary>
    /// [S3StorageModule] 任意の診断ロガーを指定してモジュールインスタンスを初期化します。
    /// </summary>
    /// <param name="logger">起動・停止ログ出力用ロガー（任意）。</param>
    public S3StorageModule(ILogger<S3StorageModule>? logger)
    {
        _logger = logger;
        Manifest = new JinraiModuleManifest(
            Id: ModuleId,
            Name: "S3 互換ストレージ",
            Version: ResolveAssemblyVersion(),
            Category: "Storage",
            Description: "AWS S3 / MinIO / Cloudflare R2 等の S3 互換オブジェクトストレージを VFS マウントバックエンドとして利用可能にします。",
            DefaultEnabled: false);
    }

    /// <summary>
    /// [Manifest] 本モジュールの識別情報およびバージョンを含むマニフェストを取得します。
    /// </summary>
    public JinraiModuleManifest Manifest { get; }

    /// <summary>
    /// [ConfigureServices] <c>Modules:jinrai.storage.s3:Settings</c> をバインド・検証し、<see cref="S3ModuleOptions"/> と <see cref="S3StorageProviderFactory"/> を DI コンテナへ登録します。
    /// </summary>
    /// <param name="services">ホストのサービスコレクション。</param>
    /// <param name="moduleConfig">モジュール固有の設定セクション。</param>
    public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var options = new S3ModuleOptions();
        moduleConfig.Bind(options);
        options.Validate();
        _configuredOptions = options;

        services.AddSingleton(options);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IStorageProviderFactory>(sp => new S3StorageProviderFactory(
            sp.GetRequiredService<S3ModuleOptions>(),
            httpClient: null,
            sp.GetService<TimeProvider>(),
            sp.GetService<ILoggerFactory>()));
    }

    /// <summary>
    /// [ValidateSettings] 管理 API からの設定更新時に S3 モジュール既定設定を事前検証します。
    /// </summary>
    /// <param name="moduleConfig">保存予定の設定セクション。</param>
    /// <param name="enabled">更新後にモジュールを有効化するかどうか。</param>
    /// <returns>検証エラー一覧（妥当な場合は空配列）。</returns>
    public IReadOnlyList<string> ValidateSettings(IConfiguration moduleConfig, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var errors = new List<string>();

        string? rawTimeout = moduleConfig["TimeoutSeconds"];
        if (!string.IsNullOrWhiteSpace(rawTimeout) &&
            (!int.TryParse(rawTimeout.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeout) ||
             timeout < S3ModuleOptions.MinTimeoutSeconds ||
             timeout > S3ModuleOptions.MaxTimeoutSeconds))
        {
            errors.Add($"TimeoutSeconds は {S3ModuleOptions.MinTimeoutSeconds}〜{S3ModuleOptions.MaxTimeoutSeconds} の整数で指定してください。");
        }

        string? rawThreshold = moduleConfig["MultipartThresholdBytes"];
        if (!string.IsNullOrWhiteSpace(rawThreshold) &&
            (!long.TryParse(rawThreshold.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long threshold) ||
             threshold <= 0))
        {
            errors.Add("MultipartThresholdBytes は 1 以上の整数で指定してください。");
        }

        string? rawPartSize = moduleConfig["MultipartPartSizeBytes"];
        if (!string.IsNullOrWhiteSpace(rawPartSize) &&
            (!long.TryParse(rawPartSize.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long partSize) ||
             partSize < S3ModuleOptions.MinMultipartPartSizeBytes))
        {
            errors.Add($"MultipartPartSizeBytes は S3 仕様の最小パート長である {S3ModuleOptions.MinMultipartPartSizeBytes} バイト(5 MiB)以上を指定してください。");
        }

        string? rawMaxRename = moduleConfig["MaxRenameObjects"];
        if (!string.IsNullOrWhiteSpace(rawMaxRename) &&
            (!int.TryParse(rawMaxRename.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxRename) ||
             maxRename < 1 ||
             maxRename > S3ModuleOptions.MaxAllowedRenameObjects))
        {
            errors.Add($"MaxRenameObjects は 1〜{S3ModuleOptions.MaxAllowedRenameObjects} の整数で指定してください。");
        }

        string? rawForcePathStyle = moduleConfig["DefaultForcePathStyle"];
        if (!string.IsNullOrWhiteSpace(rawForcePathStyle) &&
            !bool.TryParse(rawForcePathStyle.Trim(), out _))
        {
            errors.Add("DefaultForcePathStyle には true または false を指定してください。");
        }

        string? rawEndpoint = moduleConfig["DefaultEndpoint"];
        if (!string.IsNullOrWhiteSpace(rawEndpoint) &&
            !S3ModuleOptions.TryValidateEndpointUri(rawEndpoint, out _, out string? epErr))
        {
            errors.Add($"DefaultEndpoint: {epErr}");
        }

        string? rawRegion = moduleConfig["DefaultRegion"];
        if (rawRegion is not null && !S3ModuleOptions.IsValidRegion(rawRegion))
        {
            errors.Add("DefaultRegion は空白や制御文字を含まない有効なリージョン名を指定してください。");
        }

        bool hasKeyId = !string.IsNullOrWhiteSpace(moduleConfig["DefaultAccessKeyId"]);
        bool hasSecret = !string.IsNullOrWhiteSpace(moduleConfig["DefaultSecretAccessKey"]);
        if (hasKeyId != hasSecret)
        {
            errors.Add("DefaultAccessKeyId と DefaultSecretAccessKey は両方指定するか、両方空にしてください。");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        var options = new S3ModuleOptions();
        try
        {
            moduleConfig.Bind(options);
        }
        catch (Exception ex)
        {
            return [$"設定値の型が不正です: {ex.Message}"];
        }

        if (!options.TryValidate(out IReadOnlyList<string> modelErrors))
        {
            errors.AddRange(modelErrors);
        }

        return errors;
    }

    /// <summary>
    /// [StartAsync] モジュール起動時の設定サマリログを出力します。
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_configuredOptions is null)
        {
            _logger?.LogInformation("S3StorageModule started.");
            return Task.CompletedTask;
        }

        _logger?.LogInformation(
            "S3StorageModule started (DefaultRegion={Region}, DefaultForcePathStyle={ForcePathStyle}, TimeoutSeconds={TimeoutSeconds}, MultipartThresholdBytes={Threshold}, MultipartPartSizeBytes={PartSize}, MaxRenameObjects={MaxRename}).",
            _configuredOptions.DefaultRegion,
            _configuredOptions.DefaultForcePathStyle,
            _configuredOptions.GetEffectiveTimeoutSeconds(),
            _configuredOptions.GetEffectiveMultipartThresholdBytes(),
            _configuredOptions.GetEffectiveMultipartPartSizeBytes(),
            _configuredOptions.GetEffectiveMaxRenameObjects());
        return Task.CompletedTask;
    }

    /// <summary>
    /// [StopAsync] モジュール停止をログへ記録します。
    /// </summary>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger?.LogInformation("S3StorageModule stopped.");
        return Task.CompletedTask;
    }

    private static string ResolveAssemblyVersion()
    {
        Assembly assembly = typeof(S3StorageModule).Assembly;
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

