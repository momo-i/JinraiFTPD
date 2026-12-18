// ============================================================================
// ファイル名 : ClamAvModule.cs
// 機能概要   : ClamAV ウイルススキャン連携モジュールの IJinraiModule エントリポイントおよびヘルスチェック API 登録
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Reflection;
using System.Security.Claims;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Notifications;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Security.ClamAv;

/// <summary>
/// [ClamAvHealthResponse] <c>GET /api/v1/modules/clamav/health</c> エンドポイントの応答 DTO です。
/// </summary>
/// <param name="Reachable"><c>zPING</c> により <c>clamd</c> の疎通が確認できた場合は <see langword="true"/>。</param>
/// <param name="Version"><c>zVERSION</c> で取得したバージョン文字列（疎通不可時は <see langword="null"/>）。</param>
/// <param name="EndpointType">接続種別（<c>Tcp</c> または <c>UnixSocket</c>）。</param>
/// <param name="FailurePolicy">適用中の障害時ポリシー（<c>FailClose</c> / <c>FailOpen</c>）。</param>
/// <param name="MaxScanSizeBytes">適用中の最大スキャン対象サイズ（バイト単位）。</param>
public sealed record ClamAvHealthResponse(
    bool Reachable,
    string? Version,
    string EndpointType,
    string FailurePolicy,
    long MaxScanSizeBytes);

/// <summary>
/// [ClamAvModule] アップロード確定前に ClamAV (<c>clamd</c>) へストリーム送信してウイルススキャンを実行する公式セキュリティモジュールです。
/// </summary>
/// <remarks>
/// 注意点：<c>JinraiFTPD.Contracts</c> のみを参照し、既定無効（<c>DefaultEnabled = false</c>）で動作します。起動時に <c>clamd</c> が未起動でも警告ログのみに留めホスト起動をブロックしません。
/// </remarks>
public sealed class ClamAvModule : IJinraiModule
{
    /// <summary>モジュールマニフェストの一意識別子。</summary>
    public const string ModuleId = "jinrai.security.clamav";

    /// <summary>ClamAV 疎通確認管理 API エンドポイントパス。</summary>
    public const string HealthEndpointPath = "/api/v1/modules/clamav/health";

    private static readonly string[] AllowedHealthRoles = ["Auditor", "Operator", "SuperAdmin"];

    private readonly ILogger<ClamAvModule>? _logger;
    private ClamAvOptions? _configuredOptions;
    private IClamAvClient? _client;

    /// <summary>
    /// [ClamAvModule] 既定パラメータなしでモジュールインスタンスを初期化します。
    /// </summary>
    public ClamAvModule()
        : this(null)
    {
    }

    /// <summary>
    /// [ClamAvModule] 任意の診断ロガーを指定してモジュールインスタンスを初期化します。
    /// </summary>
    /// <param name="logger">起動・停止ログ出力用ロガー（任意）。</param>
    public ClamAvModule(ILogger<ClamAvModule>? logger)
    {
        _logger = logger;
        Manifest = new JinraiModuleManifest(
            Id: ModuleId,
            Name: "ClamAV ウイルススキャン",
            Version: ResolveAssemblyVersion(),
            Category: "Security",
            Description: "アップロード確定前に ClamAV (clamd) へストリーム送信してウイルススキャンを行い、マルウェア検知時に配置を拒否します。",
            DefaultEnabled: false);
    }

    /// <summary>
    /// [Manifest] 本モジュールの識別情報およびバージョンを含むマニフェストを取得します。
    /// </summary>
    public JinraiModuleManifest Manifest { get; }

    /// <summary>
    /// [ConfigureServices] <c>Modules:jinrai.security.clamav:Settings</c> を検証し、<see cref="IClamAvClient"/> および <see cref="IFtpEventHook"/> を登録します。
    /// </summary>
    /// <param name="services">ホストのサービスコレクション。</param>
    /// <param name="moduleConfig">モジュール固有の設定セクション。</param>
    /// <remarks>
    /// 注意点：設定不正時は例外を送出し、Host ローダー側で本モジュールのみ <c>Error</c> 状態へ隔離させます。
    /// </remarks>
    public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var options = new ClamAvOptions();
        moduleConfig.Bind(options);
        options.Validate();
        _configuredOptions = options;
        _client = new ClamAvClient(options);

