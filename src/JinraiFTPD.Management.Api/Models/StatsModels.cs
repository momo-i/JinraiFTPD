// ============================================================================
// ファイル名 : StatsModels.cs
// 機能概要   : SCR-048 統計情報一覧および SCR-010 本日の統計サマリー API DTO 定義
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

namespace JinraiFTPD.Management.Api.Models;

/// <summary>
/// [TodayStatsSummaryResponse] ダッシュボード「本日の統計サマリー」ウィジェット向け応答 DTO。
/// </summary>
public sealed record TodayStatsSummaryResponse(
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

/// <summary>
/// [TransferStatsSummaryDto] ユーザー別転送統計の期間合計サマリー。
/// </summary>
public sealed record TransferStatsSummaryDto(
    long TotalUploadBytes,
    long TotalDownloadBytes,
    long TotalTransferCount,
    long TotalErrorCount,
    int UniqueUsers);

/// <summary>
/// [TransferStatsSeriesPointDto] 期間バケット (日/月/年) 別の転送集計推移ポイント。
/// </summary>
public sealed record TransferStatsSeriesPointDto(
    string Period,
    long UploadBytes,
    long DownloadBytes,
    long TransferCount,
    long ErrorCount);

/// <summary>
/// [TransferStatRowDto] 期間・ユーザー・グループ・プロトコル別の転送統計テーブル行。
/// </summary>
public sealed record TransferStatRowDto(
    string Period,
    string Username,
    string GroupName,
    string Protocol,
    long DownloadBytes,
    long UploadBytes,
    long TransferCount,
    long ErrorCount);

/// <summary>
/// [TransferStatsResponse] GET /api/v1/stats/transfers の応答 DTO。
/// </summary>
public sealed record TransferStatsResponse(
    string Granularity,
    string DisplayTimeZone,
    string FromDate,
    string ToDate,
    DateTimeOffset GeneratedAtUtc,
    string GeneratedAtDisplay,
    TransferStatsSummaryDto Summary,
    IReadOnlyList<TransferStatsSeriesPointDto> Series,
    IReadOnlyList<TransferStatRowDto> Items,
    IReadOnlyList<string> AvailableGroups);

/// <summary>
/// [AccessStatsSummaryDto] アクセスログ統計の期間合計サマリー。
/// </summary>
public sealed record AccessStatsSummaryDto(
    long LoginSuccessCount,
    long LoginFailureCount,
    long IpBlockCount,
    long AclDeniedCount,
    long TotalEvents);

/// <summary>
/// [AccessStatsSeriesPointDto] 期間バケット別のアクセスイベント推移ポイント。
/// </summary>
public sealed record AccessStatsSeriesPointDto(
    string Period,
    long LoginSuccessCount,
    long LoginFailureCount,
    long IpBlockCount,
    long AclDeniedCount,
    long TotalEvents);

/// <summary>
/// [AccessStatRowDto] 期間・イベント種別・接続元 IP/パス・コンポーネント別の集計行。
/// </summary>
public sealed record AccessStatRowDto(
    string Period,
    string EventType,
    string Target,
    string Component,
    long EventCount,
    long ErrorCount);

/// <summary>
/// [SystemStatsSummaryDto] システムログ統計のレベル別合計サマリー。
/// </summary>
public sealed record SystemStatsSummaryDto(
    long TraceCount,
    long DebugCount,
    long InfoCount,
    long NoticeCount,
    long WarnCount,
    long ErrorCount,
    long FatalCount,
    long TotalEvents);

/// <summary>
/// [SystemStatsSeriesPointDto] 期間バケット別のログレベル件数推移ポイント。
/// </summary>
public sealed record SystemStatsSeriesPointDto(
    string Period,
    long TraceCount,
    long DebugCount,
    long InfoCount,
    long NoticeCount,
    long WarnCount,
    long ErrorCount,
    long FatalCount);

/// <summary>
/// [SystemStatRowDto] 期間・ログレベル・コンポーネント別のシステムログ集計行。
/// </summary>
public sealed record SystemStatRowDto(
    string Period,
    string Level,
    string Component,
    long EventCount,
    long ErrorCount);

/// <summary>
/// [LogStatsResponse] GET /api/v1/stats/logs の応答 DTO。
/// </summary>
public sealed record LogStatsResponse(
    string Granularity,
    string DisplayTimeZone,
    string FromDate,
    string ToDate,
    DateTimeOffset GeneratedAtUtc,
    string GeneratedAtDisplay,
    AccessStatsSummaryDto AccessSummary,
    IReadOnlyList<AccessStatsSeriesPointDto> AccessSeries,
    IReadOnlyList<AccessStatRowDto> AccessItems,
    SystemStatsSummaryDto SystemSummary,
    IReadOnlyList<SystemStatsSeriesPointDto> SystemSeries,
    IReadOnlyList<SystemStatRowDto> SystemItems);

