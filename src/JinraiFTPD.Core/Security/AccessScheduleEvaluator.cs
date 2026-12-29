// ============================================================================
// ファイル名 : AccessScheduleEvaluator.cs
// 機能概要   : ユーザー/グループ単位の接続許可時間帯(曜日・時刻・日跨ぎ・タイムゾーン)検証・継承評価エンジン
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-29
// ============================================================================

using System.Text.Json;
using System.Text.Json.Serialization;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [AccessTimeWindow] 単一の曜日・開始時刻・終了時刻ウィンドウを定義します。
/// </summary>
/// <param name="DaysOfWeek">対象曜日配列(0=日曜 〜 6=土曜、1 件以上必須)。</param>
/// <param name="StartTime">開始時刻(<c>HH:mm</c>、00:00〜23:59)。</param>
/// <param name="EndTime">終了時刻(<c>HH:mm</c>、00:01〜24:00)。<paramref name="StartTime"/> &gt; <paramref name="EndTime"/> は日跨ぎとして翌曜日まで許可します。</param>
public sealed record AccessTimeWindow(
    IReadOnlyList<int> DaysOfWeek,
    string StartTime,
    string EndTime);

/// <summary>
/// [AccessTimeSchedule] 接続許可時間帯スケジュール全体定義です。
/// </summary>
/// <param name="Enabled">時間帯制限を有効にする場合は <see langword="true"/>。</param>
/// <param name="TimeZoneId">評価タイムゾーン ID(空文字または <c>Local</c> はサーバーローカルタイムゾーン)。</param>
/// <param name="Rules">時間帯ルール一覧(最大 64 件)。</param>
/// <param name="HolidayPolicy">日本の祝日当日の扱い方針(既定: <see cref="HolidayPolicy.Normal"/>)。</param>
public sealed record AccessTimeSchedule(
    bool Enabled = false,
    string TimeZoneId = "",
    IReadOnlyList<AccessTimeWindow>? Rules = null,
    HolidayPolicy HolidayPolicy = HolidayPolicy.Normal);

/// <summary>
/// [AccessScheduleEvaluationResult] 接続許可時間帯評価の結果を表します。
/// </summary>
/// <param name="IsAllowed">現在時刻が接続許可範囲内であれば <see langword="true"/>。</param>
/// <param name="MatchedScope">評価に使用されたスコープ(<c>User</c> / <c>Group</c> / 未設定時 <see langword="null"/>)。</param>
/// <param name="EvaluatedTimeZoneId">評価に用いたタイムゾーン識別子。</param>
/// <param name="Reason">判定理由識別コード。</param>
public sealed record AccessScheduleEvaluationResult(
    bool IsAllowed,
    string? MatchedScope = null,
    string? EvaluatedTimeZoneId = null,
    string? Reason = null);

/// <summary>
/// [AccessScheduleValidationResult] 接続許可時間帯定義の検証および正規化結果を表します。
/// </summary>
/// <param name="IsValid">有効なスケジュール定義の場合は <see langword="true"/>。</param>
/// <param name="NormalizedSchedule">正規化済みスケジュール。</param>
/// <param name="Errors">検証エラーメッセージ一覧。</param>
public sealed record AccessScheduleValidationResult(
    bool IsValid,
    AccessTimeSchedule? NormalizedSchedule,
    IReadOnlyList<string> Errors);

