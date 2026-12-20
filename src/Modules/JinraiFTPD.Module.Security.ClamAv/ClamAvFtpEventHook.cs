// ============================================================================
// ファイル名 : ClamAvFtpEventHook.cs
// 機能概要   : アップロード確定直前に ClamAV (clamd) へストリーム送信しマルウェアを検査するフック実装
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Globalization;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Notifications;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Security.ClamAv;

/// <summary>
/// [ClamAvFtpEventHook] FTP アップロード確定前の <see cref="IFtpEventHook.OnUploadVerifyAsync"/> を実装し、<see cref="IClamAvClient"/> でウイルス検査を行います。
/// </summary>
/// <remarks>
/// 注意点：<c>Priority = 50</c> で前段検証を行い、クライアント返却メッセージへ内部ホスト名・ポート等の機密情報を露出させません。
/// </remarks>
public sealed class ClamAvFtpEventHook : IFtpEventHook
{
    /// <summary>本フックの一意識別子。</summary>
    public const string DefaultHookId = "jinrai.security.clamav.hook";

    /// <summary>マルウェア検知時に発行する通知イベント種別。</summary>
    public const string MalwareDetectedEventType = "MalwareDetected";

    private const int MaxThreatNameLength = 128;
    private static readonly TimeSpan NotificationChannelTimeout = TimeSpan.FromSeconds(5);

    private readonly ClamAvOptions _options;
    private readonly IClamAvClient _client;
    private readonly ILogger<ClamAvFtpEventHook> _logger;
    private readonly IReadOnlyList<INotificationChannel> _notificationChannels;

    /// <summary>
    /// [ClamAvFtpEventHook] フックの新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="options">ClamAV 接続およびポリシー設定。</param>
    /// <param name="client"><c>clamd</c> 通信クライアント。</param>
    /// <param name="logger">構造化ログ出力用ロガー。</param>
    /// <param name="notificationChannels">マルウェア検知通知の配送先チャネル一覧（任意）。</param>
    public ClamAvFtpEventHook(
        ClamAvOptions options,
        IClamAvClient client,
        ILogger<ClamAvFtpEventHook> logger,
        IEnumerable<INotificationChannel>? notificationChannels = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(logger);

        _options = options;
        _client = client;
        _logger = logger;
        _notificationChannels = notificationChannels?.Where(static c => c is not null).ToArray() ?? [];
    }

    /// <summary>
    /// [HookId] フック識別子を取得します。
    /// </summary>
    public string HookId => DefaultHookId;

    /// <summary>
    /// [Priority] セキュリティ前段検証としての実行優先度（<c>50</c>）を取得します。
    /// </summary>
    public int Priority => 50;

    /// <summary>
    /// [FailurePolicy] 例外またはタイムアウト発生時のフォールバック方針を取得します。
    /// </summary>
    public HookFailurePolicy FailurePolicy => _options.FailurePolicy;

    /// <summary>
    /// [Timeout] スキャンフック実行の許容タイムアウト時間を取得します。
    /// </summary>
    public TimeSpan Timeout => _options.GetEffectiveTimeout();

    /// <summary>
    /// [OnUploadVerifyAsync] 一時ファイルを読み取り専用で開き、<c>clamd</c> へストリーム送信してウイルス検査を実行します。
    /// </summary>
    /// <param name="ctx">アップロード確定前検証コンテキスト。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>検証結果を格納した <see cref="HookResult"/>。</returns>
    /// <remarks>
    /// 注意点：サイズ上限超過時は <see cref="ClamAvOptions.MaxScanSizePolicy"/>、通信障害・エラー時は <see cref="ClamAvOptions.FailurePolicy"/> に従って許可または拒否を返します。
    /// </remarks>
    public async Task<HookResult> OnUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        long maxScanSize = _options.GetEffectiveMaxScanSizeBytes();
        if (ctx.FileSizeBytes > maxScanSize)
        {
            if (_options.MaxScanSizePolicy == HookFailurePolicy.FailOpen)
            {
                _logger.LogWarning(
                    "Uploaded file '{VirtualPath}' ({FileSizeBytes} bytes) exceeds MaxScanSizeBytes ({MaxScanSizeBytes}); skipping ClamAV scan under FailOpen policy (User={Username}, RemoteIp={RemoteIp}).",
                    ctx.VirtualPath,
                    ctx.FileSizeBytes,
                    maxScanSize,
                    ctx.Username,
                    ctx.RemoteIp);
                return HookResult.Ok();
            }

            _logger.LogWarning(
                "Uploaded file '{VirtualPath}' ({FileSizeBytes} bytes) exceeds MaxScanSizeBytes ({MaxScanSizeBytes}); rejecting upload under FailClose policy (User={Username}, RemoteIp={RemoteIp}).",
                ctx.VirtualPath,
                ctx.FileSizeBytes,
                maxScanSize,
                ctx.Username,
                ctx.RemoteIp);
            return HookResult.Deny(552, "Uploaded file exceeds maximum virus scan size limit.");
        }

