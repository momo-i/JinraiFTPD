// ============================================================================
// ファイル名 : ModuleState.cs
// 機能概要   : 拡張モジュールの稼働状態（有効・無効・エラー）を表す列挙型
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Modules;

/// <summary>
/// [ModuleState] Host へ組み込まれた拡張モジュールの現在状態を表します。
/// </summary>
public enum ModuleState
{
    /// <summary>有効化され、正常に初期化・稼働している状態。</summary>
    Enabled = 0,

    /// <summary>設定により無効化されている状態。</summary>
    Disabled = 1,

    /// <summary>依存解決または起動時の初期化に失敗したエラー状態。</summary>
    Error = 2,
}

