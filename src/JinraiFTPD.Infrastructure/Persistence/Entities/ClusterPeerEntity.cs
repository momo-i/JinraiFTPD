// ============================================================================
// ファイル名 : ClusterPeerEntity.cs
// 機能概要   : クラスタピアノード (cluster_peers テーブル) の EF Core エンティティ定義
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// [ClusterPeerEntity] サーバー間設定同期の相手先ピアノード情報を保持します (共有シークレットは AES-256-GCM 暗号化保存)。
/// </summary>
public sealed class ClusterPeerEntity
{
    public Guid Id { get; set; }

    public string PeerNodeId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Role { get; set; } = "replica";

    public string EndpointBaseUrl { get; set; } = string.Empty;

    public string? PinnedCertSha256 { get; set; }

    public string EncryptedSharedSecret { get; set; } = string.Empty;

    public string SecretPrefix { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public long LastSyncRevision { get; set; }

    public string? LastSnapshotHash { get; set; }

    public DateTimeOffset? LastSyncedAtUtc { get; set; }

    public DateTimeOffset? LastHeartbeatAtUtc { get; set; }

    public string LastStatus { get; set; } = "unknown";

    public string? LastErrorMessage { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    public List<ClusterSyncLogEntity> SyncLogs { get; set; } = [];
}

