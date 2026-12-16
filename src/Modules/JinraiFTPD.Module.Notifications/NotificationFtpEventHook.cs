// ============================================================================
// ファイル名 : NotificationFtpEventHook.cs
// 機能概要   : FTP イベントフック（PostLogin / PostUpload / PostDelete）を受信し Webhook 通知チャネルへ転送するフック実装
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

using System.Globalization;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Notifications;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Notifications;

/// <summary>
/// [NotificationFtpEventHook] FTP 操作の事後イベントを購読し、設定フィルタに従って <see cref="INotificationChannel"/> へ通知を配送します。
/// </summary>
/// <remarks>
/// 注意点：<see cref="HookFailurePolicy.FailOpen"/> により、通知送信失敗時でも FTP 操作本体には影響を与えません。
/// </remarks>
public sealed class NotificationFtpEventHook : IFtpEventHook
{
    /// <summary>本フックの一意識別子。</summary>
    public const string DefaultHookId = "jinrai.notifications.webhook.hook";

    private readonly WebhookNotificationOptions _options;
    private readonly INotificationChannel _channel;
    private readonly ILogger<NotificationFtpEventHook> _logger;

    /// <summary>
    /// [NotificationFtpEventHook] イベントフックの新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="options">通知対象イベントおよびタイムアウト設定。</param>
    /// <param name="channel">送信先通知チャネル。</param>
    /// <param name="logger">診断ログ出力用ロガー。</param>
    public NotificationFtpEventHook(
        WebhookNotificationOptions options,
        INotificationChannel channel,
        ILogger<NotificationFtpEventHook> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options;
        _channel = channel;
        _logger = logger;
    }

    /// <summary>
    /// [HookId] フック識別子を取得します。
    /// </summary>
    public string HookId => DefaultHookId;

    /// <summary>
    /// [Priority] 事後通知フックの実行優先度（<c>900</c>）を取得します。
    /// </summary>
    public int Priority => 900;

    /// <summary>
    /// [FailurePolicy] 例外またはタイムアウト発生時のフォールバック方針（<see cref="HookFailurePolicy.FailOpen"/>）を取得します。
    /// </summary>
    public HookFailurePolicy FailurePolicy => HookFailurePolicy.FailOpen;

    /// <summary>
    /// [Timeout] 通知フック呼び出しのタイムアウト時間を取得します。
    /// </summary>
    public TimeSpan Timeout => _options.GetEffectiveTimeout();

    /// <summary>
    /// [OnPostLoginAsync] FTP 認証完了イベントを受信し、<c>PostLogin</c> が有効な場合に Webhook 通知を送信します。
    /// </summary>
    /// <param name="ctx">ログインコンテキスト。</param>
    /// <param name="ct">キャンセル監視用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：認証情報や機密トークンは通知メタデータに含めません。
    /// </remarks>
    public Task OnPostLoginAsync(FtpLoginContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_options.IsEventEnabled("PostLogin"))
        {
            return Task.CompletedTask;
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["username"] = ctx.Username,
            ["remoteIp"] = ctx.RemoteIp,
            ["isTls"] = ctx.IsTls ? "true" : "false",
            ["succeeded"] = ctx.Succeeded ? "true" : "false",
        };

        if (!string.IsNullOrWhiteSpace(ctx.SessionId))
        {
            metadata["sessionId"] = ctx.SessionId;
        }

        if (!string.IsNullOrWhiteSpace(ctx.Protocol))
        {
            metadata["protocol"] = ctx.Protocol;
        }

        if (ctx.RemotePort.HasValue)
        {
            metadata["remotePort"] = ctx.RemotePort.Value.ToString(CultureInfo.InvariantCulture);
        }

        string title = ctx.Succeeded ? "FTP ログイン成功" : "FTP ログイン失敗";
        string message = ctx.Succeeded
            ? $"ユーザー '{ctx.Username}' が {ctx.RemoteIp} からログインしました。"
            : $"ユーザー '{ctx.Username}' の {ctx.RemoteIp} からのログインが失敗しました。";

        var notification = new NotificationEvent(
            EventType: "PostLogin",
            Level: ctx.Succeeded ? NotificationLevel.Info : NotificationLevel.Warning,
            Title: title,
            Message: message,
            TimestampUtc: DateTimeOffset.UtcNow,
            ServerName: _options.ServerName,
            Metadata: metadata);

