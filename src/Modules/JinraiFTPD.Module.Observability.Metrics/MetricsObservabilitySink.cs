// ============================================================================
// ファイル名 : MetricsObservabilitySink.cs
// 機能概要   : セキュリティ系 Observability イベントを低カーディナリティ分類でメトリクスカウンタへ加算するシンク
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using JinraiFTPD.Contracts.Observability;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [MetricsObservabilitySink] <see cref="IObservabilityEventSink"/> からセキュリティイベントを分類・集計します。
/// </summary>
/// <remarks>
/// 注意点：マルウェア検知等の通知は <c>EventNotificationService</c> 経由で 1 回のみ到達するため、二重計上を避ける目的で <c>INotificationChannel</c> は併用しません。
/// </remarks>
public sealed class MetricsObservabilitySink(MetricsCollector collector) : IObservabilityEventSink
{
    /// <inheritdoc />
    public void Publish(ObservabilityEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        string category = (logEvent.Category ?? string.Empty).Trim();
        string eventType = (logEvent.EventType ?? string.Empty).Trim();

        if (eventType.Contains("Malware", StringComparison.OrdinalIgnoreCase))
        {
            collector.IncrementSecurityMalware();
            return;
        }

        if (eventType.Contains("BruteForce", StringComparison.OrdinalIgnoreCase)
            || eventType.Contains("IpBlock", StringComparison.OrdinalIgnoreCase)
            || eventType.Contains("IP_AUTO_BLOCK", StringComparison.OrdinalIgnoreCase))
        {
            collector.IncrementSecurityBruteForce();
            return;
        }

        if (string.Equals(category, "Security", StringComparison.OrdinalIgnoreCase)
            || eventType.Contains("ACCESS_DENIED", StringComparison.OrdinalIgnoreCase)
            || eventType.Contains("Lockout", StringComparison.OrdinalIgnoreCase)
            || eventType.Contains("AccountLocked", StringComparison.OrdinalIgnoreCase))
        {
            collector.IncrementSecurityOther();
        }
    }
}

