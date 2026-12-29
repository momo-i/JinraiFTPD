// ============================================================================
// ファイル名 : MainWindowViewModel.AccessControl.cs
// 機能概要   : IPv4/IPv6 CIDR 統合ルール・接続許可時間帯・同時接続上限・グループ詳細編集・有効期限通知・期限アラート UI ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.ObjectModel;
using System.Net;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// 高度アクセス制御 UI（CIDR 統合ルール・接続許可時間帯・同時接続上限・グループ編集・有効期限通知・期限アラート）を担当する partial クラスです。
/// </summary>
public sealed partial class MainWindowViewModel
{
    private const int MaxIpRulesCount = 256;
    private const int MaxScheduleRulesCount = 64;
    private static readonly Regex s_startTimeRegex = new(@"^([01]\d|2[0-3]):[0-5]\d$", RegexOptions.Compiled);
    private static readonly Regex s_endTimeRegex = new(@"^(([01]\d|2[0-3]):[0-5]\d|24:00)$", RegexOptions.Compiled);

    public IReadOnlyList<NotificationSelectChoice> IpRuleActionOptions { get; } =
    [
        new("allow", "許可 (allow)"),
        new("deny", "拒否 (deny)"),
    ];

    public IReadOnlyList<NotificationSelectChoice> HolidayPolicyOptions { get; } =
    [
        new("Normal", "通常曜日として扱う (既定)"),
        new("DenyAllDay", "祝日は終日接続を拒否する"),
        new("TreatAsSunday", "祝日を日曜日と同じ時間帯で扱う"),
        new("AllowAllDay", "祝日は終日接続を許可する"),
    ];

    /// <summary>
    /// [ResolveHolidayPolicyOption] API が返す <c>HolidayPolicy</c> 値に対応する選択肢を解決します。
    /// </summary>
    /// <param name="policy">HolidayPolicy 文字列。</param>
    /// <returns>一致する選択肢（未一致時は既定の Normal）。</returns>
    private NotificationSelectChoice ResolveHolidayPolicyOption(string? policy) =>
        HolidayPolicyOptions.FirstOrDefault(o => string.Equals(o.Value, policy, StringComparison.OrdinalIgnoreCase))
        ?? HolidayPolicyOptions[0];

