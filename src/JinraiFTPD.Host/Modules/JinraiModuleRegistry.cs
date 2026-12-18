// ============================================================================
// ファイル名 : JinraiModuleRegistry.cs
// 機能概要   : 組み込みモジュールの登録状態・稼働ステータス・エラー情報をスレッドセーフに管理するレジストリ
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-18
// ============================================================================

using JinraiFTPD.Contracts.Modules;

namespace JinraiFTPD.Host.Modules;

/// <summary>
/// [JinraiModuleRegistry] Host へロード対象として登録された全モジュールの状態を保持するスレッドセーフレジストリです。
/// </summary>
/// <remarks>
/// 注意点：登録順序を保持しつつ、ライフサイクル実行時の状態更新（<see cref="ModuleState.Error"/> 等）をスレッドセーフに反映します。
/// </remarks>
public sealed class JinraiModuleRegistry : IJinraiModuleRegistry
{
    private readonly object _gate = new();
    private readonly List<string> _order = [];
    private readonly Dictionary<string, JinraiModuleStatus> _statuses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IJinraiModule> _instances = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// [Upsert] モジュールのマニフェストおよび初期状態を登録または更新します。
    /// </summary>
    /// <param name="status">登録または更新するモジュール状態。</param>
    public void Upsert(JinraiModuleStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        string key = NormalizeKey(status.Manifest.Id);
        lock (_gate)
        {
            if (!_statuses.ContainsKey(key))
            {
                _order.Add(key);
            }

            _statuses[key] = status;
        }
    }

    /// <summary>
    /// [UpdateState] 登録済みモジュールの状態およびエラーメッセージを更新します。
    /// </summary>
    /// <param name="moduleId">対象モジュール ID。</param>
    /// <param name="state">新しいモジュール状態。</param>
    /// <param name="errorMessage">エラー発生時の詳細メッセージ（正常時は <see langword="null"/>）。</param>
    public void UpdateState(string moduleId, ModuleState state, string? errorMessage = null)
    {
        string key = NormalizeKey(moduleId);
        lock (_gate)
        {
            if (_statuses.TryGetValue(key, out JinraiModuleStatus? existing))
            {
                _statuses[key] = existing with { State = state, ErrorMessage = errorMessage };
            }
        }
    }

    /// <summary>
    /// [GetModules] 登録済み全モジュールの状態スナップショット一覧を返します。
    /// </summary>
    /// <returns>登録順に並んだ <see cref="JinraiModuleStatus"/> の一覧。</returns>
    public IReadOnlyList<JinraiModuleStatus> GetModules()
    {
        lock (_gate)
        {
            var snapshot = new List<JinraiModuleStatus>(_order.Count);
            foreach (string key in _order)
            {
                if (_statuses.TryGetValue(key, out JinraiModuleStatus? status))
                {
                    snapshot.Add(status);
                }
            }

            return snapshot;
        }
    }

    /// <summary>
    /// [GetModule] 指定されたモジュール ID の現在の稼働状態を取得します。
    /// </summary>
    /// <param name="moduleId">検索対象のモジュール ID。</param>
    /// <returns>該当する <see cref="JinraiModuleStatus"/>。未登録の場合は <see langword="null"/>。</returns>
    public JinraiModuleStatus? GetModule(string moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            return null;
        }

        string key = NormalizeKey(moduleId);
        lock (_gate)
        {
            return _statuses.TryGetValue(key, out JinraiModuleStatus? status) ? status : null;
        }
    }

    /// <summary>
    /// [RegisterInstance] モジュールインスタンスを ID に紐づけて保持します（設定更新検証用）。
    /// </summary>
    /// <param name="module">登録対象のモジュールインスタンス。</param>
    public void RegisterInstance(IJinraiModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        if (string.IsNullOrWhiteSpace(module.Manifest.Id))
        {
            return;
        }

        string key = NormalizeKey(module.Manifest.Id);
        lock (_gate)
        {
            _instances[key] = module;
        }
    }

    /// <summary>
    /// [GetModuleInstance] 指定されたモジュール ID に対応するモジュールインスタンスを取得します。
    /// </summary>
    /// <param name="moduleId">検索対象のモジュール ID。</param>
    /// <returns>該当する <see cref="IJinraiModule"/>。未登録の場合は <see langword="null"/>。</returns>
    public IJinraiModule? GetModuleInstance(string moduleId)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            return null;
        }

        string key = NormalizeKey(moduleId);
        lock (_gate)
        {
            return _instances.TryGetValue(key, out IJinraiModule? instance) ? instance : null;
        }
    }

    /// <summary>
    /// [NormalizeKey] モジュール ID を検索用キーへ正規化します。
    /// </summary>
    /// <param name="moduleId">生のモジュール ID。</param>
    /// <returns>前後空白を除いたモジュール ID。</returns>
    private static string NormalizeKey(string moduleId) => moduleId.Trim();
}

