// ============================================================================
// ファイル名 : JapaneseHolidayCalculator.cs
// 機能概要   : 国民の祝日に関する法律に準拠した完全オフラインの日本祝日計算エンジン (ベース層)
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.Concurrent;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [JapaneseHolidayCalculator] 固定祝日・ハッピーマンデー・春分/秋分・振替休日・国民の休日を完全オフラインで算出します。
/// </summary>
/// <remarks>
/// 注意点：春分/秋分の天文学的近似式は 1980〜2099 年を対象とします。スレッドセーフです。
/// </remarks>
public static class JapaneseHolidayCalculator
{
    /// <summary>オフライン近似計算が公式精度を持つ下限年。</summary>
    public const int MinSupportedYear = 1980;

    /// <summary>オフライン近似計算が公式精度を持つ上限年。</summary>
    public const int MaxSupportedYear = 2099;

    private static readonly ConcurrentDictionary<int, IReadOnlyDictionary<DateOnly, string>> YearCache = new();

    /// <summary>
    /// [GetHolidaysForYear] 指定年の全法定祝日 (振替休日・国民の休日を含む) を辞書形式で取得します。
    /// </summary>
    /// <param name="year">対象西暦年。</param>
    /// <returns>日付をキー、祝日名称を値とする読み取り専用辞書。</returns>
    public static IReadOnlyDictionary<DateOnly, string> GetHolidaysForYear(int year) =>
        YearCache.GetOrAdd(year, BuildHolidaysForYear);

    /// <summary>
    /// [TryGetHolidayName] 指定日付がオフライン計算上の祝日である場合に名称を取得します。
    /// </summary>
    /// <param name="date">判定対象日付。</param>
    /// <param name="name">祝日名称 (非祝日の場合は <see langword="null"/>)。</param>
    /// <returns>祝日の場合は <see langword="true"/>。</returns>
    public static bool TryGetHolidayName(DateOnly date, out string? name)
    {
        IReadOnlyDictionary<DateOnly, string> map = GetHolidaysForYear(date.Year);
        if (map.TryGetValue(date, out string? found))
        {
            name = found;
            return true;
        }

        name = null;
        return false;
    }

