// ============================================================================
// ファイル名 : MainWindowViewModel.SmbCredentials.cs
// 機能概要   : SCR-032 SMB / CIFS 共通資格情報プロファイル管理の ViewModel ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// SMB / CIFS 共通資格情報プロファイル管理（SCR-032）ViewModel ロジック。
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// [DesktopSmbCredentialProfileRow] 資格情報プロファイル一覧の 1 行を表す表示用レコードです。
    /// </summary>
    public sealed record DesktopSmbCredentialProfileRow(
        DesktopSmbCredentialProfile Raw,
        Guid Id,
        string Name,
        string Username,
        string PasswordBadgeText,
        string PasswordBadgeBackground,
        string PasswordBadgeForeground,
        string ReferencedCountDisplay,
        string MemoDisplay);

    /// <summary>
    /// [DesktopSmbCredentialProfileOption] 共有フォームの資格情報プロファイル選択ドロップダウン項目です。
    /// </summary>
    public sealed record DesktopSmbCredentialProfileOption(Guid? Id, string DisplayLabel);

    private readonly List<DesktopSmbCredentialProfile> _smbCredentialProfilesCache = [];

    /// <summary>画面表示用の登録済み資格情報プロファイル一覧です。</summary>
    public ObservableCollection<DesktopSmbCredentialProfileRow> SmbCredentialProfileRows { get; } = [];

    /// <summary>共有登録・編集フォーム用の資格情報プロファイル選択肢一覧です。</summary>
    public ObservableCollection<DesktopSmbCredentialProfileOption> SmbCredentialProfileOptions { get; } =
    [
        new(null, "-- 資格情報プロファイルを選択 --"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSmbCredentials))]
    [NotifyPropertyChangedFor(nameof(IsSmbCredPasswordInputEnabled))]
    private bool _isSmbCredBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoSmbCredentialProfiles))]
    private bool _isSmbCredentialProfilesEmpty = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSmbCredEditingMode))]
    [NotifyPropertyChangedFor(nameof(ShowSmbCredClearPasswordOption))]
    [NotifyPropertyChangedFor(nameof(IsSmbCredPasswordInputEnabled))]
    private Guid? _editingSmbCredId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSmbCredClearPasswordOption))]
    private bool _smbCredEditingHasPassword;

    [ObservableProperty]
    private string _smbCredFormTitle = "資格情報プロファイルの新規登録";

    [ObservableProperty]
    private string _smbCredSaveButtonText = "プロファイルを登録";

    [ObservableProperty]
    private string _smbCredNameInput = string.Empty;

    [ObservableProperty]
    private string _smbCredUsernameInput = string.Empty;

    [ObservableProperty]
    private string _smbCredPasswordInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSmbCredPasswordInputEnabled))]
    private bool _smbCredClearPassword;

    [ObservableProperty]
    private string _smbCredMemoInput = string.Empty;

    [ObservableProperty]
    private string _smbCredPasswordHint = "暗号化保存されます。空パスワード共有の場合は空欄のまま登録できます。";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmbCredFeedback))]
    private string _smbCredFeedbackMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmbCredError))]
    private string _smbCredErrorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingDeleteSmbCred))]
    [NotifyPropertyChangedFor(nameof(PendingDeleteSmbCredPrompt))]
    private DesktopSmbCredentialProfileRow? _pendingDeleteSmbCredRow;

    /// <summary>最高管理者かつ非処理中の場合のみプロファイル編集・削除を許可します。</summary>
    public bool CanEditSmbCredentials => CanAdminister && !IsSmbCredBusy;

    /// <summary>最高管理者以外のロールでは閲覧専用案内を表示します。</summary>
    public bool ShowSmbCredentialsReadOnlyNotice => !CanAdminister;

    /// <summary>編集モード中かどうかを返します。</summary>
    public bool IsSmbCredEditingMode => EditingSmbCredId is not null;

    /// <summary>編集対象に保存済みパスワードがある場合のみ削除チェックボックスを表示します。</summary>
    public bool ShowSmbCredClearPasswordOption => EditingSmbCredId is not null && SmbCredEditingHasPassword;

    /// <summary>パスワード入力欄が編集可能かどうかを返します。</summary>
    public bool IsSmbCredPasswordInputEnabled => CanEditSmbCredentials && !(EditingSmbCredId is not null && SmbCredClearPassword);

    /// <summary>成功通知メッセージが存在するかどうかを返します。</summary>
    public bool HasSmbCredFeedback => !string.IsNullOrWhiteSpace(SmbCredFeedbackMessage);

    /// <summary>エラーメッセージが存在するかどうかを返します。</summary>
    public bool HasSmbCredError => !string.IsNullOrWhiteSpace(SmbCredErrorMessage);

    /// <summary>インライン削除確認ボックスを表示するかどうかを返します。</summary>
    public bool HasPendingDeleteSmbCred => PendingDeleteSmbCredRow is not null;

    /// <summary>プロファイルが 0 件かどうかを返します。</summary>
    public bool HasNoSmbCredentialProfiles => IsSmbCredentialProfilesEmpty;

    /// <summary>インライン削除確認メッセージ文字列を返します。</summary>
    public string PendingDeleteSmbCredPrompt => PendingDeleteSmbCredRow is { } target
        ? $"資格情報プロファイル「{target.Name}」({target.Username}) を削除しますか？ネットワーク共有から参照されている場合は削除できません。"
        : string.Empty;

    partial void OnSmbCredClearPasswordChanged(bool value)
    {
        if (value)
        {
            SmbCredPasswordInput = string.Empty;
        }
    }

    /// <summary>
    /// [LoadSmbCredentialProfilesAsync] サーバーから SMB 資格情報プロファイル一覧を読み込み表示と共有選択肢を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadSmbCredentialProfilesAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        SmbCredErrorMessage = string.Empty;
        IReadOnlyList<DesktopSmbCredentialProfile> list = await _apiClient.GetSmbCredentialProfilesAsync(ct);
        _smbCredentialProfilesCache.Clear();
        _smbCredentialProfilesCache.AddRange(list);
        RebuildSmbCredentialProfileCollections();
    });

    /// <summary>
    /// [EditSmbCredentialProfileRow] 指定行のプロファイルをフォームへ読み込み編集モードへ切り替えます。
    /// </summary>
    /// <param name="row">編集対象行。</param>
    [RelayCommand]
    public void EditSmbCredentialProfileRow(DesktopSmbCredentialProfileRow? row)
    {
        if (row is null || !CanAdminister)
        {
            return;
        }

        DesktopSmbCredentialProfile item = row.Raw;
        EditingSmbCredId = item.Id;
        SmbCredEditingHasPassword = item.HasPassword;
        SmbCredFormTitle = $"資格情報プロファイルを編集: {item.Name}";
        SmbCredSaveButtonText = "変更を保存";
        SmbCredNameInput = item.Name;
        SmbCredUsernameInput = item.Username;
        SmbCredPasswordInput = string.Empty;
        SmbCredClearPassword = false;
        SmbCredMemoInput = item.Memo ?? string.Empty;
        SmbCredPasswordHint = item.HasPassword
            ? "空欄のまま保存すると既存パスワードを維持します。変更する場合のみ新しいパスワードを入力してください。"
            : "現在パスワードは未登録です。必要な場合のみ入力してください。";
        SmbCredFeedbackMessage = string.Empty;
        SmbCredErrorMessage = string.Empty;
    }

    /// <summary>
    /// [CancelEditSmbCredentialProfile] 編集モードを終了しフォームを初期化します。
    /// </summary>
    [RelayCommand]
    public void CancelEditSmbCredentialProfile()
    {
        ResetSmbCredentialProfileForm();
    }

    /// <summary>
    /// [SaveSmbCredentialProfileAsync] 入力値で資格情報プロファイルを新規登録または更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveSmbCredentialProfileAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanAdminister || IsSmbCredBusy)
        {
            return;
        }

        string name = (SmbCredNameInput ?? string.Empty).Trim();
        string username = (SmbCredUsernameInput ?? string.Empty).Trim();
        string memo = (SmbCredMemoInput ?? string.Empty).Trim();
        List<string> validationErrors = [];
        if (string.IsNullOrEmpty(name))
        {
            validationErrors.Add("プロファイル名を入力してください。");
        }
        if (string.IsNullOrEmpty(username))
        {
            validationErrors.Add("ユーザー名を入力してください。");
        }
        if (validationErrors.Count > 0)
        {
            SmbCredFeedbackMessage = string.Empty;
            SmbCredErrorMessage = string.Join("\n", validationErrors);
            return;
        }

        bool clearPassword = EditingSmbCredId is not null && SmbCredClearPassword;
        string? password = (!clearPassword && !string.IsNullOrEmpty(SmbCredPasswordInput)) ? SmbCredPasswordInput : null;

        var req = new DesktopSmbCredentialProfileUpsertRequest(
            Name: name,
            Username: username,
            Password: password,
            ClearPassword: clearPassword,
            Memo: string.IsNullOrEmpty(memo) ? null : memo);

        IsSmbCredBusy = true;
        SmbCredFeedbackMessage = string.Empty;
        SmbCredErrorMessage = string.Empty;
        try
        {
            bool isEdit = EditingSmbCredId is not null;
            DesktopSmbCredentialProfile? saved = isEdit
                ? await _apiClient.UpdateSmbCredentialProfileAsync(EditingSmbCredId!.Value, req, ct)
                : await _apiClient.CreateSmbCredentialProfileAsync(req, ct);
            if (saved is null)
            {
                SmbCredErrorMessage = _apiClient.LastErrorMessages.Count > 0
                    ? FormatBulletLines(_apiClient.LastErrorMessages)
                    : (_apiClient.LastErrorMessage ?? "資格情報プロファイルの保存に失敗しました。");
                return;
            }

            SmbCredFeedbackMessage = isEdit ? "資格情報プロファイルを更新しました。" : "資格情報プロファイルを登録しました。";
            ResetSmbCredentialProfileForm();
            await LoadSmbCredentialProfilesAsync(ct);
            await LoadSmbSharesAsync(ct);
        }
        finally
        {
            IsSmbCredBusy = false;
        }
    });

    /// <summary>
    /// [RequestDeleteSmbCredentialProfileRow] 指定行のインライン削除確認ボックスを表示します。
    /// </summary>
    /// <param name="row">削除確認対象行。</param>
    [RelayCommand]
    public void RequestDeleteSmbCredentialProfileRow(DesktopSmbCredentialProfileRow? row)
    {
        if (row is null || !CanAdminister || IsSmbCredBusy)
        {
            return;
        }

        PendingDeleteSmbCredRow = row;
    }

    /// <summary>
    /// [CancelDeleteSmbCredentialProfileRow] インライン削除確認ボックスを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteSmbCredentialProfileRow()
    {
        PendingDeleteSmbCredRow = null;
    }

    /// <summary>
    /// [ConfirmDeleteSmbCredentialProfileRowAsync] インライン確認で確定された資格情報プロファイルを削除します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmDeleteSmbCredentialProfileRowAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopSmbCredentialProfileRow? target = PendingDeleteSmbCredRow;
        PendingDeleteSmbCredRow = null;
        if (target is null || !CanAdminister || IsSmbCredBusy)
        {
            return;
        }

        IsSmbCredBusy = true;
        SmbCredFeedbackMessage = string.Empty;
        SmbCredErrorMessage = string.Empty;
        try
        {
            bool ok = await _apiClient.DeleteSmbCredentialProfileAsync(target.Id, ct);
            if (!ok)
            {
                SmbCredErrorMessage = _apiClient.LastErrorMessages.Count > 0
                    ? FormatBulletLines(_apiClient.LastErrorMessages)
                    : (_apiClient.LastErrorMessage ?? "資格情報プロファイルの削除に失敗しました。");
                return;
            }

            if (EditingSmbCredId == target.Id)
            {
                ResetSmbCredentialProfileForm();
            }

            SmbCredFeedbackMessage = $"資格情報プロファイル「{target.Name}」を削除しました。";
            await LoadSmbCredentialProfilesAsync(ct);
            await LoadSmbSharesAsync(ct);
        }
        finally
        {
            IsSmbCredBusy = false;
        }
    });

    /// <summary>
    /// [ResetSmbCredentialProfileForm] 登録・編集フォームを初期状態へ戻します。
    /// </summary>
    private void ResetSmbCredentialProfileForm()
    {
        EditingSmbCredId = null;
        SmbCredEditingHasPassword = false;
        SmbCredFormTitle = "資格情報プロファイルの新規登録";
        SmbCredSaveButtonText = "プロファイルを登録";
        SmbCredNameInput = string.Empty;
        SmbCredUsernameInput = string.Empty;
        SmbCredPasswordInput = string.Empty;
        SmbCredClearPassword = false;
        SmbCredMemoInput = string.Empty;
        SmbCredPasswordHint = "暗号化保存されます。空パスワード共有の場合は空欄のまま登録できます。";
    }

    /// <summary>
    /// [RebuildSmbCredentialProfileCollections] 一覧行と共有フォーム用ドロップダウン選択肢を再構築します。
    /// </summary>
    private void RebuildSmbCredentialProfileCollections()
    {
        Guid? prevSelectedId = SelectedSmbCredentialProfileOption?.Id;

        SmbCredentialProfileRows.Clear();
        SmbCredentialProfileOptions.Clear();
        SmbCredentialProfileOptions.Add(new DesktopSmbCredentialProfileOption(null, "-- 資格情報プロファイルを選択 --"));

        foreach (DesktopSmbCredentialProfile p in _smbCredentialProfilesCache)
        {
            SmbCredentialProfileRows.Add(new DesktopSmbCredentialProfileRow(
                Raw: p,
                Id: p.Id,
                Name: p.Name,
                Username: p.Username,
                PasswordBadgeText: p.HasPassword ? "登録済み" : "未登録",
                PasswordBadgeBackground: p.HasPassword ? "#064E3B" : "#1E293B",
                PasswordBadgeForeground: p.HasPassword ? "#86EFAC" : "#94A3B8",
                ReferencedCountDisplay: $"{p.ReferencedShareCount} 件",
                MemoDisplay: string.IsNullOrWhiteSpace(p.Memo) ? "-" : p.Memo));

            string optLabel = string.IsNullOrWhiteSpace(p.Username) ? p.Name : $"{p.Name} ({p.Username})";
            SmbCredentialProfileOptions.Add(new DesktopSmbCredentialProfileOption(p.Id, optLabel));
        }

        IsSmbCredentialProfilesEmpty = SmbCredentialProfileRows.Count == 0;
        SyncSelectedSmbCredentialProfileOption(prevSelectedId);
    }

    /// <summary>
    /// [SyncSelectedSmbCredentialProfileOption] 指定 ID に一致するドロップダウン項目を選択状態へ同期します。
    /// </summary>
    private void SyncSelectedSmbCredentialProfileOption(Guid? targetId)
    {
        DesktopSmbCredentialProfileOption? matched = targetId is { } id
            ? SmbCredentialProfileOptions.FirstOrDefault(x => x.Id == id)
            : null;
        SelectedSmbCredentialProfileOption = matched ?? SmbCredentialProfileOptions.FirstOrDefault();
    }
}

