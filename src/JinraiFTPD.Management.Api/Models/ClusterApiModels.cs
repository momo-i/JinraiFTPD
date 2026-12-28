// ============================================================================
// ファイル名 : ClusterApiModels.cs
// 機能概要   : クラスタ管理 API (/api/v1/cluster/*) およびノード間プロトコル API (/api/cluster/v1/*) DTO 定義
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using JinraiFTPD.Core.Security;

namespace JinraiFTPD.Management.Api.Models;

/// <summary>[ClusterStatusResponse] 自ノードのクラスタ稼働状態・構成サマリー DTO。</summary>
public sealed record ClusterStatusResponse(
    string ClusterRole,
    string ClusterNodeId,
    string ClusterNodeName,
    int ClusterSyncIntervalSeconds,
    bool ClusterPushNotificationsEnabled,
    ClusterSyncScope ClusterSyncScope,
    long SyncRevision,
    string? LastSnapshotHash,
    DateTimeOffset? LastSyncedAtUtc,
    int TotalPeerCount,
    int EnabledPeerCount,
    int HealthyPeerCount,
    int ErrorPeerCount,
    IReadOnlyList<ClusterLocalPathMapping>? LocalPathMappings = null,
    bool AutoCreateMissingVfsSubdirectories = false,
    IReadOnlyList<ClusterMissingVfsPathInfo>? MissingLocalVfsPaths = null,
    int MissingLocalVfsPathCount = 0,
    string ManagementCertSha256 = "",
    string? ManagementCertSubject = null,
    DateTimeOffset? ManagementCertNotAfterUtc = null,
    bool ManagementCertIsSelfSigned = false);

/// <summary>[ClusterConfigUpdateRequest] 自ノードのクラスタ構成更新リクエスト DTO。</summary>
public sealed record ClusterConfigUpdateRequest(
    string ClusterRole,
    string? ClusterNodeName,
    int ClusterSyncIntervalSeconds,
    bool ClusterPushNotificationsEnabled,
    ClusterSyncScope? ClusterSyncScope,
    IReadOnlyList<ClusterLocalPathMapping>? LocalPathMappings = null,
    bool? AutoCreateMissingVfsSubdirectories = null);

/// <summary>[ClusterPeerDto] 管理 API 返却用ピア情報 DTO (暗号化共有シークレット・平文シークレットは含めません)。</summary>
public sealed record ClusterPeerDto(
    Guid Id,
    string PeerNodeId,
    string Name,
    string Role,
    string EndpointBaseUrl,
    string? PinnedCertSha256,
    string SecretPrefix,
    bool IsEnabled,
    long LastSyncRevision,
    string? LastSnapshotHash,
    DateTimeOffset? LastSyncedAtUtc,
    DateTimeOffset? LastHeartbeatAtUtc,
    string LastStatus,
    string? LastErrorMessage,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>[ClusterPeerCreateRequest] ピア新規登録リクエスト DTO。</summary>
public sealed record ClusterPeerCreateRequest(
    string PeerNodeId,
    string Name,
    string Role,
    string EndpointBaseUrl,
    string? PinnedCertSha256 = null,
    string? SharedSecret = null,
    bool IsEnabled = true);

/// <summary>[ClusterPeerCreateResponse] ピア新規登録レスポンス DTO (自動生成または登録直後の 1 回限りの共有シークレットを含みます)。</summary>
public sealed record ClusterPeerCreateResponse(
    ClusterPeerDto Peer,
    string RawSharedSecret);

/// <summary>[ClusterPeerUpdateRequest] ピア設定更新リクエスト DTO (任意で共有シークレットをローテーション可能)。</summary>
public sealed record ClusterPeerUpdateRequest(
    string Name,
    string EndpointBaseUrl,
    string? PinnedCertSha256 = null,
    bool IsEnabled = true,
    string? NewSharedSecret = null,
    bool RotateSharedSecret = false);

/// <summary>[ClusterPeerUpdateResponse] ピア設定更新レスポンス DTO (ローテーション実行時のみ 1 回限り新シークレットを含みます)。</summary>
public sealed record ClusterPeerUpdateResponse(
    ClusterPeerDto Peer,
    string? RawSharedSecret = null);

/// <summary>[ClusterPeerTestResponse] ピア疎通確認 (Heartbeat) 結果 DTO。</summary>
public sealed record ClusterPeerTestResponse(
    bool Succeeded,
    string Message,
    string? RemoteNodeId = null,
    string? RemoteNodeName = null,
    string? RemoteRole = null,
    string? RemoteVersion = null,
    long? RemoteRevision = null,
    long LatencyMs = 0,
    ClusterSyncScope? RemoteSyncScope = null);

/// <summary>[ClusterSyncTriggerResponse] 手動同期または分散 Push 通知の実行結果 DTO。</summary>
public sealed record ClusterSyncTriggerResponse(
    bool Succeeded,
    string Action,
    string Status,
    string Message,
    long Revision,
    string? SnapshotHash,
    int TargetPeerCount = 0,
    int SucceededPeerCount = 0,
    int FailedPeerCount = 0);

/// <summary>[ClusterSyncLogDto] 同期・通知・疎通履歴 DTO。</summary>
public sealed record ClusterSyncLogDto(
    Guid Id,
    Guid? PeerId,
    string PeerNodeId,
    string PeerName,
    string Direction,
    string Trigger,
    long Revision,
    string? SnapshotHash,
    long PayloadBytes,
    bool Succeeded,
    string Message,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc);

/// <summary>[ClusterEncryptedEnvelope] ノード間通信で使用する AES-256-GCM 暗号化エンベロープ DTO。</summary>
public sealed record ClusterEncryptedEnvelope(
    string EnvelopeType,
    string SenderNodeId,
    long Revision,
    string? SnapshotHash,
    int SchemaVersion,
    DateTimeOffset GeneratedAtUtc,
    bool IsCompressed,
    string EncryptedPayload,
    string Nonce,
    string Tag);

/// <summary>[ClusterHeartbeatPayload] ハートビート要求/応答の暗号化ペイロード DTO。</summary>
public sealed record ClusterHeartbeatPayload(
    string NodeId,
    string NodeName,
    string Role,
    string Version,
    long Revision,
    string? SnapshotHash,
    DateTimeOffset TimestampUtc,
    ClusterSyncScope? SyncScope = null);

/// <summary>[ClusterNotifyPayload] Primary → Replica の暗号化分散通知ペイロード DTO。</summary>
public sealed record ClusterNotifyPayload(
    string EventType,
    long Revision,
    string? SnapshotHash,
    string Reason,
    DateTimeOffset OccurredAtUtc);

/// <summary>[ClusterSnapshotApiResponse] GET /api/cluster/v1/snapshot のレスポンス DTO。</summary>
public sealed record ClusterSnapshotApiResponse(
    bool UpToDate,
    long Revision,
    string? SnapshotHash,
    ClusterEncryptedEnvelope? Envelope = null,
    ClusterSyncScope? SyncScope = null);

