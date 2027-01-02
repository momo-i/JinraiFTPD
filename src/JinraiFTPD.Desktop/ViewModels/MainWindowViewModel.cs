// ============================================================================
// ファイル名 : MainWindowViewModel.cs
// 機能概要   : デスクトップ管理 UI のコア状態・DI/API クライアント・ナビゲーション・共通ヘルパーを管理する ViewModel
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================

using System.Collections.ObjectModel;
using System.Security.Authentication;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Models;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// デスクトップ管理 UI のコア状態・DI/API クライアント・ナビゲーション・共通ヘルパーを管理する ViewModel
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private ManagementApiClient _apiClient;
    private readonly DesktopSettingsStore? _settingsStore;
    private bool _isSyncingServerHistorySelection;

    /// <summary>
    /// この ViewModel が使用するローカル設定ストアを取得します（未指定時は null）。
    /// </summary>
    public DesktopSettingsStore? SettingsStore => _settingsStore;

    /// <summary>
    /// 管理 API クライアント生成ファクトリ（既定は <see cref="ManagementApiClient.Create"/>、単体テスト差し替え用）。
    /// </summary>
    public Func<string, bool, ManagementApiClient>? ApiClientFactory { get; set; }

    /// <summary>
    /// [MainWindowViewModel] 保存済み接続先履歴の先頭 URL（未設定時はローカル規定値）でインスタンスを初期化します。
    /// </summary>
    /// <remarks>
    /// 注意点：自己署名証明書を許可する開発・ローカル接続向けクライアントを生成し、<c>desktop-settings.json</c> から履歴を読み込みます。
    /// </remarks>
    public MainWindowViewModel()
        : this(CreateDefaultBootstrapState())
    {
    }

    /// <summary>
    /// [MainWindowViewModel] 既定起動時のクライアントとローカル設定ストアの組からインスタンスを初期化します。
    /// </summary>
    /// <param name="bootstrap">初期化されたクライアントおよび設定ストアのタプル。</param>
    private MainWindowViewModel((ManagementApiClient Client, DesktopSettingsStore Store) bootstrap)
        : this(bootstrap.Client, bootstrap.Store)
    {
    }

    /// <summary>
    /// [MainWindowViewModel] 指定された管理APIクライアントを使用してインスタンスを初期化します。
    /// </summary>
    /// <param name="apiClient">管理APIとの通信に使用するクライアント。</param>
    /// <remarks>
    /// 注意点：ローカル設定ストアを使用しないインメモリ初期化（既存単体テスト互換）を行います。
    /// </remarks>
    public MainWindowViewModel(ManagementApiClient apiClient)
        : this(apiClient, null)
    {
    }

    /// <summary>
    /// [MainWindowViewModel] 指定された管理APIクライアントおよびローカル設定ストアを使用してインスタンスを初期化します。
    /// </summary>
    /// <param name="apiClient">管理APIとの通信に使用するクライアント。</param>
    /// <param name="settingsStore">接続先履歴の永続化に使用するストア（null 可）。</param>
    /// <remarks>
    /// 注意点：settingsStore が指定されている場合、保存済み履歴の先頭 URL を <see cref="NewProfileUrl"/> へ自動設定します。
    /// </remarks>
    public MainWindowViewModel(ManagementApiClient apiClient, DesktopSettingsStore? settingsStore)
    {
        _apiClient = apiClient;
        _settingsStore = settingsStore;
        _apiClient.OnUnauthorized = () => HandleSessionExpired();
        _apiClient.OnDisconnected = reason => _ = InvokeOnUiThreadAsync(() => HandleServerDisconnected(reason));
        _apiClient.OnDisconnectedException = ex => _ = InvokeOnUiThreadAsync(() => HandleNetworkOrTlsException(ex));
        _selectedDashboardInterval = DashboardIntervalOptions[0];
        _selectedDashboardLogLevel = DashboardLogLevelOptions[0];
        _selectedTrafficInterval = TrafficIntervalOptions[1];
        _selectedTrafficRange = TrafficRangeOptions[1];
        _selectedTlsPolicyOption = TlsPolicyOptions[0];
        _selectedLogRetentionOption = LogRetentionOptions[0];
        _selectedAuditExportFormat = AuditExportFormatOptions[0];
        _selectedSessionTimeoutOption = SessionTimeoutOptions[0];
        _selectedConcurrentPolicyOption = ConcurrentPolicyOptions[0];
        _selectedAcmeHookTemplateOption = AcmeHookTemplateOptions[0];
        SelectedDashboardTreeNodes.CollectionChanged += OnSelectedDashboardTreeNodesChanged;
        InitializeDefaultAuditDateRange();
        RegenerateAcmeHookScripts();
        RebuildAcmeWizardSummary();

        if (_settingsStore is not null)
        {
            IReadOnlyList<string> loaded = _settingsStore.Load();
            ApplyServerHistoryList(loaded, selectFirst: true);
        }

        RefreshNavigationItems();
    }

    /// <summary>
    /// [CreateDefaultBootstrapState] 設定ファイルを事前読込して初期クライアントとストアを構築します。
    /// </summary>
    /// <returns>初期接続先ベースの API クライアントと設定ストア。</returns>
    private static (ManagementApiClient Client, DesktopSettingsStore Store) CreateDefaultBootstrapState()
    {
        var store = new DesktopSettingsStore();
        IReadOnlyList<string> history = store.Load();
        string initialUrl = history.Count > 0 ? history[0] : store.GetDefaultLocalServerUrl();
        return (ManagementApiClient.Create(initialUrl, allowSelfSignedCertificate: true), store);
    }

    /// <summary>現在時刻 (UTC) 取得デリゲート（単体テストで固定時刻を注入可能）。</summary>
    public Func<DateTimeOffset> UtcNowProvider { get; set; } = () => DateTimeOffset.UtcNow;

    public Func<string, Task>? CopyToClipboardAsync { get; set; }

    /// <summary>
    /// Windows Hello ネイティブダイアログのオーナーウィンドウハンドル取得デリゲートです。
    /// </summary>
    public Func<IntPtr>? GetWindowHandle { get; set; }

    /// <summary>
    /// SCR-003 の 6 桁 TOTP 入力欄へフォーカスを移動する UI デリゲートです。
    /// </summary>
    public Action? FocusLoginTotpInput { get; set; }

    /// <summary>
    /// SCR-003 のパスキー認証ボタンへフォーカスを移動する UI デリゲートです。
    /// </summary>
    public Action? FocusPasskeyMfaButton { get; set; }

    /// <summary>
    /// SCR-041 の PEM ファイル読み込みダイアログを起動しファイルテキストを取得する UI デリゲートです。
    /// </summary>
    public Func<string, Task<string?>>? PickTextFileAsync { get; set; }

    /// <summary>
    /// SCR-041 のスクリプト生成ビルダーから単一ファイルを保存ダイアログ経由で書き出す UI デリゲートです。
    /// </summary>
    public Func<string, string, Task<bool>>? SaveTextFileAsync { get; set; }

    /// <summary>
    /// SCR-044 の .jfbak バックアップファイル読み込みダイアログを起動し (ファイル名, 本文) を取得する UI デリゲートです。
    /// </summary>
    public Func<Task<(string FileName, string Content)?>>? PickBackupFileAsync { get; set; }

    /// <summary>
    /// SCR-044 の暗号化バックアップ(.jfbak)を保存先ダイアログ経由で書き出す UI デリゲートです。
    /// </summary>
    public Func<string, string, Task<bool>>? SaveBackupFileAsync { get; set; }

    [ObservableProperty]
    private bool _isServerConnected;

    [ObservableProperty]
    private bool _isInitialized;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderUserStatusText))]
    private bool _isAuthenticated;

    [ObservableProperty]
    private string _title = "JinraiFTPD";

    [ObservableProperty]
    private string _connectedServerUrl = "https://127.0.0.1:8443";

    [ObservableProperty]
    private bool _allowSelfSignedSsl = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderUserStatusText))]
    private string _currentUsername = "未ログイン";

    /// <summary>画面右上ヘッダに表示する認証状態テキスト（未ログイン時は「未ログイン」、ログイン後は「ID: ユーザー名」）。</summary>
    public string HeaderUserStatusText =>
        IsAuthenticated
        && !string.IsNullOrWhiteSpace(CurrentUsername)
        && !string.Equals(CurrentUsername, "未ログイン", StringComparison.Ordinal)
            ? $"ID: {CurrentUsername}"
            : "未ログイン";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOperate))]
    [NotifyPropertyChangedFor(nameof(CanAdminister))]
    [NotifyPropertyChangedFor(nameof(CanSaveServerSettings))]
    [NotifyPropertyChangedFor(nameof(CanEditModules))]
    [NotifyPropertyChangedFor(nameof(ShowModulesRestartNowButton))]
    [NotifyPropertyChangedFor(nameof(CanExecuteGracefulRestart))]
    [NotifyPropertyChangedFor(nameof(ShowModulesReadOnlyNotice))]
    [NotifyPropertyChangedFor(nameof(CanRunTempGc))]
    [NotifyPropertyChangedFor(nameof(CanExecutePendingDnsVerify))]
    [NotifyPropertyChangedFor(nameof(CanClearAcmeProgress))]
    [NotifyPropertyChangedFor(nameof(ShowAcmeProgressClearButton))]
    [NotifyPropertyChangedFor(nameof(CanManageShareLinks))]
    [NotifyPropertyChangedFor(nameof(ShowShareLinksReadOnlyNotice))]
    [NotifyPropertyChangedFor(nameof(CanManageCluster))]
    [NotifyPropertyChangedFor(nameof(ShowClusterReadOnlyNotice))]
    [NotifyPropertyChangedFor(nameof(IsHolidayCalendarReadOnly))]
    [NotifyPropertyChangedFor(nameof(CanEditHolidayCalendar))]
    [NotifyPropertyChangedFor(nameof(CanClearHolidayCsv))]
    [NotifyPropertyChangedFor(nameof(CanEditSmbShares))]
    [NotifyPropertyChangedFor(nameof(ShowSmbSharesReadOnlyNotice))]
    [NotifyPropertyChangedFor(nameof(IsSmbPasswordInputEnabled))]
    [NotifyPropertyChangedFor(nameof(CanEditSmbCredentials))]
    [NotifyPropertyChangedFor(nameof(ShowSmbCredentialsReadOnlyNotice))]
    [NotifyPropertyChangedFor(nameof(IsSmbCredPasswordInputEnabled))]
    private string _currentRole = "Guest";

    [ObservableProperty]
    private string _hostEngineStatus = "Host: Unknown";

    [ObservableProperty]
    private string _hostEngineStatusColor = "#94A3B8";

    [ObservableProperty]
    private string _hostEngineStatusBadgeBackground = "#1E293B";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInteractionEnabled))]
    private bool _isConnectionLost;

    /// <summary>サーバー接続中（通信断ブロック中ではない）であれば操作を許可します。</summary>
    public bool IsInteractionEnabled => !IsConnectionLost;

    /// <summary>管理画面用 TLS 証明書切替直後に表示する再接続案内メッセージの既定文言です。</summary>
    public const string DefaultManagementTlsSwitchMessage =
        "管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続してください。ステージングや自己署名証明書の場合は『自己署名 TLS 証明書を許可』設定を確認してください。";

    private static readonly TimeSpan ManagementTlsSwitchGraceWindow = TimeSpan.FromMinutes(3);
    private bool _isManagementTlsSwitchPending;
    private DateTimeOffset? _managementTlsSwitchStartedUtc;
    private bool _pendingAcmeJobAppliesManagementTls;

    [ObservableProperty]
    private bool _isManagementTlsCertSwitched;

    [ObservableProperty]
    private string _managementTlsSwitchMessage = DefaultManagementTlsSwitchMessage;

    /// <summary>バックグラウンドの定期ヘルスチェックループを有効にするかどうか（単体テストでは無効化可）。</summary>
    public bool EnableBackgroundHealthPolling { get; set; } = true;

    private CancellationTokenSource? _healthPollingCts;
    private int _healthCheckInFlight;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScr001))]
    [NotifyPropertyChangedFor(nameof(IsScr002))]
    [NotifyPropertyChangedFor(nameof(IsScr003))]
    [NotifyPropertyChangedFor(nameof(IsScr010))]
    [NotifyPropertyChangedFor(nameof(IsScr020))]
    [NotifyPropertyChangedFor(nameof(IsScr021))]
    [NotifyPropertyChangedFor(nameof(IsScr022))]
    [NotifyPropertyChangedFor(nameof(IsScr030))]
    [NotifyPropertyChangedFor(nameof(IsScr031))]
    [NotifyPropertyChangedFor(nameof(IsScr032))]
    [NotifyPropertyChangedFor(nameof(IsScr040))]
    [NotifyPropertyChangedFor(nameof(IsScr041))]
    [NotifyPropertyChangedFor(nameof(IsScr042))]
    [NotifyPropertyChangedFor(nameof(IsScr043))]
    [NotifyPropertyChangedFor(nameof(IsScr044))]
    [NotifyPropertyChangedFor(nameof(IsScr045))]
    [NotifyPropertyChangedFor(nameof(IsScr046))]
    [NotifyPropertyChangedFor(nameof(IsScr047))]
    [NotifyPropertyChangedFor(nameof(IsScr048))]
    [NotifyPropertyChangedFor(nameof(IsScr050))]
    private string _activeScreenId = "SCR-001";

    [ObservableProperty]
    private string _activeScreenTitle = "接続先サーバー選択";

    [ObservableProperty]
    private string _operationFeedback = string.Empty;


    private static readonly ScreenNavigationItem[] AllNavigationItems =
    [
        new("SCR-001", "接続先サーバー選択"),
        new("SCR-002", "初回セットアップ"),
        new("SCR-003", "管理者ログイン"),
        new("SCR-010", "ダッシュボード"),
        new("SCR-020", "FTPユーザー管理"),
        new("SCR-030", "VFS & マウント管理"),
        new("SCR-032", "ストレージ管理"),
        new("SCR-040", "サーバー設定"),
        new("SCR-041", "TLS証明書管理"),
        new("SCR-042", "管理者 & 資格情報"),
        new("SCR-043", "ログ管理 & 監査"),
        new("SCR-044", "バックアップ & リストア"),
        new("SCR-045", "モジュール管理"),
        new("SCR-046", "共有リンク"),
        new("SCR-047", "クラスタ / 同期"),
        new("SCR-048", "統計情報"),
        new("SCR-050", "ヘルプ & バージョン情報"),
    ];

    public ObservableCollection<ScreenNavigationItem> NavigationItems { get; } = [];

    public bool CanOperate => CurrentRole is "Operator" or "SuperAdmin";
    public bool CanAdminister => CurrentRole is "SuperAdmin";

    public bool IsScr001 => ActiveScreenId == "SCR-001";
    public bool IsScr002 => ActiveScreenId == "SCR-002";
    public bool IsScr003 => ActiveScreenId == "SCR-003";
    public bool IsScr010 => ActiveScreenId == "SCR-010";
    public bool IsScr020 => ActiveScreenId == "SCR-020";
    public bool IsScr021 => ActiveScreenId == "SCR-021";
    public bool IsScr022 => ActiveScreenId == "SCR-022";
    public bool IsScr030 => ActiveScreenId == "SCR-030";
    public bool IsScr031 => ActiveScreenId == "SCR-031";
    public bool IsScr032 => ActiveScreenId == "SCR-032";
    public bool IsScr040 => ActiveScreenId == "SCR-040";
    public bool IsScr041 => ActiveScreenId == "SCR-041";
    public bool IsScr042 => ActiveScreenId == "SCR-042";
    public bool IsScr043 => ActiveScreenId == "SCR-043";
    public bool IsScr044 => ActiveScreenId == "SCR-044";
    public bool IsScr045 => ActiveScreenId == "SCR-045";
    public bool IsScr046 => ActiveScreenId == "SCR-046";
    public bool IsScr047 => ActiveScreenId == "SCR-047";
    public bool IsScr048 => ActiveScreenId == "SCR-048";
    public bool IsScr050 => ActiveScreenId == "SCR-050";


    /// <summary>
    /// [OnAllowSelfSignedSslChanged] 自己署名SSL許可設定の変更時にAPIクライアントを再生成します。
    /// </summary>
    /// <param name="value">新しい自己署名SSL許可フラグ。</param>
    /// <remarks>
    /// 注意点：接続先URLが有効なHTTPS URLの場合のみクライアントを再構築します。
    /// </remarks>
    partial void OnAllowSelfSignedSslChanged(bool value)
    {
        if (ServerProfile.IsValidHttpsUrl(ConnectedServerUrl))
        {
            string? token = _apiClient.BearerToken;
            _apiClient = (ApiClientFactory ?? ManagementApiClient.Create)(ConnectedServerUrl, value);
            if (!string.IsNullOrWhiteSpace(token))
            {
                _apiClient.SetBearerToken(token);
            }
            ConfigureApiClientCallbacks();
        }
    }


    /// <summary>
    /// [ApplyAuthenticatedSession] 認証済みセッション情報を反映し、ダッシュボード画面およびポーリングを開始します。
    /// </summary>
    /// <param name="username">ログインした管理者ユーザー名。</param>
    /// <param name="role">割り当てられたロール名。</param>
    /// <remarks>
    /// 注意点：ナビゲーション更新・画面遷移・ダッシュボード自動更新ループ開始の副作用があります。
    /// </remarks>
    public void ApplyAuthenticatedSession(string username, string role)
    {
        CurrentUsername = username;
        CurrentRole = role;
        IsServerConnected = true;
        IsConnectionLost = false;
        IsInitialized = true;
        IsAuthenticated = true;
        LoginNoticeMessage = string.Empty;
        ApplyHealthDisplay(true, true);
        SelectedDashboardInterval ??= DashboardIntervalOptions[0];
        SelectedDashboardLogLevel ??= DashboardLogLevelOptions[0];
        SelectedDisplayTimeZoneOption ??= DisplayTimeZoneOptions[0];
        SelectedBannerSnoozeOption ??= BannerSnoozeOptions[1];
        SelectedHelpSnoozeOption ??= HelpSnoozeOptions[1];
        UpdateDisplayTimeZonePreview();
        _auditDateUserModified = false;
        InitializeDefaultAuditDateRange();
        RefreshNavigationItems();
        NavigateToScreenId("SCR-010");
        _ = LoadDisplayTimeZonePreferenceAsync();
        _ = LoadUpdateStatusAsync();
        StartUpdateStatusPollingLoop();
        UpdateDashboardPollingLoop();
        UpdateHealthPollingLoop();
    }

    /// <summary>
    /// [RefreshNavigationItems] 接続・初期化・認証状態とロールに応じて表示可能なナビゲーション項目を再構築します。
    /// </summary>
    /// <remarks>
    /// 注意点：UIバインド中の NavigationItems コレクションをクリアして再追加します。
    /// </remarks>
    public void RefreshNavigationItems()
    {
        NavigationItems.Clear();
        foreach (ScreenNavigationItem item in AllNavigationItems)
        {
            if (IsScreenVisibleInMenu(item.ScreenId))
            {
                NavigationItems.Add(item);
            }
        }
    }

    /// <summary>
    /// [IsScreenVisibleInMenu] 指定した画面IDが現在の接続・認証状態およびロールでメニューに表示可能かを判定します。
    /// </summary>
    /// <param name="screenId">判定対象の画面ID。</param>
    /// <returns>表示可能な場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private bool IsScreenVisibleInMenu(string screenId)
    {
        if (!IsServerConnected)
        {
            // 状態1: 未接続（起動直後・サーバー未選択・接続エラー時）は SCR-001 のみ表示
            return screenId == "SCR-001";
        }

        if (!IsAuthenticated)
        {
            // 状態2: 接続完了 & 未初期化 -> SCR-001 + SCR-002
            if (!IsInitialized)
            {
                return screenId is "SCR-001" or "SCR-002";
            }

            // 状態3: 接続完了 & 設定済み & 未ログイン -> SCR-001 + SCR-003
            return screenId is "SCR-001" or "SCR-003";
        }

        // 状態4: ログイン完了後は SCR-001 / SCR-002 / SCR-003 を隠し、ロール別管理メニューを表示
        if (screenId is "SCR-001" or "SCR-002" or "SCR-003")
        {
            return false;
        }

        return CurrentRole switch
        {
            "SuperAdmin" => true,
            "Operator" => screenId is not ("SCR-041" or "SCR-044"),
            _ => screenId is "SCR-010" or "SCR-020" or "SCR-030" or "SCR-032" or "SCR-040" or "SCR-042" or "SCR-043" or "SCR-045" or "SCR-046" or "SCR-047" or "SCR-048" or "SCR-050",
        };
    }

    /// <summary>
    /// [NavigateToScreenId] 画面IDに対応するナビゲーション項目を検索して画面遷移を実行します。
    /// </summary>
    /// <param name="screenId">遷移先の画面ID。</param>
    /// <remarks>
    /// 注意点：該当する画面IDが存在しない場合は遷移を行いません。
    /// </remarks>
    private void NavigateToScreenId(string screenId)
    {
        ScreenNavigationItem? target = AllNavigationItems.FirstOrDefault(n => n.ScreenId == screenId);
        if (target is not null)
        {
            NavigateTo(target);
        }
    }

    /// <summary>
    /// [ApplyHealthDisplay] Host / Engine の稼働状態テキストおよびバッジ配色を更新します。
    /// </summary>
    /// <param name="hostConnected">Host API へ接続できている場合は true。</param>
    /// <param name="engineConnected">Rust FTP/FTPS エンジンが接続中の場合は true。</param>
    public void ApplyHealthDisplay(bool hostConnected, bool engineConnected)
    {
        if (!hostConnected)
        {
            HostEngineStatus = "Host: Disconnected / Engine: Disconnected";
            HostEngineStatusColor = "#FECACA";
            HostEngineStatusBadgeBackground = "#7F1D1D";
        }
        else if (!engineConnected)
        {
            HostEngineStatus = "Host: Running / Engine: Disconnected";
            HostEngineStatusColor = "#FDE68A";
            HostEngineStatusBadgeBackground = "#451A03";
        }
        else
        {
            HostEngineStatus = "Host: Running / Engine: Connected";
            HostEngineStatusColor = "#86EFAC";
            HostEngineStatusBadgeBackground = "#052E16";
        }
    }

    /// <summary>
    /// [HandleSessionExpired] APIから未認証応答を受けた際に既定メッセージでセッション状態をリセットしログイン画面へ戻します。
    /// </summary>
    public void HandleSessionExpired() => HandleSessionExpired(null);

    /// <summary>
    /// [HandleSessionExpired] APIから未認証応答を受けた際にセッション状態をリセットしログイン画面へ戻します。
    /// </summary>
    /// <param name="reason">ログイン画面へ表示する失効理由（null時は既定メッセージ）。</param>
    /// <remarks>
    /// 注意点：未認証状態では重複実行せず、ポーリング停止とトークン破棄を行います。
    /// </remarks>
    public void HandleSessionExpired(string? reason)
    {
        if (!IsAuthenticated) return;
        _apiClient.SetBearerToken(null);
        CurrentUsername = "未ログイン";
        CurrentRole = "Guest";
        ResetMaintenanceUiOnLogout();
        ResetUpdateUiOnLogout();
        IsAuthenticated = false;
        IsServerConnected = true;
        IsConnectionLost = false;
        IsInitialized = true;
        IsMfaRequired = false;
        HasPasskeys = false;
        CanUseDesktopPasskey = false;
        PasskeyNoticeMessage = string.Empty;
        PendingMfaToken = null;
        LoginPassword = string.Empty;
        LoginTotpCode = string.Empty;
        LoginNoticeMessage = string.IsNullOrWhiteSpace(reason)
            ? "セッションが終了しました。タイムアウト、強制ログアウト、またはサーバー再起動が発生した可能性があります。"
            : reason;
        UpdateDashboardPollingLoop();
        ResetSettingsSubmenuState();
        RefreshNavigationItems();
        NavigateToScreenId("SCR-003");
        _ = RefreshServerPasskeyStatusAsync();
        OperationFeedback = LoginNoticeMessage;
    }

    /// <summary>
    /// [IsManagementUsage] 指定された証明書用途文字列が管理画面 HTTPS 用証明書を切り替えるかどうかを判定します。
    /// </summary>
    /// <param name="usage">証明書用途（Ftps / ManagementHttps / Management / Both 等）。</param>
    /// <returns>管理画面用証明書を切り替える用途の場合は true。</returns>
    public static bool IsManagementUsage(string? usage)
        => string.Equals(usage, "ManagementHttps", StringComparison.OrdinalIgnoreCase)
            || string.Equals(usage, "Management", StringComparison.OrdinalIgnoreCase)
            || string.Equals(usage, "Both", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// [MarkManagementTlsSwitchPending] 管理画面 TLS 証明書切替直後フラグと猶予開始時刻を記録します。
    /// </summary>
    private void MarkManagementTlsSwitchPending()
    {
        _isManagementTlsSwitchPending = true;
        _managementTlsSwitchStartedUtc = UtcNowProvider();
    }

    /// <summary>
    /// [IsWithinManagementTlsSwitchWindow] 管理画面 TLS 証明書切替猶予期間内かどうかを判定します。
    /// </summary>
    /// <returns>切替猶予期間内の場合は true。</returns>
    private bool IsWithinManagementTlsSwitchWindow()
    {
        if (!_isManagementTlsSwitchPending || _managementTlsSwitchStartedUtc is not { } started)
        {
            return false;
        }

        if (UtcNowProvider() - started <= ManagementTlsSwitchGraceWindow)
        {
            return true;
        }

        _isManagementTlsSwitchPending = false;
        _managementTlsSwitchStartedUtc = null;
        return false;
    }

    /// <summary>
    /// [HandleNetworkOrTlsException] 通信断および TLS 例外を判別し、管理画面証明書切替直後の場合は再接続案内バナーを表示します。
    /// </summary>
    /// <param name="ex">発生した例外。</param>
    public void HandleNetworkOrTlsException(Exception ex)
    {
        bool duringMgmtTlsSwitch = IsManagementTlsCertSwitched
            || IsWithinManagementTlsSwitchWindow()
            || (_pendingAcmeJobAppliesManagementTls && IsAcmeProgressRunning);
        if (duringMgmtTlsSwitch
            && (IsManagementTlsCertSwitched
                || ManagementApiClient.IsTlsCertificateException(ex)
                || ex is HttpRequestException { StatusCode: null }))
        {
            HandleManagementTlsCertificateSwitched(ex.Message);
            return;
        }

        HandleServerDisconnected(ex.Message);
    }

    /// <summary>
    /// [HandleManagementTlsCertificateSwitched] 管理画面 TLS 証明書切替後の再接続案内状態へ遷移し、通常のサーバー切断表示を抑止します。
    /// </summary>
    /// <param name="detail">任意の補足エラー詳細。</param>
    public void HandleManagementTlsCertificateSwitched(string? detail = null)
    {
        IsManagementTlsCertSwitched = true;
        IsConnectionLost = false;
        IsServerConnected = true;
        PauseAcmeProgressPolling();
        ManagementTlsSwitchMessage = string.IsNullOrWhiteSpace(detail)
            ? DefaultManagementTlsSwitchMessage
            : $"{DefaultManagementTlsSwitchMessage} ({detail})";
        OperationFeedback = DefaultManagementTlsSwitchMessage;
    }

    /// <summary>
    /// [ReconnectAfterTlsSwitchAsync] 管理画面 TLS 証明書切替後に現在の『自己署名 TLS 証明書を許可』設定で API クライアントを再構築して再接続します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public async Task ReconnectAfterTlsSwitchAsync(CancellationToken ct = default)
    {
        if (!ServerProfile.IsValidHttpsUrl(ConnectedServerUrl))
        {
            ManagementTlsSwitchMessage = "有効な接続先 HTTPS URL が設定されていません。";
            return;
        }

        string? token = _apiClient.BearerToken;
        _apiClient = (ApiClientFactory ?? ManagementApiClient.Create)(ConnectedServerUrl, AllowSelfSignedSsl);
        if (!string.IsNullOrWhiteSpace(token))
        {
            _apiClient.SetBearerToken(token);
        }
        ConfigureApiClientCallbacks();

        try
        {
            DesktopSystemHealth? health = await _apiClient.GetHealthAsync(ct);
            if (health is null)
            {
                IsManagementTlsCertSwitched = true;
                IsConnectionLost = false;
                ManagementTlsSwitchMessage = DefaultManagementTlsSwitchMessage;
                OperationFeedback = "新しい証明書での再接続に失敗しました。『自己署名 TLS 証明書を許可』設定を確認してください。";
                return;
            }

            IsManagementTlsCertSwitched = false;
            _isManagementTlsSwitchPending = false;
            _managementTlsSwitchStartedUtc = null;
            IsConnectionLost = false;
            IsServerConnected = true;
            IsInitialized = health.IsInitialized;
            ApplyHealthDisplay(true, health.IsEngineConnected);

            if (IsAuthenticated)
            {
                (bool reachable, bool authenticated, _) = await _apiClient.CheckSessionAsync(ct);
                if (reachable && !authenticated)
                {
                    HandleSessionExpired("新しい管理画面証明書へ再接続しました。再度ログインしてください。");
                    return;
                }
            }

            OperationFeedback = "新しい管理画面 TLS 証明書で再接続しました。";
            UpdateDashboardPollingLoop();
            UpdateHealthPollingLoop();

            if (IsAuthenticated && string.Equals(ActiveScreenId, "SCR-041", StringComparison.Ordinal))
            {
                await LoadCertificatesCoreAsync(loadDraft: false, ct, showReloadFeedback: false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            HandleManagementTlsCertificateSwitched(ex.Message);
        }
    }

    /// <summary>
    /// [DismissManagementTlsSwitchBanner] 管理画面 TLS 証明書切替案内バナーを閉じ、切替中状態を解除します。
    /// </summary>
    [RelayCommand]
    public void DismissManagementTlsSwitchBanner()
    {
        IsManagementTlsCertSwitched = false;
        _isManagementTlsSwitchPending = false;
        _managementTlsSwitchStartedUtc = null;
    }

    /// <summary>
    /// [HandleServerDisconnected] サーバー通信断を検知した際に切断状態・ステータス赤表示・操作ブロックへ即時遷移し、再接続ポーリングを開始します。
    /// </summary>
    /// <param name="reason">切断理由（診断用）。</param>
    public void HandleServerDisconnected(string? reason = null)
    {
        if (!IsServerConnected && !IsAuthenticated && ActiveScreenId == "SCR-001" && !IsConnectionLost)
        {
            return;
        }

        bool wasLost = IsConnectionLost;
        IsServerConnected = false;
        IsConnectionLost = true;
        ApplyHealthDisplay(false, false);
        OperationFeedback = string.IsNullOrWhiteSpace(reason)
            ? "サーバーとの接続が切断されました。再接続を待機しています..."
            : $"サーバーとの接続が切断されました。原因: {reason}。再接続を待機しています...";
        UpdateDashboardPollingLoop();
        if (!wasLost)
        {
            UpdateHealthPollingLoop();
        }
    }

    /// <summary>
    /// [ReturnToServerSelectionAsync] 通信断バナーから接続先設定画面（SCR-001）へ戻り、再接続監視を停止します。
    /// </summary>
    [RelayCommand]
    public async Task ReturnToServerSelectionAsync()
    {
        _apiClient.SetBearerToken(null);
        IsManagementTlsCertSwitched = false;
        _isManagementTlsSwitchPending = false;
        _managementTlsSwitchStartedUtc = null;
        _pendingAcmeJobAppliesManagementTls = false;
        IsConnectionLost = false;
        IsServerConnected = false;
        IsAuthenticated = false;
        IsInitialized = false;
        ResetServerPasskeyLoginState();
        CurrentUsername = "未ログイン";
        CurrentRole = "Guest";
        ResetMaintenanceUiOnLogout();
        ResetUpdateUiOnLogout();
        LoginPassword = string.Empty;
        LoginTotpCode = string.Empty;
        LoginNoticeMessage = string.Empty;
        ApplyHealthDisplay(false, false);
        UpdateDashboardPollingLoop();
        UpdateHealthPollingLoop();
        ResetSettingsSubmenuState();
        RefreshNavigationItems();
        NavigateToScreenId("SCR-001");
        OperationFeedback = "接続先サーバーを選択または変更してください。";
        await Task.CompletedTask;
    }

    /// <summary>
    /// [RetryConnectionAsync] 切断バナーの「今すぐ再試行」ボタンから手動でヘルスチェック・再接続確認を実行します。
    /// </summary>
    [RelayCommand]
    public Task RetryConnectionAsync(CancellationToken ct = default) => CheckServerHealthOnceAsync(ct);

    /// <summary>
    /// [CheckServerHealthOnceAsync] 1 回分の軽量ヘルスチェックを実行し、切断検知・Engine 状態更新・再接続時のセッション復帰を行います。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task CheckServerHealthOnceAsync(CancellationToken ct = default)
    {
        if (Interlocked.CompareExchange(ref _healthCheckInFlight, 1, 0) != 0)
        {
            return;
        }

        try
        {
            DesktopSystemHealth? health = await _apiClient.GetHealthAsync(ct);
            if (health is null)
            {
                if (!IsManagementTlsCertSwitched && (IsServerConnected || IsConnectionLost || IsAuthenticated))
                {
                    await InvokeOnUiThreadAsync(() => HandleServerDisconnected("応答なし"));
                }

                return;
            }

            bool wasDisconnected = IsConnectionLost || !IsServerConnected;
            await InvokeOnUiThreadAsync(() =>
            {
                ApplyHealthDisplay(true, health.IsEngineConnected);
                ApplyHealthMaintenanceBanner(health);
            });

            if (!wasDisconnected)
            {
                return;
            }

            if (!health.IsInitialized)
            {
                await InvokeOnUiThreadAsync(() =>
                {
                    _apiClient.SetBearerToken(null);
                    IsConnectionLost = false;
                    IsServerConnected = true;
                    IsInitialized = false;
                    IsAuthenticated = false;
                    ResetMaintenanceUiOnLogout();
                    CurrentUsername = "未ログイン";
                    CurrentRole = "Guest";
                    RefreshNavigationItems();
                    TryPresetLocalBootstrapToken();
                    NavigateToScreenId("SCR-002");
                    OperationFeedback = "サーバーへ再接続しました。未初期化のため初回設定へ移動します。";
                    UpdateDashboardPollingLoop();
                    UpdateHealthPollingLoop();
                });
                return;
            }

            if (IsAuthenticated)
            {
                (bool reachable, bool authenticated, _) = await _apiClient.CheckSessionAsync(ct);
                if (!reachable)
                {
                    await InvokeOnUiThreadAsync(() => HandleServerDisconnected("セッション再確認タイムアウト"));
                    return;
                }

                await InvokeOnUiThreadAsync(() =>
                {
                    IsConnectionLost = false;
                    IsServerConnected = true;
                    IsInitialized = true;
                    if (authenticated)
                    {
                        OperationFeedback = "サーバーへ再接続しました。";
                        UpdateDashboardPollingLoop();
                    }
                    else
                    {
                        HandleSessionExpired("サーバーへ再接続しました。再度ログインしてください。");
                    }

                    UpdateHealthPollingLoop();
                });
                return;
            }

            await InvokeOnUiThreadAsync(() =>
            {
                IsConnectionLost = false;
                IsServerConnected = true;
                IsInitialized = true;
                RefreshNavigationItems();
                NavigateToScreenId("SCR-003");
                _ = RefreshServerPasskeyStatusAsync();
                LoginNoticeMessage = "サーバーへ再接続しました。ログインしてください。";
                OperationFeedback = LoginNoticeMessage;
                UpdateHealthPollingLoop();
            });
        }
        finally
        {
            Volatile.Write(ref _healthCheckInFlight, 0);
        }
    }

    /// <summary>
    /// [UpdateHealthPollingLoop] サーバー接続状態に応じた定期ヘルスチェックループ（通常5秒、切断中3秒）を制御します。
    /// </summary>
    private void UpdateHealthPollingLoop()
    {
        CancelAndDisposeCts(ref _healthPollingCts);

        if (!EnableBackgroundHealthPolling || (!IsServerConnected && !IsConnectionLost))
        {
            return;
        }

        int intervalSec = IsConnectionLost ? 3 : 5;
        var cts = new CancellationTokenSource();
        _healthPollingCts = cts;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSec));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    await CheckServerHealthOnceAsync(cts.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        }, cts.Token);
    }

    /// <summary>
    /// [DisconnectServerAsync] サーバーからログアウトおよび切断し、接続先選択画面へ戻します。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ポーリング停止および認証情報のクリアを行います。
    /// </remarks>
    [RelayCommand]
    public async Task DisconnectServerAsync()
    {
        await _apiClient.LogoutAsync();
        IsServerConnected = false;
        IsConnectionLost = false;
        IsInitialized = false;
        IsAuthenticated = false;
        IsStep1Authenticated = false;
        IsMfaRequired = false;
        HasPasskeys = false;
        CanUseDesktopPasskey = false;
        PasskeyNoticeMessage = string.Empty;
        ResetServerPasskeyLoginState();
        PendingMfaToken = null;
        CurrentUsername = "未ログイン";
        CurrentRole = "Guest";
        ResetMaintenanceUiOnLogout();
        ResetUpdateUiOnLogout();
        LoginPassword = string.Empty;
        LoginTotpCode = string.Empty;
        LoginNoticeMessage = string.Empty;
        ApplyHealthDisplay(false, false);
        UpdateDashboardPollingLoop();
        UpdateHealthPollingLoop();
        RefreshNavigationItems();
        NavigateToScreenId("SCR-001");
        OperationFeedback = "サーバーから切断しました。接続先サーバーを選択してください。";
    }

    /// <summary>
    /// [LogoutAsync] 現在の管理者セッションをログアウトし、ログイン画面へ遷移します。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：サーバー接続状態は維持したまま認証状態のみを解除します。
    /// </remarks>

    /// [NavigateTo] 指定された画面項目へ切り替え、認証済みの場合は画面に必要な初期データを読み込みます。
    /// </summary>
    /// <param name="item">遷移先のナビゲーション項目（null の場合は何もしません）。</param>
    /// <remarks>
    /// 注意点：画面別のデータ読込はファイア・アンド・フォーゲットで非同期起動します。
    /// </remarks>
    [RelayCommand]
    public void NavigateTo(ScreenNavigationItem? item)
    {
        if (item is null || IsConnectionLost)
        {
            return;
        }

        string previousScreen = ActiveScreenId;
        if (string.Equals(previousScreen, "SCR-041", StringComparison.Ordinal) &&
            !string.Equals(item.ScreenId, "SCR-041", StringComparison.Ordinal))
        {
            PauseAcmeProgressPolling();
        }
        else if (!string.Equals(previousScreen, "SCR-041", StringComparison.Ordinal) &&
            string.Equals(item.ScreenId, "SCR-041", StringComparison.Ordinal))
        {
            ResetAcmeProgressSelectionUi();
        }
        if ((string.Equals(previousScreen, "SCR-050", StringComparison.Ordinal) &&
            !string.Equals(item.ScreenId, "SCR-050", StringComparison.Ordinal))
            || string.Equals(item.ScreenId, "SCR-050", StringComparison.Ordinal))
        {
            UpdateFeedbackMessage = string.Empty;
        }

        ActiveScreenId = item.ScreenId;
        ActiveScreenTitle = item.Title;
        OnNavigatedForSettingsSubmenu(previousScreen, item.ScreenId);
        if (!IsAuthenticated) return;

        if (item.ScreenId == "SCR-010")
        {
            _ = RefreshDashboardAsync();
            _ = RefreshTrafficHistoryAsync();
        }
        else if (item.ScreenId == "SCR-020")
        {
            _ = RunSafeAsync(() => LoadUsersCoreAsync(showReloadFeedback: false, clearMessages: true, CancellationToken.None));
        }
        else if (item.ScreenId == "SCR-030")
        {
            _ = LoadMountsAsync();
            _ = LoadAclsAsync();
        }
        else if (item.ScreenId == "SCR-032")
        {
            _ = LoadQuotasAsync();
        }
        else if (item.ScreenId == "SCR-040")
        {
            _ = LoadSettingsAsync();
        }
        else if (item.ScreenId == "SCR-041")
        {
            _ = RunSafeAsync(() => LoadCertificatesCoreAsync(loadDraft: true, CancellationToken.None, showReloadFeedback: false, keepProgressSelection: false));
        }
        else if (item.ScreenId == "SCR-042")
        {
            UpdatePasskeyAvailability();
            if (CanAdminister)
            {
                _ = LoadAdminUsersAsync();
            }
            else
            {
                AdminUserRows.Clear();
            }

            _ = LoadPasskeysAsync();
            _ = LoadActiveSessionsAsync();
        }
        else if (item.ScreenId == "SCR-043")
        {
            _ = LoadAuditLogsAsync();
            _ = LoadLogFilesAsync();
        }
        else if (item.ScreenId == "SCR-050")
        {
            UpdateFeedbackMessage = string.Empty;
            _ = LoadSystemInfoAsync();
        }
        else if (item.ScreenId == "SCR-044")
        {
            BackupExportErrorMessage = string.Empty;
            BackupExportFeedbackMessage = string.Empty;
            BackupAutoErrorMessage = string.Empty;
            BackupAutoFeedbackMessage = string.Empty;
            BackupFilesErrorMessage = string.Empty;
            BackupFilesFeedbackMessage = string.Empty;
            BackupRestoreErrorMessage = string.Empty;
            BackupRestoreFeedbackMessage = string.Empty;
            _ = LoadAutoBackupSettingsAsync();
            _ = LoadBackupFilesAsync(1);
        }
        else if (item.ScreenId == "SCR-045")
        {
            _ = LoadModulesAsync();
        }
        else if (item.ScreenId == "SCR-046")
        {
            _ = LoadShareLinksScreenAsync();
        }
        else if (item.ScreenId == "SCR-047")
        {
            _ = LoadClusterScreenAsync();
        }
        else if (item.ScreenId == "SCR-048")
        {
            _ = LoadStatsScreenAsync();
        }
    }


    /// <summary>
    /// [InvokeOnUiThreadAsync] 指定されたアクションをUIスレッド上で実行します。
    /// </summary>
    /// <param name="action">実行する処理。</param>
    /// <returns>処理完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：既にUIスレッド上またはアプリケーション未初期化時は即座に同期実行します。
    /// </remarks>
    private static Task InvokeOnUiThreadAsync(Action action)
    {
        if (Avalonia.Application.Current is null || Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }


    /// <summary>
    /// [FormatBytes] バイト数を KB / MB / GB / TB 単位の可読文字列へ整形します。
    /// </summary>
    /// <param name="bytes">フォーマット対象のバイト数。</param>
    /// <returns>単位付きの整形済みサイズ文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1L << 40) return $"{bytes / (double)(1L << 40):F2} TB";
        if (bytes >= 1L << 30) return $"{bytes / (double)(1L << 30):F2} GB";
        if (bytes >= 1L << 20) return $"{bytes / (double)(1L << 20):F2} MB";
        return $"{bytes / 1024.0:F2} KB";
    }


    private static string FormatBulletLines(IEnumerable<string> errors)
    {
        string[] lines = errors
            .Select(e => (e ?? string.Empty).Trim().TrimStart('・', '•').Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .Distinct(StringComparer.Ordinal)
            .Select(e => $"・{e}")
            .ToArray();
        return lines.Length == 0 ? string.Empty : string.Join("\n", lines);
    }


    /// <summary>
    /// [OnActiveScreenIdChanged] 画面遷移時に SCR-041 / SCR-010 のバックグラウンドポーリング状態を更新します。
    /// </summary>
    /// <param name="value">遷移後の画面 ID。</param>
    partial void OnActiveScreenIdChanged(string value)
    {
        if (!string.Equals(value, "SCR-041", StringComparison.Ordinal))
        {
            PauseAcmeProgressPolling();
        }
        UpdateDashboardPollingLoop();
    }


    /// <summary>
    /// [FormatUiDateTime] 指定された UTC 日時を現在アクティブな表示タイムゾーンへ変換して書式化します。
    /// </summary>
    /// <param name="timestamp">変換対象の日時。</param>
    /// <param name="format">出力フォーマット文字列。</param>
    /// <returns>変換・整形済みの日時文字列。</returns>
    private string FormatUiDateTime(DateTimeOffset timestamp, string format = "yyyy/MM/dd HH:mm:ss")
        => DisplayTimeZoneHelper.FormatTimestamp(timestamp, ActiveDisplayTimeZone, format);

    /// <summary>
    /// [UpdateDisplayTimeZonePreview] 設定画面のタイムゾーン選択に対応する現在時刻プレビューを更新します。
    /// </summary>
    private void UpdateDisplayTimeZonePreview()
    {
        string tz = SelectedDisplayTimeZoneOption?.Id ?? ActiveDisplayTimeZone;
        DisplayTimeZonePreviewText = $"現在時刻プレビュー: {DisplayTimeZoneHelper.FormatPreview(DateTimeOffset.UtcNow, tz)}";
    }

    /// <summary>
    /// [ApplyDisplayTimeZoneToUi] 指定された表示タイムゾーン識別子を ViewModel 状態およびコンボボックス選択値へ反映します。
    /// </summary>
    /// <param name="timeZoneId">サーバー設定または入力から取得したタイムゾーン識別子。</param>
    private void ApplyDisplayTimeZoneToUi(string? timeZoneId)
    {
        string normalized = DisplayTimeZoneHelper.Normalize(timeZoneId);
        ActiveDisplayTimeZone = normalized;

        DisplayTimeZoneOption? existing = DisplayTimeZoneOptions.FirstOrDefault(
            o => string.Equals(o.Id, normalized, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new DisplayTimeZoneOption(normalized, normalized);
            DisplayTimeZoneOptions.Add(existing);
        }

        SelectedDisplayTimeZoneOption = existing;
        UpdateDisplayTimeZonePreview();
    }

    /// <summary>
    /// [LoadDisplayTimeZonePreferenceAsync] ログイン直後にサーバー設定から表示タイムゾーンを取得し全画面フォーマッタへ適用します。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    private async Task LoadDisplayTimeZonePreferenceAsync()
    {
        try
        {
            DesktopServerSettings? settings = await _apiClient.GetSettingsAsync();
            if (settings is not null)
            {
                await InvokeOnUiThreadAsync(() =>
                {
                    ApplyDisplayTimeZoneToUi(settings.DisplayTimeZone);
                    if (!_auditDateUserModified)
                    {
                        InitializeDefaultAuditDateRange();
                    }
                    RefreshAllTimestampDisplays();
                });
            }
        }
        catch
        {
            // Keep default "auto" if settings fetch fails
        }
    }

    /// <summary>
    /// [RefreshAllTimestampDisplays] 表示タイムゾーンの変更後に各画面の日時表示コレクションを即時再構築します。
    /// </summary>
    private void RefreshAllTimestampDisplays()
    {
        RebuildDashboardLogDisplayItems();
        RebuildDashboardInspector();
        RebuildTrafficChartGeometry();
        RebuildUserGridRows();
        if (SelectedUserRow is not null)
        {
            DetailLastLogonText = SelectedUserRow.Raw.LastOnlineAtUtc is { } lastOn
                ? FormatUiDateTime(lastOn, "yyyy/MM/dd HH:mm")
                : "-";
        }
        RebuildActiveSessionRows();
        RebuildPasskeyRows();
        RebuildAuditLogRows();
        RebuildQuotaRows();
        RebuildSmbShareRows();
        if (_lastAuditIntegrity is not null)
        {
            ApplyAuditIntegrityDisplay(_lastAuditIntegrity);
        }
        if (_lastTempGcResult is not null)
        {
            TempGcExecutedAtDisplay = FormatUiDateTime(_lastTempGcResult.ExecutedAtUtc, "yyyy/MM/dd HH:mm:ss");
        }
        if (_lastSystemInfo is not null)
        {
            SystemServerStartedAtDisplay = FormatUiDateTime(_lastSystemInfo.ServerStartedAtUtc, "yyyy/MM/dd HH:mm:ss");
        }
        if (_lastCertOverview is not null)
        {
            RebuildCertificateDisplays();
        }
        RefreshIpBlockTimestamps();
        RefreshBackupPreviewTimestamp();
        RefreshAutoBackupTimestamps();
        RefreshMaintenanceTimestampDisplay();
        RefreshAcmeWizardTimestampTexts();
        RefreshLogFileRowTimestamps();
    }


    /// <summary>
    /// [ConfigureApiClientCallbacks] 現在の API クライアントへ未認証および通信断検知コールバックを設定します。
    /// </summary>
    private void ConfigureApiClientCallbacks()
    {
        _apiClient.OnUnauthorized = HandleSessionExpired;
        _apiClient.OnDisconnected = reason => _ = InvokeOnUiThreadAsync(() => HandleServerDisconnected(reason));
        _apiClient.OnDisconnectedException = ex => _ = InvokeOnUiThreadAsync(() => HandleNetworkOrTlsException(ex));
    }

    /// <summary>
    /// [RunSafeAsync] 非同期コマンド処理を安全に実行し、未認証エラーや例外を共通ハンドリングします。
    /// </summary>
    /// <param name="action">実行する非同期処理デリゲート。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：認証中の HttpStatusCode.Unauthorized 発生時は HandleSessionExpired を呼び出し、その他の例外は OperationFeedback に記録します。
    /// </remarks>
    private async Task RunSafeAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Unauthorized && IsAuthenticated)
        {
            HandleSessionExpired();
        }
        catch (AuthenticationException ex)
        {
            HandleNetworkOrTlsException(ex);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            HandleNetworkOrTlsException(ex);
        }
        catch (HttpRequestException ex)
        {
            OperationFeedback = $"管理 API エラー (HTTP {(int)ex.StatusCode!}): {ex.Message}";
        }
        catch (OperationCanceledException) when (!IsConnectionLost)
        {
            OperationFeedback = "リクエストがタイムアウトまたはキャンセルされました。サーバーは稼働中ですので再試行してください。";
        }
        catch (TimeoutException ex)
        {
            OperationFeedback = ex.Message;
        }
        catch (Exception ex)
        {
            OperationFeedback = $"通信・処理エラー: {ex.Message}";
        }
    }

}
