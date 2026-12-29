// ============================================================================
// ファイル名 : ManagementApiHolidayDtos.cs
// 機能概要   : 日本の祝日カレンダー管理 API (/api/v1/settings/holiday-calendar/*) 用 Desktop DTO 定義
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// カスタム休日の 1 エントリを表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopCustomHolidayEntry(string Date, string Name);

/// <summary>
/// 祝日除外日の 1 エントリを表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopExcludedHolidayEntry(string Date, string Note);

/// <summary>
/// 祝日カレンダー設定サマリー応答を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopHolidayCalendarSummary(
    bool HasOfficialCsv,
    int OfficialCsvCount,
    int? OfficialCsvMinYear,
    int? OfficialCsvMaxYear,
    DateTimeOffset? OfficialCsvImportedAtUtc,
    string? OfficialCsvSource,
    IReadOnlyList<DesktopCustomHolidayEntry> CustomHolidays,
    IReadOnlyList<DesktopExcludedHolidayEntry> ExcludedDates,
    DateTimeOffset? UpdatedAtUtc,
    string CabinetOfficeCsvUrl);

/// <summary>
/// カスタム休日・祝日除外日更新リクエストを表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopHolidayCalendarUpdateRequest(
    IReadOnlyList<DesktopCustomHolidayEntry> CustomHolidays,
    IReadOnlyList<DesktopExcludedHolidayEntry> ExcludedDates);

/// <summary>
/// CSV 取り込み・内閣府からの手動取得の結果応答を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopHolidayCalendarCsvImportResponse(
    DesktopHolidayCalendarSummary Summary,
    string DetectedEncoding,
    int ImportedCount,
    string Message);

/// <summary>
/// 年間祝日プレビュー一覧の 1 行を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopHolidayCalendarPreviewItem(
    string Date,
    string Name,
    string Source,
    bool IsHoliday);

/// <summary>
/// 年間祝日プレビュー応答を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopHolidayCalendarPreviewResponse(
    int Year,
    IReadOnlyList<DesktopHolidayCalendarPreviewItem> Items);

