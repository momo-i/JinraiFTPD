// ============================================================================
// ファイル名 : MainWindowViewModel.Auth.cs
// 機能概要   : 接続先サーバー履歴・ログイン/MFA・ログアウト・パスキー資格情報管理ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Models;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// 接続先サーバー履歴・ログイン/MFA・ログアウト・パスキー資格情報管理ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    // SCR-001
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteSelectedServerHistory))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedServerHistoryCommand))]
    private string _newProfileUrl = DesktopSettingsStore.DefaultServerUrl;

    [ObservableProperty]
    private string? _selectedServerHistoryItem;

    [ObservableProperty]
    private bool _isLocalBootstrapHelpVisible;

    /// <summary>接続先サーバー URL の過去履歴一覧です（最新接続順・最大 20 件）。</summary>
    public ObservableCollection<string> ServerUrlHistory { get; } = [];

    /// <summary>保存済み接続先履歴が 1 件以上存在するかどうかを取得します。</summary>
    public bool HasServerUrlHistory => ServerUrlHistory.Count > 0;

    /// <summary>現在入力または選択されている URL が保存済み履歴に一致し削除可能かどうかを取得します。</summary>
    public bool CanDeleteSelectedServerHistory => DesktopSettingsStore.ContainsUrl(ServerUrlHistory, NewProfileUrl);

    /// <summary>SCR-001 の「初回ローカル初期化用（詳細）」Expander の説明文言を取得します。</summary>
    public string LocalBootstrapHelpText =>
        "サーバーと同じ PC 上で初回セットアップ(初期管理者作成)を行う際に、data/ フォルダ内のワンタイムトークン(Local Bootstrap Token)を使って接続するための機能です。初回セットアップ完了後の通常利用や、別の PC 上のサーバーへ接続する場合は使用しません。";

    [ObservableProperty]
    private string _profileValidationMessage = string.Empty;

    [ObservableProperty]
    private string _localBootstrapTokenInput = string.Empty;


    // SCR-003 Login / MFA
    [ObservableProperty]
    private string _loginUsername = string.Empty;

    [ObservableProperty]
    private string _loginPassword = string.Empty;

    [ObservableProperty]
    private string _loginTotpCode = string.Empty;

    [ObservableProperty]
    private string? _pendingMfaToken;

    /// <summary>
    /// 現在の環境で Desktop ネイティブ WebAuthn (Windows Hello 等) が利用可能か判定するデリゲート（テスト差し替え可）。
    /// </summary>
    public Func<bool> IsDesktopWebAuthnSupportedProvider { get; set; } = () => WindowsWebAuthnService.IsSupported;

    /// <summary>
    /// WebAuthn Assertion 実行デリゲート（単体テスト差し替え用、null 時は <see cref="WindowsWebAuthnService.GetAssertionAsync"/>）。
    /// </summary>
    public Func<IntPtr, System.Text.Json.JsonElement, string, CancellationToken, Task<WindowsWebAuthnResult>>? WebAuthnGetAssertionOverride { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPasswordlessPasskeySection))]
    [NotifyPropertyChangedFor(nameof(IsLoginStep1Visible))]
    private bool _isMfaRequired;

    /// <summary>ログイン 1 段階目（ID / パスワード入力およびパスキーログイン）を表示するかどうかを取得します。</summary>
    public bool IsLoginStep1Visible => !IsMfaRequired;

    [ObservableProperty]
    private bool _hasPasskeys;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPasswordlessPasskeySection))]
    private bool _serverHasPasskeys;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartPasswordlessPasskeyLogin))]
    private bool _canUsePasswordlessPasskey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartPasswordlessPasskeyLogin))]
    [NotifyPropertyChangedFor(nameof(PasswordlessPasskeyButtonText))]
    private bool _isPasswordlessPasskeyBusy;

    [ObservableProperty]
    private string _passwordlessPasskeyNoticeMessage = string.Empty;

    [ObservableProperty]
    private bool _canUseDesktopPasskey;

    [ObservableProperty]
    private string _passkeyNoticeMessage = string.Empty;

    /// <summary>ログイン初期画面でパスキーログイン領域を表示するかどうかを取得します。</summary>
    public bool ShowPasswordlessPasskeySection =>
        ServerHasPasskeys && !IsMfaRequired && IsDesktopWebAuthnSupportedProvider();

    /// <summary>ログイン初期画面の「パスキーでログイン」ボタンが実行可能かどうかを取得します。</summary>
    public bool CanStartPasswordlessPasskeyLogin =>
        CanUsePasswordlessPasskey && !IsPasswordlessPasskeyBusy;

    /// <summary>ログイン初期画面のパスキーログインボタンに表示するラベル文字列を取得します。</summary>
    public string PasswordlessPasskeyButtonText =>
        IsPasswordlessPasskeyBusy ? "認証中..." : "パスキーでログイン";

    [ObservableProperty]
    private string _loginNoticeMessage = string.Empty;

    // SCR-042 Passkeys
    [ObservableProperty]
    private string _newPasskeyDeviceName = string.Empty;

    [ObservableProperty]
    private string _passkeyManagementStatus = string.Empty;

    [ObservableProperty]
    private bool _canManageDesktopPasskey;


    /// <summary>
    /// [DesktopPasskeyRow] パスキー一覧テーブル表示用のフォーマット済み行レコードです。
    /// </summary>
    public sealed record DesktopPasskeyRow(
        Guid Id,
        string DeviceName,
        string Transports,
        uint SignCount,
        string CreatedAtDisplay,
        string LastUsedAtDisplay,
        DesktopPasskeyCredential Credential);


    public ObservableCollection<DesktopPasskeyCredential> Passkeys { get; } = [];
    public ObservableCollection<DesktopPasskeyRow> PasskeyRows { get; } = [];

    [RelayCommand]
    public async Task LogoutAsync()
    {
        await _apiClient.LogoutAsync();
        CurrentUsername = "未ログイン";
        CurrentRole = "Guest";
        ResetMaintenanceUiOnLogout();
        IsAuthenticated = false;
        IsServerConnected = true;
        IsInitialized = true;
        IsMfaRequired = false;
        HasPasskeys = false;
        CanUseDesktopPasskey = false;
        PasskeyNoticeMessage = string.Empty;
        PendingMfaToken = null;
        LoginPassword = string.Empty;
        LoginTotpCode = string.Empty;
        LoginNoticeMessage = string.Empty;
        UpdateDashboardPollingLoop();
        RefreshNavigationItems();
        NavigateToScreenId("SCR-003");
        await RefreshServerPasskeyStatusAsync();
        OperationFeedback = "ログアウトしました。";
    }


    /// <summary>
    /// [OnNewProfileUrlChanged] 入力中の接続先 URL 変化時に履歴ドロップダウンの選択状態および削除ボタン可否を同期更新します。
    /// </summary>
    /// <param name="value">入力された URL 文字列。</param>
    partial void OnNewProfileUrlChanged(string value)
    {
        if (!_isSyncingServerHistorySelection)
        {
            _isSyncingServerHistorySelection = true;
            try
            {
                string norm = DesktopSettingsStore.NormalizeServerUrl(value);
                string? matched = string.IsNullOrEmpty(norm)
                    ? null
                    : ServerUrlHistory.FirstOrDefault(u =>
                        string.Equals(DesktopSettingsStore.NormalizeServerUrl(u), norm, StringComparison.OrdinalIgnoreCase));
                SelectedServerHistoryItem = matched;
            }
            finally
            {
                _isSyncingServerHistorySelection = false;
            }
        }

        DeleteSelectedServerHistoryCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// [OnSelectedServerHistoryItemChanged] ドロップダウンで履歴が選択された際に接続先 URL 入力欄へ反映します。
    /// </summary>
    /// <param name="value">選択された履歴 URL。</param>
    partial void OnSelectedServerHistoryItemChanged(string? value)
    {
        if (_isSyncingServerHistorySelection || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        _isSyncingServerHistorySelection = true;
        try
        {
            NewProfileUrl = value;
        }
        finally
        {
            _isSyncingServerHistorySelection = false;
        }
    }

    /// <summary>
    /// [ValidateProfileUrlAsync] 入力された接続先URLを検証してAPIクライアントを更新し、サーバー状態を確認します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：https:// 以外のURLは拒否されます。疎通成功時には正規化した URL を接続履歴先頭へ記録します。
    /// </remarks>
    [RelayCommand]
    public async Task ValidateProfileUrlAsync(CancellationToken ct = default)
    {
        string normalizedUrl = DesktopSettingsStore.NormalizeServerUrl(NewProfileUrl);
        if (!ServerProfile.IsValidHttpsUrl(normalizedUrl))
        {
            ProfileValidationMessage = "Only https:// URLs are permitted.";
            OperationFeedback = ProfileValidationMessage;
            return;
        }

        NewProfileUrl = normalizedUrl;
        ConnectedServerUrl = normalizedUrl;
        IsMfaRequired = false;
        HasPasskeys = false;
        CanUseDesktopPasskey = false;
        PendingMfaToken = null;
        PasskeyNoticeMessage = string.Empty;
        ResetServerPasskeyLoginState();
        _apiClient = (ApiClientFactory ?? ManagementApiClient.Create)(ConnectedServerUrl, AllowSelfSignedSsl);
        ConfigureApiClientCallbacks();
        ProfileValidationMessage = $"Connected endpoint set to {ConnectedServerUrl}";
        await CheckBootstrapAndNavigateAsync(ct);
    }

    /// <summary>
    /// [DeleteSelectedServerHistory] 現在選択・入力されている URL を接続先履歴およびローカル設定ファイルから削除します。
    /// </summary>
    /// <remarks>
    /// 注意点：残りの履歴が存在する場合は先頭項目を選択し、履歴が空になった場合は既定 URL を入力欄へ戻します。
    /// </remarks>
    [RelayCommand(CanExecute = nameof(CanDeleteSelectedServerHistory))]
    public void DeleteSelectedServerHistory()
    {
        (bool removed, string removedUrl, IReadOnlyList<string> updated) = _settingsStore is not null
            ? _settingsStore.RemoveFromHistory(ServerUrlHistory, NewProfileUrl)
            : RemoveFromHistoryInMemory(ServerUrlHistory, NewProfileUrl);

        if (!removed)
        {
            return;
        }

        ApplyServerHistoryList(updated, selectFirst: true);
        ProfileValidationMessage = $"接続履歴から '{removedUrl}' を削除しました。";
        OperationFeedback = ProfileValidationMessage;
    }

    /// <summary>
    /// [ToggleLocalBootstrapHelp] SCR-001 の初回ローカル初期化に関するヘルプ説明パネルの表示状態を切り替えます。
    /// </summary>
    [RelayCommand]
    public void ToggleLocalBootstrapHelp()
    {
        IsLocalBootstrapHelpVisible = !IsLocalBootstrapHelpVisible;
    }

    /// <summary>
    /// [RecordConnectedServerHistory] 接続成功したサーバー URL を履歴先頭へ追加・重複移動しローカル設定へ保存します。
    /// </summary>
    /// <param name="url">接続成功したサーバー URL。</param>
    private void RecordConnectedServerHistory(string? url)
    {
        string normalized = DesktopSettingsStore.NormalizeServerUrl(url);
        if (string.IsNullOrEmpty(normalized))
        {
            return;
        }

        IReadOnlyList<string> updated = _settingsStore is not null
            ? _settingsStore.RecordSuccessfulConnection(ServerUrlHistory, normalized)
            : RecordHistoryInMemory(ServerUrlHistory, normalized);

        ApplyServerHistoryList(updated, selectFirst: false);

        _isSyncingServerHistorySelection = true;
        try
        {
            SelectedServerHistoryItem = ServerUrlHistory.FirstOrDefault(u =>
                string.Equals(DesktopSettingsStore.NormalizeServerUrl(u), normalized, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _isSyncingServerHistorySelection = false;
        }

        OnPropertyChanged(nameof(CanDeleteSelectedServerHistory));
        DeleteSelectedServerHistoryCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// [ApplyServerHistoryList] 履歴コレクションを更新し、必要に応じて先頭項目または既定 URL を選択状態へ反映します。
    /// </summary>
    /// <param name="items">適用する履歴 URL 一覧。</param>
    /// <param name="selectFirst">先頭項目を入力欄・選択状態へセットする場合は <see langword="true"/>。</param>
    private void ApplyServerHistoryList(IReadOnlyList<string> items, bool selectFirst)
    {
        ServerUrlHistory.Clear();
        foreach (string item in items)
        {
            ServerUrlHistory.Add(item);
        }

        OnPropertyChanged(nameof(HasServerUrlHistory));

        if (selectFirst)
        {
            _isSyncingServerHistorySelection = true;
            try
            {
                if (ServerUrlHistory.Count > 0)
                {
                    NewProfileUrl = ServerUrlHistory[0];
                    ConnectedServerUrl = ServerUrlHistory[0];
                    SelectedServerHistoryItem = ServerUrlHistory[0];
                }
                else
                {
                    string defaultLocalUrl = _settingsStore?.GetDefaultLocalServerUrl() ?? DesktopSettingsStore.DefaultServerUrl;
                    NewProfileUrl = defaultLocalUrl;
                    ConnectedServerUrl = defaultLocalUrl;
                    SelectedServerHistoryItem = null;
                }
            }
            finally
            {
                _isSyncingServerHistorySelection = false;
            }
        }

        OnPropertyChanged(nameof(CanDeleteSelectedServerHistory));
        DeleteSelectedServerHistoryCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// [RecordHistoryInMemory] 永続ストア未指定環境向けにメモリ内だけで履歴の先頭移動・重複除去・上限 20 件を適用します。
    /// </summary>
    private static IReadOnlyList<string> RecordHistoryInMemory(IEnumerable<string> current, string normalizedUrl)
    {
        var list = new List<string> { normalizedUrl };
        foreach (string item in current)
        {
            string norm = DesktopSettingsStore.NormalizeServerUrl(item);
            if (!string.IsNullOrEmpty(norm) && !string.Equals(norm, normalizedUrl, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(norm);
            }
            if (list.Count >= DesktopSettingsStore.MaxHistoryCount) break;
        }
        return list;
    }

    /// <summary>
    /// [RemoveFromHistoryInMemory] 永続ストア未指定環境向けにメモリ内履歴から対象 URL のみを除去します。
    /// </summary>
    private static (bool Removed, string RemovedUrl, IReadOnlyList<string> Updated) RemoveFromHistoryInMemory(
        IEnumerable<string> current,
        string rawUrl)
    {
        string target = DesktopSettingsStore.NormalizeServerUrl(rawUrl);
        if (string.IsNullOrEmpty(target))
        {
            return (false, string.Empty, current.ToList());
        }

        var filtered = new List<string>();
        bool removed = false;
        foreach (string item in current)
        {
            string norm = DesktopSettingsStore.NormalizeServerUrl(item);
            if (string.Equals(norm, target, StringComparison.OrdinalIgnoreCase))
            {
                removed = true;
                continue;
            }
            if (!string.IsNullOrEmpty(norm)) filtered.Add(norm);
        }

        return (removed, target, filtered);
    }

    /// <summary>
    /// [LocalBootstrapConnectAsync] ローカルブートストラップトークンを用いて管理者ログインを実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：例外は RunSafeAsync により捕捉され OperationFeedback に通知されます。
    /// </remarks>
    [RelayCommand]
    public Task LocalBootstrapConnectAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        AuthSessionResult res = await _apiClient.LocalBootstrapAsync(LocalBootstrapTokenInput, ct);
        if (res.Success)
        {
            RecordConnectedServerHistory(ConnectedServerUrl);
            ApplyAuthenticatedSession(res.Username ?? "local-admin", res.Role ?? "SuperAdmin");
            OperationFeedback = "Local bootstrap login succeeded.";
        }
        else
        {
            OperationFeedback = res.ErrorMessage ?? "Local bootstrap failed.";
        }
    });


    /// <summary>
    /// [LoginAsync] 管理者ユーザー名とパスワードでログインを実行し、必要に応じてMFA入力画面へ切り替えます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：MFAが必要な場合は PendingMfaToken と IsMfaRequired を設定します。
    /// </remarks>
    [RelayCommand]
    public Task LoginAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        AuthSessionResult res = await _apiClient.LoginAsync(LoginUsername, LoginPassword, ct);
        if (!res.Success)
        {
            OperationFeedback = res.ErrorMessage ?? "Login failed.";
            return;
        }

        if (res.RequiresMfa)
        {
            IsMfaRequired = true;
            HasPasskeys = res.HasPasskeys;
            PendingMfaToken = res.MfaToken;
            UpdatePasskeyAvailability();
            if (CanUseDesktopPasskey)
            {
                FocusPasskeyMfaButton?.Invoke();
                OperationFeedback = "MFA required. Authenticate with Passkey (Windows Hello) or enter TOTP code.";
            }
            else
            {
                FocusLoginTotpInput?.Invoke();
                OperationFeedback = "MFA required. Enter 6-digit TOTP or recovery code.";
            }

            return;
        }

        HasPasskeys = false;
        CanUseDesktopPasskey = false;
        PasskeyNoticeMessage = string.Empty;
        ApplyAuthenticatedSession(res.Username ?? LoginUsername, res.Role ?? "Auditor");
        OperationFeedback = "Logged in.";
    });

    /// <summary>
    /// [FocusTotpFallback] SCR-003 でパスキー MFA 表示中から TOTP 入力欄へキーボードフォーカスを移します。
    /// </summary>
    [RelayCommand]
    public void FocusTotpFallback() => FocusLoginTotpInput?.Invoke();

    /// <summary>
    /// [ReturnToLoginStep1] MFA 入力ステップをキャンセルし、1 段階目の ID / パスワード入力画面へ戻ります。
    /// </summary>
    [RelayCommand]
    public void ReturnToLoginStep1()
    {
        PendingMfaToken = null;
        LoginTotpCode = string.Empty;
        IsMfaRequired = false;
        HasPasskeys = false;
        CanUseDesktopPasskey = false;
        PasskeyNoticeMessage = string.Empty;
        LoginNoticeMessage = string.Empty;
        OperationFeedback = string.Empty;
    }

    /// <summary>
    /// [VerifyPasskeyMfaAsync] Windows Hello / セキュリティキーを用いたネイティブ WebAuthn Assertion 検証でログインを完了します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task VerifyPasskeyMfaAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrEmpty(PendingMfaToken))
        {
            OperationFeedback = "保留中の MFA チャレンジがありません。";
            return;
        }

        if (!WindowsWebAuthnService.TryResolveOrigin(ConnectedServerUrl, out string origin, out bool isIpHost) || isIpHost)
        {
            UpdatePasskeyAvailability();
            OperationFeedback = "パスキーは https://localhost:8443/ またはドメイン名で接続時に利用できます。";
            return;
        }

        if (!IsDesktopWebAuthnSupportedProvider())
        {
            UpdatePasskeyAvailability();
            OperationFeedback = "現在の環境では Windows ネイティブ パスキー API を利用できません。";
            return;
        }

        DesktopPasskeyOptionsResult optRes = await _apiClient.BeginPasskeyLoginAsync(PendingMfaToken, ct);
        if (!optRes.Success || optRes.ChallengeId is null || !optRes.Options.HasValue)
        {
            OperationFeedback = optRes.ErrorMessage ?? "パスキー認証オプションの取得に失敗しました。";
            return;
        }

        IntPtr hwnd = GetWindowHandle?.Invoke() ?? IntPtr.Zero;
        Func<IntPtr, System.Text.Json.JsonElement, string, CancellationToken, Task<WindowsWebAuthnResult>> getAssertion =
            WebAuthnGetAssertionOverride ?? WindowsWebAuthnService.GetAssertionAsync;
        WindowsWebAuthnResult authRes = await getAssertion(hwnd, optRes.Options.Value, origin, ct);
        if (!authRes.Success || !authRes.Payload.HasValue)
        {
            OperationFeedback = authRes.ErrorMessage ?? "パスキー認証に失敗しました。";
            return;
        }

        AuthSessionResult verifyRes = await _apiClient.CompletePasskeyLoginAsync(
            optRes.ChallengeId,
            PendingMfaToken,
            authRes.Payload.Value,
            ct);

        if (verifyRes.Success)
        {
            IsMfaRequired = false;
            HasPasskeys = false;
            CanUseDesktopPasskey = false;
            PasskeyNoticeMessage = string.Empty;
            ApplyAuthenticatedSession(verifyRes.Username ?? LoginUsername, verifyRes.Role ?? "Auditor");
            OperationFeedback = "パスキー MFA 認証が完了しました。";
        }
        else
        {
            OperationFeedback = verifyRes.ErrorMessage ?? "パスキー認証のサーバー検証に失敗しました。";
        }
    });

    /// <summary>
    /// [VerifyTotpAsync] 保留中のMFAトークンとTOTPコードを使用して二要素認証を完了します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：PendingMfaToken が空の場合は検証を行いません。
    /// </remarks>
    [RelayCommand]
    public Task VerifyTotpAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrEmpty(PendingMfaToken))
        {
            OperationFeedback = "No pending MFA challenge.";
            return;
        }

        AuthSessionResult res = await _apiClient.VerifyTotpAsync(PendingMfaToken, LoginTotpCode, ct);
        if (res.Success)
        {
            IsMfaRequired = false;
            HasPasskeys = false;
            CanUseDesktopPasskey = false;
            PasskeyNoticeMessage = string.Empty;
            ApplyAuthenticatedSession(res.Username ?? LoginUsername, res.Role ?? "Auditor");
            OperationFeedback = "MFA verified.";
        }
        else
        {
            OperationFeedback = res.ErrorMessage ?? "MFA verification failed.";
        }
    });


    /// <summary>
    /// [LoadPasskeysAsync] ログイン中の管理者アカウントに登録されているパスキー一覧を読み込みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadPasskeysAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        UpdatePasskeyAvailability();
        IReadOnlyList<DesktopPasskeyCredential> items = await _apiClient.GetPasskeysAsync(ct);
        Passkeys.Clear();
        foreach (DesktopPasskeyCredential item in items)
        {
            Passkeys.Add(item);
        }
        RebuildPasskeyRows();

        if (_apiClient.LastErrorMessage is { Length: > 0 } err)
        {
            PasskeyManagementStatus = err;
        }
        else
        {
            PasskeyManagementStatus = items.Count == 0
                ? "登録済みのパスキーはありません。"
                : $"登録済みパスキー: {items.Count} 件";
        }
    });

    /// <summary>
    /// [RegisterPasskeyAsync] Windows Hello / セキュリティキーを呼び出し、新しいパスキーを登録します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task RegisterPasskeyAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        UpdatePasskeyAvailability();
        if (!WindowsWebAuthnService.TryResolveOrigin(ConnectedServerUrl, out string origin, out bool isIpHost) || isIpHost)
        {
            PasskeyManagementStatus = "パスキーは https://localhost:8443/ またはドメイン名で接続時に利用できます。";
            OperationFeedback = PasskeyManagementStatus;
            return;
        }

        if (!WindowsWebAuthnService.IsSupported)
        {
            PasskeyManagementStatus = "現在の環境では Windows ネイティブ パスキー API を利用できません。";
            OperationFeedback = PasskeyManagementStatus;
            return;
        }

        string deviceName = string.IsNullOrWhiteSpace(NewPasskeyDeviceName)
            ? "Windows Hello / セキュリティキー"
            : NewPasskeyDeviceName.Trim();

        PasskeyManagementStatus = "パスキー登録オプションを取得しています...";
        DesktopPasskeyOptionsResult optRes = await _apiClient.BeginPasskeyRegistrationAsync(deviceName, ct);
        if (!optRes.Success || optRes.ChallengeId is null || !optRes.Options.HasValue)
        {
            PasskeyManagementStatus = optRes.ErrorMessage ?? "パスキー登録オプションの取得に失敗しました。";
            OperationFeedback = PasskeyManagementStatus;
            return;
        }

        PasskeyManagementStatus = "Windows Hello / セキュリティキーの承認をお待ちしています...";
        IntPtr hwnd = GetWindowHandle?.Invoke() ?? IntPtr.Zero;
        WindowsWebAuthnResult attRes = await WindowsWebAuthnService.MakeCredentialAsync(hwnd, optRes.Options.Value, origin, ct);
        if (!attRes.Success || !attRes.Payload.HasValue)
        {
            PasskeyManagementStatus = attRes.ErrorMessage ?? "パスキー登録に失敗しました。";
            OperationFeedback = PasskeyManagementStatus;
            return;
        }

        DesktopPasskeyCredential? saved = await _apiClient.CompletePasskeyRegistrationAsync(
            optRes.ChallengeId,
            deviceName,
            attRes.Payload.Value,
            ct);

        if (saved is null)
        {
            PasskeyManagementStatus = _apiClient.LastErrorMessage ?? "パスキーのサーバー保存に失敗しました。";
            OperationFeedback = PasskeyManagementStatus;
            return;
        }

        NewPasskeyDeviceName = string.Empty;
        IReadOnlyList<DesktopPasskeyCredential> refreshed = await _apiClient.GetPasskeysAsync(ct);
        Passkeys.Clear();
        foreach (DesktopPasskeyCredential p in refreshed)
        {
            Passkeys.Add(p);
        }
        RebuildPasskeyRows();

        PasskeyManagementStatus = $"パスキー「{saved.DeviceName}」を登録しました。";
        OperationFeedback = PasskeyManagementStatus;
    });

    /// <summary>
    /// [DeletePasskeyAsync] 指定された登録済みパスキーを削除し、一覧を再読み込みします。
    /// </summary>
    /// <param name="item">削除対象のパスキー項目。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task DeletePasskeyAsync(DesktopPasskeyCredential? item) => RunSafeAsync(async () =>
    {
        if (item is null)
        {
            return;
        }

        bool ok = await _apiClient.DeletePasskeyAsync(item.Id);
        if (!ok)
        {
            PasskeyManagementStatus = _apiClient.LastErrorMessage ?? "パスキーの削除に失敗しました。";
            OperationFeedback = PasskeyManagementStatus;
            return;
        }

        Passkeys.Remove(item);
        RebuildPasskeyRows();
        PasskeyManagementStatus = $"パスキー「{item.DeviceName}」を削除しました。";
        OperationFeedback = PasskeyManagementStatus;
    });

    /// <summary>
    /// [LoginWithPasskeyAsync] ログイン初期画面から ID/パスワード入力なしでパスキー認証（Discoverable Credential）を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ユーザー名が入力済みの場合はヒントとして送信し、未入力時は全登録資格情報から選択します。
    /// </remarks>
    [RelayCommand]
    public Task LoginWithPasskeyAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        LoginNoticeMessage = string.Empty;
        IsMfaRequired = false;
        PendingMfaToken = null;
        HasPasskeys = false;

        if (!IsDesktopWebAuthnSupportedProvider())
        {
            UpdatePasskeyAvailability();
            LoginNoticeMessage = "現在の環境では Windows ネイティブパスキーを利用できません。ID・パスワードでログインしてください。";
            OperationFeedback = LoginNoticeMessage;
            return;
        }

        if (!WindowsWebAuthnService.TryResolveOrigin(ConnectedServerUrl, out string origin, out bool isIpHost) || string.IsNullOrEmpty(origin) || isIpHost)
        {
            UpdatePasskeyAvailability();
            LoginNoticeMessage = "パスキーは https://localhost:8443/ またはドメイン名で接続時に利用できます。ID・パスワードでログインしてください。";
            OperationFeedback = LoginNoticeMessage;
            return;
        }

        IsPasswordlessPasskeyBusy = true;
        try
        {
            string? usernameHint = string.IsNullOrWhiteSpace(LoginUsername) ? null : LoginUsername.Trim();
            DesktopPasskeyOptionsResult optRes = await _apiClient.BeginPasswordlessPasskeyLoginAsync(usernameHint, ct);
            if (!optRes.Success || optRes.ChallengeId is null || !optRes.Options.HasValue)
            {
                LoginNoticeMessage = optRes.ErrorMessage ?? "パスキー認証オプションの取得に失敗しました。";
                OperationFeedback = LoginNoticeMessage;
                return;
            }

            IntPtr hwnd = GetWindowHandle?.Invoke() ?? IntPtr.Zero;
            Func<IntPtr, System.Text.Json.JsonElement, string, CancellationToken, Task<WindowsWebAuthnResult>> getAssertion =
                WebAuthnGetAssertionOverride ?? WindowsWebAuthnService.GetAssertionAsync;
            WindowsWebAuthnResult authRes = await getAssertion(hwnd, optRes.Options.Value, origin, ct);
            if (!authRes.Success || !authRes.Payload.HasValue)
            {
                LoginNoticeMessage = authRes.ErrorMessage ?? "パスキー認証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。";
                OperationFeedback = LoginNoticeMessage;
                return;
            }

            AuthSessionResult verifyRes = await _apiClient.CompletePasswordlessPasskeyLoginAsync(
                optRes.ChallengeId,
                authRes.Payload.Value,
                ct);
            if (verifyRes.Success)
            {
                LoginPassword = string.Empty;
                LoginTotpCode = string.Empty;
                HasPasskeys = false;
                CanUseDesktopPasskey = false;
                PasskeyNoticeMessage = string.Empty;
                ApplyAuthenticatedSession(verifyRes.Username ?? LoginUsername, verifyRes.Role ?? "Auditor");
                OperationFeedback = "パスキーでログインしました。";
            }
            else
            {
                LoginNoticeMessage = verifyRes.ErrorMessage ?? "パスキー認証に失敗しました。再度お試しいただくか、ID・パスワードでログインしてください。";
                OperationFeedback = LoginNoticeMessage;
            }
        }
        finally
        {
            IsPasswordlessPasskeyBusy = false;
        }
    });

    /// <summary>
    /// [ResetServerPasskeyLoginState] 接続先変更・切断時にログイン初期画面のパスキー表示状態をリセットします。
    /// </summary>
    private void ResetServerPasskeyLoginState()
    {
        ServerHasPasskeys = false;
        CanUsePasswordlessPasskey = false;
        IsPasswordlessPasskeyBusy = false;
        PasswordlessPasskeyNoticeMessage = string.Empty;
        OnPropertyChanged(nameof(ShowPasswordlessPasskeySection));
    }

    /// <summary>
    /// [RefreshServerPasskeyStatusAsync] bootstrap-status API からサーバー側のパスキー登録有無を再取得し、ログイン初期画面の表示状態を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：一時的な通信失敗や 404 等では例外を外へ送出せず、安全に非表示または既存状態を維持します。
    /// </remarks>
    public async Task RefreshServerPasskeyStatusAsync(CancellationToken ct = default)
    {
        try
        {
            DesktopBootstrapStatus? status = await _apiClient.GetBootstrapStatusInfoAsync(ct);
            ServerHasPasskeys = status?.HasPasskeys == true;
        }
        catch
        {
            ServerHasPasskeys = false;
        }

        UpdatePasskeyAvailability();
    }

    /// <summary>
    /// [UpdatePasskeyAvailability] 接続先 URL と OS 環境に基づいて Desktop パスキー利用可否・案内メッセージを更新します。
    /// </summary>
    private void UpdatePasskeyAvailability()
    {
        if (!IsDesktopWebAuthnSupportedProvider())
        {
            CanManageDesktopPasskey = false;
            CanUseDesktopPasskey = false;
            CanUsePasswordlessPasskey = false;
            PasskeyNoticeMessage = "Windows 10/11 以外の環境ではネイティブパスキーを利用できません。TOTP または Web 管理 UI をご利用ください。";
            PasswordlessPasskeyNoticeMessage = string.Empty;
            OnPropertyChanged(nameof(ShowPasswordlessPasskeySection));
            return;
        }

        if (!WindowsWebAuthnService.TryResolveOrigin(ConnectedServerUrl, out string origin, out bool isIpHost) || string.IsNullOrEmpty(origin) || isIpHost)
        {
            const string ipMsg = "パスキーは https://localhost:8443/ またはドメイン名で接続時に利用できます。IP アドレス直接接続では利用できません。";
            CanManageDesktopPasskey = false;
            CanUseDesktopPasskey = false;
            CanUsePasswordlessPasskey = false;
            PasskeyNoticeMessage = ipMsg;
            PasswordlessPasskeyNoticeMessage = ServerHasPasskeys ? ipMsg : string.Empty;
            OnPropertyChanged(nameof(ShowPasswordlessPasskeySection));
            return;
        }

        CanManageDesktopPasskey = true;
        CanUseDesktopPasskey = HasPasskeys;
        CanUsePasswordlessPasskey = ServerHasPasskeys;
        PasskeyNoticeMessage = string.Empty;
        PasswordlessPasskeyNoticeMessage = string.Empty;
        OnPropertyChanged(nameof(ShowPasswordlessPasskeySection));
    }


    /// <summary>
    /// [DeletePasskeyRowAsync] 表示行レコードから対応するパスキー資格情報を削除します。
    /// </summary>
    /// <param name="row">削除対象のパスキー行。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task DeletePasskeyRowAsync(DesktopPasskeyRow? row)
        => row is null ? Task.CompletedTask : DeletePasskeyAsync(row.Credential);


    /// <summary>
    /// [RebuildPasskeyRows] 登録済みパスキー一覧を表示タイムゾーン付きで行コレクションへ整形します。
    /// </summary>
    private void RebuildPasskeyRows()
    {
        PasskeyRows.Clear();
        foreach (DesktopPasskeyCredential p in Passkeys)
        {
            PasskeyRows.Add(new DesktopPasskeyRow(
                p.Id,
                p.DeviceName,
                p.Transports,
                p.SignCount,
                FormatUiDateTime(p.CreatedAtUtc, "yyyy/MM/dd HH:mm:ss"),
                p.LastUsedAtUtc is { } lu ? FormatUiDateTime(lu, "yyyy/MM/dd HH:mm:ss") : "-",
                p));
        }
    }

}
