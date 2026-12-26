// ============================================================================
// ファイル名 : LogEventFormatter.cs
// 機能概要   : RFC 5424 / CEF / JSON Syslog 整形および SIEM HTTP バッチペイロード整形・インジェクション対策
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [LogEventFormatter] 統一イベントを各転送フォーマットへ安全に直列化します。
/// </summary>
public static class LogEventFormatter
{
    private const string ProductVersionFallback = "1.0.0";
    private const string EnterpriseId = "32473";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// [SanitizeSingleLine] 改行（<c>\r</c> / <c>\n</c>）・NUL・制御文字を除去または空白置換し、ログ行インジェクションを防ぎます。
    /// </summary>
    public static string SanitizeSingleLine(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (c is '\r' or '\n' or '\t')
            {
                sb.Append(' ');
            }
            else if (c < 0x20 || c == 0x7F)
            {
                continue;
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// [EscapeRfc5424SdValue] RFC 5424 構造化データパラメータ値（<c>\</c>, <c>"</c>, <c>]</c>）をエスケープします。
    /// </summary>
    public static string EscapeRfc5424SdValue(string? value)
    {
        string single = SanitizeSingleLine(value);
        return single
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("]", "\\]", StringComparison.Ordinal);
    }

    /// <summary>
    /// [EscapeCefHeaderField] CEF ヘッダー項目（<c>\</c>, <c>|</c>）を厳格エスケープします。
    /// </summary>
    public static string EscapeCefHeaderField(string? value)
    {
        string single = SanitizeSingleLine(value);
        return single
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("|", "\\|", StringComparison.Ordinal);
    }

    /// <summary>
    /// [EscapeCefExtensionValue] CEF 拡張値（<c>\</c>, <c>=</c>）を厳格エスケープします。
    /// </summary>
    public static string EscapeCefExtensionValue(string? value)
    {
        string single = SanitizeSingleLine(value);
        return single
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("=", "\\=", StringComparison.Ordinal);
    }

    /// <summary>
    /// [FormatSyslogMessage] オプション指定のフォーマット（RFC 5424 / CEF / JSON）で Syslog 1 メッセージを生成します。
    /// </summary>
    public static string FormatSyslogMessage(
        LogForwarderEvent ev,
        LogForwarderOptions options,
        string? productVersion = null)
    {
        ArgumentNullException.ThrowIfNull(ev);
        ArgumentNullException.ThrowIfNull(options);

        return options.GetSyslogFormat() switch
        {
            SyslogFormat.Cef => FormatSyslogCef(ev, options, productVersion),
            SyslogFormat.Json => FormatSyslogJson(ev, options),
            _ => FormatRfc5424(ev, options),
        };
    }

    /// <summary>
    /// [FormatRfc5424] RFC 5424 構造化データ付きの Syslog メッセージを生成します。
    /// </summary>
    public static string FormatRfc5424(LogForwarderEvent ev, LogForwarderOptions options)
    {
        int pri = ComputePriority(options.SyslogFacility, ev.Severity);
        string timestamp = ev.TimestampUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        string hostname = SanitizeHeaderToken(options.GetEffectiveServerName(), "-");
        string appName = SanitizeHeaderToken(options.SyslogAppName, "jinraiftpd");
        string msgId = SanitizeHeaderToken(ev.EventType, "-");
        string sd = BuildStructuredData(ev);
        string msg = SanitizeSingleLine(ev.Message);

        return $"<{pri}>1 {timestamp} {hostname} {appName} - {msgId} {sd} {msg}";
    }

    /// <summary>
    /// [FormatCefPayload] CEF 0.1 形式のイベント本文文字列を生成します。
    /// </summary>
    public static string FormatCefPayload(LogForwarderEvent ev, string? productVersion = null)
    {
        string version = EscapeCefHeaderField(string.IsNullOrWhiteSpace(productVersion) ? ProductVersionFallback : productVersion);
        string signatureId = EscapeCefHeaderField(ev.EventId.ToString(CultureInfo.InvariantCulture));
        string name = EscapeCefHeaderField(ev.EventType);
        int cefSeverity = MapCefSeverity(ev.Severity);

        var ext = new List<string>
        {
            $"cat={EscapeCefExtensionValue(ev.Category)}",
            $"msg={EscapeCefExtensionValue(ev.Message)}",
            $"rt={ev.TimestampUtc.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}",
        };

        if (!string.IsNullOrWhiteSpace(ev.Username))
        {
            ext.Add($"suser={EscapeCefExtensionValue(ev.Username)}");
        }

        if (!string.IsNullOrWhiteSpace(ev.RemoteIp))
        {
            ext.Add($"src={EscapeCefExtensionValue(ev.RemoteIp)}");
        }

        if (!string.IsNullOrWhiteSpace(ev.VirtualPath))
        {
            ext.Add($"filePath={EscapeCefExtensionValue(ev.VirtualPath)}");
        }

        if (!string.IsNullOrWhiteSpace(ev.DestinationVirtualPath))
        {
            ext.Add($"destinationTranslatedPath={EscapeCefExtensionValue(ev.DestinationVirtualPath)}");
        }

        if (!string.IsNullOrWhiteSpace(ev.TargetResource))
        {
            ext.Add($"cs1={EscapeCefExtensionValue(ev.TargetResource)}");
            ext.Add("cs1Label=targetResource");
        }

        if (!string.IsNullOrWhiteSpace(ev.Outcome))
        {
            ext.Add($"outcome={EscapeCefExtensionValue(ev.Outcome)}");
        }

        if (ev.BytesTransferred.HasValue)
        {
            ext.Add($"fsize={ev.BytesTransferred.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        return $"CEF:0|JinraiFTPD|JinraiFTPD|{version}|{signatureId}|{name}|{cefSeverity}|{string.Join(' ', ext)}";
    }

    /// <summary>
    /// [FormatSyslogCef] RFC 5424 ヘッダー付き CEF Syslog メッセージを生成します。
    /// </summary>
    public static string FormatSyslogCef(
        LogForwarderEvent ev,
        LogForwarderOptions options,
        string? productVersion = null)
    {
        int pri = ComputePriority(options.SyslogFacility, ev.Severity);
        string timestamp = ev.TimestampUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        string hostname = SanitizeHeaderToken(options.GetEffectiveServerName(), "-");
        string appName = SanitizeHeaderToken(options.SyslogAppName, "jinraiftpd");
        string msgId = SanitizeHeaderToken(ev.EventType, "-");
        string cef = FormatCefPayload(ev, productVersion);

        return $"<{pri}>1 {timestamp} {hostname} {appName} - {msgId} - {cef}";
    }

    /// <summary>
    /// [FormatSyslogJson] RFC 5424 ヘッダー付き単一行 JSON Syslog メッセージを生成します。
    /// </summary>
    public static string FormatSyslogJson(LogForwarderEvent ev, LogForwarderOptions options)
    {
        int pri = ComputePriority(options.SyslogFacility, ev.Severity);
        string timestamp = ev.TimestampUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        string hostname = SanitizeHeaderToken(options.GetEffectiveServerName(), "-");
        string appName = SanitizeHeaderToken(options.SyslogAppName, "jinraiftpd");
        string msgId = SanitizeHeaderToken(ev.EventType, "-");
        string jsonBody = JsonSerializer.Serialize(BuildEventDto(ev, options.GetEffectiveServerName()), JsonOptions);

        return $"<{pri}>1 {timestamp} {hostname} {appName} - {msgId} - {jsonBody}";
    }

    /// <summary>
    /// [FormatSiemBatchPayload] SIEM HTTP 送信用のバッチ本文および Content-Type を生成します。
    /// </summary>
    public static (string Content, string MediaType) FormatSiemBatchPayload(
        IReadOnlyList<LogForwarderEvent> batch,
        LogForwarderOptions options)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(options);

        string host = options.GetEffectiveServerName();
        return options.GetSiemPayloadFormat() switch
        {
            SiemPayloadFormat.Ndjson => (
                string.Join("\n", batch.Select(ev => JsonSerializer.Serialize(BuildEventDto(ev, host), JsonOptions))),
                "application/x-ndjson"),
            SiemPayloadFormat.SplunkHecJson => (
                string.Join("\n", batch.Select(ev => JsonSerializer.Serialize(new
                {
                    time = ev.TimestampUtc.ToUnixTimeMilliseconds() / 1000.0,
                    host,
                    source = "jinraiftpd",
                    sourcetype = "jinraiftpd:event",
                    @event = BuildEventDto(ev, host),
                }, JsonOptions))),
                "application/json"),
            _ => (
                JsonSerializer.Serialize(batch.Select(ev => BuildEventDto(ev, host)), JsonOptions),
                "application/json"),
        };
    }

    /// <summary>
    /// [ComputePriority] RFC 5424 PRI 値（<c>facility * 8 + severity</c>）を計算します。
    /// </summary>
    public static int ComputePriority(int facility, LogForwarderSeverity severity)
    {
        int safeFacility = Math.Clamp(facility, LogForwarderOptions.MinFacility, LogForwarderOptions.MaxFacility);
        int syslogSev = severity switch
        {
            LogForwarderSeverity.Error => 3,
            LogForwarderSeverity.Warning => 4,
            LogForwarderSeverity.Notice => 5,
            _ => 6,
        };
        return (safeFacility * 8) + syslogSev;
    }

    private static int MapCefSeverity(LogForwarderSeverity severity) => severity switch
    {
        LogForwarderSeverity.Error => 8,
        LogForwarderSeverity.Warning => 5,
        LogForwarderSeverity.Notice => 3,
        _ => 1,
    };

    private static string BuildStructuredData(LogForwarderEvent ev)
    {
        var paramsList = new List<string>
        {
            $"eventId=\"{ev.EventId.ToString(CultureInfo.InvariantCulture)}\"",
            $"category=\"{EscapeRfc5424SdValue(ev.Category)}\"",
        };

        if (!string.IsNullOrWhiteSpace(ev.Username))
        {
            paramsList.Add($"user=\"{EscapeRfc5424SdValue(ev.Username)}\"");
        }

        if (!string.IsNullOrWhiteSpace(ev.RemoteIp))
        {
            paramsList.Add($"remoteIp=\"{EscapeRfc5424SdValue(ev.RemoteIp)}\"");
        }

        if (!string.IsNullOrWhiteSpace(ev.VirtualPath))
        {
            paramsList.Add($"path=\"{EscapeRfc5424SdValue(ev.VirtualPath)}\"");
        }

        if (!string.IsNullOrWhiteSpace(ev.Outcome))
        {
            paramsList.Add($"outcome=\"{EscapeRfc5424SdValue(ev.Outcome)}\"");
        }

        return $"[jinrai@{EnterpriseId} {string.Join(' ', paramsList)}]";
    }

    private static object BuildEventDto(LogForwarderEvent ev, string host) => new
    {
        timestamp = ev.TimestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        host,
        source = "jinraiftpd",
        eventId = ev.EventId,
        category = SanitizeSingleLine(ev.Category),
        eventType = SanitizeSingleLine(ev.EventType),
        severity = ev.Severity.ToString(),
        message = SanitizeSingleLine(ev.Message),
        username = string.IsNullOrWhiteSpace(ev.Username) ? null : SanitizeSingleLine(ev.Username),
        remoteIp = string.IsNullOrWhiteSpace(ev.RemoteIp) ? null : SanitizeSingleLine(ev.RemoteIp),
        virtualPath = string.IsNullOrWhiteSpace(ev.VirtualPath) ? null : SanitizeSingleLine(ev.VirtualPath),
        destinationVirtualPath = string.IsNullOrWhiteSpace(ev.DestinationVirtualPath) ? null : SanitizeSingleLine(ev.DestinationVirtualPath),
        targetResource = string.IsNullOrWhiteSpace(ev.TargetResource) ? null : SanitizeSingleLine(ev.TargetResource),
        outcome = string.IsNullOrWhiteSpace(ev.Outcome) ? null : SanitizeSingleLine(ev.Outcome),
        bytesTransferred = ev.BytesTransferred,
        attributes = LogForwarderEvent.SanitizeAttributes(ev.Attributes),
    };

    private static string SanitizeHeaderToken(string? raw, string fallback)
    {
        string single = SanitizeSingleLine(raw).Replace(" ", "_", StringComparison.Ordinal);
        return string.IsNullOrWhiteSpace(single) ? fallback : single;
    }
}

