// ============================================================================
// ファイル名 : LogForwarderModule.cs
// 機能概要   : SIEM & ログ転送公式モジュール（jinrai.observability.logforwarder）の IJinraiModule エントリポイント
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Reflection;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Notifications;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Contracts.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [LogForwarderTestRequest] 接続テスト API の任意リクエストボディです。
/// </summary>
public sealed record LogForwarderTestRequest(IReadOnlyList<string>? Targets = null);

/// <summary>
/// [LogForwarderModule] FTP・セキュリティ・監査イベントを Syslog / SIEM HTTP / Windows イベントログへ非同期転送する公式モジュールです。
/// </summary>
public sealed class LogForwarderModule : IJinraiModule
{
    /// <summary>モジュール一意識別子。</summary>
    public const string ModuleId = "jinrai.observability.logforwarder";

    /// <summary>接続テスト API エンドポイントパス。</summary>
    public const string TestEndpointPath = "/api/v1/modules/jinrai.observability.logforwarder/test";

    private readonly ILogger<LogForwarderModule>? _logger;
    private LogForwarderOptions? _configuredOptions;

    /// <summary>
    /// [LogForwarderModule] 既定パラメータなしでモジュールインスタンスを初期化します。
    /// </summary>
    public LogForwarderModule()
        : this(null)
    {
    }

    /// <summary>
    /// [LogForwarderModule] 任意の診断ロガーを指定してモジュールインスタンスを初期化します。
    /// </summary>
    public LogForwarderModule(ILogger<LogForwarderModule>? logger)
    {
        _logger = logger;
        Manifest = new JinraiModuleManifest(
            Id: ModuleId,
            Name: "SIEM & ログ転送",
            Version: ResolveAssemblyVersion(),
            Category: "Observability",
            Description: "FTP イベント・セキュリティイベント・監査イベントを Syslog (RFC 5424 / CEF / JSON)、SIEM HTTP エンドポイント、または Windows イベントログへ非同期転送します。",
            DefaultEnabled: false);
    }

    /// <inheritdoc />
    public JinraiModuleManifest Manifest { get; }

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var options = new LogForwarderOptions();
        moduleConfig.Bind(options);
        options.Validate(requireAtLeastOneSink: false);
        _configuredOptions = options;

        services.AddHttpClient(LogForwarderOptions.DefaultHttpClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        });

        services.AddSingleton(options);
        services.AddSingleton<ISyslogSink, SyslogSink>();
        services.AddSingleton<ISiemHttpSink, SiemHttpSink>();
        services.AddSingleton<IWindowsEventLogSink, WindowsEventLogSink>();
        services.AddSingleton<LogForwarderDispatcher>();
        services.AddSingleton<IObservabilityEventSink>(sp => sp.GetRequiredService<LogForwarderDispatcher>());
        services.AddSingleton<IFtpEventHook, LogForwarderFtpEventHook>();
        services.AddSingleton<INotificationChannel, LogForwarderNotificationChannel>();
        services.AddHostedService<LogForwarderHostedService>();
    }

    /// <inheritdoc />
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(TestEndpointPath, async (
            HttpContext http,
            LogForwarderDispatcher dispatcher,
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

            LogForwarderTestRequest? req = null;
            if (http.Request.ContentLength is > 0)
            {
                try
                {
                    req = await http.Request.ReadFromJsonAsync<LogForwarderTestRequest>(ct).ConfigureAwait(false);
                }
                catch
                {
                    return Results.BadRequest(new { error = "リクエスト JSON の形式が不正です。" });
                }
            }

            LogForwarderTestResponse response = await dispatcher.RunConnectionTestAsync(req?.Targets, ct).ConfigureAwait(false);
            return Results.Ok(response);
        });
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ValidateSettings(IConfiguration moduleConfig, bool enabled)
        => LogForwarderOptions.ValidateConfiguration(moduleConfig, enabled);

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_configuredOptions is not null)
        {
            _logger?.LogInformation(
                "LogForwarderModule started (Syslog={Syslog}, Protocol={Protocol}, SiemHttp={SiemHttp}, AuthMode={AuthMode}, WindowsEventLog={WinLog}).",
                _configuredOptions.SyslogEnabled,
                _configuredOptions.GetSyslogProtocol(),
                _configuredOptions.SiemHttpEnabled,
                _configuredOptions.GetSiemAuthMode(),
                _configuredOptions.WindowsEventLogEnabled);
        }
        else
        {
            _logger?.LogInformation("LogForwarderModule started.");
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _logger?.LogInformation("LogForwarderModule stopped.");
        return Task.CompletedTask;
    }

    private static string ResolveAssemblyVersion()
    {
        Assembly asm = typeof(LogForwarderModule).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+', StringComparison.Ordinal);
            return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
        }

        return asm.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}

