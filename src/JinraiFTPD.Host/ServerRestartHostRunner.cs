// ============================================================================
// ファイル名 : ServerRestartHostRunner.cs
// 機能概要   : 内側 WebApplication のグレースフル停止・破棄・構成再読込・再起動ループおよび外側 OS サービス常駐ラッパー
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-25
// ============================================================================

using JinraiFTPD.Core.Maintenance;
using Microsoft.AspNetCore.Builder;

namespace JinraiFTPD.Host;

/// <summary>
/// [ServerRestartCycle] 起動サイクル 1 回分のホストおよびライフサイクル制御インスタンスを保持します。
/// </summary>
/// <param name="App">構築・起動済みの内側 <see cref="WebApplication"/>。</param>
/// <param name="Lifecycle">当サイクル固有の <see cref="IServerLifecycleCoordinator"/>。</param>
public sealed record ServerRestartCycle(
    WebApplication App,
    IServerLifecycleCoordinator Lifecycle);

/// <summary>
/// [ServerRestartHostRunner] OS サービスまたはコンソールプロセスを落とさずに内側 <see cref="WebApplication"/> の再起動サイクルを実行します。
/// </summary>
public static class ServerRestartHostRunner
{
    /// <summary>ポート解放直後のバインド競合を避ける既定の再起動待機時間（500ms）。</summary>
    public static readonly TimeSpan DefaultRestartDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// [RunLoopAsync] 起動サイクルを実行し、<see cref="ServerExitAction.Restart"/> 要求時のみ待機後に構成を再構築して再起動します。
    /// </summary>
    /// <param name="buildAndStartCycleAsync">サイクル番号と外部停止トークンを受け取り、起動済みホストを返すファクトリ。</param>
    /// <param name="restartDelay">停止完了から次サイクル開始までの待機時間（省略時は 500ms）。</param>
    /// <param name="maxConsecutiveStartupFailures">連続起動失敗の上限回数（既定 2 回。無限ループ防止用）。</param>
    /// <param name="logInfo">情報ログ出力コールバック（任意）。</param>
    /// <param name="logError">エラーログ出力コールバック（任意）。</param>
    /// <param name="outerStopToken">OS シグナル・SCM・systemd からの外部停止トークン。</param>
    /// <returns>プロセス終了コード（正常停止時は 0、起動失敗時は 1）。</returns>
    public static async Task<int> RunLoopAsync(
        Func<int, CancellationToken, Task<ServerRestartCycle>> buildAndStartCycleAsync,
        TimeSpan? restartDelay = null,
        int maxConsecutiveStartupFailures = 2,
        Action<string>? logInfo = null,
        Action<Exception, string>? logError = null,
        CancellationToken outerStopToken = default)
    {
        ArgumentNullException.ThrowIfNull(buildAndStartCycleAsync);

        TimeSpan effectiveDelay = restartDelay ?? DefaultRestartDelay;
        int failureLimit = Math.Max(1, maxConsecutiveStartupFailures);
        int cycle = 0;
        int consecutiveStartupFailures = 0;

        while (!outerStopToken.IsCancellationRequested)
        {
            cycle++;
            ServerRestartCycle? currentCycle = null;

            try
            {
                currentCycle = await buildAndStartCycleAsync(cycle, outerStopToken).ConfigureAwait(false);
                consecutiveStartupFailures = 0;
            }
            catch (OperationCanceledException) when (outerStopToken.IsCancellationRequested)
            {
                return 0;
            }
            catch (Exception ex)
            {
                consecutiveStartupFailures++;
                logError?.Invoke(ex, $"Host startup failed on cycle {cycle} (consecutiveFailures={consecutiveStartupFailures}/{failureLimit}).");

                // 初回起動失敗または連続失敗上限超過時は無限ループせず終了する
                if (cycle == 1 || consecutiveStartupFailures >= failureLimit)
                {
                    return 1;
                }

                try
                {
                    await Task.Delay(effectiveDelay, outerStopToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return 1;
                }

                continue;
            }

            WebApplication app = currentCycle.App;
            IServerLifecycleCoordinator lifecycle = currentCycle.Lifecycle;
            logInfo?.Invoke($"Host cycle {cycle} running (BootId={lifecycle.BootId}).");

            using CancellationTokenRegistration outerReg = outerStopToken.Register(() =>
            {
                try
                {
                    app.Lifetime.StopApplication();
                }
                catch
                {
                    // Host may already be stopping or disposed
                }
            });

            try
            {
                await app.WaitForShutdownAsync(outerStopToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (outerStopToken.IsCancellationRequested)
            {
                // Proceed to graceful stop/dispose below
            }
            finally
            {
                try
                {
                    await app.StopAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logError?.Invoke(ex, $"Error during StopAsync on cycle {cycle} (BootId={lifecycle.BootId}).");
                }

                try
                {
                    await app.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logError?.Invoke(ex, $"Error during DisposeAsync on cycle {cycle} (BootId={lifecycle.BootId}).");
                }
            }

            if (outerStopToken.IsCancellationRequested || lifecycle.RequestedExitAction != ServerExitAction.Restart)
            {
                logInfo?.Invoke($"Host cycle {cycle} exited with action={lifecycle.RequestedExitAction}; terminating host loop.");
                return 0;
            }

            logInfo?.Invoke($"Host cycle {cycle} (BootId={lifecycle.BootId}) stopped for in-process restart. Waiting {effectiveDelay.TotalMilliseconds:F0}ms before next cycle...");
            try
            {
                await Task.Delay(effectiveDelay, outerStopToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return 0;
            }
        }

        return 0;
    }
}

/// <summary>
/// [OuterServiceHostSupervisor] Windows サービス／systemd の外側 <see cref="IHost"/> 上で内側再起動ループを稼働させる常駐サービスです。
/// </summary>
/// <remarks>
/// 注意点：内側 <see cref="WebApplication"/> の再起動中は SCM / systemd へ停止通知を出さず、完全停止要求または起動失敗時のみ外側ホストを終了します。
/// </remarks>
internal sealed class OuterServiceHostSupervisor(
    Func<int, CancellationToken, Task<ServerRestartCycle>> buildAndStartCycleAsync,
    IHostApplicationLifetime outerLifetime,
    ILogger<OuterServiceHostSupervisor> logger) : BackgroundService
{
    /// <summary>ループ終了コード（サービス終了後にプロセス終了コードへ反映する）。</summary>
    public int ExitCode { get; private set; }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            ExitCode = await ServerRestartHostRunner.RunLoopAsync(
                buildAndStartCycleAsync,
                ServerRestartHostRunner.DefaultRestartDelay,
                maxConsecutiveStartupFailures: 2,
                logInfo: msg => logger.LogInformation("{Message}", msg),
                logError: (ex, msg) => logger.LogCritical(ex, "{Message}", msg),
                outerStopToken: stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            ExitCode = 0;
        }
        catch (Exception ex)
        {
            ExitCode = 1;
            logger.LogCritical(ex, "Unhandled exception in OuterServiceHostSupervisor.");
        }
        finally
        {
            outerLifetime.StopApplication();
        }
    }
}