        try
        {
            await using Stream readStream = ctx.OpenReadStream();
            ClamAvScanResult result = await _client.ScanStreamAsync(readStream, ct).ConfigureAwait(false);

            switch (result.Status)
            {
                case ClamAvScanStatus.Clean:
                    return HookResult.Ok();

                case ClamAvScanStatus.Infected:
                {
                    string safeThreatName = SanitizeThreatName(result.ThreatName);
                    _logger.LogWarning(
                        "ClamAV malware detected on upload: Threat={ThreatName}, VirtualPath={VirtualPath}, FileSizeBytes={FileSizeBytes}, Username={Username}, RemoteIp={RemoteIp}.",
                        safeThreatName,
                        ctx.VirtualPath,
                        ctx.FileSizeBytes,
                        ctx.Username,
                        ctx.RemoteIp);

                    DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
                    var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["username"] = ctx.Username,
                        ["remoteIp"] = ctx.RemoteIp,
                        ["virtualPath"] = ctx.VirtualPath,
                        ["threatName"] = safeThreatName,
                        ["fileSizeBytes"] = ctx.FileSizeBytes.ToString(CultureInfo.InvariantCulture),
                        ["sessionId"] = ctx.SessionId,
                        ["transferId"] = ctx.TransferId,
                        ["timestampUtc"] = nowUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                    };

                    var notification = new NotificationEvent(
                        EventType: MalwareDetectedEventType,
                        Level: NotificationLevel.Critical,
                        Title: "マルウェアを検知しました(ClamAV)",
                        Message: $"ユーザー '{ctx.Username}' ({ctx.RemoteIp}) がアップロードした '{ctx.VirtualPath}' からマルウェア ({safeThreatName}) を検知し、配置を拒否しました。",
                        TimestampUtc: nowUtc,
                        ServerName: null,
                        Metadata: metadata);

                    await DispatchMalwareNotificationsAsync(notification, ct).ConfigureAwait(false);
                    return HookResult.Deny(550, $"Upload rejected: malware detected ({safeThreatName}).");
                }

                default:
                    _logger.LogError(
                        "ClamAV scan returned error status for '{VirtualPath}' (User={Username}, RemoteIp={RemoteIp}): {RawResponse}",
                        ctx.VirtualPath,
                        ctx.Username,
                        ctx.RemoteIp,
                        result.RawResponse);
                    return HandleScanFailure(ctx);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "ClamAV scan failed with exception for '{VirtualPath}' (User={Username}, RemoteIp={RemoteIp}, FailurePolicy={FailurePolicy}).",
                ctx.VirtualPath,
                ctx.Username,
                ctx.RemoteIp,
                _options.FailurePolicy);
            return HandleScanFailure(ctx);
        }
    }

    private async Task DispatchMalwareNotificationsAsync(NotificationEvent notification, CancellationToken ct)
    {
        if (_notificationChannels.Count == 0)
        {
            return;
        }

        foreach (INotificationChannel channel in _notificationChannels)
        {
            using var timeoutCts = new CancellationTokenSource(NotificationChannelTimeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

            try
            {
                NotificationSendResult sendResult = await channel.SendAsync(notification, linkedCts.Token).ConfigureAwait(false);
                if (!sendResult.Succeeded)
                {
                    _logger.LogWarning(
                        "Notification channel '{ChannelId}' returned failure for MalwareDetected event: {Reason}",
                        channel.ChannelId,
                        sendResult.ErrorMessage ?? "Unknown error");
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(
                    ex,
                    "Notification channel '{ChannelId}' failed unexpectedly for MalwareDetected event.",
                    channel.ChannelId);
            }
        }
    }

    private HookResult HandleScanFailure(FtpUploadVerifyContext ctx)
    {
        if (_options.FailurePolicy == HookFailurePolicy.FailOpen)
        {
            _logger.LogWarning(
                "ClamAV scan could not complete for '{VirtualPath}' (User={Username}, RemoteIp={RemoteIp}); allowing upload due to FailurePolicy=FailOpen.",
                ctx.VirtualPath,
                ctx.Username,
                ctx.RemoteIp);
            return HookResult.Ok();
        }

        return HookResult.Deny(451, "Upload rejected: virus scan service unavailable.");
    }

    private static string SanitizeThreatName(string? rawThreatName)
    {
        if (string.IsNullOrWhiteSpace(rawThreatName))
        {
            return "Unknown";
        }

        Span<char> buffer = stackalloc char[Math.Min(rawThreatName.Length, MaxThreatNameLength)];
        int written = 0;
        foreach (char ch in rawThreatName.Trim())
        {
            if (written >= buffer.Length)
            {
                break;
            }

            if (!char.IsControl(ch))
            {
                buffer[written++] = ch;
            }
        }

        string sanitized = new string(buffer[..written]).Trim();
        return string.IsNullOrEmpty(sanitized) ? "Unknown" : sanitized;
    }
}