/// <summary>
/// [AccessScheduleEvaluator] 接続許可時間帯の検証・日跨ぎ評価・タイムゾーン変換・ユーザー/グループ継承判定を行います。
/// </summary>
public static class AccessScheduleEvaluator
{
    public const int MaxRules = 64;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// [ValidateSchedule] 接続許可時間帯スケジュールを厳格に検証し、正規化済み定義を返します。
    /// </summary>
    /// <param name="schedule">検証対象のスケジュール(null 可)。</param>
    /// <returns>検証・正規化結果。</returns>
    public static AccessScheduleValidationResult ValidateSchedule(AccessTimeSchedule? schedule)
    {
        if (schedule is null)
        {
            return new AccessScheduleValidationResult(true, null, []);
        }

        var errors = new List<string>();
        string rawTz = (schedule.TimeZoneId ?? string.Empty).Trim();
        string normalizedTz = string.Empty;

        if (!string.IsNullOrEmpty(rawTz))
        {
            if (rawTz.Any(char.IsControl))
            {
                errors.Add("タイムゾーンに制御文字は使用できません。");
            }
            else if (string.Equals(rawTz, "Local", StringComparison.OrdinalIgnoreCase))
            {
                normalizedTz = "Local";
            }
            else if (!TryResolveTimeZone(rawTz, out TimeZoneInfo? resolvedTz) || resolvedTz is null)
            {
                errors.Add($"タイムゾーン '{rawTz}' が見つかりません。");
            }
            else
            {
                normalizedTz = resolvedTz.Id;
            }
        }

        if (!Enum.IsDefined(schedule.HolidayPolicy))
        {
            errors.Add("祝日ポリシーの指定が不正です。");
        }

        IReadOnlyList<AccessTimeWindow> inputRules = schedule.Rules ?? [];
        if (inputRules.Count > MaxRules)
        {
            errors.Add($"時間帯ルールは最大 {MaxRules} 件まで指定できます。");
            return new AccessScheduleValidationResult(false, null, errors.Distinct(StringComparer.Ordinal).ToArray());
        }

        if (schedule.Enabled && inputRules.Count == 0)
        {
            errors.Add("接続許可時間帯を有効にする場合は、1 件以上の時間帯ルールを指定してください。");
        }

        var normalizedRules = new List<AccessTimeWindow>(inputRules.Count);
        var seenDayWindows = new HashSet<(int Day, int StartMin, int EndMin)>();
        for (int i = 0; i < inputRules.Count; i++)
        {
            AccessTimeWindow? rule = inputRules[i];
            int idx = i + 1;
            if (rule is null)
            {
                errors.Add($"時間帯ルール {idx} 件目が不正です。");
                continue;
            }

            if (rule.DaysOfWeek is null || rule.DaysOfWeek.Count == 0)
            {
                errors.Add($"時間帯ルール {idx} 件目の曜日を 1 つ以上指定してください。");
                continue;
            }

            if (rule.DaysOfWeek.Any(d => d is < 0 or > 6))
            {
                errors.Add($"時間帯ルール {idx} 件目の曜日は 0(日)〜6(土)の範囲で指定してください。");
                continue;
            }

            if (!TryParseStartTimeMinutes(rule.StartTime, out int startMin))
            {
                errors.Add($"時間帯ルール {idx} 件目の開始時刻 '{rule.StartTime}' は 00:00〜23:59 の HH:mm 形式で指定してください。");
                continue;
            }

            if (!TryParseEndTimeMinutes(rule.EndTime, out int endMin))
            {
                errors.Add($"時間帯ルール {idx} 件目の終了時刻 '{rule.EndTime}' は 00:01〜24:00 の HH:mm 形式で指定してください。");
                continue;
            }

            if (startMin == endMin)
            {
                errors.Add($"時間帯ルール {idx} 件目の開始時刻と終了時刻には異なる値を指定してください。");
                continue;
            }

            int[] days = rule.DaysOfWeek.Distinct().Order().ToArray();
            int[] overlapDays = days.Where(d => seenDayWindows.Contains((d, startMin, endMin))).ToArray();
            if (overlapDays.Length > 0)
            {
                errors.Add($"同一の曜日・時間帯 ({FormatDaysJa(overlapDays)} {FormatMinutes(startMin)} 〜 {FormatMinutes(endMin)}) が重複しています。");
                continue;
            }

            foreach (int d in days)
            {
                seenDayWindows.Add((d, startMin, endMin));
            }

            normalizedRules.Add(new AccessTimeWindow(
                days,
                FormatMinutes(startMin),
                FormatMinutes(endMin)));
        }

        if (errors.Count > 0)
        {
            return new AccessScheduleValidationResult(false, null, errors.Distinct(StringComparer.Ordinal).ToArray());
        }

        return new AccessScheduleValidationResult(
            true,
            new AccessTimeSchedule(schedule.Enabled, normalizedTz, normalizedRules, schedule.HolidayPolicy),
            []);
    }

    /// <summary>
    /// [IsWithinSchedule] 指定 UTC 時刻が単一スケジュール内の許可時間帯に含まれるかを判定します。
    /// </summary>
    /// <param name="schedule">評価対象スケジュール。</param>
    /// <param name="utcNow">評価対象の UTC 時刻。</param>
    /// <param name="holidayCalendar">祝日判定プロバイダー(省略時は <see cref="JapaneseHolidayEngine.Default"/> を使用)。</param>
    /// <returns>無効または許可範囲内の場合は <see langword="true"/>。</returns>
    public static bool IsWithinSchedule(
        AccessTimeSchedule schedule,
        DateTimeOffset utcNow,
        IHolidayCalendarProvider? holidayCalendar = null)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (!schedule.Enabled)
        {
            return true;
        }

        TimeZoneInfo tz = ResolveTimeZoneOrLocal(schedule.TimeZoneId);
        DateTimeOffset localNow = TimeZoneInfo.ConvertTime(utcNow, tz);
        DateOnly today = DateOnly.FromDateTime(localNow.Date);
        DateOnly yesterday = today.AddDays(-1);
        int currentDay = (int)localNow.DayOfWeek;
        int prevDay = (currentDay + 6) % 7;
        TimeSpan tod = localNow.TimeOfDay;

