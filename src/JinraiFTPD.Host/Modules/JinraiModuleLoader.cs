// ============================================================================
// ファイル名 : JinraiModuleLoader.cs
// 機能概要   : 設定読み込み・トポロジカルソート依存解決・障害隔離・DI/エンドポイント登録を行うモジュールローダー
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-18
// ============================================================================

using JinraiFTPD.Contracts.Modules;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Host.Modules;

/// <summary>
/// [JinraiModuleLoadResult] モジュール読み込み結果（レジストリおよび依存順に解決された有効モジュール一覧）を保持します。
/// </summary>
public sealed class JinraiModuleLoadResult
{
    private readonly JinraiModuleRegistry _registry;
    private readonly IReadOnlyList<IJinraiModule> _enabledModules;

    /// <summary>
    /// [JinraiModuleLoadResult] 読み込み結果を初期化します。
    /// </summary>
    /// <param name="registry">全モジュールの状態レジストリ。</param>
    /// <param name="enabledModules">依存順に並んだ有効モジュール一覧。</param>
    public JinraiModuleLoadResult(
        JinraiModuleRegistry registry,
        IReadOnlyList<IJinraiModule> enabledModules)
    {
        _registry = registry;
        _enabledModules = enabledModules;
    }

    /// <summary>モジュール状態レジストリを取得します。</summary>
    public JinraiModuleRegistry Registry => _registry;

    /// <summary>DI 登録を完了した依存順の有効モジュール一覧を取得します。</summary>
    public IReadOnlyList<IJinraiModule> EnabledModules => _enabledModules;

    /// <summary>
    /// [MapAllEndpoints] 有効な全モジュールに対して依存順で <see cref="IJinraiModule.MapEndpoints"/> を呼び出します。
    /// </summary>
    /// <param name="endpoints">ASP.NET Core のエンドポイントルートビルダー。</param>
    /// <param name="logger">診断ログ出力用ロガー（任意）。</param>
    /// <remarks>
    /// 注意点：個別モジュールで例外が発生した場合は <see cref="ModuleState.Error"/> へ隔離し、他モジュールおよびホスト起動を妨げません。
    /// </remarks>
    public void MapAllEndpoints(IEndpointRouteBuilder endpoints, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        foreach (IJinraiModule module in _enabledModules)
        {
            string moduleId = module.Manifest.Id.Trim();
            JinraiModuleStatus? currentStatus = _registry.GetModule(moduleId);
            if (currentStatus is not { State: ModuleState.Enabled })
            {
                continue;
            }

            if (HasErroredDependency(module, _registry, out string? failedDep))
            {
                string msg = $"Dependency '{failedDep}' is in Error state; skipping endpoint mapping for '{moduleId}'.";
                logger?.LogError("{Message}", msg);
                _registry.UpdateState(moduleId, ModuleState.Error, msg);
                continue;
            }

            try
            {
                module.MapEndpoints(endpoints);
            }
            catch (Exception ex)
            {
                string msg = $"MapEndpoints failed for module '{moduleId}': {ex.Message}";
                logger?.LogError(ex, "{Message}", msg);
                _registry.UpdateState(moduleId, ModuleState.Error, msg);
            }
        }
    }

    internal static bool HasErroredDependency(
        IJinraiModule module,
        IJinraiModuleRegistry registry,
        out string? failedDependencyId)
    {
        if (module.Manifest.Dependencies is { Count: > 0 } deps)
        {
            foreach (string rawDep in deps)
            {
                string depId = rawDep.Trim();
                JinraiModuleStatus? depStatus = registry.GetModule(depId);
                if (depStatus is not { State: ModuleState.Enabled })
                {
                    failedDependencyId = depId;
                    return true;
                }
            }
        }

        failedDependencyId = null;
        return false;
    }
}

