// ============================================================================
// ファイル名 : HolidayCalendarApiModels.cs
// 機能概要   : 日本の祝日カレンダー管理 API (/api/v1/settings/holiday-calendar/*) の DTO 定義
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using JinraiFTPD.Core.Security;

namespace JinraiFTPD.Management.Api.Models;

/// <summary>
/// [HolidayCalendarSummaryDto] 現在の祝日カレンダー設定サマリー応答 DTO。
/// </summary>
public sealed record HolidayCalendarSummaryDto(
    bool HasOfficialCsv,
    int OfficialCsvCount,
    int? OfficialCsvMinYear,
    int? OfficialCsvMaxYear,
    DateTimeOffset? OfficialCsvImportedAtUtc,
    string? OfficialCsvSource,
    IReadOnlyList<CustomHolidayEntry> CustomHolidays,
    IReadOnlyList<ExcludedHolidayEntry> ExcludedDates,
    DateTimeOffset? UpdatedAtUtc,
    string CabinetOfficeCsvUrl);

/// <summary>
/// [HolidayCalendarUpdateRequest] カスタム休日・祝日除外日一覧の更新リクエスト DTO。
/// </summary>
public sealed record HolidayCalendarUpdateRequest(
    IReadOnlyList<CustomHolidayEntry>? CustomHolidays = null,
    IReadOnlyList<ExcludedHolidayEntry>? ExcludedDates = null);

/// <summary>
/// [HolidayCalendarCsvImportRequest] JSON 経由での <c>syukujitsu.csv</c> 取り込みリクエスト DTO。
/// </summary>
public sealed record HolidayCalendarCsvImportRequest(
    string? CsvContent = null,
    string? CsvBase64 = null,
    string? SourceLabel = null);

/// <summary>
/// [HolidayCalendarPreviewItemDto] 指定年の適用済み祝日一覧の各行 DTO。
/// </summary>
public sealed record HolidayCalendarPreviewItemDto(
    string Date,
    string Name,
    HolidaySource Source,
    bool IsHoliday);

/// <summary>
/// [HolidayCalendarPreviewResponse] 指定年の適用済み祝日一覧プレビュー応答 DTO。
/// </summary>
public sealed record HolidayCalendarPreviewResponse(
    int Year,
    IReadOnlyList<HolidayCalendarPreviewItemDto> Items);

/// <summary>
/// [HolidayCalendarCsvImportResponse] CSV 取り込み・内閣府取得の結果応答 DTO。
/// </summary>
public sealed record HolidayCalendarCsvImportResponse(
    HolidayCalendarSummaryDto Summary,
    string DetectedEncoding,
    int ImportedCount,
    string Message);

