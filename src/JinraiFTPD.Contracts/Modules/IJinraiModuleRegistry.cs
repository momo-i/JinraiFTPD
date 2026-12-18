// ============================================================================
// ファイル名 : IJinraiModuleRegistry.cs
// 機能概要   : Host へ組み込まれた拡張モジュールの稼働状態一覧および個別状態を取得するレジストリ契約
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-18
// ============================================================================

namespace JinraiFTPD.Contracts.Modules;

/// <summary>
/// [IJinraiModuleRegistry] 組み込みモジュール全件の定義および稼働状態（<see cref="ModuleState"/>）を参照する契約インターフェースです。
/// </summary>
public interface IJinraiModuleRegistry
{
    /// <summary>
    /// [GetModules] 登録されているすべてのモジュールの稼働状態スナップショット一覧を取得します。
    /// </summary>
    /// <returns>読み込み順（または定義順）に並んだ <see cref="JinraiModuleStatus"/> の読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：管理 API（<c>GET /api/v1/modules</c>）等からスレッドセーフに参照されます。
    /// </remarks>
    IReadOnlyList<JinraiModuleStatus> GetModules();

    /// <summary>
    /// [GetModule] 指定されたモジュール ID に対応する稼働状態を取得します。
    /// </summary>
    /// <param name="moduleId">検索対象のモジュール ID。</param>
    /// <returns>該当する <see cref="JinraiModuleStatus"/>。見つからない場合は <see langword="null"/>。</returns>
    /// <remarks>
    /// 注意点：モジュール ID の比較は大文字・小文字を区別しない（OrdinalIgnoreCase）実装を推奨します。
    /// </remarks>
    JinraiModuleStatus? GetModule(string moduleId);

    /// <summary>
    /// [GetModuleInstance] 指定されたモジュール ID に対応するモジュールインスタンスを取得します（任意）。
    /// </summary>
    /// <param name="moduleId">検索対象のモジュール ID。</param>
    /// <returns>該当する <see cref="IJinraiModule"/> インスタンス。取得できない場合は <see langword="null"/>。</returns>
    /// <remarks>
    /// 注意点：設定更新時の事前検証（<see cref="IJinraiModule.ValidateSettings"/>）等に使用します。既定実装は <see langword="null"/> を返します。
    /// </remarks>
    IJinraiModule? GetModuleInstance(string moduleId) => null;
}

