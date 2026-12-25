// ============================================================================
// ファイル名 : VfsRetentionRunEntity.cs
// 機能概要   : VFS ファイル保持ポリシーの実行履歴を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// VFS ファイル保持ポリシーの各実行（定期・手動）結果サマリーを保持するエンティティです。
/// </summary>
public sealed class VfsRetentionRunEntity
{
    public string Id { get; set; } = Guid.CreateVersion7().ToString("D");

    public string PolicyId { get; set; } = string.Empty;

    public string PolicyName { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public bool IsDryRun { get; set; }

    public string Trigger { get; set; } = "Manual";

    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset CompletedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public int ScannedCount { get; set; }

    public int MatchedCount { get; set; }

    public int ProcessedCount { get; set; }

    public int SkippedCount { get; set; }

    public int ErrorCount { get; set; }

    public long ReclaimedBytes { get; set; }

    public string Status { get; set; } = "Succeeded";

    public string SummaryMessage { get; set; } = string.Empty;
}

