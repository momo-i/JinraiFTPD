// ============================================================================
// ファイル名 : MainWindowViewModel.UsersAndGroups.cs
// 機能概要   : FTP ユーザー・グループ一覧表示・ソート・ステータス変更・ロック解除ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-26
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// FTP ユーザー・グループ一覧表示・ソート・ステータス変更・ロック解除ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    // SCR-020..022 Users / Groups
    [ObservableProperty]
    private string _newFtpUsername = string.Empty;

    [ObservableProperty]
    private string _newFtpPassword = string.Empty;

    [ObservableProperty]
    private string _newFtpHomePath = "/";

    [ObservableProperty]
    private string _newGroupName = string.Empty;

    [ObservableProperty]
    private string _newGroupDescription = string.Empty;

    [ObservableProperty]
    private DesktopUserGridRow? _selectedUserRow;

    [ObservableProperty]
    private bool _isAddWizardOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWizardStep1))]
    [NotifyPropertyChangedFor(nameof(IsWizardStep2))]
    [NotifyPropertyChangedFor(nameof(IsWizardStep3))]
    [NotifyPropertyChangedFor(nameof(IsWizardStep4))]
    [NotifyPropertyChangedFor(nameof(CanWizardGoBack))]
    [NotifyPropertyChangedFor(nameof(CanWizardGoNext))]
    private int _wizardStep = 1;

    public bool IsWizardStep1 => WizardStep == 1;
    public bool IsWizardStep2 => WizardStep == 2;
    public bool IsWizardStep3 => WizardStep == 3;
    public bool IsWizardStep4 => WizardStep == 4;
    public bool CanWizardGoBack => WizardStep > 1;
    public bool CanWizardGoNext => WizardStep < 4;

    [ObservableProperty]
    private DesktopFtpUser? _detailSelectedUser;

    [ObservableProperty]
    private string _detailLastLogonText = "-";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadUsers), nameof(UsersReloadButtonText))]
    private bool _isUsersLoading;

    /// <summary>SCR-020 の「再読込」ボタン押下可否を取得します。</summary>
    public bool CanReloadUsers => !IsUsersLoading;

    /// <summary>SCR-020 の「再読込」ボタン表示文言を取得します。</summary>
    public string UsersReloadButtonText => IsUsersLoading ? "読込中..." : "再読み込み";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsersError))]
    private string _usersErrorMessage = string.Empty;

    /// <summary>SCR-020 テーブル直上の赤枠エラー表示有無を取得します。</summary>
    public bool HasUsersError => !string.IsNullOrWhiteSpace(UsersErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsersFeedback))]
    private string _usersFeedbackMessage = string.Empty;

    /// <summary>SCR-020 テーブル直上の成功バナー表示有無を取得します。</summary>
    public bool HasUsersFeedback => !string.IsNullOrWhiteSpace(UsersFeedbackMessage);


    public ObservableCollection<DesktopFtpUser> Users { get; } = [];
    public ObservableCollection<DesktopFtpGroup> Groups { get; } = [];
    public ObservableCollection<DesktopFtpGroupDisplay> GroupDisplays { get; } = [];
    public ObservableCollection<DesktopUserGridRow> UserGridRows { get; } = [];
    public ObservableCollection<string> DetailIpPatterns { get; } = [];
    public ObservableCollection<string> UserLevelOptions { get; } = ["Root", "Super", "Normal", "Guest"];

    private string _userSortKey = "username";
    private bool _userSortAsc = true;


    /// <summary>
    /// [RebuildUserGridRows] 現在のソート条件に従ってFTPユーザー一覧グリッドの行データを再構築します。
    /// </summary>
    /// <remarks>
    /// 注意点：再構築前の選択ユーザーIDを可能な限り復元します。
    /// </remarks>
    private void RebuildUserGridRows()
    {
        var groupMap = Groups.ToDictionary(g => g.Id, g => g.Name);
        IEnumerable<DesktopFtpUser> ordered = _userSortKey switch
        {
            "userLevel" => _userSortAsc ? Users.OrderBy(u => u.UserLevel, StringComparer.OrdinalIgnoreCase) : Users.OrderByDescending(u => u.UserLevel, StringComparer.OrdinalIgnoreCase),
            "group" => _userSortAsc ? Users.OrderBy(u => ResolveGroupName(u, groupMap), StringComparer.OrdinalIgnoreCase) : Users.OrderByDescending(u => ResolveGroupName(u, groupMap), StringComparer.OrdinalIgnoreCase),
            "isEnabled" => _userSortAsc ? Users.OrderBy(u => u.IsEnabled) : Users.OrderByDescending(u => u.IsEnabled),
            "expiresAtUtc" => _userSortAsc ? Users.OrderBy(u => u.ExpiresAtUtc ?? DateTimeOffset.MaxValue) : Users.OrderByDescending(u => u.ExpiresAtUtc ?? DateTimeOffset.MinValue),
            "lastOnlineAtUtc" => _userSortAsc ? Users.OrderBy(u => u.LastOnlineAtUtc ?? DateTimeOffset.MinValue) : Users.OrderByDescending(u => u.LastOnlineAtUtc ?? DateTimeOffset.MinValue),
            "uploadedBytes" => _userSortAsc ? Users.OrderBy(u => u.UploadedBytes) : Users.OrderByDescending(u => u.UploadedBytes),
            "downloadedBytes" => _userSortAsc ? Users.OrderBy(u => u.DownloadedBytes) : Users.OrderByDescending(u => u.DownloadedBytes),
            _ => _userSortAsc ? Users.OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase) : Users.OrderByDescending(u => u.Username, StringComparer.OrdinalIgnoreCase),
        };

        Guid? prevSelected = SelectedUserRow?.Id;
        UserGridRows.Clear();
        foreach (DesktopFtpUser u in ordered)
        {
            UserGridRows.Add(new DesktopUserGridRow(
                u.Id,
                u.Username,
                string.IsNullOrWhiteSpace(u.UserLevel) ? "Normal" : u.UserLevel,
                ResolveGroupName(u, groupMap),
                u.IsEnabled ? "有効" : "無効",
                u.ExpiresAtUtc is { } exp ? FormatUiDateTime(exp, "yyyy/MM/dd") : "無期限",
                u.LastOnlineAtUtc is { } lastOn ? FormatUiDateTime(lastOn, "yyyy/MM/dd HH:mm") : "-",
                FormatBytes(u.UploadedBytes),
                FormatBytes(u.DownloadedBytes),
                u,
                u.IsLocked,
                FormatLockStatusText(u.IsLocked, u.LockedUntilUtc)));
        }

        if (prevSelected is not null)
        {
            SelectedUserRow = UserGridRows.FirstOrDefault(r => r.Id == prevSelected);
        }
    }

    private void ClearUsersMessages()
    {
        UsersErrorMessage = string.Empty;
        UsersFeedbackMessage = string.Empty;
    }

    private void SetUsersErrors(IEnumerable<string> errors)
    {
        string[] lines = errors
            .Select(e => (e ?? string.Empty).Trim().TrimStart('・', '•').Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .Distinct(StringComparer.Ordinal)
            .Select(e => $"・{e}")
            .ToArray();
        UsersFeedbackMessage = string.Empty;
        UsersErrorMessage = lines.Length == 0 ? string.Empty : string.Join("\n", lines);
    }

    private void SetUsersFeedback(string message)
    {
        string text = (message ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
        {
            UsersFeedbackMessage = string.Empty;
            return;
        }

        UsersErrorMessage = string.Empty;
        UsersFeedbackMessage = text;
        OperationFeedback = text;
    }

    /// <summary>
    /// [UnlockSelectedFtpUserAsync] 選択中の FTP ユーザーのアカウントロックを解除し一覧を再読み込みします。
    /// </summary>
    [RelayCommand]
    public Task UnlockSelectedFtpUserAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedUserRow is null)
        {
            SetUsersErrors(["操作対象のユーザーを選択してください。"]);
            return;
        }

        string uname = SelectedUserRow.Username;
        bool ok = await _apiClient.UnlockFtpUserAsync(SelectedUserRow.Id, ct);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "FTP ユーザーのロック解除に失敗しました。"];
            SetUsersErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SetUsersFeedback($"ユーザー '{uname}' のロックを解除しました。");
    });

    /// <summary>
    /// [FormatLockStatusText] ロック中フラグおよび解除予定時刻から表示用ステータス文字列を生成します。
    /// </summary>
    public static string FormatLockStatusText(bool isLocked, DateTimeOffset? lockedUntilUtc)
    {
        if (!isLocked)
        {
            return "正常";
        }

        if (!lockedUntilUtc.HasValue)
        {
            return "ロック中(無期限)";
        }

        TimeSpan remaining = lockedUntilUtc.Value - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            return "正常";
        }

        int totalMin = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        int hrs = totalMin / 60;
        int mins = totalMin % 60;
        return $"ロック中(残り {hrs}時間{mins}分)";
    }

    /// <summary>
    /// [ResolveGroupName] FTPユーザーが所属するグループID群から表示用のグループ名文字列を解決します。
    /// </summary>
    /// <param name="u">対象のFTPユーザー。</param>
    /// <param name="groupMap">グループIDとグループ名の対応辞書。</param>
    /// <returns>カンマ区切りのグループ名文字列（未所属時は "-"）。</returns>
    /// <remarks>
    /// 注意点：辞書に存在しないグループIDはGUID文字列表記にフォールバックします。
    /// </remarks>
    private static string ResolveGroupName(DesktopFtpUser u, Dictionary<Guid, string> groupMap)
    {
        if (u.GroupIds is null || u.GroupIds.Count == 0)
        {
            return "-";
        }

        string[] names = u.GroupIds
            .Select(id => groupMap.TryGetValue(id, out string? name) ? name : id.ToString("D"))
            .ToArray();
        return names.Length > 0 ? string.Join(", ", names) : "-";
    }

    /// <summary>
    /// [SortUsers] 指定されたソートキーでFTPユーザー一覧の並び替え順序を切り替え、グリッドを更新します。
    /// </summary>
    /// <param name="sortKey">並び替え対象の列キー（空白または null の場合は何もしません）。</param>
    /// <remarks>
    /// 注意点：同一キーが連続して指定された場合は昇順・降順を反転します。
    /// </remarks>
    [RelayCommand]
    public void SortUsers(string? sortKey)
    {
        if (string.IsNullOrWhiteSpace(sortKey)) return;
        if (_userSortKey == sortKey) _userSortAsc = !_userSortAsc;
        else { _userSortKey = sortKey; _userSortAsc = true; }
        RebuildUserGridRows();
    }

    /// <summary>
    /// [LoadUsersAsync] 管理APIからFTPユーザーおよびグループ一覧を再読込し、完了フィードバックを表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadUsersAsync(CancellationToken ct = default) =>
        RunSafeAsync(() => LoadUsersCoreAsync(showReloadFeedback: true, clearMessages: true, ct));

    /// <summary>
    /// [LoadUsersCoreAsync] 読込中状態とエラー/完了フィードバックを制御しながら FTP ユーザー一覧を再取得します。
    /// </summary>
    /// <param name="showReloadFeedback">完了時に時刻付き再読込フィードバックを表示する場合は <see langword="true"/>。</param>
    /// <param name="clearMessages">開始前に既存のエラー/通知を消去する場合は <see langword="true"/>。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    private async Task LoadUsersCoreAsync(bool showReloadFeedback, bool clearMessages, CancellationToken ct)
    {
        if (clearMessages)
        {
            ClearUsersMessages();
        }

        IsUsersLoading = true;
        try
        {
            IReadOnlyList<DesktopFtpGroup> groups = await _apiClient.GetGroupsAsync(ct);
            IReadOnlyList<DesktopFtpUser> list = await _apiClient.GetUsersAsync(ct);

            Groups.Clear();
            foreach (DesktopFtpGroup g in groups) Groups.Add(g);

            Users.Clear();
            foreach (DesktopFtpUser item in list) Users.Add(item);

            RebuildUserGridRows();
            RefreshGroupDisplays();
            if (showReloadFeedback)
            {
                string timeText = FormatUiDateTime(UtcNowProvider(), "HH:mm:ss");
                SetUsersFeedback($"FTPユーザー一覧を更新しました({timeText})");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string msg = _apiClient.LastErrorMessage ?? $"FTPユーザー一覧の取得に失敗しました: {ex.Message}";
            SetUsersErrors([msg]);
            OperationFeedback = msg;
        }
        finally
        {
            IsUsersLoading = false;
        }
    }

    /// <summary>
    /// [RefreshGroupDisplays] 現在のユーザー一覧から各グループの所属人数を集計し、GroupDisplays を更新します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private void RefreshGroupDisplays()
    {
        var memberCounts = new Dictionary<Guid, int>();
        foreach (DesktopFtpUser u in Users)
        {
            if (u.GroupIds is null) continue;
            foreach (Guid gid in u.GroupIds)
            {
                memberCounts[gid] = memberCounts.GetValueOrDefault(gid) + 1;
            }
        }

        GroupDisplays.Clear();
        foreach (DesktopFtpGroup item in Groups)
        {
            GroupDisplays.Add(new DesktopFtpGroupDisplay(
                item.Id,
                item.Name,
                item.Description,
                item.IsEnabled,
                memberCounts.GetValueOrDefault(item.Id),
                FormatGroupAccessSummary(item),
                item));
        }
    }

    /// <summary>
    /// [CreateUserAsync] 簡易入力フォームの内容でFTPユーザーを新規作成し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public Task CreateUserAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        bool ok = await _apiClient.CreateUserAsync(NewFtpUsername, NewFtpPassword, NewFtpHomePath, ct);
        if (!ok)
        {
            SetUsersErrors([_apiClient.LastErrorMessage ?? "ユーザー作成に失敗しました。"]);
            return;
        }

        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SetUsersFeedback($"ユーザー '{NewFtpUsername}' を作成しました。");
    });

    /// <summary>
    /// [DeleteSelectedUserAsync] 一覧で選択中のFTPユーザーを削除し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SelectedUserRow が未選択の場合はインラインエラーを表示して中断します。
    /// </remarks>
    [RelayCommand]
    public Task DeleteSelectedUserAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedUserRow is null)
        {
            SetUsersErrors(["操作対象のユーザーを選択してください。"]);
            return;
        }

        string uname = SelectedUserRow.Username;
        bool ok = await _apiClient.DeleteUserAsync(SelectedUserRow.Id, ct);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ユーザー削除に失敗しました。"];
            SetUsersErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        SelectedUserRow = null;
        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SetUsersFeedback($"ユーザー '{uname}' を削除しました。");
    });

    /// <summary>
    /// [EnableSelectedUserAsync] 一覧で選択中のFTPユーザーを有効化します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public Task EnableSelectedUserAsync(CancellationToken ct = default) => SetSelectedUserStatusAsync(true, ct);

    /// <summary>
    /// [DisableSelectedUserAsync] 一覧で選択中のFTPユーザーを無効化します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public Task DisableSelectedUserAsync(CancellationToken ct = default) => SetSelectedUserStatusAsync(false, ct);

    /// <summary>
    /// [SetSelectedUserStatusAsync] 選択中のFTPユーザーの有効・無効状態を更新します。
    /// </summary>
    /// <param name="enabled">有効にする場合は true、無効にする場合は false。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SelectedUserRow が null の場合はエラー領域へ案内を表示します。
    /// </remarks>
    private Task SetSelectedUserStatusAsync(bool enabled, CancellationToken ct) => RunSafeAsync(async () =>
    {
        if (SelectedUserRow is null)
        {
            SetUsersErrors(["操作対象のユーザーを選択してください。"]);
            return;
        }

        string uname = SelectedUserRow.Username;
        bool ok = await _apiClient.SetUserStatusAsync(SelectedUserRow.Id, enabled, ct);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ユーザー状態の変更に失敗しました。"];
            SetUsersErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SetUsersFeedback(enabled
            ? $"ユーザー '{uname}' を有効にしました。"
            : $"ユーザー '{uname}' を無効にしました。");
    });

    // 4-Step Add Wizard

    /// <summary>
    /// [LoadGroupsAsync] 管理APIからグループおよびユーザー一覧を読み込み、グループ表示コレクションを更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public Task LoadGroupsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IReadOnlyList<DesktopFtpGroup> list = await _apiClient.GetGroupsAsync(ct);
        IReadOnlyList<DesktopFtpUser> users = await _apiClient.GetUsersAsync(ct);
        Users.Clear();
        foreach (DesktopFtpUser u in users) Users.Add(u);
        Groups.Clear();
        foreach (DesktopFtpGroup item in list) Groups.Add(item);
        RefreshGroupDisplays();
        OperationFeedback = $"Loaded {Groups.Count} group(s).";
    });

    /// <summary>
    /// [CreateGroupAsync] 新規FTPグループを作成し、成功時は入力欄を初期化して一覧およびパネル内通知を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task CreateGroupAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearGroupModalMessages();
        string trimmedName = (NewGroupName ?? string.Empty).Trim();
        string trimmedDesc = (NewGroupDescription ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            SetGroupModalErrors(["グループ名を入力してください。"]);
            return;
        }

        bool ok = await _apiClient.CreateGroupAsync(trimmedName, trimmedDesc, ct, failOnDuplicate: true);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "グループの作成に失敗しました。"];
            SetGroupModalErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        NewGroupName = string.Empty;
        NewGroupDescription = string.Empty;
        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SetGroupModalFeedback($"グループ '{trimmedName}' を作成しました。");
    });

}
