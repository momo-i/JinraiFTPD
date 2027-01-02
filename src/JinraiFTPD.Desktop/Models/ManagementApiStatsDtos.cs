// ============================================================================
// ファイル名 : ManagementApiStatsDtos.cs
// 機能概要   : Desktop UI 向け SCR-048 統計情報一覧および本日の統計サマリー DTO 定義
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>ダッシュボード「本日の統計サマリー」DTO。</summary>
public sealed record DesktopTodayStatsSummary(
    string DateDisplay,
    string DisplayTimeZone,
    long UploadBytes,
    long DownloadBytes,
    long TransferCount,
    long TransferErrorCount,
    long LoginSuccessCount,
    long LoginFailureCount,
    long IpBlockCount,
    long WarnErrorLogCount);

/// <summary>転送統計の期間合計サマリー DTO。</summary>
public sealed record DesktopTransferStatsSummary(
    long TotalUploadBytes,
    long TotalDownloadBytes,
    long TotalTransferCount,
    long TotalErrorCount,
    int UniqueUsers);

/// <summary>転送統計テーブル行 DTO。</summary>
public sealed record DesktopTransferStatRow(
    string Period,
    string Username,
    string GroupName,
    string Protocol,
    long DownloadBytes,
    long UploadBytes,
    long TransferCount,
    long ErrorCount);

/// <summary>GET /api/v1/stats/transfers 応答 DTO。</summary>
public sealed record DesktopTransferStatsResponse(
    string Granularity,
    string DisplayTimeZone,
    string FromDate,
    string ToDate,
    DateTimeOffset GeneratedAtUtc,
    string GeneratedAtDisplay,
    DesktopTransferStatsSummary Summary,
    IReadOnlyList<DesktopTransferStatRow> Items,
    IReadOnlyList<string> AvailableGroups);

/// <summary>アクセスログ統計サマリー DTO。</summary>
public sealed record DesktopAccessStatsSummary(
    long LoginSuccessCount,
    long LoginFailureCount,
    long IpBlockCount,
    long AclDeniedCount,
    long TotalEvents);

/// <summary>アクセスログ統計テーブル行 DTO。</summary>
public sealed record DesktopAccessStatRow(
    string Period,
    string EventType,
    string Target,
    string Component,
    long EventCount,
    long ErrorCount);

/// <summary>システムログ統計サマリー DTO。</summary>
public sealed record DesktopSystemStatsSummary(
    long TraceCount,
    long DebugCount,
    long InfoCount,
    long NoticeCount,
    long WarnCount,
    long ErrorCount,
    long FatalCount,
    long TotalEvents);

/// <summary>システムログ統計テーブル行 DTO。</summary>
public sealed record DesktopSystemStatRow(
    string Period,
    string Level,
    string Component,
    long EventCount,
    long ErrorCount);

/// <summary>GET /api/v1/stats/logs 応答 DTO。</summary>
public sealed record DesktopLogStatsResponse(
    string Granularity,
    string DisplayTimeZone,
    string FromDate,
    string ToDate,
    DateTimeOffset GeneratedAtUtc,
    string GeneratedAtDisplay,
    DesktopAccessStatsSummary AccessSummary,
    IReadOnlyList<DesktopAccessStatRow> AccessItems,
    DesktopSystemStatsSummary SystemSummary,
    IReadOnlyList<DesktopSystemStatRow> SystemItems);

