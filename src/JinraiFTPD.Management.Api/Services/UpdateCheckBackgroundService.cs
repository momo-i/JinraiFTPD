// ============================================================================
// ファイル名 : UpdateCheckBackgroundService.cs
// 機能概要   : 起動時および設定間隔で GitHub Releases のアップデート確認を実行するバックグラウンドサービス
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

using JinraiFTPD.Core;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [UpdateCheckBackgroundService] <see cref="UpdateCheckService"/> を用いて起動後および設定間隔ごとに更新確認を行う常駐サービスです。
/// </summary>
public sealed class UpdateCheckBackgroundService(
    UpdateCheckService updateCheckService,
    ILogger<UpdateCheckBackgroundService> logger) : BackgroundService
{
    /// <summary>
    /// [ExecuteAsync] 初回遅延後にアップデート確認を行い、以降は設定された間隔で定期実行します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止要求トークン。</param>
    /// <returns>バックグラウンド監視ループタスク。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(updateCheckService.InitialStartupDelay, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan nextInterval = TimeSpan.FromHours(UpdateCheckSettings.DefaultIntervalHours);
            try
            {
                UpdateCheckSettings settings = await updateCheckService.GetCurrentSettingsAsync(stoppingToken);
                nextInterval = TimeSpan.FromHours(settings.Normalize().CheckIntervalHours);
                if (settings.Enabled)
                {
                    await updateCheckService.CheckForUpdatesAsync(isManual: false, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Periodic update check failed unexpectedly: {Message}", ex.Message);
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

