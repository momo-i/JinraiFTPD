// ============================================================================
// ファイル名 : MainWindowViewModel.SmbShares.cs
// 機能概要   : SCR-032 Windows サービス向け SMB/UNC ネットワーク共有管理の ViewModel ロジック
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
/// SMB/UNC ネットワーク共有管理（SCR-032）ViewModel ロジック。
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// [DesktopSmbShareRow] SCR-032 登録済み SMB/UNC 共有一覧の 1 行を表す表示用レコードです。
    /// </summary>
    public sealed record DesktopSmbShareRow(
        DesktopSmbShare Raw,
        Guid Id,
        string DisplayName,
        string VirtualDriveDisplay,
        bool HasVirtualDrive,
        string UncPath,
        string AuthSummaryDisplay,
        string CredentialBadgeText,
        string CredentialBadgeBackground,
        string CredentialBadgeForeground,
        string StatusBadgeText,
        string StatusBadgeBackground,
        string StatusBadgeBorder,
        string StatusBadgeForeground,
        string LastConnectedAtDisplay,
        string LastErrorDisplay,
        bool HasLastError,
        string FlagsDisplay,
        string ConnectButtonText,
        bool IsConnected);

    private readonly List<DesktopSmbShare> _smbSharesCache = [];
    private const string NoVirtualDriveLabel = "割り当てなし";

    /// <summary>仮想ドライブレター選択ドロップダウンの固定候補一覧です。</summary>
    public IReadOnlyList<string> SmbVirtualDriveLetterOptions { get; } =
    [
        NoVirtualDriveLabel,
        "A:", "B:", "C:", "D:", "E:", "F:", "G:", "H:", "I:", "J:", "K:", "L:", "M:",
        "N:", "O:", "P:", "Q:", "R:", "S:", "T:", "U:", "V:", "W:", "X:", "Y:", "Z:",
    ];

    /// <summary>画面表示用の登録済み SMB/UNC 共有一覧です。</summary>
    public ObservableCollection<DesktopSmbShareRow> SmbShareRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSmbShares))]
    [NotifyPropertyChangedFor(nameof(IsSmbPasswordInputEnabled))]
    private bool _isSmbShareBusy;

    [ObservableProperty]
    private bool _isSmbSharesEmpty = true;

    [ObservableProperty]
    private bool _isSmbPlatformUnsupported;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSmbEditingMode))]
    [NotifyPropertyChangedFor(nameof(ShowSmbClearPasswordOption))]
    [NotifyPropertyChangedFor(nameof(IsSmbPasswordInputEnabled))]
    private Guid? _editingSmbShareId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSmbClearPasswordOption))]
    private bool _smbEditingHasPassword;

    [ObservableProperty]
    private string _smbFormTitle = "ネットワーク共有の新規登録";

    [ObservableProperty]
    private string _smbSaveButtonText = "ネットワーク共有を登録";

    [ObservableProperty]
    private string _smbDisplayNameInput = string.Empty;

    [ObservableProperty]
    private string _smbUncPathInput = string.Empty;

    [ObservableProperty]
    private string _selectedSmbVirtualDriveLetter = NoVirtualDriveLabel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSmbAuthModeProfile))]
    [NotifyPropertyChangedFor(nameof(IsSmbAuthModeCustom))]
    [NotifyPropertyChangedFor(nameof(IsSmbAuthModeAnonymous))]
    [NotifyPropertyChangedFor(nameof(ShowSmbClearPasswordOption))]
    [NotifyPropertyChangedFor(nameof(IsSmbPasswordInputEnabled))]
    private string _smbAuthMode = "custom";

    [ObservableProperty]
    private DesktopSmbCredentialProfileOption? _selectedSmbCredentialProfileOption;

    [ObservableProperty]
    private string _smbUsernameInput = string.Empty;

    [ObservableProperty]
    private string _smbPasswordInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSmbPasswordInputEnabled))]
    private bool _smbClearPassword;

    [ObservableProperty]
    private string _smbPasswordHint = "任意。匿名共有またはマシンアカウントで接続する場合は空欄にしてください。";

    [ObservableProperty]
    private bool _smbEnabledInput = true;

    [ObservableProperty]
    private bool _smbAutoConnectInput = true;

    [ObservableProperty]
    private bool _smbConnectNowInput = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmbFeedback))]
    private string _smbFeedbackMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmbError))]
    private string _smbErrorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSmbTestResult))]
    private string _smbTestResultMessage = string.Empty;

    [ObservableProperty]
    private string _smbTestResultBackground = "#062E24";

    [ObservableProperty]
    private string _smbTestResultBorder = "#22C55E";

    [ObservableProperty]
    private string _smbTestResultForeground = "#86EFAC";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingDeleteSmbShare))]
    [NotifyPropertyChangedFor(nameof(PendingDeleteSmbSharePrompt))]
    private DesktopSmbShareRow? _pendingDeleteSmbShareRow;

    /// <summary>最高管理者かつ非処理中の場合のみ SMB 共有の登録・編集・削除・接続テスト・接続／切断を許可します。</summary>
    public bool CanEditSmbShares => CanAdminister && !IsSmbShareBusy;

    /// <summary>最高管理者以外のロールでは閲覧専用案内を表示します。</summary>
    public bool ShowSmbSharesReadOnlyNotice => !CanAdminister;

    /// <summary>編集モード中かどうかを返します。</summary>
    public bool IsSmbEditingMode => EditingSmbShareId is not null;

    /// <summary>認証方式が「資格情報プロファイルを使用」かどうかを返します。</summary>
    public bool IsSmbAuthModeProfile
    {
        get => string.Equals(SmbAuthMode, "profile", StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value)
            {
                SmbAuthMode = "profile";
            }
        }
    }

    /// <summary>認証方式が「この共有で個別に指定」かどうかを返します。</summary>
    public bool IsSmbAuthModeCustom
    {
        get => string.Equals(SmbAuthMode, "custom", StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value)
            {
                SmbAuthMode = "custom";
            }
        }
    }

    /// <summary>認証方式が「匿名 / マシンアカウント」かどうかを返します。</summary>
    public bool IsSmbAuthModeAnonymous
    {
        get => string.Equals(SmbAuthMode, "anonymous", StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value)
            {
                SmbAuthMode = "anonymous";
            }
        }
    }

    /// <summary>編集対象に保存済みパスワードがある場合のみ削除チェックボックスを表示します。</summary>
    public bool ShowSmbClearPasswordOption => IsSmbAuthModeCustom && EditingSmbShareId is not null && SmbEditingHasPassword;

    /// <summary>パスワード入力欄が編集可能かどうかを返します。</summary>
    public bool IsSmbPasswordInputEnabled => CanEditSmbShares && IsSmbAuthModeCustom && !(EditingSmbShareId is not null && SmbClearPassword);

    /// <summary>成功通知メッセージが存在するかどうかを返します。</summary>
    public bool HasSmbFeedback => !string.IsNullOrWhiteSpace(SmbFeedbackMessage);

    /// <summary>エラーメッセージが存在するかどうかを返します。</summary>
    public bool HasSmbError => !string.IsNullOrWhiteSpace(SmbErrorMessage);

    /// <summary>接続テスト結果メッセージが存在するかどうかを返します。</summary>
    public bool HasSmbTestResult => !string.IsNullOrWhiteSpace(SmbTestResultMessage);

    /// <summary>インライン削除確認ボックスを表示するかどうかを返します。</summary>
    public bool HasPendingDeleteSmbShare => PendingDeleteSmbShareRow is not null;

    /// <summary>インライン削除確認メッセージ文字列を返します。</summary>
    public string PendingDeleteSmbSharePrompt => PendingDeleteSmbShareRow is { } target
        ? $"ネットワーク共有「{target.DisplayName}」({target.UncPath}) を削除しますか？接続中の場合は切断してから定義を削除します。"
        : string.Empty;

    partial void OnSmbClearPasswordChanged(bool value)
    {
        if (value)
        {
            SmbPasswordInput = string.Empty;
        }
    }

    /// <summary>
    /// [LoadSmbSharesAsync] サーバーから登録済み SMB/UNC ネットワーク共有一覧を読み込み表示行を再構築します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadSmbSharesAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        SmbErrorMessage = string.Empty;
        IReadOnlyList<DesktopSmbShare> list = await _apiClient.GetSmbSharesAsync(ct);
        _smbSharesCache.Clear();
        _smbSharesCache.AddRange(list);
        if (list.Count > 0)
        {
            IsSmbPlatformUnsupported = !list[0].IsPlatformSupported;
        }

        RebuildSmbShareRows();
    });

    /// <summary>
    /// [EditSmbShareRow] 一覧行の定義をフォームへ読み込み編集モードへ切り替えます。
    /// </summary>
    /// <param name="row">編集対象の共有行。</param>
    [RelayCommand]
    public void EditSmbShareRow(DesktopSmbShareRow? row)
    {
        if (row is null || !CanAdminister)
        {
            return;
        }

        DesktopSmbShare item = row.Raw;
        EditingSmbShareId = item.Id;
        SmbEditingHasPassword = item.HasPassword;
        SmbFormTitle = $"ネットワーク共有を編集: {item.DisplayName}";
        SmbSaveButtonText = "変更を保存";
        SmbDisplayNameInput = item.DisplayName;
        SmbUncPathInput = item.UncPath;
        SelectedSmbVirtualDriveLetter = string.IsNullOrWhiteSpace(item.VirtualDriveLetter)
            ? NoVirtualDriveLabel
            : item.VirtualDriveLetter;
        SyncSelectedSmbCredentialProfileOption(item.CredentialProfileId);
        SmbUsernameInput = item.Username ?? string.Empty;
        SmbPasswordInput = string.Empty;
        SmbClearPassword = false;
        if (item.CredentialProfileId is not null)
        {
            SmbAuthMode = "profile";
        }
        else if (!string.IsNullOrWhiteSpace(item.Username) || item.HasPassword)
        {
            SmbAuthMode = "custom";
        }
        else
        {
            SmbAuthMode = "anonymous";
        }
        SmbEnabledInput = item.Enabled;
        SmbAutoConnectInput = item.AutoConnectOnStartup;
        SmbConnectNowInput = false;
        SmbPasswordHint = item.HasPassword
            ? "空欄のまま保存すると既存パスワードを維持します。変更する場合のみ新しいパスワードを入力してください。"
            : "現在パスワードは未登録です。必要な場合のみ入力してください。";
        SmbTestResultMessage = string.Empty;
        SmbFeedbackMessage = string.Empty;
        SmbErrorMessage = string.Empty;
    }

    /// <summary>
    /// [CancelEditSmbShare] 編集モードを終了しフォームを初期状態へリセットします。
    /// </summary>
    [RelayCommand]
    public void CancelEditSmbShare()
    {
        ResetSmbShareForm();
    }

    /// <summary>
    /// [TestSmbShareConnectionAsync] 保存前に現在の入力値で SMB/UNC 接続テストを実行し結果をインライン表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task TestSmbShareConnectionAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanAdminister || IsSmbShareBusy)
        {
            return;
        }

        string uncPath = (SmbUncPathInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(uncPath))
        {
            SetSmbTestResult(false, "UNC パスを入力してから接続テストを実行してください。", null);
            return;
        }

        IsSmbShareBusy = true;
        SmbErrorMessage = string.Empty;
        SmbTestResultMessage = string.Empty;
        try
        {
            Guid? profileId = null;
            string? username = null;
            string? password = null;

            if (IsSmbAuthModeProfile)
            {
                if (SelectedSmbCredentialProfileOption?.Id is not { } selectedId)
                {
                    SetSmbTestResult(false, "使用する資格情報プロファイルを選択してください。", null);
                    return;
                }
                profileId = selectedId;
            }
            else if (IsSmbAuthModeCustom)
            {
                string usernameTrimmed = (SmbUsernameInput ?? string.Empty).Trim();
                username = string.IsNullOrEmpty(usernameTrimmed) ? null : usernameTrimmed;
                password = !string.IsNullOrEmpty(SmbPasswordInput) ? SmbPasswordInput : null;
            }

            DesktopSmbShareActionResponse? res = await _apiClient.TestSmbShareConnectionAsync(
                new DesktopSmbShareTestRequest(uncPath, username, password, EditingSmbShareId, profileId),
                ct);
            if (res is null)
            {
                SetSmbTestResult(false, _apiClient.LastErrorMessage ?? "接続テストに失敗しました。", null);
                return;
            }

            SetSmbTestResult(res.Succeeded, res.Message, res.Win32ErrorCode);
        }
        finally
        {
            IsSmbShareBusy = false;
        }
    });

    /// <summary>
    /// [SaveSmbShareAsync] フォームの入力値でネットワーク共有を新規登録または更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：編集時にパスワード空欄かつ削除チェック OFF の場合は <c>Password = null, ClearPassword = false</c> を送信して既存パスワードを維持します。
    /// </remarks>
    [RelayCommand]
    public Task SaveSmbShareAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanAdminister || IsSmbShareBusy)
        {
            return;
        }

        string displayName = (SmbDisplayNameInput ?? string.Empty).Trim();
        string uncPath = (SmbUncPathInput ?? string.Empty).Trim();
        List<string> validationErrors = [];
        if (string.IsNullOrEmpty(displayName))
        {
            validationErrors.Add("表示名を入力してください。");
        }
        if (string.IsNullOrEmpty(uncPath))
        {
            validationErrors.Add("UNC パスを入力してください。");
        }
        if (IsSmbAuthModeProfile && SelectedSmbCredentialProfileOption?.Id is null)
        {
            validationErrors.Add("使用する資格情報プロファイルを選択してください。");
        }
        if (validationErrors.Count > 0)
        {
            SmbFeedbackMessage = string.Empty;
            SmbErrorMessage = string.Join("\n", validationErrors);
            return;
        }

        string? virtualDrive = string.IsNullOrWhiteSpace(SelectedSmbVirtualDriveLetter)
            || string.Equals(SelectedSmbVirtualDriveLetter, NoVirtualDriveLabel, StringComparison.Ordinal)
            ? null
            : SelectedSmbVirtualDriveLetter.Trim();

        Guid? profileId = null;
        string? username = null;
        string? password = null;
        bool clearPassword = false;

        if (IsSmbAuthModeProfile)
        {
            profileId = SelectedSmbCredentialProfileOption?.Id;
        }
        else if (IsSmbAuthModeAnonymous)
        {
            clearPassword = EditingSmbShareId is not null && SmbEditingHasPassword;
        }
        else
        {
            string usernameTrimmed = (SmbUsernameInput ?? string.Empty).Trim();
            username = string.IsNullOrEmpty(usernameTrimmed) ? null : usernameTrimmed;
            clearPassword = EditingSmbShareId is not null && SmbClearPassword;
            password = (!clearPassword && !string.IsNullOrEmpty(SmbPasswordInput)) ? SmbPasswordInput : null;
        }

        var req = new DesktopSmbShareUpsertRequest(
            DisplayName: displayName,
            UncPath: uncPath,
            Username: username,
            Password: password,
            ClearPassword: clearPassword,
            Enabled: SmbEnabledInput,
            AutoConnectOnStartup: SmbAutoConnectInput,
            ConnectNow: SmbConnectNowInput,
            CredentialProfileId: profileId,
            VirtualDriveLetter: virtualDrive);

        IsSmbShareBusy = true;
        SmbFeedbackMessage = string.Empty;
        SmbErrorMessage = string.Empty;
        try
        {
            bool isEdit = EditingSmbShareId is not null;
            DesktopSmbShare? saved = isEdit
                ? await _apiClient.UpdateSmbShareAsync(EditingSmbShareId!.Value, req, ct)
                : await _apiClient.CreateSmbShareAsync(req, ct);

            if (saved is null)
            {
                SmbErrorMessage = _apiClient.LastErrorMessages.Count > 0
                    ? FormatBulletLines(_apiClient.LastErrorMessages)
                    : (_apiClient.LastErrorMessage ?? "ネットワーク共有の保存に失敗しました。");
                return;
            }

            string statusNote = !string.IsNullOrWhiteSpace(saved.LastError)
                ? $" (接続警告: {saved.LastError})"
                : (saved.IsConnected ? " (接続済み)" : string.Empty);
            SmbFeedbackMessage = $"{(isEdit ? "ネットワーク共有を更新しました。" : "ネットワーク共有を登録しました。")}{statusNote}";
            ResetSmbShareForm();
            await LoadSmbSharesAsync(ct);
            await LoadSmbCredentialProfilesAsync(ct);
        }
        finally
        {
            IsSmbShareBusy = false;
        }
    });

    /// <summary>
    /// [ConnectSmbShareRowAsync] 指定行のネットワーク共有へ接続または再接続します。
    /// </summary>
    /// <param name="row">接続対象の共有行。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConnectSmbShareRowAsync(DesktopSmbShareRow? row, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (row is null || !CanAdminister || IsSmbShareBusy)
        {
            return;
        }

        IsSmbShareBusy = true;
        SmbFeedbackMessage = string.Empty;
        SmbErrorMessage = string.Empty;
        try
        {
            DesktopSmbShareActionResponse? res = await _apiClient.ConnectSmbShareAsync(row.Id, ct);
            if (res is null)
            {
                SmbErrorMessage = _apiClient.LastErrorMessage ?? "ネットワーク共有への接続に失敗しました。";
                return;
            }

            if (res.Succeeded)
            {
                SmbFeedbackMessage = res.Message;
            }
            else
            {
                string codePart = res.Win32ErrorCode is { } code ? $" (Win32 エラーコード: {code})" : string.Empty;
                SmbErrorMessage = $"{res.Message}{codePart}";
            }

            await LoadSmbSharesAsync(ct);
        }
        finally
        {
            IsSmbShareBusy = false;
        }
    });

    /// <summary>
    /// [DisconnectSmbShareRowAsync] 指定行のネットワーク共有を切断します。
    /// </summary>
    /// <param name="row">切断対象の共有行。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task DisconnectSmbShareRowAsync(DesktopSmbShareRow? row, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (row is null || !CanAdminister || IsSmbShareBusy)
        {
            return;
        }

        IsSmbShareBusy = true;
        SmbFeedbackMessage = string.Empty;
        SmbErrorMessage = string.Empty;
        try
        {
            DesktopSmbShareActionResponse? res = await _apiClient.DisconnectSmbShareAsync(row.Id, ct);
            if (res is null)
            {
                SmbErrorMessage = _apiClient.LastErrorMessage ?? "ネットワーク共有の切断に失敗しました。";
                return;
            }

            if (res.Succeeded)
            {
                SmbFeedbackMessage = res.Message;
            }
            else
            {
                SmbErrorMessage = res.Message;
            }

            await LoadSmbSharesAsync(ct);
        }
        finally
        {
            IsSmbShareBusy = false;
        }
    });

    /// <summary>
    /// [RequestDeleteSmbShareRow] 指定行のインライン削除確認ボックスを表示します。
    /// </summary>
    /// <param name="row">削除確認対象の共有行。</param>
    [RelayCommand]
    public void RequestDeleteSmbShareRow(DesktopSmbShareRow? row)
    {
        if (row is null || !CanAdminister || IsSmbShareBusy)
        {
            return;
        }

        PendingDeleteSmbShareRow = row;
    }

    /// <summary>
    /// [CancelDeleteSmbShareRow] インライン削除確認ボックスを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteSmbShareRow()
    {
        PendingDeleteSmbShareRow = null;
    }

    /// <summary>
    /// [ConfirmDeleteSmbShareRowAsync] インライン確認で確定されたネットワーク共有を API で削除し一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmDeleteSmbShareRowAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopSmbShareRow? target = PendingDeleteSmbShareRow;
        PendingDeleteSmbShareRow = null;
        if (target is null || !CanAdminister || IsSmbShareBusy)
        {
            return;
        }

        IsSmbShareBusy = true;
        SmbFeedbackMessage = string.Empty;
        SmbErrorMessage = string.Empty;
        try
        {
            bool ok = await _apiClient.DeleteSmbShareAsync(target.Id, ct);
            if (!ok)
            {
                SmbErrorMessage = _apiClient.LastErrorMessage ?? "ネットワーク共有の削除に失敗しました。";
                return;
            }

            if (EditingSmbShareId == target.Id)
            {
                ResetSmbShareForm();
            }

            SmbFeedbackMessage = $"ネットワーク共有「{target.DisplayName}」を削除しました。";
            await LoadSmbSharesAsync(ct);
            await LoadSmbCredentialProfilesAsync(ct);
        }
        finally
        {
            IsSmbShareBusy = false;
        }
    });

    /// <summary>
    /// [ResetSmbShareForm] 登録・編集フォームを新規登録の既定状態へ戻します。
    /// </summary>
    private void ResetSmbShareForm()
    {
        EditingSmbShareId = null;
        SmbEditingHasPassword = false;
        SmbFormTitle = "ネットワーク共有の新規登録";
        SmbSaveButtonText = "ネットワーク共有を登録";
        SmbDisplayNameInput = string.Empty;
        SmbUncPathInput = string.Empty;
        SelectedSmbVirtualDriveLetter = NoVirtualDriveLabel;
        SyncSelectedSmbCredentialProfileOption(null);
        SmbAuthMode = _smbCredentialProfilesCache.Count > 0 ? "profile" : "custom";
        SmbUsernameInput = string.Empty;
        SmbPasswordInput = string.Empty;
        SmbClearPassword = false;
        SmbEnabledInput = true;
        SmbAutoConnectInput = true;
        SmbConnectNowInput = true;
        SmbPasswordHint = "任意。匿名共有またはマシンアカウントで接続する場合は空欄にしてください。";
        SmbTestResultMessage = string.Empty;
    }

    /// <summary>
    /// [SetSmbTestResult] 接続テスト結果バナーの色とメッセージを更新します。
    /// </summary>
    private void SetSmbTestResult(bool succeeded, string? message, int? win32ErrorCode)
    {
        string codeSuffix = !succeeded && win32ErrorCode is { } code
            ? $" (Win32 エラーコード: {code})"
            : string.Empty;
        string body = string.IsNullOrWhiteSpace(message)
            ? (succeeded ? "接続テストに成功しました。" : "接続テストに失敗しました。")
            : message;
        SmbTestResultMessage = $"{body}{codeSuffix}";
        if (succeeded)
        {
            SmbTestResultBackground = "#062E24";
            SmbTestResultBorder = "#22C55E";
            SmbTestResultForeground = "#86EFAC";
        }
        else
        {
            SmbTestResultBackground = "#3B1114";
            SmbTestResultBorder = "#EF4444";
            SmbTestResultForeground = "#FECACA";
        }
    }

    /// <summary>
    /// [RebuildSmbShareRows] キャッシュ済み共有定義を表示タイムゾーン適用済みの行コレクションへ再構築します。
    /// </summary>
    private void RebuildSmbShareRows()
    {
        SmbShareRows.Clear();
        foreach (DesktopSmbShare s in _smbSharesCache)
        {
            string statusText;
            string statusBg;
            string statusBorder;
            string statusFg;
            if (s.IsConnected)
            {
                statusText = "接続済み";
                statusBg = "#064E3B";
                statusBorder = "#10B981";
                statusFg = "#A7F3D0";
            }
            else if (!string.IsNullOrWhiteSpace(s.LastError))
            {
                statusText = "エラー";
                statusBg = "#7F1D1D";
                statusBorder = "#EF4444";
                statusFg = "#FECACA";
            }
            else
            {
                statusText = "未接続";
                statusBg = "#1E293B";
                statusBorder = "#475569";
                statusFg = "#CBD5E1";
            }

            string lastConnected = s.LastConnectedAt is { } dt
                ? FormatUiDateTime(dt, "yyyy/MM/dd HH:mm:ss")
                : "-";
            string lastError = s.LastError ?? string.Empty;

            bool hasVirtualDrive = !string.IsNullOrWhiteSpace(s.VirtualDriveLetter);
            string virtualDriveDisplay = hasVirtualDrive ? s.VirtualDriveLetter! : "-";
            string authSummary;
            string badgeText;
            string badgeBg;
            string badgeFg;
            if (s.CredentialProfileId is not null)
            {
                authSummary = $"プロファイル: {s.CredentialProfileName ?? "(プロファイル)"}";
                badgeText = "プロファイル";
                badgeBg = "#0C4A6E";
                badgeFg = "#BAE6FD";
            }
            else if (!string.IsNullOrWhiteSpace(s.Username) || s.HasPassword)
            {
                authSummary = string.IsNullOrWhiteSpace(s.Username) ? "個別指定: (ユーザー名なし)" : $"個別指定: {s.Username}";
                badgeText = s.HasPassword ? "パスワード登録済み" : "パスワード未登録";
                badgeBg = s.HasPassword ? "#064E3B" : "#1E293B";
                badgeFg = s.HasPassword ? "#86EFAC" : "#94A3B8";
            }
            else
            {
                authSummary = "匿名 / マシンアカウント";
                badgeText = "匿名";
                badgeBg = "#1E293B";
                badgeFg = "#CBD5E1";
            }

            SmbShareRows.Add(new DesktopSmbShareRow(
                Raw: s,
                Id: s.Id,
                DisplayName: s.DisplayName,
                VirtualDriveDisplay: virtualDriveDisplay,
                HasVirtualDrive: hasVirtualDrive,
                UncPath: s.UncPath,
                AuthSummaryDisplay: authSummary,
                CredentialBadgeText: badgeText,
                CredentialBadgeBackground: badgeBg,
                CredentialBadgeForeground: badgeFg,
                StatusBadgeText: statusText,
                StatusBadgeBackground: statusBg,
                StatusBadgeBorder: statusBorder,
                StatusBadgeForeground: statusFg,
                LastConnectedAtDisplay: $"最終接続: {lastConnected}",
                LastErrorDisplay: lastError,
                HasLastError: !string.IsNullOrWhiteSpace(lastError),
                FlagsDisplay: $"有効: {(s.Enabled ? "はい" : "いいえ")} / 起動時自動接続: {(s.AutoConnectOnStartup ? "はい" : "いいえ")}",
                ConnectButtonText: s.IsConnected ? "再接続" : "接続",
                IsConnected: s.IsConnected));
        }

        IsSmbSharesEmpty = SmbShareRows.Count == 0;
    }
}

