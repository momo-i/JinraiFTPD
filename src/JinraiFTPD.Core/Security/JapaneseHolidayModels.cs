// ============================================================================
// ファイル名 : JapaneseHolidayModels.cs
// 機能概要   : 日本の 3 層ハイブリッド祝日カレンダー基盤および接続許可時間帯祝日ポリシーの共通モデル定義
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Text.Json.Serialization;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [HolidayPolicy] 接続許可時間帯評価における祝日当日の扱い方針を定義します。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HolidayPolicy
{
    /// <summary>通常曜日として扱います (既定値・既存データ後方互換)。</summary>
    Normal = 0,

    /// <summary>祝日は終日接続を拒否します。</summary>
    DenyAllDay = 1,

    /// <summary>祝日を日曜日と同じ時間帯として扱います。</summary>
    TreatAsSunday = 2,

    /// <summary>祝日は終日接続を許可します。</summary>
    AllowAllDay = 3,
}

/// <summary>
/// [HolidaySource] 祝日判定結果の決定元レイヤーを表します。
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HolidaySource
{
    /// <summary>祝日ではありません。</summary>
    None = 0,

    /// <summary>ベース層 (オフライン自動計算・国民の祝日に関する法律準拠) による祝日。</summary>
    Auto = 1,

    /// <summary>上書き層 (内閣府 syukujitsu.csv 取り込みデータ) による祝日。</summary>
    OfficialCsv = 2,

    /// <summary>カスタム休日層 (管理者登録) による休日。</summary>
    Custom = 3,

    /// <summary>祝日除外日層 (管理者登録により通常日扱い)。</summary>
    Excluded = 4,
}

/// <summary>
/// [HolidayCalendarSettingKeys] 祝日カレンダー設定の DB 設定キー定数を定義します。
/// </summary>
public static class HolidayCalendarSettingKeys
{
    /// <summary><c>settings</c> テーブルに保存する祝日カレンダー JSON キー。</summary>
    public const string Config = "holiday.calendar";
}

/// <summary>
/// [HolidayCheckResult] 単一日付に対する祝日判定結果を表します。
/// </summary>
/// <param name="IsHoliday">祝日またはカスタム休日の場合は <see langword="true"/>。</param>
/// <param name="HolidayName">祝日名称 (非祝日の場合は <see langword="null"/>)。</param>
/// <param name="Source">判定に使用されたレイヤー。</param>
public sealed record HolidayCheckResult(
    bool IsHoliday,
    string? HolidayName,
    HolidaySource Source);

/// <summary>
/// [HolidayCalendarEntry] 年間プレビュー等で返却する祝日カレンダーエントリです。
/// </summary>
/// <param name="Date">対象日付。</param>
/// <param name="Name">祝日名称または除外メモ。</param>
/// <param name="Source">データ元レイヤー。</param>
/// <param name="IsHoliday">休日扱いの場合は <see langword="true"/>、除外日の場合は <see langword="false"/>。</param>
public sealed record HolidayCalendarEntry(
    DateOnly Date,
    string Name,
    HolidaySource Source,
    bool IsHoliday);

/// <summary>
/// [OfficialCsvHolidayEntry] 内閣府公式 <c>syukujitsu.csv</c> から取り込んだ単一祝日エントリです。
/// </summary>
/// <param name="Date"><c>yyyy-MM-dd</c> 形式の日付文字列。</param>
/// <param name="Name">祝日名称。</param>
public sealed record OfficialCsvHolidayEntry(
    string Date,
    string Name);

/// <summary>
/// [CustomHolidayEntry] 管理者が個別登録するカスタム休日エントリです。
/// </summary>
/// <param name="Date"><c>yyyy-MM-dd</c> 形式の日付文字列。</param>
/// <param name="Name">休日名称 (例: 年末年始休業)。</param>
public sealed record CustomHolidayEntry(
    string Date,
    string Name);

/// <summary>
/// [ExcludedHolidayEntry] 管理者が個別登録する祝日除外日 (通常日扱い) エントリです。
/// </summary>
/// <param name="Date"><c>yyyy-MM-dd</c> 形式の日付文字列。</param>
/// <param name="Note">除外理由やメモ (任意)。</param>
public sealed record ExcludedHolidayEntry(
    string Date,
    string Note = "");

/// <summary>
/// [HolidayCalendarData] 3 層ハイブリッド祝日カレンダーの永続化データモデルです。
/// </summary>
/// <param name="OfficialCsvHolidays">内閣府 CSV 由来の祝日一覧。</param>
/// <param name="OfficialCsvImportedAtUtc">CSV 最終取り込み日時 (UTC)。</param>
/// <param name="OfficialCsvSource">CSV 取り込みソース識別ラベル。</param>
/// <param name="CustomHolidays">カスタム休日一覧。</param>
/// <param name="ExcludedDates">祝日除外日一覧。</param>
/// <param name="UpdatedAtUtc">最終更新日時 (UTC)。</param>
public sealed record HolidayCalendarData(
    IReadOnlyList<OfficialCsvHolidayEntry> OfficialCsvHolidays,
    DateTimeOffset? OfficialCsvImportedAtUtc = null,
    string? OfficialCsvSource = null,
    IReadOnlyList<CustomHolidayEntry>? CustomHolidays = null,
    IReadOnlyList<ExcludedHolidayEntry>? ExcludedDates = null,
    DateTimeOffset? UpdatedAtUtc = null)
{
    /// <summary>空の初期祝日カレンダーデータ (ベース層オフライン自動計算のみで動作)。</summary>
    public static HolidayCalendarData Empty { get; } = new(
        OfficialCsvHolidays: [],
        OfficialCsvImportedAtUtc: null,
        OfficialCsvSource: null,
        CustomHolidays: [],
        ExcludedDates: [],
        UpdatedAtUtc: null);
}

/// <summary>
/// [IHolidayCalendarProvider] 日付単位の祝日判定および年間プレビューを提供するインターフェースです。
/// </summary>
public interface IHolidayCalendarProvider
{
    /// <summary>
    /// [CheckDate] 指定日付が祝日かどうかを 3 層優先順位で判定します。
    /// </summary>
    /// <param name="date">判定対象日付。</param>
    /// <returns>判定結果。</returns>
    HolidayCheckResult CheckDate(DateOnly date);

    /// <summary>
    /// [GetYearPreview] 指定年に適用される全祝日・カスタム休日・除外日一覧を日付昇順で取得します。
    /// </summary>
    /// <param name="year">対象西暦年。</param>
    /// <returns>適用済みエントリ一覧。</returns>
    IReadOnlyList<HolidayCalendarEntry> GetYearPreview(int year);

    /// <summary>
    /// [GetCurrentData] 現在の祝日カレンダー永続化データスナップショットを取得します。
    /// </summary>
    /// <returns>現在のカレンダーデータ。</returns>
    HolidayCalendarData GetCurrentData();
}

