// ============================================================================
// ファイル名 : ManagementApiDashboardTelemetryDtos.cs
// 機能概要   : Desktop UI 向け CPU/メモリテレメトリ・ストレージ容量・動的レイアウト DTO 定義
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-03
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>ホスト全体および JinraiFTPD (Host / Engine) の軽量テレメトリ応答 DTO。</summary>
public sealed record DesktopSystemTelemetry(
    DateTimeOffset TimestampUtc,
    int PollIntervalSeconds,
    int ProcessorCount,
    DesktopHostResourceMetrics Host,
    DesktopProcessResourceBreakdown Process);

/// <summary>ホスト OS 全体の CPU / メモリ指標 DTO。</summary>
public sealed record DesktopHostResourceMetrics(
    double CpuUsagePercent,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    double MemoryUsagePercent);

/// <summary>JinraiFTPD プロセス合算および Host / Engine 内訳 DTO。</summary>
public sealed record DesktopProcessResourceBreakdown(
    DesktopProcessResourceMetrics Combined,
    DesktopProcessResourceMetrics Host,
    DesktopEngineProcessResourceMetrics Engine);

/// <summary>単一プロセスまたは合算プロセスの CPU / メモリ指標 DTO。</summary>
public sealed record DesktopProcessResourceMetrics(
    int? Pid,
    double CpuUsagePercent,
    long MemoryBytes,
    double MemoryUsagePercentOfHost);

/// <summary>Rust エンジンプロセスの接続状態・CPU・RSS 指標 DTO。</summary>
public sealed record DesktopEngineProcessResourceMetrics(
    bool Connected,
    int? Pid,
    double CpuUsagePercent,
    long MemoryBytes,
    double MemoryUsagePercentOfHost,
    DateTimeOffset? LastReportedAtUtc);

/// <summary>物理ドライブおよび登録済み VFS マウントの容量応答 DTO。</summary>
public sealed record DesktopStorageTelemetry(
    DateTimeOffset SampledAtUtc,
    bool FromCache,
    int CacheSeconds,
    int SmbTimeoutSeconds,
    IReadOnlyList<DesktopPhysicalDriveTelemetry> PhysicalDrives,
    IReadOnlyList<DesktopVfsMountStorageTelemetry> VfsMounts);

/// <summary>重複排除済み物理ドライブ容量 DTO。</summary>
public sealed record DesktopPhysicalDriveTelemetry(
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

/// <summary>登録済み VFS マウント容量・到達可否 DTO。</summary>
public sealed record DesktopVfsMountStorageTelemetry(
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

/// <summary>ダッシュボード動的レイアウトの単一ウィジェット配置 DTO。</summary>
public sealed record DesktopDashboardLayoutWidget(
    string Id,
    bool Visible,
    int Order);

/// <summary>ダッシュボード動的レイアウト応答・更新 DTO。</summary>
public sealed record DesktopDashboardLayout(
    int SchemaVersion,
    IReadOnlyList<DesktopDashboardLayoutWidget> Widgets,
    IReadOnlyList<string>? IgnoredStorageMounts = null);

