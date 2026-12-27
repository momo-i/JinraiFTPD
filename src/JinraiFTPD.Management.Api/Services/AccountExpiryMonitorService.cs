// ============================================================================
// ファイル名 : AccountExpiryMonitorService.cs
// 機能概要   : FTP ユーザーアカウント有効期限の事前警告・期限切れ検知・重複送信抑止および定期監視ワーカー
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [AccountExpiryMonitorOptions] 有効期限監視ワーカーの起動オプションです。
/// </summary>
/// <param name="InitialStartupDelay">初回走査までの待機時間(既定 30 秒)。</param>
public sealed record AccountExpiryMonitorOptions(
    TimeSpan? InitialStartupDelay = null);

/// <summary>
/// [AccountExpiryCheckSummary] 1 回の有効期限チェック実行結果サマリーです。
/// </summary>
/// <param name="CheckedUsers">評価した有効ユーザー件数。</param>
/// <param name="WarningNotificationsSent">新規発火した事前警告件数。</param>
/// <param name="ExpiredNotificationsSent">新規発火した期限切れ通知件数。</param>
public sealed record AccountExpiryCheckSummary(
    int CheckedUsers,
    int WarningNotificationsSent,
    int ExpiredNotificationsSent);

/// <summary>
/// [AccountExpiryMonitorService] FTP ユーザーの有効期限を走査し、重複を抑止して監査ログ・Webhook/メール・SIEM へ通知します。
/// </summary>
public sealed class AccountExpiryMonitorService(
    IServiceScopeFactory scopeFactory,
    TimeProvider? timeProvider = null,
    INotificationService? notificationService = null,
    IDashboardTelemetryService? telemetry = null,
    IEnumerable<IObservabilityEventSink>? observabilitySinks = null,
    ILogger<AccountExpiryMonitorService>? logger = null,
    AccountExpiryMonitorOptions? options = null)
{
    private readonly IObservabilityEventSink[] _observabilitySinks = observabilitySinks?.Where(static s => s is not null).ToArray() ?? [];

    /// <summary>バックグラウンド監視開始までの初回遅延時間。</summary>
    public TimeSpan InitialStartupDelay => options?.InitialStartupDelay ?? TimeSpan.FromSeconds(30);

    /// <summary>
    /// [GetSettingsAsync] DB 上の <c>ftp.settings</c> から有効期限通知設定を読み込みます。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>有効フラグ・チェック間隔(分)・警告日数配列(降順)・サーバー表示名のタプル。</returns>
    public async Task<(bool Enabled, int CheckIntervalMinutes, int[] WarningDays, string ServerName)> GetSettingsAsync(
        CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        return await ReadSettingsFromDbAsync(db, ct);
    }

    /// <summary>
    /// [RunCheckAsync] 有効かつ有効期限が設定された全 FTP ユーザーを評価し、未送信の事前警告または期限切れ通知を発火します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>走査件数および送信件数サマリー。</returns>
    public async Task<AccountExpiryCheckSummary> RunCheckAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        (bool enabled, _, int[] warningDays, string serverName) = await ReadSettingsFromDbAsync(db, ct);
        if (!enabled)
        {
            return new AccountExpiryCheckSummary(0, 0, 0);
        }

        List<FtpUserEntity> users = await db.FtpUsers
            .AsNoTracking()
            .Where(u => u.IsEnabled && u.ExpiresAt != null)
            .OrderBy(u => u.ExpiresAt)
            .ToListAsync(ct);

        if (users.Count == 0)
        {
            return new AccountExpiryCheckSummary(0, 0, 0);
        }

        Guid[] userIds = users.Select(static u => u.Id).ToArray();
        List<AccountExpiryNotificationEntity> existingRows = await db.AccountExpiryNotifications
            .AsNoTracking()
            .Where(n => userIds.Contains(n.FtpUserId))
            .ToListAsync(ct);

        var sentKeys = new HashSet<ExpiryNotificationKey>(
            existingRows.Select(static r => new ExpiryNotificationKey(
                r.FtpUserId,
                r.ExpiresAtUtc.ToUniversalTime().Ticks,
                r.NotificationKind)));

        DateTimeOffset now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        int warningsSent = 0;
        int expiredSent = 0;

        foreach (FtpUserEntity user in users)
        {
            if (user.ExpiresAt is not { } rawExpires)
            {
                continue;
            }

            DateTimeOffset expiresUtc = rawExpires.ToUniversalTime();
            TimeSpan remaining = expiresUtc - now;

            if (remaining <= TimeSpan.Zero)
            {
                var key = new ExpiryNotificationKey(user.Id, expiresUtc.Ticks, AccountExpirySettingsHelper.ExpiredKind);
                if (sentKeys.Contains(key))
                {
                    continue;
                }

                db.AccountExpiryNotifications.Add(new AccountExpiryNotificationEntity
                {
                    Id = Guid.CreateVersion7(),
                    FtpUserId = user.Id,
                    ExpiresAtUtc = expiresUtc,
                    NotificationKind = AccountExpirySettingsHelper.ExpiredKind,
                    NotifiedAtUtc = now,
                });
                await db.SaveChangesAsync(ct);
                sentKeys.Add(key);

                string title = "FTP ユーザーの有効期限切れ";
                string msg = $"FTP ユーザー '{user.Username}' の有効期限が切れました。期限: {expiresUtc:yyyy-MM-dd HH:mm:ss} UTC";
                await EmitNotificationAsync(
                    audit,
                    user,
                    expiresUtc,
                    now,
                    serverName,
                    "ACCOUNT_EXPIRED",
                    NotificationEventType.AccountExpired,
                    NotificationSeverity.Warning,
                    title,
                    msg,
                    AccountExpirySettingsHelper.ExpiredKind,
                    remainingDays: (int)Math.Floor(remaining.TotalDays),
                    ct);
                expiredSent++;
            }
            else
            {
                int? thresholdDays = AccountExpirySettingsHelper.ResolveTightestWarningDay(remaining.TotalDays, warningDays);
                if (thresholdDays is not { } days)
                {
                    continue;
                }

                string kind = AccountExpirySettingsHelper.FormatWarningKind(days);
                var key = new ExpiryNotificationKey(user.Id, expiresUtc.Ticks, kind);
                if (sentKeys.Contains(key))
                {
                    continue;
                }

                db.AccountExpiryNotifications.Add(new AccountExpiryNotificationEntity
                {
                    Id = Guid.CreateVersion7(),
                    FtpUserId = user.Id,
                    ExpiresAtUtc = expiresUtc,
                    NotificationKind = kind,
                    NotifiedAtUtc = now,
                });
                await db.SaveChangesAsync(ct);
                sentKeys.Add(key);

                int remainingDays = Math.Max(1, (int)Math.Ceiling(remaining.TotalDays));
                string title = "FTP ユーザーの有効期限が近づいています";
                string msg = $"FTP ユーザー '{user.Username}' の有効期限まで残り {remainingDays} 日です。しきい値: {days} 日前、期限: {expiresUtc:yyyy-MM-dd HH:mm:ss} UTC";
                await EmitNotificationAsync(
                    audit,
                    user,
                    expiresUtc,
                    now,
                    serverName,
                    "ACCOUNT_EXPIRY_WARNING",
                    NotificationEventType.AccountExpiryWarning,
                    days <= 1 ? NotificationSeverity.Warning : NotificationSeverity.Info,
                    title,
                    msg,
                    kind,
                    remainingDays,
                    ct);
                warningsSent++;
            }
        }

        return new AccountExpiryCheckSummary(users.Count, warningsSent, expiredSent);
    }

    /// <summary>
    /// [BuildExpiringUsersList] 期限切れまたは指定日数以内に期限を迎える有効 FTP ユーザー一覧を生成します。
    /// </summary>
    /// <param name="enabledUsersWithExpiry">有効かつ有効期限が設定されたユーザー一覧。</param>
    /// <param name="nowUtc">基準日時(UTC)。</param>
    /// <param name="withinDays">事前アラート対象日数。</param>
    /// <returns>有効期限昇順に並んだ DTO 一覧。</returns>
    public static IReadOnlyList<ExpiringFtpUserDto> BuildExpiringUsersList(
        IEnumerable<FtpUserEntity> enabledUsersWithExpiry,
        DateTimeOffset nowUtc,
        int withinDays)
    {
        int effectiveWithin = Math.Clamp(
            withinDays,
            AccountExpirySettingsHelper.MinWarningDay,
            AccountExpirySettingsHelper.MaxWarningDay);

        var list = new List<ExpiringFtpUserDto>();
        foreach (FtpUserEntity user in enabledUsersWithExpiry)
        {
            if (!user.IsEnabled || user.ExpiresAt is not { } rawExpires)
            {
                continue;
            }

            DateTimeOffset expiresUtc = rawExpires.ToUniversalTime();
            TimeSpan remaining = expiresUtc - nowUtc;
            if (remaining <= TimeSpan.Zero)
            {
                int remainingDays = (int)Math.Floor(remaining.TotalDays);
                list.Add(new ExpiringFtpUserDto(
                    user.Id,
                    user.Username,
                    expiresUtc,
                    remainingDays,
                    "expired"));
            }
            else if (remaining.TotalDays <= effectiveWithin)
            {
                int remainingDays = Math.Max(1, (int)Math.Ceiling(remaining.TotalDays));
                list.Add(new ExpiringFtpUserDto(
                    user.Id,
                    user.Username,
                    expiresUtc,
                    remainingDays,
                    "expiring_soon"));
            }
        }

        return list.OrderBy(static x => x.ExpiresAtUtc).ThenBy(static x => x.Username, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private async Task EmitNotificationAsync(
        IAuditLogService? audit,
        FtpUserEntity user,
        DateTimeOffset expiresUtc,
        DateTimeOffset now,
        string serverName,
        string auditAction,
        NotificationEventType eventType,
        NotificationSeverity severity,
        string title,
        string message,
        string notificationKind,
        int remainingDays,
        CancellationToken ct)
    {
        logger?.LogInformation("{Message}", message);
        telemetry?.AppendLog(
            severity >= NotificationSeverity.Warning ? JinraiFtpdLogLevel.Warn : JinraiFtpdLogLevel.Notice,
            "ACCOUNT",
            message);

        if (audit is not null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "System",
                "system:account-expiry-monitor",
                "127.0.0.1",
                auditAction,
                $"ftp:{user.Username}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    userId = user.Id,
                    expiresAtUtc = expiresUtc,
                    notificationKind,
                    remainingDays,
                })), ct);
        }

        notificationService?.Publish(new NotificationEvent(
            EventType: eventType,
            Severity: severity,
            Title: title,
            Message: message,
            TimestampUtc: now,
            ServerName: serverName,
            CooldownKey: $"{user.Id:N}:{expiresUtc.Ticks}:{notificationKind}"));

        if (_observabilitySinks.Length > 0)
        {
            var obsEvent = new ObservabilityEvent(
                Category: "Security",
                EventType: auditAction,
                Severity: severity >= NotificationSeverity.Warning ? "Warning" : "Info",
                Message: message,
                TimestampUtc: now,
                Username: user.Username,
                TargetResource: $"ftp:{user.Username}",
                Outcome: notificationKind);

            foreach (IObservabilityEventSink sink in _observabilitySinks)
            {
                try
                {
                    sink.Publish(obsEvent);
                }
                catch
                {
                    // 外部転送障害が監視ループを妨げてはならない
                }
            }
        }
    }

    private static async Task<(bool Enabled, int CheckIntervalMinutes, int[] WarningDays, string ServerName)> ReadSettingsFromDbAsync(
        JinraiFtpdDbContext db,
        CancellationToken ct)
    {
        SettingEntity? row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
        if (row is null || string.IsNullOrWhiteSpace(row.Value))
        {
            return (
                AccountExpirySettingsHelper.DefaultEnabled,
                AccountExpirySettingsHelper.DefaultCheckIntervalMinutes,
                [.. AccountExpirySettingsHelper.DefaultWarningDays],
                "JinraiFTPD");
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(row.Value);
            if (parsed is null)
            {
                return (
                    AccountExpirySettingsHelper.DefaultEnabled,
                    AccountExpirySettingsHelper.DefaultCheckIntervalMinutes,
                    [.. AccountExpirySettingsHelper.DefaultWarningDays],
                    "JinraiFTPD");
            }

            bool enabled = parsed.AccountExpiryNotificationEnabled ?? AccountExpirySettingsHelper.DefaultEnabled;
            int interval = Math.Clamp(
                parsed.AccountExpiryCheckIntervalMinutes ?? AccountExpirySettingsHelper.DefaultCheckIntervalMinutes,
                AccountExpirySettingsHelper.MinCheckIntervalMinutes,
                AccountExpirySettingsHelper.MaxCheckIntervalMinutes);
            int[] warningDays = AccountExpirySettingsHelper.NormalizeWarningDays(parsed.AccountExpiryWarningDays);
            string serverName = string.IsNullOrWhiteSpace(parsed.ServerName) ? "JinraiFTPD" : parsed.ServerName.Trim();
            return (enabled, interval, warningDays, serverName);
        }
        catch (JsonException)
        {
            return (
                AccountExpirySettingsHelper.DefaultEnabled,
                AccountExpirySettingsHelper.DefaultCheckIntervalMinutes,
                [.. AccountExpirySettingsHelper.DefaultWarningDays],
                "JinraiFTPD");
        }
    }

    private readonly record struct ExpiryNotificationKey(Guid UserId, long ExpiresAtUtcTicks, string Kind);
}