        HolidayPolicy holidayPolicy = Enum.IsDefined(schedule.HolidayPolicy) ? schedule.HolidayPolicy : HolidayPolicy.Normal;
        bool todayIsHoliday = false;
        bool yesterdayIsHoliday = false;
        if (holidayPolicy != HolidayPolicy.Normal)
        {
            IHolidayCalendarProvider provider = holidayCalendar ?? JapaneseHolidayEngine.Default;
            todayIsHoliday = provider.CheckDate(today).IsHoliday;
            yesterdayIsHoliday = provider.CheckDate(yesterday).IsHoliday;

            if (holidayPolicy == HolidayPolicy.DenyAllDay && todayIsHoliday)
            {
                return false;
            }

            if (holidayPolicy == HolidayPolicy.AllowAllDay && todayIsHoliday)
            {
                return true;
            }
        }

        if (schedule.Rules is null || schedule.Rules.Count == 0)
        {
            return false;
        }

        int effectiveToday = holidayPolicy == HolidayPolicy.TreatAsSunday && todayIsHoliday ? 0 : currentDay;
        int effectivePrev = holidayPolicy == HolidayPolicy.TreatAsSunday && yesterdayIsHoliday ? 0 : prevDay;
        bool blockYesterdayTail = holidayPolicy == HolidayPolicy.DenyAllDay && yesterdayIsHoliday;

