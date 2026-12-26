// ============================================================================
// ファイル名 : LogForwarderNotificationChannel.cs
// 機能概要   : マルウェア検知通知（MalwareDetected）を SIEM & ログ転送キューへ橋渡しするチャネル実装
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using JinraiFTPD.Contracts.Notifications;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [LogForwarderNotificationChannel] ClamAV 等が発報する <c>MalwareDetected</c> 通知のみをログ転送キューへ投入します。
/// </summary>
public sealed class LogForwarderNotificationChannel(LogForwarderDispatcher dispatcher) : INotificationChannel
{
    /// <inheritdoc />
    public string ChannelId => LogForwarderModule.ModuleId;

    /// <inheritdoc />
    public string DisplayName => "SIEM & ログ転送";

    /// <inheritdoc />
    public Task<NotificationSendResult> SendAsync(
        NotificationEvent notification,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (!string.Equals(notification.EventType, "MalwareDetected", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(NotificationSendResult.Ok());
        }

        string? username = null;
        string? remoteIp = null;
        string? virtualPath = null;
        if (notification.Metadata is not null)
        {
            notification.Metadata.TryGetValue("username", out username);
            notification.Metadata.TryGetValue("remoteIp", out remoteIp);
            notification.Metadata.TryGetValue("virtualPath", out virtualPath);
        }

        dispatcher.Enqueue(new LogForwarderEvent(
            EventId: LogForwarderEventIds.Security,
            Category: "Security",
            EventType: "MalwareDetected",
            Severity: LogForwarderSeverity.Error,
            Message: string.IsNullOrWhiteSpace(notification.Title)
                ? notification.Message
                : $"{notification.Title}: {notification.Message}",
            TimestampUtc: notification.TimestampUtc,
            Username: username,
            RemoteIp: remoteIp,
            VirtualPath: virtualPath,
            Outcome: "Blocked",
            Attributes: LogForwarderEvent.SanitizeAttributes(notification.Metadata)));

        return Task.FromResult(NotificationSendResult.Ok());
    }
}

