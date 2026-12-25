// ============================================================================
// ファイル名 : AutoBackupSchedulerHostedService.cs
// 機能概要   : 設定されたスケジュール(毎日/毎週)に従って定期自動バックアップを起動する HostedService
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-25
// ============================================================================

using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [AutoBackupSchedulerHostedService] バックグラウンドで 30 秒ごとにスケジュールを監視し、条件一致時に <see cref="AutoBackupService"/> を呼び出します。
/// </summary>
public sealed class AutoBackupSchedulerHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<AutoBackupSchedulerHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// [ShouldTriggerScheduledBackup] 現在時刻(表示タイムゾーン基準)が未実行のスケジュール実行スロットに達しているか判定します。
    /// </summary>
    /// <param name="settings">永続化された自動バックアップ設定。</param>
    /// <param name="displayTimeZone">表示タイムゾーン識別子(<c>auto</c> / <c>UTC</c> / IANA ID)。</param>
    /// <param name="nowUtc">現在日時(UTC)。</param>
    /// <param name="slotKey">判定対象日のスロット識別キー。</param>
    /// <returns>実行すべき場合は <see langword="true"/>。</returns>
    public static bool ShouldTriggerScheduledBackup(
        AutoBackupSettingsStored settings,
        string? displayTimeZone,
        DateTimeOffset nowUtc,
        out string slotKey)
    {
        slotKey = string.Empty;
        if (!settings.Enabled)
        {
            return false;
        }

        TimeZoneInfo tz = DisplayTimeZoneHelper.ResolveTimeZone(displayTimeZone);
        DateTimeOffset localNow = TimeZoneInfo.ConvertTime(nowUtc, tz);

        string[] parts = (settings.TimeOfDay ?? "03:00").Trim().Split(':');
        if (parts.Length != 2
            || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out int hour)
            || !int.TryParse(parts[1], CultureInfo.InvariantCulture, out int minute)
            || hour is < 0 or > 23
            || minute is < 0 or > 59)
        {
            hour = 3;
            minute = 0;
        }

        if (string.Equals(settings.ScheduleFrequency, "Weekly", StringComparison.OrdinalIgnoreCase))
        {
            if ((int)localNow.DayOfWeek != Math.Clamp(settings.DayOfWeek, 0, 6))
            {
                return false;
            }
        }

        int currentMinutes = localNow.Hour * 60 + localNow.Minute;
        int scheduledMinutes = hour * 60 + minute;
        if (currentMinutes < scheduledMinutes)
        {
            return false;
        }

        slotKey = $"{localNow:yyyy-MM-dd}@{hour:D2}:{minute:D2}:{settings.ScheduleFrequency}:{settings.DayOfWeek}";
        return !string.Equals(settings.LastScheduledRunSlotKey, slotKey, StringComparison.Ordinal);
    }

    /// <summary>
    /// [ExecuteAsync] 定期タイマーで <see cref="RunCheckCycleAsync"/> を継続実行します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止用キャンセルトークン。</param>
    /// <returns>バックグラウンド処理タスク。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        using var timer = new PeriodicTimer(CheckInterval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCheckCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Scheduled auto-backup check cycle failed unexpectedly.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// [RunCheckCycleAsync] 1 回分のスケジュール判定および自動バックアップ実行を行います。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理タスク。</returns>
    public async Task RunCheckCycleAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        SettingEntity? autoEntity = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == BackupRestoreService.AutoBackupSettingsKey, ct);
        if (autoEntity is null || string.IsNullOrWhiteSpace(autoEntity.Value))
        {
            return;
        }

        AutoBackupSettingsStored? stored;
        try
        {
            stored = JsonSerializer.Deserialize<AutoBackupSettingsStored>(
                autoEntity.Value,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            return;
        }

        if (stored is null || !stored.Enabled)
        {
            return;
        }

        string displayTz = DisplayTimeZoneHelper.Auto;
        SettingEntity? serverEntity = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
        if (serverEntity is not null && !string.IsNullOrWhiteSpace(serverEntity.Value))
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(serverEntity.Value);
                if (doc.RootElement.TryGetProperty("displayTimeZone", out JsonElement tzEl)
                    && tzEl.ValueKind == JsonValueKind.String)
                {
                    displayTz = DisplayTimeZoneHelper.Normalize(tzEl.GetString());
                }
            }
            catch (JsonException)
            {
                // Ignore malformed settings
            }
        }

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        if (!ShouldTriggerScheduledBackup(stored, displayTz, nowUtc, out string slotKey))
        {
            return;
        }

        var service = scope.ServiceProvider.GetRequiredService<AutoBackupService>();
        await service.RunBackupNowAsync(
            isManualTrigger: false,
            actorId: "system-scheduler",
            sourceIp: "127.0.0.1",
            scheduledSlotKey: slotKey,
            ct: ct);
    }
}

