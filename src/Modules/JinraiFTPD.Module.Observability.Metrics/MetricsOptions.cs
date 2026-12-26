// ============================================================================
// ファイル名 : MetricsOptions.cs
// 機能概要   : 監視メトリクス連携モジュール（Prometheus / Zabbix Trapper）の設定モデルと厳格バリデーション
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Text.RegularExpressions;
using JinraiFTPD.Contracts.Security;
using Microsoft.Extensions.Configuration;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [MetricsOptions] <c>Modules:jinrai.observability.metrics:Settings</c> のバインド先オプションです。
/// </summary>
public sealed partial class MetricsOptions
{
    public const string DefaultPrometheusPath = "/metrics";
    public const string DefaultAllowedCidrs = "127.0.0.1, ::1";
    public const int DefaultZabbixPort = 10051;
    public const string DefaultZabbixKeyPrefix = "jinraiftpd.";
    public const int DefaultZabbixPushIntervalSeconds = 60;
    public const int DefaultZabbixTimeoutSeconds = 5;

    public const int MinPort = 1;
    public const int MaxPort = 65_535;
    public const int MinPushIntervalSeconds = 10;
    public const int MaxPushIntervalSeconds = 3600;
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 60;
    public const int MinBearerTokenLength = 8;

    private static readonly string[] ReservedPrefixes =
    [
        "/api/",
        "/docs/",
        "/.well-known/",
        "/css/",
        "/js/",
        "/ws/",
        "/jinraiftpd.ipc.v1",
    ];

    private static readonly string[] ReservedExactPaths =
    [
        "/",
        "/api",
        "/docs",
        "/.well-known",
        "/css",
        "/js",
        "/ws",
        "/index.html",
        "/favicon.ico",
    ];

    // Prometheus Pull 設定
    public bool PrometheusEnabled { get; set; }
    public string PrometheusPath { get; set; } = DefaultPrometheusPath;
    public bool PrometheusRequireAuth { get; set; } = true;
    public string PrometheusBearerToken { get; set; } = string.Empty;
    public string PrometheusAllowedCidrs { get; set; } = DefaultAllowedCidrs;

    // Zabbix Trapper Push 設定
    public bool ZabbixEnabled { get; set; }
    public string ZabbixServerHost { get; set; } = string.Empty;
    public int ZabbixServerPort { get; set; } = DefaultZabbixPort;
    public string ZabbixHostName { get; set; } = string.Empty;
    public string ZabbixKeyPrefix { get; set; } = DefaultZabbixKeyPrefix;
    public int ZabbixPushIntervalSeconds { get; set; } = DefaultZabbixPushIntervalSeconds;
    public int ZabbixTimeoutSeconds { get; set; } = DefaultZabbixTimeoutSeconds;
    public bool AllowPlaintextZabbix { get; set; }

    /// <summary>
    /// [GetNormalizedPrometheusPath] ルート登録に安全な正規化済み公開パスを返します。不正な場合は既定 <c>/metrics</c> を返します。
    /// </summary>
    public string GetNormalizedPrometheusPath()
        => IsValidPrometheusPath(PrometheusPath, out _) ? PrometheusPath.Trim() : DefaultPrometheusPath;

    /// <summary>
    /// [GetEffectivePushInterval] 安全範囲へ丸めた Zabbix 送信間隔を返します。
    /// </summary>
    public TimeSpan GetEffectivePushInterval()
        => TimeSpan.FromSeconds(Math.Clamp(
            ZabbixPushIntervalSeconds <= 0 ? DefaultZabbixPushIntervalSeconds : ZabbixPushIntervalSeconds,
            MinPushIntervalSeconds,
            MaxPushIntervalSeconds));

    /// <summary>
    /// [GetEffectiveZabbixTimeout] 安全範囲へ丸めた Zabbix 送信タイムアウトを返します。
    /// </summary>
    public TimeSpan GetEffectiveZabbixTimeout()
        => TimeSpan.FromSeconds(Math.Clamp(
            ZabbixTimeoutSeconds <= 0 ? DefaultZabbixTimeoutSeconds : ZabbixTimeoutSeconds,
            MinTimeoutSeconds,
            MaxTimeoutSeconds));

