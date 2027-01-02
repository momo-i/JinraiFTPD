// ============================================================================
// ファイル名 : DashboardTelemetryModels.cs
// 機能概要   : ダッシュボードの CPU/メモリテレメトリ・ストレージ容量・動的レイアウト API DTO 定義
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-03
// ============================================================================

namespace JinraiFTPD.Management.Api.Models;

/// <summary>
/// [SystemTelemetryResponse] ホスト全体および JinraiFTPD プロセス (Host / Engine) の軽量テレメトリ応答。
/// </summary>
public sealed record SystemTelemetryResponse(
    DateTimeOffset TimestampUtc,
    int PollIntervalSeconds,
    int ProcessorCount,
    HostResourceMetricsDto Host,
    ProcessResourceBreakdownDto Process);

/// <summary>
/// [HostResourceMetricsDto] ホスト OS 全体の CPU 使用率およびメモリ使用状況。
/// </summary>
public sealed record HostResourceMetricsDto(
    double CpuUsagePercent,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    double MemoryUsagePercent);

/// <summary>
/// [ProcessResourceBreakdownDto] JinraiFTPD サーバープロセス全体の合算値および C# Host / Rust Engine の内訳。
/// </summary>
public sealed record ProcessResourceBreakdownDto(
    ProcessResourceMetricsDto Combined,
    ProcessResourceMetricsDto Host,
    EngineProcessResourceMetricsDto Engine);

/// <summary>
/// [ProcessResourceMetricsDto] 単一プロセスまたは合算プロセスの CPU・メモリ指標。
/// </summary>
public sealed record ProcessResourceMetricsDto(
    int? Pid,
    double CpuUsagePercent,
    long MemoryBytes,
    double MemoryUsagePercentOfHost);

/// <summary>
/// [EngineProcessResourceMetricsDto] Rust エンジンプロセスの接続状態・CPU・RSS メモリ指標。
/// </summary>
public sealed record EngineProcessResourceMetricsDto(
    bool Connected,
    int? Pid,
    double CpuUsagePercent,
    long MemoryBytes,
    double MemoryUsagePercentOfHost,
    DateTimeOffset? LastReportedAtUtc);

/// <summary>
/// [StorageTelemetryResponse] 物理ドライブおよび登録済み VFS マウントの容量・到達可否応答。
/// </summary>
public sealed record StorageTelemetryResponse(
    DateTimeOffset SampledAtUtc,
    bool FromCache,
    int CacheSeconds,
    int SmbTimeoutSeconds,
    IReadOnlyList<PhysicalDriveTelemetryDto> PhysicalDrives,
    IReadOnlyList<VfsMountStorageTelemetryDto> VfsMounts);

/// <summary>
/// [PhysicalDriveTelemetryDto] 重複排除済み物理ドライブの容量スナップショット。
/// </summary>
public sealed record PhysicalDriveTelemetryDto(
    string DriveKey,
    string Label,
    string FileSystem,
    string DriveType,
    long TotalBytes,
    long UsedBytes,
    long FreeBytes,
    double UsagePercent,
    bool Reachable,
    string Status,
    string? ErrorCode = null);

/// <summary>
/// [VfsMountStorageTelemetryDto] 登録済み VFS マウント (Local / SMB・UNC) の容量・到達可否スナップショット。
/// </summary>
public sealed record VfsMountStorageTelemetryDto(
    Guid MountId,
    string VirtualPath,
    string ProviderType,
    string StorageKind,
    string TargetDisplay,
    long? TotalBytes,
    long? UsedBytes,
    long? FreeBytes,
    double? UsagePercent,
    bool Reachable,
    string Status,
    string? ErrorCode = null,
    string? ErrorMessage = null);

/// <summary>
/// [DashboardLayoutWidgetDto] ダッシュボード上の単一ウィジェット配置定義。
/// </summary>
public sealed record DashboardLayoutWidgetDto(
    string Id,
    bool Visible,
    int Order);

/// <summary>
/// [DashboardLayoutDto] ダッシュボード動的レイアウトの永続化スキーマ応答。
/// </summary>
public sealed record DashboardLayoutDto(
    int SchemaVersion,
    IReadOnlyList<DashboardLayoutWidgetDto> Widgets,
    IReadOnlyList<string>? IgnoredStorageMounts = null);

/// <summary>
/// [DashboardLayoutUpdateRequest] ダッシュボード動的レイアウト更新リクエスト。
/// </summary>
public sealed record DashboardLayoutUpdateRequest(
    int? SchemaVersion,
    IReadOnlyList<DashboardLayoutWidgetDto>? Widgets,
    IReadOnlyList<string>? IgnoredStorageMounts = null);