/// <summary>
/// [AccountExpiryMonitorHostedService] 設定間隔で FTP ユーザーの有効期限通知チェックを定期実行するホストサービスです。
/// </summary>
public sealed class AccountExpiryMonitorHostedService(
    AccountExpiryMonitorService monitorService,
    ILogger<AccountExpiryMonitorHostedService> logger) : BackgroundService
{
    /// <summary>
    /// [ExecuteAsync] 初回遅延後に監視ループを開始し、停止要求時は例外を漏らさず終了します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止トークン。</param>
    /// <returns>バックグラウンドタスク。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(monitorService.InitialStartupDelay, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan nextInterval = TimeSpan.FromMinutes(AccountExpirySettingsHelper.DefaultCheckIntervalMinutes);
            try
            {
                (bool enabled, int intervalMinutes, _, _) = await monitorService.GetSettingsAsync(stoppingToken);
                nextInterval = TimeSpan.FromMinutes(Math.Clamp(
                    intervalMinutes,
                    AccountExpirySettingsHelper.MinCheckIntervalMinutes,
                    AccountExpirySettingsHelper.MaxCheckIntervalMinutes));

                if (enabled)
                {
                    await monitorService.RunCheckAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Periodic account expiry check failed: {Message}", ex.Message);
            }

            try
            {
                await Task.Delay(nextInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