    /// <summary>
    /// [GetEffectiveKeyPrefix] 有効な Zabbix アイテムキープレフィックスを返します。
    /// </summary>
    public string GetEffectiveKeyPrefix()
    {
        string raw = (ZabbixKeyPrefix ?? string.Empty).Trim();
        return raw.Length > 0 && ZabbixKeyPrefixRegex().IsMatch(raw) ? raw : DefaultZabbixKeyPrefix;
    }

    /// <summary>
    /// [GetEffectiveHostName] Zabbix 送信用ホスト名（未指定時はホスト既定名）を返します。
    /// </summary>
    /// <param name="fallbackHostName">未指定時のフォールバック名。</param>
    public string GetEffectiveHostName(string? fallbackHostName = null)
    {
        string raw = (ZabbixHostName ?? string.Empty).Trim();
        if (raw.Length > 0)
        {
            return raw;
        }

        string fallback = (fallbackHostName ?? string.Empty).Trim();
        return fallback.Length > 0 ? fallback : Environment.MachineName;
    }

    /// <summary>
    /// [ValidateConfiguration] <see cref="IConfiguration"/> から設定をバインドし、検証エラー一覧を返します。
    /// </summary>
    /// <param name="moduleConfig">対象モジュール設定セクション。</param>
    /// <param name="enabled">モジュールを有効化するか。</param>
    /// <returns>検証エラー一覧（問題なしの場合は空）。</returns>
    public static IReadOnlyList<string> ValidateConfiguration(IConfiguration moduleConfig, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(moduleConfig);
        var options = new MetricsOptions();
        moduleConfig.Bind(options);
        return options.CollectValidationErrors(requireAtLeastOneSink: enabled);
    }

    /// <summary>
    /// [CollectValidationErrors] オプションの各項目および安全ガードを検証し、日本語エラーメッセージ一覧を返します。
    /// </summary>
    /// <param name="requireAtLeastOneSink">有効化時に Prometheus または Zabbix のいずれかが有効であることを要求するか。</param>
    /// <returns>検証エラー一覧。</returns>
    public IReadOnlyList<string> CollectValidationErrors(bool requireAtLeastOneSink = false)
    {
        var errors = new List<string>();

        if (requireAtLeastOneSink && !PrometheusEnabled && !ZabbixEnabled)
        {
            errors.Add("監視メトリクス連携を有効にする場合は、Prometheus または Zabbix Trapper のいずれか 1 つ以上を有効にしてください。");
        }

        // Prometheus 項目検証
        if (!IsValidPrometheusPath(PrometheusPath, out string? pathError) && pathError is not null)
        {
            errors.Add(pathError);
        }

        IReadOnlyList<MetricsCidrRule> cidrRules = MetricsCidrMatcher.ParseAllowedCidrs(
            PrometheusAllowedCidrs,
            out IReadOnlyList<string> invalidCidrs);
        if (invalidCidrs.Count > 0)
        {
            errors.Add($"Prometheus 許可 IP / CIDR に不正な値が含まれています: {string.Join(", ", invalidCidrs)}。");
        }

        if (requireAtLeastOneSink && PrometheusEnabled)
        {
            if (PrometheusRequireAuth)
            {
                string rawToken = (PrometheusBearerToken ?? string.Empty).Trim();
                bool isMaskedPlaceholder = string.Equals(rawToken, SecretMaskingHelper.MaskedSecretPlaceholder, StringComparison.Ordinal);
                if (rawToken.Length == 0)
                {
                    errors.Add("Prometheus Bearer 認証が必須のため、Bearer トークンを設定してください。");
                }
                else if (!isMaskedPlaceholder && rawToken.Length < MinBearerTokenLength)
                {
                    errors.Add($"Prometheus Bearer トークンは {MinBearerTokenLength} 文字以上で指定してください。");
                }
                else if (!isMaskedPlaceholder && rawToken.Any(char.IsControl))
                {
                    errors.Add("Prometheus Bearer トークンに制御文字は使用できません。");
                }
            }
            else if (cidrRules.Count == 0 || MetricsCidrMatcher.HasWildcardRule(cidrRules))
            {
                errors.Add("Bearer 認証を無効にする場合は、Prometheus 許可 IP / CIDR で接続元を限定してください。無制限の公開は許可されません。");
            }
        }

        // Zabbix Trapper 項目検証
        if (ZabbixServerPort is < MinPort or > MaxPort)
        {
            errors.Add($"Zabbix 接続先ポートは {MinPort}〜{MaxPort} の範囲で指定してください。");
        }

        if (ZabbixPushIntervalSeconds is < MinPushIntervalSeconds or > MaxPushIntervalSeconds)
        {
            errors.Add($"Zabbix 送信間隔は {MinPushIntervalSeconds}〜{MaxPushIntervalSeconds} 秒の範囲で指定してください。");
        }

        if (ZabbixTimeoutSeconds is < MinTimeoutSeconds or > MaxTimeoutSeconds)
        {
            errors.Add($"Zabbix タイムアウトは {MinTimeoutSeconds}〜{MaxTimeoutSeconds} 秒の範囲で指定してください。");
        }

        string keyPrefix = (ZabbixKeyPrefix ?? string.Empty).Trim();
        if (keyPrefix.Length == 0 || !ZabbixKeyPrefixRegex().IsMatch(keyPrefix))
        {
            errors.Add("Zabbix キープレフィックスは 1〜64 文字の英数字・アンダースコア・ハイフン・ドットで指定してください。");
        }

        if ((requireAtLeastOneSink && ZabbixEnabled) || !string.IsNullOrWhiteSpace(ZabbixServerHost))
        {
            string host = (ZabbixServerHost ?? string.Empty).Trim();
            if (requireAtLeastOneSink && ZabbixEnabled && host.Length == 0)
            {
                errors.Add("Zabbix Trapper を有効にする場合は、接続先ホストを入力してください。");
            }
            else if (host.Length > 255 || host.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                errors.Add("Zabbix 接続先ホストの形式が不正です。");
            }
        }

        if (requireAtLeastOneSink && ZabbixEnabled && !AllowPlaintextZabbix)
        {
            errors.Add("Zabbix Trapper は平文 TCP 送信のため、使用する場合は「平文 TCP 送信を許可する」を有効にしてください。暗号化経路が必要な場合は HTTPS /metrics と Zabbix HTTP エージェントの利用を推奨します。");
        }

        return errors;
    }

