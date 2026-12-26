// ============================================================================
// ファイル名 : PrometheusTextFormatter.cs
// 機能概要   : Prometheus / OpenMetrics テキスト形式（0.0.4）の低カーディナリティシリアライザー
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Globalization;
using System.Text;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [PrometheusFormatResult] Prometheus テキスト出力本文と時系列数を表します。
/// </summary>
/// <param name="Body">UTF-8 テキスト本文（LF 改行）。</param>
/// <param name="SeriesCount">出力したサンプル行（時系列）数。</param>
public sealed record PrometheusFormatResult(string Body, int SeriesCount);

/// <summary>
/// [PrometheusTextFormatter] ユーザー名・IP・パス等の高カーディナリティ情報を除外した Prometheus 形式出力を生成します。
/// </summary>
public static class PrometheusTextFormatter
{
    /// <summary>Prometheus Exposition Format 0.0.4 の Content-Type ヘッダー値。</summary>
    public const string ContentType = "text/plain; version=0.0.4; charset=utf-8";

    /// <summary>
    /// [Format] 統合メトリクススナップショットを Prometheus Exposition Format 0.0.4 テキストへ整形します。
    /// </summary>
    /// <param name="snapshot">出力対象スナップショット。</param>
    /// <returns><see cref="PrometheusFormatResult"/>。</returns>
    public static PrometheusFormatResult Format(MetricsPointSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var sb = new StringBuilder(2048);
        int series = 0;

        // 稼働・システム状態
        AppendSingle(sb, ref series, "jinraiftpd_up", "gauge", "JinraiFTPD host process liveness indicator.", 1);
        AppendSingle(sb, ref series, "jinraiftpd_engine_connected", "gauge", "Whether the Rust FTP/FTPS engine IPC is connected (1=connected, 0=disconnected).", snapshot.EngineConnected ? 1 : 0);
        AppendSingle(sb, ref series, "jinraiftpd_maintenance_mode", "gauge", "Whether maintenance drain mode is enabled (1=enabled, 0=normal).", snapshot.MaintenanceMode ? 1 : 0);
        AppendSingle(sb, ref series, "jinraiftpd_uptime_seconds", "gauge", "Seconds elapsed since JinraiFTPD host startup.", snapshot.UptimeSeconds);
        AppendSingle(sb, ref series, "jinraiftpd_process_working_set_bytes", "gauge", "Host process resident working set memory usage in bytes.", snapshot.ProcessWorkingSetBytes);
        AppendSingle(sb, ref series, "jinraiftpd_gc_heap_bytes", "gauge", ".NET GC allocated heap size in bytes.", snapshot.GcHeapBytes);

        // 接続・転送
        AppendSingle(sb, ref series, "jinraiftpd_active_sessions", "gauge", "Current number of active FTP/FTPS sessions.", snapshot.ActiveSessions);
        AppendSingle(sb, ref series, "jinraiftpd_active_transfers", "gauge", "Current number of in-progress file transfers.", snapshot.ActiveTransfers);

        AppendHeader(sb, "jinraiftpd_transfer_bytes_total", "counter", "Cumulative transferred bytes reported by the FTP/FTPS engine.");
        AppendLabeledSample(sb, ref series, "jinraiftpd_transfer_bytes_total", "direction", "in", snapshot.TransferBytesInTotal);
        AppendLabeledSample(sb, ref series, "jinraiftpd_transfer_bytes_total", "direction", "out", snapshot.TransferBytesOutTotal);

        AppendHeader(sb, "jinraiftpd_transfer_rate_bytes_per_second", "gauge", "Current FTP/FTPS transfer throughput in bytes per second.");
        AppendLabeledSample(sb, ref series, "jinraiftpd_transfer_rate_bytes_per_second", "direction", "in", snapshot.TransferRateInBytesPerSecond);
        AppendLabeledSample(sb, ref series, "jinraiftpd_transfer_rate_bytes_per_second", "direction", "out", snapshot.TransferRateOutBytesPerSecond);

        // 認証・ファイル操作・セキュリティ
        AppendHeader(sb, "jinraiftpd_ftp_logins_total", "counter", "Cumulative FTP login attempts by result since host startup.");
        AppendLabeledSample(sb, ref series, "jinraiftpd_ftp_logins_total", "result", "success", snapshot.LoginsSuccessTotal);
        AppendLabeledSample(sb, ref series, "jinraiftpd_ftp_logins_total", "result", "failure", snapshot.LoginsFailureTotal);

        AppendSingle(sb, ref series, "jinraiftpd_ftp_uploads_total", "counter", "Cumulative successful FTP uploads since host startup.", snapshot.UploadsTotal);
        AppendSingle(sb, ref series, "jinraiftpd_ftp_downloads_total", "counter", "Cumulative successful FTP downloads since host startup.", snapshot.DownloadsTotal);
        AppendSingle(sb, ref series, "jinraiftpd_ftp_deletes_total", "counter", "Cumulative successful FTP delete operations since host startup.", snapshot.DeletesTotal);

        AppendHeader(sb, "jinraiftpd_security_events_total", "counter", "Cumulative security events by category since host startup.");
        AppendLabeledSample(sb, ref series, "jinraiftpd_security_events_total", "type", "malware", snapshot.SecurityMalwareTotal);
        AppendLabeledSample(sb, ref series, "jinraiftpd_security_events_total", "type", "bruteforce", snapshot.SecurityBruteForceTotal);
        AppendLabeledSample(sb, ref series, "jinraiftpd_security_events_total", "type", "other", snapshot.SecurityOtherTotal);

        AppendSingle(sb, ref series, "jinraiftpd_blocked_ips", "gauge", "Current number of actively blocked IP addresses.", snapshot.BlockedIpsCount);

        if (snapshot.FtpsCertificateExpirySeconds.HasValue || snapshot.ManagementCertificateExpirySeconds.HasValue)
        {
            AppendHeader(sb, "jinraiftpd_tls_certificate_expiry_seconds", "gauge", "Remaining validity seconds of active TLS certificates.");
            if (snapshot.FtpsCertificateExpirySeconds.HasValue)
            {
                AppendLabeledSample(sb, ref series, "jinraiftpd_tls_certificate_expiry_seconds", "usage", "ftps", snapshot.FtpsCertificateExpirySeconds.Value);
            }

            if (snapshot.ManagementCertificateExpirySeconds.HasValue)
            {
                AppendLabeledSample(sb, ref series, "jinraiftpd_tls_certificate_expiry_seconds", "usage", "management", snapshot.ManagementCertificateExpirySeconds.Value);
            }
        }

        return new PrometheusFormatResult(sb.ToString(), series);
    }

