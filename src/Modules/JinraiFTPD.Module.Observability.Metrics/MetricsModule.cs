// ============================================================================
// ファイル名 : MetricsModule.cs
// 機能概要   : 監視メトリクス連携公式モジュール（jinrai.observability.metrics）の IJinraiModule エントリポイント
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Reflection;
using System.Text;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Contracts.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [MetricsSinkTestResult] 接続テストにおける個別連携方式（Prometheus / Zabbix Trapper）の診断結果 DTO です。
/// </summary>
public sealed record MetricsSinkTestResult(
    string Sink,
    bool Enabled,
    bool Succeeded,
    long LatencyMs,
    string Message);

/// <summary>
/// [MetricsTestResponse] <c>POST /api/v1/modules/jinrai.observability.metrics/test</c> の応答 DTO です。
/// </summary>
public sealed record MetricsTestResponse(
    bool AllSucceeded,
    IReadOnlyList<MetricsSinkTestResult> Results,
    string Summary);

/// <summary>
/// [MetricsScrapeEndpointPolicy] 有効化された Prometheus スクレイプ要求の識別および IP/CIDR・Bearer 認証を実行します。
/// </summary>
public sealed class MetricsScrapeEndpointPolicy : IMetricsScrapePathMatcher
{
    private readonly MetricsOptions _options;
    private readonly string _normalizedPath;
    private readonly IReadOnlyList<MetricsCidrRule> _allowedCidrs;

    /// <summary>
    /// [MetricsScrapeEndpointPolicy] 設定から公開パスと CIDR ルールを事前解析して初期化します。
    /// </summary>
    public MetricsScrapeEndpointPolicy(MetricsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _normalizedPath = options.GetNormalizedPrometheusPath();
        _allowedCidrs = MetricsCidrMatcher.ParseAllowedCidrs(options.PrometheusAllowedCidrs, out _);
    }

    /// <summary>正規化済みの Prometheus 公開パスを取得します。</summary>
    public string NormalizedPath => _normalizedPath;

    /// <inheritdoc />
    public bool IsEnabledScrapeRequest(string method, string? requestPath)
    {
        if (!_options.PrometheusEnabled || !HttpMethods.IsGet(method) || string.IsNullOrEmpty(requestPath))
        {
            return false;
        }

        return string.Equals(requestPath, _normalizedPath, StringComparison.Ordinal);
    }

    /// <summary>
    /// [HandleScrapeAsync] IP/CIDR および Bearer トークン検証を行い、Prometheus テキスト形式を応答します。
    /// </summary>
    /// <param name="http">現在の HTTP コンテキスト。</param>
    /// <param name="collector">メトリクスカウンタ保持コレクタ。</param>
    /// <param name="snapshotProvider">ホストスナップショット供給元（任意）。</param>
    public async Task HandleScrapeAsync(
        HttpContext http,
        MetricsCollector collector,
        IMetricsSnapshotProvider? snapshotProvider)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(collector);

        if (!_options.PrometheusEnabled)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!MetricsCidrMatcher.IsAllowed(http.Connection.RemoteIpAddress, _allowedCidrs))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (_options.PrometheusRequireAuth
            && !MetricsCidrMatcher.VerifyBearerToken(http.Request.Headers.Authorization.ToString(), _options.PrometheusBearerToken))
        {
            http.Response.Headers["WWW-Authenticate"] = "Bearer realm=\"JinraiFTPD Metrics\"";
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        MetricsPointSnapshot snapshot = collector.Collect(snapshotProvider);
        PrometheusFormatResult formatted = PrometheusTextFormatter.Format(snapshot);

        http.Response.StatusCode = StatusCodes.Status200OK;
        http.Response.ContentType = PrometheusTextFormatter.ContentType;
        http.Response.Headers["Cache-Control"] = "no-store";
        byte[] bytes = Encoding.UTF8.GetBytes(formatted.Body);
        await http.Response.Body.WriteAsync(bytes, http.RequestAborted).ConfigureAwait(false);
    }
}

/// <summary>
/// [MetricsModule] Prometheus / OpenMetrics <c>/metrics</c> 公開および Zabbix Trapper 定期送信を提供する公式モジュールです。
/// </summary>
public sealed class MetricsModule : IJinraiModule
{
    /// <summary>モジュール一意識別子。</summary>
    public const string ModuleId = "jinrai.observability.metrics";

    /// <summary>接続テスト API エンドポイントパス。</summary>
    public const string TestEndpointPath = "/api/v1/modules/jinrai.observability.metrics/test";

    private readonly ILogger<MetricsModule>? _logger;
    private MetricsOptions? _configuredOptions;
    private MetricsScrapeEndpointPolicy? _endpointPolicy;

    /// <summary>
    /// [MetricsModule] 既定パラメータなしでモジュールインスタンスを初期化します。
    /// </summary>
    public MetricsModule()
        : this(null)
    {
    }

    /// <summary>
    /// [MetricsModule] 任意の診断ロガーを指定してモジュールインスタンスを初期化します。
    /// </summary>
    public MetricsModule(ILogger<MetricsModule>? logger)
    {
        _logger = logger;
        Manifest = new JinraiModuleManifest(
            Id: ModuleId,
            Name: "監視メトリクス連携",
            Version: ResolveAssemblyVersion(),
            Category: "Observability",
            Description: "Prometheus / OpenMetrics 形式の /metrics エンドポイント公開、および Zabbix Trapper プロトコルによる定期メトリクス送信を行います。",
            DefaultEnabled: false);
    }

    /// <inheritdoc />
    public JinraiModuleManifest Manifest { get; }

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var options = new MetricsOptions();
        moduleConfig.Bind(options);
        _configuredOptions = options;
        _endpointPolicy = new MetricsScrapeEndpointPolicy(options);

