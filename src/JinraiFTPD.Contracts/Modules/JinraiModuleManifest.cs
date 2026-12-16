// ============================================================================
// ファイル名 : JinraiModuleManifest.cs
// 機能概要   : JinraiFTPD 拡張モジュールの識別情報・メタデータ・依存関係を定義するレコード
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

namespace JinraiFTPD.Contracts.Modules;

/// <summary>
/// [JinraiModuleManifest] モジュールの一意な識別子、バージョン、カテゴリ、および依存モジュール一覧を保持する不変マニフェストです。
/// </summary>
/// <param name="Id">モジュールの一意識別子（例: <c>jinrai.storage.s3</c>）。</param>
/// <param name="Name">管理 UI 等へ表示するモジュール名。</param>
/// <param name="Version">モジュールのセマンティックバージョン（例: <c>1.0.0</c>）。</param>
/// <param name="Category">機能カテゴリ（<c>Storage</c> / <c>Auth</c> / <c>Security</c> / <c>Notification</c> / <c>System</c>）。</param>
/// <param name="Description">モジュールの概要説明。</param>
/// <param name="DefaultEnabled">設定未指定時の既定有効状態。</param>
/// <param name="Dependencies">起動前にロードが必要な依存モジュール ID 一覧（依存なしの場合は <see langword="null"/>）。</param>
public sealed record JinraiModuleManifest(
    string Id,
    string Name,
    string Version,
    string Category,
    string Description,
    bool DefaultEnabled = false,
    IReadOnlyList<string>? Dependencies = null);