    /// <summary>
    /// [EscapeLabelValue] Prometheus 仕様に従いラベル値の <c>\</c>・<c>"</c>・改行をエスケープします。
    /// </summary>
    /// <param name="value">エスケープ対象文字列。</param>
    /// <returns>エスケープ済み文字列。</returns>
    public static string EscapeLabelValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            switch (c)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// [AppendHeader] <c># HELP</c> および <c># TYPE</c> ヘッダー行を LF 改行で出力します。
    /// </summary>
    private static void AppendHeader(StringBuilder sb, string metricName, string type, string help)
    {
        sb.Append("# HELP ").Append(metricName).Append(' ').Append(help).Append('\n');
        sb.Append("# TYPE ").Append(metricName).Append(' ').Append(type).Append('\n');
    }

    /// <summary>
    /// [AppendSingle] ラベルなしの整数メトリクスファミリを出力します。
    /// </summary>
    private static void AppendSingle(StringBuilder sb, ref int series, string metricName, string type, string help, long value)
    {
        AppendHeader(sb, metricName, type, help);
        sb.Append(metricName).Append(' ').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        series++;
    }

    /// <summary>
    /// [AppendSingle] ラベルなしの浮動小数点メトリクスファミリを出力します。
    /// </summary>
    private static void AppendSingle(StringBuilder sb, ref int series, string metricName, string type, string help, double value)
    {
        AppendHeader(sb, metricName, type, help);
        sb.Append(metricName).Append(' ').Append(FormatDouble(value)).Append('\n');
        series++;
    }

    /// <summary>
    /// [AppendLabeledSample] 単一ラベル付きの整数サンプル行を出力します。
    /// </summary>
    private static void AppendLabeledSample(StringBuilder sb, ref int series, string metricName, string labelName, string labelValue, long value)
    {
        sb.Append(metricName)
            .Append('{')
            .Append(labelName)
            .Append("=\"")
            .Append(EscapeLabelValue(labelValue))
            .Append("\"} ")
            .Append(value.ToString(CultureInfo.InvariantCulture))
            .Append('\n');
        series++;
    }

    /// <summary>
    /// [AppendLabeledSample] 単一ラベル付きの浮動小数点サンプル行を出力します。
    /// </summary>
    private static void AppendLabeledSample(StringBuilder sb, ref int series, string metricName, string labelName, string labelValue, double value)
    {
        sb.Append(metricName)
            .Append('{')
            .Append(labelName)
            .Append("=\"")
            .Append(EscapeLabelValue(labelValue))
            .Append("\"} ")
            .Append(FormatDouble(value))
            .Append('\n');
        series++;
    }

    /// <summary>
    /// [FormatDouble] 小数値を <see cref="CultureInfo.InvariantCulture"/> で安全な数値文字列へ整形します。
    /// </summary>
    private static string FormatDouble(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "0";
        }

        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}

