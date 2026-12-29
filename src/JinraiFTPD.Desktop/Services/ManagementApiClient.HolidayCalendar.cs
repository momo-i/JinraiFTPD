// ============================================================================
// ファイル名 : ManagementApiClient.HolidayCalendar.cs
// 機能概要   : 日本の祝日カレンダー設定・内閣府 CSV 取り込み/取得・クリア・年間プレビュー API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（祝日カレンダー設定領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetHolidayCalendarAsync] 現在の祝日カレンダー設定サマリーを取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取得成功時はサマリー DTO、失敗時は null。</returns>
    public Task<DesktopHolidayCalendarSummary?> GetHolidayCalendarAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopHolidayCalendarSummary>(
            HttpMethod.Get,
            "/api/v1/settings/holiday-calendar",
            ct: ct);

    /// <summary>
    /// [UpdateHolidayCalendarAsync] カスタム休日および祝日除外日一覧を更新します。
    /// </summary>
    /// <param name="req">更新リクエスト DTO。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新成功時は最新サマリー DTO、失敗時は null。</returns>
    public Task<DesktopHolidayCalendarSummary?> UpdateHolidayCalendarAsync(
        DesktopHolidayCalendarUpdateRequest req,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopHolidayCalendarSummary>(
            HttpMethod.Put,
            "/api/v1/settings/holiday-calendar",
            req,
            ct: ct);

    /// <summary>
    /// [ImportHolidayCalendarCsvAsync] 指定された <c>syukujitsu.csv</c> バイト列を Base64 経由でアップロードして取り込みます。
    /// </summary>
    /// <param name="csvBytes">CSV ファイルの生バイト列。</param>
    /// <param name="sourceLabel">取り込み元ラベル（例: <c>upload:syukujitsu.csv</c>）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取り込み成功時は結果 DTO、失敗時は null。</returns>
    public Task<DesktopHolidayCalendarCsvImportResponse?> ImportHolidayCalendarCsvAsync(
        byte[] csvBytes,
        string sourceLabel,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopHolidayCalendarCsvImportResponse>(
            HttpMethod.Post,
            "/api/v1/settings/holiday-calendar/import-csv",
            new
            {
                csvBase64 = Convert.ToBase64String(csvBytes),
                sourceLabel,
            },
            ct: ct);

    /// <summary>
    /// [FetchCabinetOfficeHolidayCsvAsync] 手動操作で内閣府公式サイトから最新 <c>syukujitsu.csv</c> を取得して取り込みます。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取得・取り込み成功時は結果 DTO、失敗時は null。</returns>
    public Task<DesktopHolidayCalendarCsvImportResponse?> FetchCabinetOfficeHolidayCsvAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopHolidayCalendarCsvImportResponse>(
            HttpMethod.Post,
            "/api/v1/settings/holiday-calendar/fetch-cao",
            ct: ct);

    /// <summary>
    /// [ClearHolidayCalendarCsvAsync] 取り込み済み内閣府 CSV をクリアし、オフライン自動計算ベースへ戻します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は最新サマリー DTO、失敗時は null。</returns>
    public Task<DesktopHolidayCalendarSummary?> ClearHolidayCalendarCsvAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopHolidayCalendarSummary>(
            HttpMethod.Delete,
            "/api/v1/settings/holiday-calendar/csv",
            ct: ct);

    /// <summary>
    /// [GetHolidayCalendarPreviewAsync] 指定年の適用済み祝日一覧プレビューを取得します。
    /// </summary>
    /// <param name="year">対象年（1980〜2099）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取得成功時はプレビュー応答 DTO、失敗時は null。</returns>
    public Task<DesktopHolidayCalendarPreviewResponse?> GetHolidayCalendarPreviewAsync(
        int year,
        CancellationToken ct = default) =>
        SendJsonAsync<DesktopHolidayCalendarPreviewResponse>(
            HttpMethod.Get,
            $"/api/v1/settings/holiday-calendar/preview?year={year}",
            ct: ct);
}

