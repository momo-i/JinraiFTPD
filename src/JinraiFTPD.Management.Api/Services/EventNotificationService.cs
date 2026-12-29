// ============================================================================
// ファイル名 : EventNotificationService.cs
// 機能概要   : イベント通知の非同期キュー配信・同一イベント連打抑止(クールダウン)・Webhook/メールテスト送信を統括するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.Concurrent;
using System.Threading.Channels;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core.Notifications;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [EventNotificationService] FTP/管理 API から発生する運用イベントを非同期バックグラウンドで Webhook / SMTP へ配送します。
/// </summary>
/// <param name="webhookTransport">Webhook 送信トランスポート。</param>
/// <param name="emailTransport">SMTP メール送信トランスポート。</param>
/// <param name="timeProvider">現在時刻プロバイダ(テスト用差し替え対応)。</param>
/// <param name="logger">診断ロガー。</param>
/// <param name="telemetry">ダッシュボードおよびシステムログ用テレメトリ(任意)。</param>
/// <remarks>
/// 注意点：通知の失敗・タイムアウトは例外として外部へ伝播せず、FTP サーバー本体や管理 API の動作を一切妨げません。
/// </remarks>
public sealed class EventNotificationService(
    INotificationWebhookTransport webhookTransport,
    INotificationEmailTransport emailTransport,
    TimeProvider timeProvider,
    ILogger<EventNotificationService> logger,
    IDashboardTelemetryService? telemetry = null,
    IEnumerable<IObservabilityEventSink>? observabilitySinks = null) : BackgroundService, INotificationService
{
    private readonly IObservabilityEventSink[] _observabilitySinks = observabilitySinks?.Where(static s => s is not null).ToArray() ?? [];
    private readonly Channel<NotificationEvent> _queue = Channel.CreateBounded<NotificationEvent>(
        new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastSentByKey = new(StringComparer.Ordinal);
    private readonly object _cooldownLock = new();
    private volatile NotificationRuntimeConfiguration _config = new();

    /// <summary>
    /// [UpdateConfiguration] 最新の通知設定スナップショットを即時反映します。
    /// </summary>
    /// <param name="config">適用する <see cref="NotificationRuntimeConfiguration"/>。</param>
    public void UpdateConfiguration(NotificationRuntimeConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        _config = config;
    }

    /// <summary>
    /// [GetConfiguration] 現在適用中の通知設定スナップショットを取得します。
    /// </summary>
    /// <returns>現在の <see cref="NotificationRuntimeConfiguration"/>。</returns>
    public NotificationRuntimeConfiguration GetConfiguration() => _config;

    /// <summary>
    /// [Publish] トリガー有効状態およびクールダウンを判定し、非ブロッキングでバックグラウンド送信キューへ投入します。
    /// </summary>
    /// <param name="notification">発生した通知イベント。</param>
    public void Publish(NotificationEvent notification)
    {
        ArgumentNullException.ThrowIfNull(notification);

        ForwardToObservabilitySinks(notification);

        NotificationRuntimeConfiguration cfg = _config;
        if (!IsChannelConfiguredAndTriggerEnabled(cfg, notification.EventType))
        {
            return;
        }

        if (!TryAcquireCooldownSlot(notification, cfg.CooldownSeconds))
        {
            return;
        }

        _queue.Writer.TryWrite(notification);
    }

    /// <summary>
    /// [ForwardToObservabilitySinks] コア通知イベントを SIEM / ログ転送シンクへ非ブロッキングに橋渡しします。
    /// </summary>
    /// <param name="notification">コア通知イベント。</param>
    private void ForwardToObservabilitySinks(NotificationEvent notification)
    {
        if (_observabilitySinks.Length == 0)
        {
            return;
        }

        string eventTypeName = notification.EventType.ToString();
        string category = notification.EventType is NotificationEventType.LoginBruteForceDetected
            or NotificationEventType.MalwareDetected
            or NotificationEventType.AccountExpiryWarning
            or NotificationEventType.AccountExpired
            ? "Security"
            : "System";
        string severity = notification.Severity switch
        {
            NotificationSeverity.Critical or NotificationSeverity.Error => "Error",
            NotificationSeverity.Warning => "Warning",
            _ => "Info",
        };
        var obsEvent = new ObservabilityEvent(
            Category: category,
            EventType: eventTypeName,
            Severity: severity,
            Message: string.IsNullOrWhiteSpace(notification.Title)
                ? notification.Message
                : $"{notification.Title}: {notification.Message}",
            TimestampUtc: notification.TimestampUtc,
            Attributes: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["serverName"] = notification.ServerName ?? string.Empty,
                ["eventType"] = eventTypeName,
            });

        foreach (IObservabilityEventSink sink in _observabilitySinks)
        {
            try
            {
                sink.Publish(obsEvent);
            }
            catch
            {
                // 転送シンク障害がコア通知処理を妨げてはならない
            }
        }
    }

    /// <summary>
    /// [PublishAndWaitBestEffortAsync] サーバー停止時など非同期ワーカー終了前に上限待機付きでベストエフォート通知を送信します。
    /// </summary>
    /// <param name="notification">発生した通知イベント。</param>
    /// <param name="maxWait">最大待機時間。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期完了を表すタスク。</returns>
    public async Task PublishAndWaitBestEffortAsync(NotificationEvent notification, TimeSpan maxWait, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(notification);

        NotificationRuntimeConfiguration cfg = _config;
        if (!IsChannelConfiguredAndTriggerEnabled(cfg, notification.EventType))
        {
            return;
        }

        if (!TryAcquireCooldownSlot(notification, cfg.CooldownSeconds))
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(maxWait);
        try
        {
            await DispatchToEnabledChannelsAsync(notification, cfg, cts.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Best-effort notification dispatch failed for {EventType}.", notification.EventType);
        }
        catch (OperationCanceledException)
        {
            // Shutdown budget exceeded; never block termination
        }
    }

    /// <summary>
    /// [SendTestWebhookAsync] 入力中または保存済みの Webhook 設定を使ってテスト通知を即時送信します。
    /// </summary>
    /// <param name="settings">Webhook テスト設定。</param>
    /// <param name="serverName">通知に含めるサーバー名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>送信結果と日本語メッセージ。</returns>
    public async Task<NotificationDispatchResult> SendTestWebhookAsync(
        NotificationWebhookTestSettings settings,
        string serverName,
        CancellationToken ct = default)
    {
        if (!NotificationWebhookTypes.IsValid(settings.WebhookType))
        {
            return new NotificationDispatchResult(false, "Webhook 種別は Discord / Slack / 汎用 JSON のいずれかを選択してください。");
        }

        string url = (settings.WebhookUrl ?? string.Empty).Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            return new NotificationDispatchResult(false, "Webhook URL は http:// または https:// で始まる有効な URL を指定してください。");
        }

        var testEvent = new NotificationEvent(
            EventType: NotificationEventType.Test,
            Severity: NotificationSeverity.Info,
            Title: "テスト通知(Webhook)",
            Message: $"JinraiFTPD 管理画面からの Webhook テスト送信です。時刻: {timeProvider.GetUtcNow():yyyy-MM-dd HH:mm:ss} UTC",
            TimestampUtc: timeProvider.GetUtcNow(),
            ServerName: string.IsNullOrWhiteSpace(serverName) ? "JinraiFTPD" : serverName.Trim());

        string payloadJson = NotificationPayloadFormatter.BuildWebhookPayloadJson(settings.WebhookType, testEvent);
        return await webhookTransport.PostJsonAsync(url, payloadJson, ct);
    }

    /// <summary>
    /// [SendTestEmailAsync] 入力中または保存済みの SMTP 設定を使ってテストメールを即時送信します。
    /// </summary>
    /// <param name="settings">SMTP メールテスト設定。</param>
    /// <param name="serverName">通知本文に含めるサーバー名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>送信結果と日本語メッセージ。</returns>
    public async Task<NotificationDispatchResult> SendTestEmailAsync(
        NotificationEmailTestSettings settings,
        string serverName,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(settings.SmtpHost))
        {
            return new NotificationDispatchResult(false, "SMTP サーバーのホスト名または IP アドレスを入力してください。");
        }

        if (settings.SmtpPort is < 1 or > 65_535)
        {
            return new NotificationDispatchResult(false, "SMTP ポート番号は 1〜65535 の範囲で指定してください。");
        }

        if (!NotificationSmtpSecurityModes.IsValid(settings.SmtpSecurity))
        {
            return new NotificationDispatchResult(false, "SMTP 暗号化方式は STARTTLS / SSL/TLS(SMTPS) / なし のいずれかを選択してください。");
        }

        if (!NotificationPayloadFormatter.IsValidEmailAddress(settings.FromAddress))
        {
            return new NotificationDispatchResult(false, "送信元メールアドレス(From)の形式が正しくありません。");
        }

        IReadOnlyList<string> recipients = NotificationPayloadFormatter.ParseEmailRecipients(settings.ToAddresses);
        if (recipients.Count == 0 || recipients.Any(r => !NotificationPayloadFormatter.IsValidEmailAddress(r)))
        {
            return new NotificationDispatchResult(false, "有効な送信先メールアドレス(To)をカンマ区切りで 1 件以上指定してください。");
        }

        string normalizedServer = string.IsNullOrWhiteSpace(serverName) ? "JinraiFTPD" : serverName.Trim();
        DateTimeOffset now = timeProvider.GetUtcNow();
        string body =
            $"サーバー名: {normalizedServer}\n" +
            $"イベント種別: Test\n" +
            $"重要度: Info\n" +
            $"発生日時(UTC): {now:yyyy-MM-dd HH:mm:ss} UTC\n\n" +
            "JinraiFTPD 管理画面からの SMTP テストメール送信です。このメールが受信できていれば SMTP 設定は正常に動作しています。";

        var msg = new SmtpEmailMessage(
            Host: settings.SmtpHost.Trim(),
            Port: settings.SmtpPort,
            SecurityMode: NotificationSmtpSecurityModes.Normalize(settings.SmtpSecurity),
            Username: string.IsNullOrWhiteSpace(settings.SmtpUsername) ? null : settings.SmtpUsername.Trim(),
            Password: settings.SmtpPassword,
            FromAddress: settings.FromAddress.Trim(),
            ToAddresses: recipients,
            Subject: $"[{normalizedServer}] テストメール通知(JinraiFTPD)",
            BodyText: body);

        return await emailTransport.SendAsync(msg, ct);
    }

    /// <summary>
    /// [ExecuteAsync] キューから通知イベントを順次取り出し、有効な各チャネルへ非同期送信します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止トークン。</param>
    /// <returns>バックグラウンドループタスク。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (NotificationEvent item in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await DispatchToEnabledChannelsAsync(item, _config, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Unexpected failure while dispatching notification {EventType}.", item.EventType);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // ホスト停止に伴う正常終了
        }
    }

    private async Task DispatchToEnabledChannelsAsync(
        NotificationEvent evt,
        NotificationRuntimeConfiguration cfg,
        CancellationToken ct)
    {
        if (cfg.WebhookEnabled && !string.IsNullOrWhiteSpace(cfg.WebhookUrl))
        {
            try
            {
                string json = NotificationPayloadFormatter.BuildWebhookPayloadJson(cfg.WebhookType, evt);
                NotificationDispatchResult whRes = await webhookTransport.PostJsonAsync(cfg.WebhookUrl.Trim(), json, ct);
                if (!whRes.Success)
                {
                    logger.LogWarning("Webhook notification failed ({EventType}): {Reason}", evt.EventType, whRes.Message);
                    telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "NOTIFY", whRes.Message);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Webhook notification threw unexpectedly ({EventType}).", evt.EventType);
            }
        }

        if (cfg.EmailEnabled
            && !string.IsNullOrWhiteSpace(cfg.SmtpHost)
            && NotificationPayloadFormatter.IsValidEmailAddress(cfg.EmailFrom))
        {
            IReadOnlyList<string> recipients = NotificationPayloadFormatter.ParseEmailRecipients(cfg.EmailTo);
            if (recipients.Count > 0 && recipients.All(NotificationPayloadFormatter.IsValidEmailAddress))
            {
                try
                {
                    string server = string.IsNullOrWhiteSpace(evt.ServerName) ? cfg.ServerName : evt.ServerName;
                    string body =
                        $"サーバー名: {server}\n" +
                        $"イベント種別: {evt.EventType}\n" +
                        $"重要度: {evt.Severity}\n" +
                        $"発生日時(UTC): {evt.TimestampUtc.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC\n\n" +
                        $"{evt.Message}";

                    var mail = new SmtpEmailMessage(
                        Host: cfg.SmtpHost.Trim(),
                        Port: cfg.SmtpPort is >= 1 and <= 65_535 ? cfg.SmtpPort : 587,
                        SecurityMode: cfg.SmtpSecurity,
                        Username: string.IsNullOrWhiteSpace(cfg.SmtpUsername) ? null : cfg.SmtpUsername.Trim(),
                        Password: cfg.SmtpPassword,
                        FromAddress: cfg.EmailFrom!.Trim(),
                        ToAddresses: recipients,
                        Subject: $"[{server}][{evt.Severity.ToString().ToUpperInvariant()}] {evt.Title}",
                        BodyText: body);

                    NotificationDispatchResult mailRes = await emailTransport.SendAsync(mail, ct);
                    if (!mailRes.Success)
                    {
                        logger.LogWarning("Email notification failed ({EventType}): {Reason}", evt.EventType, mailRes.Message);
                        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "NOTIFY", mailRes.Message);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Email notification threw unexpectedly ({EventType}).", evt.EventType);
                }
            }
        }
    }

    private bool TryAcquireCooldownSlot(NotificationEvent evt, int cooldownSeconds)
    {
        if (evt.EventType == NotificationEventType.Test || cooldownSeconds <= 0)
        {
            return true;
        }

        string key = !string.IsNullOrWhiteSpace(evt.CooldownKey)
            ? $"{evt.EventType}:{evt.CooldownKey.Trim()}"
            : evt.EventType.ToString();

        DateTimeOffset now = timeProvider.GetUtcNow();
        TimeSpan window = TimeSpan.FromSeconds(cooldownSeconds);

        lock (_cooldownLock)
        {
            if (_lastSentByKey.TryGetValue(key, out DateTimeOffset prev) && (now - prev) < window)
            {
                return false;
            }

            _lastSentByKey[key] = now;
            return true;
        }
    }

    private static bool IsChannelConfiguredAndTriggerEnabled(NotificationRuntimeConfiguration cfg, NotificationEventType eventType)
    {
        bool anyChannelEnabled = cfg.WebhookEnabled || cfg.EmailEnabled;
        if (!anyChannelEnabled)
        {
            return false;
        }

        return eventType switch
        {
            NotificationEventType.TlsCertAutoRenewFailed => cfg.NotifyOnTlsAutoRenewFailure,
            NotificationEventType.TlsCertAutoReloaded => cfg.NotifyOnTlsAutoRenewFailure || cfg.NotifyOnTlsCertExpiring,
            NotificationEventType.TlsCertExpiringWarning => cfg.NotifyOnTlsCertExpiring,
            NotificationEventType.LoginBruteForceDetected => cfg.NotifyOnLoginBruteForce,
            NotificationEventType.ServerLifecycle => cfg.NotifyOnServerLifecycle,
            NotificationEventType.StorageOrTempFileWarning => cfg.NotifyOnStorageWarning,
            NotificationEventType.MalwareDetected => true,
            NotificationEventType.AccountExpiryWarning => cfg.NotifyOnAccountExpiry,
            NotificationEventType.AccountExpired => cfg.NotifyOnAccountExpiry,
            NotificationEventType.ClusterSyncFailed => cfg.NotifyOnClusterSyncFailed,
            NotificationEventType.Test => true,
            _ => false,
        };
    }
}