    /// <summary>
    /// [IsValidPrometheusPath] Prometheus 公開パスが安全かつ既存予約パスと衝突しないか検証します。
    /// </summary>
    /// <param name="rawPath">検証対象パス。</param>
    /// <param name="errorMessage">不正時の日本語エラーメッセージ。</param>
    /// <returns>安全なパスの場合は <see langword="true"/>。</returns>
    public static bool IsValidPrometheusPath(string? rawPath, out string? errorMessage)
    {
        errorMessage = null;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            errorMessage = "Prometheus 公開パスを入力してください。";
            return false;
        }

        string path = rawPath.Trim();
        if (!path.StartsWith('/') || path.Length < 2)
        {
            errorMessage = "Prometheus 公開パスは先頭に / を付け、/ 単体以外を指定してください。";
            return false;
        }

        if (path.Any(char.IsControl)
            || path.Contains("..", StringComparison.Ordinal)
            || path.Contains("//", StringComparison.Ordinal)
            || !PrometheusPathRegex().IsMatch(path))
        {
            errorMessage = "Prometheus 公開パスは英数字・/・-・_・. のみで指定してください。";
            return false;
        }

        string lower = path.ToLowerInvariant();
        foreach (string exact in ReservedExactPaths)
        {
            if (string.Equals(lower, exact, StringComparison.Ordinal))
            {
                errorMessage = $"Prometheus 公開パス '{path}' は既存システムパスと競合するため使用できません。";
                return false;
            }
        }

        foreach (string prefix in ReservedPrefixes)
        {
            if (lower.StartsWith(prefix, StringComparison.Ordinal))
            {
                errorMessage = $"Prometheus 公開パス '{path}' は予約パス '{prefix}' と競合するため使用できません。";
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex(@"^/[A-Za-z0-9/._-]{1,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex PrometheusPathRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ZabbixKeyPrefixRegex();
}
