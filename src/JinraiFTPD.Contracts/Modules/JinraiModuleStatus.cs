// ============================================================================
// ファイル名 : JinraiModuleStatus.cs
// 機能概要   : 管理 API 等でモジュールのマニフェストと稼働状態・エラー情報をまとめて返すレコード
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Modules;

/// <summary>
/// [JinraiModuleStatus] 拡張モジュールのメタデータと現在の稼働状態を保持する不変スナップショットです。
/// </summary>
/// <param name="Manifest">対象モジュールのマニフェスト情報。</param>
/// <param name="State">現在の稼働状態。</param>
/// <param name="ErrorMessage">エラー発生時の詳細メッセージ（正常時は <see langword="null"/>）。</param>
public sealed record JinraiModuleStatus(
    JinraiModuleManifest Manifest,
    ModuleState State,
    string? ErrorMessage = null);

