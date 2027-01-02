// ============================================================================
// ファイル名 : DailyRollupStatEntity.cs
// 機能概要   : 日次統計ロールアップ (daily_rollup_stats) の永続化エンティティ
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// [DailyRollupStatEntity] 転送・アクセス・システムログの日次集計値を UTC 日付単位で保持するエンティティです。
/// </summary>
public sealed class DailyRollupStatEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string StatDateUtc { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public string DimensionKey { get; set; } = string.Empty;

    public string DimensionSub { get; set; } = string.Empty;

    public long UploadBytes { get; set; }

    public long DownloadBytes { get; set; }

    public long TransferCount { get; set; }

    public long ErrorCount { get; set; }

    public long EventCount { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

