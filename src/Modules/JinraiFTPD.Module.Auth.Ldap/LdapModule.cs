// ============================================================================
// ファイル名 : LdapModule.cs
// 機能概要   : LDAP / Active Directory 認証モジュール (jinrai.auth.ldap) の IJinraiModule エントリポイントおよび疎通確認 API
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using JinraiFTPD.Contracts.Auth;
using JinraiFTPD.Contracts.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Auth.Ldap;

/// <summary>
/// [LdapHealthResponse] <c>GET /api/v1/modules/ldap/health</c> エンドポイントの非機密応答 DTO です。
/// </summary>
/// <param name="Reachable">LDAP サーバーへの疎通が確認できた場合は <see langword="true"/>。</param>
/// <param name="SecurityMode">適用中の TLS セキュリティモード（<c>Ldaps</c> / <c>StartTls</c> / <c>Plain</c>）。</param>
/// <param name="Endpoint">接続先エンドポイント表記。</param>
/// <param name="BindSucceeded">サービスアカウント Bind（未設定時は接続成功）が成功したか。</param>
/// <param name="BaseDnChecked">Base DN（またはルート DSE）検索に成功したか。</param>
/// <param name="LatencyMs">疎通確認所要時間（ミリ秒）。</param>
/// <param name="Message">管理 UI 表示用の日本語メッセージ。</param>
public sealed record LdapHealthResponse(
    bool Reachable,
    string SecurityMode,
    string Endpoint,
    bool BindSucceeded,
    bool BaseDnChecked,
    long LatencyMs,
    string Message);

/// <summary>
/// [LdapModule] Active Directory / OpenLDAP 等の LDAP v3 ディレクトリ認証を提供する公式モジュールです。
/// </summary>
/// <remarks>
/// 注意点：<c>JinraiFTPD.Contracts</c> のみを参照し、既定無効（<c>DefaultEnabled = false</c>）で動作します。
/// </remarks>
public sealed class LdapModule : IJinraiModule
{
    /// <summary>モジュールマニフェストの一意識別子。</summary>
    public const string ModuleId = "jinrai.auth.ldap";

    /// <summary>LDAP 疎通確認管理 API エンドポイントパス。</summary>
    public const string HealthEndpointPath = "/api/v1/modules/ldap/health";

    private static readonly string[] AllowedHealthRoles = ["Auditor", "Operator", "SuperAdmin"];

    private readonly ILogger<LdapModule>? _logger;
    private LdapOptions? _configuredOptions;

    /// <summary>
    /// [LdapModule] 既定パラメータなしでモジュールインスタンスを初期化します。
    /// </summary>
    public LdapModule()
        : this(null)
    {
    }

    /// <summary>
    /// [LdapModule] 任意の診断ロガーを指定してモジュールインスタンスを初期化します。
    /// </summary>
    /// <param name="logger">起動・停止ログ出力用ロガー（任意）。</param>
    public LdapModule(ILogger<LdapModule>? logger)
    {
        _logger = logger;
        Manifest = new JinraiModuleManifest(
            Id: ModuleId,
            Name: "LDAP / Active Directory 認証",
            Version: ResolveAssemblyVersion(),
            Category: "Auth",
            Description: "Active Directory / OpenLDAP 等の LDAP v3 ディレクトリと連携して FTP / FTPS ユーザー認証およびグループマッピングを行います。",
            DefaultEnabled: false);
    }

    /// <summary>
    /// [Manifest] 本モジュールの識別情報およびバージョンを含むマニフェストを取得します。
    /// </summary>
    public JinraiModuleManifest Manifest { get; }

    /// <summary>
    /// [ConfigureServices] <c>Modules:jinrai.auth.ldap:Settings</c> をバインド・検証し、<see cref="ILdapClient"/> および <see cref="IFtpAuthProvider"/> を DI 登録します。
    /// </summary>
    /// <param name="services">ホストのサービスコレクション。</param>
    /// <param name="moduleConfig">モジュール固有の設定セクション。</param>
    public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var options = new LdapOptions();
        moduleConfig.Bind(options);
        options.Validate();
        _configuredOptions = options;

