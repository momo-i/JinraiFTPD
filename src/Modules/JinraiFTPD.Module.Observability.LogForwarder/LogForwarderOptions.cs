// ============================================================================
// ファイル名 : LogForwarderOptions.cs
// 機能概要   : SIEM & ログ転送モジュール（Syslog / SIEM HTTP / Windows イベントログ）の設定モデルと検証ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [SyslogProtocol] Syslog 転送で使用するトランスポートプロトコルを表します。
/// </summary>
public enum SyslogProtocol
{
    /// <summary>TLS over TCP（推奨・既定）。</summary>
    Tls = 0,

    /// <summary>平文 TCP（<c>AllowPlaintextSyslog = true</c> が必要）。</summary>
    Tcp = 1,

    /// <summary>平文 UDP（<c>AllowPlaintextSyslog = true</c> が必要）。</summary>
    Udp = 2,
}

/// <summary>
/// [SyslogFormat] Syslog 出力フォーマットを表します。
/// </summary>
public enum SyslogFormat
{
    /// <summary>RFC 5424 構造化データ形式（既定）。</summary>
    Rfc5424 = 0,

    /// <summary>RFC 5424 ヘッダー + CEF (Common Event Format) 本文。</summary>
    Cef = 1,

    /// <summary>RFC 5424 ヘッダー + 単一行 JSON 本文。</summary>
    Json = 2,
}

/// <summary>
/// [SiemAuthMode] SIEM HTTP エンドポイントへの認証方式を表します。
/// </summary>
public enum SiemAuthMode
{
    /// <summary>認証ヘッダーを付与しません。</summary>
    None = 0,

    /// <summary><c>Authorization: Bearer &lt;token&gt;</c> を付与します。</summary>
    Bearer = 1,

    /// <summary><c>Authorization: Splunk &lt;token&gt;</c> を付与します。</summary>
    SplunkHec = 2,

    /// <summary>指定したカスタムヘッダー名でトークンを付与します。</summary>
    CustomHeader = 3,
}

/// <summary>
/// [SiemPayloadFormat] SIEM HTTP バッチ送信時のペイロード形式を表します。
/// </summary>
public enum SiemPayloadFormat
{
    /// <summary>JSON 配列（<c>[{...},{...}]</c>）。</summary>
    JsonArray = 0,

    /// <summary>改行区切り JSON（NDJSON）。</summary>
    Ndjson = 1,

    /// <summary>Splunk HEC JSON イベント形式（改行区切りオブジェクト）。</summary>
    SplunkHecJson = 2,
}

/// <summary>
/// [LogForwarderOptions] <c>Modules:jinrai.observability.logforwarder:Settings</c> のバインド先オプションです。
/// </summary>
public sealed partial class LogForwarderOptions
{
    /// <summary>既定 HttpClient 登録名。</summary>
    public const string DefaultHttpClientName = "JinraiFTPD.Module.Observability.LogForwarder";

    /// <summary>既定の転送対象イベントカテゴリ一覧。</summary>
    public static readonly string[] DefaultEvents =
    [
        "LoginSuccess",
        "LoginFailed",
        "FileTransfer",
        "FileChange",
        "Security",
        "Audit",
    ];

    public const int MinPort = 1;
    public const int MaxPort = 65_535;
    public const int MinFacility = 0;
    public const int MaxFacility = 23;
    public const int MinTimeoutSeconds = 1;
    public const int MaxTimeoutSeconds = 60;
    public const int MinBatchSize = 1;
    public const int MaxBatchSize = 500;
    public const int MinFlushIntervalSeconds = 1;
    public const int MaxFlushIntervalSeconds = 60;
    public const int MinQueueCapacity = 64;
    public const int MaxQueueCapacity = 65_536;
    public const int DefaultTlsPort = 6514;
    public const int DefaultPlainPort = 514;

    // 共通設定
    public string ServerName { get; set; } = string.Empty;
    public string MinimumSeverity { get; set; } = "Info";
    public List<string> Events { get; set; } = [.. DefaultEvents];
    public int QueueCapacity { get; set; } = 4096;

