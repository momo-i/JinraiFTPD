// ============================================================================
// ファイル名 : JapaneseHolidayEngine.cs
// 機能概要   : 除外日 > カスタム休日 > 公式 CSV > オフライン自動計算 の 3 層優先順位で判定する祝日エンジン
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [HolidayCustomValidationResult] カスタム休日・除外日入力の検証および正規化結果を表します。
/// </summary>
/// <param name="IsValid">検証成功時は <see langword="true"/>。</param>
/// <param name="CustomHolidays">正規化済みカスタム休日一覧 (日付昇順)。</param>
/// <param name="ExcludedDates">正規化済み除外日一覧 (日付昇順)。</param>
/// <param name="Errors">検証エラーメッセージ一覧。</param>
public sealed record HolidayCustomValidationResult(
    bool IsValid,
    IReadOnlyList<CustomHolidayEntry> CustomHolidays,
    IReadOnlyList<ExcludedHolidayEntry> ExcludedDates,
    IReadOnlyList<string> Errors);

/// <summary>
/// [JapaneseHolidayEngine] 3 層ハイブリッド日本の祝日判定エンジンです。
/// </summary>
/// <remarks>
/// 注意点：インスタンス作成後は不変 (イミュータブル) のため、シングルトン読み取りに対して完全にスレッドセーフです。
/// 優先順位：除外日 (非祝日) &gt; カスタム休日 (祝日) &gt; 内閣府公式 CSV (取り込み済み年のみ) &gt; オフライン自動計算。
/// </remarks>
public sealed class JapaneseHolidayEngine : IHolidayCalendarProvider
{
    /// <summary>カスタム休日の登録上限件数。</summary>
    public const int MaxCustomEntries = 500;

    /// <summary>祝日除外日の登録上限件数。</summary>
    public const int MaxExcludedEntries = 500;

    /// <summary>カスタム休日名称の最大文字数。</summary>
    public const int MaxCustomNameLength = 64;

    /// <summary>除外日メモの最大文字数。</summary>
    public const int MaxExcludedNoteLength = 128;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>ベース層 (オフライン自動計算) のみで構成された既定エンジン。</summary>
    public static JapaneseHolidayEngine Default { get; } = new(HolidayCalendarData.Empty);

    private readonly HolidayCalendarData _data;
    private readonly Dictionary<DateOnly, string> _officialCsvMap;
    private readonly HashSet<int> _officialCsvYears;
    private readonly Dictionary<DateOnly, string> _customMap;
    private readonly Dictionary<DateOnly, string> _excludedMap;

    /// <summary>
    /// [JapaneseHolidayEngine] 永続化データから不変の 3 層祝日判定エンジンを構築します。
    /// </summary>
    /// <param name="data">祝日カレンダーデータ (null の場合は空データ)。</param>
    public JapaneseHolidayEngine(HolidayCalendarData? data)
    {
        _data = data ?? HolidayCalendarData.Empty;
        _officialCsvMap = new Dictionary<DateOnly, string>();
        _officialCsvYears = [];
        _customMap = new Dictionary<DateOnly, string>();
        _excludedMap = new Dictionary<DateOnly, string>();

        if (_data.OfficialCsvHolidays is not null)
        {
            foreach (OfficialCsvHolidayEntry entry in _data.OfficialCsvHolidays)
            {
                if (TryParseIsoDate(entry.Date, out DateOnly date) && !string.IsNullOrWhiteSpace(entry.Name))
                {
                    _officialCsvMap[date] = entry.Name.Trim();
                    _officialCsvYears.Add(date.Year);
                }
            }
        }

        if (_data.CustomHolidays is not null)
        {
            foreach (CustomHolidayEntry entry in _data.CustomHolidays)
            {
                if (TryParseIsoDate(entry.Date, out DateOnly date) && !string.IsNullOrWhiteSpace(entry.Name))
                {
                    _customMap[date] = entry.Name.Trim();
                }
            }
        }

        if (_data.ExcludedDates is not null)
        {
            foreach (ExcludedHolidayEntry entry in _data.ExcludedDates)
            {
                if (TryParseIsoDate(entry.Date, out DateOnly date))
                {
                    _excludedMap[date] = (entry.Note ?? string.Empty).Trim();
                }
            }
        }
    }

    /// <summary>
    /// [OfficialCsvYears] 公式 CSV データが収録されている西暦年一覧 (昇順)。
    /// </summary>
    public IReadOnlyList<int> OfficialCsvYears => _officialCsvYears.Order().ToArray();

