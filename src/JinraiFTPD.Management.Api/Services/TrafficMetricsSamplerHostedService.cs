// ============================================================================
// ファイル名 : TrafficMetricsSamplerHostedService.cs
// 機能概要   : 1 秒間隔で ITrafficMetricsCollector.SampleOnce() を駆動するバックグラウンドホストサービス
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-25
// ============================================================================

using JinraiFTPD.Application.Telemetry;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [TrafficMetricsSamplerHostedService] <see cref="PeriodicTimer"/> を用いて 1 秒ごとに送受信トラフィックをサンプリングするホストサービスです。
/// </summary>
public sealed class TrafficMetricsSamplerHostedService(ITrafficMetricsCollector collector) : BackgroundService
{
    /// <summary>
    /// [ExecuteAsync] 起動直後に初期ベースラインを記録し、停止要求まで 1 秒間隔でサンプリングを継続します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止通知用キャンセルトークン。</param>
    /// <returns>非同期実行タスク。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        collector.SampleOnce();

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                collector.SampleOnce();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown
        }
    }
}