/// <summary>
/// [JinraiModuleLoader] 設定ファイルに基づき組み込み <see cref="IJinraiModule"/> 群の有効判定・依存解決・DI 構成を行います。
/// </summary>
public static class JinraiModuleLoader
{
    /// <summary>
    /// [LoadAndConfigure] モジュール設定を読み込み、トポロジカルソート順で有効モジュールの <see cref="IJinraiModule.ConfigureServices"/> を実行します。
    /// </summary>
    /// <param name="modules">ホストへ組み込まれた全 <see cref="IJinraiModule"/> インスタンス。</param>
    /// <param name="services">DI サービスコレクション。</param>
    /// <param name="configuration">ホスト構成ルート（<c>Modules:&lt;ModuleId&gt;:Enabled</c> / <c>Settings</c> を参照）。</param>
    /// <param name="logger">起動診断用ロガー（任意）。</param>
    /// <returns>状態レジストリと有効モジュール一覧を保持する <see cref="JinraiModuleLoadResult"/>。</returns>
    /// <remarks>
    /// 注意点：ID 重複・循環依存・欠落依存・無効依存・DI 登録例外は該当モジュールのみ <see cref="ModuleState.Error"/> として隔離します。
    /// </remarks>
    public static JinraiModuleLoadResult LoadAndConfigure(
        IEnumerable<IJinraiModule> modules,
        IServiceCollection services,
        IConfiguration configuration,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var registry = new JinraiModuleRegistry();
        var candidates = new Dictionary<string, IJinraiModule>(StringComparer.OrdinalIgnoreCase);
        var duplicateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidateOrder = new List<string>();
        int invalidCounter = 0;

        foreach (IJinraiModule? module in modules)
        {
            if (module is null)
            {
                continue;
            }

            string id = module.Manifest.Id?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id))
            {
                invalidCounter++;
                string syntheticId = $"<invalid-{invalidCounter}>";
                const string errMsg = "Module manifest Id must not be empty.";
                logger?.LogError("{Message}", errMsg);
                registry.Upsert(new JinraiModuleStatus(
                    module.Manifest with { Id = syntheticId },
                    ModuleState.Error,
                    errMsg));
                continue;
            }

            if (registry.GetModule(id) is not null)
            {
                duplicateIds.Add(id);
                candidates.Remove(id);
                string errMsg = $"Duplicate module ID '{id}' detected. Both conflicting definitions are isolated.";
                logger?.LogError("{Message}", errMsg);
                registry.UpdateState(id, ModuleState.Error, errMsg);
                continue;
            }

            registry.RegisterInstance(module);

            bool isEnabled = ResolveModuleEnabled(module.Manifest, id, configuration);
            if (!isEnabled)
            {
                registry.Upsert(new JinraiModuleStatus(module.Manifest, ModuleState.Disabled));
                continue;
            }

