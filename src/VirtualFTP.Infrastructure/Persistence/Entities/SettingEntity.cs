// ============================================================================
// ファイル名 : SettingEntity.cs
// 機能概要   : サーバーの動的および静的システム設定の Key-Value ペアを永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Infrastructure.Persistence.Entities;

/// <summary>
/// システム設定のキー・値・世代番号および再起動要否フラグを保持するデータベースエンティティです。
/// </summary>
public sealed class SettingEntity
{
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    public long Generation { get; set; } = 1;

    public bool RequiresRestart { get; set; }
}