    /// <summary>
    /// [CheckDate] 除外日 &gt; カスタム休日 &gt; 公式 CSV (取り込み済み年のみ) &gt; オフライン自動計算 の優先順位で日付を判定します。
    /// </summary>
    /// <param name="date">判定対象日付。</param>
    /// <returns>判定結果。</returns>
    public HolidayCheckResult CheckDate(DateOnly date)
    {
        // 第 1 優先: 除外日 (通常日扱い)
        if (_excludedMap.ContainsKey(date))
        {
            return new HolidayCheckResult(false, null, HolidaySource.Excluded);
        }

        // 第 2 優先: カスタム休日
        if (_customMap.TryGetValue(date, out string? customName))
        {
            return new HolidayCheckResult(true, customName, HolidaySource.Custom);
        }

        // 第 3 優先: 内閣府公式 CSV (該当年のデータが存在する場合はベース層へフォールバックしない)
        if (_officialCsvYears.Contains(date.Year))
        {
            if (_officialCsvMap.TryGetValue(date, out string? csvName))
            {
                return new HolidayCheckResult(true, csvName, HolidaySource.OfficialCsv);
            }

            return new HolidayCheckResult(false, null, HolidaySource.None);
        }

        // 第 4 優先: オフライン自動計算
        if (JapaneseHolidayCalculator.TryGetHolidayName(date, out string? autoName))
        {
            return new HolidayCheckResult(true, autoName, HolidaySource.Auto);
        }

        return new HolidayCheckResult(false, null, HolidaySource.None);
    }

    /// <summary>
    /// [GetYearPreview] 指定年の適用済み祝日・カスタム休日・除外日一覧を日付昇順で取得します。
    /// </summary>
    /// <param name="year">対象西暦年。</param>
    /// <returns>プレビューエントリ一覧。</returns>
    public IReadOnlyList<HolidayCalendarEntry> GetYearPreview(int year)
    {
        var merged = new SortedDictionary<DateOnly, HolidayCalendarEntry>();

        // ベース層または公式 CSV 層
        if (_officialCsvYears.Contains(year))
        {
            foreach ((DateOnly d, string name) in _officialCsvMap)
            {
                if (d.Year == year)
                {
                    merged[d] = new HolidayCalendarEntry(d, name, HolidaySource.OfficialCsv, true);
                }
            }
        }
        else
        {
            foreach ((DateOnly d, string name) in JapaneseHolidayCalculator.GetHolidaysForYear(year))
            {
                merged[d] = new HolidayCalendarEntry(d, name, HolidaySource.Auto, true);
            }
        }

        // カスタム休日層 (上書き)
        foreach ((DateOnly d, string name) in _customMap)
        {
            if (d.Year == year)
            {
                merged[d] = new HolidayCalendarEntry(d, name, HolidaySource.Custom, true);
            }
        }

        // 除外日層 (最優先)
        foreach ((DateOnly d, string note) in _excludedMap)
        {
            if (d.Year == year)
            {
                merged[d] = new HolidayCalendarEntry(d, note, HolidaySource.Excluded, false);
            }
        }

        return merged.Values.ToArray();
    }

    /// <summary>
    /// [GetCurrentData] 現在の祝日カレンダー永続化データスナップショットを取得します。
    /// </summary>
    /// <returns>現在のカレンダーデータ。</returns>
    public HolidayCalendarData GetCurrentData() => _data;