    // --- FTP ユーザー詳細モーダル用アクセス制御 ---
    [ObservableProperty] private int _detailMaxConcurrentConnections;
    public ObservableCollection<DesktopIpAccessRuleRow> DetailIpAccessRules { get; } = [];
    [ObservableProperty] private NotificationSelectChoice? _detailNewIpRuleAction;
    [ObservableProperty] private string _detailNewIpRuleCidr = string.Empty;
    [ObservableProperty] private string _detailNewIpRuleDescription = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailIpRuleError))]
    private string _detailIpRuleErrorMessage = string.Empty;
    public bool HasDetailIpRuleError => !string.IsNullOrWhiteSpace(DetailIpRuleErrorMessage);
    public bool HasNoDetailIpAccessRules => DetailIpAccessRules.Count == 0;

    [ObservableProperty] private bool _detailScheduleEnabled;
    [ObservableProperty] private string _detailScheduleTimeZoneId = string.Empty;
    [ObservableProperty] private NotificationSelectChoice? _detailScheduleHolidayPolicy;
    public ObservableCollection<DesktopAccessTimeWindowRow> DetailScheduleWindows { get; } = [];
    [ObservableProperty] private bool _detailSchedSun;
    [ObservableProperty] private bool _detailSchedMon = true;
    [ObservableProperty] private bool _detailSchedTue = true;
    [ObservableProperty] private bool _detailSchedWed = true;
    [ObservableProperty] private bool _detailSchedThu = true;
    [ObservableProperty] private bool _detailSchedFri = true;
    [ObservableProperty] private bool _detailSchedSat;
    [ObservableProperty] private string _detailSchedStartTime = "09:00";
    [ObservableProperty] private string _detailSchedEndTime = "18:00";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetailScheduleError))]
    private string _detailScheduleErrorMessage = string.Empty;
    public bool HasDetailScheduleError => !string.IsNullOrWhiteSpace(DetailScheduleErrorMessage);
    public bool HasNoDetailScheduleWindows => DetailScheduleWindows.Count == 0;

    // --- グループ詳細編集モーダル用 ---
    private Guid? _editingGroupId;
    [ObservableProperty] private bool _isGroupEditModalOpen;
    [ObservableProperty] private string _groupEditName = string.Empty;
    [ObservableProperty] private string _groupEditDescription = string.Empty;
    [ObservableProperty] private bool _groupEditIsEnabled = true;
    [ObservableProperty] private int _groupEditMaxConcurrentConnections;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroupEditError))]
    private string _groupEditErrorMessage = string.Empty;
    public bool HasGroupEditError => !string.IsNullOrWhiteSpace(GroupEditErrorMessage);

    public ObservableCollection<DesktopIpAccessRuleRow> GroupEditIpAccessRules { get; } = [];
    [ObservableProperty] private NotificationSelectChoice? _groupEditNewIpRuleAction;
    [ObservableProperty] private string _groupEditNewIpRuleCidr = string.Empty;
    [ObservableProperty] private string _groupEditNewIpRuleDescription = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroupEditIpRuleError))]
    private string _groupEditIpRuleErrorMessage = string.Empty;
    public bool HasGroupEditIpRuleError => !string.IsNullOrWhiteSpace(GroupEditIpRuleErrorMessage);
    public bool HasNoGroupEditIpAccessRules => GroupEditIpAccessRules.Count == 0;

    [ObservableProperty] private bool _groupEditScheduleEnabled;
    [ObservableProperty] private string _groupEditScheduleTimeZoneId = string.Empty;
    [ObservableProperty] private NotificationSelectChoice? _groupEditScheduleHolidayPolicy;
    public ObservableCollection<DesktopAccessTimeWindowRow> GroupEditScheduleWindows { get; } = [];
    [ObservableProperty] private bool _groupEditSchedSun;
    [ObservableProperty] private bool _groupEditSchedMon = true;
    [ObservableProperty] private bool _groupEditSchedTue = true;
    [ObservableProperty] private bool _groupEditSchedWed = true;
    [ObservableProperty] private bool _groupEditSchedThu = true;
    [ObservableProperty] private bool _groupEditSchedFri = true;
    [ObservableProperty] private bool _groupEditSchedSat;
    [ObservableProperty] private string _groupEditSchedStartTime = "09:00";
    [ObservableProperty] private string _groupEditSchedEndTime = "18:00";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroupEditScheduleError))]
    private string _groupEditScheduleErrorMessage = string.Empty;
    public bool HasGroupEditScheduleError => !string.IsNullOrWhiteSpace(GroupEditScheduleErrorMessage);
    public bool HasNoGroupEditScheduleWindows => GroupEditScheduleWindows.Count == 0;

    // --- サーバー設定用 (全体 CIDR ルール・アカウント有効期限通知) ---
    public ObservableCollection<DesktopIpAccessRuleRow> ServerIpAccessRules { get; } = [];
    [ObservableProperty] private NotificationSelectChoice? _serverNewIpRuleAction;
    [ObservableProperty] private string _serverNewIpRuleCidr = string.Empty;
    [ObservableProperty] private string _serverNewIpRuleDescription = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasServerIpRuleError))]
    private string _serverIpRuleErrorMessage = string.Empty;
    public bool HasServerIpRuleError => !string.IsNullOrWhiteSpace(ServerIpRuleErrorMessage);
    public bool HasNoServerIpAccessRules => ServerIpAccessRules.Count == 0;

    [ObservableProperty] private bool _settingAccountExpiryNotificationEnabled = true;
    [ObservableProperty] private string _settingAccountExpiryWarningDaysText = "7,3,1";
    [ObservableProperty] private int _settingAccountExpiryCheckIntervalMinutes = 60;

    // --- ダッシュボード期限アラート & モーダル用 ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDashboardExpiringAlert))]
    [NotifyPropertyChangedFor(nameof(DashboardExpiringAlertText))]
    private int _dashboardExpiringUsersCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDashboardExpiringAlert))]
    [NotifyPropertyChangedFor(nameof(DashboardExpiringAlertText))]
    private int _dashboardExpiredUsersCount;

    public bool HasDashboardExpiringAlert => DashboardExpiringUsersCount > 0 || DashboardExpiredUsersCount > 0;
    public string DashboardExpiringAlertText =>
        $"有効期限切れ: {DashboardExpiredUsersCount} 件 / 期限間近: {DashboardExpiringUsersCount} 件の FTP アカウントがあります。";

    [ObservableProperty] private bool _isExpiringUsersModalOpen;
    [ObservableProperty] private bool _isExpiringUsersLoading;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExpiringUsersError))]
    private string _expiringUsersErrorMessage = string.Empty;
    public bool HasExpiringUsersError => !string.IsNullOrWhiteSpace(ExpiringUsersErrorMessage);
    public ObservableCollection<DesktopExpiringUserRow> ExpiringUsers { get; } = [];
    public bool HasNoExpiringUsers => !IsExpiringUsersLoading && ExpiringUsers.Count == 0 && !HasExpiringUsersError;

    /// <summary>
    /// [FormatGroupAccessSummary] グループ一覧表示用のアクセス制御要約文字列を生成します。
    /// </summary>
    private static string FormatGroupAccessSummary(DesktopFtpGroup g)
    {
        string connText = g.MaxConcurrentConnections > 0 ? g.MaxConcurrentConnections.ToString() : "無制限";
        int ipCount = g.IpAccessRules?.Count ?? 0;
        int schedCount = g.AccessSchedule?.Rules?.Count ?? 0;
        string schedText = g.AccessSchedule?.Enabled == true ? $"有効 ({schedCount} 件)" : "無効";
        return $"同時接続上限: {connText} / IP ルール: {ipCount} 件 / 時間帯制限: {schedText}";
    }

    private static bool IsLikelyValidCidr(string raw)
    {
        string s = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(s)) return false;
        string[] parts = s.Split('/');
        if (parts.Length > 2) return false;
        if (!IPAddress.TryParse(parts[0], out IPAddress? addr)) return false;
        if (parts.Length == 1) return true;
        if (!int.TryParse(parts[1], out int prefix)) return false;
        int maxBits = addr.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? 128 : 32;
        return prefix >= 0 && prefix <= maxBits;
    }

    private static bool TryAddIpRule(
        ObservableCollection<DesktopIpAccessRuleRow> target,
        NotificationSelectChoice? actionChoice,
        string cidrInput,
        string descInput,
        Action<string> setError,
        Action clearInputs,
        Action notifyEmpty)
    {
        setError(string.Empty);
        if (target.Count >= MaxIpRulesCount)
        {
            setError("IP ルールは最大 256 件まで登録できます。");
            return false;
        }

        string cidr = (cidrInput ?? string.Empty).Trim();
        if (!IsLikelyValidCidr(cidr))
        {
            setError("有効な IPv4/IPv6 アドレスまたは CIDR 形式で入力してください。");
            return false;
        }

        string action = string.Equals(actionChoice?.Value, "deny", StringComparison.OrdinalIgnoreCase) ? "deny" : "allow";
        target.Add(new DesktopIpAccessRuleRow(action, cidr, (descInput ?? string.Empty).Trim()));
        clearInputs();
        notifyEmpty();
        return true;
    }

    private static bool TryAddScheduleWindow(
        ObservableCollection<DesktopAccessTimeWindowRow> target,
        bool[] dayFlags,
        string startInput,
        string endInput,
        Action<string> setError,
        Action notifyEmpty)
    {
        setError(string.Empty);
        if (target.Count >= MaxScheduleRulesCount)
        {
            setError("時間帯ルールは最大 64 件まで登録できます。");
            return false;
        }

        var days = new List<int>();
        for (int i = 0; i < dayFlags.Length; i++)
        {
            if (dayFlags[i]) days.Add(i);
        }

        if (days.Count == 0)
        {
            setError("曜日を 1 つ以上選択してください。");
            return false;
        }

        string start = (startInput ?? string.Empty).Trim();
        string end = (endInput ?? string.Empty).Trim();
        if (!s_startTimeRegex.IsMatch(start))
        {
            setError("開始時刻は 00:00 〜 23:59 の HH:mm 形式で入力してください。");
            return false;
        }

        if (!s_endTimeRegex.IsMatch(end))
        {
            setError("終了時刻は 00:00 〜 24:00 の HH:mm 形式で入力してください。");
            return false;
        }

        if (string.Equals(start, end, StringComparison.Ordinal))
        {
            setError("開始時刻と終了時刻には異なる時刻を指定してください。");
            return false;
        }

        var daySet = new HashSet<int>(days);
        int[] overlapDays = target
            .Where(r => string.Equals(r.StartTime, start, StringComparison.Ordinal)
                && string.Equals(r.EndTime, end, StringComparison.Ordinal))
            .SelectMany(r => r.DaysOfWeek)
            .Where(daySet.Contains)
            .Distinct()
            .Order()
            .ToArray();
        if (overlapDays.Length > 0)
        {
            setError($"同一の曜日・時間帯 ({FormatJapaneseWeekdays(overlapDays)} {start} 〜 {end}) は既に登録されています。");
            return false;
        }

        target.Add(new DesktopAccessTimeWindowRow(days, start, end));
        notifyEmpty();
        return true;
    }

    /// <summary>
    /// [FormatJapaneseWeekdays] 曜日番号配列を「火・水」形式の日本語表記へ整形します。
    /// </summary>
    /// <param name="days">曜日番号一覧(0=日 〜 6=土)。</param>
    /// <returns>「・」区切りの日本語曜日文字列。</returns>
    private static string FormatJapaneseWeekdays(IEnumerable<int> days) =>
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

    private static DesktopIpAccessRule[] ToIpRulePayload(IEnumerable<DesktopIpAccessRuleRow> rows) =>
        rows.Select(r => new DesktopIpAccessRule(
            r.Action,
            r.Cidr,
            string.IsNullOrWhiteSpace(r.Description) ? null : r.Description)).ToArray();

    private static DesktopAccessTimeSchedule ToSchedulePayload(
        bool enabled,
        string timeZoneId,
        IEnumerable<DesktopAccessTimeWindowRow> rows,
        NotificationSelectChoice? holidayPolicyChoice) =>
        new(
            enabled,
            (timeZoneId ?? string.Empty).Trim(),
            rows.Select(r => new DesktopAccessTimeWindow(r.DaysOfWeek.ToArray(), r.StartTime, r.EndTime)).ToArray(),
            string.IsNullOrWhiteSpace(holidayPolicyChoice?.Value) ? "Normal" : holidayPolicyChoice.Value);

    // --- ユーザー詳細モーダル ---
    private void LoadDetailAccessControlFields(DesktopFtpUser u)
    {
        DetailMaxConcurrentConnections = Math.Clamp(u.MaxConcurrentConnections, 0, 10000);
        DetailNewIpRuleAction ??= IpRuleActionOptions[0];
        DetailNewIpRuleCidr = string.Empty;
        DetailNewIpRuleDescription = string.Empty;
        DetailIpRuleErrorMessage = string.Empty;
        DetailIpAccessRules.Clear();
        if (u.IpAccessRules is not null)
        {
            foreach (DesktopIpAccessRule r in u.IpAccessRules)
            {
                DetailIpAccessRules.Add(new DesktopIpAccessRuleRow(r.Action, r.Cidr, r.Description ?? string.Empty));
            }
        }
        OnPropertyChanged(nameof(HasNoDetailIpAccessRules));

        DetailScheduleErrorMessage = string.Empty;
        DetailScheduleEnabled = u.AccessSchedule?.Enabled ?? false;
        DetailScheduleTimeZoneId = u.AccessSchedule?.TimeZoneId ?? string.Empty;
        DetailScheduleHolidayPolicy = ResolveHolidayPolicyOption(u.AccessSchedule?.HolidayPolicy);
        DetailScheduleWindows.Clear();
        if (u.AccessSchedule?.Rules is not null)
        {
            foreach (DesktopAccessTimeWindow w in u.AccessSchedule.Rules)
            {
                DetailScheduleWindows.Add(new DesktopAccessTimeWindowRow(w.DaysOfWeek, w.StartTime, w.EndTime));
            }
        }
        OnPropertyChanged(nameof(HasNoDetailScheduleWindows));
    }

    private DesktopIpAccessRule[] BuildDetailIpAccessRulesPayload() => ToIpRulePayload(DetailIpAccessRules);

    private DesktopAccessTimeSchedule BuildDetailAccessSchedulePayload() =>
        ToSchedulePayload(DetailScheduleEnabled, DetailScheduleTimeZoneId, DetailScheduleWindows, DetailScheduleHolidayPolicy);

    [RelayCommand]
    public void AddDetailIpAccessRule() => TryAddIpRule(
        DetailIpAccessRules,
        DetailNewIpRuleAction,
        DetailNewIpRuleCidr,
        DetailNewIpRuleDescription,
        msg => DetailIpRuleErrorMessage = msg,
        () =>
        {
            DetailNewIpRuleCidr = string.Empty;
            DetailNewIpRuleDescription = string.Empty;
        },
        () => OnPropertyChanged(nameof(HasNoDetailIpAccessRules)));

    [RelayCommand]
    public void RemoveDetailIpAccessRule(DesktopIpAccessRuleRow? row)
    {
        if (row is null) return;
        DetailIpAccessRules.Remove(row);
        OnPropertyChanged(nameof(HasNoDetailIpAccessRules));
    }

    partial void OnDetailSchedStartTimeChanged(string value) => DetailScheduleErrorMessage = string.Empty;
    partial void OnDetailSchedEndTimeChanged(string value) => DetailScheduleErrorMessage = string.Empty;
    partial void OnGroupEditSchedStartTimeChanged(string value) => GroupEditScheduleErrorMessage = string.Empty;
    partial void OnGroupEditSchedEndTimeChanged(string value) => GroupEditScheduleErrorMessage = string.Empty;

    /// <summary>
    /// [SetDetailScheduleAllDay] ユーザー詳細編集の接続許可時間帯の開始・終了時刻を終日 (00:00 〜 24:00) に設定します。
    /// </summary>
    [RelayCommand]
    public void SetDetailScheduleAllDay()
    {
        DetailSchedStartTime = "00:00";
        DetailSchedEndTime = "24:00";
        DetailScheduleErrorMessage = string.Empty;
    }

    /// <summary>
    /// [SetGroupEditScheduleAllDay] グループ詳細編集の接続許可時間帯の開始・終了時刻を終日 (00:00 〜 24:00) に設定します。
    /// </summary>
    [RelayCommand]
    public void SetGroupEditScheduleAllDay()
    {
        GroupEditSchedStartTime = "00:00";
        GroupEditSchedEndTime = "24:00";
        GroupEditScheduleErrorMessage = string.Empty;
    }

    [RelayCommand]
    public void AddDetailScheduleWindow() => TryAddScheduleWindow(
        DetailScheduleWindows,
        [DetailSchedSun, DetailSchedMon, DetailSchedTue, DetailSchedWed, DetailSchedThu, DetailSchedFri, DetailSchedSat],
        DetailSchedStartTime,
        DetailSchedEndTime,
        msg => DetailScheduleErrorMessage = msg,
        () => OnPropertyChanged(nameof(HasNoDetailScheduleWindows)));

    [RelayCommand]
    public void RemoveDetailScheduleWindow(DesktopAccessTimeWindowRow? row)
    {
        if (row is null) return;
        DetailScheduleWindows.Remove(row);
        OnPropertyChanged(nameof(HasNoDetailScheduleWindows));
    }

    // --- グループ詳細編集モーダル ---
    [RelayCommand]
    public void OpenGroupEditModal(Guid groupId)
    {
        DesktopFtpGroup? g = Groups.FirstOrDefault(x => x.Id == groupId);
        if (g is null) return;

        _editingGroupId = g.Id;
        GroupEditErrorMessage = string.Empty;
        GroupEditIpRuleErrorMessage = string.Empty;
        GroupEditScheduleErrorMessage = string.Empty;
        GroupEditName = g.Name;
        GroupEditDescription = g.Description ?? string.Empty;
        GroupEditIsEnabled = g.IsEnabled;
        GroupEditMaxConcurrentConnections = Math.Clamp(g.MaxConcurrentConnections, 0, 10000);
        GroupEditNewIpRuleAction ??= IpRuleActionOptions[0];
        GroupEditNewIpRuleCidr = string.Empty;
        GroupEditNewIpRuleDescription = string.Empty;

        GroupEditIpAccessRules.Clear();
        if (g.IpAccessRules is not null)
        {
            foreach (DesktopIpAccessRule r in g.IpAccessRules)
            {
                GroupEditIpAccessRules.Add(new DesktopIpAccessRuleRow(r.Action, r.Cidr, r.Description ?? string.Empty));
            }
        }
        OnPropertyChanged(nameof(HasNoGroupEditIpAccessRules));

        GroupEditScheduleEnabled = g.AccessSchedule?.Enabled ?? false;
        GroupEditScheduleTimeZoneId = g.AccessSchedule?.TimeZoneId ?? string.Empty;
        GroupEditScheduleHolidayPolicy = ResolveHolidayPolicyOption(g.AccessSchedule?.HolidayPolicy);
        GroupEditScheduleWindows.Clear();
        if (g.AccessSchedule?.Rules is not null)
        {
            foreach (DesktopAccessTimeWindow w in g.AccessSchedule.Rules)
            {
                GroupEditScheduleWindows.Add(new DesktopAccessTimeWindowRow(w.DaysOfWeek, w.StartTime, w.EndTime));
            }
        }
        OnPropertyChanged(nameof(HasNoGroupEditScheduleWindows));
        IsGroupEditModalOpen = true;
    }

    [RelayCommand]
    public void CloseGroupEditModal()
    {
        _editingGroupId = null;
        GroupEditErrorMessage = string.Empty;
        GroupEditIpRuleErrorMessage = string.Empty;
        GroupEditScheduleErrorMessage = string.Empty;
        IsGroupEditModalOpen = false;
    }

    [RelayCommand]
    public void AddGroupEditIpAccessRule() => TryAddIpRule(
        GroupEditIpAccessRules,
        GroupEditNewIpRuleAction,
        GroupEditNewIpRuleCidr,
        GroupEditNewIpRuleDescription,
        msg => GroupEditIpRuleErrorMessage = msg,
        () =>
        {
            GroupEditNewIpRuleCidr = string.Empty;
            GroupEditNewIpRuleDescription = string.Empty;
        },
        () => OnPropertyChanged(nameof(HasNoGroupEditIpAccessRules)));

    [RelayCommand]
    public void RemoveGroupEditIpAccessRule(DesktopIpAccessRuleRow? row)
    {
        if (row is null) return;
        GroupEditIpAccessRules.Remove(row);
        OnPropertyChanged(nameof(HasNoGroupEditIpAccessRules));
    }

    [RelayCommand]
    public void AddGroupEditScheduleWindow() => TryAddScheduleWindow(
        GroupEditScheduleWindows,
        [GroupEditSchedSun, GroupEditSchedMon, GroupEditSchedTue, GroupEditSchedWed, GroupEditSchedThu, GroupEditSchedFri, GroupEditSchedSat],
        GroupEditSchedStartTime,
        GroupEditSchedEndTime,
        msg => GroupEditScheduleErrorMessage = msg,
        () => OnPropertyChanged(nameof(HasNoGroupEditScheduleWindows)));

    [RelayCommand]
    public void RemoveGroupEditScheduleWindow(DesktopAccessTimeWindowRow? row)
    {
        if (row is null) return;
        GroupEditScheduleWindows.Remove(row);
        OnPropertyChanged(nameof(HasNoGroupEditScheduleWindows));
    }

    [RelayCommand]
    public Task SaveGroupEditModalAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (_editingGroupId is not { } groupId) return;
        GroupEditErrorMessage = string.Empty;
        string trimmedName = (GroupEditName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            GroupEditErrorMessage = "グループ名を入力してください。";
            return;
        }

        DesktopFtpGroupUpdate req = new(
            trimmedName,
            string.IsNullOrWhiteSpace(GroupEditDescription) ? string.Empty : GroupEditDescription.Trim(),
            GroupEditIsEnabled,
            Math.Clamp(GroupEditMaxConcurrentConnections, 0, 10000),
            ToIpRulePayload(GroupEditIpAccessRules),
            ToSchedulePayload(GroupEditScheduleEnabled, GroupEditScheduleTimeZoneId, GroupEditScheduleWindows, GroupEditScheduleHolidayPolicy));

        DesktopFtpGroup? updated = await _apiClient.UpdateGroupAsync(groupId, req, ct);
        if (updated is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "グループの保存に失敗しました。"];
            GroupEditErrorMessage = string.Join(" / ", apiErrors);
            return;
        }

        IsGroupEditModalOpen = false;
        _editingGroupId = null;
        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SetGroupModalFeedback($"グループ '{updated.Name}' の設定を保存しました。");
    });

    // --- サーバー設定 (全体 IP ルール・アカウント有効期限通知) ---
    [RelayCommand]
    public void AddServerIpAccessRule() => TryAddIpRule(
        ServerIpAccessRules,
        ServerNewIpRuleAction,
        ServerNewIpRuleCidr,
        ServerNewIpRuleDescription,
        msg => ServerIpRuleErrorMessage = msg,
        () =>
        {
            ServerNewIpRuleCidr = string.Empty;
            ServerNewIpRuleDescription = string.Empty;
        },
        () => OnPropertyChanged(nameof(HasNoServerIpAccessRules)));

    [RelayCommand]
    public void RemoveServerIpAccessRule(DesktopIpAccessRuleRow? row)
    {
        if (row is null) return;
        ServerIpAccessRules.Remove(row);
        OnPropertyChanged(nameof(HasNoServerIpAccessRules));
    }

    private void ApplyAccessControlSettingsToUi(DesktopServerSettings d)
    {
        ServerNewIpRuleAction ??= IpRuleActionOptions[0];
        ServerIpRuleErrorMessage = string.Empty;
        ServerIpAccessRules.Clear();
        if (d.ServerIpAccessRules is not null)
        {
            foreach (DesktopIpAccessRule r in d.ServerIpAccessRules)
            {
                ServerIpAccessRules.Add(new DesktopIpAccessRuleRow(r.Action, r.Cidr, r.Description ?? string.Empty));
            }
        }
        OnPropertyChanged(nameof(HasNoServerIpAccessRules));

        SettingAccountExpiryNotificationEnabled = d.AccountExpiryNotificationEnabled;
        SettingAccountExpiryWarningDaysText = d.AccountExpiryWarningDays is { Count: > 0 }
            ? string.Join(",", d.AccountExpiryWarningDays)
            : "7,3,1";
        SettingAccountExpiryCheckIntervalMinutes = Math.Clamp(
            d.AccountExpiryCheckIntervalMinutes > 0 ? d.AccountExpiryCheckIntervalMinutes : 60,
            5,
            1440);
    }

    private static bool TryParseWarningDaysText(string? raw, out int[] days, out string? error)
    {
        days = [];
        error = null;
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            days = [7, 3, 1];
            return true;
        }

        string[] parts = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 10)
        {
            error = "アカウント有効期限の事前通知日数は最大 10 件まで指定できます。";
            return false;
        }

        var list = new List<int>();
        foreach (string part in parts)
        {
            if (!int.TryParse(part, out int d) || d < 1 || d > 365)
            {
                error = "アカウント有効期限の事前通知日数は 1 〜 365 の整数をカンマ区切りで入力してください。";
                return false;
            }
            list.Add(d);
        }

        days = list.Distinct().OrderByDescending(x => x).ToArray();
        return true;
    }

    private DesktopServerSettings AttachAccessControlSettings(DesktopServerSettings baseSettings, int[] warningDays) => baseSettings with
    {
        ServerIpAccessRules = ToIpRulePayload(ServerIpAccessRules),
        AccountExpiryNotificationEnabled = SettingAccountExpiryNotificationEnabled,
        AccountExpiryWarningDays = warningDays,
        AccountExpiryCheckIntervalMinutes = Math.Clamp(SettingAccountExpiryCheckIntervalMinutes, 5, 1440),
    };

    // --- ダッシュボード期限アラート & モーダル ---
    private void ApplyDashboardExpiringCounts(DesktopDashboardServerInfo srv)
    {
        DashboardExpiringUsersCount = Math.Max(0, srv.ExpiringUsersCount);
        DashboardExpiredUsersCount = Math.Max(0, srv.ExpiredUsersCount);
    }

    [RelayCommand]
    public Task OpenExpiringUsersModalAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsExpiringUsersModalOpen = true;
        IsExpiringUsersLoading = true;
        ExpiringUsersErrorMessage = string.Empty;
        ExpiringUsers.Clear();
        OnPropertyChanged(nameof(HasNoExpiringUsers));
        try
        {
            IReadOnlyList<DesktopExpiringFtpUser> items = await _apiClient.GetExpiringUsersAsync(null, ct);
            foreach (DesktopExpiringFtpUser item in items)
            {
                bool isExpired = string.Equals(item.Status, "expired", StringComparison.OrdinalIgnoreCase);
                string expDisplay = FormatUiDateTime(item.ExpiresAtUtc, "yyyy/MM/dd HH:mm");
                string remDisplay = item.RemainingDays < 0
                    ? $"{Math.Abs(item.RemainingDays)} 日超過"
                    : $"{item.RemainingDays} 日";
                ExpiringUsers.Add(new DesktopExpiringUserRow(
                    item.UserId,
                    item.Username,
                    expDisplay,
                    remDisplay,
                    item.Status,
                    isExpired ? "期限切れ" : "期限間近",
                    isExpired ? "#7F1D1D" : "#78350F",
                    isExpired ? "#EF4444" : "#F59E0B",
                    isExpired ? "#FECACA" : "#FDE68A"));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ExpiringUsersErrorMessage = _apiClient.LastErrorMessage ?? $"対象アカウント一覧の取得に失敗しました: {ex.Message}";
        }
        finally
        {
            IsExpiringUsersLoading = false;
            OnPropertyChanged(nameof(HasNoExpiringUsers));
        }
    });

    [RelayCommand]
    public void CloseExpiringUsersModal()
    {
        IsExpiringUsersModalOpen = false;
        ExpiringUsersErrorMessage = string.Empty;
    }
}

