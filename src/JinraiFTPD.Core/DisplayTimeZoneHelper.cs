// =============================================================================
// ファイル名 : DisplayTimeZoneHelper.cs
// 概要       : UI 表示用タイムゾーンの検証・解決・時刻フォーマットを行う共通ヘルパー
// 作成者     : momo-i
// 更新日     : 2027-01-02
// =============================================================================
using System.Globalization;

namespace JinraiFTPD.Core;

/// <summary>
/// [DisplayTimeZonePreset] 管理 UI で選択可能な表示タイムゾーンプリセットを表します。
/// </summary>
/// <param name="Id">設定値として保存されるタイムゾーン識別子（auto / UTC / IANA ID）</param>
/// <param name="Label">UI ドロップダウンに表示するラベル</param>
public sealed record DisplayTimeZonePreset(string Id, string Label);

/// <summary>
/// [DisplayTimeZoneHelper] UTC 永続化値を UI 表示専用の指定タイムゾーンへ変換・検証するユーティリティです。
/// </summary>
public static class DisplayTimeZoneHelper
{
    /// <summary>クライアント OS / ブラウザのローカルタイムゾーンを使用する識別子。</summary>
    public const string Auto = "auto";

    /// <summary>協定世界時を表す識別子。</summary>
    public const string Utc = "UTC";

    /// <summary>UI で選択候補として提示する標準タイムゾーンプリセット一覧（auto / UTC + 世界主要 IANA 34 件）。</summary>
    public static IReadOnlyList<DisplayTimeZonePreset> Presets { get; } =
    [
        new(Auto, "auto (クライアントOS / ブラウザ自動)"),
        new(Utc, "UTC (協定世界時)"),
        // アジア・オセアニア (13)
        new("Asia/Tokyo", "Asia/Tokyo (JST / UTC+09:00)"),
        new("Asia/Seoul", "Asia/Seoul (KST / UTC+09:00)"),
        new("Asia/Shanghai", "Asia/Shanghai (CST / UTC+08:00)"),
        new("Asia/Taipei", "Asia/Taipei (CST / UTC+08:00)"),
        new("Asia/Hong_Kong", "Asia/Hong_Kong (HKT / UTC+08:00)"),
        new("Asia/Singapore", "Asia/Singapore (SGT / UTC+08:00)"),
        new("Asia/Bangkok", "Asia/Bangkok (ICT / UTC+07:00)"),
        new("Asia/Jakarta", "Asia/Jakarta (WIB / UTC+07:00)"),
        new("Asia/Kolkata", "Asia/Kolkata (IST / UTC+05:30)"),
        new("Asia/Dubai", "Asia/Dubai (GST / UTC+04:00)"),
        new("Australia/Sydney", "Australia/Sydney (AEST / AEDT)"),
        new("Australia/Perth", "Australia/Perth (AWST / UTC+08:00)"),
        new("Pacific/Auckland", "Pacific/Auckland (NZST / NZDT)"),
        // ヨーロッパ (11)
        new("Europe/London", "Europe/London (GMT / BST)"),
        new("Europe/Dublin", "Europe/Dublin (GMT / IST)"),
        new("Europe/Paris", "Europe/Paris (CET / CEST)"),
        new("Europe/Berlin", "Europe/Berlin (CET / CEST)"),
        new("Europe/Amsterdam", "Europe/Amsterdam (CET / CEST)"),
        new("Europe/Zurich", "Europe/Zurich (CET / CEST)"),
        new("Europe/Madrid", "Europe/Madrid (CET / CEST)"),
        new("Europe/Rome", "Europe/Rome (CET / CEST)"),
        new("Europe/Stockholm", "Europe/Stockholm (CET / CEST)"),
        new("Europe/Helsinki", "Europe/Helsinki (EET / EEST)"),
        new("Europe/Moscow", "Europe/Moscow (MSK / UTC+03:00)"),
        // 北米・中南米 (8)
        new("America/New_York", "America/New_York (EST / EDT)"),
        new("America/Chicago", "America/Chicago (CST / CDT)"),
        new("America/Denver", "America/Denver (MST / MDT)"),
        new("America/Los_Angeles", "America/Los_Angeles (PST / PDT)"),
        new("America/Toronto", "America/Toronto (EST / EDT)"),
        new("America/Vancouver", "America/Vancouver (PST / PDT)"),
        new("America/Sao_Paulo", "America/Sao_Paulo (BRT / UTC-03:00)"),
        new("America/Mexico_City", "America/Mexico_City (CST / UTC-06:00)"),
        // アフリカ (2)
        new("Africa/Johannesburg", "Africa/Johannesburg (SAST / UTC+02:00)"),
        new("Africa/Cairo", "Africa/Cairo (EET / EEST)"),
    ];