    // Syslog 設定
    public bool SyslogEnabled { get; set; }
    public string SyslogProtocol { get; set; } = "Tls";
    public string SyslogHost { get; set; } = string.Empty;
    public int SyslogPort { get; set; } = DefaultTlsPort;
    public string SyslogFormat { get; set; } = "Rfc5424";
    public int SyslogFacility { get; set; } = 16;
    public string SyslogAppName { get; set; } = "jinraiftpd";
    public bool AllowPlaintextSyslog { get; set; }
    public bool SyslogAllowUntrustedCertificate { get; set; }
    public int SyslogTimeoutSeconds { get; set; } = 5;
    public bool SyslogUseOctetCounting { get; set; } = true;

    // SIEM HTTP 設定
    public bool SiemHttpEnabled { get; set; }
    public string SiemEndpointUrl { get; set; } = string.Empty;
    public bool AllowPlaintextHttp { get; set; }
    public string SiemAuthMode { get; set; } = "None";
    public string SiemAuthHeaderName { get; set; } = "X-API-Key";
    public string SiemAuthToken { get; set; } = string.Empty;
    public string SiemPayloadFormat { get; set; } = "JsonArray";
    public int SiemMaxBatchSize { get; set; } = 50;
    public int SiemFlushIntervalSeconds { get; set; } = 5;
    public int SiemTimeoutSeconds { get; set; } = 10;

    // Windows イベントログ設定
    public bool WindowsEventLogEnabled { get; set; }
    public string WindowsEventSourceName { get; set; } = "JinraiFTPD";