    /// <summary>
    /// [ValidateCustomAndExcluded] カスタム休日および祝日除外日の入力を検証・正規化します。
    /// </summary>
    /// <param name="customHolidays">カスタム休日一覧 (null 可)。</param>
    /// <param name="excludedDates">除外日一覧 (null 可)。</param>
    /// <returns>検証および正規化結果。</returns>
    public static HolidayCustomValidationResult ValidateCustomAndExcluded(
        IReadOnlyList<CustomHolidayEntry>? customHolidays,
        IReadOnlyList<ExcludedHolidayEntry>? excludedDates)
    {
        var errors = new List<string>();
        var customMap = new SortedDictionary<DateOnly, string>();
        var excludedMap = new SortedDictionary<DateOnly, string>();

        IReadOnlyList<CustomHolidayEntry> customInput = customHolidays ?? [];
        if (customInput.Count > MaxCustomEntries)
        {
            errors.Add($"カスタム休日は最大 {MaxCustomEntries} 件まで登録できます。");
        }
        else
        {
            for (int i = 0; i < customInput.Count; i++)
            {
                CustomHolidayEntry? item = customInput[i];
                int idx = i + 1;
                if (item is null)
                {
                    errors.Add($"カスタム休日 {idx} 件目が不正です。");
                    continue;
                }

                if (!TryParseIsoDate(item.Date, out DateOnly parsedDate))
                {
                    errors.Add($"カスタム休日 {idx} 件目の日付「{item.Date}」が不正です。YYYY-MM-DD 形式で指定してください。");
                    continue;
                }

                string trimmedName = (item.Name ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(trimmedName))
                {
                    errors.Add($"カスタム休日 {idx} 件目の名称を入力してください。");
                    continue;
                }

                if (trimmedName.Length > MaxCustomNameLength)
                {
                    errors.Add($"カスタム休日 {idx} 件目の名称は {MaxCustomNameLength} 文字以内で入力してください。");
                    continue;
                }

                if (trimmedName.Any(char.IsControl))
                {
                    errors.Add($"カスタム休日 {idx} 件目の名称に制御文字は使用できません。");
                    continue;
                }

                if (!customMap.TryAdd(parsedDate, trimmedName))
                {
                    errors.Add($"カスタム休日の日付「{parsedDate:yyyy-MM-dd}」が重複しています。");
                }
            }
        }

        IReadOnlyList<ExcludedHolidayEntry> excludedInput = excludedDates ?? [];
        if (excludedInput.Count > MaxExcludedEntries)
        {
            errors.Add($"祝日除外日は最大 {MaxExcludedEntries} 件まで登録できます。");
        }
        else
        {
            for (int i = 0; i < excludedInput.Count; i++)
            {
                ExcludedHolidayEntry? item = excludedInput[i];
                int idx = i + 1;
                if (item is null)
                {
                    errors.Add($"祝日除外日 {idx} 件目が不正です。");
                    continue;
                }

                if (!TryParseIsoDate(item.Date, out DateOnly parsedDate))
                {
                    errors.Add($"祝日除外日 {idx} 件目の日付「{item.Date}」が不正です。YYYY-MM-DD 形式で指定してください。");
                    continue;
                }

                string trimmedNote = (item.Note ?? string.Empty).Trim();
                if (trimmedNote.Length > MaxExcludedNoteLength)
                {
                    errors.Add($"祝日除外日 {idx} 件目のメモは {MaxExcludedNoteLength} 文字以内で入力してください。");
                    continue;
                }

                if (trimmedNote.Any(char.IsControl))
                {
                    errors.Add($"祝日除外日 {idx} 件目のメモに制御文字は使用できません。");
                    continue;
                }

                if (!excludedMap.TryAdd(parsedDate, trimmedNote))
                {
                    errors.Add($"祝日除外日の日付「{parsedDate:yyyy-MM-dd}」が重複しています。");
                }
            }
        }

        if (errors.Count > 0)
        {
            return new HolidayCustomValidationResult(false, [], [], errors.Distinct(StringComparer.Ordinal).ToArray());
        }

        CustomHolidayEntry[] normalizedCustom = customMap
            .Select(static kvp => new CustomHolidayEntry(kvp.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), kvp.Value))
            .ToArray();
        ExcludedHolidayEntry[] normalizedExcluded = excludedMap
            .Select(static kvp => new ExcludedHolidayEntry(kvp.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), kvp.Value))
            .ToArray();

        return new HolidayCustomValidationResult(true, normalizedCustom, normalizedExcluded, []);
    }

    /// <summary>
    /// [Serialize] 祝日カレンダーデータを永続化用 JSON 文字列へ変換します。
    /// </summary>
    /// <param name="data">シリアライズ対象データ。</param>
    /// <returns>JSON 文字列。</returns>
    public static string Serialize(HolidayCalendarData data) =>
        JsonSerializer.Serialize(data ?? HolidayCalendarData.Empty, JsonOpts);

    /// <summary>
    /// [Deserialize] 永続化 JSON 文字列から祝日カレンダーデータを復元します。
    /// </summary>
    /// <param name="json">JSON 文字列。</param>
    /// <returns>復元データ (空または破損時は <see cref="HolidayCalendarData.Empty"/>)。</returns>
    public static HolidayCalendarData Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return HolidayCalendarData.Empty;
        }

        try
        {
            HolidayCalendarData? parsed = JsonSerializer.Deserialize<HolidayCalendarData>(json, JsonOpts);
            if (parsed is null)
            {
                return HolidayCalendarData.Empty;
            }

            return parsed with
            {
                OfficialCsvHolidays = parsed.OfficialCsvHolidays ?? [],
                CustomHolidays = parsed.CustomHolidays ?? [],
                ExcludedDates = parsed.ExcludedDates ?? [],
            };
        }
        catch (JsonException)
        {
            return HolidayCalendarData.Empty;
        }
    }

    /// <summary>
    /// [TryParseIsoDate] <c>yyyy-MM-dd</c> 形式の日付文字列を厳格に解析します。
    /// </summary>
    /// <param name="value">対象文字列。</param>
    /// <param name="date">解析結果。</param>
    /// <returns>有効な日付文字列の場合は <see langword="true"/>。</returns>
    internal static bool TryParseIsoDate(string? value, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return DateOnly.TryParseExact(
            value.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date)
            && date.Year is >= 1948 and <= 2199;
    }
}