        services.AddSingleton(options);
        services.AddSingleton<IClamAvClient>(_client);
        services.AddSingleton<IFtpEventHook>(sp => new ClamAvFtpEventHook(
            sp.GetRequiredService<ClamAvOptions>(),
            sp.GetRequiredService<IClamAvClient>(),
            sp.GetRequiredService<ILogger<ClamAvFtpEventHook>>(),
            sp.GetServices<INotificationChannel>()));
    }

    /// <summary>
    /// [MapEndpoints] 認証済み管理者向けの ClamAV 疎通確認エンドポイント（<c>GET /api/v1/modules/clamav/health</c>）を登録します。
    /// </summary>
    /// <param name="endpoints">ASP.NET Core のエンドポイントルートビルダー。</param>
    /// <remarks>
    /// 注意点：未認証アクセス（401）および権限不足ロール（403）を拒否し、応答へホスト名・IP・ソケットパス等の内部接続先情報は含めません。
    /// </remarks>
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(HealthEndpointPath, async (
            HttpContext http,
            IClamAvClient client,
            ClamAvOptions options,
            CancellationToken ct) =>
        {
            if (http.User.Identity?.IsAuthenticated != true)
            {
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            }

            string? role = http.User.FindFirstValue(ClaimTypes.Role);
            if (role is null || !AllowedHealthRoles.Contains(role, StringComparer.Ordinal))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            bool reachable = false;
            string? version = null;

            try
            {
                reachable = await client.PingAsync(ct).ConfigureAwait(false);
                if (reachable)
                {
                    version = await client.GetVersionAsync(ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                reachable = false;
                version = null;
            }

            return Results.Ok(new ClamAvHealthResponse(
                Reachable: reachable,
                Version: version,
                EndpointType: options.GetEndpointType(),
                FailurePolicy: options.FailurePolicy.ToString(),
                MaxScanSizeBytes: options.GetEffectiveMaxScanSizeBytes()));
        });
    }

    /// <summary>
    /// [StartAsync] モジュール起動時の設定サマリログ出力および非ブロッキングな <c>clamd</c> 疎通チェックを行います。
    /// </summary>
    /// <param name="cancellationToken">起動キャンセル通知用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：起動時に <c>clamd</c> へ到達できない場合でも例外は送出せず警告ログのみ出力し、アップロード時の <see cref="ClamAvOptions.FailurePolicy"/> で制御します。
    /// </remarks>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_configuredOptions is null)
        {
            _logger?.LogInformation("ClamAvModule started.");
            return;
        }

        _logger?.LogInformation(
            "ClamAvModule started (EndpointType={EndpointType}, Port={Port}, FailurePolicy={FailurePolicy}, MaxScanSizeBytes={MaxScanSizeBytes}, MaxScanSizePolicy={MaxScanSizePolicy}, TimeoutSeconds={TimeoutSeconds}).",
            _configuredOptions.GetEndpointType(),
            _configuredOptions.UseUnixSocket ? 0 : _configuredOptions.Port,
            _configuredOptions.FailurePolicy,
            _configuredOptions.GetEffectiveMaxScanSizeBytes(),
            _configuredOptions.MaxScanSizePolicy,
            _configuredOptions.GetEffectiveTimeoutSeconds());

        if (_client is null)
        {
            return;
        }

        using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probeCts.CancelAfter(TimeSpan.FromSeconds(Math.Min(_configuredOptions.GetEffectiveTimeoutSeconds(), 2)));

        try
        {
            bool reachable = await _client.PingAsync(probeCts.Token).ConfigureAwait(false);
            if (!reachable)
            {
                _logger?.LogWarning(
                    "ClamAV daemon did not respond with PONG during startup probe (EndpointType={EndpointType}). Upload enforcement will follow FailurePolicy={FailurePolicy}.",
                    _configuredOptions.GetEndpointType(),
                    _configuredOptions.FailurePolicy);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger?.LogWarning(
                ex,
                "ClamAV daemon is unreachable during startup probe (EndpointType={EndpointType}). Host startup will continue; upload enforcement will follow FailurePolicy={FailurePolicy}.",
                _configuredOptions.GetEndpointType(),
                _configuredOptions.FailurePolicy);
        }
    }

    /// <summary>
    /// [StopAsync] モジュール停止をログへ記録します。
    /// </summary>
    /// <param name="cancellationToken">停止キャンセル通知用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger?.LogInformation("ClamAvModule stopped.");
        return Task.CompletedTask;
    }

    private static string ResolveAssemblyVersion()
    {
        Assembly assembly = typeof(ClamAvModule).Assembly;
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

