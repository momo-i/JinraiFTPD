// ============================================================================
// ファイル名 : MainWindowViewModel.AdminUsers.cs
// 機能概要   : 管理者アカウント作成/パスワード変更/削除/ロック解除・アクティブ管理セッション制御ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// 管理者アカウント作成/パスワード変更/削除/ロック解除・アクティブ管理セッション制御ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    private static readonly AdminRoleOption DefaultAdminRoleOption = new("Operator", "運用管理者");

    /// <summary>SCR-042 管理者ロール選択肢一覧（内部値と日本語表示名の対応）です。</summary>
    public ObservableCollection<AdminRoleOption> AdminRoleOptions { get; } =
    [
        DefaultAdminRoleOption,
        new("Auditor", "監査閲覧者"),
        new("SuperAdmin", "最高管理者"),
    ];

    /// <summary>SCR-042 の管理者作成・パスワード変更で表示するパスワード要件案内文言です。</summary>
    public string AdminPasswordPolicyHint => AdminPasswordPolicy.PolicySummaryText;

    [ObservableProperty]
    private string _newAdminUsername = string.Empty;

    [ObservableProperty]
    private string _newAdminPassword = string.Empty;

    [ObservableProperty]
    private string _newAdminRole = "Operator";

    [ObservableProperty]
    private AdminRoleOption _selectedNewAdminRoleOption = DefaultAdminRoleOption;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdminUsersError))]
    private string _adminUsersErrorMessage = string.Empty;

    /// <summary>SCR-042 管理者アカウント管理の赤枠エラー表示有無を取得します。</summary>
    public bool HasAdminUsersError => !string.IsNullOrWhiteSpace(AdminUsersErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdminUsersFeedback))]
    private string _adminUsersFeedbackMessage = string.Empty;

    /// <summary>SCR-042 管理者アカウント管理の成功通知表示有無を取得します。</summary>
    public bool HasAdminUsersFeedback => !string.IsNullOrWhiteSpace(AdminUsersFeedbackMessage);

    [ObservableProperty]
    private bool _isAdminPasswordDialogOpen;

    [ObservableProperty]
    private Guid _adminPasswordTargetId;

    [ObservableProperty]
    private string _adminPasswordTargetUsername = string.Empty;

    [ObservableProperty]
    private string _adminChangePasswordNew = string.Empty;

    [ObservableProperty]
    private string _adminChangePasswordConfirm = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdminPasswordDialogError))]
    private string _adminPasswordDialogError = string.Empty;

    /// <summary>SCR-042 管理者パスワード変更パネル内のエラー表示有無を取得します。</summary>
    public bool HasAdminPasswordDialogError => !string.IsNullOrWhiteSpace(AdminPasswordDialogError);

    [ObservableProperty]
    private bool _isAdminDeleteConfirmVisible;

    [ObservableProperty]
    private Guid _adminDeleteTargetId;

    [ObservableProperty]
    private string _adminDeleteTargetUsername = string.Empty;

    [ObservableProperty]
    private string _adminDeleteConfirmMessage = string.Empty;


    [ObservableProperty]
    private bool _isRevokeOthersConfirmVisible;

    [ObservableProperty]
    private string _activeSessionsStatusMessage = string.Empty;

    public ObservableCollection<DesktopAdminUser> AdminUsers { get; } = [];
    public ObservableCollection<DesktopAdminUserRow> AdminUserRows { get; } = [];
    public ObservableCollection<DesktopActiveSessionRow> ActiveSessionRows { get; } = [];

    partial void OnSelectedNewAdminRoleOptionChanged(AdminRoleOption value)
    {
        if (value is not null && !string.Equals(NewAdminRole, value.Value, StringComparison.Ordinal))
        {
            NewAdminRole = value.Value;
        }
    }

    partial void OnNewAdminRoleChanged(string value)
    {
        AdminRoleOption? matched = AdminRoleOptions.FirstOrDefault(o =>
            string.Equals(o.Value, (value ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase));
        if (matched is not null && !Equals(SelectedNewAdminRoleOption, matched))
        {
            SelectedNewAdminRoleOption = matched;
        }
    }

    private void ClearAdminUsersError() => AdminUsersErrorMessage = string.Empty;

    private void SetAdminUsersErrors(IEnumerable<string> errors)
    {
        string[] lines = errors
            .Select(e => (e ?? string.Empty).Trim().TrimStart('・', '•').Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .Distinct(StringComparer.Ordinal)
            .Select(e => $"・{e}")
            .ToArray();
        AdminUsersErrorMessage = lines.Length == 0 ? string.Empty : string.Join("\n", lines);
    }

    private void SetAdminPasswordDialogErrors(IEnumerable<string> errors)
    {
        string[] lines = errors
            .Select(e => (e ?? string.Empty).Trim().TrimStart('・', '•').Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .Distinct(StringComparer.Ordinal)
            .Select(e => $"・{e}")
            .ToArray();
        AdminPasswordDialogError = lines.Length == 0 ? string.Empty : string.Join("\n", lines);
    }

    /// <summary>
    /// [CreateAdminUserAsync] 指定されたユーザー名・パスワード・ロールで新規管理者ユーザーを作成します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SuperAdmin 権限での実行を前提とします。事前検証および API 失敗時はセクション内赤枠へエラー表示します。
    /// </remarks>
    [RelayCommand]
    public Task CreateAdminUserAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearAdminUsersError();
        AdminUsersFeedbackMessage = string.Empty;

        string username = (NewAdminUsername ?? string.Empty).Trim();
        string role = string.IsNullOrWhiteSpace(NewAdminRole)
            ? SelectedNewAdminRoleOption?.Value ?? "Operator"
            : NewAdminRole.Trim();

        var errors = new List<string>();
        if (string.IsNullOrEmpty(username))
        {
            errors.Add("ユーザー名を入力してください。");
        }
        else
        {
            if (username.Any(c => (c >= '\x00' && c <= '\x1F') || c == '\x7F'))
            {
                errors.Add("ユーザー名に使用できない制御文字が含まれています。");
            }

            if (username.Length > 128)
            {
                errors.Add("ユーザー名は 128 文字以内で入力してください。");
            }

            if (!System.Text.RegularExpressions.Regex.IsMatch(username, @"^[a-zA-Z0-9._@-]+$"))
            {
                errors.Add("ユーザー名は半角英数字および記号 (._@-) のみ使用できます。");
            }
        }

        if (!AdminRoleHelper.IsValidRole(role))
        {
            errors.Add("ロールは 最高管理者・運用管理者・監査閲覧者 のいずれかを選択してください。");
        }

        errors.AddRange(AdminPasswordPolicy.Validate(NewAdminPassword, username));
        if (errors.Count > 0)
        {
            SetAdminUsersErrors(errors);
            return;
        }

        bool ok = await _apiClient.CreateAdminUserAsync(username, NewAdminPassword, role, ct);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "管理者アカウントの作成に失敗しました。"];
            SetAdminUsersErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        NewAdminUsername = string.Empty;
        NewAdminPassword = string.Empty;
        ClearAdminUsersError();
        AdminUsersFeedbackMessage = $"管理者アカウント '{username}' ({AdminRoleHelper.ToDisplayName(role)}) を作成しました。";
        OperationFeedback = AdminUsersFeedbackMessage;
        await LoadAdminUsersInternalAsync(ct);
    });

    /// <summary>
    /// [LoadAdminUsersAsync] 管理者ユーザー一覧を取得して AdminUserRows へ反映します。
    /// </summary>
    [RelayCommand]
    public Task LoadAdminUsersAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        await LoadAdminUsersInternalAsync(ct);
        OperationFeedback = $"管理者一覧を {AdminUserRows.Count} 件更新しました。";
    });

    /// <summary>
    /// [UnlockAdminUserAsync] 指定された管理者アカウントのロックを解除し一覧を再読み込みします（SuperAdmin 専用）。
    /// </summary>
    [RelayCommand]
    public Task UnlockAdminUserAsync(DesktopAdminUserRow? row, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (row is null)
        {
            return;
        }

        ClearAdminUsersError();
        AdminUsersFeedbackMessage = string.Empty;
        bool ok = await _apiClient.UnlockAdminUserAsync(row.Id, ct);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "管理者アカウントのロック解除に失敗しました。"];
            SetAdminUsersErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        await LoadAdminUsersInternalAsync(ct);
        ClearAdminUsersError();
        AdminUsersFeedbackMessage = $"管理者 '{row.Username}' のロックを解除しました。";
        OperationFeedback = AdminUsersFeedbackMessage;
    });

    /// <summary>
    /// [OpenAdminPasswordDialog] 指定された管理者のパスワード変更インラインパネルを開きます。
    /// </summary>
    /// <param name="row">対象管理者行。</param>
    [RelayCommand]
    public void OpenAdminPasswordDialog(DesktopAdminUserRow? row)
    {
        if (row is null || !CanAdminister)
        {
            return;
        }

        IsAdminDeleteConfirmVisible = false;
        AdminPasswordTargetId = row.Id;
        AdminPasswordTargetUsername = row.Username;
        AdminChangePasswordNew = string.Empty;
        AdminChangePasswordConfirm = string.Empty;
        AdminPasswordDialogError = string.Empty;
        IsAdminPasswordDialogOpen = true;
    }

    /// <summary>
    /// [CancelAdminPasswordDialog] 管理者パスワード変更パネルを閉じ入力値をクリアします。
    /// </summary>
    [RelayCommand]
    public void CancelAdminPasswordDialog()
    {
        IsAdminPasswordDialogOpen = false;
        AdminPasswordTargetId = Guid.Empty;
        AdminPasswordTargetUsername = string.Empty;
        AdminChangePasswordNew = string.Empty;
        AdminChangePasswordConfirm = string.Empty;
        AdminPasswordDialogError = string.Empty;
    }

    /// <summary>
    /// [ConfirmAdminPasswordChangeAsync] 入力された新パスワードと確認用パスワードを検証し、パスワード変更 API を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmAdminPasswordChangeAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!IsAdminPasswordDialogOpen || AdminPasswordTargetId == Guid.Empty)
        {
            return;
        }

        AdminPasswordDialogError = string.Empty;
        var errors = new List<string>(AdminPasswordPolicy.Validate(AdminChangePasswordNew, AdminPasswordTargetUsername));
        if (string.IsNullOrEmpty(AdminChangePasswordConfirm))
        {
            errors.Add("確認用パスワードを入力してください。");
        }
        else if (!string.IsNullOrEmpty(AdminChangePasswordNew) &&
                 !string.Equals(AdminChangePasswordNew, AdminChangePasswordConfirm, StringComparison.Ordinal))
        {
            errors.Add("新しいパスワードと確認用パスワードが一致しません。");
        }

        if (errors.Count > 0)
        {
            SetAdminPasswordDialogErrors(errors);
            return;
        }

        string targetName = AdminPasswordTargetUsername;
        DesktopAdminPasswordChangeResult? res = await _apiClient.ChangeAdminPasswordAsync(
            AdminPasswordTargetId,
            AdminChangePasswordNew,
            ct);
        if (res is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "パスワードの変更に失敗しました。"];
            SetAdminPasswordDialogErrors(apiErrors);
            return;
        }

        CancelAdminPasswordDialog();
        ClearAdminUsersError();
        AdminUsersFeedbackMessage = res.RevokedSessionsCount > 0
            ? $"管理者 '{targetName}' のパスワードを変更し、既存セッション {res.RevokedSessionsCount} 件を無効化しました。"
            : $"管理者 '{targetName}' のパスワードを変更しました。";
        OperationFeedback = AdminUsersFeedbackMessage;
        await LoadAdminUsersInternalAsync(ct);
        await LoadActiveSessionsInternalAsync(ct);
    });

    /// <summary>
    /// [RequestDeleteAdminUser] 指定された管理者の削除確認パネルを表示します。
    /// </summary>
    /// <param name="row">削除対象の管理者行。</param>
    [RelayCommand]
    public void RequestDeleteAdminUser(DesktopAdminUserRow? row)
    {
        if (row is null || !row.CanDelete)
        {
            return;
        }

        CancelAdminPasswordDialog();
        ClearAdminUsersError();
        AdminDeleteTargetId = row.Id;
        AdminDeleteTargetUsername = row.Username;
        AdminDeleteConfirmMessage = $"管理者アカウント '{row.Username}' を削除しますか？この操作は取り消せません。";
        IsAdminDeleteConfirmVisible = true;
    }

    /// <summary>
    /// [CancelDeleteAdminUser] 管理者削除の確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteAdminUser()
    {
        IsAdminDeleteConfirmVisible = false;
        AdminDeleteTargetId = Guid.Empty;
        AdminDeleteTargetUsername = string.Empty;
        AdminDeleteConfirmMessage = string.Empty;
    }

    /// <summary>
    /// [ConfirmDeleteAdminUserAsync] 確認後に管理者アカウント削除 API を実行し、一覧とセッション一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmDeleteAdminUserAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        Guid targetId = AdminDeleteTargetId;
        string targetName = AdminDeleteTargetUsername;
        IsAdminDeleteConfirmVisible = false;
        if (targetId == Guid.Empty)
        {
            return;
        }

        ClearAdminUsersError();
        AdminUsersFeedbackMessage = string.Empty;
        bool ok = await _apiClient.DeleteAdminUserAsync(targetId, ct);
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "管理者アカウントの削除に失敗しました。"];
            SetAdminUsersErrors(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        CancelDeleteAdminUser();
        ClearAdminUsersError();
        AdminUsersFeedbackMessage = $"管理者アカウント '{targetName}' を削除しました。";
        OperationFeedback = AdminUsersFeedbackMessage;
        await LoadAdminUsersInternalAsync(ct);
        await LoadActiveSessionsInternalAsync(ct);
    });

    /// <summary>
    /// [LoadActiveSessionsAsync] サーバーから現在アクティブな管理セッション一覧を取得し ActiveSessionRows へ反映します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadActiveSessionsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        await LoadActiveSessionsInternalAsync(ct);
        OperationFeedback = $"アクティブセッションを {ActiveSessionRows.Count} 件更新しました。";
    });

    /// <summary>
    /// [RevokeActiveSessionAsync] 指定されたアクティブセッションを強制ログアウトし、一覧を再読み込みします。
    /// </summary>
    /// <param name="row">対象のセッション行データ。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task RevokeActiveSessionAsync(DesktopActiveSessionRow? row, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (row is null || row.IsCurrentSession)
        {
            return;
        }

        bool ok = await _apiClient.RevokeSessionAsync(row.SessionId, ct);
        if (!ok)
        {
            OperationFeedback = _apiClient.LastErrorMessage ?? "セッションの強制ログアウトに失敗しました。";
            ActiveSessionsStatusMessage = OperationFeedback;
            return;
        }

        await LoadActiveSessionsInternalAsync(ct);
        OperationFeedback = $"管理者 '{row.Username}' のセッション ({row.SessionId}) を強制ログアウトしました。";
        ActiveSessionsStatusMessage = OperationFeedback;
    });

    /// <summary>
    /// [RequestRevokeOtherSessions] 自分以外の全セッション一括ログアウトの確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestRevokeOtherSessions()
    {
        IsRevokeOthersConfirmVisible = true;
    }

    /// <summary>
    /// [CancelRevokeOtherSessions] 自分以外の全セッション一括ログアウトの確認をキャンセルします。
    /// </summary>
    [RelayCommand]
    public void CancelRevokeOtherSessions()
    {
        IsRevokeOthersConfirmVisible = false;
    }

    /// <summary>
    /// [ConfirmRevokeOtherSessionsAsync] 確認後に自分以外の対象セッションを一括強制ログアウトします。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmRevokeOtherSessionsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsRevokeOthersConfirmVisible = false;
        int revoked = await _apiClient.RevokeOtherSessionsAsync(ct);
        if (revoked < 0)
        {
            OperationFeedback = _apiClient.LastErrorMessage ?? "他セッションの一括ログアウトに失敗しました。";
            ActiveSessionsStatusMessage = OperationFeedback;
            return;
        }

        await LoadActiveSessionsInternalAsync(ct);
        OperationFeedback = $"{revoked} 件の他セッションを強制ログアウトしました。";
        ActiveSessionsStatusMessage = OperationFeedback;
    });

    /// <summary>
    /// [LoadActiveSessionsInternalAsync] アクティブセッション一覧を取得して ActiveSessionRows へ整形反映します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    private async Task LoadActiveSessionsInternalAsync(CancellationToken ct)
    {
        IReadOnlyList<DesktopActiveAdminSession> list = await _apiClient.GetActiveSessionsAsync(ct);
        _cachedActiveSessions = list;
        RebuildActiveSessionRows();
    }

    /// <summary>
    /// [RebuildActiveSessionRows] キャッシュ済みアクティブセッション一覧を表示タイムゾーン付きで行コレクションへ反映します。
    /// </summary>
    private void RebuildActiveSessionRows()
    {
        ActiveSessionRows.Clear();
        foreach (DesktopActiveAdminSession s in _cachedActiveSessions)
        {
            string clientDisplay = string.Equals(s.ClientType, "Desktop", StringComparison.OrdinalIgnoreCase)
                ? "Desktop"
                : "Web UI";
            string displayName = !string.IsNullOrWhiteSpace(s.AdminUsername) ? s.AdminUsername : s.Username;
            ActiveSessionRows.Add(new DesktopActiveSessionRow(
                s.SessionId,
                s.AdminUserId,
                displayName,
                s.Role,
                s.ClientType,
                clientDisplay,
                s.RemoteIpAddress,
                FormatUiDateTime(s.CreatedAtUtc, "yyyy/MM/dd HH:mm:ss"),
                FormatUiDateTime(s.LastAccessedAtUtc, "yyyy/MM/dd HH:mm:ss"),
                s.IsCurrentSession,
                !s.IsCurrentSession,
                AdminRoleHelper.ToDisplayName(s.Role)));
        }

        ActiveSessionsStatusMessage = _apiClient.LastErrorMessage is { Length: > 0 } err
            ? err
            : $"アクティブセッション: {ActiveSessionRows.Count} 件";
    }

    private async Task LoadAdminUsersInternalAsync(CancellationToken ct)
    {
        IReadOnlyList<DesktopAdminUser> admins = await _apiClient.GetAdminUsersAsync(ct);
        AdminUsers.Clear();
        AdminUserRows.Clear();
        int superCount = admins.Count(a => string.Equals(a.Role, "SuperAdmin", StringComparison.OrdinalIgnoreCase));
        string currentUserTrimmed = (CurrentUsername ?? string.Empty).Trim();
        foreach (DesktopAdminUser a in admins)
        {
            AdminUsers.Add(a);
            bool isSelf = !string.IsNullOrWhiteSpace(currentUserTrimmed)
                && string.Equals(a.Username.Trim(), currentUserTrimmed, StringComparison.OrdinalIgnoreCase);
            bool isLastSuper = string.Equals(a.Role, "SuperAdmin", StringComparison.OrdinalIgnoreCase) && superCount <= 1;
            bool canDelete = CanAdminister && !isSelf && !isLastSuper;
            string deleteDisabledReason = isSelf
                ? "現在ログイン中の自分自身のアカウントは削除できません。"
                : (isLastSuper ? "最高管理者が 1 名のみのため削除できません。" : string.Empty);

            AdminUserRows.Add(new DesktopAdminUserRow(
                a.Id,
                a.Username,
                a.Role,
                a.TotpEnabled,
                a.FailedLoginCount,
                a.IsLocked,
                FormatLockStatusText(a.IsLocked, a.LockedUntilUtc),
                CanAdminister && a.IsLocked,
                AdminRoleHelper.ToDisplayName(a.Role),
                canDelete,
                deleteDisabledReason));
        }
    }

}
