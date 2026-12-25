// ============================================================================
// ファイル名 : VfsRetentionBackgroundService.cs
// 機能概要   : 有効なアーカイブ系 VFS 保持ポリシーを定期実行するバックグラウンドサービス（削除ポリシーは絶対に自動実行しない）
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

using JinraiFTPD.Core;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [VfsRetentionBackgroundService] 設定された間隔で有効なアーカイブ系ポリシーのみを定期実行します。
/// </summary>
public sealed class VfsRetentionBackgroundService(
    VfsRetentionService retentionService,
    ILogger<VfsRetentionBackgroundService> logger) : BackgroundService
{
    /// <summary>
    /// [ExecuteAsync] 初回遅延後にスケジュール監視ループを開始し、キャンセル要求時に例外を漏らさず終了します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止要求トークン。</param>
    /// <returns>バックグラウンド監視ループタスク。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(retentionService.InitialStartupDelay, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan nextInterval = TimeSpan.FromMinutes(VfsRetentionSchedulerSettings.DefaultIntervalMinutes);
            try
            {
                var settings = await retentionService.GetSettingsAsync(stoppingToken);
                int clampedMinutes = settings.CheckIntervalMinutes is >= VfsRetentionSchedulerSettings.MinIntervalMinutes and <= VfsRetentionSchedulerSettings.MaxIntervalMinutes
                    ? settings.CheckIntervalMinutes
                    : VfsRetentionSchedulerSettings.DefaultIntervalMinutes;
                nextInterval = TimeSpan.FromMinutes(clampedMinutes);

                if (settings.SchedulerEnabled)
                {
                    await retentionService.RunAllArchivePoliciesAsync(
                        isDryRun: false,
                        trigger: VfsRetentionTriggers.Scheduled,
                        actorId: "system:retention-scheduler",
                        sourceIp: "127.0.0.1",
                        ct: stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Periodic VFS retention archive run failed: {Message}", ex.Message);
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