        services.AddSingleton(options);
        services.AddSingleton(_endpointPolicy);
        services.AddSingleton<IMetricsScrapePathMatcher>(_endpointPolicy);
        services.AddSingleton<MetricsCollector>();
        services.AddSingleton<ZabbixSenderClient>();
        services.AddSingleton<IFtpEventHook, MetricsFtpEventHook>();
        services.AddSingleton<IObservabilityEventSink, MetricsObservabilitySink>();
        services.AddHostedService<ZabbixPushHostedService>();
    }

    /// <inheritdoc />
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        MetricsOptions options = _configuredOptions ?? new MetricsOptions();
        MetricsScrapeEndpointPolicy policy = _endpointPolicy ?? new MetricsScrapeEndpointPolicy(options);

        endpoints.MapGet(policy.NormalizedPath, async (
            HttpContext http,
            MetricsCollector collector) =>
        {
            IMetricsSnapshotProvider? snapshotProvider = http.RequestServices.GetService<IMetricsSnapshotProvider>();
            await policy.HandleScrapeAsync(http, collector, snapshotProvider).ConfigureAwait(false);
        });

        endpoints.MapPost(TestEndpointPath, async (
            HttpContext http,
            MetricsOptions activeOptions,
            MetricsCollector collector,
            ZabbixSenderClient zabbixClient,
            CancellationToken ct) =>
        {
            ModuleEndpointAccessOutcome access = ModuleEndpointAuthorization.EvaluateReadOnlyAdminAccess(http.User);
            if (access == ModuleEndpointAccessOutcome.Unauthenticated)
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            if (access == ModuleEndpointAccessOutcome.Forbidden)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            IMetricsSnapshotProvider? snapshotProvider = http.RequestServices.GetService<IMetricsSnapshotProvider>();
            MetricsTestResponse response = await RunConnectionTestAsync(activeOptions, collector, zabbixClient, snapshotProvider, ct).ConfigureAwait(false);
            return Results.Ok(response);
        });
    }

    /// <summary>
    /// [RunConnectionTestAsync] Prometheus レンダリング検証および Zabbix Trapper ライブ送信テストを実行します。
    /// </summary>
    public static async Task<MetricsTestResponse> RunConnectionTestAsync(
        MetricsOptions options,
        MetricsCollector collector,
        ZabbixSenderClient zabbixClient,
        IMetricsSnapshotProvider? snapshotProvider,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(collector);
        ArgumentNullException.ThrowIfNull(zabbixClient);

        if (!options.PrometheusEnabled && !options.ZabbixEnabled)
        {
            return new MetricsTestResponse(
                AllSucceeded: false,
                Results: [],
                Summary: "Prometheus または Zabbix Trapper のいずれかを有効にして保存してください。");
        }

        var results = new List<MetricsSinkTestResult>(2);
        MetricsPointSnapshot snapshot = collector.Collect(snapshotProvider);

        if (options.PrometheusEnabled)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            IReadOnlyList<string> errors = options.CollectValidationErrors(requireAtLeastOneSink: false);
            var promErrors = errors.Where(static e => e.Contains("Prometheus", StringComparison.OrdinalIgnoreCase)
                || e.Contains("Bearer", StringComparison.OrdinalIgnoreCase)).ToList();

            if (promErrors.Count > 0)
            {
                sw.Stop();
                results.Add(new MetricsSinkTestResult(
                    "Prometheus",
                    Enabled: true,
                    Succeeded: false,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Message: string.Join(" / ", promErrors)));
            }
            else
            {
                PrometheusFormatResult formatted = PrometheusTextFormatter.Format(snapshot);
                int byteLen = Encoding.UTF8.GetByteCount(formatted.Body);
                sw.Stop();
                results.Add(new MetricsSinkTestResult(
                    "Prometheus",
                    Enabled: true,
                    Succeeded: true,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Message: $"公開パス '{options.GetNormalizedPrometheusPath()}' のレンダリングに成功しました。系列数: {formatted.SeriesCount} / サイズ: {byteLen} バイトです。"));
            }
        }

        if (options.ZabbixEnabled)
        {
            ZabbixSendResult zbx = await zabbixClient.SendAsync(options, snapshot, ct).ConfigureAwait(false);
            results.Add(new MetricsSinkTestResult(
                "ZabbixTrapper",
                Enabled: true,
                Succeeded: zbx.Succeeded,
                LatencyMs: zbx.LatencyMs,
                Message: zbx.Message));
        }

        bool allOk = results.All(static r => r.Succeeded);
        string summary = allOk
            ? "すべての有効な監視メトリクス連携の接続テストに成功しました。"
            : "一部の監視メトリクス連携テストに失敗しました。各詳細メッセージを確認してください。";

        return new MetricsTestResponse(allOk, results, summary);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ValidateSettings(IConfiguration moduleConfig, bool enabled)
        => MetricsOptions.ValidateConfiguration(moduleConfig, enabled);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_configuredOptions is not null)
        {
            _logger?.LogInformation(
                "MetricsModule started (Prometheus={PrometheusEnabled}, Path={Path}, RequireAuth={RequireAuth}, Zabbix={ZabbixEnabled}).",
                _configuredOptions.PrometheusEnabled,
                _configuredOptions.GetNormalizedPrometheusPath(),
                _configuredOptions.PrometheusRequireAuth,
                _configuredOptions.ZabbixEnabled);
        }
        else
        {
            _logger?.LogInformation("MetricsModule started.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger?.LogInformation("MetricsModule stopped.");
        return Task.CompletedTask;
    }

    private static string ResolveAssemblyVersion()
    {
        Assembly asm = typeof(MetricsModule).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+', StringComparison.Ordinal);
            return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
        }

        return asm.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
