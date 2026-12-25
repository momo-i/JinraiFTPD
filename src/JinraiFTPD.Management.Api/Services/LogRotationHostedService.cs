// ============================================================================
// ファイル名 : LogRotationHostedService.cs
// 機能概要   : 起動時および定期的にアクセスログ・システムログの GZip 圧縮と保持期間超過削除を実行するバックグラウンドサービス
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-25
// ============================================================================

using JinraiFTPD.Application.Telemetry;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [LogRotationHostedService] アクセスログおよびシステムログの定期メンテナンス(GZip 圧縮・保持期限削除)を実行するホステッドサービスです。
/// </summary>
public sealed class LogRotationHostedService : BackgroundService
{
    private readonly IDashboardTelemetryService _telemetry;
    private readonly ILogger<LogRotationHostedService> _logger;
    private readonly TimeSpan _interval;

    /// <summary>
    /// [LogRotationHostedService] <see cref="LogRotationHostedService"/> の新しいインスタンスを初期化します。
    /// </summary>
    /// <param name="telemetry">ログメンテナンス対象となるテレメトリサービス。</param>
    /// <param name="logger">ロガーインスタンス。</param>
    /// <param name="interval">定期実行間隔(省略時は 15 分)。</param>
    /// <remarks>
    /// 注意点：テスト用途で <paramref name="interval"/> を短縮可能です。
    /// </remarks>
    public LogRotationHostedService(
        IDashboardTelemetryService telemetry,
        ILogger<LogRotationHostedService> logger,
        TimeSpan? interval = null)
    {
        _telemetry = telemetry;
        _logger = logger;
        _interval = interval ?? TimeSpan.FromMinutes(15);
    }

    /// <summary>
    /// [ExecuteAsync] サービス起動直後および指定間隔ごとにログメンテナンスを実行します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止要求を通知するキャンセルトークン。</param>
    /// <returns>バックグラウンド監視処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：個別メンテナンス処理で例外が発生してもホストを停止させず、警告ログを記録して次の周期へ継続します。
    /// </remarks>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        RunOnceSafely();

        using var timer = new PeriodicTimer(_interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                bool ticked = await timer.WaitForNextTickAsync(stoppingToken);
                if (!ticked)
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            RunOnceSafely();
        }
    }

    /// <summary>
    /// [RunOnceSafely] ログメンテナンスを 1 回安全に実行し、圧縮・削除件数や警告を記録します。
    /// </summary>
    /// <remarks>
    /// 注意点：発生した例外は捕捉して警告ログへ出力します。
    /// </remarks>
    private void RunOnceSafely()
    {
        try
        {
            LogMaintenanceResult result = _telemetry.RunLogMaintenance();
            if (result.CompressedCount > 0 || result.DeletedCount > 0)
            {
                _logger.LogInformation(
                    "Log maintenance completed: compressed={CompressedCount}, deleted={DeletedCount}",
                    result.CompressedCount,
                    result.DeletedCount);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Periodic log maintenance failed.");
        }
    }
}