        return DispatchNotificationAsync(notification, ct);
    }

    /// <summary>
    /// [OnPostUploadAsync] FTP ファイルアップロード完了イベントを受信し、<c>PostUpload</c> が有効な場合に Webhook 通知を送信します。
    /// </summary>
    /// <param name="ctx">アップロード転送コンテキスト。</param>
    /// <param name="ct">キャンセル監視用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：ホスト内部の物理パス（<see cref="FtpTransferContext.PhysicalPath"/>）は情報漏洩防止のため送信しません。
    /// </remarks>
    public Task OnPostUploadAsync(FtpTransferContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_options.IsEventEnabled("PostUpload"))
        {
            return Task.CompletedTask;
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["username"] = ctx.Username,
            ["remoteIp"] = ctx.RemoteIp,
            ["sessionId"] = ctx.SessionId,
            ["virtualPath"] = ctx.VirtualPath,
            ["fileSizeBytes"] = ctx.FileSizeBytes.ToString(CultureInfo.InvariantCulture),
            ["transferId"] = ctx.TransferId,
            ["succeeded"] = ctx.Succeeded ? "true" : "false",
        };

        string title = ctx.Succeeded ? "FTP ファイルアップロード完了" : "FTP ファイルアップロード失敗";
        string message = ctx.Succeeded
            ? $"ユーザー '{ctx.Username}' が '{ctx.VirtualPath}' ({ctx.FileSizeBytes.ToString(CultureInfo.InvariantCulture)} bytes) をアップロードしました。"
            : $"ユーザー '{ctx.Username}' による '{ctx.VirtualPath}' のアップロードが失敗しました。";

        var notification = new NotificationEvent(
            EventType: "PostUpload",
            Level: ctx.Succeeded ? NotificationLevel.Info : NotificationLevel.Warning,
            Title: title,
            Message: message,
            TimestampUtc: DateTimeOffset.UtcNow,
            ServerName: _options.ServerName,
            Metadata: metadata);

        return DispatchNotificationAsync(notification, ct);
    }

    /// <summary>
    /// [OnPostDeleteAsync] FTP パス削除完了イベントを受信し、<c>PostDelete</c> が有効な場合に Webhook 通知を送信します。
    /// </summary>
    /// <param name="ctx">削除対象パスコンテキスト。</param>
    /// <param name="ct">キャンセル監視用トークン。</param>
    /// <returns>完了を表す非同期タスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public Task OnPostDeleteAsync(FtpPathContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (!_options.IsEventEnabled("PostDelete"))
        {
            return Task.CompletedTask;
        }

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["username"] = ctx.Username,
            ["remoteIp"] = ctx.RemoteIp,
            ["sessionId"] = ctx.SessionId,
            ["virtualPath"] = ctx.VirtualPath,
            ["directoryOnly"] = ctx.DirectoryOnly ? "true" : "false",
            ["succeeded"] = ctx.Succeeded ? "true" : "false",
        };

        string targetKind = ctx.DirectoryOnly ? "ディレクトリ" : "ファイル";
        string title = ctx.Succeeded ? $"FTP {targetKind}削除完了" : $"FTP {targetKind}削除失敗";
        string message = ctx.Succeeded
            ? $"ユーザー '{ctx.Username}' が '{ctx.VirtualPath}' を削除しました。"
            : $"ユーザー '{ctx.Username}' による '{ctx.VirtualPath}' の削除が失敗しました。";

        var notification = new NotificationEvent(
            EventType: "PostDelete",
            Level: ctx.Succeeded ? NotificationLevel.Info : NotificationLevel.Warning,
            Title: title,
            Message: message,
            TimestampUtc: DateTimeOffset.UtcNow,
            ServerName: _options.ServerName,
            Metadata: metadata);

        return DispatchNotificationAsync(notification, ct);
    }

    private async Task DispatchNotificationAsync(NotificationEvent notification, CancellationToken ct)
    {
        try
        {
            NotificationSendResult result = await _channel.SendAsync(notification, ct).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                _logger.LogWarning(
                    "Webhook notification dispatch did not succeed for event '{EventType}': {Error}",
                    notification.EventType,
                    result.ErrorMessage ?? "Unknown error");
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Webhook notification hook caught unexpected exception for event '{EventType}'.",
                notification.EventType);
        }
    }
}

