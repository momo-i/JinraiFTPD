// ============================================================================
// ファイル名 : CoreNotificationChannelBridge.cs
// 機能概要   : 拡張モジュールからの契約ベース通知（MalwareDetected 等）を既存コア通知基盤へ橋渡しするチャネル実装
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using JinraiFTPD.Contracts.Notifications;
using JinraiFTPD.Core.Notifications;
using Microsoft.Extensions.Logging;
using ContractsNotificationEvent = JinraiFTPD.Contracts.Notifications.NotificationEvent;
using CoreNotificationEvent = JinraiFTPD.Core.Notifications.NotificationEvent;

namespace JinraiFTPD.Host.Modules;

/// <summary>
/// [CoreNotificationChannelBridge] <see cref="INotificationChannel"/> を介して受け取ったモジュール側のセキュリティ通知を既存の <see cref="INotificationService"/> へ転送します。
/// </summary>
/// <remarks>
/// 注意点：既存の Webhook / SMTP メール配信およびクールダウン機構を再利用しつつ、他モジュール（<c>PostLogin</c> 等）との二重配信を避けるため対象イベントのみを橋渡しします。
/// </remarks>
public sealed class CoreNotificationChannelBridge : INotificationChannel
{
    /// <summary>コア通知ブリッジの識別子。</summary>
    public const string ChannelIdentifier = "jinrai.core.notifications";

    private readonly INotificationService _notificationService;
    private readonly ILogger<CoreNotificationChannelBridge>? _logger;

    /// <summary>
    /// [CoreNotificationChannelBridge] ブリッジチャネルを初期化します。
    /// </summary>
    /// <param name="notificationService">既存コアのイベント通知サービス。</param>
    /// <param name="logger">診断ログ出力用ロガー（任意）。</param>
    public CoreNotificationChannelBridge(
        INotificationService notificationService,
        ILogger<CoreNotificationChannelBridge>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(notificationService);
        _notificationService = notificationService;
        _logger = logger;
    }

    /// <inheritdoc />
    public string ChannelId => ChannelIdentifier;

    /// <inheritdoc />
    public string DisplayName => "JinraiFTPD コア通知基盤(Webhook / SMTP)";

    /// <inheritdoc />
    public Task<NotificationSendResult> SendAsync(
        ContractsNotificationEvent notification,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);

        if (!string.Equals(notification.EventType, "MalwareDetected", StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(NotificationSendResult.Ok());
        }

        try
        {
            string remoteIp = "unknown";
            string threatName = "Unknown";
            if (notification.Metadata is not null)
            {
                if (notification.Metadata.TryGetValue("remoteIp", out string? ipVal) && !string.IsNullOrWhiteSpace(ipVal))
                {
                    remoteIp = ipVal.Trim();
                }

                if (notification.Metadata.TryGetValue("threatName", out string? threatVal) && !string.IsNullOrWhiteSpace(threatVal))
                {
                    threatName = threatVal.Trim();
                }
            }

            string serverName = !string.IsNullOrWhiteSpace(notification.ServerName)
                ? notification.ServerName.Trim()
                : _notificationService.GetConfiguration().ServerName;

            NotificationSeverity severity = notification.Level switch
            {
                NotificationLevel.Critical => NotificationSeverity.Critical,
                NotificationLevel.Error => NotificationSeverity.Error,
                NotificationLevel.Warning => NotificationSeverity.Warning,
                _ => NotificationSeverity.Info,
            };

            string cooldownKey = $"{remoteIp}:{threatName}";
            _notificationService.Publish(new CoreNotificationEvent(
                EventType: NotificationEventType.MalwareDetected,
                Severity: severity,
                Title: notification.Title,
                Message: notification.Message,
                TimestampUtc: notification.TimestampUtc,
                ServerName: serverName,
                CooldownKey: cooldownKey));

            return Task.FromResult(NotificationSendResult.Ok());
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "CoreNotificationChannelBridge failed to forward event '{EventType}'.", notification.EventType);
            return Task.FromResult(NotificationSendResult.Fail($"Core notification bridge failure: {ex.GetType().Name}."));
        }
    }
}