    /// <summary>
    /// [BuildHolidaysForYear] 指定年の固定祝日・ハッピーマンデー・春分/秋分・国民の休日・振替休日を構築します。
    /// </summary>
    /// <param name="year">対象西暦年。</param>
    /// <returns>日付昇順に並んだ祝日辞書。</returns>
    private static IReadOnlyDictionary<DateOnly, string> BuildHolidaysForYear(int year)
    {
        if (year is < 1 or > 9999)
        {
            return new Dictionary<DateOnly, string>();
        }

        // 1) 基本となる国民の祝日 (振替休日・国民の休日を除く)
        var baseHolidays = new SortedDictionary<DateOnly, string>();

        Add(baseHolidays, year, 1, 1, "元日");

        if (year >= 2000)
        {
            Add(baseHolidays, GetNthWeekdayOfMonth(year, 1, DayOfWeek.Monday, 2), "成人の日");
        }
        else if (year >= 1949)
        {
            Add(baseHolidays, year, 1, 15, "成人の日");
        }

        if (year >= 1967)
        {
            Add(baseHolidays, year, 2, 11, "建国記念の日");
        }

        if (year >= 2020)
        {
            Add(baseHolidays, year, 2, 23, "天皇誕生日");
        }
        else if (year is >= 1989 and <= 2018)
        {
            Add(baseHolidays, year, 12, 23, "天皇誕生日");
        }

        if (year is >= MinSupportedYear and <= MaxSupportedYear)
        {
            Add(baseHolidays, year, 3, ComputeVernalEquinoxDay(year), "春分の日");
        }

        if (year >= 2007)
        {
            Add(baseHolidays, year, 4, 29, "昭和の日");
        }
        else if (year >= 1989)
        {
            Add(baseHolidays, year, 4, 29, "みどりの日");
        }
        else if (year >= 1949)
        {
            Add(baseHolidays, year, 4, 29, "天皇誕生日");
        }

        if (year >= 1949)
        {
            Add(baseHolidays, year, 5, 3, "憲法記念日");
            if (year >= 2007)
            {
                Add(baseHolidays, year, 5, 4, "みどりの日");
            }
            Add(baseHolidays, year, 5, 5, "こどもの日");
        }

        // 海の日 (2020/2021 年オリンピック特例対応)
        if (year == 2020)
        {
            Add(baseHolidays, year, 7, 23, "海の日");
        }
        else if (year == 2021)
        {
            Add(baseHolidays, year, 7, 22, "海の日");
        }
        else if (year >= 2003)
        {
            Add(baseHolidays, GetNthWeekdayOfMonth(year, 7, DayOfWeek.Monday, 3), "海の日");
        }
        else if (year >= 1996)
        {
            Add(baseHolidays, year, 7, 20, "海の日");
        }

        // 山の日 (2016 年施行、2020/2021 年オリンピック特例対応)
        if (year == 2020)
        {
            Add(baseHolidays, year, 8, 10, "山の日");
        }
        else if (year == 2021)
        {
            Add(baseHolidays, year, 8, 8, "山の日");
        }
        else if (year >= 2016)
        {
            Add(baseHolidays, year, 8, 11, "山の日");
        }

        // 敬老の日
        if (year >= 2003)
        {
            Add(baseHolidays, GetNthWeekdayOfMonth(year, 9, DayOfWeek.Monday, 3), "敬老の日");
        }
        else if (year >= 1966)
        {
            Add(baseHolidays, year, 9, 15, "敬老の日");
        }

        if (year is >= MinSupportedYear and <= MaxSupportedYear)
        {
            Add(baseHolidays, year, 9, ComputeAutumnalEquinoxDay(year), "秋分の日");
        }

        // スポーツの日 / 体育の日 (2020/2021 年オリンピック特例対応)
        if (year == 2020)
        {
            Add(baseHolidays, year, 7, 24, "スポーツの日");
        }
        else if (year == 2021)
        {
            Add(baseHolidays, year, 7, 23, "スポーツの日");
        }
        else if (year >= 2020)
        {
            Add(baseHolidays, GetNthWeekdayOfMonth(year, 10, DayOfWeek.Monday, 2), "スポーツの日");
        }
        else if (year >= 2000)
        {
            Add(baseHolidays, GetNthWeekdayOfMonth(year, 10, DayOfWeek.Monday, 2), "体育の日");
        }
        else if (year >= 1966)
        {
            Add(baseHolidays, year, 10, 10, "体育の日");
        }

        if (year >= 1948)
        {
            Add(baseHolidays, year, 11, 3, "文化の日");
            Add(baseHolidays, year, 11, 23, "勤労感謝の日");
        }

        // 2019 年皇位継承に伴う特例祝日
        if (year == 2019)
        {
            Add(baseHolidays, year, 5, 1, "天皇の即位の日");
            Add(baseHolidays, year, 10, 22, "即位礼正殿の儀の行われる日");
        }

        var result = new SortedDictionary<DateOnly, string>(baseHolidays);

        // 2) 国民の休日 (前日と翌日がともに国民の祝日である平日。1986 年以降)
        if (year >= 1986)
        {
            DateOnly start = new(year, 1, 2);
            DateOnly end = new(year, 12, 30);
            for (DateOnly d = start; d <= end; d = d.AddDays(1))
            {
                if (result.ContainsKey(d))
                {
                    continue;
                }

                if (d.DayOfWeek != DayOfWeek.Sunday
                    && baseHolidays.ContainsKey(d.AddDays(-1))
                    && baseHolidays.ContainsKey(d.AddDays(1)))
                {
                    result[d] = "国民の休日";
                }
            }
        }

        // 3) 振替休日 (国民の祝日が日曜日の場合、その後の最初の祝日でない平日を休日とする。1973 年 4 月 12 日以降)
        DateOnly substituteStart = new(1973, 4, 12);
        foreach (DateOnly holidayDate in baseHolidays.Keys)
        {
            if (holidayDate < substituteStart || holidayDate.DayOfWeek != DayOfWeek.Sunday)
            {
                continue;
            }

            DateOnly candidate = holidayDate.AddDays(1);
            while (result.ContainsKey(candidate))
            {
                candidate = candidate.AddDays(1);
            }

            if (candidate.Year == year)
            {
                result[candidate] = "振替休日";
            }
        }

        return new Dictionary<DateOnly, string>(result);
    }

    /// <summary>
    /// [ComputeVernalEquinoxDay] 天文学的近似式を用いて指定年 (1980〜2099) の春分の日を算出します。
    /// </summary>
    /// <param name="year">対象西暦年。</param>
    /// <returns>3 月の日 (1〜31)。</returns>
    internal static int ComputeVernalEquinoxDay(int year)
    {
        int offset = year - 1980;
        return (int)Math.Floor(20.8431 + (0.242194 * offset) - Math.Floor(offset / 4.0));
    }

    /// <summary>
    /// [ComputeAutumnalEquinoxDay] 天文学的近似式を用いて指定年 (1980〜2099) の秋分の日を算出します。
    /// </summary>
    /// <param name="year">対象西暦年。</param>
    /// <returns>9 月の日 (1〜30)。</returns>
    internal static int ComputeAutumnalEquinoxDay(int year)
    {
        int offset = year - 1980;
        return (int)Math.Floor(23.2488 + (0.242194 * offset) - Math.Floor(offset / 4.0));
    }

    /// <summary>
    /// [GetNthWeekdayOfMonth] 指定年月の第 N 曜日を算出します。
    /// </summary>
    /// <param name="year">西暦年。</param>
    /// <param name="month">月 (1〜12)。</param>
    /// <param name="weekday">曜日。</param>
    /// <param name="occurrence">何回目の曜日か (1 始まり)。</param>
    /// <returns>該当する <see cref="DateOnly"/>。</returns>
    private static DateOnly GetNthWeekdayOfMonth(int year, int month, DayOfWeek weekday, int occurrence)
    {
        DateOnly first = new(year, month, 1);
        int delta = ((int)weekday - (int)first.DayOfWeek + 7) % 7;
        int day = 1 + delta + ((occurrence - 1) * 7);
        return new DateOnly(year, month, day);
    }

    private static void Add(IDictionary<DateOnly, string> dict, int year, int month, int day, string name) =>
        dict[new DateOnly(year, month, day)] = name;

    private static void Add(IDictionary<DateOnly, string> dict, DateOnly date, string name) =>
        dict[date] = name;
}