        foreach (AccessTimeWindow rule in schedule.Rules)
        {
            if (rule is null || rule.DaysOfWeek is null || rule.DaysOfWeek.Count == 0)
            {
                continue;
            }

            if (!TryParseStartTimeMinutes(rule.StartTime, out int startMin)
                || !TryParseEndTimeMinutes(rule.EndTime, out int endMin)
                || startMin == endMin)
            {
                continue;
            }

            TimeSpan start = TimeSpan.FromMinutes(startMin);
            TimeSpan end = TimeSpan.FromMinutes(endMin);

            if (start < end)
            {
                // 通常レンジ: 開始曜日で StartTime <= now < EndTime (24:00 終端時は 23:59:59.9999999 まで含む)
                if (rule.DaysOfWeek.Contains(effectiveToday) && tod >= start && tod < end)
                {
                    return true;
                }
            }
            else
            {
                // 日跨ぎレンジ: 開始曜日の StartTime〜24:00、または翌曜日の 00:00〜EndTime
                if ((rule.DaysOfWeek.Contains(effectiveToday) && tod >= start)
                    || (!blockYesterdayTail && rule.DaysOfWeek.Contains(effectivePrev) && tod < end))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// [FormatDaysJa] 曜日番号一覧を「火・水」形式の日本語表記へ整形します。
    /// </summary>
    /// <param name="days">曜日番号一覧(0=日 〜 6=土)。</param>
    /// <returns>「・」区切りの日本語曜日文字列。</returns>
    private static string FormatDaysJa(IEnumerable<int> days) =>
        string.Join("・", days.Distinct().Order().Select(d => d switch
        {
            0 => "日",
            1 => "月",
            2 => "火",
            3 => "水",
            4 => "木",
            5 => "金",
            6 => "土",
            _ => d.ToString(),
        }));

    /// <summary>
    /// [EvaluateHierarchy] ユーザー優先および所属グループ和集合の継承規則で現在時刻の接続可否を評価します。
    /// </summary>
    /// <param name="utcNow">評価対象の UTC 時刻。</param>
    /// <param name="userSchedule">ユーザー個別スケジュール(任意)。</param>
    /// <param name="groupSchedules">所属グループのスケジュール一覧(任意)。</param>
    /// <param name="holidayCalendar">祝日判定プロバイダー(任意)。</param>
    /// <returns>評価結果。</returns>
    public static AccessScheduleEvaluationResult EvaluateHierarchy(
        DateTimeOffset utcNow,
        AccessTimeSchedule? userSchedule,
        IReadOnlyList<AccessTimeSchedule>? groupSchedules,
        IHolidayCalendarProvider? holidayCalendar = null)
    {
        if (userSchedule is { Enabled: true })
        {
            TimeZoneInfo userTz = ResolveTimeZoneOrLocal(userSchedule.TimeZoneId);
            bool allowed = IsWithinSchedule(userSchedule, utcNow, holidayCalendar);
            return new AccessScheduleEvaluationResult(
                allowed,
                "User",
                userTz.Id,
                allowed ? "within_user_schedule" : "outside_user_schedule");
        }

        AccessTimeSchedule[] enabledGroupSchedules = (groupSchedules ?? [])
            .Where(static s => s is { Enabled: true })
            .ToArray();

        if (enabledGroupSchedules.Length == 0)
        {
            return new AccessScheduleEvaluationResult(true, Reason: "no_schedule");
        }

        foreach (AccessTimeSchedule gs in enabledGroupSchedules)
        {
            if (IsWithinSchedule(gs, utcNow, holidayCalendar))
            {
                return new AccessScheduleEvaluationResult(
                    true,
                    "Group",
                    ResolveTimeZoneOrLocal(gs.TimeZoneId).Id,
                    "within_group_schedule");
            }
        }

        string firstGroupTz = ResolveTimeZoneOrLocal(enabledGroupSchedules[0].TimeZoneId).Id;
        return new AccessScheduleEvaluationResult(false, "Group", firstGroupTz, "outside_group_schedule");
    }

    /// <summary>
    /// [SerializeSchedule] スケジュール定義を永続化用 JSON 文字列へ変換します。
    /// </summary>
    /// <param name="schedule">シリアライズ対象スケジュール。</param>
    /// <returns>JSON 文字列(null の場合は空文字列)。</returns>
    public static string SerializeSchedule(AccessTimeSchedule? schedule) =>
        schedule is null ? string.Empty : JsonSerializer.Serialize(schedule, JsonOpts);

    /// <summary>
    /// [DeserializeSchedule] 永続化 JSON 文字列からスケジュール定義を復元します。
    /// </summary>
    /// <param name="json">JSON 文字列。</param>
    /// <returns>復元されたスケジュール(空・破損時は <see langword="null"/>)。</returns>
    public static AccessTimeSchedule? DeserializeSchedule(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AccessTimeSchedule>(json, JsonOpts);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// [ResolveTimeZoneOrLocal] タイムゾーン ID から <see cref="TimeZoneInfo"/> を解決します(未指定・Local・不正時はローカルへフォールバック)。
    /// </summary>
    /// <param name="timeZoneId">タイムゾーン識別子。</param>
    /// <returns>解決済み <see cref="TimeZoneInfo"/>。</returns>
    public static TimeZoneInfo ResolveTimeZoneOrLocal(string? timeZoneId)
    {
        if (TryResolveTimeZone(timeZoneId, out TimeZoneInfo? tz) && tz is not null)
        {
            return tz;
        }

        return TimeZoneInfo.Local;
    }

    /// <summary>
    /// [TryResolveTimeZone] タイムゾーン ID(IANA または Windows ID、空欄/Local)の解決を試みます。
    /// </summary>
    /// <param name="timeZoneId">タイムゾーン識別子。</param>
    /// <param name="timeZone">解決結果。</param>
    /// <returns>有効なタイムゾーンとして解決できた場合は <see langword="true"/>。</returns>
    public static bool TryResolveTimeZone(string? timeZoneId, out TimeZoneInfo? timeZone)
    {
        timeZone = null;
        if (string.IsNullOrWhiteSpace(timeZoneId)
            || string.Equals(timeZoneId.Trim(), "Local", StringComparison.OrdinalIgnoreCase))
        {
            timeZone = TimeZoneInfo.Local;
            return true;
        }

        string trimmed = timeZoneId.Trim();
        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(trimmed);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    private static bool TryParseStartTimeMinutes(string? value, out int minutes)
    {
        minutes = 0;
        if (!TryParseHhMm(value, out int hour, out int minute))
        {
            return false;
        }

        if (hour is < 0 or > 23 || minute is < 0 or > 59)
        {
            return false;
        }

        minutes = (hour * 60) + minute;
        return true;
    }

    private static bool TryParseEndTimeMinutes(string? value, out int minutes)
    {
        minutes = 0;
        if (!TryParseHhMm(value, out int hour, out int minute))
        {
            return false;
        }

        if (hour == 24 && minute == 0)
        {
            minutes = 1440;
            return true;
        }

        if (hour is < 0 or > 23 || minute is < 0 or > 59)
        {
            return false;
        }

        int total = (hour * 60) + minute;
        if (total < 1)
        {
            return false;
        }

        minutes = total;
        return true;
    }

    private static bool TryParseHhMm(string? value, out int hour, out int minute)
    {
        hour = 0;
        minute = 0;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string s = value.Trim();
        if (s.Length != 5 || s[2] != ':')
        {
            return false;
        }

        if (!char.IsAsciiDigit(s[0]) || !char.IsAsciiDigit(s[1]) || !char.IsAsciiDigit(s[3]) || !char.IsAsciiDigit(s[4]))
        {
            return false;
        }

        hour = ((s[0] - '0') * 10) + (s[1] - '0');
        minute = ((s[3] - '0') * 10) + (s[4] - '0');
        return true;
    }

    private static string FormatMinutes(int minutes) =>
        minutes == 1440 ? "24:00" : $"{minutes / 60:D2}:{minutes % 60:D2}";
}

