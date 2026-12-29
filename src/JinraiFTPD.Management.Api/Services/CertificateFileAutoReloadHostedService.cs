// ============================================================================
// ファイル名 : CertificateFileAutoReloadHostedService.cs
// 機能概要   : 手動インポート証明書の起動時即時チェックおよび定期ファイル監視を実行するバックグラウンドサービス
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [CertificateFileAutoReloadHostedService] 起動直後の即時チェックと 1 分ごとの軽量ティックで 2 段階間隔（6 時間 / 10 分）の証明書ファイル監視を実行する HostedService です。
/// </summary>
public sealed class CertificateFileAutoReloadHostedService(
    CertificateFileAutoReloadService autoReloadService,
    CertificateFileAutoReloadOptions options,
    ILogger<CertificateFileAutoReloadHostedService> logger) : BackgroundService
{
    /// <summary>
    /// [ExecuteAsync] 起動待機後に初回チェックを 1 回実行し、以降ティックごとに自動更新検査を行います。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止用キャンセルトークン。</param>
    /// <returns>バックグラウンド処理を表すタスク。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan startupDelay = options.EffectiveStartupDelay;
        if (startupDelay > TimeSpan.Zero)
        {
            try
            {
                await Task.Delay(startupDelay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }

        if (options.RunStartupCheck)
        {
            try
            {
                await autoReloadService.RunScheduledCheckCycleAsync(isStartupCheck: true, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Startup certificate file auto-reload check failed unexpectedly.");
            }
        }

        using var timer = new PeriodicTimer(options.EffectiveTickInterval);
        while (!stoppingToken.IsCancellationRequested)
        {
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

            try
            {
                await autoReloadService.RunScheduledCheckCycleAsync(isStartupCheck: false, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Scheduled certificate file auto-reload cycle failed unexpectedly.");
            }
        }
    }
}

