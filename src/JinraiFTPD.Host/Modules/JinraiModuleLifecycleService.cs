// ============================================================================
// ファイル名 : JinraiModuleLifecycleService.cs
// 機能概要   : ホスト起動時に依存順でモジュールを開始し、停止時に逆順で停止する HostedService
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

using JinraiFTPD.Contracts.Modules;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Host.Modules;

/// <summary>
/// [JinraiModuleLifecycleService] ロード済み有効モジュールの <see cref="IJinraiModule.StartAsync"/>（依存順）と
/// <see cref="IJinraiModule.StopAsync"/>（逆順）をフェイルセーフに制御するバックグラウンドホストサービスです。
/// </summary>
public sealed class JinraiModuleLifecycleService : IHostedService
{
    private readonly JinraiModuleLoadResult _loadResult;
    private readonly ILogger<JinraiModuleLifecycleService> _logger;
    private readonly List<IJinraiModule> _startedModules = [];

    /// <summary>
    /// [JinraiModuleLifecycleService] ライフサイクル管理サービスを初期化します。
    /// </summary>
    /// <param name="loadResult">トポロジカルソート済みモジュール読み込み結果。</param>
    /// <param name="logger">診断ログ出力用ロガー。</param>
    public JinraiModuleLifecycleService(
        JinraiModuleLoadResult loadResult,
        ILogger<JinraiModuleLifecycleService> logger)
    {
        _loadResult = loadResult ?? throw new ArgumentNullException(nameof(loadResult));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// [StartAsync] 有効モジュールを依存順で起動し、失敗したモジュールのみ <see cref="ModuleState.Error"/> へ隔離します。
    /// </summary>
    /// <param name="cancellationToken">起動キャンセル監視用トークン。</param>
    /// <returns>全モジュールの起動フェーズ完了を表すタスク。</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (IJinraiModule module in _loadResult.EnabledModules)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string moduleId = module.Manifest.Id.Trim();
            JinraiModuleStatus? status = _loadResult.Registry.GetModule(moduleId);
            if (status is not { State: ModuleState.Enabled })
            {
                continue;
            }

            if (JinraiModuleLoadResult.HasErroredDependency(module, _loadResult.Registry, out string? failedDep))
            {
                string depMsg = $"Dependency '{failedDep}' is not Enabled; skipping start for module '{moduleId}'.";
                _logger.LogError("{Message}", depMsg);
                _loadResult.Registry.UpdateState(moduleId, ModuleState.Error, depMsg);
                continue;
            }

            try
            {
                await module.StartAsync(cancellationToken);
                _startedModules.Add(module);
                _logger.LogInformation("Started JinraiFTPD module '{ModuleId}'.", moduleId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                string msg = $"StartAsync failed for module '{moduleId}': {ex.Message}";
                _logger.LogError(ex, "{Message}", msg);
                _loadResult.Registry.UpdateState(moduleId, ModuleState.Error, msg);
            }
        }
    }

    /// <summary>
    /// [StopAsync] 起動済みモジュールを依存の逆順で安全に停止します。
    /// </summary>
    /// <param name="cancellationToken">停止キャンセル監視用トークン。</param>
    /// <returns>全起動済みモジュールの停止完了を表すタスク。</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        for (int i = _startedModules.Count - 1; i >= 0; i--)
        {
            IJinraiModule module = _startedModules[i];
            string moduleId = module.Manifest.Id.Trim();

            try
            {
                await module.StopAsync(cancellationToken);
                _logger.LogInformation("Stopped JinraiFTPD module '{ModuleId}'.", moduleId);
            }
            catch (Exception ex)
            {
                string msg = $"StopAsync failed for module '{moduleId}': {ex.Message}";
                _logger.LogError(ex, "{Message}", msg);
                _loadResult.Registry.UpdateState(moduleId, ModuleState.Error, msg);
            }
        }

        _startedModules.Clear();
    }
}

