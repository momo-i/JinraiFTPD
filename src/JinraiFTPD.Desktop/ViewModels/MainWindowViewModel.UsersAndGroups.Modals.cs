// ============================================================================
// ファイル名 : MainWindowViewModel.UsersAndGroups.Modals.cs
// 機能概要   : FTP ユーザー追加ウィザード・グループ管理モーダル・詳細編集モーダルロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Security.Cryptography;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// FTP ユーザー追加ウィザード・グループ管理モーダル・詳細編集モーダルロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    private string _wizardUsername = string.Empty;

    [ObservableProperty]
    private string _wizardPassword = string.Empty;

    [ObservableProperty]
    private DesktopFtpGroup? _wizardSelectedGroup;

    [ObservableProperty]
    private string _wizardNewGroupName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWizardError))]
    private string _wizardErrorMessage = string.Empty;

    /// <summary>ユーザー追加ウィザード内のインラインエラー表示有無を取得します。</summary>
    public bool HasWizardError => !string.IsNullOrWhiteSpace(WizardErrorMessage);

    partial void OnWizardUsernameChanged(string value) => WizardErrorMessage = string.Empty;
    partial void OnWizardPasswordChanged(string value) => WizardErrorMessage = string.Empty;
    partial void OnWizardNewGroupNameChanged(string value) => WizardErrorMessage = string.Empty;

    [ObservableProperty]
    private bool _wizardLevelRoot;

    [ObservableProperty]
    private bool _wizardLevelSuper;

    [ObservableProperty]
    private bool _wizardLevelNormal = true;

    [ObservableProperty]
    private bool _wizardLevelGuest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWizardDefaultFs))]
    private bool _wizardUseCustomFs;

    public bool IsWizardDefaultFs
    {
        get => !WizardUseCustomFs;
        set => WizardUseCustomFs = !value;
    }

    [ObservableProperty]
    private string _wizardHomePath = "/";

    [ObservableProperty]
    private bool _wizardIgnoreIpCheck;

    [ObservableProperty]
    private bool _wizardIgnoreMaxUsers;

    [ObservableProperty]
    private bool _wizardBandwidthLimitEnabled;

    [ObservableProperty]
    private int _wizardBandwidthKbps;

    [ObservableProperty]
    private bool _wizardTempAccount;

    [ObservableProperty]
    private bool _isGroupModalOpen;

    [ObservableProperty]
    private DesktopFtpGroup? _groupModalSelectedGroup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroupModalError))]
    private string _groupModalErrorMessage = string.Empty;

    /// <summary>グループ変更・管理パネル内の赤枠エラー表示有無を取得します。</summary>
    public bool HasGroupModalError => !string.IsNullOrWhiteSpace(GroupModalErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroupModalFeedback))]
    private string _groupModalFeedbackMessage = string.Empty;

    /// <summary>グループ変更・管理パネル内の成功バナー表示有無を取得します。</summary>
    public bool HasGroupModalFeedback => !string.IsNullOrWhiteSpace(GroupModalFeedbackMessage);

    [ObservableProperty]
    private bool _isDetailModalOpen;


    [ObservableProperty]
    private string _detailPassword = string.Empty;

    [ObservableProperty]
    private DesktopFtpGroup? _detailSelectedGroup;

    [ObservableProperty]
    private string _detailInlineNewGroupName = string.Empty;

    [ObservableProperty]
    private string _detailUserLevel = "Normal";

    [ObservableProperty]
    private string _detailMemo = string.Empty;

    [ObservableProperty]
    private bool _detailHasExpiration;

    [ObservableProperty]
    private string _detailExpirationDateText = string.Empty;

    [ObservableProperty]
    private bool _detailIsEnabled = true;

    [ObservableProperty]
    private bool _detailIgnoreIpCheck;

    [ObservableProperty]
    private bool _detailIgnoreMaxUsers;

    [ObservableProperty]
    private int _detailDownloadKbps;

    [ObservableProperty]
    private int _detailUploadKbps;

    [ObservableProperty]
    private string _detailUploadedText = "0.00 KB";

    [ObservableProperty]
    private string _detailDownloadedText = "0.00 KB";

    [ObservableProperty]
    private string _detailNewIpPattern = string.Empty;

    [ObservableProperty]
    private string? _detailSelectedIpPattern;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailDefaultFs))]
    private bool _detailUseCustomFs;

    public bool IsDetailDefaultFs
    {
        get => !DetailUseCustomFs;
        set => DetailUseCustomFs = !value;
    }

    [ObservableProperty]
    private string _detailHomePath = "/";

    [ObservableProperty]
    private string _detailVfsSummary = string.Empty;


    /// <summary>
    /// [OpenAddWizard] ユーザー追加ウィザードの入力状態を初期化してモーダルを開きます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public void OpenAddWizard()
    {
        WizardStep = 1;
        WizardUsername = string.Empty;
        WizardPassword = string.Empty;
        WizardSelectedGroup = null;
        WizardNewGroupName = string.Empty;
        WizardLevelRoot = false;
        WizardLevelSuper = false;
        WizardLevelNormal = true;
        WizardLevelGuest = false;
        WizardUseCustomFs = false;
        WizardHomePath = "/";
        WizardIgnoreIpCheck = false;
        WizardIgnoreMaxUsers = false;
        WizardBandwidthLimitEnabled = false;
        WizardBandwidthKbps = 0;
        WizardTempAccount = false;
        WizardErrorMessage = string.Empty;
        IsAddWizardOpen = true;
    }

    /// <summary>
    /// [CloseAddWizard] ユーザー追加ウィザードモーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public void CloseAddWizard() => IsAddWizardOpen = false;

    /// <summary>
    /// [WizardPrev] ユーザー追加ウィザードのステップを1つ戻します。
    /// </summary>
    /// <remarks>
    /// 注意点：WizardStep が 1 以下の場合は変更しません。
    /// </remarks>
    [RelayCommand]
    public void WizardPrev()
    {
        WizardErrorMessage = string.Empty;
        if (WizardStep > 1) WizardStep--;
    }

    /// <summary>
    /// [ValidateWizardStep1] ユーザー追加ウィザード Step 1 の入力値をバックエンド仕様と同一ルールで検証します。
    /// </summary>
    /// <returns>エラーメッセージ（問題ない場合は <see langword="null"/>）。</returns>
    private string? ValidateWizardStep1()
    {
        string rawUser = WizardUsername ?? string.Empty;
        string trimmedUser = rawUser.Trim();
        if (string.IsNullOrWhiteSpace(rawUser))
        {
            return "ユーザー名は必須です。";
        }
        if (rawUser.Any(c => char.IsControl(c)))
        {
            return "ユーザー名に制御文字は使用できません。";
        }
        if (trimmedUser.Length is < 1 or > 128)
        {
            return "ユーザー名は 1〜128 文字で入力してください。";
        }
        if (!System.Text.RegularExpressions.Regex.IsMatch(trimmedUser, @"^[a-zA-Z0-9._-]+$"))
        {
            return "ユーザー名は半角英数字および記号 (._-) のみ使用できます。";
        }
        if (string.Equals(trimmedUser, "anonymous", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmedUser, "ftp", StringComparison.OrdinalIgnoreCase))
        {
            return "ユーザー名 'anonymous' および 'ftp' は匿名ログイン禁止のため使用できません。";
        }

        string password = WizardPassword ?? string.Empty;
        if (password.Length < 8)
        {
            return "パスワードは 8 文字以上で入力してください。";
        }
        if (password.Length > 128)
        {
            return "パスワードは 128 文字以下で入力してください。";
        }

        string rawGroup = WizardNewGroupName ?? string.Empty;
        string trimmedGroup = rawGroup.Trim();
        if (trimmedGroup.Length > 0)
        {
            if (rawGroup.Any(c => char.IsControl(c)))
            {
                return "グループ名に使用できない制御文字が含まれています。";
            }
            if (trimmedGroup.Length > 128)
            {
                return "グループ名は 128 文字以内で入力してください。";
            }
        }

        return null;
    }

    /// <summary>
    /// [WizardNext] 現在のステップ入力を検証した上でユーザー追加ウィザードの次ステップへ進みます。
    /// </summary>
    /// <remarks>
    /// 注意点：Step 1 ではユーザー名（文字種・長さ・予約名）・パスワード（8〜128 文字）・新規グループ名（任意）を検証します。
    /// </remarks>
    [RelayCommand]
    public void WizardNext()
    {
        WizardErrorMessage = string.Empty;
        if (WizardStep == 1)
        {
            string? err = ValidateWizardStep1();
            if (err is not null)
            {
                WizardErrorMessage = err;
                OperationFeedback = err;
                return;
            }
        }
        if (WizardStep < 4) WizardStep++;
    }

    /// <summary>
    /// [GenerateRandomFtpPassword] 暗号論的乱数生成器を用いて 14 文字の FTP ユーザーパスワードを生成します。
    /// </summary>
    private static string GenerateRandomFtpPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%";
        Span<char> buf = stackalloc char[14];
        for (int i = 0; i < buf.Length; i++)
        {
            buf[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        }
        return new string(buf);
    }

    /// <summary>
    /// [WizardAutoPassword] ユーザー追加ウィザード用の14文字ランダムパスワードを生成します。
    /// </summary>
    /// <remarks>
    /// 注意点：暗号論的乱数生成器を使用して WizardPassword を更新します。
    /// </remarks>
    [RelayCommand]
    public void WizardAutoPassword()
    {
        WizardPassword = GenerateRandomFtpPassword();
        WizardErrorMessage = string.Empty;
    }

    /// <summary>
    /// [DetailAutoPassword] FTPユーザー詳細編集パネル用の14文字ランダムパスワードを生成します。
    /// </summary>
    [RelayCommand]
    public void DetailAutoPassword()
    {
        DetailPassword = GenerateRandomFtpPassword();
    }

    /// <summary>
    /// [WizardFinishAsync] ユーザー追加ウィザードの入力内容で新規グループ（任意）およびFTPユーザーを作成します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：一時アカウント設定時は有効期限が現在UTC時刻から3日後に設定されます。
    /// </remarks>
    [RelayCommand]
    public Task WizardFinishAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        Guid? groupId = WizardSelectedGroup?.Id;
        if (!string.IsNullOrWhiteSpace(WizardNewGroupName))
        {
            DesktopFtpGroup? createdGroup = await _apiClient.CreateGroupReturningAsync(WizardNewGroupName.Trim(), string.Empty, ct);
            if (createdGroup is null)
            {
                string groupErr = _apiClient.LastErrorMessage ?? "新規グループの作成に失敗しました。";
                WizardErrorMessage = groupErr;
                OperationFeedback = groupErr;
                return;
            }
            groupId = createdGroup.Id;
        }

        string level = WizardLevelRoot ? "Root" : WizardLevelSuper ? "Super" : WizardLevelGuest ? "Guest" : "Normal";
        string home = WizardUseCustomFs && !string.IsNullOrWhiteSpace(WizardHomePath) ? WizardHomePath.Trim() : "/";
        int kbps = WizardBandwidthLimitEnabled ? Math.Max(0, WizardBandwidthKbps) : 0;
        DateTimeOffset? expiresAt = WizardTempAccount ? DateTimeOffset.UtcNow.AddDays(3) : null;

        DesktopFtpUser? created = await _apiClient.CreateUserDetailedAsync(new DesktopFtpUserUpsert(
            WizardUsername.Trim(),
            WizardPassword,
            true,
            home,
            kbps * 1024L,
            groupId is { } gid ? [gid] : null,
            level,
            expiresAt,
            kbps,
            kbps,
            WizardIgnoreIpCheck,
            WizardIgnoreMaxUsers,
            [],
            string.Empty), ct);

        if (created is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ユーザー作成に失敗しました。入力内容を確認してください。"];
            SetUsersErrors(apiErrors);
            WizardErrorMessage = apiErrors[0];
            OperationFeedback = apiErrors[0];
            return;
        }

        IsAddWizardOpen = false;
        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SelectedUserRow = UserGridRows.FirstOrDefault(r => r.Id == created.Id);
        SetUsersFeedback($"ユーザー '{created.Username}' を作成しました。");
    });

    // Group Modal
    private void ClearGroupModalMessages()
    {
        GroupModalErrorMessage = string.Empty;
        GroupModalFeedbackMessage = string.Empty;
    }

    private void SetGroupModalErrors(IEnumerable<string> errors)
    {
        string[] lines = errors
            .Select(e => (e ?? string.Empty).Trim().TrimStart('・', '•').Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .Distinct(StringComparer.Ordinal)
            .Select(e => $"・{e}")
            .ToArray();
        GroupModalFeedbackMessage = string.Empty;
        GroupModalErrorMessage = lines.Length == 0 ? string.Empty : string.Join("\n", lines);
    }

    private void SetGroupModalFeedback(string message)
    {
        string text = (message ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(text))
        {
            GroupModalFeedbackMessage = string.Empty;
            return;
        }

        GroupModalErrorMessage = string.Empty;
        GroupModalFeedbackMessage = text;
        OperationFeedback = text;
    }

    /// <summary>
    /// [OpenGroupModal] 選択中ユーザーの所属グループ変更モーダルを開きます。
    /// </summary>
    /// <remarks>
    /// 注意点：SelectedUserRow が未選択の場合はモーダルを開かず案内メッセージを設定します。
    /// </remarks>
    [RelayCommand]
    public void OpenGroupModal()
    {
        if (SelectedUserRow is null)
        {
            SetUsersErrors(["操作対象のユーザーを選択してください。"]);
            return;
        }

        ClearGroupModalMessages();
        Guid? gid = SelectedUserRow.Raw.GroupIds?.FirstOrDefault();
        GroupModalSelectedGroup = gid is { } g ? Groups.FirstOrDefault(x => x.Id == g) : null;
        IsGroupModalOpen = true;
    }

    /// <summary>
    /// [CloseGroupModal] 所属グループ変更モーダルを閉じ、モーダル内のメッセージをクリアします。
    /// </summary>
    [RelayCommand]
    public void CloseGroupModal()
    {
        ClearGroupModalMessages();
        IsGroupModalOpen = false;
    }

    /// <summary>
    /// [ApplyUserGroupChangeAsync] 選択中ユーザーの所属グループ変更をAPIへ送信して一覧およびパネル内通知を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ApplyUserGroupChangeAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedUserRow is null) return;
        ClearGroupModalMessages();
        Guid selectedUserId = SelectedUserRow.Id;
        string uname = SelectedUserRow.Username;
        DesktopFtpGroup? selectedGrp = GroupModalSelectedGroup;
        Guid[] gids = selectedGrp is not null ? [selectedGrp.Id] : [];
        bool ok = await _apiClient.SetUserGroupsAsync(selectedUserId, gids, ct);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "所属グループの変更に失敗しました。"];
            SetGroupModalErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        string msg = selectedGrp is not null
            ? $"ユーザー '{uname}' の所属グループを '{selectedGrp.Name}' に変更しました。"
            : $"ユーザー '{uname}' の所属グループを解除しました。";
        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SelectedUserRow = UserGridRows.FirstOrDefault(r => r.Id == selectedUserId);
        GroupModalSelectedGroup = selectedGrp is not null ? Groups.FirstOrDefault(x => x.Id == selectedGrp.Id) : null;
        SetGroupModalFeedback(msg);
        SetUsersFeedback(msg);
    });

    /// <summary>
    /// [DeleteGroupAsync] 指定されたIDのFTPグループを削除し、ユーザーおよびグループ一覧・パネル内通知を更新します。
    /// </summary>
    /// <param name="groupId">削除対象のグループID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task DeleteGroupAsync(Guid groupId, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearGroupModalMessages();
        string groupName = Groups.FirstOrDefault(g => g.Id == groupId)?.Name ?? groupId.ToString("D");
        bool ok = await _apiClient.DeleteGroupAsync(groupId, ct);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "グループの削除に失敗しました。"];
            SetGroupModalErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SetGroupModalFeedback($"グループ '{groupName}' を削除しました。");
    });

    // 2-Column User Management Detail Modal
    /// <summary>
    /// [OpenDetailModalAsync] 選択中ユーザーの詳細情報を読み込み、詳細編集モーダルを開きます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SelectedUserRow が未選択の場合はモーダルを開きません。
    /// </remarks>
    [RelayCommand]
    public Task OpenDetailModalAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedUserRow is null)
        {
            SetUsersErrors(["操作対象のユーザーを選択してください。"]);
            return;
        }

        await LoadDetailUserFieldsAsync(SelectedUserRow.Raw, ct);
        IsDetailModalOpen = true;
    });

    /// <summary>
    /// [OnDetailSelectedUserChanged] 詳細モーダル内で編集対象ユーザーが切り替えられた際に各入力フィールドを再読込します。
    /// </summary>
    /// <param name="value">新しく選択されたFTPユーザー。</param>
    /// <remarks>
    /// 注意点：モーダルが開いている場合のみ非同期読込を起動します。
    /// </remarks>
    partial void OnDetailSelectedUserChanged(DesktopFtpUser? value)
    {
        if (value is not null && IsDetailModalOpen)
        {
            _ = LoadDetailUserFieldsAsync(value, CancellationToken.None);
        }
    }

    /// <summary>
    /// [LoadDetailUserFieldsAsync] 指定されたFTPユーザーの属性値およびVFSマウントサマリを詳細編集フィールドへ展開します。
    /// </summary>
    /// <param name="u">読み込み対象のFTPユーザー。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：パスワード欄は空に初期化され、変更しない場合は維持されます。
    /// </remarks>
    private async Task LoadDetailUserFieldsAsync(DesktopFtpUser u, CancellationToken ct)
    {
        DetailSelectedUser = u;
        DetailLastLogonText = u.LastOnlineAtUtc is { } lastOnline
            ? FormatUiDateTime(lastOnline, "yyyy/MM/dd HH:mm")
            : "-";
        DetailPassword = string.Empty;
        Guid? gid = u.GroupIds?.FirstOrDefault();
        DetailSelectedGroup = gid is { } g ? Groups.FirstOrDefault(x => x.Id == g) : null;
        DetailUserLevel = string.IsNullOrWhiteSpace(u.UserLevel) ? "Normal" : u.UserLevel;
        DetailMemo = u.Memo ?? string.Empty;
        DetailHasExpiration = u.ExpiresAtUtc is not null;
        DetailExpirationDateText = u.ExpiresAtUtc?.ToString("yyyy-MM-dd") ?? string.Empty;
        DetailIsEnabled = u.IsEnabled;
        DetailIgnoreIpCheck = u.IgnoreIpCheck;
        DetailIgnoreMaxUsers = u.IgnoreMaxUsersLimit;
        DetailDownloadKbps = u.DownloadSpeedLimitKbps;
        DetailUploadKbps = u.UploadSpeedLimitKbps;
        DetailUploadedText = FormatBytes(u.UploadedBytes);
        DetailDownloadedText = FormatBytes(u.DownloadedBytes);
        DetailIpPatterns.Clear();
        if (u.AllowedIpPatterns is not null)
        {
            foreach (string p in u.AllowedIpPatterns) DetailIpPatterns.Add(p);
        }
        LoadDetailAccessControlFields(u);
        DetailUseCustomFs = !string.IsNullOrEmpty(u.HomeVirtualPath) && u.HomeVirtualPath != "/";
        DetailHomePath = string.IsNullOrWhiteSpace(u.HomeVirtualPath) ? "/" : u.HomeVirtualPath;

        IReadOnlyList<DesktopMount> mounts = await _apiClient.GetMountsAsync(ct);
        DetailVfsSummary = mounts.Count == 0
            ? "マウント未設定"
            : string.Join(", ", mounts.Select(m => $"{m.VirtualPath}({(m.IsReadOnly ? "RO" : "RW")})"));
        await LoadDetailUserSshKeysInternalAsync(u.Id, ct);
    }

    /// <summary>
    /// [CloseDetailModal] ユーザー詳細編集モーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：未保存の入力内容は確定されず、SSH 公開鍵管理の一時状態もクリアします。
    /// </remarks>
    [RelayCommand]
    public void CloseDetailModal()
    {
        ClearDetailUserSshKeyState();
        IsDetailModalOpen = false;
    }

    /// <summary>
    /// [AddDetailIpPattern] 詳細モーダルの許可IPパターンリストに入力パターンを追加します。
    /// </summary>
    /// <remarks>
    /// 注意点：空白のみの場合は追加しません。
    /// </remarks>
    [RelayCommand]
    public void AddDetailIpPattern()
    {
        if (string.IsNullOrWhiteSpace(DetailNewIpPattern)) return;
        DetailIpPatterns.Add(DetailNewIpPattern.Trim());
        DetailNewIpPattern = string.Empty;
    }

    /// <summary>
    /// [RemoveDetailIpPattern] 詳細モーダルの許可IPパターンリストから選択中のパターンを削除します。
    /// </summary>
    /// <remarks>
    /// 注意点：DetailSelectedIpPattern が null の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public void RemoveDetailIpPattern()
    {
        if (DetailSelectedIpPattern is not null)
        {
            DetailIpPatterns.Remove(DetailSelectedIpPattern);
        }
    }

    /// <summary>
    /// [InlineCreateGroupInDetailAsync] ユーザー詳細モーダル内から新規FTPグループを即時作成して選択状態にします。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：グループ名が空白のみの場合は処理を行いません。
    /// </remarks>
    [RelayCommand]
    public Task InlineCreateGroupInDetailAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(DetailInlineNewGroupName)) return;
        DesktopFtpGroup? created = await _apiClient.CreateGroupReturningAsync(DetailInlineNewGroupName.Trim(), string.Empty, ct);
        if (created is not null)
        {
            DetailInlineNewGroupName = string.Empty;
            await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
            DetailSelectedGroup = Groups.FirstOrDefault(g => g.Id == created.Id);
            SetUsersFeedback($"グループ '{created.Name}' を作成しました。");
        }
    });

    /// <summary>
    /// [ResetDetailTransferStatsAsync] 詳細モーダルで編集中のユーザーの累計転送量統計をリセットします。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：DetailSelectedUser が null の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public Task ResetDetailTransferStatsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (DetailSelectedUser is null) return;
        bool ok = await _apiClient.ResetUserStatsAsync(DetailSelectedUser.Id, ct);
        if (ok)
        {
            DetailUploadedText = "0.00 KB";
            DetailDownloadedText = "0.00 KB";
            await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
            SetUsersFeedback("累計転送量をリセットしました。");
        }
    });

    /// <summary>
    /// [JumpToAclFromDetail] ユーザー詳細モーダルを閉じ、VFS・マウント・ACL管理画面（SCR-030）へ遷移します。
    /// </summary>
    /// <remarks>
    /// 注意点：マウント一覧およびACL一覧の読込を非同期で開始します。
    /// </remarks>
    [RelayCommand]
    public void JumpToAclFromDetail()
    {
        IsDetailModalOpen = false;
        NavigateToScreenId("SCR-030");
        _ = LoadMountsAsync();
        _ = LoadAclsAsync();
    }

    /// <summary>
    /// [SaveDetailModalAsync] ユーザー詳細モーダルの編集内容を管理APIへ保存し、ユーザー一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：DetailSelectedUser が null の場合は何もしません。有効期限文字列が不正な場合は null として扱います。
    /// </remarks>
    [RelayCommand]
    public Task SaveDetailModalAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (DetailSelectedUser is null) return;
        DateTimeOffset? expiresAt = null;
        if (DetailHasExpiration && DateTimeOffset.TryParse(DetailExpirationDateText, out DateTimeOffset parsed))
        {
            expiresAt = parsed;
        }

        string home = DetailUseCustomFs && !string.IsNullOrWhiteSpace(DetailHomePath) ? DetailHomePath.Trim() : "/";
        Guid[] gids = DetailSelectedGroup is { } g ? [g.Id] : [];
        long bps = Math.Max(DetailDownloadKbps, DetailUploadKbps) * 1024L;

        bool ok = await _apiClient.UpdateUserDetailedAsync(DetailSelectedUser.Id, new DesktopFtpUserUpsert(
            DetailSelectedUser.Username,
            string.IsNullOrWhiteSpace(DetailPassword) ? null : DetailPassword,
            DetailIsEnabled,
            home,
            bps,
            gids,
            DetailUserLevel,
            expiresAt,
            DetailUploadKbps,
            DetailDownloadKbps,
            DetailIgnoreIpCheck,
            DetailIgnoreMaxUsers,
            [],
            DetailMemo,
            ResetTransferStats: false,
            MaxConcurrentConnections: Math.Clamp(DetailMaxConcurrentConnections, 0, 10000),
            IpAccessRules: BuildDetailIpAccessRulesPayload(),
            AccessSchedule: BuildDetailAccessSchedulePayload()), ct);

        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ユーザー詳細の保存に失敗しました。"];
            SetUsersErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        string savedName = DetailSelectedUser.Username;
        IsDetailModalOpen = false;
        await LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: false, ct);
        SetUsersFeedback($"ユーザー '{savedName}' の設定を保存しました。");
    });

}
