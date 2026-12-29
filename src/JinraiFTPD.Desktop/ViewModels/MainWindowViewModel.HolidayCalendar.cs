// ============================================================================
// ファイル名 : MainWindowViewModel.HolidayCalendar.cs
// 機能概要   : SCR-040 セクション 12「祝日カレンダー設定」のサマリー・内閣府 CSV・カスタム休日/除外日・年間プレビュー UI ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// サーバー設定（SCR-040）セクション 12「祝日カレンダー設定」を担当する partial クラスです。
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const int HolidayCsvMaxBytes = 512 * 1024;
    private const int HolidayEntryMaxCount = 500;
    private const int HolidayRangeMaxDays = 90;
    private const int HolidayMinYear = 1980;
    private const int HolidayMaxYear = 2099;

    /// <summary>
    /// カスタム休日一覧表示用の行モデルです。
    /// </summary>
    public sealed record DesktopCustomHolidayRow(string Date, string Name);

    /// <summary>
    /// 祝日除外日一覧表示用の行モデルです。
    /// </summary>
    public sealed record DesktopExcludedHolidayRow(string Date, string Note)
    {
        public string NoteDisplay => string.IsNullOrWhiteSpace(Note) ? "(メモなし)" : Note;
    }

    /// <summary>
    /// 年間祝日プレビュー一覧表示用の行モデルです。
    /// </summary>
    public sealed record DesktopHolidayPreviewRow(
        string Date,
        string DayOfWeekText,
        string Name,
        string Source,
        string SourceLabel,
        string BadgeBackground,
        string BadgeBorder,
        string BadgeForeground);

    /// <summary>
    /// 内閣府 <c>syukujitsu.csv</c> ファイルを選択してバイト列を返す UI デリゲートです。
    /// </summary>
    public Func<Task<(string FileName, byte[] Bytes)?>>? PickHolidayCsvFileAsync { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditHolidayCalendar))]
    [NotifyPropertyChangedFor(nameof(CanClearHolidayCsv))]
    private bool _isHolidayCalendarBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanClearHolidayCsv))]
    private bool _hasHolidayOfficialCsv;

    [ObservableProperty] private bool _isClearHolidayCsvConfirmOpen;

    public bool IsHolidayCalendarReadOnly => !CanAdminister;
    public bool CanEditHolidayCalendar => CanAdminister && !IsHolidayCalendarBusy;
    public bool CanClearHolidayCsv => CanEditHolidayCalendar && HasHolidayOfficialCsv;

    [ObservableProperty] private string _holidayCalendarCsvStatusText = "未取り込み (オフライン自動計算を使用中)";
    [ObservableProperty] private string _holidayCalendarCsvRangeText = "-";
    [ObservableProperty] private string _holidayCalendarCsvUpdatedText = "-";
    [ObservableProperty] private string _holidayCalendarCountsText = "カスタム休日: 0 件 / 祝日除外日: 0 件";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHolidayCalendarFeedback))]
    private string _holidayCalendarFeedbackMessage = string.Empty;
    public bool HasHolidayCalendarFeedback => !string.IsNullOrWhiteSpace(HolidayCalendarFeedbackMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHolidayCalendarError))]
    private string _holidayCalendarErrorMessage = string.Empty;
    public bool HasHolidayCalendarError => !string.IsNullOrWhiteSpace(HolidayCalendarErrorMessage);

    [ObservableProperty] private string _holidayCustomDateText = string.Empty;
    [ObservableProperty] private string _holidayCustomEndDateText = string.Empty;
    [ObservableProperty] private string _holidayCustomNameText = string.Empty;
    public ObservableCollection<DesktopCustomHolidayRow> HolidayCustomEntries { get; } = [];
    public bool HasNoHolidayCustomEntries => HolidayCustomEntries.Count == 0;

    [ObservableProperty] private string _holidayExcludedDateText = string.Empty;
    [ObservableProperty] private string _holidayExcludedEndDateText = string.Empty;
    [ObservableProperty] private string _holidayExcludedNoteText = string.Empty;
    public ObservableCollection<DesktopExcludedHolidayRow> HolidayExcludedEntries { get; } = [];
    public bool HasNoHolidayExcludedEntries => HolidayExcludedEntries.Count == 0;

    [ObservableProperty] private int _holidayPreviewYear = Math.Clamp(DateTime.Now.Year, HolidayMinYear, HolidayMaxYear);
    public ObservableCollection<DesktopHolidayPreviewRow> HolidayPreviewRows { get; } = [];
    public bool HasNoHolidayPreviewRows => HolidayPreviewRows.Count == 0;

    /// <summary>
    /// [ClearHolidayCalendarMessages] セクション 12 の完了・エラーメッセージを初期化します。
    /// </summary>
    private void ClearHolidayCalendarMessages()
    {
        HolidayCalendarFeedbackMessage = string.Empty;
        HolidayCalendarErrorMessage = string.Empty;
    }

    /// <summary>
    /// [ApplyHolidayCalendarSummary] 取得した祝日カレンダーサマリー DTO を表示プロパティとコレクションへ反映します。
    /// </summary>
    /// <param name="summary">サーバーから取得したサマリー DTO。</param>
    private void ApplyHolidayCalendarSummary(DesktopHolidayCalendarSummary summary)
    {
        HasHolidayOfficialCsv = summary.HasOfficialCsv;
        if (summary.HasOfficialCsv)
        {
            HolidayCalendarCsvStatusText = "取り込み済み";
            string minY = summary.OfficialCsvMinYear?.ToString(CultureInfo.InvariantCulture) ?? "-";
            string maxY = summary.OfficialCsvMaxYear?.ToString(CultureInfo.InvariantCulture) ?? "-";
            HolidayCalendarCsvRangeText = $"{minY} 〜 {maxY} 年 ({summary.OfficialCsvCount} 件)";
            HolidayCalendarCsvUpdatedText = summary.OfficialCsvImportedAtUtc is { } dt
                ? FormatUiDateTime(dt, "yyyy/MM/dd HH:mm")
                : "-";
        }
        else
        {
            HolidayCalendarCsvStatusText = "未取り込み (オフライン自動計算を使用中)";
            HolidayCalendarCsvRangeText = "-";
            HolidayCalendarCsvUpdatedText = "-";
        }

        HolidayCustomEntries.Clear();
        if (summary.CustomHolidays is not null)
        {
            foreach (DesktopCustomHolidayEntry entry in summary.CustomHolidays.OrderBy(x => x.Date, StringComparer.Ordinal))
            {
                HolidayCustomEntries.Add(new DesktopCustomHolidayRow(entry.Date, entry.Name));
            }
        }
        OnPropertyChanged(nameof(HasNoHolidayCustomEntries));

        HolidayExcludedEntries.Clear();
        if (summary.ExcludedDates is not null)
        {
            foreach (DesktopExcludedHolidayEntry entry in summary.ExcludedDates.OrderBy(x => x.Date, StringComparer.Ordinal))
            {
                HolidayExcludedEntries.Add(new DesktopExcludedHolidayRow(entry.Date, entry.Note ?? string.Empty));
            }
        }
        OnPropertyChanged(nameof(HasNoHolidayExcludedEntries));

        HolidayCalendarCountsText = $"カスタム休日: {HolidayCustomEntries.Count} 件 / 祝日除外日: {HolidayExcludedEntries.Count} 件";
    }

    /// <summary>
    /// [FormatHolidayWeekdayJa] <c>yyyy-MM-dd</c> 形式の日付文字列から日本の曜日 1 文字を返します。
    /// </summary>
    /// <param name="isoDate">日付文字列。</param>
    /// <returns>曜日 1 文字（不正時は <c>-</c>）。</returns>
    private static string FormatHolidayWeekdayJa(string isoDate)
    {
        if (!DateOnly.TryParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d))
        {
            return "-";
        }

        return d.DayOfWeek switch
        {
            DayOfWeek.Sunday => "日",
            DayOfWeek.Monday => "月",
            DayOfWeek.Tuesday => "火",
            DayOfWeek.Wednesday => "水",
            DayOfWeek.Thursday => "木",
            DayOfWeek.Friday => "金",
            DayOfWeek.Saturday => "土",
            _ => "-",
        };
    }

    /// <summary>
    /// [BuildHolidayPreviewRow] API プレビュー要素を表示用行モデルとソースバッジ配色へ変換します。
    /// </summary>
    /// <param name="item">API 応答のプレビュー要素。</param>
    /// <returns>表示用行モデル。</returns>
    private static DesktopHolidayPreviewRow BuildHolidayPreviewRow(DesktopHolidayCalendarPreviewItem item)
    {
        (string label, string bg, string border, string fg) = item.Source switch
        {
            "OfficialCsv" => ("内閣府CSV", "#064E3B", "#10B981", "#A7F3D0"),
            "Custom" => ("カスタム", "#78350F", "#F59E0B", "#FDE68A"),
            "Excluded" => ("除外", "#7F1D1D", "#EF4444", "#FECACA"),
            _ => ("自動計算", "#1E3A8A", "#3B82F6", "#BFDBFE"),
        };

        return new DesktopHolidayPreviewRow(
            item.Date,
            FormatHolidayWeekdayJa(item.Date),
            string.IsNullOrWhiteSpace(item.Name) ? "-" : item.Name,
            item.Source,
            label,
            bg,
            border,
            fg);
    }

    /// <summary>
    /// [LoadHolidayCalendarInternalAsync] 祝日カレンダー設定サマリーおよび現在対象年のプレビューを取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    private async Task LoadHolidayCalendarInternalAsync(CancellationToken ct)
    {
        IsClearHolidayCsvConfirmOpen = false;
        DesktopHolidayCalendarSummary? summary = await _apiClient.GetHolidayCalendarAsync(ct);
        if (summary is null)
        {
            HolidayCalendarErrorMessage = _apiClient.LastErrorMessage ?? "祝日カレンダー設定の取得に失敗しました。";
            return;
        }

        ApplyHolidayCalendarSummary(summary);
        await LoadHolidayPreviewInternalAsync(ct);
    }

    /// <summary>
    /// [LoadHolidayPreviewInternalAsync] 指定年の年間祝日プレビューを取得して一覧へ反映します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    private async Task LoadHolidayPreviewInternalAsync(CancellationToken ct)
    {
        int targetYear = HolidayPreviewYear;
        if (targetYear < HolidayMinYear || targetYear > HolidayMaxYear)
        {
            HolidayCalendarErrorMessage = $"対象年は {HolidayMinYear} 〜 {HolidayMaxYear} の範囲で入力してください。";
            return;
        }

        DesktopHolidayCalendarPreviewResponse? preview = await _apiClient.GetHolidayCalendarPreviewAsync(targetYear, ct);
        if (preview is null)
        {
            HolidayCalendarErrorMessage = _apiClient.LastErrorMessage ?? "祝日プレビューの取得に失敗しました。";
            return;
        }

        HolidayPreviewRows.Clear();
        if (preview.Items is not null)
        {
            foreach (DesktopHolidayCalendarPreviewItem item in preview.Items)
            {
                HolidayPreviewRows.Add(BuildHolidayPreviewRow(item));
            }
        }
        OnPropertyChanged(nameof(HasNoHolidayPreviewRows));
    }

    /// <summary>
    /// [LoadHolidayCalendarAsync] 祝日カレンダー設定サマリーと年間プレビューを再読み込みします。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task LoadHolidayCalendarAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearHolidayCalendarMessages();
        await LoadHolidayCalendarInternalAsync(ct);
    });

    /// <summary>
    /// [LoadHolidayPreviewAsync] 対象年の年間祝日プレビューを更新します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task LoadHolidayPreviewAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearHolidayCalendarMessages();
        await LoadHolidayPreviewInternalAsync(ct);
    });

    /// <summary>
    /// [UploadHolidayCsvAsync] ファイルピッカーで選択した <c>syukujitsu.csv</c> をアップロードして取り込みます。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task UploadHolidayCsvAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanAdminister || IsHolidayCalendarBusy || PickHolidayCsvFileAsync is null)
        {
            return;
        }

        ClearHolidayCalendarMessages();
        (string FileName, byte[] Bytes)? picked = await PickHolidayCsvFileAsync();
        if (picked is null)
        {
            return;
        }

        if (picked.Value.Bytes.Length > HolidayCsvMaxBytes)
        {
            HolidayCalendarErrorMessage = $"CSV ファイルサイズが上限 ({HolidayCsvMaxBytes / 1024} KB) を超えています。";
            return;
        }

        IsHolidayCalendarBusy = true;
        try
        {
            DesktopHolidayCalendarCsvImportResponse? res =
                await _apiClient.ImportHolidayCalendarCsvAsync(picked.Value.Bytes, $"upload:{picked.Value.FileName}", ct);
            if (res is null)
            {
                HolidayCalendarErrorMessage = _apiClient.LastErrorMessage ?? "CSV ファイルの取り込みに失敗しました。";
                return;
            }

            ApplyHolidayCalendarSummary(res.Summary);
            await LoadHolidayPreviewInternalAsync(ct);
            HolidayCalendarFeedbackMessage = string.IsNullOrWhiteSpace(res.Message)
                ? "内閣府 CSV を取り込みました。"
                : res.Message;
        }
        finally
        {
            IsHolidayCalendarBusy = false;
        }
    });

    /// <summary>
    /// [FetchCabinetOfficeHolidayCsvAsync] 手動操作で内閣府公式サイトから最新 <c>syukujitsu.csv</c> を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task FetchCabinetOfficeHolidayCsvAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanAdminister || IsHolidayCalendarBusy)
        {
            return;
        }

        ClearHolidayCalendarMessages();
        IsHolidayCalendarBusy = true;
        try
        {
            DesktopHolidayCalendarCsvImportResponse? res = await _apiClient.FetchCabinetOfficeHolidayCsvAsync(ct);
            if (res is null)
            {
                HolidayCalendarErrorMessage = _apiClient.LastErrorMessage ?? "内閣府 CSV の取得に失敗しました。";
                return;
            }

            ApplyHolidayCalendarSummary(res.Summary);
            await LoadHolidayPreviewInternalAsync(ct);
            HolidayCalendarFeedbackMessage = string.IsNullOrWhiteSpace(res.Message)
                ? "内閣府から最新 CSV を取得して取り込みました。"
                : res.Message;
        }
        finally
        {
            IsHolidayCalendarBusy = false;
        }
    });

    /// <summary>
    /// [RequestClearHolidayCsv] 取り込み済み CSV クリアのインライン確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestClearHolidayCsv()
    {
        if (!CanAdminister || IsHolidayCalendarBusy || !HasHolidayOfficialCsv)
        {
            return;
        }

        ClearHolidayCalendarMessages();
        IsClearHolidayCsvConfirmOpen = true;
    }

    /// <summary>
    /// [CancelClearHolidayCsv] 取り込み済み CSV クリアのインライン確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelClearHolidayCsv()
    {
        IsClearHolidayCsvConfirmOpen = false;
    }

    /// <summary>
    /// [ConfirmClearHolidayCsvAsync] 取り込み済み内閣府 CSV を削除して自動計算ベースへ戻します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task ConfirmClearHolidayCsvAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanAdminister || IsHolidayCalendarBusy)
        {
            return;
        }

        IsClearHolidayCsvConfirmOpen = false;
        ClearHolidayCalendarMessages();
        IsHolidayCalendarBusy = true;
        try
        {
            DesktopHolidayCalendarSummary? summary = await _apiClient.ClearHolidayCalendarCsvAsync(ct);
            if (summary is null)
            {
                HolidayCalendarErrorMessage = _apiClient.LastErrorMessage ?? "取り込み済み CSV のクリアに失敗しました。";
                return;
            }

            ApplyHolidayCalendarSummary(summary);
            await LoadHolidayPreviewInternalAsync(ct);
            HolidayCalendarFeedbackMessage = "取り込み済みの内閣府 CSV をクリアしました。";
        }
        finally
        {
            IsHolidayCalendarBusy = false;
        }
    });

    /// <summary>
    /// [UpdateHolidayCountsText] カスタム休日・祝日除外日の登録件数サマリー文字列を更新します。
    /// </summary>
    private void UpdateHolidayCountsText()
    {
        HolidayCalendarCountsText = $"カスタム休日: {HolidayCustomEntries.Count} 件 / 祝日除外日: {HolidayExcludedEntries.Count} 件";
    }

    /// <summary>
    /// [TryExpandHolidayDateRange] 開始日・終了日(任意)を検証し、対象期間の日付文字列一覧(両端含む)へ展開します。
    /// </summary>
    /// <param name="startRaw">開始日文字列(YYYY-MM-DD)。</param>
    /// <param name="endRaw">終了日文字列(任意・YYYY-MM-DD)。</param>
    /// <param name="today">当日日付(ローカル日付)。</param>
    /// <param name="dates">展開された日付一覧。</param>
    /// <param name="error">検証エラー時の日本語メッセージ。</param>
    /// <returns>検証成功時は true。</returns>
    private static bool TryExpandHolidayDateRange(
        string? startRaw,
        string? endRaw,
        DateOnly today,
        out List<string> dates,
        out string error)
    {
        dates = [];
        error = string.Empty;
        string startStr = (startRaw ?? string.Empty).Trim();
        string endStr = (endRaw ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(startStr))
        {
            error = "開始日を指定してください。";
            return false;
        }

        if (!DateOnly.TryParseExact(startStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly startDate))
        {
            error = "開始日は YYYY-MM-DD 形式で指定してください。";
            return false;
        }

        DateOnly endDate = startDate;
        if (!string.IsNullOrEmpty(endStr)
            && !DateOnly.TryParseExact(endStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out endDate))
        {
            error = "終了日は YYYY-MM-DD 形式で指定してください。";
            return false;
        }

        if (endDate < startDate)
        {
            error = "終了日は開始日以降の日付を指定してください。";
            return false;
        }

        if (startDate < today || endDate < today)
        {
            error = "過去の日付は新規追加できません。当日以降の日付を指定してください。";
            return false;
        }

        int dayCount = (endDate.DayNumber - startDate.DayNumber) + 1;
        if (dayCount > HolidayRangeMaxDays)
        {
            error = $"1 回の範囲指定は最大 {HolidayRangeMaxDays} 日間までです。";
            return false;
        }

        for (DateOnly cur = startDate; cur <= endDate; cur = cur.AddDays(1))
        {
            dates.Add(cur.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        return true;
    }

    /// <summary>
    /// [AddCustomHoliday] 入力されたカスタム休日(単日または開始日〜終了日)を検証のうえ一覧へ追加します。
    /// </summary>
    [RelayCommand]
    public void AddCustomHoliday()
    {
        if (!CanAdminister || IsHolidayCalendarBusy)
        {
            return;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        if (!TryExpandHolidayDateRange(HolidayCustomDateText, HolidayCustomEndDateText, today, out List<string> targetDates, out string rangeError))
        {
            HolidayCalendarErrorMessage = rangeError;
            return;
        }

        string name = (HolidayCustomNameText ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name))
        {
            HolidayCalendarErrorMessage = "カスタム休日の名称を入力してください。";
            return;
        }

        var existingDates = new HashSet<string>(HolidayCustomEntries.Select(x => x.Date), StringComparer.Ordinal);
        List<string> newDates = targetDates.Where(d => !existingDates.Contains(d)).ToList();
        int skippedCount = targetDates.Count - newDates.Count;
        if (newDates.Count == 0)
        {
            HolidayCalendarErrorMessage = "指定した日付はすべて既にカスタム休日へ登録されています。";
            return;
        }

        if (HolidayCustomEntries.Count + newDates.Count > HolidayEntryMaxCount)
        {
            HolidayCalendarErrorMessage = $"カスタム休日は最大 {HolidayEntryMaxCount} 件まで登録できます。";
            return;
        }

        ClearHolidayCalendarMessages();
        var sorted = HolidayCustomEntries
            .Concat(newDates.Select(d => new DesktopCustomHolidayRow(d, name)))
            .OrderBy(x => x.Date, StringComparer.Ordinal)
            .ToList();
        HolidayCustomEntries.Clear();
        foreach (DesktopCustomHolidayRow row in sorted)
        {
            HolidayCustomEntries.Add(row);
        }

        HolidayCustomDateText = string.Empty;
        HolidayCustomEndDateText = string.Empty;
        HolidayCustomNameText = string.Empty;
        OnPropertyChanged(nameof(HasNoHolidayCustomEntries));
        UpdateHolidayCountsText();
        if (skippedCount > 0)
        {
            HolidayCalendarFeedbackMessage = $"{newDates.Count} 件を追加しました。重複する {skippedCount} 件はスキップしました。";
        }
        else if (newDates.Count > 1)
        {
            HolidayCalendarFeedbackMessage = $"{newDates.Count} 件を追加しました。";
        }
    }

    /// <summary>
    /// [RemoveCustomHoliday] 指定されたカスタム休日行を一覧から削除します。
    /// </summary>
    /// <param name="row">削除対象行。</param>
    [RelayCommand]
    public void RemoveCustomHoliday(DesktopCustomHolidayRow? row)
    {
        if (row is null || !CanAdminister || IsHolidayCalendarBusy)
        {
            return;
        }

        HolidayCustomEntries.Remove(row);
        OnPropertyChanged(nameof(HasNoHolidayCustomEntries));
        UpdateHolidayCountsText();
    }

    /// <summary>
    /// [AddExcludedHoliday] 入力された祝日除外日(単日または開始日〜終了日)を検証のうえ一覧へ追加します。
    /// </summary>
    [RelayCommand]
    public void AddExcludedHoliday()
    {
        if (!CanAdminister || IsHolidayCalendarBusy)
        {
            return;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        if (!TryExpandHolidayDateRange(HolidayExcludedDateText, HolidayExcludedEndDateText, today, out List<string> targetDates, out string rangeError))
        {
            HolidayCalendarErrorMessage = rangeError;
            return;
        }

        string note = (HolidayExcludedNoteText ?? string.Empty).Trim();
        var existingDates = new HashSet<string>(HolidayExcludedEntries.Select(x => x.Date), StringComparer.Ordinal);
        List<string> newDates = targetDates.Where(d => !existingDates.Contains(d)).ToList();
        int skippedCount = targetDates.Count - newDates.Count;
        if (newDates.Count == 0)
        {
            HolidayCalendarErrorMessage = "指定した日付はすべて既に祝日除外日へ登録されています。";
            return;
        }

        if (HolidayExcludedEntries.Count + newDates.Count > HolidayEntryMaxCount)
        {
            HolidayCalendarErrorMessage = $"祝日除外日は最大 {HolidayEntryMaxCount} 件まで登録できます。";
            return;
        }

        ClearHolidayCalendarMessages();
        var sorted = HolidayExcludedEntries
            .Concat(newDates.Select(d => new DesktopExcludedHolidayRow(d, note)))
            .OrderBy(x => x.Date, StringComparer.Ordinal)
            .ToList();
        HolidayExcludedEntries.Clear();
        foreach (DesktopExcludedHolidayRow row in sorted)
        {
            HolidayExcludedEntries.Add(row);
        }

        HolidayExcludedDateText = string.Empty;
        HolidayExcludedEndDateText = string.Empty;
        HolidayExcludedNoteText = string.Empty;
        OnPropertyChanged(nameof(HasNoHolidayExcludedEntries));
        UpdateHolidayCountsText();
        if (skippedCount > 0)
        {
            HolidayCalendarFeedbackMessage = $"{newDates.Count} 件を追加しました。重複する {skippedCount} 件はスキップしました。";
        }
        else if (newDates.Count > 1)
        {
            HolidayCalendarFeedbackMessage = $"{newDates.Count} 件を追加しました。";
        }
    }

    /// <summary>
    /// [RemoveExcludedHoliday] 指定された祝日除外日行を一覧から削除します。
    /// </summary>
    /// <param name="row">削除対象行。</param>
    [RelayCommand]
    public void RemoveExcludedHoliday(DesktopExcludedHolidayRow? row)
    {
        if (row is null || !CanAdminister || IsHolidayCalendarBusy)
        {
            return;
        }

        HolidayExcludedEntries.Remove(row);
        OnPropertyChanged(nameof(HasNoHolidayExcludedEntries));
        UpdateHolidayCountsText();
    }

    /// <summary>
    /// [SaveHolidayCalendarAsync] カスタム休日および祝日除外日一覧を管理 API へ保存します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task SaveHolidayCalendarAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanAdminister || IsHolidayCalendarBusy)
        {
            return;
        }

        ClearHolidayCalendarMessages();
        IsHolidayCalendarBusy = true;
        try
        {
            var req = new DesktopHolidayCalendarUpdateRequest(
                HolidayCustomEntries.Select(x => new DesktopCustomHolidayEntry(x.Date, x.Name)).ToArray(),
                HolidayExcludedEntries.Select(x => new DesktopExcludedHolidayEntry(x.Date, x.Note)).ToArray());

            DesktopHolidayCalendarSummary? summary = await _apiClient.UpdateHolidayCalendarAsync(req, ct);
            if (summary is null)
            {
                IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                    ? _apiClient.LastErrorMessages
                    : [_apiClient.LastErrorMessage ?? "カスタム休日・除外日の保存に失敗しました。"];
                HolidayCalendarErrorMessage = string.Join(" / ", apiErrors);
                return;
            }

            ApplyHolidayCalendarSummary(summary);
            await LoadHolidayPreviewInternalAsync(ct);
            HolidayCalendarFeedbackMessage = "カスタム休日・除外日を保存しました。";
        }
        finally
        {
            IsHolidayCalendarBusy = false;
        }
    });
}