        services.AddSingleton(options);
        services.AddSingleton<ILdapClient>(sp => new LdapClient(sp.GetRequiredService<LdapOptions>()));
        services.AddSingleton<IFtpAuthProvider>(sp => new LdapFtpAuthProvider(
            sp.GetRequiredService<LdapOptions>(),
            sp.GetRequiredService<ILdapClient>(),
            sp.GetService<ILogger<LdapFtpAuthProvider>>()));
    }

    /// <summary>
    /// [MapEndpoints] 認証済み管理者向けの LDAP 疎通確認エンドポイント（<c>GET /api/v1/modules/ldap/health</c>）を登録します。
    /// </summary>
    /// <param name="endpoints">ASP.NET Core のエンドポイントルートビルダー。</param>
    /// <remarks>
    /// 注意点：未認証アクセス（401）および権限不足ロール（403）を拒否し、<c>BindPassword</c> 等の機密値は一切返却しません。
    /// </remarks>
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(HealthEndpointPath, async (
            HttpContext http,
            ILdapClient client,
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

            LdapHealthResult result = await client.CheckHealthAsync(ct).ConfigureAwait(false);
            return Results.Ok(new LdapHealthResponse(
                result.Reachable,
                result.SecurityMode,
                result.Endpoint,
                result.BindSucceeded,
                result.BaseDnChecked,
                result.LatencyMs,
                result.Message));
        });
    }

    /// <summary>
    /// [ValidateSettings] 管理 API からの設定更新時に LDAP 接続・検索・権限設定を事前検証します。
    /// </summary>
    /// <param name="moduleConfig">保存予定の設定セクション。</param>
    /// <param name="enabled">更新後にモジュールを有効化するかどうか。</param>
    /// <returns>検証エラー一覧（妥当な場合は空配列）。</returns>
    public IReadOnlyList<string> ValidateSettings(IConfiguration moduleConfig, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(moduleConfig);

        var errors = new List<string>();
        string? host = moduleConfig["Host"];
        if (enabled && string.IsNullOrWhiteSpace(host))
        {
            errors.Add("LDAP を有効化するには Host の指定が必須です。");
        }

        string? rawPort = moduleConfig["Port"];
        if (!string.IsNullOrWhiteSpace(rawPort)
            && (!int.TryParse(rawPort.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
                || port < LdapOptions.MinPort
                || port > LdapOptions.MaxPort))
        {
            errors.Add($"Port は {LdapOptions.MinPort}〜{LdapOptions.MaxPort} の整数で指定してください。");
        }

        string? rawSecMode = moduleConfig["SecurityMode"];
        if (!string.IsNullOrWhiteSpace(rawSecMode) && !LdapOptions.TryParseSecurityMode(rawSecMode, out _))
        {
            errors.Add("SecurityMode は Ldaps / StartTls / Plain のいずれかを指定してください。");
        }

        string? rawTimeout = moduleConfig["TimeoutSeconds"];
        if (!string.IsNullOrWhiteSpace(rawTimeout)
            && (!int.TryParse(rawTimeout.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeoutSec)
                || timeoutSec < LdapOptions.MinTimeoutSeconds
                || timeoutSec > LdapOptions.MaxTimeoutSeconds))
        {
            errors.Add($"TimeoutSeconds は {LdapOptions.MinTimeoutSeconds}〜{LdapOptions.MaxTimeoutSeconds} の整数で指定してください。");
        }

        string? rawScope = moduleConfig["UserSearchScope"];
        if (!string.IsNullOrWhiteSpace(rawScope) && !LdapOptions.TryParseSearchScope(rawScope, out _))
        {
            errors.Add("UserSearchScope は Subtree / OneLevel / Base のいずれかを指定してください。");
        }

        string? userDnTemplate = moduleConfig["UserDnTemplate"];
        string? baseDn = moduleConfig["BaseDn"];
        if (string.IsNullOrWhiteSpace(userDnTemplate))
        {
            if (enabled && string.IsNullOrWhiteSpace(baseDn))
            {
                errors.Add("Search+Bind モードで有効化するには BaseDn の指定が必須です。");
            }

            string? rawFilter = moduleConfig["UserSearchFilter"];
            string filter = string.IsNullOrWhiteSpace(rawFilter) ? LdapOptions.DefaultUserFilter : rawFilter;
            if (!filter.Contains("{username}", StringComparison.Ordinal))
            {
                errors.Add("UserSearchFilter には {username} プレースホルダを含めてください。");
            }
            else
            {
                try
                {
                    _ = LdapFilterParser.Parse(filter.Replace("{username}", "validation_probe", StringComparison.Ordinal));
                }
                catch (FormatException ex)
                {
                    errors.Add($"UserSearchFilter の構文が不正です: {ex.Message}");
                }
            }
        }
        else if (!userDnTemplate.Contains("{username}", StringComparison.Ordinal))
        {
            errors.Add("UserDnTemplate には {username} プレースホルダを含めてください。");
        }

        string? rawGroupFilter = moduleConfig["GroupSearchFilter"];
        if (!string.IsNullOrWhiteSpace(rawGroupFilter))
        {
            try
            {
                string probe = rawGroupFilter
                    .Replace("{userDn}", "uid=probe,dc=example,dc=com", StringComparison.Ordinal)
                    .Replace("{username}", "probe", StringComparison.Ordinal);
                _ = LdapFilterParser.Parse(probe);
            }
            catch (FormatException ex)
            {
                errors.Add($"GroupSearchFilter の構文が不正です: {ex.Message}");
            }
        }

        string? rawUserLevel = moduleConfig["DefaultUserLevel"];
        if (!LdapOptions.IsValidUserLevel(rawUserLevel))
        {
            errors.Add("DefaultUserLevel は Root / Super / Normal / Guest のいずれかを指定してください。");
        }

        string? rawHome = moduleConfig["DefaultHomeVirtualPath"];
        if (!string.IsNullOrWhiteSpace(rawHome) && !rawHome.Trim().StartsWith('/'))
        {
            errors.Add("DefaultHomeVirtualPath は '/' から始まる仮想パスを指定してください。");
        }

        string? rawPriority = moduleConfig["Priority"];
        if (!string.IsNullOrWhiteSpace(rawPriority)
            && !int.TryParse(rawPriority.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            errors.Add("Priority には整数を指定してください。");
        }

        return errors;
    }

    /// <summary>
    /// [StartAsync] 起動時に接続設定サマリをログ出力します。LDAP サーバー未起動でも Host 起動をブロックしません。
    /// </summary>
    /// <param name="cancellationToken">起動キャンセルトークン。</param>
    /// <returns>完了を表すタスク。</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_configuredOptions is null)
        {
            _logger?.LogInformation("LdapModule started.");
            return Task.CompletedTask;
        }

        LdapSecurityMode mode = _configuredOptions.GetSecurityMode();
        string authMode = _configuredOptions.IsDirectBindMode ? "DirectBind" : "Search+Bind";
        _logger?.LogInformation(
            "LdapModule started (Endpoint={Host}:{Port}, SecurityMode={SecurityMode}, AuthMode={AuthMode}, Priority={Priority}, AllowUntrustedCert={AllowUntrusted}).",
            _configuredOptions.Host.Trim(),
            _configuredOptions.Port,
            mode,
            authMode,
            _configuredOptions.Priority,
            _configuredOptions.AllowUntrustedCertificate);

        if (mode == LdapSecurityMode.Plain)
        {
            _logger?.LogWarning(
                "SECURITY WARNING: LDAP module is configured with SecurityMode=Plain ({Host}:{Port}). Credentials will be transmitted without TLS encryption. Use Ldaps or StartTls in production.",
                _configuredOptions.Host.Trim(),
                _configuredOptions.Port);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// [ResolveAssemblyVersion] アセンブリ情報からモジュールバージョン文字列を動的に取得します。
    /// </summary>
    private static string ResolveAssemblyVersion()
    {
        Assembly asm = typeof(LdapModule).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
        }

        return asm.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}