            registry.Upsert(new JinraiModuleStatus(module.Manifest, ModuleState.Enabled));
            candidates[id] = module;
            candidateOrder.Add(id);
        }

        // 無効・欠落・エラー依存を固定点反復で隔離（連鎖依存も含む）
        bool changed;
        do
        {
            changed = false;
            foreach (string id in candidateOrder.Where(candidates.ContainsKey).ToList())
            {
                IJinraiModule module = candidates[id];
                if (module.Manifest.Dependencies is not { Count: > 0 } deps)
                {
                    continue;
                }

                foreach (string rawDep in deps)
                {
                    string depId = rawDep?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(depId))
                    {
                        continue;
                    }

                    if (string.Equals(depId, id, StringComparison.OrdinalIgnoreCase))
                    {
                        string cycleMsg = $"Self-dependency detected for module '{id}'.";
                        logger?.LogError("{Message}", cycleMsg);
                        registry.UpdateState(id, ModuleState.Error, cycleMsg);
                        candidates.Remove(id);
                        changed = true;
                        break;
                    }

                    JinraiModuleStatus? depStatus = registry.GetModule(depId);
                    if (depStatus is null)
                    {
                        string msg = $"Module '{id}' depends on missing module '{depId}'.";
                        logger?.LogError("{Message}", msg);
                        registry.UpdateState(id, ModuleState.Error, msg);
                        candidates.Remove(id);
                        changed = true;
                        break;
                    }

                    if (depStatus.State == ModuleState.Disabled)
                    {
                        string msg = $"Module '{id}' depends on disabled module '{depId}'.";
                        logger?.LogError("{Message}", msg);
                        registry.UpdateState(id, ModuleState.Error, msg);
                        candidates.Remove(id);
                        changed = true;
                        break;
                    }

                    if (depStatus.State == ModuleState.Error || duplicateIds.Contains(depId) || !candidates.ContainsKey(depId))
                    {
                        string msg = $"Module '{id}' cannot load because dependency '{depId}' is in Error state.";
                        logger?.LogError("{Message}", msg);
                        registry.UpdateState(id, ModuleState.Error, msg);
                        candidates.Remove(id);
                        changed = true;
                        break;
                    }
                }
            }
        }
        while (changed);

        // Kahn のアルゴリズムで依存先から順（トポロジカル順）に並べる
        IReadOnlyList<IJinraiModule> sortedModules = TopologicalSort(
            candidateOrder.Where(candidates.ContainsKey).ToList(),
            candidates,
            registry,
            logger);

        var configuredModules = new List<IJinraiModule>(sortedModules.Count);
        foreach (IJinraiModule module in sortedModules)
        {
            string id = module.Manifest.Id.Trim();
            if (JinraiModuleLoadResult.HasErroredDependency(module, registry, out string? failedDep))
            {
                string msg = $"Dependency '{failedDep}' failed during initialization; isolating module '{id}'.";
                logger?.LogError("{Message}", msg);
                registry.UpdateState(id, ModuleState.Error, msg);
                continue;
            }

            try
            {
                IConfigurationSection settingsSection = configuration.GetSection($"Modules:{id}:Settings");
                module.ConfigureServices(services, settingsSection);
                configuredModules.Add(module);
                logger?.LogInformation("Configured JinraiFTPD module '{ModuleId}' (v{Version}).", id, module.Manifest.Version);
            }
            catch (Exception ex)
            {
                string msg = $"ConfigureServices failed for module '{id}': {ex.Message}";
                logger?.LogError(ex, "{Message}", msg);
                registry.UpdateState(id, ModuleState.Error, msg);
            }
        }

        return new JinraiModuleLoadResult(registry, configuredModules);
    }

    /// <summary>
    /// [ResolveModuleEnabled] 設定上の <c>Modules:&lt;Id&gt;:Enabled</c> または既定値からモジュール有効性を解決します。
    /// </summary>
    /// <param name="manifest">対象モジュールのマニフェスト。</param>
    /// <param name="normalizedId">正規化済みモジュール ID。</param>
    /// <param name="configuration">構成ルート。</param>
    /// <returns>有効な場合は <see langword="true"/>。</returns>
    private static bool ResolveModuleEnabled(
        JinraiModuleManifest manifest,
        string normalizedId,
        IConfiguration configuration)
    {
        string? rawEnabled = configuration[$"Modules:{normalizedId}:Enabled"];
        if (bool.TryParse(rawEnabled, out bool parsedEnabled))
        {
            return parsedEnabled;
        }

        return manifest.DefaultEnabled;
    }

    /// <summary>
    /// [TopologicalSort] 有効モジュール群を依存先から順に整列し、循環依存に含まれるモジュールを <see cref="ModuleState.Error"/> として隔離します。
    /// </summary>
    /// <param name="activeIds">登録順の有効モジュール ID 一覧。</param>
    /// <param name="candidates">有効モジュールマップ。</param>
    /// <param name="registry">状態レジストリ。</param>
    /// <param name="logger">診断ロガー。</param>
    /// <returns>循環依存を除外したトポロジカルソート済みモジュール一覧。</returns>
    private static IReadOnlyList<IJinraiModule> TopologicalSort(
        IReadOnlyList<string> activeIds,
        IReadOnlyDictionary<string, IJinraiModule> candidates,
        JinraiModuleRegistry registry,
        ILogger? logger)
    {
        if (activeIds.Count == 0)
        {
            return [];
        }

        var orderIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var inDegree = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < activeIds.Count; i++)
        {
            string id = activeIds[i];
            orderIndex[id] = i;
            inDegree[id] = 0;
            dependents[id] = [];
        }

        foreach (string id in activeIds)
        {
            IJinraiModule module = candidates[id];
            if (module.Manifest.Dependencies is not { Count: > 0 } deps)
            {
                continue;
            }

            var seenDeps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string rawDep in deps)
            {
                string depId = rawDep?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(depId) || !seenDeps.Add(depId))
                {
                    continue;
                }

                if (candidates.ContainsKey(depId))
                {
                    dependents[depId].Add(id);
                    inDegree[id]++;
                }
            }
        }

        var readyQueue = new PriorityQueue<string, int>();
        foreach (string id in activeIds)
        {
            if (inDegree[id] == 0)
            {
                readyQueue.Enqueue(id, orderIndex[id]);
            }
        }

        var sorted = new List<IJinraiModule>(activeIds.Count);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (readyQueue.Count > 0)
        {
            string currentId = readyQueue.Dequeue();
            visited.Add(currentId);
            sorted.Add(candidates[currentId]);

            foreach (string nextId in dependents[currentId])
            {
                inDegree[nextId]--;
                if (inDegree[nextId] == 0)
                {
                    readyQueue.Enqueue(nextId, orderIndex[nextId]);
                }
            }
        }

        foreach (string id in activeIds)
        {
            if (!visited.Contains(id))
            {
                string cycleMsg = $"Circular dependency detected involving module '{id}'.";
                logger?.LogError("{Message}", cycleMsg);
                registry.UpdateState(id, ModuleState.Error, cycleMsg);
            }
        }

        return sorted;
    }
}