    /// <summary>
    /// [GetEffectiveEventSet] 有効なイベントフィルタ集合（大文字・小文字非区別）を返します。
    /// </summary>
    public HashSet<string> GetEffectiveEventSet()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Events is { Count: > 0 })
        {
            foreach (string raw in Events)
            {
                string trimmed = (raw ?? string.Empty).Trim();
                if (trimmed.Length > 0)
                {
                    set.Add(trimmed);
                }
            }
        }

        return set;
    }

    /// <summary>
    /// [GetEffectiveMinimumSeverity] 有効な最小重要度を返します。
    /// </summary>
    public LogForwarderSeverity GetEffectiveMinimumSeverity()
        => LogForwarderEvent.ParseSeverity(MinimumSeverity);

    /// <summary>
    /// [GetEffectiveServerName] イベント送信元ホスト名（未指定時はマシン名）を返します。
    /// </summary>
    public string GetEffectiveServerName()
    {
        string raw = string.IsNullOrWhiteSpace(ServerName) ? Environment.MachineName : ServerName.Trim();
        return LogEventFormatter.SanitizeSingleLine(raw);
    }

    /// <summary>
    /// [GetSyslogProtocol] 解析済み Syslog プロトコルを返します。
    /// </summary>
    public SyslogProtocol GetSyslogProtocol()
        => TryParseSyslogProtocol(SyslogProtocol, out SyslogProtocol p) ? p : LogForwarder.SyslogProtocol.Tls;

    /// <summary>
    /// [GetSyslogFormat] 解析済み Syslog フォーマットを返します。
    /// </summary>
    public SyslogFormat GetSyslogFormat()
        => TryParseSyslogFormat(SyslogFormat, out SyslogFormat f) ? f : LogForwarder.SyslogFormat.Rfc5424;

    /// <summary>
    /// [GetSiemAuthMode] 解析済み SIEM HTTP 認証方式を返します。
    /// </summary>
    public SiemAuthMode GetSiemAuthMode()
        => TryParseSiemAuthMode(SiemAuthMode, out SiemAuthMode m) ? m : LogForwarder.SiemAuthMode.None;

    /// <summary>
    /// [GetSiemPayloadFormat] 解析済み SIEM HTTP ペイロード形式を返します。
    /// </summary>
    public SiemPayloadFormat GetSiemPayloadFormat()
        => TryParseSiemPayloadFormat(SiemPayloadFormat, out SiemPayloadFormat f) ? f : LogForwarder.SiemPayloadFormat.JsonArray;

    /// <summary>
    /// [GetEffectiveSyslogTimeout] 安全範囲へ丸めた Syslog タイムアウトを返します。
    /// </summary>
    public TimeSpan GetEffectiveSyslogTimeout()
        => TimeSpan.FromSeconds(Math.Clamp(SyslogTimeoutSeconds <= 0 ? 5 : SyslogTimeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds));

    /// <summary>
    /// [GetEffectiveSiemTimeout] 安全範囲へ丸めた SIEM HTTP タイムアウトを返します。
    /// </summary>
    public TimeSpan GetEffectiveSiemTimeout()
        => TimeSpan.FromSeconds(Math.Clamp(SiemTimeoutSeconds <= 0 ? 10 : SiemTimeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds));

    /// <summary>
    /// [GetEffectiveBatchSize] 安全範囲へ丸めた SIEM HTTP 最大バッチ件数を返します。
    /// </summary>
    public int GetEffectiveBatchSize()
        => Math.Clamp(SiemMaxBatchSize <= 0 ? 50 : SiemMaxBatchSize, MinBatchSize, MaxBatchSize);

    /// <summary>
    /// [GetEffectiveFlushInterval] 安全範囲へ丸めた SIEM HTTP フラッシュ間隔を返します。
    /// </summary>
    public TimeSpan GetEffectiveFlushInterval()
        => TimeSpan.FromSeconds(Math.Clamp(SiemFlushIntervalSeconds <= 0 ? 5 : SiemFlushIntervalSeconds, MinFlushIntervalSeconds, MaxFlushIntervalSeconds));

    /// <summary>
    /// [GetEffectiveQueueCapacity] 安全範囲へ丸めた有界チャネル容量を返します。
    /// </summary>
    public int GetEffectiveQueueCapacity()
        => Math.Clamp(QueueCapacity <= 0 ? 4096 : QueueCapacity, MinQueueCapacity, MaxQueueCapacity);

    /// <summary>
    /// [Validate] 設定全体を検証し、不正がある場合は <see cref="InvalidOperationException"/> を送出します。
    /// </summary>
    /// <param name="requireAtLeastOneSink">有効化時に 1 つ以上の転送先が有効であることを必須とするか。</param>
    public void Validate(bool requireAtLeastOneSink = false)
    {
        IReadOnlyList<string> errors = CollectValidationErrors(requireAtLeastOneSink);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" / ", errors));
        }
    }

    /// <summary>
    /// [TryValidate] 例外を送出せずに設定全体を検証します。
    /// </summary>
    public bool TryValidate(out string? errorMessage, bool requireAtLeastOneSink = false)
    {
        IReadOnlyList<string> errors = CollectValidationErrors(requireAtLeastOneSink);
        if (errors.Count > 0)
        {
            errorMessage = string.Join(" / ", errors);
            return false;
        }

        errorMessage = null;
        return true;
    }

    /// <summary>
    /// [CollectValidationErrors] 現在のオプション値の全検証エラー一覧を収集します。
    /// </summary>
    public IReadOnlyList<string> CollectValidationErrors(bool requireAtLeastOneSink = false)
    {
        var errors = new List<string>();

        if (!TryParseSeverityStrict(MinimumSeverity, out _))
        {
            errors.Add("MinimumSeverity は Info / Notice / Warning / Error のいずれかを指定してください。");
        }

        if (QueueCapacity < MinQueueCapacity || QueueCapacity > MaxQueueCapacity)
        {
            errors.Add($"QueueCapacity は {MinQueueCapacity}〜{MaxQueueCapacity} の整数で指定してください。");
        }

        if (requireAtLeastOneSink && !SyslogEnabled && !SiemHttpEnabled && !WindowsEventLogEnabled)
        {
            errors.Add("モジュールを有効化する場合は、Syslog / SIEM HTTP / Windows イベントログのいずれか 1 つ以上を有効にしてください。");
        }

        // Syslog 検証
        if (!TryParseSyslogProtocol(SyslogProtocol, out SyslogProtocol proto))
        {
            errors.Add("SyslogProtocol は Tls / Tcp / Udp のいずれかを指定してください。");
        }

        if (!TryParseSyslogFormat(SyslogFormat, out _))
        {
            errors.Add("SyslogFormat は Rfc5424 / Cef / Json のいずれかを指定してください。");
        }

        if (SyslogPort < MinPort || SyslogPort > MaxPort)
        {
            errors.Add($"SyslogPort は {MinPort}〜{MaxPort} の整数で指定してください。");
        }

        if (SyslogFacility < MinFacility || SyslogFacility > MaxFacility)
        {
            errors.Add($"SyslogFacility は {MinFacility}〜{MaxFacility} の整数で指定してください。");
        }

        if (SyslogTimeoutSeconds < MinTimeoutSeconds || SyslogTimeoutSeconds > MaxTimeoutSeconds)
        {
            errors.Add($"SyslogTimeoutSeconds は {MinTimeoutSeconds}〜{MaxTimeoutSeconds} の整数で指定してください。");
        }

        if (!IsValidSyslogAppName(SyslogAppName))
        {
            errors.Add("SyslogAppName は 1〜48 文字の空白を含まない印字可能 ASCII 文字で指定してください。");
        }

        if (SyslogEnabled)
        {
            if (string.IsNullOrWhiteSpace(SyslogHost))
            {
                errors.Add("Syslog 転送を有効にする場合は SyslogHost の指定が必須です。");
            }
            else if (ContainsUnsafeControlOrWhitespace(SyslogHost.Trim()))
            {
                errors.Add("SyslogHost に不正な文字または空白が含まれています。");
            }

            if (proto is LogForwarder.SyslogProtocol.Tcp or LogForwarder.SyslogProtocol.Udp && !AllowPlaintextSyslog)
            {
                errors.Add("平文 Syslog (TCP / UDP) を使用するには AllowPlaintextSyslog を有効にしてください。");
            }
        }

        // SIEM HTTP 検証
        if (!TryParseSiemAuthMode(SiemAuthMode, out SiemAuthMode authMode))
        {
            errors.Add("SiemAuthMode は None / Bearer / SplunkHec / CustomHeader のいずれかを指定してください。");
        }

        if (!TryParseSiemPayloadFormat(SiemPayloadFormat, out _))
        {
            errors.Add("SiemPayloadFormat は JsonArray / Ndjson / SplunkHecJson のいずれかを指定してください。");
        }

        if (SiemMaxBatchSize < MinBatchSize || SiemMaxBatchSize > MaxBatchSize)
        {
            errors.Add($"SiemMaxBatchSize は {MinBatchSize}〜{MaxBatchSize} の整数で指定してください。");
        }

        if (SiemFlushIntervalSeconds < MinFlushIntervalSeconds || SiemFlushIntervalSeconds > MaxFlushIntervalSeconds)
        {
            errors.Add($"SiemFlushIntervalSeconds は {MinFlushIntervalSeconds}〜{MaxFlushIntervalSeconds} の整数で指定してください。");
        }

        if (SiemTimeoutSeconds < MinTimeoutSeconds || SiemTimeoutSeconds > MaxTimeoutSeconds)
        {
            errors.Add($"SiemTimeoutSeconds は {MinTimeoutSeconds}〜{MaxTimeoutSeconds} の整数で指定してください。");
        }

        if (SiemHttpEnabled || !string.IsNullOrWhiteSpace(SiemEndpointUrl))
        {
            if (!TryValidateSiemEndpointUri(SiemEndpointUrl, AllowPlaintextHttp, out _, out string? uriError))
            {
                errors.Add($"SiemEndpointUrl の指定が不正です: {uriError}");
            }
        }

        if (SiemHttpEnabled && authMode == LogForwarder.SiemAuthMode.CustomHeader)
        {
            if (!IsValidHttpHeaderName(SiemAuthHeaderName))
            {
                errors.Add("SiemAuthHeaderName は有効な HTTP ヘッダー名(英数字・ハイフン等、改行・コロン不可)で指定してください。");
            }
        }

        // Windows イベントログ検証
        if (!IsValidWindowsEventSourceName(WindowsEventSourceName))
        {
            errors.Add("WindowsEventSourceName は 1〜64 文字の英数字・ハイフン・アンダースコアのみで指定してください。");
        }

        return errors;
    }

    /// <summary>
    /// [ValidateConfiguration] <see cref="IConfiguration"/> セクションを型安全に事前検証します。
    /// </summary>
    public static IReadOnlyList<string> ValidateConfiguration(IConfiguration moduleConfig, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(moduleConfig);
        var errors = new List<string>();

        ValidateIntSetting(moduleConfig, "QueueCapacity", MinQueueCapacity, MaxQueueCapacity, errors);
        ValidateIntSetting(moduleConfig, "SyslogPort", MinPort, MaxPort, errors);
        ValidateIntSetting(moduleConfig, "SyslogFacility", MinFacility, MaxFacility, errors);
        ValidateIntSetting(moduleConfig, "SyslogTimeoutSeconds", MinTimeoutSeconds, MaxTimeoutSeconds, errors);
        ValidateIntSetting(moduleConfig, "SiemMaxBatchSize", MinBatchSize, MaxBatchSize, errors);
        ValidateIntSetting(moduleConfig, "SiemFlushIntervalSeconds", MinFlushIntervalSeconds, MaxFlushIntervalSeconds, errors);
        ValidateIntSetting(moduleConfig, "SiemTimeoutSeconds", MinTimeoutSeconds, MaxTimeoutSeconds, errors);

        ValidateBoolSetting(moduleConfig, "SyslogEnabled", errors);
        ValidateBoolSetting(moduleConfig, "AllowPlaintextSyslog", errors);
        ValidateBoolSetting(moduleConfig, "SyslogAllowUntrustedCertificate", errors);
        ValidateBoolSetting(moduleConfig, "SyslogUseOctetCounting", errors);
        ValidateBoolSetting(moduleConfig, "SiemHttpEnabled", errors);
        ValidateBoolSetting(moduleConfig, "AllowPlaintextHttp", errors);
        ValidateBoolSetting(moduleConfig, "WindowsEventLogEnabled", errors);

        if (errors.Count > 0)
        {
            return errors;
        }

        var options = new LogForwarderOptions();
        try
        {
            moduleConfig.Bind(options);
        }
        catch (Exception ex)
        {
            return [$"設定値の型が不正です: {ex.Message}"];
        }

        return options.CollectValidationErrors(requireAtLeastOneSink: enabled);
    }

    /// <summary>
    /// [TryValidateSiemEndpointUri] SIEM HTTP 送信先 URL のスキーム・形式を検証します。
    /// </summary>
    public static bool TryValidateSiemEndpointUri(
        string? rawUrl,
        bool allowPlaintextHttp,
        out Uri? uri,
        out string? errorMessage)
    {
        uri = null;
        errorMessage = null;

        string trimmed = (rawUrl ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            errorMessage = "URL が空です。";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed))
        {
            errorMessage = "絶対 URL 形式で指定してください。";
            return false;
        }

        bool isHttps = string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        bool isHttp = string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        if (!isHttps && !isHttp)
        {
            errorMessage = "https:// または http:// URL を指定してください。";
            return false;
        }

        if (isHttp && !allowPlaintextHttp)
        {
            errorMessage = "平文 HTTP を使用するには AllowPlaintextHttp を有効にしてください。";
            return false;
        }

        uri = parsed;
        return true;
    }

    /// <summary>
    /// [TryParseSyslogProtocol] 文字列を <see cref="SyslogProtocol"/> へ厳格変換します。
    /// </summary>
    public static bool TryParseSyslogProtocol(string? raw, out SyslogProtocol protocol)
    {
        string val = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(val))
        {
            protocol = LogForwarder.SyslogProtocol.Tls;
            return true;
        }

        switch (val.ToLowerInvariant())
        {
            case "tls":
                protocol = LogForwarder.SyslogProtocol.Tls;
                return true;
            case "tcp":
                protocol = LogForwarder.SyslogProtocol.Tcp;
                return true;
            case "udp":
                protocol = LogForwarder.SyslogProtocol.Udp;
                return true;
            default:
                protocol = LogForwarder.SyslogProtocol.Tls;
                return false;
        }
    }

    /// <summary>
    /// [TryParseSyslogFormat] 文字列を <see cref="SyslogFormat"/> へ厳格変換します。
    /// </summary>
    public static bool TryParseSyslogFormat(string? raw, out SyslogFormat format)
    {
        string val = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(val))
        {
            format = LogForwarder.SyslogFormat.Rfc5424;
            return true;
        }

        switch (val.ToLowerInvariant())
        {
            case "rfc5424":
                format = LogForwarder.SyslogFormat.Rfc5424;
                return true;
            case "cef":
                format = LogForwarder.SyslogFormat.Cef;
                return true;
            case "json":
                format = LogForwarder.SyslogFormat.Json;
                return true;
            default:
                format = LogForwarder.SyslogFormat.Rfc5424;
                return false;
        }
    }

    /// <summary>
    /// [TryParseSiemAuthMode] 文字列を <see cref="SiemAuthMode"/> へ厳格変換します。
    /// </summary>
    public static bool TryParseSiemAuthMode(string? raw, out SiemAuthMode mode)
    {
        string val = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(val))
        {
            mode = LogForwarder.SiemAuthMode.None;
            return true;
        }

        switch (val.ToLowerInvariant())
        {
            case "none":
                mode = LogForwarder.SiemAuthMode.None;
                return true;
            case "bearer":
                mode = LogForwarder.SiemAuthMode.Bearer;
                return true;
            case "splunkhec":
            case "splunk":
                mode = LogForwarder.SiemAuthMode.SplunkHec;
                return true;
            case "customheader":
                mode = LogForwarder.SiemAuthMode.CustomHeader;
                return true;
            default:
                mode = LogForwarder.SiemAuthMode.None;
                return false;
        }
    }

    /// <summary>
    /// [TryParseSiemPayloadFormat] 文字列を <see cref="SiemPayloadFormat"/> へ厳格変換します。
    /// </summary>
    public static bool TryParseSiemPayloadFormat(string? raw, out SiemPayloadFormat format)
    {
        string val = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(val))
        {
            format = LogForwarder.SiemPayloadFormat.JsonArray;
            return true;
        }

        switch (val.ToLowerInvariant())
        {
            case "jsonarray":
                format = LogForwarder.SiemPayloadFormat.JsonArray;
                return true;
            case "ndjson":
                format = LogForwarder.SiemPayloadFormat.Ndjson;
                return true;
            case "splunkhecjson":
                format = LogForwarder.SiemPayloadFormat.SplunkHecJson;
                return true;
            default:
                format = LogForwarder.SiemPayloadFormat.JsonArray;
                return false;
        }
    }

    /// <summary>
    /// [TryParseSeverityStrict] 重要度文字列を厳格検証します。
    /// </summary>
    public static bool TryParseSeverityStrict(string? raw, out LogForwarderSeverity severity)
    {
        string val = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(val))
        {
            severity = LogForwarderSeverity.Info;
            return true;
        }

        switch (val.ToLowerInvariant())
        {
            case "info":
            case "information":
                severity = LogForwarderSeverity.Info;
                return true;
            case "notice":
                severity = LogForwarderSeverity.Notice;
                return true;
            case "warn":
            case "warning":
                severity = LogForwarderSeverity.Warning;
                return true;
            case "error":
            case "err":
            case "critical":
                severity = LogForwarderSeverity.Error;
                return true;
            default:
                severity = LogForwarderSeverity.Info;
                return false;
        }
    }

    /// <summary>
    /// [IsValidHttpHeaderName] HTTP ヘッダー名が RFC 7230 token 文字のみで構成されているか検証します。
    /// </summary>
    public static bool IsValidHttpHeaderName(string? name)
        => !string.IsNullOrEmpty(name)
           && name.Length <= 128
           && HttpHeaderTokenRegex().IsMatch(name);

    /// <summary>
    /// [IsValidWindowsEventSourceName] Windows イベントソース名が安全な英数字・ハイフン・アンダースコアのみか検証します。
    /// </summary>
    public static bool IsValidWindowsEventSourceName(string? sourceName)
        => !string.IsNullOrWhiteSpace(sourceName) && WindowsSourceNameRegex().IsMatch(sourceName.Trim());

    /// <summary>
    /// [IsValidSyslogAppName] RFC 5424 APP-NAME 制約（1〜48 文字・印字可能 ASCII）を検証します。
    /// </summary>
    public static bool IsValidSyslogAppName(string? appName)
    {
        if (string.IsNullOrWhiteSpace(appName))
        {
            return false;
        }

        string trimmed = appName.Trim();
        if (trimmed.Length is < 1 or > 48)
        {
            return false;
        }

        foreach (char c in trimmed)
        {
            if (c < 33 || c > 126)
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsUnsafeControlOrWhitespace(string value)
    {
        foreach (char c in value)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                return true;
            }
        }

        return false;
    }

    private static void ValidateIntSetting(IConfiguration config, string key, int min, int max, List<string> errors)
    {
        string? raw = config[key];
        if (!string.IsNullOrWhiteSpace(raw)
            && (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                || parsed < min
                || parsed > max))
        {
            errors.Add($"{key} は {min}〜{max} の整数で指定してください。");
        }
    }

    private static void ValidateBoolSetting(IConfiguration config, string key, List<string> errors)
    {
        string? raw = config[key];
        if (!string.IsNullOrWhiteSpace(raw) && !bool.TryParse(raw.Trim(), out _))
        {
            errors.Add($"{key} は真偽値(true/false)で指定してください。");
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9!#$%&'*+\-.^_`|~]+$", RegexOptions.CultureInvariant)]
    private static partial Regex HttpHeaderTokenRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex WindowsSourceNameRegex();
}