    /// <summary>
    /// [IsValid] 指定されたタイムゾーン設定値が "auto"、"UTC"、または有効なタイムゾーン ID であるかを判定します。
    /// </summary>
    /// <param name="timeZoneId">検証対象のタイムゾーン文字列</param>
    /// <returns>有効な場合は true、それ以外は false</returns>
    public static bool IsValid(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return false;

        string trimmed = timeZoneId.Trim();
        if (string.Equals(trimmed, Auto, StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(trimmed, Utc, StringComparison.OrdinalIgnoreCase))
            return true;

        return TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out _);
    }

    /// <summary>
    /// [Normalize] タイムゾーン設定文字列を正規化します（無効または空文字の場合は "auto" を返します）。
    /// </summary>
    /// <param name="timeZoneId">正規化対象のタイムゾーン文字列</param>
    /// <returns>正規化後のタイムゾーン識別子</returns>
    public static string Normalize(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
            return Auto;

        string trimmed = timeZoneId.Trim();
        if (string.Equals(trimmed, Auto, StringComparison.OrdinalIgnoreCase))
            return Auto;
        if (string.Equals(trimmed, Utc, StringComparison.OrdinalIgnoreCase))
            return Utc;

        return TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out _)
            ? trimmed
            : Auto;
    }

    /// <summary>
    /// [ResolveTimeZone] 指定された設定値に対応する <see cref="TimeZoneInfo"/> を解決します。
    /// </summary>
    /// <param name="timeZoneId">設定値（auto / UTC / IANA ID）</param>
    /// <returns>解決された <see cref="TimeZoneInfo"/> インスタンス</returns>
    public static TimeZoneInfo ResolveTimeZone(string? timeZoneId)
    {
        string normalized = Normalize(timeZoneId);
        if (string.Equals(normalized, Auto, StringComparison.OrdinalIgnoreCase))
            return TimeZoneInfo.Local;
        if (string.Equals(normalized, Utc, StringComparison.OrdinalIgnoreCase))
            return TimeZoneInfo.Utc;

        return TimeZoneInfo.TryFindSystemTimeZoneById(normalized, out TimeZoneInfo? tz)
            ? tz
            : TimeZoneInfo.Local;
    }

    /// <summary>
    /// [FormatTimestamp] UTC の <see cref="DateTimeOffset"/> を指定タイムゾーンでフォーマットします。
    /// </summary>
    /// <param name="timestamp">変換対象の日時</param>
    /// <param name="timeZoneId">表示タイムゾーン識別子</param>
    /// <param name="format">出力書式文字列（既定: yyyy/MM/dd HH:mm:ss）</param>
    /// <returns>変換・フォーマット済みの日時文字列</returns>
    public static string FormatTimestamp(DateTimeOffset timestamp, string? timeZoneId, string format = "yyyy/MM/dd HH:mm:ss")
    {
        TimeZoneInfo tz = ResolveTimeZone(timeZoneId);
        DateTimeOffset converted = TimeZoneInfo.ConvertTime(timestamp, tz);
        return converted.ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// [FormatTimestampOrFallback] Null 許容の日時を指定タイムゾーンでフォーマットし、Null の場合は代替文字列を返します。
    /// </summary>
    /// <param name="timestamp">変換対象の日時（Null 許容）</param>
    /// <param name="timeZoneId">表示タイムゾーン識別子</param>
    /// <param name="fallback">Null 時に返す代替文字列</param>
    /// <param name="format">出力書式文字列（既定: yyyy/MM/dd HH:mm:ss）</param>
    /// <returns>変換・フォーマット済みの日時文字列、または代替文字列</returns>
    public static string FormatTimestampOrFallback(
        DateTimeOffset? timestamp,
        string? timeZoneId,
        string fallback = "-",
        string format = "yyyy/MM/dd HH:mm:ss")
    {
        return timestamp.HasValue
            ? FormatTimestamp(timestamp.Value, timeZoneId, format)
            : fallback;
    }

    /// <summary>
    /// [FormatPreview] 設定画面向けの現在時刻プレビュー文字列（タイムゾーンオフセット付き）を生成します。
    /// </summary>
    /// <param name="nowUtc">現在時刻（UTC）</param>
    /// <param name="timeZoneId">表示タイムゾーン識別子</param>
    /// <returns>現在時刻のフォーマット済みプレビュー文字列</returns>
    public static string FormatPreview(DateTimeOffset nowUtc, string? timeZoneId)
    {
        TimeZoneInfo tz = ResolveTimeZone(timeZoneId);
        DateTimeOffset converted = TimeZoneInfo.ConvertTime(nowUtc, tz);
        TimeSpan offset = converted.Offset;
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        TimeSpan absOffset = offset.Duration();
        string formattedOffset = $"{sign}{absOffset.Hours:D2}:{absOffset.Minutes:D2}";
        string zoneName = string.Equals(Normalize(timeZoneId), Auto, StringComparison.OrdinalIgnoreCase)
            ? $"auto ({tz.Id})"
            : Normalize(timeZoneId);
        return $"{converted.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture)} (UTC{formattedOffset} / {zoneName})";
    }

    /// <summary>
    /// [GetTodayDate] 指定された UTC 時刻を表示タイムゾーンへ変換した上でのローカル日付を取得します。
    /// </summary>
    /// <param name="nowUtc">基準となる現在時刻（UTC）</param>
    /// <param name="timeZoneId">表示タイムゾーン識別子</param>
    /// <returns>表示タイムゾーンにおける当日日付</returns>
    public static DateOnly GetTodayDate(DateTimeOffset nowUtc, string? timeZoneId)
    {
        TimeZoneInfo tz = ResolveTimeZone(timeZoneId);
        DateTimeOffset converted = TimeZoneInfo.ConvertTime(nowUtc, tz);
        return DateOnly.FromDateTime(converted.DateTime);
    }

    /// <summary>
    /// [TryGetDateRangeUtc] 開始日・終了日を表示タイムゾーンの 00:00:00.000 〜 23:59:59.999 として UTC 範囲へ変換します。
    /// </summary>
    /// <param name="startDate">開始日（未指定時は null）</param>
    /// <param name="endDate">終了日（未指定時は null）</param>
    /// <param name="timeZoneId">表示タイムゾーン識別子</param>
    /// <param name="fromUtc">変換後の開始 UTC 日時（未指定時は null）</param>
    /// <param name="toUtc">変換後の終了 UTC 日時（未指定時は null）</param>
    /// <param name="errorMessage">開始日が終了日より未来の場合の日本語エラーメッセージ</param>
    /// <returns>範囲が妥当な場合は true、開始日 &gt; 終了日の場合は false</returns>
    public static bool TryGetDateRangeUtc(
        DateOnly? startDate,
        DateOnly? endDate,
        string? timeZoneId,
        out DateTimeOffset? fromUtc,
        out DateTimeOffset? toUtc,
        out string? errorMessage)
    {
        fromUtc = null;
        toUtc = null;
        errorMessage = null;

        if (startDate.HasValue && endDate.HasValue && startDate.Value > endDate.Value)
        {
            errorMessage = "開始日は終了日以前の日付を指定してください。";
            return false;
        }

        TimeZoneInfo tz = ResolveTimeZone(timeZoneId);
        if (startDate.HasValue)
        {
            fromUtc = ConvertWallClockToUtc(startDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), tz);
        }

        if (endDate.HasValue)
        {
            var endWallClock = startDateTimeEndOfDay(endDate.Value);
            toUtc = ConvertWallClockToUtc(endWallClock, tz);
        }

        return true;

        static DateTime startDateTimeEndOfDay(DateOnly d) =>
            new(d.Year, d.Month, d.Day, 23, 59, 59, 999, DateTimeKind.Unspecified);
    }

    /// <summary>
    /// [ConvertWallClockToUtc] DST 遷移時刻を考慮してローカル壁時計時刻を UTC <see cref="DateTimeOffset"/> へ変換します。
    /// </summary>
    /// <param name="wallClock">未指定種別のローカル壁時計時刻</param>
    /// <param name="tz">対象タイムゾーン情報</param>
    /// <returns>UTC へ変換された日時</returns>
    private static DateTimeOffset ConvertWallClockToUtc(DateTime wallClock, TimeZoneInfo tz)
    {
        DateTime adjusted = wallClock;
        while (tz.IsInvalidTime(adjusted))
        {
            adjusted = adjusted.AddMinutes(1);
        }

        TimeSpan offset = tz.GetUtcOffset(adjusted);
        return new DateTimeOffset(adjusted, offset).ToUniversalTime();
    }
}

