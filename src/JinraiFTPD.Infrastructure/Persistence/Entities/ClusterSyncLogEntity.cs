// ============================================================================
// ファイル名 : ClusterSyncLogEntity.cs
// 機能概要   : クラスタ同期・暗号化分散通知・疎通確認履歴 (cluster_sync_logs テーブル) の EF Core エンティティ定義
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// [ClusterSyncLogEntity] ピアとの同期・Push 通知・スナップショット配信・ハートビート履歴を保持するエンティティです。
/// </summary>
public sealed class ClusterSyncLogEntity
{
    public Guid Id { get; set; }

    public Guid? PeerId { get; set; }

    public string PeerNodeId { get; set; } = string.Empty;

    public string PeerName { get; set; } = string.Empty;

    public string Direction { get; set; } = "pull_sync";

    public string Trigger { get; set; } = "manual";

    public long Revision { get; set; }

    public string? SnapshotHash { get; set; }

    public long PayloadBytes { get; set; }

    public bool Succeeded { get; set; }

    public string Message { get; set; } = string.Empty;

    public DateTimeOffset StartedAtUtc { get; set; }

    public DateTimeOffset CompletedAtUtc { get; set; }

    public ClusterPeerEntity? Peer { get; set; }
}

