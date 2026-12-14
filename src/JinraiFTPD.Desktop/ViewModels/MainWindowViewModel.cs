// ============================================================================
// ファイル名 : MainWindowViewModel.cs
// 機能概要   : デスクトップ管理UIのメイン画面および各管理画面の状態・コマンドを統合管理するViewModel
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Collections.ObjectModel;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Models;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [ScreenNavigationItem] ナビゲーションメニューの画面項目を表します。
/// </summary>
/// <param name="ScreenId">画面識別子。</param>
/// <param name="Title">画面表示タイトル。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record ScreenNavigationItem(string ScreenId, string Title)
{
    public bool IsSettingsItem => string.Equals(ScreenId, "SCR-040", StringComparison.Ordinal);
}

/// <summary>
/// [AcmeProviderChoice] ACME CA プロバイダ選択肢の API 値と画面表示名を表します。
/// </summary>
/// <param name="Value">API およびドラフト保存で使用する内部識別子。</param>
/// <param name="DisplayName">ドロップダウンに表示する補足付きラベル。</param>
public sealed record AcmeProviderChoice(string Value, string DisplayName);

/// <summary>
/// [AclPrincipalOption] ACL設定画面で選択可能なプリンシパル候補を表します。
/// </summary>
/// <param name="PrincipalType">プリンシパル種別（User または Group）。</param>
/// <param name="PrincipalId">プリンシパルの一意識別子。</param>
/// <param name="DisplayLabel">画面表示用ラベル。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record AclPrincipalOption(string PrincipalType, Guid PrincipalId, string DisplayLabel)
{
    /// <summary>
    /// [ToString] プリンシパル候補の表示用文字列を返します。
    /// </summary>
    /// <returns>画面表示用ラベル文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public override string ToString() => DisplayLabel;
}

/// <summary>
/// [AclDisplayEntry] ACL一覧に表示するアクセス制御エントリを表します。
/// </summary>
/// <param name="Id">ACL ルール ID。</param>
/// <param name="VirtualPathPrefix">対象の仮想パスプレフィックス。</param>
/// <param name="PrincipalType">プリンシパル種別（User または Group）。</param>
/// <param name="PrincipalId">プリンシパルの一意識別子。</param>
/// <param name="PrincipalLabel">プリンシパル表示名。</param>
/// <param name="Effect">適用効果（Allow または Deny）。</param>
/// <param name="PermissionsMask">権限ビットマスク。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record AclDisplayEntry(
    Guid Id,
    string VirtualPathPrefix,
    string PrincipalType,
    Guid PrincipalId,
    string PrincipalLabel,
    string Effect,
    int PermissionsMask);

/// <summary>
/// [DesktopFtpGroupDisplay] グループ一覧表示用のFTPグループ情報を表します。
/// </summary>
/// <param name="Id">グループID。</param>
/// <param name="Name">グループ名。</param>
/// <param name="Description">グループの説明（未設定時は null）。</param>
/// <param name="IsEnabled">グループが有効かどうか。</param>
/// <param name="MemberCount">所属メンバー数。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record DesktopFtpGroupDisplay(Guid Id, string Name, string? Description, bool IsEnabled, int MemberCount)
{
    /// <summary>グループ一覧の「説明」列向け表示文字列（未入力時は "-"）を取得します。</summary>
    public string DescriptionDisplay => string.IsNullOrWhiteSpace(Description) ? "-" : Description.Trim();
}

/// <summary>
/// [DesktopUserGridRow] ユーザー一覧グリッドの1行分の表示データを表します。
/// </summary>
/// <param name="Id">ユーザーID。</param>
/// <param name="Username">ユーザー名。</param>
/// <param name="UserLevel">ユーザー権限レベル。</param>
/// <param name="GroupName">所属グループ名表示。</param>
/// <param name="EnableText">有効状態の表示文字列。</param>
/// <param name="ExpirationText">有効期限の表示文字列。</param>
/// <param name="LastOnlineText">最終オンライン日時の表示文字列。</param>
/// <param name="UpText">累計アップロード量の表示文字列。</param>
/// <param name="DownText">累計ダウンロード量の表示文字列。</param>
/// <param name="Raw">元のFTPユーザーモデル。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record DesktopUserGridRow(
    Guid Id,
    string Username,
    string UserLevel,
    string GroupName,
    string EnableText,
    string ExpirationText,
    string LastOnlineText,
    string UpText,
    string DownText,
    DesktopFtpUser Raw,
    bool IsLocked = false,
    string LockStatusText = "正常");

/// <summary>
/// [AdminRoleOption] SCR-042 管理者ロール選択ドロップダウンの選択肢を表します。
/// </summary>
/// <param name="Value">API 内部で使用するロール識別子。</param>
/// <param name="DisplayName">画面表示用の日本語ロール名。</param>
public sealed record AdminRoleOption(string Value, string DisplayName)
{
    /// <inheritdoc/>
    public override string ToString() => DisplayName;
}

/// <summary>
/// [DesktopAdminUserRow] 管理者一覧グリッドの1行分の表示項目を表します。
/// </summary>
public sealed record DesktopAdminUserRow(
    Guid Id,
    string Username,
    string Role,
    bool TotpEnabled,
    int FailedLoginCount,
    bool IsLocked,
    string LockStatusText,
    bool CanUnlock,
    string RoleDisplay = "",
    bool CanDelete = false,
    string DeleteDisabledReason = "");

/// <summary>
/// [DesktopActiveSessionRow] SCR-042 アクティブセッション一覧の1行分の表示項目を表します。
/// </summary>
public sealed record DesktopActiveSessionRow(
    string SessionId,
    Guid AdminUserId,
    string Username,
    string Role,
    string ClientType,
    string ClientTypeDisplay,
    string RemoteIpAddress,
    string CreatedAtDisplay,
    string LastAccessedAtDisplay,
    bool IsCurrentSession,
    bool CanForceLogout,
    string RoleDisplay = "");

/// <summary>
/// [AcmeHookTemplateOption] SCR-041 外部フックサンプル生成ビルダーのテンプレート選択肢を表します。
/// </summary>
/// <param name="Key">テンプレート識別子（<see cref="AcmeHookTemplateKind"/>）。</param>
/// <param name="DisplayName">画面表示名。</param>
public sealed record AcmeHookTemplateOption(string Key, string DisplayName)
{
    /// <summary>選択肢の文字列表現として表示名を返します。</summary>
    public override string ToString() => DisplayName;
}

/// <summary>
/// [MainWindowViewModel] 管理デスクトップアプリの画面状態、認証セッション、および各管理機能のコマンドを提供するViewModelです。
/// </summary>
/// <remarks>
/// 注意点：UIスレッドからのバインディング更新を前提としており、非同期ポーリングからの更新はUIディスパッチャ経由で行います。
/// </remarks>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private ManagementApiClient _apiClient;
    private readonly DesktopSettingsStore? _settingsStore;
    private bool _isSyncingServerHistorySelection;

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
        string initialUrl = history.Count > 0 ? history[0] : DesktopSettingsStore.DefaultServerUrl;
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
    [NotifyPropertyChangedFor(nameof(CanRunTempGc))]
    [NotifyPropertyChangedFor(nameof(CanExecutePendingDnsVerify))]
    [NotifyPropertyChangedFor(nameof(CanClearAcmeProgress))]
    [NotifyPropertyChangedFor(nameof(ShowAcmeProgressClearButton))]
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
    [NotifyPropertyChangedFor(nameof(IsScr050))]
    private string _activeScreenId = "SCR-001";

    [ObservableProperty]
    private string _activeScreenTitle = "SCR-001 接続先サーバー選択";

    [ObservableProperty]
    private string _operationFeedback = string.Empty;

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

    // SCR-002 Bootstrap
    [ObservableProperty]
    private string _bootstrapTokenInput = string.Empty;

    [ObservableProperty]
    private string _bootstrapUsername = "superadmin";

    [ObservableProperty]
    private string _bootstrapPassword = string.Empty;

    [ObservableProperty]
    private string _bootstrapTotpSecret = string.Empty;

    [ObservableProperty]
    private string _bootstrapOtpauthUri = string.Empty;

    [ObservableProperty]
    private string _bootstrapRecoveryCodesText = string.Empty;

    [ObservableProperty]
    private Bitmap? _bootstrapQrCodeBitmap;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBootstrapStep1))]
    [NotifyPropertyChangedFor(nameof(IsStep1TotpPending))]
    private bool _isBootstrapCompleted;

    [ObservableProperty]
    private string _bootstrapVerifyTotpCode = string.Empty;

    public bool IsBootstrapStep1 => !IsBootstrapCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetupStep1))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep2))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep3))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep4))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep5))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep6))]
    [NotifyPropertyChangedFor(nameof(SetupStepIndicatorText))]
    private int _setupStep = 1;

    public bool IsSetupStep1 => SetupStep == 1;
    public bool IsSetupStep2 => SetupStep == 2;
    public bool IsSetupStep3 => SetupStep == 3;
    public bool IsSetupStep4 => SetupStep == 4;
    public bool IsSetupStep5 => SetupStep == 5;
    public bool IsSetupStep6 => SetupStep == 6;
    public string SetupStepIndicatorText => $"Step {SetupStep}/6";

    [ObservableProperty] private string _setupAdminGroupName = "ftp-admins";
    [ObservableProperty] private string _setupUserGroupName = "ftp-users";

    [ObservableProperty] private string _setupFtpUsername = "ftpadmin";
    [ObservableProperty] private string _setupFtpPassword = string.Empty;
    [ObservableProperty] private string _setupFtpLevel = "Root";
    [ObservableProperty] private DesktopFtpGroup? _setupFtpSelectedGroup;

    [ObservableProperty] private string _setupMountVirtualPath = "/";
    [ObservableProperty] private string _setupMountPhysicalPaths = @"D:\ftproot";
    [ObservableProperty] private bool _setupAutoCreateDir = true;
    [ObservableProperty] private DesktopFtpUser? _setupOwnerUser;
    [ObservableProperty] private DesktopFtpGroup? _setupOwnerGroup;
    [ObservableProperty] private bool _setupOwnerRead = true;
    [ObservableProperty] private bool _setupOwnerWrite = true;
    [ObservableProperty] private bool _setupOwnerDelete = true;
    [ObservableProperty] private bool _setupOwnerList = true;
    [ObservableProperty] private bool _setupGroupRead = true;
    [ObservableProperty] private bool _setupGroupWrite = true;
    [ObservableProperty] private bool _setupGroupDelete;
    [ObservableProperty] private bool _setupGroupList = true;
    [ObservableProperty] private bool _setupOtherRead = true;
    [ObservableProperty] private bool _setupOtherWrite;
    [ObservableProperty] private bool _setupOtherDelete;
    [ObservableProperty] private bool _setupOtherList = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetupAutoCert))]
    private bool _setupUseCustomCert;
    public bool IsSetupAutoCert { get => !SetupUseCustomCert; set => SetupUseCustomCert = !value; }
    [ObservableProperty] private string _setupCertName = "Custom FTPS Cert";
    [ObservableProperty] private string _setupCertPfxBase64 = string.Empty;
    [ObservableProperty] private string _setupCertPfxPassword = string.Empty;
    [ObservableProperty] private string _setupCertPem = string.Empty;
    [ObservableProperty] private string _setupCertKeyPem = string.Empty;

    [ObservableProperty] private int _setupFtpPort = 21;
    [ObservableProperty] private int _setupPasvMin = 50000;
    [ObservableProperty] private int _setupPasvMax = 50100;
    [ObservableProperty] private string _setupPasvExternalIp = string.Empty;
    [ObservableProperty] private int _setupMaxConnections = 100;
    [ObservableProperty] private int _setupIdleTimeoutSeconds = 300;
    [ObservableProperty] private string _setupSummaryBanner = string.Empty;

    private Guid _setupAdminGroupId;
    private Guid _setupFtpUserId;
    private Guid _setupMountId;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep1TotpPending))]
    private bool _isStep1Authenticated;

    [ObservableProperty]
    private string _bootstrapPasskeyDeviceName = string.Empty;

    [ObservableProperty]
    private string _bootstrapPasskeyStatus = string.Empty;

    [ObservableProperty]
    private string _bootstrapPasskeyNotice = string.Empty;

    [ObservableProperty]
    private bool _canRegisterBootstrapPasskey;

    /// <summary>Step 1 において TOTP 検証が未完了であるかどうかを返します。</summary>
    public bool IsStep1TotpPending => IsBootstrapCompleted && !IsStep1Authenticated;

    /// <summary>Step 1 完了後に Step 2 へ進むボタンの表示ラベルを返します。</summary>
    public string SetupStep1NextButtonText => BootstrapRegisteredPasskeys.Count > 0
        ? "次へ(Step 2: FTP 初期グループ作成) >"
        : "スキップして次へ(Step 2: FTP 初期グループ作成) >";

    // SCR-003 Login / MFA
    [ObservableProperty]
    private string _loginUsername = string.Empty;

    [ObservableProperty]
    private string _loginPassword = string.Empty;

    [ObservableProperty]
    private string _loginTotpCode = string.Empty;

    [ObservableProperty]
    private string? _pendingMfaToken;

    [ObservableProperty]
    private bool _isMfaRequired;

    [ObservableProperty]
    private bool _hasPasskeys;

    [ObservableProperty]
    private bool _canUseDesktopPasskey;

    [ObservableProperty]
    private string _passkeyNoticeMessage = string.Empty;

    [ObservableProperty]
    private string _loginNoticeMessage = string.Empty;

    // SCR-042 Passkeys
    [ObservableProperty]
    private string _newPasskeyDeviceName = string.Empty;

    [ObservableProperty]
    private string _passkeyManagementStatus = string.Empty;

    [ObservableProperty]
    private bool _canManageDesktopPasskey;

    // SCR-010 3-Pane Dashboard
    /// <summary>
    /// [DashboardIntervalOption] ダッシュボード自動更新間隔の選択肢を表します。
    /// </summary>
    /// <param name="Seconds">更新間隔（秒）。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardIntervalOption(int Seconds, string Label);
    /// <summary>
    /// [DashboardLogLevelOption] ダッシュボードログのフィルタレベル選択肢を表します。
    /// </summary>
    /// <param name="Level">ログレベル文字列。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardLogLevelOption(string Level, string Label);
    /// <summary>
    /// [DashboardLogDisplayItem] ダッシュボードのログ一覧に表示する1件分の項目を表します。
    /// </summary>
    /// <param name="Id">ログエントリID。</param>
    /// <param name="TimestampText">ローカル時刻文字列。</param>
    /// <param name="LevelText">整形済みログレベル文字列。</param>
    /// <param name="LevelBrush">レベルに応じた表示ブラシ。</param>
    /// <param name="CategoryText">カテゴリ表示文字列。</param>
    /// <param name="Message">ログメッセージ本文。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardLogDisplayItem(
        long Id,
        string TimestampText,
        string LevelText,
        Avalonia.Media.IBrush LevelBrush,
        string CategoryText,
        string Message);
    /// <summary>
    /// [DashboardTreeNodeItem] ダッシュボードの接続ツリーノードを表します。
    /// </summary>
    /// <param name="NodeType">ノード種別（server、summary、client）。</param>
    /// <param name="DisplayText">ノード表示テキスト。</param>
    /// <param name="SessionToken">クライアントノードの場合のセッショントークン（それ以外は null）。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardTreeNodeItem(string NodeType, string DisplayText, string? SessionToken);
    /// <summary>
    /// [DashboardPropertyRow] ダッシュボードインスペクタに表示するプロパティ行を表します。
    /// </summary>
    /// <param name="SettingKey">項目名。</param>
    /// <param name="SettingValue">項目値。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardPropertyRow(string SettingKey, string SettingValue);

    /// <summary>
    /// [TrafficRangeOption] トラフィックグラフの表示レンジ選択肢を表します。
    /// </summary>
    /// <param name="Seconds">表示秒数（60 / 300 / 600）。</param>
    /// <param name="Label">表示ラベル。</param>
    public sealed record TrafficRangeOption(int Seconds, string Label);

    private static readonly Avalonia.Media.IBrush BrushInfo = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x38, 0xBD, 0xF8));
    private static readonly Avalonia.Media.IBrush BrushNotice = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x22, 0xC5, 0x5E));
    private static readonly Avalonia.Media.IBrush BrushWarn = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xF5, 0x9E, 0x0B));
    private static readonly Avalonia.Media.IBrush BrushError = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xEF, 0x44, 0x44));

    public IReadOnlyList<DashboardIntervalOption> DashboardIntervalOptions { get; } =
    [
        new(2, "2秒"),
        new(5, "5秒"),
        new(10, "10秒"),
    ];
    public IReadOnlyList<DashboardIntervalOption> TrafficIntervalOptions { get; } =
    [
        new(1, "1秒"),
        new(2, "2秒"),
        new(5, "5秒"),
        new(10, "10秒"),
    ];
    public IReadOnlyList<TrafficRangeOption> TrafficRangeOptions { get; } =
    [
        new(60, "1分"),
        new(300, "5分"),
        new(600, "10分"),
    ];
    public IReadOnlyList<DashboardLogLevelOption> DashboardLogLevelOptions { get; } =
    [
        new("INFO", "INFO (操作・ログイン・警告・エラー)"),
        new("NOTICE", "NOTICE (ログイン・警告・エラー)"),
        new("WARN", "WARN (異常・エラーのみ)"),
        new("ERROR", "ERROR (エラーのみ)"),
    ];
    public ObservableCollection<DashboardLogDisplayItem> DashboardLogDisplayItems { get; } = [];
    public ObservableCollection<DashboardTreeNodeItem> DashboardTreeNodes { get; } = [];
    public ObservableCollection<DashboardPropertyRow> DashboardInspectorRows { get; } = [];

    [ObservableProperty] private string _dashboardSummary = "未取得";
    [ObservableProperty] private bool _dashboardAutoRefresh = true;
    [ObservableProperty] private DashboardIntervalOption? _selectedDashboardInterval;
    [ObservableProperty] private DashboardLogLevelOption? _selectedDashboardLogLevel;
    [ObservableProperty] private bool _dashboardAutoScroll = true;
    [ObservableProperty] private string _dashboardLogsText = string.Empty;
    [ObservableProperty] private DashboardLogDisplayItem? _selectedDashboardLogItem;
    [ObservableProperty] private DashboardTreeNodeItem? _selectedDashboardTreeNode;
    [ObservableProperty] private string _dashboardInspectorTitle = "サーバー詳細ステータス";
    [ObservableProperty] private bool _hasSelectedClientNode;
    [ObservableProperty] private string _disconnectSessionId = string.Empty;
    [ObservableProperty] private string _cancelTransferId = string.Empty;

    [ObservableProperty] private bool _trafficAutoRefresh = true;
    [ObservableProperty] private DashboardIntervalOption? _selectedTrafficInterval;
    [ObservableProperty] private TrafficRangeOption? _selectedTrafficRange;
    [ObservableProperty] private string _trafficOutRateText = "0.00 KB/s";
    [ObservableProperty] private string _trafficInRateText = "0.00 KB/s";
    [ObservableProperty] private string _trafficTotalOutText = "0.00 KB";
    [ObservableProperty] private string _trafficTotalInText = "0.00 KB";
    [ObservableProperty] private Avalonia.Points _outLinePoints = new();
    [ObservableProperty] private Avalonia.Points _outAreaPoints = new();
    [ObservableProperty] private Avalonia.Points _inLinePoints = new();
    [ObservableProperty] private Avalonia.Points _inAreaPoints = new();
    [ObservableProperty] private string _trafficYTick4 = "10.0 KB/s";
    [ObservableProperty] private string _trafficYTick3 = "7.50 KB/s";
    [ObservableProperty] private string _trafficYTick2 = "5.00 KB/s";
    [ObservableProperty] private string _trafficYTick1 = "2.50 KB/s";
    [ObservableProperty] private string _trafficYTick0 = "0 KB/s";
    [ObservableProperty] private string _trafficXTick0 = "--:--:--";
    [ObservableProperty] private string _trafficXTick1 = "--:--:--";
    [ObservableProperty] private string _trafficXTick2 = "--:--:--";
    [ObservableProperty] private string _trafficXTick3 = "--:--:--";
    [ObservableProperty] private string _trafficXTick4 = "--:--:--";

    private readonly List<DesktopDashboardLogEntry> _dashboardLogEntries = [];
    private long _dashboardLastLogId;
    private string? _selectedClientToken;
    private DesktopDashboardSnapshot? _lastDashboardSnapshot;
    private DesktopTrafficHistory? _lastTrafficHistory;
    private CancellationTokenSource? _dashboardPollingCts;
    private CancellationTokenSource? _trafficPollingCts;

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
    private string _wizardUsername = string.Empty;

    [ObservableProperty]
    private string _wizardPassword = string.Empty;

    [ObservableProperty]
    private DesktopFtpGroup? _wizardSelectedGroup;

    [ObservableProperty]
    private string _wizardNewGroupName = string.Empty;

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
    private DesktopFtpUser? _detailSelectedUser;

    [ObservableProperty]
    private string _detailLastLogonText = "-";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadUsers), nameof(UsersReloadButtonText))]
    private bool _isUsersLoading;

    /// <summary>SCR-020 の「再読込」ボタン押下可否を取得します。</summary>
    public bool CanReloadUsers => !IsUsersLoading;

    /// <summary>SCR-020 の「再読込」ボタン表示文言を取得します。</summary>
    public string UsersReloadButtonText => IsUsersLoading ? "読込中..." : "再読込";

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

    // SCR-030..032 Mounts / ACL / Quota
    [ObservableProperty]
    private string _newMountVirtualPath = "/Public";

    [ObservableProperty]
    private string _newMountRootPath = string.Empty;

    [ObservableProperty]
    private bool _newMountReadOnly;

    [ObservableProperty]
    private DesktopMount? _selectedMount;

    [ObservableProperty]
    private string _vfsPhysicalPathsText = string.Empty;

    [ObservableProperty]
    private string _vfsAppendPhysicalPath = string.Empty;

    [ObservableProperty]
    private string _vfsVirtualPath = "/";

    [ObservableProperty]
    private bool _vfsIsReadOnly;

    [ObservableProperty]
    private bool _vfsIsEnabled = true;

    [ObservableProperty]
    private DesktopFtpUser? _vfsOwnerUser;

    [ObservableProperty]
    private DesktopFtpGroup? _vfsOwnerGroup;

    [ObservableProperty] private bool _permOwnerRead = true;
    [ObservableProperty] private bool _permOwnerWrite = true;
    [ObservableProperty] private bool _permOwnerDelete = true;
    [ObservableProperty] private bool _permOwnerList = true;

    [ObservableProperty] private bool _permGroupRead = true;
    [ObservableProperty] private bool _permGroupWrite;
    [ObservableProperty] private bool _permGroupDelete;
    [ObservableProperty] private bool _permGroupList = true;

    [ObservableProperty] private bool _permOtherRead;
    [ObservableProperty] private bool _permOtherWrite;
    [ObservableProperty] private bool _permOtherDelete;
    [ObservableProperty] private bool _permOtherList;

    [ObservableProperty] private long _vfsQuotaKb;
    [ObservableProperty] private int _vfsDownloadKbps;
    [ObservableProperty] private int _vfsUploadKbps;
    [ObservableProperty] private bool _vfsEnforceReadOnCwdAndList;

    [ObservableProperty]
    private bool _isMountWizardOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMountWizardStep1))]
    [NotifyPropertyChangedFor(nameof(IsMountWizardStep2))]
    private int _mountWizardStep = 1;

    public bool IsMountWizardStep1 => MountWizardStep == 1;
    public bool IsMountWizardStep2 => MountWizardStep == 2;

    [ObservableProperty] private string _mountWizardPhysicalPaths = string.Empty;
    [ObservableProperty] private string _mountWizardVirtualPath = "/document";
    [ObservableProperty] private DesktopFtpUser? _mountWizardOwnerUser;
    [ObservableProperty] private DesktopFtpGroup? _mountWizardOwnerGroup;

    [ObservableProperty] private bool _mwizOwnerRead = true;
    [ObservableProperty] private bool _mwizOwnerWrite = true;
    [ObservableProperty] private bool _mwizOwnerDelete = true;
    [ObservableProperty] private bool _mwizOwnerList = true;
    [ObservableProperty] private bool _mwizGroupRead = true;
    [ObservableProperty] private bool _mwizGroupWrite;
    [ObservableProperty] private bool _mwizGroupDelete;
    [ObservableProperty] private bool _mwizGroupList = true;
    [ObservableProperty] private bool _mwizOtherRead;
    [ObservableProperty] private bool _mwizOtherWrite;
    [ObservableProperty] private bool _mwizOtherDelete;
    [ObservableProperty] private bool _mwizOtherList;

    /// <summary>
    /// [FolderBrowserEntryItem] サーバー側フォルダ参照モーダルの 1 行（ドライブまたはディレクトリ）を表すレコードです。
    /// </summary>
    /// <param name="Name">エントリ名。</param>
    /// <param name="FullPath">サーバー側フルパス。</param>
    /// <param name="Kind">種別（"Drive" または "Directory"）。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <param name="IconText">表示アイコン文字列。</param>
    /// <param name="SecondaryPathText">補助パス表示文字列。</param>
    public sealed record FolderBrowserEntryItem(
        string Name,
        string FullPath,
        string Kind,
        string Label,
        string IconText,
        string SecondaryPathText);

    /// <summary>
    /// [FolderBreadcrumbItem] サーバー側フォルダ参照モーダルのパンくず階層項目を表すレコードです。
    /// </summary>
    /// <param name="DisplayName">パンくず表示名。</param>
    /// <param name="TargetPath">クリック時に遷移する対象フルパス（ルート一覧は null）。</param>
    public sealed record FolderBreadcrumbItem(string DisplayName, string? TargetPath);

    [ObservableProperty]
    private bool _isFolderBrowserOpen;

    [ObservableProperty]
    private string _folderBrowserTargetKey = "VfsEditor";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderBrowserCurrentPathDisplay))]
    [NotifyPropertyChangedFor(nameof(CanNavigateFolderBrowserUp))]
    [NotifyPropertyChangedFor(nameof(FolderBrowserEmptyHint))]
    private string? _folderBrowserCurrentPath;

    [ObservableProperty]
    private string? _folderBrowserParentPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderBrowserSelectedPathDisplay))]
    [NotifyPropertyChangedFor(nameof(CanConfirmFolderBrowser))]
    private string? _folderBrowserSelectedPath;

    [ObservableProperty]
    private FolderBrowserEntryItem? _folderBrowserSelectedEntry;

    [ObservableProperty]
    private bool _folderBrowserIsLoading;

    [ObservableProperty]
    private bool _isFolderBrowserEmpty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolderBrowserError))]
    private string? _folderBrowserErrorMessage;

    /// <summary>現在表示中のサーバー側フォルダパス表示文字列を取得します。</summary>
    public string FolderBrowserCurrentPathDisplay =>
        string.IsNullOrWhiteSpace(FolderBrowserCurrentPath) ? "サーバーのドライブ一覧" : FolderBrowserCurrentPath;

    /// <summary>親フォルダ（またはドライブ一覧）へ戻れるかどうかを取得します。</summary>
    public bool CanNavigateFolderBrowserUp => !string.IsNullOrWhiteSpace(FolderBrowserCurrentPath);

    /// <summary>下部バーへ表示する選択中パス文字列を取得します。</summary>
    public string FolderBrowserSelectedPathDisplay =>
        string.IsNullOrWhiteSpace(FolderBrowserSelectedPath) ? "(未選択)" : FolderBrowserSelectedPath;

    /// <summary>「追加」ボタンを押下可能かどうかを取得します。</summary>
    public bool CanConfirmFolderBrowser => !string.IsNullOrWhiteSpace(FolderBrowserSelectedPath);

    /// <summary>モーダル内のエラーメッセージが存在するかどうかを取得します。</summary>
    public bool HasFolderBrowserError => !string.IsNullOrWhiteSpace(FolderBrowserErrorMessage);

    /// <summary>一覧が 0 件のときに表示する案内メッセージを取得します。</summary>
    public string FolderBrowserEmptyHint => string.IsNullOrWhiteSpace(FolderBrowserCurrentPath)
        ? "利用可能なドライブが見つかりませんでした。"
        : "サブフォルダがありません(現在のフォルダを追加する場合は「追加」を押してください)";

    /// <summary>フォルダ参照モーダルに表示するドライブ・サブディレクトリ一覧です。</summary>
    public ObservableCollection<FolderBrowserEntryItem> FolderBrowserEntries { get; } = [];

    /// <summary>フォルダ参照モーダルに表示するパンくず階層一覧です。</summary>
    public ObservableCollection<FolderBreadcrumbItem> FolderBrowserBreadcrumbs { get; } = [];

    [ObservableProperty]
    private string _aclPrincipalType = "User";

    [ObservableProperty]
    private string _aclPrincipalIdText = string.Empty;

    [ObservableProperty]
    private AclPrincipalOption? _selectedAclPrincipal;

    [ObservableProperty]
    private string? _selectedMountPath;

    [ObservableProperty]
    private string _aclEffect = "Allow";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVfsDetailError))]
    private string _vfsDetailErrorMessage = string.Empty;

    /// <summary>SCR-030「選択中の仮想パス詳細設定」カード上部の赤枠エラー表示有無を取得します。</summary>
    public bool HasVfsDetailError => !string.IsNullOrWhiteSpace(VfsDetailErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVfsDetailFeedback))]
    private string _vfsDetailFeedbackMessage = string.Empty;

    /// <summary>SCR-030「選択中の仮想パス詳細設定」カード上部の緑枠通知表示有無を取得します。</summary>
    public bool HasVfsDetailFeedback => !string.IsNullOrWhiteSpace(VfsDetailFeedbackMessage);

    private bool _suppressVfsDetailMessageClear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingAcl), nameof(AclFormTitle), nameof(AclSubmitButtonText))]
    private Guid? _editingAclId;

    /// <summary>ACL フォームが既存ルールの編集モードであるかどうかを取得します。</summary>
    public bool IsEditingAcl => EditingAclId.HasValue;

    /// <summary>ACL フォーム見出し文字列（ACL 追加 / ACL 編集）を取得します。</summary>
    public string AclFormTitle => IsEditingAcl ? "ACL 編集" : "ACL 追加";

    /// <summary>ACL フォーム送信ボタン文字列（ACL 追加 / ACL 更新）を取得します。</summary>
    public string AclSubmitButtonText => IsEditingAcl ? "ACL 更新" : "ACL 追加";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAclError))]
    private string _aclErrorMessage = string.Empty;

    /// <summary>SCR-030 ACL フォームの赤枠エラー表示有無を取得します。</summary>
    public bool HasAclError => !string.IsNullOrWhiteSpace(AclErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAclFeedback))]
    private string _aclFeedbackMessage = string.Empty;

    /// <summary>SCR-030 ACL フォームの成功通知表示有無を取得します。</summary>
    public bool HasAclFeedback => !string.IsNullOrWhiteSpace(AclFeedbackMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingDeleteAcl), nameof(PendingDeleteAclPrompt))]
    private AclDisplayEntry? _pendingDeleteAcl;

    /// <summary>ACL 削除確認パネルを表示するかどうかを取得します。</summary>
    public bool HasPendingDeleteAcl => PendingDeleteAcl is not null;

    /// <summary>ACL 削除確認パネルへ表示する確認文言を取得します。</summary>
    public string PendingDeleteAclPrompt => PendingDeleteAcl is null
        ? string.Empty
        : $"仮想パス '{PendingDeleteAcl.VirtualPathPrefix}' の対象 '{PendingDeleteAcl.PrincipalLabel}' の ACL を削除しますか？";

    [ObservableProperty]
    private string _quotaPrincipalIdText = string.Empty;

    [ObservableProperty]
    private long _quotaMaxBytes = 1_073_741_824;

    /// <summary>
    /// [DesktopQuotaPrincipalOption] SCR-032 の Quota 対象選択ドロップダウン項目を表します。
    /// </summary>
    /// <param name="Id">プリンシパル GUID。</param>
    /// <param name="DisplayName">ユーザー名またはグループ名。</param>
    public sealed record DesktopQuotaPrincipalOption(Guid Id, string DisplayName);

    /// <summary>
    /// [DesktopQuotaRow] SCR-032 登録済み Quota 一覧テーブル用の整形済み行レコードです。
    /// </summary>
    public sealed record DesktopQuotaRow(
        Guid Id,
        string PrincipalType,
        string PrincipalBadgeBackground,
        string PrincipalBadgeForeground,
        Guid PrincipalId,
        string PrincipalDisplayName,
        long MaxBytes,
        string MaxBytesDisplay,
        long UsedBytesCached,
        string UsageDisplay,
        double UsagePercent,
        bool ShowUsageBar,
        string UsageBarForeground,
        string UpdatedAtDisplay,
        DesktopQuota Raw);

    public IReadOnlyList<string> QuotaPrincipalTypeOptions { get; } = ["User", "Group"];
    public IReadOnlyList<string> QuotaUnitOptions => StorageSizeHelper.CapacityUnits;

    [ObservableProperty]
    private string _selectedQuotaPrincipalType = "User";

    public ObservableCollection<DesktopQuotaPrincipalOption> QuotaPrincipalOptions { get; } = [];

    [ObservableProperty]
    private DesktopQuotaPrincipalOption? _selectedQuotaPrincipal;

    [ObservableProperty]
    private decimal? _quotaLimitValue = 1m;

    [ObservableProperty]
    private string _selectedQuotaUnit = "GB";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQuotaLimitInputEnabled))]
    private bool _isQuotaUnlimited;

    /// <summary>無制限チェックが OFF の場合のみ容量数値・単位入力を有効化します。</summary>
    public bool IsQuotaLimitInputEnabled => !IsQuotaUnlimited;

    [ObservableProperty]
    private string _quotaFeedbackMessage = string.Empty;

    [ObservableProperty]
    private string _quotaFeedbackBackground = "#062E24";

    [ObservableProperty]
    private string _quotaFeedbackBorderBrush = "#22C55E";

    [ObservableProperty]
    private string _quotaFeedbackForeground = "#86EFAC";

    [ObservableProperty]
    private bool _isQuotasEmpty = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingDeleteQuota))]
    private DesktopQuotaRow? _pendingDeleteQuotaRow;

    /// <summary>Quota 削除確認バナーの表示可否を返します。</summary>
    public bool HasPendingDeleteQuota => PendingDeleteQuotaRow is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunTempGc))]
    [NotifyPropertyChangedFor(nameof(TempGcButtonText))]
    private bool _isTempGcRunning;

    /// <summary>操作権限があり、かつ GC 実行中でない場合のみ手動 GC ボタンを有効にします。</summary>
    public bool CanRunTempGc => CanOperate && !IsTempGcRunning;

    /// <summary>手動 GC ボタンの表示ラベルを返します。</summary>
    public string TempGcButtonText => IsTempGcRunning ? "手動 GC を実行中..." : "手動 GC を実行";

    [ObservableProperty]
    private bool _hasTempGcResult;

    [ObservableProperty]
    private string _tempGcStatusBadgeText = string.Empty;

    [ObservableProperty]
    private string _tempGcStatusBadgeBackground = "#064E3B";

    [ObservableProperty]
    private string _tempGcStatusBadgeForeground = "#A7F3D0";

    [ObservableProperty]
    private string _tempGcCardBackground = "#062E24";

    [ObservableProperty]
    private string _tempGcCardBorderBrush = "#22C55E";

    [ObservableProperty]
    private string _tempGcExecutedAtDisplay = "-";

    [ObservableProperty]
    private string _tempGcDeletedFilesDisplay = "0 件";

    [ObservableProperty]
    private string _tempGcFreedSpaceDisplay = "0 B";

    [ObservableProperty]
    private string _tempGcErrorMessage = string.Empty;

    [ObservableProperty]
    private string _tempGcRawJson = string.Empty;

    [ObservableProperty]
    private bool _isTempGcRawJsonExpanded;

    private DesktopTempGcResult? _lastTempGcResult;

    partial void OnSelectedQuotaPrincipalTypeChanged(string value)
    {
        RebuildQuotaPrincipalOptions();
    }

    // SCR-040..043 Settings / Certs / Admins / Audit
    /// <summary>
    /// [TlsPolicyOption] TLSバージョンポリシーの選択肢を表します。
    /// </summary>
    /// <param name="Value">API送信用ポリシー値。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record TlsPolicyOption(string Value, string Label);
    public IReadOnlyList<TlsPolicyOption> TlsPolicyOptions { get; } =
    [
        new("Tls12And13", "TLS 1.2 / 1.3 (推奨)"),
        new("Tls13Only", "TLS 1.3 のみ"),
    ];
    public ObservableCollection<string> BindAddressPresets { get; } = ["0.0.0.0", "127.0.0.1", "::"];
    public ObservableCollection<string> LocalIpv4Addresses { get; } = [];
    public ObservableCollection<string> LocalIpv6Addresses { get; } = [];
    public ObservableCollection<string> AdditionalServerIps { get; } = [];
    public ObservableCollection<string> ExcludedIps { get; } = [];

    [ObservableProperty] private string _settingBindAddress = "0.0.0.0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBindFamilyBoth))]
    [NotifyPropertyChangedFor(nameof(IsBindFamilyIpv4))]
    [NotifyPropertyChangedFor(nameof(IsBindFamilyIpv6))]
    [NotifyPropertyChangedFor(nameof(ShowIpv4BindSection))]
    [NotifyPropertyChangedFor(nameof(ShowIpv6BindSection))]
    private string _settingBindIpFamily = "Both";

    public bool IsBindFamilyBoth { get => SettingBindIpFamily == "Both"; set { if (value) SettingBindIpFamily = "Both"; } }
    public bool IsBindFamilyIpv4 { get => SettingBindIpFamily == "IPv4"; set { if (value) SettingBindIpFamily = "IPv4"; } }
    public bool IsBindFamilyIpv6 { get => SettingBindIpFamily == "IPv6"; set { if (value) SettingBindIpFamily = "IPv6"; } }
    public bool ShowIpv4BindSection => SettingBindIpFamily is "Both" or "IPv4";
    public bool ShowIpv6BindSection => SettingBindIpFamily is "Both" or "IPv6";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIpv4ModeAll))]
    [NotifyPropertyChangedFor(nameof(IsIpv4ModeLoopback))]
    [NotifyPropertyChangedFor(nameof(IsIpv4ModeCustom))]
    private string _settingIpv4BindMode = "All";

    public bool IsIpv4ModeAll { get => SettingIpv4BindMode == "All"; set { if (value) SettingIpv4BindMode = "All"; } }
    public bool IsIpv4ModeLoopback { get => SettingIpv4BindMode == "Loopback"; set { if (value) SettingIpv4BindMode = "Loopback"; } }
    public bool IsIpv4ModeCustom { get => SettingIpv4BindMode == "Custom"; set { if (value) SettingIpv4BindMode = "Custom"; } }

    [ObservableProperty] private string _settingIpv4CustomAddress = string.Empty;
    [ObservableProperty] private string? _selectedLocalIpv4Candidate;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSettingIpv4BindError))]
    private string _settingIpv4BindError = string.Empty;
    public bool HasSettingIpv4BindError => !string.IsNullOrWhiteSpace(SettingIpv4BindError);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIpv6ModeAll))]
    [NotifyPropertyChangedFor(nameof(IsIpv6ModeLoopback))]
    [NotifyPropertyChangedFor(nameof(IsIpv6ModeCustom))]
    private string _settingIpv6BindMode = "All";

    public bool IsIpv6ModeAll { get => SettingIpv6BindMode == "All"; set { if (value) SettingIpv6BindMode = "All"; } }
    public bool IsIpv6ModeLoopback { get => SettingIpv6BindMode == "Loopback"; set { if (value) SettingIpv6BindMode = "Loopback"; } }
    public bool IsIpv6ModeCustom { get => SettingIpv6BindMode == "Custom"; set { if (value) SettingIpv6BindMode = "Custom"; } }

    [ObservableProperty] private string _settingIpv6CustomAddress = string.Empty;
    [ObservableProperty] private string? _selectedLocalIpv6Candidate;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSettingIpv6BindError))]
    private string _settingIpv6BindError = string.Empty;
    public bool HasSettingIpv6BindError => !string.IsNullOrWhiteSpace(SettingIpv6BindError);

    partial void OnSelectedLocalIpv4CandidateChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            SettingIpv4CustomAddress = value;
            SettingIpv4BindError = string.Empty;
        }
    }

    partial void OnSelectedLocalIpv6CandidateChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            SettingIpv6CustomAddress = value;
            SettingIpv6BindError = string.Empty;
        }
    }

    partial void OnSettingIpv4CustomAddressChanged(string value) => SettingIpv4BindError = string.Empty;
    partial void OnSettingIpv6CustomAddressChanged(string value) => SettingIpv6BindError = string.Empty;
    [ObservableProperty] private string _settingServerName = "JinraiFTPD";
    [ObservableProperty] private string _settingTlsVersionPolicy = "Tls12And13";
    [ObservableProperty] private TlsPolicyOption? _selectedTlsPolicyOption;

    [ObservableProperty] private bool _settingExplicitFtpsEnabled = true;
    [ObservableProperty] private int _settingFtpPort = 21;
    [ObservableProperty] private bool _settingImplicitFtpsEnabled;
    [ObservableProperty] private int _settingImplicitFtpsPort = 990;
    [ObservableProperty] private bool _allowPlaintextFtpWarning;
    [ObservableProperty] private int _settingPlainFtpPort = 2121;
    [ObservableProperty] private int _settingHttpsPort = 8443;
    [ObservableProperty] private bool _settingRequireProtP = true;

    [ObservableProperty] private string _settingPasvExternalIp = string.Empty;
    [ObservableProperty] private bool _settingAutoDetectExternalIp;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIpCheckStrict))]
    [NotifyPropertyChangedFor(nameof(IsIpCheckAfterLogin))]
    [NotifyPropertyChangedFor(nameof(IsIpCheckNone))]
    private string _settingIpCheckMode = "Strict";
    public bool IsIpCheckStrict { get => SettingIpCheckMode == "Strict"; set { if (value) SettingIpCheckMode = "Strict"; } }
    public bool IsIpCheckAfterLogin { get => SettingIpCheckMode == "AfterLogin"; set { if (value) SettingIpCheckMode = "AfterLogin"; } }
    public bool IsIpCheckNone { get => SettingIpCheckMode == "None"; set { if (value) SettingIpCheckMode = "None"; } }

    [ObservableProperty] private int _settingMaxNormalUsers = 100;
    [ObservableProperty] private int _settingMaxConnectionsPerIp = 10;
    [ObservableProperty] private int _settingPasvMin = 50000;
    [ObservableProperty] private int _settingPasvMax = 50100;
    [ObservableProperty] private int _settingIdleTimeoutSeconds = 300;
    [ObservableProperty] private int _settingGlobalDownloadSpeedLimitKbps;
    [ObservableProperty] private int _settingGlobalUploadSpeedLimitKbps;

    [ObservableProperty] private bool _settingShowHiddenFiles;
    [ObservableProperty] private bool _settingCheckDataConnectionIp = true;
    [ObservableProperty] private bool _settingEnableReverseDnsLookup;
    [ObservableProperty] private bool _settingDisableNoopCommand;
    [ObservableProperty] private bool _settingEnableUploadCrc32Check;
    [ObservableProperty] private bool _settingShowUnauthorizedFiles;

    [ObservableProperty] private bool _settingInputPacketQuotaEnabled;
    [ObservableProperty] private long _settingInputPacketQuotaMb = 1024;
    [ObservableProperty] private int _settingInputPacketWindowMinutes = 60;
    [ObservableProperty] private bool _settingOutputPacketQuotaEnabled;
    [ObservableProperty] private long _settingOutputPacketQuotaMb = 1024;
    [ObservableProperty] private int _settingOutputPacketWindowMinutes = 60;

    [ObservableProperty] private bool _settingAutoMultiIpDataConnection;
    [ObservableProperty] private string _newAdditionalIpInput = string.Empty;
    [ObservableProperty] private string? _selectedAdditionalIp;
    [ObservableProperty] private string _newExcludedIpInput = string.Empty;
    [ObservableProperty] private string? _selectedExcludedIp;
    [ObservableProperty] private string _settingGenerationText = "ConfigGeneration: -";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMgmtBindLocalhost))]
    [NotifyPropertyChangedFor(nameof(IsMgmtBindAll))]
    [NotifyPropertyChangedFor(nameof(IsMgmtBindCustom))]
    private string _settingManagementBindMode = "localhost";

    /// <summary>管理画面待受が「ローカルホストのみ（127.0.0.1, ::1）」モードかどうかを取得・設定します。</summary>
    public bool IsMgmtBindLocalhost { get => SettingManagementBindMode == "localhost"; set { if (value) SettingManagementBindMode = "localhost"; } }
    /// <summary>管理画面待受が「すべてのアドレス（0.0.0.0）」モードかどうかを取得・設定します。</summary>
    public bool IsMgmtBindAll { get => SettingManagementBindMode == "all"; set { if (value) SettingManagementBindMode = "all"; } }
    /// <summary>管理画面待受が「カスタム指定」モードかどうかを取得・設定します。</summary>
    public bool IsMgmtBindCustom { get => SettingManagementBindMode == "custom"; set { if (value) SettingManagementBindMode = "custom"; } }

    [ObservableProperty] private string _settingManagementBindCustomText = string.Empty;
    [ObservableProperty] private string _settingRestartNoticeMessage = string.Empty;
    [ObservableProperty] private string _settingCurrentClientIp = "-";
    [ObservableProperty] private bool _settingManagementAlwaysAllowLocalhost = true;
    [ObservableProperty] private bool _settingAdminLockoutEnabled = true;
    [ObservableProperty] private int _settingAdminMaxFailedAttempts = 5;
    [ObservableProperty] private int _settingAdminLockoutDurationHours;
    [ObservableProperty] private bool _settingFtpLockoutEnabled = true;
    [ObservableProperty] private int _settingFtpMaxFailedAttempts = 5;
    [ObservableProperty] private int _settingFtpLockoutDurationHours;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWildcardManagementAcl))]
    private string _settingManagementAllowedClientsText = "127.0.0.1" + Environment.NewLine + "::1";

    /// <summary>許可リストに 0.0.0.0/0 または ::/0 が含まれているかを返します。</summary>
    public bool HasWildcardManagementAcl => ReadManagementAllowedClientsFromUi()
        .Any(e => string.Equals(e, "0.0.0.0/0", StringComparison.OrdinalIgnoreCase)
            || string.Equals(e, "::/0", StringComparison.OrdinalIgnoreCase));

    private string[] _loadedManagementBindAddresses = ["127.0.0.1", "::1"];
    private int _loadedManagementPort = 8443;

    /// <summary>
    /// [SessionTimeoutOption] 管理セッションタイムアウトの選択肢を表します。
    /// </summary>
    /// <param name="Seconds">タイムアウト秒数（任意指定時は null）。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record SessionTimeoutOption(int? Seconds, string Label);
    public IReadOnlyList<SessionTimeoutOption> SessionTimeoutOptions { get; } =
    [
        new(0, "無限 (0秒 / 規定)"),
        new(30, "30秒"),
        new(60, "1分"),
        new(300, "5分"),
        new(600, "10分"),
        new(1800, "30分"),
        new(3600, "60分"),
        new(null, "任意の分数指定"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustomSessionTimeoutSelected))]
    [NotifyPropertyChangedFor(nameof(ShowSingleFirstWinsInfiniteWarning))]
    private SessionTimeoutOption? _selectedSessionTimeoutOption;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSingleFirstWinsInfiniteWarning))]
    private int _settingCustomSessionTimeoutMinutes = 15;

    public bool IsCustomSessionTimeoutSelected => SelectedSessionTimeoutOption?.Seconds is null;

    /// <summary>
    /// [ConcurrentPolicyOption] 管理画面の多重ログイン制御モード選択肢を表します。
    /// </summary>
    /// <param name="Value">API 送信値（Allow / SingleLatestWins / SingleFirstWins）。</param>
    /// <param name="Label">UI 表示ラベル。</param>
    public sealed record ConcurrentPolicyOption(string Value, string Label);

    public IReadOnlyList<ConcurrentPolicyOption> ConcurrentPolicyOptions { get; } =
    [
        new("Allow", "許可(複数端末・Web/Desktop 同時ログイン可)【既定】"),
        new("SingleLatestWins", "単一セッション(後勝ち:新しいログイン時に古いセッションを自動切断)"),
        new("SingleFirstWins", "単一セッション(先勝ち:ログイン中は他端末からの新規ログインを拒否)"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSingleFirstWinsInfiniteWarning))]
    private ConcurrentPolicyOption? _selectedConcurrentPolicyOption;

    /// <summary>先勝ちポリシー選択中かつセッションタイムアウトが無期限（0秒）のとき注意メッセージを表示します。</summary>
    public bool ShowSingleFirstWinsInfiniteWarning
    {
        get
        {
            if (SelectedConcurrentPolicyOption?.Value != "SingleFirstWins")
            {
                return false;
            }

            int sec = SelectedSessionTimeoutOption?.Seconds is int preset
                ? preset
                : Math.Max(1, SettingCustomSessionTimeoutMinutes) * 60;
            return sec == 0;
        }
    }

    /// <summary>
    /// [DisplayTimeZoneOption] 管理 UI の表示タイムゾーン選択肢を表します。
    /// </summary>
    /// <param name="Id">設定値（auto / UTC / IANA ID）。</param>
    /// <param name="Label">画面表示ラベル。</param>
    public sealed record DisplayTimeZoneOption(string Id, string Label);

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

    /// <summary>
    /// [DesktopAuditLogRow] SCR-043 監査ログ一覧・詳細表示用の整形済み行レコードです。
    /// </summary>
    public sealed record DesktopAuditLogRow(
        Guid Id,
        string TimestampDisplay,
        string Category,
        string CategoryBadgeBackground,
        string CategoryBadgeForeground,
        string Action,
        string Result,
        bool IsFailureResult,
        string ResultBadgeBackground,
        string ResultBadgeForeground,
        string ActorDisplay,
        string SourceIp,
        string TargetResource,
        string ShortEntryHash,
        string EntryHash,
        string PrevHash,
        string DetailJsonPretty,
        DesktopAuditLog Raw);

    public ObservableCollection<DisplayTimeZoneOption> DisplayTimeZoneOptions { get; } =
        new(DisplayTimeZoneHelper.Presets.Select(p => new DisplayTimeZoneOption(p.Id, p.Label)));

    [ObservableProperty]
    private DisplayTimeZoneOption? _selectedDisplayTimeZoneOption;

    [ObservableProperty]
    private string _activeDisplayTimeZone = DisplayTimeZoneHelper.Auto;

    [ObservableProperty]
    private string _displayTimeZonePreviewText = string.Empty;

    partial void OnSelectedDisplayTimeZoneOptionChanged(DisplayTimeZoneOption? value)
    {
        UpdateDisplayTimeZonePreview();
    }

    /// <summary>
    /// [LogRetentionOption] ログ保持日数の選択肢を表します。
    /// </summary>
    /// <param name="Days">保持日数（0 は削除しない）。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record LogRetentionOption(int Days, string Label);
    public IReadOnlyList<LogRetentionOption> LogRetentionOptions { get; } =
    [
        new(0, "無効 (削除しない)"),
        new(7, "1週間 (7日)"),
        new(30, "1か月 (30日)"),
        new(365, "1年 (365日)"),
    ];
    public ObservableCollection<string> FileLogLevelOptions { get; } = ["TRACE", "DEBUG", "INFO", "NOTICE", "WARN", "ERROR", "FATAL"];
    [ObservableProperty] private bool _settingEnableFileLogging = true;
    [ObservableProperty] private string _settingLogDirectory = "logs";
    [ObservableProperty] private string _settingFileLogLevel = "INFO";
    [ObservableProperty] private int _settingMaxLogFileSizeMb = 50;
    [ObservableProperty] private LogRetentionOption? _selectedLogRetentionOption;

    /// <summary>
    /// [CertificateRowItem] SCR-041 登録済み証明書一覧テーブルの 1 行表示用レコードです。
    /// </summary>
    public sealed record CertificateRowItem(
        Guid Id,
        string Name,
        string UsageDisplay,
        string DomainsDisplay,
        string IssuerDisplay,
        string MethodDisplay,
        string ExpirationDisplay,
        string RemainingBadgeText,
        string RemainingBadgeColor,
        string RemainingBadgeBackground,
        string StatusLabel,
        string StatusBadgeColor,
        string StatusBadgeBackground,
        bool CanApply,
        bool CanCompleteDns01,
        bool CanReissue,
        bool CanRevoke,
        bool CanDelete,
        DesktopCertificateDetail Raw,
        bool HasVerificationProgress = false,
        string? VerificationStatus = null,
        bool CanSelectProgress = false,
        bool IsProgressSelected = false,
        bool IsActiveForFtps = false,
        bool IsActiveForManagement = false)
    {
        /// <summary>この証明書を FTPS 用へ適用可能かどうか（無効状態でなく、かつ現在 FTPS 用として未適用）を返します。</summary>
        public bool CanApplyToFtps => CanApply && !IsActiveForFtps;

        /// <summary>この証明書を管理画面 HTTPS 用へ適用可能かどうか（無効状態でなく、かつ現在管理画面用として未適用）を返します。</summary>
        public bool CanApplyToManagement => CanApply && !IsActiveForManagement;
        /// <summary>進捗ラジオ列に表示する短縮検証ステータス文字列を取得します。</summary>
        public string VerificationStatusMini => VerificationStatus switch
        {
            "Running" => "実行中",
            "Succeeded" => "完了",
            "Failed" => "失敗",
            "Cancelled" => "中止",
            _ => string.Empty,
        };

        /// <summary>短縮検証ステータスの前景色を取得します。</summary>
        public string VerificationStatusColor => VerificationStatus switch
        {
            "Running" => "#FDE68A",
            "Succeeded" => "#86EFAC",
            "Failed" => "#FECACA",
            "Cancelled" => "#CBD5E1",
            _ => "#94A3B8",
        };
    }

    /// <summary>
    /// [CertChoiceOption] SCR-041 ドロップダウン選択肢（CA・用途・チャレンジ方式・失効理由等）を表すレコードです。
    /// </summary>
    public sealed record CertChoiceOption(string Value, string Label);

    private DesktopCertificatesOverview? _lastCertOverview;
    private Guid? _activePendingDnsCertId;

    [ObservableProperty] private string _certName = string.Empty;
    [ObservableProperty] private string _certPem = string.Empty;
    [ObservableProperty] private string _certPrivateKeyPem = string.Empty;
    [ObservableProperty] private string _manualCertUsage = "Ftps";
    [ObservableProperty] private bool _manualCertApplyImmediately = true;
    [ObservableProperty] private string _manualCertPreviewSummary = "PEM 証明書を読み込むか貼り付けるとドメイン・有効期限・鍵整合性を表示します。";
    [ObservableProperty] private string _manualCertPreviewColor = "#94A3B8";

    [ObservableProperty] private string _certStatusFeedback = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CertFeedbackBorderBrush))]
    [NotifyPropertyChangedFor(nameof(CertFeedbackBackground))]
    [NotifyPropertyChangedFor(nameof(CertFeedbackForeground))]
    private bool _isCertFeedbackError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadCertificates))]
    [NotifyPropertyChangedFor(nameof(ReloadCertificatesButtonText))]
    private bool _isCertificatesLoading;

    /// <summary>SCR-041 の一覧手動更新フィードバックを自動消去するまでの待機時間（規定: 4.5 秒、単体テストで変更可）。</summary>
    public TimeSpan CertReloadFeedbackDuration { get; set; } = TimeSpan.FromMilliseconds(4500);

    private CancellationTokenSource? _certReloadFeedbackCts;

    /// <summary>SCR-041 右上の「再読込」ボタンを押下可能かを返します。</summary>
    public bool CanReloadCertificates => !IsCertificatesLoading;

    /// <summary>SCR-041 右上の「再読込」ボタンに表示するラベル（読込中は「読込中...」）を返します。</summary>
    public string ReloadCertificatesButtonText => IsCertificatesLoading ? "読込中..." : "再読込";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCertReloadFeedback))]
    private string _certReloadFeedback = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CertReloadFeedbackForeground))]
    [NotifyPropertyChangedFor(nameof(CertReloadFeedbackBackground))]
    [NotifyPropertyChangedFor(nameof(CertReloadFeedbackBorderBrush))]
    private bool _isCertReloadFeedbackError;

    /// <summary>SCR-041 右上の更新完了／失敗フィードバックを表示するかを返します。</summary>
    public bool HasCertReloadFeedback => !string.IsNullOrWhiteSpace(CertReloadFeedback);
    /// <summary>一覧更新フィードバック文字色を取得します。</summary>
    public string CertReloadFeedbackForeground => IsCertReloadFeedbackError ? "#FECACA" : "#86EFAC";
    /// <summary>一覧更新フィードバック背景色を取得します。</summary>
    public string CertReloadFeedbackBackground => IsCertReloadFeedbackError ? "#450A0A" : "#064E3B";
    /// <summary>一覧更新フィードバック枠線色を取得します。</summary>
    public string CertReloadFeedbackBorderBrush => IsCertReloadFeedbackError ? "#EF4444" : "#22C55E";
    [ObservableProperty] private bool _hasNoCertificates;
    [ObservableProperty] private string _certificatesEmptyMessage = "登録済み証明書はありません";
    [ObservableProperty] private bool _hasCertErrorDetails;
    [ObservableProperty] private string _certErrorDetailsText = string.Empty;
    [ObservableProperty] private bool _isCertErrorDetailsExpanded;

    /// <summary>結果フィードバック枠の境界色を取得します。</summary>
    public string CertFeedbackBorderBrush => IsCertFeedbackError ? "#EF4444" : "#22C55E";
    /// <summary>結果フィードバック枠の背景色を取得します。</summary>
    public string CertFeedbackBackground => IsCertFeedbackError ? "#450A0A" : "#064E3B";
    /// <summary>結果フィードバック枠の文字色を取得します。</summary>
    public string CertFeedbackForeground => IsCertFeedbackError ? "#FECACA" : "#86EFAC";

    // 上段アクティブカード表示
    [ObservableProperty] private string _ftpsActiveCertName = "読み込み中...";
    [ObservableProperty] private string _ftpsActiveCertDomains = "-";
    [ObservableProperty] private string _ftpsActiveCertIssuer = "-";
    [ObservableProperty] private string _ftpsActiveCertExpiry = "-";
    [ObservableProperty] private string _ftpsActiveCertRemainingText = "-";
    [ObservableProperty] private string _ftpsActiveCertRemainingColor = "#94A3B8";
    [ObservableProperty] private string _ftpsActiveCertSourceLabel = "-";

    [ObservableProperty] private string _mgmtActiveCertName = "読み込み中...";
    [ObservableProperty] private string _mgmtActiveCertDomains = "-";
    [ObservableProperty] private string _mgmtActiveCertIssuer = "-";
    [ObservableProperty] private string _mgmtActiveCertExpiry = "-";
    [ObservableProperty] private string _mgmtActiveCertRemainingText = "-";
    [ObservableProperty] private string _mgmtActiveCertRemainingColor = "#94A3B8";
    [ObservableProperty] private string _mgmtActiveCertSourceLabel = "-";

    // 下段タブ制御
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCertTabManual))]
    private bool _isCertTabAcme = true;

    public bool IsCertTabManual => !IsCertTabAcme;

    // ACME フォーム項目
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAcmeZeroSsl))]
    [NotifyPropertyChangedFor(nameof(ShowZeroSslExperimentalWarning))]
    [NotifyPropertyChangedFor(nameof(SelectedAcmeProviderChoice))]
    [NotifyPropertyChangedFor(nameof(IsAcmeCustomCa))]
    [NotifyPropertyChangedFor(nameof(AcmeStep4ManagementSwitchNote))]
    private string _acmeProvider = "LetsEncrypt";

    public bool IsAcmeZeroSsl => string.Equals(AcmeProvider, "ZeroSSL", StringComparison.Ordinal);

    /// <summary>ZeroSSL 選択時に実験的サポート・動作保証なし警告バナーを表示する場合は <see langword="true"/>。</summary>
    public bool ShowZeroSslExperimentalWarning => IsAcmeZeroSsl;

    /// <summary>現在選択されている CA プロバイダの表示ラベル付き選択肢を取得・設定します。</summary>
    public AcmeProviderChoice SelectedAcmeProviderChoice
    {
        get => AcmeProviderChoices.FirstOrDefault(c => string.Equals(c.Value, AcmeProvider, StringComparison.Ordinal))
            ?? AcmeProviderChoices[0];
        set
        {
            if (value is not null && !string.Equals(AcmeProvider, value.Value, StringComparison.Ordinal))
            {
                AcmeProvider = value.Value;
            }
        }
    }

    public bool IsAcmeCustomCa => string.Equals(AcmeProvider, "Custom", StringComparison.Ordinal);

    [ObservableProperty] private string _acmeCustomDirectoryUrl = string.Empty;
    [ObservableProperty] private string _acmeEabKid = string.Empty;
    [ObservableProperty] private string _acmeEabHmacKey = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZeroSslEabEmailMode))]
    [NotifyPropertyChangedFor(nameof(IsZeroSslEabApiKeyMode))]
    private string _zeroSslEabFetchMode = "email";

    public bool IsZeroSslEabEmailMode => string.Equals(ZeroSslEabFetchMode, "email", StringComparison.OrdinalIgnoreCase);
    public bool IsZeroSslEabApiKeyMode => string.Equals(ZeroSslEabFetchMode, "apiKey", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] private string _zeroSslApiKey = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFetchZeroSslEab))]
    [NotifyPropertyChangedFor(nameof(ZeroSslEabFetchButtonText))]
    private bool _isFetchingZeroSslEab;

    public bool CanFetchZeroSslEab => !IsFetchingZeroSslEab;
    public string ZeroSslEabFetchButtonText => IsFetchingZeroSslEab ? "取得中..." : "EAB を自動取得";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasZeroSslEabFetchMessage))]
    [NotifyPropertyChangedFor(nameof(ZeroSslEabFetchMessageForeground))]
    [NotifyPropertyChangedFor(nameof(ZeroSslEabFetchMessageBackground))]
    [NotifyPropertyChangedFor(nameof(ZeroSslEabFetchMessageBorder))]
    private string _zeroSslEabFetchMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ZeroSslEabFetchMessageForeground))]
    [NotifyPropertyChangedFor(nameof(ZeroSslEabFetchMessageBackground))]
    [NotifyPropertyChangedFor(nameof(ZeroSslEabFetchMessageBorder))]
    private bool _isZeroSslEabFetchError;

    public bool HasZeroSslEabFetchMessage => !string.IsNullOrWhiteSpace(ZeroSslEabFetchMessage);
    public string ZeroSslEabFetchMessageForeground => IsZeroSslEabFetchError ? "#FECACA" : "#86EFAC";
    public string ZeroSslEabFetchMessageBackground => IsZeroSslEabFetchError ? "#7F1D1D" : "#064E3B";
    public string ZeroSslEabFetchMessageBorder => IsZeroSslEabFetchError ? "#EF4444" : "#22C55E";

    [ObservableProperty] private string _acmeCertName = string.Empty;
    [ObservableProperty] private string _acmeEmail = string.Empty;
    [ObservableProperty] private string _acmeDomainsText = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAcmeStep4ManagementSwitchNote))]
    [NotifyPropertyChangedFor(nameof(AcmeStep4ManagementSwitchNote))]
    private string _acmeUsage = "Ftps";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAcmeHttpBuiltIn))]
    [NotifyPropertyChangedFor(nameof(IsAcmeHttpWebroot))]
    [NotifyPropertyChangedFor(nameof(IsAcmeDnsManual))]
    [NotifyPropertyChangedFor(nameof(IsAcmeExternalHook))]
    [NotifyPropertyChangedFor(nameof(CanToggleAcmeAutoRenew))]
    [NotifyPropertyChangedFor(nameof(IsChallengeHttp01BuiltIn))]
    [NotifyPropertyChangedFor(nameof(IsChallengeHttp01Webroot))]
    [NotifyPropertyChangedFor(nameof(IsChallengeDns01Manual))]
    [NotifyPropertyChangedFor(nameof(IsChallengeExternalHook))]
    private string _acmeChallengeType = "Http01BuiltIn";

    public bool IsAcmeHttpBuiltIn => AcmeChallengeType == "Http01BuiltIn";
    public bool IsAcmeHttpWebroot => AcmeChallengeType == "Http01Webroot";
    public bool IsAcmeDnsManual => AcmeChallengeType == "Dns01Manual";
    public bool IsAcmeExternalHook => AcmeChallengeType == "ExternalHook";
    public bool IsChallengeHttp01BuiltIn => IsAcmeHttpBuiltIn;
    public bool IsChallengeHttp01Webroot => IsAcmeHttpWebroot;
    public bool IsChallengeDns01Manual => IsAcmeDnsManual;
    public bool IsChallengeExternalHook => IsAcmeExternalHook;
    public bool CanToggleAcmeAutoRenew => AcmeChallengeType != "Dns01Manual";

    // ACME 4ステップウィザード状態
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAcmeWizardStep1))]
    [NotifyPropertyChangedFor(nameof(IsAcmeWizardStep2))]
    [NotifyPropertyChangedFor(nameof(IsAcmeWizardStep3))]
    [NotifyPropertyChangedFor(nameof(IsAcmeWizardStep4))]
    [NotifyPropertyChangedFor(nameof(IsAcmeWizardDone1))]
    [NotifyPropertyChangedFor(nameof(IsAcmeWizardDone2))]
    [NotifyPropertyChangedFor(nameof(IsAcmeWizardDone3))]
    [NotifyPropertyChangedFor(nameof(CanAcmeWizardGoBack))]
    [NotifyPropertyChangedFor(nameof(CanAcmeWizardGoNext))]
    [NotifyPropertyChangedFor(nameof(ShowAbortAcmeWizardButton))]
    [NotifyPropertyChangedFor(nameof(AcmeWizardStepLabel))]
    private int _acmeWizardStep = 1;

    public bool IsAcmeWizardStep1 => AcmeWizardStep == 1;
    public bool IsAcmeWizardStep2 => AcmeWizardStep == 2;
    public bool IsAcmeWizardStep3 => AcmeWizardStep == 3;
    public bool IsAcmeWizardStep4 => AcmeWizardStep == 4;
    public bool IsAcmeWizardDone1 => AcmeWizardStep > 1;
    public bool IsAcmeWizardDone2 => AcmeWizardStep > 2;
    public bool IsAcmeWizardDone3 => AcmeWizardStep > 3;
    public bool CanAcmeWizardGoBack => AcmeWizardStep > 1;
    public bool CanAcmeWizardGoNext => AcmeWizardStep < 4;

    /// <summary>「ウィザードを中止」ボタンの表示可否（Step 2 以降のみ表示）を返します。</summary>
    public bool ShowAbortAcmeWizardButton => AcmeWizardStep > 1;
    public string AcmeWizardStepLabel => $"ステップ {AcmeWizardStep} / 4";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAcmeWizardStepError))]
    private string _acmeWizardStepError = string.Empty;

    public bool HasAcmeWizardStepError => !string.IsNullOrWhiteSpace(AcmeWizardStepError);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasManualCertError))]
    private string _manualCertErrorMessage = string.Empty;

    public bool HasManualCertError => !string.IsNullOrWhiteSpace(ManualCertErrorMessage);

    [ObservableProperty] private string _acmeWizardSummaryText = string.Empty;

    // 外部フック モード A / モード B（生成ビルダー）状態
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAcmeHookDirectMode))]
    private bool _isAcmeHookBuilderMode;

    public bool IsAcmeHookDirectMode => !IsAcmeHookBuilderMode;

    /// <summary>外部フック生成ビルダー用テンプレート選択肢一覧です。</summary>
    public ObservableCollection<AcmeHookTemplateOption> AcmeHookTemplateOptions { get; } =
    [
        new(AcmeHookTemplateKind.WindowsDns, "1. DNS-01: Windows DNS サーバー(PowerShell)"),
        new(AcmeHookTemplateKind.BindNsupdate, "2. DNS-01: BIND / Linux DNS(nsupdate PowerShell)"),
        new(AcmeHookTemplateKind.HttpRemoteTransfer, "3. HTTP-01: 別 Web サーバへ転送(SMB / scp PowerShell)"),
        new(AcmeHookTemplateKind.TeraTermHttp01, "4. HTTP-01: Tera Term マクロ(別 Linux Web サーバ SSH 自動配置・4ファイル)"),
        new(AcmeHookTemplateKind.TeraTermDns01, "5. DNS-01: Tera Term マクロ(別 Linux DNS サーバ SSH nsupdate・4ファイル)"),
        new(AcmeHookTemplateKind.GenericCustom, "6. 汎用カスタムテンプレート(PowerShell)"),
    ];

    /// <summary>HTTP-01 リモート転送方式の選択肢一覧です。</summary>
    public ObservableCollection<string> HookHttpTransferMethodOptions { get; } = ["Smb", "Scp"];

    /// <summary>Tera Term SSH 認証方式の選択肢一覧です。</summary>
    public ObservableCollection<string> HookTeraTermAuthModeOptions { get; } = ["KeyFile", "Password"];

    [ObservableProperty]
    private AcmeHookTemplateOption _selectedAcmeHookTemplateOption;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHookTplWinOrBind))]
    [NotifyPropertyChangedFor(nameof(IsHookTplBindNsupdate))]
    [NotifyPropertyChangedFor(nameof(IsHookTplHttpRemoteTransfer))]
    [NotifyPropertyChangedFor(nameof(IsHookTplTeraTermHttp01))]
    [NotifyPropertyChangedFor(nameof(IsHookTplTeraTermDns01))]
    [NotifyPropertyChangedFor(nameof(IsHookTplAnyTeraTerm))]
    [NotifyPropertyChangedFor(nameof(IsHookTplGenericCustom))]
    private string _acmeHookSelectedTemplate = AcmeHookTemplateKind.WindowsDns;

    public bool IsHookTplWinOrBind => AcmeHookSelectedTemplate is AcmeHookTemplateKind.WindowsDns or AcmeHookTemplateKind.BindNsupdate;
    public bool IsHookTplBindNsupdate => AcmeHookSelectedTemplate == AcmeHookTemplateKind.BindNsupdate;
    public bool IsHookTplHttpRemoteTransfer => AcmeHookSelectedTemplate == AcmeHookTemplateKind.HttpRemoteTransfer;
    public bool IsHookTplTeraTermHttp01 => AcmeHookSelectedTemplate == AcmeHookTemplateKind.TeraTermHttp01;
    public bool IsHookTplTeraTermDns01 => AcmeHookSelectedTemplate == AcmeHookTemplateKind.TeraTermDns01;
    public bool IsHookTplAnyTeraTerm => AcmeHookSelectedTemplate is AcmeHookTemplateKind.TeraTermHttp01 or AcmeHookTemplateKind.TeraTermDns01;
    public bool IsHookTplGenericCustom => AcmeHookSelectedTemplate == AcmeHookTemplateKind.GenericCustom;

    [ObservableProperty] private string _hookDnsServer = "192.168.1.10";
    [ObservableProperty] private string _hookDnsZone = "example.com";
    [ObservableProperty] private string _hookTsigKeyPath = @"C:\JinraiFTPD\keys\acme-tsig.key";
    [ObservableProperty] private string _hookNsupdatePath = @"C:\Program Files\ISC BIND 9\bin\nsupdate.exe";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHookHttpScp))]
    private string _hookHttpTransferMethod = "Smb";

    public bool IsHookHttpScp => string.Equals(HookHttpTransferMethod, "Scp", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] private string _hookRemoteWebrootPath = @"\\web-pc\webroot";
    [ObservableProperty] private string _hookScpSshKeyPath = @"C:\JinraiFTPD\keys\id_ed25519";
    [ObservableProperty] private string _hookTeraTermHost = "192.168.1.20";
    [ObservableProperty] private int _hookTeraTermPort = 22;
    [ObservableProperty] private string _hookTeraTermUsername = "acme";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHookTeraTermKeyFile))]
    [NotifyPropertyChangedFor(nameof(HookTeraTermPasswordFileLabel))]
    [NotifyPropertyChangedFor(nameof(HookTeraTermPasswordFileHint))]
    private string _hookTeraTermAuthMode = "KeyFile";

    public bool IsHookTeraTermKeyFile => !string.Equals(HookTeraTermAuthMode, "Password", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty] private string _hookTeraTermKeyFilePath = @"C:\JinraiFTPD\keys\id_ed25519";
    [ObservableProperty] private string _hookTeraTermPasswordFilePath = string.Empty;

    /// <summary>Tera Term 認証方式に応じたパスワード／パスフレーズ保存ファイル入力欄のラベルを返します。</summary>
    public string HookTeraTermPasswordFileLabel => IsHookTeraTermKeyFile
        ? "パスフレーズ保存ファイル(任意):"
        : "パスワード保存ファイル(任意):";

    /// <summary>Tera Term 認証方式に応じたパスワード／パスフレーズ保存ファイル入力欄の補足説明を返します。</summary>
    public string HookTeraTermPasswordFileHint => IsHookTeraTermKeyFile
        ? "秘密鍵にパスフレーズがある場合、Tera Term の getpassword で使用するパスワードファイルのパスを指定します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。パスフレーズなしの鍵の場合は空欄にしてください。"
        : "Tera Term の getpassword で使用するパスワードファイルのパスを指定すると、暗号化保存ファイル経由で接続します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。空欄時は手動プレースホルダが出力されます。";
    [ObservableProperty] private string _hookTeraTermMacroExePath = AcmeHookScriptGenerator.DefaultTeraTermMacroExePath;
    [ObservableProperty] private string _hookTeraTermRemoteWebrootPath = "/var/www/html";
    [ObservableProperty] private string _hookTeraTermRemoteTsigKeyPath = "/etc/bind/acme-tsig.key";
    [ObservableProperty] private string _hookGenericChallengeType = "dns-01";
    [ObservableProperty] private string _acmeHookDeployDirectory = AcmeHookScriptGenerator.DefaultDeployDirectory;
    [ObservableProperty] private string _acmeHookSecurityNotice = string.Empty;
    [ObservableProperty] private string _acmeHookBuilderFeedback = string.Empty;

    /// <summary>スクリプト生成ビルダーが生成したファイル一覧です。</summary>
    public ObservableCollection<AcmeHookGeneratedFile> GeneratedAcmeHookFiles { get; } = [];

    [ObservableProperty] private int _acmeHttpPort = 80;
    [ObservableProperty] private string _acmeWebrootPath = string.Empty;
    [ObservableProperty] private bool _acmeUseReverseProxyOnly;
    [ObservableProperty] private string _acmeHookChallengeType = "dns-01";
    [ObservableProperty] private string _acmeHookCreateScriptPath = string.Empty;
    [ObservableProperty] private string _acmeHookCleanupScriptPath = string.Empty;
    [ObservableProperty] private string _acmeHookArguments = string.Empty;
    [ObservableProperty] private bool _acmeAutoRenewEnabled = true;
    [ObservableProperty] private int _acmeRenewBeforeDays = 30;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAcmeStep4ManagementSwitchNote))]
    [NotifyPropertyChangedFor(nameof(AcmeStep4ManagementSwitchNote))]
    private bool _acmeApplyImmediately = true;

    /// <summary>ウィザード Step 4 で管理画面用証明書即時適用に伴う事前注記を表示するかを返します。</summary>
    public bool ShowAcmeStep4ManagementSwitchNote => IsManagementUsage(AcmeUsage) && AcmeApplyImmediately;

    /// <summary>ウィザード Step 4 に表示する管理画面用証明書切替の事前注記テキストを返します。</summary>
    public string AcmeStep4ManagementSwitchNote => string.Equals(AcmeProvider, "LetsEncryptStaging", StringComparison.Ordinal)
        ? "※ 管理画面の証明書が切り替わるため、取得完了後に再接続や『自己署名 TLS 証明書を許可』の確認が必要になる場合があります。Let's Encrypt ステージング証明書のため信頼エラーが発生します。"
        : "※ 管理画面の証明書が切り替わるため、取得完了後に再接続や TLS 証明書の確認が必要になる場合があります。";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecutePendingDnsVerify))]
    private bool _isAcmeSubmitting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecutePendingDnsVerify))]
    private bool _isAcmeVerifying;

    [ObservableProperty] private string _acmeBusyMessage = string.Empty;

    /// <summary>DNS-01 検証完了ボタンを実行可能か（SuperAdmin かつ検証非実行中）を取得します。</summary>
    public bool CanExecutePendingDnsVerify => CanAdminister && !IsAcmeSubmitting && !IsAcmeVerifying && !IsAcmeProgressRunning;

    // ACME バックグラウンド検証進捗パネル状態
    private CancellationTokenSource? _acmeProgressPollCts;
    private string _lastAppliedAcmeProgressLogText = string.Empty;
    private string _lastAppliedAcmeProgressStatus = string.Empty;

    /// <summary>ACME 進捗パネルの自動スクロール要求時に UI 側から設定されるコールバックです。</summary>
    public Action? ScrollAcmeProgressLogsToEnd { get; set; }

    /// <summary>ACME 検証進捗ポーリング間隔（規定: 1500ms、単体テストで短縮可能）。</summary>
    public TimeSpan AcmeProgressPollInterval { get; set; } = TimeSpan.FromMilliseconds(1500);

    [ObservableProperty] private bool _hasAcmeProgress;
    [ObservableProperty] private Guid? _selectedProgressCertificateId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAcmeProgressClearButton))]
    private bool _hasAcmeProgressEmptyMessage;

    [ObservableProperty] private string _acmeProgressEmptyMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAcmeProgressRunning))]
    [NotifyPropertyChangedFor(nameof(IsAcmeProgressSucceeded))]
    [NotifyPropertyChangedFor(nameof(IsAcmeProgressTerminal))]
    [NotifyPropertyChangedFor(nameof(ShowAcmeProgressClearButton))]
    [NotifyPropertyChangedFor(nameof(CanClearAcmeProgress))]
    [NotifyPropertyChangedFor(nameof(AcmeProgressClearButtonText))]
    [NotifyPropertyChangedFor(nameof(AcmeProgressClearButtonBackground))]
    [NotifyPropertyChangedFor(nameof(CanExecutePendingDnsVerify))]
    private string _acmeProgressStatus = string.Empty;

    [ObservableProperty] private string _acmeProgressStatusLabel = string.Empty;
    [ObservableProperty] private string _acmeProgressBadgeBackground = "#78350F";
    [ObservableProperty] private string _acmeProgressBadgeForeground = "#FDE68A";
    [ObservableProperty] private string _acmeProgressTargetDomain = "-";
    [ObservableProperty] private string _acmeProgressAttemptDisplay = "#0";
    [ObservableProperty] private string _acmeProgressElapsedDisplay = "0 秒 / 180 秒";
    [ObservableProperty] private double _acmeProgressPercent;
    [ObservableProperty] private string _acmeProgressBarColor = "#38BDF8";
    [ObservableProperty] private string _acmeProgressLastAcmeStatus = "-";
    [ObservableProperty] private string _acmeProgressLogsText = string.Empty;
    [ObservableProperty] private bool _hasAcmeProgressErrorGuidance;
    [ObservableProperty] private string _acmeProgressErrorGuidance = string.Empty;

    /// <summary>現在バックグラウンド ACME 検証ジョブが Running 中かを返します。</summary>
    public bool IsAcmeProgressRunning => string.Equals(AcmeProgressStatus, "Running", StringComparison.OrdinalIgnoreCase);

    /// <summary>ACME 検証ジョブが正常完了（Succeeded）状態かを返します。</summary>
    public bool IsAcmeProgressSucceeded => string.Equals(AcmeProgressStatus, "Succeeded", StringComparison.OrdinalIgnoreCase);

    /// <summary>ACME 検証ジョブが終了状態（Succeeded / Failed / Cancelled）かを返します。</summary>
    public bool IsAcmeProgressTerminal => AcmeProgressStatus is "Succeeded" or "Failed" or "Cancelled";

    /// <summary>終了状態に応じたクリアボタンを表示するかを返します（Running 中・空ログ表示時は誤操作防止のため非表示）。</summary>
    public bool ShowAcmeProgressClearButton => CanAdminister && IsAcmeProgressTerminal && !HasAcmeProgressEmptyMessage;

    /// <summary>「進捗をクリア」ボタンを押下可能か（SuperAdmin かつ非 Running 中）を返します。</summary>
    public bool CanClearAcmeProgress => CanAdminister && !IsAcmeProgressRunning;

    /// <summary>完了状態に応じたクリアボタン文言を返します。</summary>
    public string AcmeProgressClearButtonText => IsAcmeProgressSucceeded
        ? "完了ログを閉じる(クリア)"
        : "ログをクリア";

    /// <summary>完了状態に応じたクリアボタン背景色を返します。</summary>
    public string AcmeProgressClearButtonBackground => IsAcmeProgressSucceeded ? "#0284C7" : "#DC2626";

    /// <summary>ACME 検証正常完了時のパネル上部案内文言を返します。</summary>
    public string AcmeProgressSuccessNotice => "証明書の発行が完了しました。内容を確認したら「完了ログを閉じる(クリア)」ボタンで非表示にできます。";

    [ObservableProperty] private bool _hasPendingDnsChallenges;
    [ObservableProperty] private string _pendingDnsBind9ZoneText = string.Empty;
    [ObservableProperty] private string _pendingDnsDigVerifyCommand = string.Empty;

    // ACME ウィザード ドラフト自動保存・再開・中止・再利用 EAB 状態
    private bool _suppressAcmeDraftAutoSave;
    private CancellationTokenSource? _acmeDraftDebounceCts;
    private DateTimeOffset? _acmeWizardResumedAtUtc;
    private DateTimeOffset? _acmeWizardLastSavedAtUtc;
    private string? _savedZeroSslEabKid;
    private string? _savedZeroSslEabHmacKey;

    /// <summary>自動保存デバウンス待機時間（規定: 900ms、単体テストで短縮可能）。</summary>
    public TimeSpan AcmeDraftAutoSaveDebounceDelay { get; set; } = TimeSpan.FromMilliseconds(900);

    [ObservableProperty] private bool _hasAcmeWizardResumeBanner;
    [ObservableProperty] private string _acmeWizardResumeBannerText = string.Empty;
    [ObservableProperty] private string _acmeWizardAutoSaveStatusText = string.Empty;
    [ObservableProperty] private bool _isAcmeWizardAbortConfirmOpen;
    [ObservableProperty] private bool _hasSavedZeroSslEab;

    // 失効確認モーダル状態
    [ObservableProperty] private bool _isCertRevokeModalOpen;
    [ObservableProperty] private Guid? _revokeTargetCertificateId;
    [ObservableProperty] private string _revokeTargetCertificateName = string.Empty;
    [ObservableProperty] private string _revokeSelectedReason = "Unspecified";
    [ObservableProperty] private bool _revokeReissueAfter;

    /// <summary>登録済み証明書一覧の表示行コレクションです。</summary>
    public ObservableCollection<CertificateRowItem> CertificateRows { get; } = [];

    /// <summary>DNS-01 手動チャレンジ待機中 TXT レコード一覧コレクションです。</summary>
    public ObservableCollection<DesktopPendingDnsChallenge> PendingDnsChallengeItems { get; } = [];

    /// <summary>CA プロバイダ選択肢一覧です。</summary>
    public ObservableCollection<string> AcmeProviderOptions { get; } = ["LetsEncrypt", "LetsEncryptStaging", "ZeroSSL", "Custom"];

    /// <summary>CA プロバイダ選択肢一覧（補足付き表示ラベル版）です。</summary>
    public IReadOnlyList<AcmeProviderChoice> AcmeProviderChoices { get; } =
    [
        new("LetsEncrypt", "Let's Encrypt(本番: acme-v02)"),
        new("LetsEncryptStaging", "Let's Encrypt(ステージング / テスト用)"),
        new("ZeroSSL", "ZeroSSL(DV90 + EAB 必須 / 実験的・動作保証なし)"),
        new("Custom", "カスタム ACME Directory URL"),
    ];

    /// <summary>証明書用途選択肢一覧です。</summary>
    public ObservableCollection<string> CertUsageOptions { get; } = ["Ftps", "ManagementHttps", "Both"];

    /// <summary>ACME チャレンジ方式選択肢一覧です。</summary>
    public ObservableCollection<string> AcmeChallengeTypeOptions { get; } = ["Http01BuiltIn", "Http01Webroot", "Dns01Manual", "ExternalHook"];

    /// <summary>外部フック用チャレンジ種別選択肢一覧です。</summary>
    public ObservableCollection<string> HookChallengeTypeOptions { get; } = ["dns-01", "http-01"];

    /// <summary>RFC 5280 失効理由選択肢一覧です。</summary>
    public ObservableCollection<string> RevokeReasonOptions { get; } = ["Unspecified", "KeyCompromise", "Superseded", "CessationOfOperation"];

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
    private string _auditIntegritySummary = "未検証";

    [ObservableProperty]
    private bool _hasAuditIntegrityResult;

    [ObservableProperty]
    private bool _isAuditIntegrityValid;

    [ObservableProperty]
    private string _auditIntegrityStatusTitle = "整合性検証: 未実行(上の「ハッシュチェーン整合性検証を実行」を押してください)";

    [ObservableProperty]
    private string _auditIntegrityVerifiedAtText = "-";

    [ObservableProperty]
    private string _auditIntegrityCheckedCountText = "0 件";

    [ObservableProperty]
    private string _auditIntegrityDetailText = string.Empty;

    [ObservableProperty]
    private string _auditIntegrityCardBackground = "#0F172A";

    [ObservableProperty]
    private string _auditIntegrityCardBorderBrush = "#334155";

    [ObservableProperty]
    private string _auditIntegrityStatusForeground = "#CBD5E1";

    public IReadOnlyList<string> AuditCategoryFilterOptions { get; } = ["ALL", "AUTH", "SETTINGS", "USER", "VFS", "OTHER"];
    public IReadOnlyList<string> AuditResultFilterOptions { get; } = ["ALL", "SUCCESS", "FAILURE"];
    public IReadOnlyList<int> AuditPageSizeOptions { get; } = [20, 50, 100, 200];

    [ObservableProperty]
    private DateTime? _auditStartDate;

    [ObservableProperty]
    private DateTime? _auditEndDate;

    [ObservableProperty]
    private string _auditDateValidationError = string.Empty;

    [ObservableProperty]
    private string _selectedAuditCategoryFilter = "ALL";

    [ObservableProperty]
    private string _selectedAuditResultFilter = "ALL";

    [ObservableProperty]
    private string _auditSearchQuery = string.Empty;

    [ObservableProperty]
    private int _selectedAuditPageSize = 50;

    [ObservableProperty]
    private int _auditCurrentPage = 1;

    [ObservableProperty]
    private int _auditTotalPages;

    [ObservableProperty]
    private int _auditTotalCount;

    [ObservableProperty]
    private bool _auditHasPreviousPage;

    [ObservableProperty]
    private bool _auditHasNextPage;

    [ObservableProperty]
    private bool _isAuditLogEmpty = true;

    [ObservableProperty]
    private string _auditPaginationSummaryText = "全 0 件(ページ 0 / 0)";

    [ObservableProperty]
    private string _auditLogCountText = "0 件";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAuditLog))]
    private DesktopAuditLogRow? _selectedAuditLogRow;

    /// <summary>監査ログ行が選択されているかどうかを返します。</summary>
    public bool HasSelectedAuditLog => SelectedAuditLogRow is not null;

    [ObservableProperty]
    private bool _isAuditRawJsonExpanded;

    [ObservableProperty]
    private string _auditRawJsonText = string.Empty;

    private IReadOnlyList<DesktopActiveAdminSession> _cachedActiveSessions = [];
    private DesktopAuditIntegrity? _lastAuditIntegrity;
    private DesktopSystemInfo? _lastSystemInfo;
    private bool _suppressAuditAutoReload;
    private bool _auditDateUserModified;
    private CancellationTokenSource? _auditSearchDebounceCts;
    private static readonly JsonSerializerOptions PrettyJsonOptions = new() { WriteIndented = true };

    partial void OnAuditStartDateChanged(DateTime? value) => HandleAuditDateFilterChanged();
    partial void OnAuditEndDateChanged(DateTime? value) => HandleAuditDateFilterChanged();

    partial void OnSelectedAuditCategoryFilterChanged(string value)
    {
        if (_suppressAuditAutoReload) return;
        AuditCurrentPage = 1;
        if (IsAuthenticated && IsScr043) _ = LoadAuditLogsAsync();
    }

    partial void OnSelectedAuditResultFilterChanged(string value)
    {
        if (_suppressAuditAutoReload) return;
        AuditCurrentPage = 1;
        if (IsAuthenticated && IsScr043) _ = LoadAuditLogsAsync();
    }

    partial void OnAuditSearchQueryChanged(string value)
    {
        if (_suppressAuditAutoReload) return;
        AuditCurrentPage = 1;
        if (!IsAuthenticated || !IsScr043) return;
        _auditSearchDebounceCts?.Cancel();
        _auditSearchDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _auditSearchDebounceCts = cts;
        _ = DebounceAuditSearchReloadAsync(cts.Token);
    }

    /// <summary>
    /// [OnSelectedAuditPageSizeChanged] 表示件数変更時にページ番号を 1 へリセットし、SCR-043 表示中なら再取得します。
    /// </summary>
    /// <param name="value">変更後の表示件数。</param>
    partial void OnSelectedAuditPageSizeChanged(int value)
    {
        if (_suppressAuditAutoReload) return;
        AuditCurrentPage = 1;
        if (IsAuthenticated && IsScr043)
        {
            _ = LoadAuditLogsAsync();
        }
    }

    public AclMatrixViewModel AclMatrix { get; } = new();

    public ObservableCollection<DesktopFtpUser> Users { get; } = [];
    public ObservableCollection<DesktopFtpGroup> Groups { get; } = [];
    public ObservableCollection<DesktopFtpGroupDisplay> GroupDisplays { get; } = [];
    public ObservableCollection<DesktopUserGridRow> UserGridRows { get; } = [];
    public ObservableCollection<string> DetailIpPatterns { get; } = [];
    public ObservableCollection<string> UserLevelOptions { get; } = ["Root", "Super", "Normal", "Guest"];
    public ObservableCollection<string> AclEffectOptions { get; } = ["Allow", "Deny"];
    public ObservableCollection<DesktopMount> Mounts { get; } = [];
    public ObservableCollection<DesktopAclEntry> Acls { get; } = [];
    public ObservableCollection<AclDisplayEntry> AclDisplayEntries { get; } = [];
    public ObservableCollection<AclPrincipalOption> AclPrincipals { get; } = [];
    public ObservableCollection<string> MountVirtualPaths { get; } = ["/"];
    public ObservableCollection<DesktopQuota> Quotas { get; } = [];
    public ObservableCollection<DesktopQuotaRow> QuotaRows { get; } = [];
    public ObservableCollection<DesktopCertificate> Certificates { get; } = [];
    [ObservableProperty]
    private bool _isRevokeOthersConfirmVisible;

    [ObservableProperty]
    private string _activeSessionsStatusMessage = string.Empty;

    public ObservableCollection<DesktopAdminUser> AdminUsers { get; } = [];
    public ObservableCollection<DesktopAdminUserRow> AdminUserRows { get; } = [];
    public ObservableCollection<DesktopActiveSessionRow> ActiveSessionRows { get; } = [];
    public ObservableCollection<DesktopPasskeyCredential> Passkeys { get; } = [];
    public ObservableCollection<DesktopPasskeyRow> PasskeyRows { get; } = [];
    public ObservableCollection<DesktopPasskeyCredential> BootstrapRegisteredPasskeys { get; } = [];
    public ObservableCollection<DesktopAuditLog> AuditLogs { get; } = [];
    public ObservableCollection<DesktopAuditLogRow> AuditLogRows { get; } = [];

    private static readonly ScreenNavigationItem[] AllNavigationItems =
    [
        new("SCR-001", "SCR-001 接続先サーバー選択"),
        new("SCR-002", "SCR-002 初回ブートストラップ"),
        new("SCR-003", "SCR-003 管理者ログイン"),
        new("SCR-010", "SCR-010 ダッシュボード"),
        new("SCR-020", "SCR-020 FTPユーザー管理"),
        new("SCR-030", "SCR-030 VFS & マウント管理"),
        new("SCR-032", "SCR-032 ストレージ管理"),
        new("SCR-040", "SCR-040 サーバー設定"),
        new("SCR-041", "SCR-041 TLS証明書管理"),
        new("SCR-042", "SCR-042 管理者 & 資格情報"),
        new("SCR-043", "SCR-043 監査ログ & 検証"),
        new("SCR-044", "SCR-044 バックアップ & リストア"),
        new("SCR-050", "SCR-050 ヘルプ & バージョン情報"),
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
    public bool IsScr050 => ActiveScreenId == "SCR-050";

    /// <summary>
    /// [HelpTipItem] SCR-050 メニュー別操作ガイドの1項目を表します。
    /// </summary>
    /// <param name="Title">対象画面およびタイトル。</param>
    /// <param name="Details">操作ガイド本文。</param>
    public sealed record HelpTipItem(string Title, string Details);

    /// <summary>
    /// [CliCommandItem] SCR-050 CLI 保守・緊急復旧コマンド早見表の1行を表します。
    /// </summary>
    /// <param name="Command">実行コマンド文字列。</param>
    /// <param name="Description">コマンド用途の説明。</param>
    public sealed record CliCommandItem(string Command, string Description);

    /// <summary>
    /// [OssLicenseItem] SCR-050 OSS ライセンス一覧の1行を表します。
    /// </summary>
    /// <param name="LibraryName">ライブラリ・プロジェクト名。</param>
    /// <param name="License">ライセンス種別。</param>
    /// <param name="Description">主な用途。</param>
    public sealed record OssLicenseItem(string LibraryName, string License, string Description);

    public IReadOnlyList<HelpTipItem> HelpTipItems { get; } =
    [
        new(
            "SCR-010 ダッシュボード(ライブ監視・システムログ・切断制御)",
            "上部ペインで INFO 以上のシステムログをリアルタイム確認でき、DEBUG/TRACE はファイルログへ自動分離されます。左下ツリーから接続中クライアントを選択すると詳細インスペクターが表示され、強制切断(Kick)も実行できます。"),
        new(
            "SCR-020 / SCR-030 FTP ユーザー・グループ・Union VFS マウント & ACL",
            "マウント設定では物理パスを ; 区切りで複数指定することで Union VFS として統合表示できます。ユーザー/グループ単位の詳細権限(Read/List/Write/Delete/Rename/Mkdir)、3日間一時アカウント、ロック解除もここから操作します。"),
        new(
            "SCR-032 ストレージ管理(Quota・一時ファイル手動 GC)",
            "対象ユーザー/グループをドロップダウンから選び、MB / GB / TB 単位またはプリセット(100 MB〜100 GB)で上限容量を設定します。下段の「手動 GC を実行」で、転送中断等により残留した一時ファイルを解放できます。"),
        new(
            "SCR-040 サーバー設定(待受設定・ACL・ロック・多重ログイン・表示タイムゾーン)",
            "管理画面待受 IP・ポートを変更した場合はサーバー再起動が必要です。バインド失敗時は自動的に 127.0.0.1:8443 へフォールバックします。IP/CIDR/ホスト名 ACL、アカウントロック閾値、多重ログイン制御(Allow / 後勝ち / 先勝ち)、表示タイムゾーンは保存後即時に反映されます。"),
        new(
            "SCR-042 管理者 & 資格情報(TOTP・パスキー・アクティブセッション)",
            "TOTP(認証アプリ+バックアップコード)に加えて、Windows Hello や YubiKey 等のパスキー(FIDO2 / WebAuthn)を複数登録して MFA に併用・フォールバックできます。アクティブセッション一覧から別端末セッションの強制ログアウトも可能です。"),
        new(
            "SCR-043 監査ログ & 検証",
            "初期状態では適用中タイムゾーンの「当日」が表示されます。開始日〜終了日・カテゴリ・結果・キーワード・ページ送り(既定 50 件)で履歴を絞り込め、「ハッシュチェーン整合性検証を実行」により SHA-256 連鎖の改ざん有無を検証できます。"),
    ];

    public IReadOnlyList<CliCommandItem> CliCommandItems { get; } =
    [
        new("JinraiFTPD.Host.exe help", "全サブコマンドとグローバルオプションの一覧・ヘルプを表示します。"),
        new("JinraiFTPD.Host.exe version", "JinraiFTPD Host / .NET ランタイム / 同梱 Rust エンジンのバージョンを表示します。"),
        new("JinraiFTPD.Host.exe admin unlock --user <管理者ID>", "連続失敗等でロックされた管理者アカウントのロック状態と失敗回数を解除します。"),
        new("JinraiFTPD.Host.exe admin reset-password --user <管理者ID>", "対話マスク入力で管理者パスワードを再設定し、ロックを解除します。"),
        new("JinraiFTPD.Host.exe admin reset-mfa --user <管理者ID>", "パスキー削除・TOTP 再発行・ロック解除を実行し、再設定用 URI を表示します。"),
        new("JinraiFTPD.Host.exe --data-dir <パス>", "指定したデータディレクトリ(DB・証明書・トークン格納先)でサーバーを起動します。"),
    ];

    public IReadOnlyList<OssLicenseItem> OssLicenseItems { get; } =
    [
        new("ASP.NET Core / .NET 10 Runtime", "MIT", "管理 API / Web UI ホスティング・基盤ランタイム"),
        new("Avalonia UI", "MIT", "クロスプラットフォーム デスクトップ管理コンソール UI"),
        new("CommunityToolkit.Mvvm", "MIT", "デスクトップ UI の MVVM バインディング・コマンド基盤"),
        new("Entity Framework Core / Microsoft.Data.Sqlite / Npgsql", "MIT / PostgreSQL", "SQLite WAL / PostgreSQL データ永続化層"),
        new("Fido2 / Fido2.AspNet (Fido2NetLib)", "MIT", "WebAuthn / FIDO2 パスキーチャレンジ検証"),
        new("FluentValidation / QRCoder / BouncyCastle.Cryptography", "Apache-2.0 / MIT", "入力検証・TOTP QR 生成・X.509/TLS 暗号処理"),
        new("Rust / Tokio / Rustls / Tonic (Protobuf / gRPC)", "MIT / Apache-2.0", "高速非同期 FTP/FTPS データプレーンエンジン & IPC"),
    ];

    /// <summary>Desktop 管理アプリのビルドバージョン文字列を取得します。</summary>
    public string DesktopAppVersion { get; } = ResolveDesktopAppVersion();

    [ObservableProperty]
    private string _systemProductName = "JinraiFTPD";

    [ObservableProperty]
    private string _systemHostVersion = "-";

    [ObservableProperty]
    private string _systemEngineVersion = "-";

    [ObservableProperty]
    private string _systemDotnetRuntime = "-";

    [ObservableProperty]
    private string _systemOsDescription = "-";

    [ObservableProperty]
    private string _systemDataDirectory = "-";

    [ObservableProperty]
    private string _systemServerStartedAtDisplay = "-";

    [ObservableProperty]
    private string _helpCopyFeedbackMessage = string.Empty;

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
    /// [OnSelectedAclPrincipalChanged] 選択されたACLプリンシパルに応じて種別とIDテキストを更新します。
    /// </summary>
    /// <param name="value">選択されたプリンシパル候補（未選択時は null）。</param>
    /// <remarks>
    /// 注意点：value が null の場合は何もしません。
    /// </remarks>
    partial void OnSelectedAclPrincipalChanged(AclPrincipalOption? value)
    {
        if (value is not null)
        {
            AclPrincipalType = value.PrincipalType;
            AclPrincipalIdText = value.PrincipalId.ToString("D");
        }
    }

    /// <summary>
    /// [OnSelectedMountPathChanged] 選択されたマウントパスをACLマトリクスへ反映します。
    /// </summary>
    /// <param name="value">選択された仮想パス文字列。</param>
    /// <remarks>
    /// 注意点：空白または null の場合は反映しません。
    /// </remarks>
    partial void OnSelectedMountPathChanged(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            AclMatrix.SelectedVirtualPath = value;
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
        UpdateDisplayTimeZonePreview();
        _auditDateUserModified = false;
        InitializeDefaultAuditDateRange();
        RefreshNavigationItems();
        NavigateToScreenId("SCR-010");
        _ = LoadDisplayTimeZonePreferenceAsync();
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
            _ => screenId is "SCR-010" or "SCR-020" or "SCR-030" or "SCR-032" or "SCR-040" or "SCR-042" or "SCR-043" or "SCR-050",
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
            ? "サーバーとの接続が切断されました。再接続を待機しています…"
            : $"サーバーとの接続が切断されました。原因: {reason}。再接続を待機しています…";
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
        CurrentUsername = "未ログイン";
        CurrentRole = "Guest";
        ResetMaintenanceUiOnLogout();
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
        _healthPollingCts?.Cancel();
        _healthPollingCts?.Dispose();
        _healthPollingCts = null;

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
        BootstrapRegisteredPasskeys.Clear();
        BootstrapPasskeyStatus = string.Empty;
        BootstrapPasskeyNotice = string.Empty;
        BootstrapPasskeyDeviceName = string.Empty;
        CanRegisterBootstrapPasskey = false;
        OnPropertyChanged(nameof(SetupStep1NextButtonText));
        IsMfaRequired = false;
        HasPasskeys = false;
        CanUseDesktopPasskey = false;
        PasskeyNoticeMessage = string.Empty;
        PendingMfaToken = null;
        CurrentUsername = "未ログイン";
        CurrentRole = "Guest";
        ResetMaintenanceUiOnLogout();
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
        OperationFeedback = "ログアウトしました。";
    }

    /// <summary>
    /// [CheckBootstrapAndNavigateAsync] サーバーの初期化状態を確認し、状態に応じた初期画面へ遷移します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：通信失敗時は未接続状態へ遷移し、エラーメッセージをフィードバックへ設定します。
    /// </remarks>
    public async Task CheckBootstrapAndNavigateAsync(CancellationToken ct = default)
    {
        try
        {
            bool? initialized = await _apiClient.GetBootstrapStatusAsync(ct);
            if (initialized == false)
            {
                RecordConnectedServerHistory(ConnectedServerUrl);
                IsServerConnected = true;
                IsConnectionLost = false;
                IsInitialized = false;
                IsAuthenticated = false;
                RefreshNavigationItems();
                TryPresetLocalBootstrapToken();
                NavigateToScreenId("SCR-002");
                ApplyHealthDisplay(true, true);
                OperationFeedback = "未初期化のため SCR-002 初回ブートストラップへ遷移しました。";
                UpdateHealthPollingLoop();
            }
            else if (initialized == true)
            {
                RecordConnectedServerHistory(ConnectedServerUrl);
                IsServerConnected = true;
                IsConnectionLost = false;
                IsInitialized = true;
                RefreshNavigationItems();
                ApplyHealthDisplay(true, true);
                if (!IsAuthenticated)
                {
                    NavigateToScreenId("SCR-003");
                }
                UpdateHealthPollingLoop();
            }
            else
            {
                IsServerConnected = false;
                IsConnectionLost = false;
                IsAuthenticated = false;
                UpdateDashboardPollingLoop();
                UpdateHealthPollingLoop();
                RefreshNavigationItems();
                NavigateToScreenId("SCR-001");
                ApplyHealthDisplay(false, false);
                OperationFeedback = "サーバー状態の取得に失敗しました。接続先を確認してください。";
            }
        }
        catch (Exception ex)
        {
            IsServerConnected = false;
            IsConnectionLost = false;
            IsAuthenticated = false;
            UpdateDashboardPollingLoop();
            UpdateHealthPollingLoop();
            RefreshNavigationItems();
            NavigateToScreenId("SCR-001");
            ApplyHealthDisplay(false, false);
            OperationFeedback = $"サーバー未接続: {ex.Message}";
        }
    }

    /// <summary>
    /// [TryPresetLocalBootstrapToken] ローカルに配置された bootstrap.token ファイルから初回トークンの自動読み込みを試みます。
    /// </summary>
    /// <remarks>
    /// 注意点：既に入力がある場合は上書きせず、読み取り権限エラー等は無視します。
    /// </remarks>
    private void TryPresetLocalBootstrapToken()
    {
        if (!string.IsNullOrWhiteSpace(BootstrapTokenInput))
        {
            return;
        }

        string[] candidates =
        [
            Path.Combine(Directory.GetCurrentDirectory(), "data", "bootstrap.token"),
            Path.Combine(AppContext.BaseDirectory, "data", "bootstrap.token"),
        ];

        foreach (string path in candidates)
        {
            try
            {
                if (File.Exists(path))
                {
                    BootstrapTokenInput = File.ReadAllText(path).Trim();
                    return;
                }
            }
            catch
            {
                // Ignore read failure if permission restricted
            }
        }
    }

    /// <summary>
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
    }

    // ========================================================================
    // SCR-044 Backup & Restore (SuperAdmin only)
    // ========================================================================

    private static readonly (string Key, string Label)[] AllBackupCategoryMetadata =
    [
        ("serverSettings", "サーバー設定"),
        ("ftpUsersAndGroups", "FTPユーザー & グループ"),
        ("vfsAndAcl", "VFS & マウント・ACL"),
        ("tlsCertificates", "TLS 証明書"),
        ("adminAccounts", "管理者アカウント"),
    ];

    private DesktopBackupPreview? _lastBackupPreview;

    [ObservableProperty] private bool _isBackupExportAllMode = true;
    [ObservableProperty] private bool _isBackupExportCustomMode;
    [ObservableProperty] private bool _backupExportServerSettings = true;
    [ObservableProperty] private bool _backupExportFtpUsersAndGroups = true;
    [ObservableProperty] private bool _backupExportVfsAndAcl = true;
    [ObservableProperty] private bool _backupExportTlsCertificates = true;
    [ObservableProperty] private bool _backupExportAdminAccounts = true;
    [ObservableProperty] private string _backupExportPassphrase = string.Empty;
    [ObservableProperty] private string _backupExportPassphraseConfirm = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupExportError))]
    private string _backupExportErrorMessage = string.Empty;

    /// <summary>SCR-044 バックアップ作成タブの赤枠エラー表示有無を取得します。</summary>
    public bool HasBackupExportError => !string.IsNullOrWhiteSpace(BackupExportErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupExportFeedback))]
    private string _backupExportFeedbackMessage = string.Empty;

    /// <summary>SCR-044 バックアップ作成タブの成功通知表示有無を取得します。</summary>
    public bool HasBackupExportFeedback => !string.IsNullOrWhiteSpace(BackupExportFeedbackMessage);

    [ObservableProperty] private string _backupRestoreFileName = string.Empty;
    [ObservableProperty] private string _backupRestoreFileContent = string.Empty;
    [ObservableProperty] private string _backupRestorePassphrase = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupRestoreError))]
    private string _backupRestoreErrorMessage = string.Empty;

    /// <summary>SCR-044 リストアタブの赤枠エラー表示有無を取得します。</summary>
    public bool HasBackupRestoreError => !string.IsNullOrWhiteSpace(BackupRestoreErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupRestoreFeedback))]
    private string _backupRestoreFeedbackMessage = string.Empty;

    /// <summary>SCR-044 リストアタブの成功通知表示有無を取得します。</summary>
    public bool HasBackupRestoreFeedback => !string.IsNullOrWhiteSpace(BackupRestoreFeedbackMessage);

    [ObservableProperty] private bool _hasBackupPreview;
    [ObservableProperty] private string _backupPreviewCreatedAtDisplay = "-";
    [ObservableProperty] private string _backupPreviewAppVersion = "-";
    [ObservableProperty] private string _backupPreviewFormatVersion = "-";
    public ObservableCollection<DesktopBackupCategorySummary> BackupPreviewSummaries { get; } = [];

    [ObservableProperty] private bool _isBackupRestoreAllMode = true;
    [ObservableProperty] private bool _isBackupRestoreCustomMode;
    [ObservableProperty] private bool _backupRestoreServerSettings;
    [ObservableProperty] private bool _backupRestoreFtpUsersAndGroups;
    [ObservableProperty] private bool _backupRestoreVfsAndAcl;
    [ObservableProperty] private bool _backupRestoreTlsCertificates;
    [ObservableProperty] private bool _backupRestoreAdminAccounts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectBackupRestoreServerSettings))]
    private bool _hasPreviewServerSettings;
    public bool CanSelectBackupRestoreServerSettings => HasPreviewServerSettings && IsBackupRestoreCustomMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectBackupRestoreFtpUsersAndGroups))]
    private bool _hasPreviewFtpUsersAndGroups;
    public bool CanSelectBackupRestoreFtpUsersAndGroups => HasPreviewFtpUsersAndGroups && IsBackupRestoreCustomMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectBackupRestoreVfsAndAcl))]
    private bool _hasPreviewVfsAndAcl;
    public bool CanSelectBackupRestoreVfsAndAcl => HasPreviewVfsAndAcl && IsBackupRestoreCustomMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectBackupRestoreTlsCertificates))]
    private bool _hasPreviewTlsCertificates;
    public bool CanSelectBackupRestoreTlsCertificates => HasPreviewTlsCertificates && IsBackupRestoreCustomMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSelectBackupRestoreAdminAccounts))]
    private bool _hasPreviewAdminAccounts;
    public bool CanSelectBackupRestoreAdminAccounts => HasPreviewAdminAccounts && IsBackupRestoreCustomMode;

    [ObservableProperty] private bool _isBackupRestoreConfirmVisible;
    [ObservableProperty] private string _backupRestoreConfirmMessage = string.Empty;

    partial void OnIsBackupExportAllModeChanged(bool value)
    {
        if (value)
        {
            IsBackupExportCustomMode = false;
            BackupExportServerSettings = true;
            BackupExportFtpUsersAndGroups = true;
            BackupExportVfsAndAcl = true;
            BackupExportTlsCertificates = true;
            BackupExportAdminAccounts = true;
        }
    }

    partial void OnIsBackupExportCustomModeChanged(bool value)
    {
        if (value)
        {
            IsBackupExportAllMode = false;
        }
    }

    partial void OnIsBackupRestoreAllModeChanged(bool value)
    {
        if (value)
        {
            IsBackupRestoreCustomMode = false;
            BackupRestoreServerSettings = HasPreviewServerSettings;
            BackupRestoreFtpUsersAndGroups = HasPreviewFtpUsersAndGroups;
            BackupRestoreVfsAndAcl = HasPreviewVfsAndAcl;
            BackupRestoreTlsCertificates = HasPreviewTlsCertificates;
            BackupRestoreAdminAccounts = HasPreviewAdminAccounts;
        }
        NotifyRestoreCategorySelectionEnabledChanged();
    }

    partial void OnIsBackupRestoreCustomModeChanged(bool value)
    {
        if (value)
        {
            IsBackupRestoreAllMode = false;
        }
        NotifyRestoreCategorySelectionEnabledChanged();
    }

    private void NotifyRestoreCategorySelectionEnabledChanged()
    {
        OnPropertyChanged(nameof(CanSelectBackupRestoreServerSettings));
        OnPropertyChanged(nameof(CanSelectBackupRestoreFtpUsersAndGroups));
        OnPropertyChanged(nameof(CanSelectBackupRestoreVfsAndAcl));
        OnPropertyChanged(nameof(CanSelectBackupRestoreTlsCertificates));
        OnPropertyChanged(nameof(CanSelectBackupRestoreAdminAccounts));
    }

    // SCR-044 タブ切替および自動バックアップ管理コマンドは MainWindowViewModel.AutoBackup.cs へ定義

    /// <summary>
    /// [ExportBackupAsync] 選択カテゴリとパスフレーズを検証し、暗号化 .jfbak を API 経由で生成・保存します。
    /// </summary>
    [RelayCommand]
    public Task ExportBackupAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        BackupExportErrorMessage = string.Empty;
        BackupExportFeedbackMessage = string.Empty;

        string mode = IsBackupExportAllMode ? "all" : "custom";
        List<string> selected = CollectSelectedBackupExportCategories();
        var errors = new List<string>();
        if (!IsBackupExportAllMode && selected.Count == 0)
        {
            errors.Add("対象カテゴリを 1 つ以上選択してください。");
        }
        if (string.IsNullOrWhiteSpace(BackupExportPassphrase))
        {
            errors.Add("暗号化パスフレーズを入力してください。");
        }
        else if (BackupExportPassphrase.Length < 12)
        {
            errors.Add("パスフレーズは 12 文字以上で入力してください。");
        }
        if (!string.IsNullOrEmpty(BackupExportPassphrase)
            && !string.Equals(BackupExportPassphrase, BackupExportPassphraseConfirm, StringComparison.Ordinal))
        {
            errors.Add("確認用パスフレーズが一致しません。");
        }

        if (errors.Count > 0)
        {
            BackupExportErrorMessage = FormatBulletLines(errors);
            OperationFeedback = errors[0];
            return;
        }

        DesktopBackupExportResult? result = await _apiClient.ExportBackupAsync(
            mode,
            IsBackupExportAllMode ? AllBackupCategoryMetadata.Select(m => m.Key).ToArray() : selected,
            BackupExportPassphrase,
            BackupExportPassphraseConfirm,
            ct);

        if (result is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "暗号化バックアップの作成に失敗しました。"];
            BackupExportErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        if (SaveBackupFileAsync is not null)
        {
            bool saved = await SaveBackupFileAsync(result.FileName, result.ContentUtf8);
            if (!saved)
            {
                BackupExportFeedbackMessage = "保存がキャンセルされました。";
                return;
            }
        }

        BackupExportPassphrase = string.Empty;
        BackupExportPassphraseConfirm = string.Empty;
        string msg = $"暗号化バックアップを作成しました({result.FileName})";
        BackupExportFeedbackMessage = msg;
        OperationFeedback = msg;
    });

    /// <summary>
    /// [PickBackupFileAsyncCommand] ファイル選択ダイアログから .jfbak バックアップを読み込みます。
    /// </summary>
    [RelayCommand]
    public Task PickBackupFileAsyncCommand(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (PickBackupFileAsync is null) return;
        (string FileName, string Content)? picked = await PickBackupFileAsync();
        if (picked is null) return;

        BackupRestoreErrorMessage = string.Empty;
        BackupRestoreFeedbackMessage = string.Empty;
        BackupRestoreSourceServerFileName = string.Empty;
        BackupRestoreUseStoredPassphrase = false;
        BackupRestoreFileName = picked.Value.FileName;
        BackupRestoreFileContent = picked.Value.Content;
        HasBackupPreview = false;
        _lastBackupPreview = null;
        BackupPreviewSummaries.Clear();
        IsBackupRestoreConfirmVisible = false;
        await Task.CompletedTask;
    });

    /// <summary>
    /// [PreviewBackupAsync] 選択された .jfbak と復号パスフレーズでプレビュー API を呼び出し結果を表示します。
    /// </summary>
    [RelayCommand]
    public Task PreviewBackupAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        BackupRestoreErrorMessage = string.Empty;
        BackupRestoreFeedbackMessage = string.Empty;
        IsBackupRestoreConfirmVisible = false;

        var errors = new List<string>();
        if (!IsBackupRestoreFromServerFile && string.IsNullOrWhiteSpace(BackupRestoreFileContent))
        {
            errors.Add("バックアップファイル(.jfbak)を選択してください。");
        }
        if (!(IsBackupRestoreFromServerFile && BackupRestoreUseStoredPassphrase) && string.IsNullOrEmpty(BackupRestorePassphrase))
        {
            errors.Add("復号パスフレーズを入力してください。");
        }

        if (errors.Count > 0)
        {
            BackupRestoreErrorMessage = FormatBulletLines(errors);
            OperationFeedback = errors[0];
            return;
        }

        DesktopBackupPreview? preview = IsBackupRestoreFromServerFile
            ? await _apiClient.PreviewServerBackupFileAsync(
                BackupRestoreSourceServerFileName,
                BackupRestoreUseStoredPassphrase ? null : BackupRestorePassphrase,
                BackupRestoreUseStoredPassphrase,
                ct)
            : await _apiClient.PreviewBackupAsync(
                BackupRestoreFileContent,
                BackupRestorePassphrase,
                ct);
        if (preview is null)
        {
            HasBackupPreview = false;
            _lastBackupPreview = null;
            BackupPreviewSummaries.Clear();
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "バックアップのプレビューに失敗しました。"];
            BackupRestoreErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        _lastBackupPreview = preview;
        RefreshBackupPreviewTimestamp();
        BackupPreviewAppVersion = string.IsNullOrWhiteSpace(preview.AppVersion) ? "-" : preview.AppVersion;
        BackupPreviewFormatVersion = $"v{preview.FormatVersion}";
        BackupPreviewSummaries.Clear();
        foreach (DesktopBackupCategorySummary item in preview.Categories)
        {
            BackupPreviewSummaries.Add(item);
        }

        var keys = preview.Categories.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        HasPreviewServerSettings = keys.Contains("serverSettings");
        HasPreviewFtpUsersAndGroups = keys.Contains("ftpUsersAndGroups");
        HasPreviewVfsAndAcl = keys.Contains("vfsAndAcl");
        HasPreviewTlsCertificates = keys.Contains("tlsCertificates");
        HasPreviewAdminAccounts = keys.Contains("adminAccounts");

        IsBackupRestoreAllMode = true;
        BackupRestoreServerSettings = HasPreviewServerSettings;
        BackupRestoreFtpUsersAndGroups = HasPreviewFtpUsersAndGroups;
        BackupRestoreVfsAndAcl = HasPreviewVfsAndAcl;
        BackupRestoreTlsCertificates = HasPreviewTlsCertificates;
        BackupRestoreAdminAccounts = HasPreviewAdminAccounts;
        NotifyRestoreCategorySelectionEnabledChanged();
        HasBackupPreview = true;
    });

    /// <summary>
    /// [RequestRestoreBackup] 選択カテゴリを検証し、リストア実行前の確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestRestoreBackup()
    {
        BackupRestoreErrorMessage = string.Empty;
        BackupRestoreFeedbackMessage = string.Empty;
        if (!HasBackupPreview)
        {
            BackupRestoreErrorMessage = FormatBulletLines(["先に「内容を確認(プレビュー)」を実行してください。"]);
            return;
        }

        List<string> keys = CollectSelectedBackupRestoreCategories();
        if (keys.Count == 0)
        {
            BackupRestoreErrorMessage = FormatBulletLines(["リストアするカテゴリを 1 つ以上選択してください。"]);
            return;
        }

        string names = string.Join(
            " / ",
            AllBackupCategoryMetadata.Where(m => keys.Contains(m.Key, StringComparer.Ordinal)).Select(m => m.Label));
        string msg = $"選択したカテゴリ({names})をバックアップの内容で上書きリストアしますか？実行前に現在の設定はサーバー側へ自動退避されます。";
        if (keys.Contains("adminAccounts", StringComparer.Ordinal))
        {
            msg += " なお、管理者アカウントが含まれるため、現在ログイン中のセッションが切れて再ログインが必要になる場合があります。";
        }

        BackupRestoreConfirmMessage = msg;
        IsBackupRestoreConfirmVisible = true;
    }

    /// <summary>
    /// [CancelRestoreBackup] リストア実行前の確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelRestoreBackup() => IsBackupRestoreConfirmVisible = false;

    /// <summary>
    /// [ConfirmRestoreBackupAsync] リストア API を実行し、事前自動退避と設定再反映結果を表示します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmRestoreBackupAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        BackupRestoreErrorMessage = string.Empty;
        BackupRestoreFeedbackMessage = string.Empty;

        string mode = IsBackupRestoreAllMode ? "all" : "custom";
        List<string> keys = CollectSelectedBackupRestoreCategories();
        DesktopBackupRestoreResult? res = IsBackupRestoreFromServerFile
            ? await _apiClient.RestoreServerBackupFileAsync(
                BackupRestoreSourceServerFileName,
                BackupRestoreUseStoredPassphrase ? null : BackupRestorePassphrase,
                BackupRestoreUseStoredPassphrase,
                mode,
                keys,
                ct)
            : await _apiClient.RestoreBackupAsync(
                BackupRestoreFileContent,
                BackupRestorePassphrase,
                mode,
                keys,
                ct);
        IsBackupRestoreConfirmVisible = false;

        if (res is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "リストアの実行に失敗しました。"];
            BackupRestoreErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        string notices = res.Notices is { Count: > 0 } ? string.Join(" / ", res.Notices) : string.Empty;
        string summary = string.IsNullOrEmpty(notices) ? res.Message : $"{res.Message} - {notices}";
        BackupRestoreFeedbackMessage = summary;
        OperationFeedback = res.Message;

        await LoadBackupFilesInternalAsync(1, ct);
        if (res.RestoredCategories.Contains("serverSettings", StringComparer.Ordinal))
        {
            await LoadDisplayTimeZonePreferenceAsync();
            DesktopAutoBackupSettings? latestAuto = await _apiClient.GetAutoBackupSettingsAsync(ct);
            if (latestAuto is not null)
            {
                ApplyAutoBackupSettingsToUi(latestAuto);
            }
        }
    });

    private List<string> CollectSelectedBackupExportCategories()
    {
        var list = new List<string>(5);
        if (BackupExportServerSettings) list.Add("serverSettings");
        if (BackupExportFtpUsersAndGroups) list.Add("ftpUsersAndGroups");
        if (BackupExportVfsAndAcl) list.Add("vfsAndAcl");
        if (BackupExportTlsCertificates) list.Add("tlsCertificates");
        if (BackupExportAdminAccounts) list.Add("adminAccounts");
        return list;
    }

    private List<string> CollectSelectedBackupRestoreCategories()
    {
        if (IsBackupRestoreAllMode)
        {
            var all = new List<string>(5);
            if (HasPreviewServerSettings) all.Add("serverSettings");
            if (HasPreviewFtpUsersAndGroups) all.Add("ftpUsersAndGroups");
            if (HasPreviewVfsAndAcl) all.Add("vfsAndAcl");
            if (HasPreviewTlsCertificates) all.Add("tlsCertificates");
            if (HasPreviewAdminAccounts) all.Add("adminAccounts");
            return all;
        }

        var list = new List<string>(5);
        if (HasPreviewServerSettings && BackupRestoreServerSettings) list.Add("serverSettings");
        if (HasPreviewFtpUsersAndGroups && BackupRestoreFtpUsersAndGroups) list.Add("ftpUsersAndGroups");
        if (HasPreviewVfsAndAcl && BackupRestoreVfsAndAcl) list.Add("vfsAndAcl");
        if (HasPreviewTlsCertificates && BackupRestoreTlsCertificates) list.Add("tlsCertificates");
        if (HasPreviewAdminAccounts && BackupRestoreAdminAccounts) list.Add("adminAccounts");
        return list;
    }

    private void RefreshBackupPreviewTimestamp()
    {
        if (_lastBackupPreview is null)
        {
            BackupPreviewCreatedAtDisplay = "-";
            return;
        }

        BackupPreviewCreatedAtDisplay = FormatUiDateTime(_lastBackupPreview.CreatedAtUtc, "yyyy/MM/dd HH:mm:ss");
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
                    NewProfileUrl = DesktopSettingsStore.DefaultServerUrl;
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
    /// [BootstrapAsync] 初回スーパー管理者登録とTOTP・リカバリーコード生成を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：成功時は QR コードビットマップとシークレットをプロパティへ設定します。
    /// </remarks>
    [RelayCommand]
    public Task BootstrapAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopBootstrapResult res = await _apiClient.BootstrapAsync(BootstrapTokenInput, BootstrapUsername, BootstrapPassword, ct);
        if (res.Success)
        {
            BootstrapTotpSecret = res.TotpSecretBase32 ?? string.Empty;
            BootstrapOtpauthUri = res.OtpauthUri ?? string.Empty;
            BootstrapRecoveryCodesText = string.Join(Environment.NewLine, res.RecoveryCodes);
            BootstrapQrCodeBitmap = DecodeQrDataUrl(res.QrCodeDataUrl);
            IsStep1Authenticated = false;
            BootstrapRegisteredPasskeys.Clear();
            BootstrapPasskeyStatus = string.Empty;
            BootstrapPasskeyNotice = string.Empty;
            OnPropertyChanged(nameof(SetupStep1NextButtonText));
            IsBootstrapCompleted = true;
            OperationFeedback = "Step 1 完了。認証アプリで QR コードを登録し、6桁コードで疎通確認してください。";
        }
        else
        {
            OperationFeedback = res.ErrorMessage ?? "Bootstrap failed.";
        }
    });

    /// <summary>
    /// [DecodeQrDataUrl] PNGデータURL形式の文字列からAvalonia用Bitmapを生成します。
    /// </summary>
    /// <param name="dataUrl">Base64エンコードされたQRコードデータURL。</param>
    /// <returns>デコードされた Bitmap、または入力が空の場合は null。</returns>
    /// <remarks>
    /// 注意点：不正なBase64文字列の場合は FormatException が発生する可能性があります。
    /// </remarks>
    private static Bitmap? DecodeQrDataUrl(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl))
        {
            return null;
        }

        const string prefix = "data:image/png;base64,";
        string base64 = dataUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? dataUrl[prefix.Length..]
            : dataUrl;

        byte[] pngBytes = Convert.FromBase64String(base64);
        using var ms = new MemoryStream(pngBytes);
        return new Bitmap(ms);
    }

    /// <summary>
    /// [VerifyBootstrapMfaAndLoginAsync] ブートストラップ後のTOTPコードを検証して認証セッションを確立し、Step 1 内の任意パスキー登録パネルを表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：検証成功後は Step 2 へ自動遷移せず Step 1 に留まり、パスワードおよび一時入力コードをクリアします。すでに検証済みの場合は冪等に状態を再表示します。
    /// </remarks>
    [RelayCommand]
    public Task VerifyBootstrapMfaAndLoginAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (IsStep1Authenticated)
        {
            UpdateBootstrapPasskeyAvailability();
            await LoadBootstrapPasskeysInternalAsync(ct);
            return;
        }

        if (string.IsNullOrWhiteSpace(BootstrapVerifyTotpCode))
        {
            OperationFeedback = "認証アプリに表示された 6 桁の TOTP コードを入力してください。";
            return;
        }

        AuthSessionResult loginRes = await _apiClient.LoginAsync(BootstrapUsername, BootstrapPassword, ct);
        if (!loginRes.Success)
        {
            OperationFeedback = loginRes.ErrorMessage ?? "ログイン検証に失敗しました。";
            return;
        }

        if (loginRes.RequiresMfa)
        {
            if (string.IsNullOrEmpty(loginRes.MfaToken))
            {
                OperationFeedback = "MFA トークンが取得できませんでした。";
                return;
            }

            AuthSessionResult totpRes = await _apiClient.VerifyTotpAsync(loginRes.MfaToken, BootstrapVerifyTotpCode.Trim(), ct);
            if (!totpRes.Success)
            {
                OperationFeedback = totpRes.ErrorMessage ?? "6 桁 TOTP コードの検証に失敗しました。コードを確認して再試行してください。";
                return;
            }

            CurrentUsername = totpRes.Username ?? BootstrapUsername;
            CurrentRole = totpRes.Role ?? "SuperAdmin";
        }
        else
        {
            CurrentUsername = loginRes.Username ?? BootstrapUsername;
            CurrentRole = loginRes.Role ?? "SuperAdmin";
        }

        BootstrapPassword = string.Empty;
        BootstrapVerifyTotpCode = string.Empty;
        IsStep1Authenticated = true;
        UpdateBootstrapPasskeyAvailability();
        await LoadBootstrapPasskeysInternalAsync(ct);
        OperationFeedback = "TOTP 認証の設定が完了しました。必要に応じてパスキーを登録するか、次へ進んでください。";
    });

    /// <summary>
    /// [RegisterBootstrapPasskeyAsync] SCR-002 Step 1 内で認証済みセッションを使用して Windows Hello / セキュリティキーのパスキーを登録します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task RegisterBootstrapPasskeyAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!IsStep1Authenticated)
        {
            BootstrapPasskeyStatus = "先に 6 桁の TOTP コードで MFA 検証を完了してください。";
            OperationFeedback = BootstrapPasskeyStatus;
            return;
        }

        UpdateBootstrapPasskeyAvailability();
        if (!WindowsWebAuthnService.TryResolveOrigin(ConnectedServerUrl, out string origin, out bool isIpHost) || string.IsNullOrEmpty(origin) || isIpHost)
        {
            BootstrapPasskeyStatus = "パスキー登録は https://localhost:8443/ またはドメイン名で接続している場合のみ利用可能です。";
            OperationFeedback = BootstrapPasskeyStatus;
            return;
        }

        if (!WindowsWebAuthnService.IsSupported)
        {
            BootstrapPasskeyStatus = "パスキーはセットアップ完了後、Web 管理 UI(https://localhost:8443/)から登録できます。";
            OperationFeedback = BootstrapPasskeyStatus;
            return;
        }

        string deviceName = string.IsNullOrWhiteSpace(BootstrapPasskeyDeviceName)
            ? "管理者PC (Windows Hello)"
            : BootstrapPasskeyDeviceName.Trim();

        BootstrapPasskeyStatus = "パスキー登録オプションを取得しています...";
        DesktopPasskeyOptionsResult optRes = await _apiClient.BeginPasskeyRegistrationAsync(deviceName, ct);
        if (!optRes.Success || optRes.ChallengeId is null || !optRes.Options.HasValue)
        {
            BootstrapPasskeyStatus = optRes.ErrorMessage ?? "パスキー登録オプションの取得に失敗しました。";
            OperationFeedback = BootstrapPasskeyStatus;
            return;
        }

        BootstrapPasskeyStatus = "Windows Hello / セキュリティキーでの承認をお待ちしています...";
        IntPtr hwnd = GetWindowHandle?.Invoke() ?? IntPtr.Zero;
        WindowsWebAuthnResult attRes = await WindowsWebAuthnService.MakeCredentialAsync(hwnd, optRes.Options.Value, origin, ct);
        if (!attRes.Success || !attRes.Payload.HasValue)
        {
            BootstrapPasskeyStatus = attRes.ErrorMessage ?? "パスキー登録に失敗しました。";
            OperationFeedback = BootstrapPasskeyStatus;
            return;
        }

        DesktopPasskeyCredential? saved = await _apiClient.CompletePasskeyRegistrationAsync(
            optRes.ChallengeId,
            deviceName,
            attRes.Payload.Value,
            ct);

        if (saved is null)
        {
            BootstrapPasskeyStatus = _apiClient.LastErrorMessage ?? "パスキーのサーバー保存に失敗しました。";
            OperationFeedback = BootstrapPasskeyStatus;
            return;
        }

        BootstrapPasskeyDeviceName = string.Empty;
        await LoadBootstrapPasskeysInternalAsync(ct);
        BootstrapPasskeyStatus = $"✓ パスキー「{saved.DeviceName}」を登録しました。予備キーの追加登録も可能です。";
        OperationFeedback = BootstrapPasskeyStatus;
    });

    /// <summary>
    /// [UpdateBootstrapPasskeyAvailability] 初回セットアップ Step 1 における Desktop ネイティブパスキー登録可否と案内メッセージを更新します。
    /// </summary>
    private void UpdateBootstrapPasskeyAvailability()
    {
        if (!WindowsWebAuthnService.IsSupported)
        {
            CanRegisterBootstrapPasskey = false;
            BootstrapPasskeyNotice = "パスキーはセットアップ完了後、Web 管理 UI(https://localhost:8443/)から登録できます。";
            return;
        }

        if (!WindowsWebAuthnService.TryResolveOrigin(ConnectedServerUrl, out string origin, out bool isIpHost) || string.IsNullOrEmpty(origin) || isIpHost)
        {
            CanRegisterBootstrapPasskey = false;
            BootstrapPasskeyNotice = "パスキー登録は https://localhost:8443/ またはドメイン名で接続している場合のみ利用可能です。スキップして次へ進むか、セットアップ完了後に Web 管理 UI(https://localhost:8443/)から登録できます。";
            return;
        }

        CanRegisterBootstrapPasskey = true;
        BootstrapPasskeyNotice = string.Empty;
    }

    /// <summary>
    /// [LoadBootstrapPasskeysInternalAsync] Step 1 認証済みセッションに登録されているパスキー一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    private async Task LoadBootstrapPasskeysInternalAsync(CancellationToken ct)
    {
        if (!IsStep1Authenticated)
        {
            return;
        }

        IReadOnlyList<DesktopPasskeyCredential> items = await _apiClient.GetPasskeysAsync(ct);
        BootstrapRegisteredPasskeys.Clear();
        foreach (DesktopPasskeyCredential item in items)
        {
            BootstrapRegisteredPasskeys.Add(item);
        }

        OnPropertyChanged(nameof(SetupStep1NextButtonText));
    }

    /// <summary>
    /// [SetupGoBack] 初期セットアップウィザードのステップを1つ戻します。Step 1 へ戻る場合は検証済み状態と登録済みパスキー表示を維持します。
    /// </summary>
    /// <remarks>
    /// 注意点：SetupStep が 1 以下の場合は変更しません。
    /// </remarks>
    [RelayCommand]
    public void SetupGoBack()
    {
        if (SetupStep > 1)
        {
            SetupStep--;
            if (SetupStep == 1 && IsStep1Authenticated)
            {
                UpdateBootstrapPasskeyAvailability();
                _ = LoadBootstrapPasskeysInternalAsync(CancellationToken.None);
            }

            OperationFeedback = $"Step {SetupStep}/6 に戻りました。";
        }
    }

    /// <summary>
    /// [SetupGoForwardFromStep1] Step 1 認証済みの場合に初期セットアップウィザードの Step 2 へ進みます。
    /// </summary>
    /// <remarks>
    /// 注意点：IsStep1Authenticated が false の場合は遷移しません。
    /// </remarks>
    [RelayCommand]
    public void SetupGoForwardFromStep1()
    {
        if (IsStep1Authenticated)
        {
            SetupStep = 2;
            OperationFeedback = "Step 2/6 へ進みました。";
        }
    }

    /// <summary>
    /// [SubmitSetupStep2Async] 初期セットアップStep 2としてFTP管理グループ・一般グループを作成または取得し、Step 3へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：同名グループが既存の場合は再利用し、グループ一覧を更新します。
    /// </remarks>
    [RelayCommand]
    public Task SubmitSetupStep2Async(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(SetupAdminGroupName) || string.IsNullOrWhiteSpace(SetupUserGroupName))
        {
            OperationFeedback = "FTP管理グループ名とFTP一般グループ名を入力してください。";
            return;
        }

        IReadOnlyList<DesktopFtpGroup> existingGroups = await _apiClient.GetGroupsAsync(ct);
        string adminName = SetupAdminGroupName.Trim();
        string userName = SetupUserGroupName.Trim();

        DesktopFtpGroup? adminGrp = existingGroups.FirstOrDefault(g => string.Equals(g.Name, adminName, StringComparison.OrdinalIgnoreCase))
            ?? await _apiClient.CreateGroupReturningAsync(adminName, "FTP Administrators", ct);
        if (adminGrp is null)
        {
            OperationFeedback = _apiClient.LastErrorMessage ?? "FTP管理グループの作成に失敗しました。";
            return;
        }

        DesktopFtpGroup? userGrp = existingGroups.FirstOrDefault(g => string.Equals(g.Name, userName, StringComparison.OrdinalIgnoreCase))
            ?? await _apiClient.CreateGroupReturningAsync(userName, "FTP Standard Users", ct);
        if (userGrp is null)
        {
            OperationFeedback = _apiClient.LastErrorMessage ?? "FTP一般グループの作成に失敗しました。";
            return;
        }

        _setupAdminGroupId = adminGrp.Id;
        IReadOnlyList<DesktopFtpGroup> groups = await _apiClient.GetGroupsAsync(ct);
        Groups.Clear();
        foreach (DesktopFtpGroup g in groups) Groups.Add(g);
        SetupFtpSelectedGroup = Groups.FirstOrDefault(g => g.Id == _setupAdminGroupId);
        SetupStep = 3;
        OperationFeedback = "Step 2 完了。Step 3: FTP 管理ユーザーを作成してください。";
    });

    /// <summary>
    /// [AutoGenSetupFtpPassword] 初期セットアップ用の14文字ランダムFTPパスワードを生成します。
    /// </summary>
    /// <remarks>
    /// 注意点：暗号論的乱数生成器を使用して SetupFtpPassword を上書きします。
    /// </remarks>
    [RelayCommand]
    public void AutoGenSetupFtpPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%";
        Span<char> buf = stackalloc char[14];
        for (int i = 0; i < buf.Length; i++) buf[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        SetupFtpPassword = new string(buf);
    }

    /// <summary>
    /// [SubmitSetupStep3Async] 初期セットアップStep 3として初期FTP管理ユーザーを作成または更新し、Step 4へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：パスワードは8文字以上が必須です。作成済みユーザーIDがある場合は更新を行います。
    /// </remarks>
    [RelayCommand]
    public Task SubmitSetupStep3Async(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(SetupFtpUsername) || SetupFtpPassword.Length < 8)
        {
            OperationFeedback = "FTPユーザー名と8文字以上のパスワードを入力してください。";
            return;
        }

        Guid? gid = SetupFtpSelectedGroup?.Id ?? (_setupAdminGroupId != Guid.Empty ? _setupAdminGroupId : null);
        DesktopFtpUserUpsert payload = new(
            SetupFtpUsername.Trim(),
            SetupFtpPassword,
            true,
            "/",
            0,
            gid is { } g ? [g] : null,
            string.IsNullOrWhiteSpace(SetupFtpLevel) ? "Root" : SetupFtpLevel.Trim(),
            null,
            0,
            0,
            false,
            false,
            [],
            "Initial FTP Admin");

        if (_setupFtpUserId != Guid.Empty)
        {
            bool updated = await _apiClient.UpdateUserDetailedAsync(_setupFtpUserId, payload, ct);
            if (!updated)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "FTP 管理ユーザーの更新に失敗しました。";
                return;
            }
        }
        else
        {
            DesktopFtpUser? created = await _apiClient.CreateUserDetailedAsync(payload, ct);
            if (created is null)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "FTP 管理ユーザーの作成に失敗しました。";
                return;
            }
            _setupFtpUserId = created.Id;
        }

        IReadOnlyList<DesktopFtpUser> users = await _apiClient.GetUsersAsync(ct);
        Users.Clear();
        foreach (DesktopFtpUser u in users) Users.Add(u);
        SetupOwnerUser = Users.FirstOrDefault(u => u.Id == _setupFtpUserId);
        SetupOwnerGroup = Groups.FirstOrDefault(g => g.Id == _setupAdminGroupId);
        SetupStep = 4;
        OperationFeedback = "Step 3 完了。Step 4: 仮想ルート / の物理パスを設定してください。";
    });

    /// <summary>
    /// [SubmitSetupStep4Async] 初期セットアップStep 4として仮想ルートマウントおよび初期ACLを登録し、Step 5へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：物理パス未入力時は処理を中断し、既存マウントIDがある場合は更新します。
    /// </remarks>
    [RelayCommand]
    public Task SubmitSetupStep4Async(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(SetupMountPhysicalPaths))
        {
            OperationFeedback = "物理パスを入力してください。";
            return;
        }

        string vpath = string.IsNullOrWhiteSpace(SetupMountVirtualPath) ? "/" : SetupMountVirtualPath.Trim();
        DesktopMountUpsert mountReq = new(
            vpath,
            SetupMountPhysicalPaths.Trim(),
            false,
            true,
            SetupOwnerUser?.Id,
            SetupOwnerGroup?.Id,
            BuildMask4(SetupOwnerRead, SetupOwnerWrite, SetupOwnerDelete, SetupOwnerList),
            BuildMask4(SetupGroupRead, SetupGroupWrite, SetupGroupDelete, SetupGroupList),
            BuildMask4(SetupOtherRead, SetupOtherWrite, SetupOtherDelete, SetupOtherList),
            0,
            0,
            0,
            false,
            SetupAutoCreateDir);

        if (_setupMountId != Guid.Empty)
        {
            bool updated = await _apiClient.UpdateMountDetailedAsync(_setupMountId, mountReq, ct);
            if (!updated)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "仮想ルートマウントの更新に失敗しました。";
                return;
            }
        }
        else
        {
            DesktopMount? created = await _apiClient.CreateMountDetailedAsync(mountReq, ct);
            if (created is null)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "仮想ルートマウントの登録に失敗しました。";
                return;
            }
            _setupMountId = created.Id;
        }

        if (_setupAdminGroupId != Guid.Empty)
        {
            await _apiClient.UpsertAclAsync(vpath, "Group", _setupAdminGroupId, "Allow", 63, ct);
        }

        SetupStep = 5;
        OperationFeedback = "Step 4 完了。Step 5: FTPS 証明書を設定(またはスキップ)してください。";
    });

    /// <summary>
    /// [SkipSetupStep5] FTPS証明書設定（Step 5）をスキップして Step 6 へ進みます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public void SkipSetupStep5()
    {
        SetupStep = 6;
        OperationFeedback = "Step 5 をスキップしました。Step 6: ネットワーク設定を確認してください。";
    }

    /// <summary>
    /// [SubmitSetupStep5Async] 初期セットアップStep 5としてカスタムFTPS証明書をアップロードし、Step 6へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SetupUseCustomCert が true の場合のみ証明書アップロードを実行します。
    /// </remarks>
    [RelayCommand]
    public Task SubmitSetupStep5Async(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SetupUseCustomCert)
        {
            bool ok = await _apiClient.UploadCertificateAsync(
                string.IsNullOrWhiteSpace(SetupCertName) ? "Custom FTPS Cert" : SetupCertName.Trim(),
                "Ftps",
                SetupCertPem,
                SetupCertKeyPem,
                ct,
                string.IsNullOrWhiteSpace(SetupCertPfxBase64) ? null : SetupCertPfxBase64.Trim(),
                string.IsNullOrWhiteSpace(SetupCertPfxPassword) ? null : SetupCertPfxPassword);
            if (!ok)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "証明書のインポートに失敗しました。";
                return;
            }
        }

        SetupStep = 6;
        OperationFeedback = "Step 5 完了。Step 6: ネットワーク設定を確認してください。";
    });

    /// <summary>
    /// [FinishSetupWizardAsync] ネットワーク設定を保存して初期セットアップウィザードを完了します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：完了後は認証済みセッションを適用しダッシュボードへ遷移します。
    /// </remarks>
    [RelayCommand]
    public Task FinishSetupWizardAsync(CancellationToken ct = default) => CompleteSetupStep6Async(skipSettings: false, ct);

    /// <summary>
    /// [SkipSetupStep6Async] ネットワーク設定の保存をスキップして初期セットアップウィザードを完了します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public Task SkipSetupStep6Async(CancellationToken ct = default) => CompleteSetupStep6Async(skipSettings: true, ct);

    /// <summary>
    /// [CompleteSetupStep6Async] 初期セットアップStep 6の保存またはスキップ処理を実行し、管理ダッシュボードへ移行します。
    /// </summary>
    /// <param name="skipSettings">サーバー設定の更新をスキップする場合は true。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：設定保存に失敗した場合は完了遷移を行わずエラーメッセージを表示します。
    /// </remarks>
    private Task CompleteSetupStep6Async(bool skipSettings, CancellationToken ct) => RunSafeAsync(async () =>
    {
        if (!skipSettings)
        {
            DesktopServerSettings? cur = await _apiClient.GetSettingsAsync(ct);
            bool ok = await _apiClient.UpdateSettingsAsync(
                SetupFtpPort,
                cur?.ImplicitFtpsPort ?? 990,
                cur?.ManagementHttpsPort ?? 8443,
                SetupPasvMin,
                SetupPasvMax,
                false,
                true,
                SetupMaxConnections,
                cur?.MaxConnectionsPerIp ?? 50,
                ct,
                string.IsNullOrWhiteSpace(SetupPasvExternalIp) ? null : SetupPasvExternalIp.Trim(),
                SetupIdleTimeoutSeconds);
            if (!ok)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "サーバー設定の保存に失敗しました。";
                return;
            }
        }

        SetupSummaryBanner = $"初期セットアップ完了: 接続先ポート {SetupFtpPort} / FTP管理ユーザー {SetupFtpUsername} / 仮想ルート {SetupMountVirtualPath} 物理パス {SetupMountPhysicalPaths}";
        ApplyAuthenticatedSession(CurrentUsername, CurrentRole);
        OperationFeedback = SetupSummaryBanner;
        await RefreshDashboardAsync(ct);
    });

    /// <summary>
    /// [CopyBootstrapSecretAsync] 生成されたTOTPシークレットをクリップボードへコピーします。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：CopyToClipboardAsync デリゲートが未設定またはシークレットが空の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public async Task CopyBootstrapSecretAsync()
    {
        if (string.IsNullOrWhiteSpace(BootstrapTotpSecret) || CopyToClipboardAsync is null)
        {
            return;
        }

        await CopyToClipboardAsync(BootstrapTotpSecret);
        OperationFeedback = "TOTP シークレット(Base32)をクリップボードにコピーしました。";
    }

    /// <summary>
    /// [CopyRecoveryCodesAsync] 生成されたリカバリーコードをクリップボードへコピーします。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：CopyToClipboardAsync デリゲートが未設定またはコードが空の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public async Task CopyRecoveryCodesAsync()
    {
        if (string.IsNullOrWhiteSpace(BootstrapRecoveryCodesText) || CopyToClipboardAsync is null)
        {
            return;
        }

        await CopyToClipboardAsync(BootstrapRecoveryCodesText);
        OperationFeedback = "バックアップコードをすべてクリップボードにコピーしました。";
    }

    /// <summary>
    /// [ProceedToLoginFromBootstrap] ブートストラップ完了後に管理者ログイン画面（SCR-003）へ遷移します。
    /// </summary>
    /// <remarks>
    /// 注意点：初期化済み・未認証状態に更新してナビゲーションを再構築します。
    /// </remarks>
    [RelayCommand]
    public void ProceedToLoginFromBootstrap()
    {
        IsInitialized = true;
        IsAuthenticated = false;
        RefreshNavigationItems();
        NavigateToScreenId("SCR-003");
        OperationFeedback = "SCR-003 管理者ログイン画面へ進みました。";
    }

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

        if (!WindowsWebAuthnService.IsSupported)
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
        WindowsWebAuthnResult authRes = await WindowsWebAuthnService.GetAssertionAsync(hwnd, optRes.Options.Value, origin, ct);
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
    /// [OnDashboardAutoRefreshChanged] ダッシュボード自動更新の有効・無効変更時にポーリングループを再構成します。
    /// </summary>
    /// <param name="value">新しい自動更新フラグ。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    partial void OnDashboardAutoRefreshChanged(bool value) => UpdateDashboardPollingLoop();

    /// <summary>
    /// [OnSelectedDashboardIntervalChanged] 更新間隔の選択変更時にダッシュボードポーリングループを再起動します。
    /// </summary>
    /// <param name="value">選択された更新間隔オプション。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    partial void OnSelectedDashboardIntervalChanged(DashboardIntervalOption? value) => UpdateDashboardPollingLoop();

    /// <summary>
    /// [OnSelectedDashboardLogLevelChanged] ログフィルタレベル変更時に表示用ログ一覧を再構築します。
    /// </summary>
    /// <param name="value">選択されたログレベルオプション。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    partial void OnSelectedDashboardLogLevelChanged(DashboardLogLevelOption? value) => RebuildDashboardLogDisplayItems();

    /// <summary>
    /// [OnSelectedDashboardTreeNodeChanged] 接続ツリーの選択ノード変更時にインスペクタ表示を切り替えます。
    /// </summary>
    /// <param name="value">選択されたツリーノード項目。</param>
    /// <remarks>
    /// 注意点：value が null の場合は何もしません。
    /// </remarks>
    partial void OnSelectedDashboardTreeNodeChanged(DashboardTreeNodeItem? value)
    {
        if (value is null) return;
        _selectedClientToken = value.NodeType == "client" ? value.SessionToken : null;
        HasSelectedClientNode = value.NodeType == "client" && !string.IsNullOrEmpty(_selectedClientToken);
        RebuildDashboardInspector();
    }

    /// <summary>
    /// [UpdateDashboardPollingLoop] 認証状態と自動更新設定に応じてバックグラウンドのダッシュボード更新ループを開始または停止します。
    /// </summary>
    /// <remarks>
    /// 注意点：既存の CancellationTokenSource をキャンセル・破棄してから新規ループを起動します。
    /// </remarks>
    private void UpdateDashboardPollingLoop()
    {
        _dashboardPollingCts?.Cancel();
        _dashboardPollingCts?.Dispose();
        _dashboardPollingCts = null;

        if (!IsAuthenticated || !DashboardAutoRefresh || !IsServerConnected || IsConnectionLost ||
            !string.Equals(ActiveScreenId, "SCR-010", StringComparison.Ordinal))
        {
            UpdateTrafficPollingLoop();
            return;
        }

        int sec = SelectedDashboardInterval?.Seconds ?? 2;
        var cts = new CancellationTokenSource();
        _dashboardPollingCts = cts;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(sec));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    if (ActiveScreenId == "SCR-010" && IsAuthenticated)
                    {
                        await RefreshDashboardAsync(cts.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        }, cts.Token);

        UpdateTrafficPollingLoop();
    }

    partial void OnTrafficAutoRefreshChanged(bool value) => UpdateTrafficPollingLoop();

    partial void OnSelectedTrafficIntervalChanged(DashboardIntervalOption? value) => UpdateTrafficPollingLoop();

    partial void OnSelectedTrafficRangeChanged(TrafficRangeOption? value)
    {
        if (IsAuthenticated && IsServerConnected && string.Equals(ActiveScreenId, "SCR-010", StringComparison.Ordinal))
        {
            _ = RefreshTrafficHistoryAsync();
        }
    }

    /// <summary>
    /// [UpdateTrafficPollingLoop] 認証状態・表示画面・トラフィック自動更新設定に応じてトラフィックグラフ更新ループを開始または停止します。
    /// </summary>
    private void UpdateTrafficPollingLoop()
    {
        _trafficPollingCts?.Cancel();
        _trafficPollingCts?.Dispose();
        _trafficPollingCts = null;

        if (!IsAuthenticated || !TrafficAutoRefresh || !IsServerConnected || IsConnectionLost ||
            !string.Equals(ActiveScreenId, "SCR-010", StringComparison.Ordinal))
        {
            return;
        }

        int sec = SelectedTrafficInterval?.Seconds ?? 2;
        var cts = new CancellationTokenSource();
        _trafficPollingCts = cts;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(sec));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    if (ActiveScreenId == "SCR-010" && IsAuthenticated)
                    {
                        await RefreshTrafficHistoryAsync(cts.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        }, cts.Token);
    }

    /// <summary>
    /// [RefreshTrafficHistoryAsync] 管理 API からトラフィック履歴を取得し、サマリ表示および折れ線グラフ座標を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task RefreshTrafficHistoryAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        int seconds = SelectedTrafficRange?.Seconds ?? 300;
        DesktopTrafficHistory? history = await _apiClient.GetTrafficHistoryAsync(seconds, ct);
        if (history is null) return;

        await InvokeOnUiThreadAsync(() =>
        {
            _lastTrafficHistory = history;
            TrafficOutRateText = FormatTransferRate(history.CurrentOutBytesPerSec);
            TrafficInRateText = FormatTransferRate(history.CurrentInBytesPerSec);
            TrafficTotalOutText = FormatBytes(history.TotalOutBytes);
            TrafficTotalInText = FormatBytes(history.TotalInBytes);
            RebuildTrafficChartGeometry();
        });
    });

    private static string FormatTransferRate(double bytesPerSec)
    {
        if (double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec) || bytesPerSec <= 0)
        {
            return "0.00 KB/s";
        }
        if (bytesPerSec >= 1024d * 1024d)
        {
            return $"{bytesPerSec / (1024d * 1024d):F2} MB/s";
        }
        if (bytesPerSec >= 1024d)
        {
            return $"{bytesPerSec / 1024d:F2} KB/s";
        }
        return $"{bytesPerSec:F0} B/s";
    }

    private static (double MaxBps, string Unit, double Divisor) ComputeTrafficScale(double maxObservedBps)
    {
        if (double.IsNaN(maxObservedBps) || double.IsInfinity(maxObservedBps) || maxObservedBps <= 0)
        {
            return (10d * 1024d, "KB/s", 1024d);
        }

        string unit;
        double divisor;
        if (maxObservedBps >= 1024d * 1024d)
        {
            unit = "MB/s";
            divisor = 1024d * 1024d;
        }
        else if (maxObservedBps >= 1024d)
        {
            unit = "KB/s";
            divisor = 1024d;
        }
        else
        {
            unit = "B/s";
            divisor = 1d;
        }

        double scaled = maxObservedBps / divisor;
        double magnitude = Math.Pow(10d, Math.Floor(Math.Log10(Math.Max(scaled, 1e-6))));
        double normalized = scaled / magnitude;
        double niceNorm = normalized switch
        {
            <= 1d => 1d,
            <= 2d => 2d,
            <= 2.5d => 2.5d,
            <= 5d => 5d,
            _ => 10d,
        };
        double ceiling = Math.Max(divisor == 1024d ? 10d : 1d, niceNorm * magnitude);
        return (ceiling * divisor, unit, divisor);
    }

    private static string FormatTrafficTick(double bps, string unit, double divisor)
    {
        if (bps <= 0) return $"0 {unit}";
        double val = bps / divisor;
        if (val >= 100d) return $"{val:F0} {unit}";
        if (val >= 10d) return $"{val:F1} {unit}";
        return $"{val:F2} {unit}";
    }

    /// <summary>
    /// [RebuildTrafficChartGeometry] 保持中のトラフィック履歴から Avalonia Canvas 向けの折れ線・エリア座標および X/Y 軸目盛り文字列を再計算します。
    /// </summary>
    private void RebuildTrafficChartGeometry()
    {
        const double width = 720d;
        const double height = 160d;

        IReadOnlyList<DesktopTrafficPoint> raw = _lastTrafficHistory?.Points ?? [];
        if (raw.Count == 0)
        {
            OutLinePoints = new();
            OutAreaPoints = new();
            InLinePoints = new();
            InAreaPoints = new();
            TrafficYTick4 = "10.0 KB/s";
            TrafficYTick3 = "7.50 KB/s";
            TrafficYTick2 = "5.00 KB/s";
            TrafficYTick1 = "2.50 KB/s";
            TrafficYTick0 = "0 KB/s";
            TrafficXTick0 = "--:--:--";
            TrafficXTick1 = "--:--:--";
            TrafficXTick2 = "--:--:--";
            TrafficXTick3 = "--:--:--";
            TrafficXTick4 = "--:--:--";
            return;
        }

        IReadOnlyList<DesktopTrafficPoint> pts = raw.Count == 1 ? [raw[0], raw[0]] : raw;
        double maxObs = 0;
        foreach (DesktopTrafficPoint p in pts)
        {
            if (p.OutBytesPerSec > maxObs) maxObs = p.OutBytesPerSec;
            if (p.InBytesPerSec > maxObs) maxObs = p.InBytesPerSec;
        }

        (double maxBps, string unit, double divisor) = ComputeTrafficScale(maxObs);
        TrafficYTick4 = FormatTrafficTick(maxBps, unit, divisor);
        TrafficYTick3 = FormatTrafficTick(maxBps * 0.75d, unit, divisor);
        TrafficYTick2 = FormatTrafficTick(maxBps * 0.50d, unit, divisor);
        TrafficYTick1 = FormatTrafficTick(maxBps * 0.25d, unit, divisor);
        TrafficYTick0 = FormatTrafficTick(0d, unit, divisor);

        int lastIdx = pts.Count - 1;
        TrafficXTick0 = FormatUiDateTime(pts[0].TimestampUtc, "HH:mm:ss");
        TrafficXTick1 = FormatUiDateTime(pts[lastIdx / 4].TimestampUtc, "HH:mm:ss");
        TrafficXTick2 = FormatUiDateTime(pts[lastIdx / 2].TimestampUtc, "HH:mm:ss");
        TrafficXTick3 = FormatUiDateTime(pts[(lastIdx * 3) / 4].TimestampUtc, "HH:mm:ss");
        TrafficXTick4 = FormatUiDateTime(pts[lastIdx].TimestampUtc, "HH:mm:ss");

        var outLine = new Avalonia.Points();
        var outArea = new Avalonia.Points { new Avalonia.Point(0, height) };
        var inLine = new Avalonia.Points();
        var inArea = new Avalonia.Points { new Avalonia.Point(0, height) };

        for (int i = 0; i < pts.Count; i++)
        {
            double x = pts.Count <= 1 ? 0 : (i / (double)(pts.Count - 1)) * width;
            double yOut = height - (Math.Clamp(pts[i].OutBytesPerSec, 0, maxBps) / maxBps) * height;
            double yIn = height - (Math.Clamp(pts[i].InBytesPerSec, 0, maxBps) / maxBps) * height;

            outLine.Add(new Avalonia.Point(x, yOut));
            outArea.Add(new Avalonia.Point(x, yOut));
            inLine.Add(new Avalonia.Point(x, yIn));
            inArea.Add(new Avalonia.Point(x, yIn));
        }

        outArea.Add(new Avalonia.Point(width, height));
        inArea.Add(new Avalonia.Point(width, height));

        OutLinePoints = outLine;
        OutAreaPoints = outArea;
        InLinePoints = inLine;
        InAreaPoints = inArea;
    }

    /// <summary>
    /// [ClearDashboardLogs] 保持しているダッシュボードログおよび画面表示をすべてクリアします。
    /// </summary>
    /// <remarks>
    /// 注意点：サーバー側のログ自体は削除されません。
    /// </remarks>
    [RelayCommand]
    public void ClearDashboardLogs()
    {
        _dashboardLogEntries.Clear();
        DashboardLogDisplayItems.Clear();
        DashboardLogsText = string.Empty;
    }

    /// <summary>
    /// [RefreshDashboardAsync] 管理APIから最新のダッシュボードスナップショットを取得し、UI状態を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：UIコレクションおよびプロパティの更新は UI スレッドへマーシャリングして実行します。
    /// </remarks>
    [RelayCommand]
    public Task RefreshDashboardAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopDashboardSnapshot? snap = await _apiClient.GetDashboardSnapshotAsync(_dashboardLastLogId, ct);
        if (snap is null) return;

        await InvokeOnUiThreadAsync(() =>
        {
            SelectedDashboardLogLevel ??= DashboardLogLevelOptions[0];
            _lastDashboardSnapshot = snap;
            DesktopDashboardServerInfo srv = snap.Server;
            ApplyHealthDisplay(true, srv.ServerState == "running");
            DashboardSummary = $"Conn={srv.ActiveConnections}, Transfers={srv.ActiveTransfers}, Gen={srv.ConfigGeneration}";

            if (snap.Logs.Count > 0)
            {
                foreach (DesktopDashboardLogEntry log in snap.Logs)
                {
                    _dashboardLogEntries.Add(log);
                    if (log.Id > _dashboardLastLogId) _dashboardLastLogId = log.Id;
                }
                if (_dashboardLogEntries.Count > 200)
                {
                    _dashboardLogEntries.RemoveRange(0, _dashboardLogEntries.Count - 200);
                }
                RebuildDashboardLogDisplayItems();
            }

            if (_selectedClientToken is not null && !snap.Clients.Any(c => c.SessionToken == _selectedClientToken))
            {
                _selectedClientToken = null;
            }
            HasSelectedClientNode = _selectedClientToken is not null;

            DashboardTreeNodes.Clear();
            string icon = srv.ServerState == "running" ? "●" : "■";
            DashboardTreeNodes.Add(new DashboardTreeNodeItem("server", $"{icon} [{srv.ServerName}] FTP ({srv.ServerState})", null));
            DashboardTreeNodes.Add(new DashboardTreeNodeItem("summary", $"  └ {snap.Clients.Count} clients", null));
            foreach (DesktopDashboardSessionDetail c in snap.Clients)
            {
                DashboardTreeNodes.Add(new DashboardTreeNodeItem("client", $"    ├ {c.Username} : {c.LastCommand}", c.SessionToken));
            }

            RebuildDashboardInspector();
        });

        await LoadMaintenanceStatusInternalAsync(ct);
    });

    /// <summary>
    /// [GetLogLevelRank] ログレベル文字列を比較用の数値ランクへ変換します。
    /// </summary>
    /// <param name="level">ログレベル文字列（null の場合は INFO 扱い）。</param>
    /// <returns>TRACE=0 から FATAL=6 までの優先度ランク（不明時は 2）。</returns>
    /// <remarks>
    /// 注意点：大文字・小文字を区別せず判定します。
    /// </remarks>
    private static int GetLogLevelRank(string? level) => (level ?? "INFO").ToUpperInvariant() switch
    {
        "TRACE" => 0,
        "DEBUG" => 1,
        "INFO" => 2,
        "NOTICE" => 3,
        "WARN" or "WARNING" => 4,
        "ERROR" or "ERR" => 5,
        "FATAL" or "CRITICAL" => 6,
        _ => 2,
    };

    /// <summary>
    /// [RebuildDashboardLogDisplayItems] 選択中のログレベルフィルタに従ってダッシュボードのログ表示項目とテキストを再構築します。
    /// </summary>
    /// <remarks>
    /// 注意点：自動スクロール有効時は末尾項目を選択状態にします。
    /// </remarks>
    private void RebuildDashboardLogDisplayItems()
    {
        int minRank = GetLogLevelRank(SelectedDashboardLogLevel?.Level ?? "INFO");
        DashboardLogDisplayItems.Clear();
        var lines = new List<string>(_dashboardLogEntries.Count);
        foreach (DesktopDashboardLogEntry log in _dashboardLogEntries)
        {
            string lvl = (log.Level ?? "INFO").ToUpperInvariant();
            if (GetLogLevelRank(lvl) < minRank) continue;

            Avalonia.Media.IBrush brush = lvl switch
            {
                "NOTICE" => BrushNotice,
                "WARN" => BrushWarn,
                "ERROR" or "FATAL" => BrushError,
                _ => BrushInfo,
            };
            string ts = FormatUiDateTime(log.TimestampUtc, "yyyy/MM/dd HH:mm:ss");
            DashboardLogDisplayItems.Add(new DashboardLogDisplayItem(log.Id, ts, $"[{lvl,-6}]", brush, $"[{log.Category}]", log.Message));
            lines.Add($"[{lvl}] {ts} [{log.Category}] {log.Message}");
        }
        DashboardLogsText = string.Join(Environment.NewLine, lines);
        if (DashboardAutoScroll && DashboardLogDisplayItems.Count > 0)
        {
            SelectedDashboardLogItem = DashboardLogDisplayItems[^1];
        }
    }

    /// <summary>
    /// [RebuildDashboardInspector] 選択中のツリーノード（クライアントまたはサーバー）に応じてインスペクタ表示行を再構築します。
    /// </summary>
    /// <remarks>
    /// 注意点：スナップショット未取得時は何もしません。
    /// </remarks>
    private void RebuildDashboardInspector()
    {
        DashboardInspectorRows.Clear();
        if (_lastDashboardSnapshot is null) return;

        if (_selectedClientToken is not null)
        {
            DesktopDashboardSessionDetail? c = _lastDashboardSnapshot.Clients.FirstOrDefault(x => x.SessionToken == _selectedClientToken);
            if (c is not null)
            {
                DashboardInspectorTitle = $"セッション詳細情報: {c.Username} ({c.ClientIp})";
                DashboardInspectorRows.Add(new("接続元 IP", c.ClientIp));
                DashboardInspectorRows.Add(new("ドメイン", string.IsNullOrWhiteSpace(c.DomainName) ? "N/A" : c.DomainName));
                DashboardInspectorRows.Add(new("コメント", string.IsNullOrWhiteSpace(c.Memo) ? "NOT SET" : c.Memo));
                DashboardInspectorRows.Add(new("今のバーチャルディレクトリ", c.CurrentVirtualDirectory));
                DashboardInspectorRows.Add(new("最後のダウンロードスピード", $"{c.LastDownloadSpeedKbps:F2} KB/s"));
                DashboardInspectorRows.Add(new("最後のアップロードスピード", $"{c.LastUploadSpeedKbps:F2} KB/s"));
                DashboardInspectorRows.Add(new("トータルダウンロード", FormatBytes(c.SessionDownloadBytes)));
                DashboardInspectorRows.Add(new("トータルアップロード", FormatBytes(c.SessionUploadBytes)));
                DashboardInspectorRows.Add(new("トランスファー", c.TransferDisplay));
                DashboardInspectorRows.Add(new("クライアントタイプ", string.IsNullOrWhiteSpace(c.ClientType) ? "Unknown" : c.ClientType));
                DashboardInspectorRows.Add(new("リアルタイムの速度", $"{c.RealtimeSpeedKbps:F2} KB/s"));
                DashboardInspectorRows.Add(new("転送残り時間", string.IsNullOrWhiteSpace(c.EstimatedRemainingDisplay) ? "-" : c.EstimatedRemainingDisplay));
                DashboardInspectorRows.Add(new("接続時間", c.ConnectedDurationDisplay));
                DashboardInspectorRows.Add(new("無活動時間", c.IdleDurationDisplay));
                DashboardInspectorRows.Add(new("レート", c.RateLimitDisplay));
                DashboardInspectorRows.Add(new("ダウンロードされました", FormatBytes(c.UserDownloadedBytes)));
                DashboardInspectorRows.Add(new("アップロードされました", FormatBytes(c.UserUploadedBytes)));
                DashboardInspectorRows.Add(new("レベル", c.UserLevel));
                DashboardInspectorRows.Add(new("グループ", c.GroupNames));
                return;
            }
        }

        DesktopDashboardServerInfo s = _lastDashboardSnapshot.Server;
        DashboardInspectorTitle = $"サーバー詳細ステータス: [{s.ServerName}] FTP";
        DashboardInspectorRows.Add(new("アドレス", s.Address));
        DashboardInspectorRows.Add(new("LAN IP", s.LanIps));
        DashboardInspectorRows.Add(new("ポート", s.PortsDisplay));
        DashboardInspectorRows.Add(new("最大ユーザー", s.MaxUsers.ToString()));
        DashboardInspectorRows.Add(new("タイムアウト", $"{s.TimeoutSeconds} sec"));
        DashboardInspectorRows.Add(new("スタートアップ時間", FormatUiDateTime(s.StartupTimeUtc, "yyyy/MM/dd HH:mm:ss")));
        DashboardInspectorRows.Add(new("サーバー状態", s.ServerState));
        DashboardInspectorRows.Add(new("アウトプット", FormatBytes(s.OutputBytesTotal)));
        DashboardInspectorRows.Add(new("インプット", FormatBytes(s.InputBytesTotal)));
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
    /// [KickSelectedSessionAsync] ダッシュボードで選択中のFTPクライアントセッションを強制切断します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：切断成功時は選択状態を解除してダッシュボードを再取得します。
    /// </remarks>
    [RelayCommand]
    public Task KickSelectedSessionAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrEmpty(_selectedClientToken)) return;
        bool ok = await _apiClient.DisconnectSessionAsync(_selectedClientToken, ct);
        if (ok)
        {
            _selectedClientToken = null;
            HasSelectedClientNode = false;
            OperationFeedback = "対象セッションを強制切断 (Kick) しました。";
            await RefreshDashboardAsync(ct);
        }
        else
        {
            OperationFeedback = "セッション強制切断に失敗しました。";
        }
    });

    /// <summary>
    /// [DisconnectSessionAsync] 指定されたセッションIDのFTPセッションを切断します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：対象IDは DisconnectSessionId プロパティを参照します。
    /// </remarks>
    [RelayCommand]
    public Task DisconnectSessionAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        bool ok = await _apiClient.DisconnectSessionAsync(DisconnectSessionId, ct);
        OperationFeedback = ok ? "Session disconnected." : "Disconnect failed.";
    });

    /// <summary>
    /// [CancelTransferAsync] 指定された転送IDのファイル転送をキャンセルします。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：対象IDは CancelTransferId プロパティを参照します。
    /// </remarks>
    [RelayCommand]
    public Task CancelTransferAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        bool ok = await _apiClient.CancelTransferAsync(CancelTransferId, ct);
        OperationFeedback = ok ? "Transfer cancelled." : "Cancel failed.";
    });

    private string _userSortKey = "username";
    private bool _userSortAsc = true;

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
                memberCounts.GetValueOrDefault(item.Id)));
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
        if (WizardStep > 1) WizardStep--;
    }

    /// <summary>
    /// [WizardNext] 現在のステップ入力を検証した上でユーザー追加ウィザードの次ステップへ進みます。
    /// </summary>
    /// <remarks>
    /// 注意点：Step 1 ではユーザー名と8文字以上のパスワード入力が必須です。
    /// </remarks>
    [RelayCommand]
    public void WizardNext()
    {
        if (WizardStep == 1 && (string.IsNullOrWhiteSpace(WizardUsername) || WizardPassword.Length < 8))
        {
            OperationFeedback = "ユーザー名と8文字以上のパスワードを入力してください。";
            return;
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
                OperationFeedback = "新規グループの作成に失敗しました。";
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
        DetailUseCustomFs = !string.IsNullOrEmpty(u.HomeVirtualPath) && u.HomeVirtualPath != "/";
        DetailHomePath = string.IsNullOrWhiteSpace(u.HomeVirtualPath) ? "/" : u.HomeVirtualPath;

        IReadOnlyList<DesktopMount> mounts = await _apiClient.GetMountsAsync(ct);
        DetailVfsSummary = mounts.Count == 0
            ? "マウント未設定"
            : string.Join(", ", mounts.Select(m => $"{m.VirtualPath}({(m.IsReadOnly ? "RO" : "RW")})"));
    }

    /// <summary>
    /// [CloseDetailModal] ユーザー詳細編集モーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：未保存の入力内容は確定されません。
    /// </remarks>
    [RelayCommand]
    public void CloseDetailModal() => IsDetailModalOpen = false;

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
            DetailIpPatterns.ToArray(),
            DetailMemo), ct);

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

    /// <summary>
    /// [BuildMask4] 読み取り・書き込み・削除・一覧の各フラグから権限ビットマスクを組み立てます。
    /// </summary>
    /// <param name="r">読み取り権限フラグ（bit 0）。</param>
    /// <param name="w">書き込み・変更・作成系権限フラグ（bit 2, 4, 5）。</param>
    /// <param name="d">削除権限フラグ（bit 3）。</param>
    /// <param name="l">一覧表示権限フラグ（bit 1）。</param>
    /// <returns>合成された整数ビットマスク。</returns>
    /// <remarks>
    /// 注意点：w が true の場合はビット 4・16・32 を同時に設定します。
    /// </remarks>
    private static int BuildMask4(bool r, bool w, bool d, bool l)
    {
        int m = 0;
        if (r) m |= 1;
        if (l) m |= 2;
        if (w) m |= 4 | 16 | 32;
        if (d) m |= 8;
        return m;
    }

    /// <summary>
    /// [OnSelectedMountChanged] マウント選択変更時に詳細エディタおよび権限チェックボックスへ値を反映します。
    /// </summary>
    /// <param name="value">選択されたマウントエントリ（未選択時は null）。</param>
    /// <remarks>
    /// 注意点：value が null の場合は何もしません。ACLマトリクスの選択パスも同時に更新します。
    /// </remarks>
    partial void OnSelectedMountChanged(DesktopMount? value)
    {
        if (!_suppressVfsDetailMessageClear)
        {
            ClearVfsDetailMessages();
        }
        if (value is null) return;
        VfsPhysicalPathsText = !string.IsNullOrEmpty(value.RootPathOrConfig)
            ? value.RootPathOrConfig
            : string.Join(';', value.PhysicalPaths ?? []);
        VfsVirtualPath = value.VirtualPath;
        VfsIsReadOnly = value.IsReadOnly;
        VfsIsEnabled = value.IsEnabled;
        VfsOwnerUser = value.OwnerUserId is { } uid ? Users.FirstOrDefault(u => u.Id == uid) : null;
        VfsOwnerGroup = value.OwnerGroupId is { } gid ? Groups.FirstOrDefault(g => g.Id == gid) : null;
        PermOwnerRead = (value.OwnerPermissionsMask & 1) != 0;
        PermOwnerList = (value.OwnerPermissionsMask & 2) != 0;
        PermOwnerWrite = (value.OwnerPermissionsMask & 4) != 0;
        PermOwnerDelete = (value.OwnerPermissionsMask & 8) != 0;
        PermGroupRead = (value.GroupPermissionsMask & 1) != 0;
        PermGroupList = (value.GroupPermissionsMask & 2) != 0;
        PermGroupWrite = (value.GroupPermissionsMask & 4) != 0;
        PermGroupDelete = (value.GroupPermissionsMask & 8) != 0;
        PermOtherRead = (value.OtherPermissionsMask & 1) != 0;
        PermOtherList = (value.OtherPermissionsMask & 2) != 0;
        PermOtherWrite = (value.OtherPermissionsMask & 4) != 0;
        PermOtherDelete = (value.OtherPermissionsMask & 8) != 0;
        VfsQuotaKb = value.DiskQuotaKb;
        VfsDownloadKbps = value.DownloadSpeedLimitKbps;
        VfsUploadKbps = value.UploadSpeedLimitKbps;
        VfsEnforceReadOnCwdAndList = value.EnforceReadOnCwdAndList;
        AclMatrix.SelectedVirtualPath = value.VirtualPath;
    }

    /// <summary>
    /// [AppendVfsPhysicalPath] 追加入力された物理パスをセミコロン区切りで VfsPhysicalPathsText へ連結します。
    /// </summary>
    /// <remarks>
    /// 注意点：VfsAppendPhysicalPath が空白のみの場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public void AppendVfsPhysicalPath()
    {
        if (string.IsNullOrWhiteSpace(VfsAppendPhysicalPath)) return;
        PhysicalPathAppendResult res = PhysicalPathHelper.AppendPath(VfsPhysicalPathsText, VfsAppendPhysicalPath);
        VfsPhysicalPathsText = res.CombinedPaths;
        VfsAppendPhysicalPath = string.Empty;
        if (res.IsDuplicate)
        {
            OperationFeedback = "すでに追加済みのパスです";
        }
    }

    /// <summary>
    /// [LoadMountsAsync] ユーザー・グループ・VFSマウント一覧を読み込み、選択マウントとACL一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：前回の選択マウントIDを可能な限り復元し、未該当時は先頭項目を選択します。
    /// </remarks>
    [RelayCommand]
    public Task LoadMountsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IReadOnlyList<DesktopFtpUser> users = await _apiClient.GetUsersAsync(ct);
        IReadOnlyList<DesktopFtpGroup> groups = await _apiClient.GetGroupsAsync(ct);
        IReadOnlyList<DesktopMount> list = await _apiClient.GetMountsAsync(ct);

        Users.Clear();
        foreach (DesktopFtpUser u in users) Users.Add(u);
        Groups.Clear();
        foreach (DesktopFtpGroup g in groups) Groups.Add(g);

        Guid? prevId = SelectedMount?.Id;
        Mounts.Clear();
        foreach (DesktopMount item in list) Mounts.Add(item);
        _suppressVfsDetailMessageClear = true;
        try
        {
            SelectedMount = (prevId is not null ? Mounts.FirstOrDefault(m => m.Id == prevId) : null) ?? Mounts.FirstOrDefault();
        }
        finally
        {
            _suppressVfsDetailMessageClear = false;
        }
        await LoadAclsAsync(ct);
        OperationFeedback = $"Loaded {Mounts.Count} mount(s).";
    });

    /// <summary>
    /// [TestVfsMountAsync] 入力された物理パス文字列の接続・存在検証を管理APIへ問い合わせ、カード上部に結果を表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：結果は VfsDetailFeedbackMessage / VfsDetailErrorMessage と OperationFeedback へ反映されます。
    /// </remarks>
    [RelayCommand]
    public Task TestVfsMountAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearVfsDetailMessages();
        DesktopMountTestResult result = await _apiClient.TestMountConnectionDetailedAsync(VfsPhysicalPathsText, ct);
        if (result.Success)
        {
            string msg = string.IsNullOrWhiteSpace(result.Message) ? "接続テストに成功しました。" : result.Message;
            VfsDetailFeedbackMessage = msg;
            OperationFeedback = msg;
        }
        else
        {
            string errMsg = string.IsNullOrWhiteSpace(result.Message) ? "接続テストに失敗しました。" : result.Message;
            VfsDetailErrorMessage = FormatBulletLines([errMsg]);
            OperationFeedback = errMsg;
        }
    });

    /// <summary>
    /// [SaveSelectedMountAsync] 編集中のVFSマウント設定と権限マスクを管理APIへ保存し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SelectedMount が null の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public Task SaveSelectedMountAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedMount is null) return;
        ClearVfsDetailMessages();
        bool ok = await _apiClient.UpdateMountDetailedAsync(SelectedMount.Id, new DesktopMountUpsert(
            VfsVirtualPath.Trim(),
            VfsPhysicalPathsText.Trim(),
            VfsIsReadOnly,
            VfsIsEnabled,
            VfsOwnerUser?.Id,
            VfsOwnerGroup?.Id,
            BuildMask4(PermOwnerRead, PermOwnerWrite, PermOwnerDelete, PermOwnerList),
            BuildMask4(PermGroupRead, PermGroupWrite, PermGroupDelete, PermGroupList),
            BuildMask4(PermOtherRead, PermOtherWrite, PermOtherDelete, PermOtherList),
            VfsQuotaKb,
            VfsDownloadKbps,
            VfsUploadKbps,
            VfsEnforceReadOnCwdAndList), ct);

        if (ok)
        {
            await LoadMountsAsync(ct);
            VfsDetailFeedbackMessage = "仮想パス設定を保存しました。";
            OperationFeedback = "仮想パス設定を保存しました。";
        }
        else
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "仮想パス設定の保存に失敗しました。"];
            VfsDetailErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
        }
    });

    /// <summary>
    /// [DeleteSelectedMountAsync] 選択中のVFSマウント設定を削除し、成功時はマウント一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SelectedMount が null の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public Task DeleteSelectedMountAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedMount is null) return;
        ClearVfsDetailMessages();
        bool ok = await _apiClient.DeleteMountAsync(SelectedMount.Id, ct);
        if (ok)
        {
            SelectedMount = null;
            await LoadMountsAsync(ct);
            VfsDetailFeedbackMessage = "仮想パスを削除しました。";
            OperationFeedback = "仮想パスを削除しました。";
        }
        else
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "仮想パスの削除に失敗しました。"];
            VfsDetailErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
        }
    });

    /// <summary>
    /// [OpenMountWizard] 新規マウント作成ウィザードの入力値を初期化してモーダルを開きます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public void OpenMountWizard()
    {
        MountWizardStep = 1;
        MountWizardPhysicalPaths = string.Empty;
        MountWizardVirtualPath = "/document";
        MountWizardOwnerUser = null;
        MountWizardOwnerGroup = null;
        IsMountWizardOpen = true;
    }

    /// <summary>
    /// [CloseMountWizard] 新規マウント作成ウィザードモーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public void CloseMountWizard() => IsMountWizardOpen = false;

    /// <summary>
    /// [MountWizardPrev] マウント作成ウィザードのステップを1つ戻します。
    /// </summary>
    /// <remarks>
    /// 注意点：MountWizardStep が 1 以下の場合は変更しません。
    /// </remarks>
    [RelayCommand]
    public void MountWizardPrev()
    {
        if (MountWizardStep > 1) MountWizardStep--;
    }

    /// <summary>
    /// [MountWizardNext] 物理パス・仮想パスの入力を検証し、マウント作成ウィザードの Step 2 へ進みます。
    /// </summary>
    /// <remarks>
    /// 注意点：物理パスまたは仮想パスが未入力の場合は遷移しません。
    /// </remarks>
    [RelayCommand]
    public void MountWizardNext()
    {
        if (string.IsNullOrWhiteSpace(MountWizardPhysicalPaths) || string.IsNullOrWhiteSpace(MountWizardVirtualPath))
        {
            OperationFeedback = "物理パスと仮想パスを入力してください。";
            return;
        }
        MountWizardStep = 2;
    }

    /// <summary>
    /// [MountWizardFinishAsync] マウント作成ウィザードの入力内容で新規VFSマウントを登録し、一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：作成成功時はモーダルを閉じて作成したマウントを選択状態にします。
    /// </remarks>
    [RelayCommand]
    public Task MountWizardFinishAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopMount? created = await _apiClient.CreateMountDetailedAsync(new DesktopMountUpsert(
            MountWizardVirtualPath.Trim(),
            MountWizardPhysicalPaths.Trim(),
            false,
            true,
            MountWizardOwnerUser?.Id,
            MountWizardOwnerGroup?.Id,
            BuildMask4(MwizOwnerRead, MwizOwnerWrite, MwizOwnerDelete, MwizOwnerList),
            BuildMask4(MwizGroupRead, MwizGroupWrite, MwizGroupDelete, MwizGroupList),
            BuildMask4(MwizOtherRead, MwizOtherWrite, MwizOtherDelete, MwizOtherList),
            0,
            0,
            0,
            false), ct);

        if (created is null)
        {
            OperationFeedback = "仮想パスの作成に失敗しました。";
            return;
        }

        IsMountWizardOpen = false;
        await LoadMountsAsync(ct);
        SelectedMount = Mounts.FirstOrDefault(m => m.Id == created.Id);
        OperationFeedback = $"仮想パス {created.VirtualPath} を作成しました。";
    });

    /// <summary>
    /// [CreateMountAsync] 簡易フォームの入力値を使用してVFSマウントを作成し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public Task CreateMountAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        bool ok = await _apiClient.CreateMountAsync(NewMountVirtualPath, NewMountRootPath, NewMountReadOnly, ct);
        OperationFeedback = ok ? "Mount created." : "Failed to create mount.";
        if (ok) await LoadMountsAsync(ct);
    });

    /// <summary>
    /// [LoadAclsAsync] ACL一覧と関連するユーザー・グループ・マウント情報を読み込み、表示用コレクションを構築します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：プリンシパル名解決できないエントリはGUID表記で表示されます。
    /// </remarks>
    [RelayCommand]
    public Task LoadAclsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IReadOnlyList<DesktopAclEntry> list = await _apiClient.GetAclsAsync(ct);
        IReadOnlyList<DesktopFtpUser> users = await _apiClient.GetUsersAsync(ct);
        IReadOnlyList<DesktopFtpGroup> groups = await _apiClient.GetGroupsAsync(ct);
        IReadOnlyList<DesktopMount> mounts = await _apiClient.GetMountsAsync(ct);

        Guid? prevSelectedId = SelectedAclPrincipal?.PrincipalId;
        var nameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        AclPrincipals.Clear();
        foreach (DesktopFtpUser u in users)
        {
            nameMap[$"User:{u.Id:D}"] = $"[ユーザー] {u.Username}";
            AclPrincipals.Add(new AclPrincipalOption("User", u.Id, $"[ユーザー] {u.Username}"));
        }

        foreach (DesktopFtpGroup g in groups)
        {
            nameMap[$"Group:{g.Id:D}"] = $"[グループ] {g.Name}";
            AclPrincipals.Add(new AclPrincipalOption("Group", g.Id, $"[グループ] {g.Name}"));
        }

        if (prevSelectedId is { } prevId)
        {
            SelectedAclPrincipal = AclPrincipals.FirstOrDefault(p => p.PrincipalId == prevId);
        }

        MountVirtualPaths.Clear();
        MountVirtualPaths.Add("/");
        foreach (DesktopMount m in mounts)
        {
            if (!MountVirtualPaths.Contains(m.VirtualPath))
            {
                MountVirtualPaths.Add(m.VirtualPath);
            }
        }

        Acls.Clear();
        AclDisplayEntries.Clear();
        foreach (DesktopAclEntry item in list)
        {
            Acls.Add(item);
            string normType = string.Equals(item.PrincipalType, "Group", StringComparison.OrdinalIgnoreCase)
                ? "Group"
                : "User";
            string key = $"{normType}:{item.PrincipalId:D}";
            string typeLabel = normType == "Group" ? "グループ" : "ユーザー";
            string label = nameMap.TryGetValue(key, out string? resolved)
                ? resolved
                : $"[{typeLabel}] {item.PrincipalId:D}";
            AclDisplayEntries.Add(new AclDisplayEntry(
                item.Id,
                item.VirtualPathPrefix,
                normType,
                item.PrincipalId,
                label,
                item.Effect,
                item.PermissionsMask));
        }

        OperationFeedback = $"ACL 設定を {Acls.Count} 件読み込みました。";
    });

    /// <summary>
    /// [StartEditAcl] 登録済み ACL 一覧の「編集」操作から対象ルールを ACL フォームへ読み込みます。
    /// </summary>
    /// <param name="entry">編集対象の ACL 表示エントリ。</param>
    [RelayCommand]
    public void StartEditAcl(AclDisplayEntry? entry)
    {
        if (entry is null) return;
        ClearAclMessages();
        PendingDeleteAcl = null;
        EditingAclId = entry.Id;
        AclMatrix.SelectedVirtualPath = entry.VirtualPathPrefix;

        AclPrincipalOption? matched = AclPrincipals.FirstOrDefault(p =>
            string.Equals(p.PrincipalType, entry.PrincipalType, StringComparison.OrdinalIgnoreCase)
            && p.PrincipalId == entry.PrincipalId);
        if (matched is null)
        {
            matched = new AclPrincipalOption(entry.PrincipalType, entry.PrincipalId, entry.PrincipalLabel);
            AclPrincipals.Add(matched);
        }

        SelectedAclPrincipal = matched;
        AclPrincipalType = entry.PrincipalType;
        AclPrincipalIdText = entry.PrincipalId.ToString("D");
        AclEffect = string.Equals(entry.Effect, "Deny", StringComparison.OrdinalIgnoreCase) ? "Deny" : "Allow";
        AclMatrix.LoadFromMask(entry.PermissionsMask);
    }

    /// <summary>
    /// [CancelEditAcl] ACL 編集モードを終了して「ACL 追加」モードへ戻します。
    /// </summary>
    [RelayCommand]
    public void CancelEditAcl()
    {
        EditingAclId = null;
        AclEffect = "Allow";
        AclMatrix.SelectedVirtualPath = SelectedMount?.VirtualPath ?? "/";
        AclMatrix.LoadFromMask(3);
        AclErrorMessage = string.Empty;
    }

    /// <summary>
    /// [SaveAclAsync] 指定された対象ユーザー・グループとACLマトリクスの権限設定を新規追加または更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveAclAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearAclMessages();
        PendingDeleteAcl = null;

        if (SelectedAclPrincipal is not null)
        {
            AclPrincipalType = SelectedAclPrincipal.PrincipalType;
            AclPrincipalIdText = SelectedAclPrincipal.PrincipalId.ToString("D");
        }

        var errors = new List<string>();
        string vpath = (AclMatrix.SelectedVirtualPath ?? string.Empty).Trim();
        if (!IsValidClientVirtualPath(vpath))
        {
            errors.Add("対象仮想パスは \"/\" から始まる有効なパスを指定してください。");
        }

        if (!Guid.TryParse(AclPrincipalIdText, out Guid pid) || pid == Guid.Empty)
        {
            errors.Add("対象ユーザー・グループを選択してください。");
        }

        if (errors.Count > 0)
        {
            AclErrorMessage = FormatBulletLines(errors);
            OperationFeedback = errors[0];
            return;
        }

        bool isEdit = EditingAclId.HasValue;
        bool ok = isEdit
            ? await _apiClient.UpdateAclAsync(
                EditingAclId!.Value,
                vpath,
                AclPrincipalType,
                pid,
                AclEffect,
                AclMatrix.BuildPermissionsMask(),
                ct)
            : await _apiClient.CreateAclAsync(
                vpath,
                AclPrincipalType,
                pid,
                AclEffect,
                AclMatrix.BuildPermissionsMask(),
                ct);

        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ACL 設定の保存に失敗しました。"];
            AclErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        if (isEdit)
        {
            CancelEditAcl();
        }

        await LoadAclsAsync(ct);
        string feedback = isEdit ? "ACL ルールを更新しました。" : "ACL ルールを追加しました。";
        AclFeedbackMessage = feedback;
        OperationFeedback = feedback;
    });

    /// <summary>
    /// [RequestDeleteAcl] 指定された ACL エントリの削除確認パネルを表示します。
    /// </summary>
    /// <param name="entry">削除対象の ACL 表示エントリ。</param>
    [RelayCommand]
    public void RequestDeleteAcl(AclDisplayEntry? entry)
    {
        if (entry is null) return;
        ClearAclMessages();
        PendingDeleteAcl = entry;
    }

    /// <summary>
    /// [CancelDeleteAcl] ACL 削除確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteAcl() => PendingDeleteAcl = null;

    /// <summary>
    /// [ConfirmDeleteAclAsync] 確認済みの ACL エントリを削除し、一覧を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmDeleteAclAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (PendingDeleteAcl is null) return;
        Guid targetId = PendingDeleteAcl.Id;
        ClearAclMessages();

        bool ok = await _apiClient.DeleteAclAsync(targetId, ct);
        PendingDeleteAcl = null;
        if (!ok)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ACL ルールの削除に失敗しました。"];
            AclErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        if (EditingAclId == targetId)
        {
            CancelEditAcl();
        }

        await LoadAclsAsync(ct);
        const string feedback = "ACL ルールを削除しました。";
        AclFeedbackMessage = feedback;
        OperationFeedback = feedback;
    });

    private void ClearVfsDetailMessages()
    {
        VfsDetailErrorMessage = string.Empty;
        VfsDetailFeedbackMessage = string.Empty;
    }

    private void ClearAclMessages()
    {
        AclErrorMessage = string.Empty;
        AclFeedbackMessage = string.Empty;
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

    private static bool IsValidClientVirtualPath(string pathText)
    {
        if (string.IsNullOrWhiteSpace(pathText)) return false;
        string trimmed = pathText.Trim();
        if (!trimmed.StartsWith('/') || trimmed.Contains('\\', StringComparison.Ordinal)) return false;
        foreach (char c in trimmed)
        {
            if (c <= 0x1F || c == 0x7F) return false;
        }
        return !trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(s => s is "." or "..");
    }

    /// <summary>
    /// [LoadQuotasAsync] Quota 一覧と FTP ユーザー／グループ一覧を取得し、対象選択肢と一覧テーブルを更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadQuotasAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        Guid? prevPrincipalId = SelectedQuotaPrincipal?.Id;

        Task<IReadOnlyList<DesktopQuota>> quotasTask = _apiClient.GetQuotasAsync(ct);
        Task<IReadOnlyList<DesktopFtpUser>> usersTask = _apiClient.GetUsersAsync(ct);
        Task<IReadOnlyList<DesktopFtpGroup>> groupsTask = _apiClient.GetGroupsAsync(ct);
        await Task.WhenAll(quotasTask, usersTask, groupsTask);

        Users.Clear();
        foreach (DesktopFtpUser u in usersTask.Result) Users.Add(u);

        Groups.Clear();
        foreach (DesktopFtpGroup g in groupsTask.Result) Groups.Add(g);

        Quotas.Clear();
        foreach (DesktopQuota q in quotasTask.Result) Quotas.Add(q);

        RebuildQuotaPrincipalOptions(prevPrincipalId);
        RebuildQuotaRows();
        OperationFeedback = $"Quota 設定を {QuotaRows.Count} 件読み込みました。";
    });

    /// <summary>
    /// [ApplyQuotaPreset] プリセットボタンの指定（"100 MB" / "1 GB" / "10 GB" / "100 GB"）を入力欄へ適用します。
    /// </summary>
    /// <param name="preset">プリセット表記文字列。</param>
    [RelayCommand]
    public void ApplyQuotaPreset(string? preset)
    {
        if (string.IsNullOrWhiteSpace(preset)) return;
        string[] parts = preset.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && decimal.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out decimal val))
        {
            IsQuotaUnlimited = false;
            QuotaLimitValue = val;
            SelectedQuotaUnit = parts[1].ToUpperInvariant();
        }
    }

    /// <summary>
    /// [SaveQuotaAsync] 選択中の対象および単位換算済みバイト数で Quota 設定を保存し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveQuotaAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedQuotaPrincipal is null)
        {
            SetQuotaFeedback("対象ユーザーまたはグループを選択してください。", isError: true);
            return;
        }

        decimal inputVal = QuotaLimitValue ?? 0m;
        if (!StorageSizeHelper.TryToBytes(inputVal, SelectedQuotaUnit, IsQuotaUnlimited, out long bytes, out string? err))
        {
            SetQuotaFeedback(err ?? "上限容量の入力が不正です。", isError: true);
            return;
        }

        QuotaMaxBytes = bytes;
        QuotaPrincipalIdText = SelectedQuotaPrincipal.Id.ToString("D");

        bool ok = await _apiClient.UpsertQuotaAsync(SelectedQuotaPrincipalType, SelectedQuotaPrincipal.Id, bytes, ct);
        if (!ok)
        {
            SetQuotaFeedback(_apiClient.LastErrorMessage ?? "Quota 設定の保存に失敗しました。", isError: true);
            return;
        }

        SetQuotaFeedback($"「{SelectedQuotaPrincipal.DisplayName}」の Quota 上限({StorageSizeHelper.FormatBytes(bytes, true)})を保存しました。", isError: false);
        await LoadQuotasAsync(ct);
    });

    /// <summary>
    /// [EditQuotaRow] 選択された一覧行の Quota 対象と容量設定を上部フォームへ読み込みます。
    /// </summary>
    /// <param name="row">編集対象の Quota 行。</param>
    [RelayCommand]
    public void EditQuotaRow(DesktopQuotaRow? row)
    {
        if (row is null) return;
        SelectedQuotaPrincipalType = string.Equals(row.PrincipalType, "Group", StringComparison.OrdinalIgnoreCase)
            ? "Group"
            : "User";
        RebuildQuotaPrincipalOptions(row.PrincipalId);

        (decimal value, string unit, bool isUnlimited) = StorageSizeHelper.FromBytesToInput(row.MaxBytes);
        IsQuotaUnlimited = isUnlimited;
        QuotaLimitValue = value;
        SelectedQuotaUnit = unit;
        SetQuotaFeedback($"対象「{row.PrincipalDisplayName}」を編集フォームへ読み込みました。", isError: false);
    }

    /// <summary>
    /// [RequestDeleteQuotaRow] 指定された Quota 行の削除確認バナーを表示します。
    /// </summary>
    /// <param name="row">削除確認対象の Quota 行。</param>
    [RelayCommand]
    public void RequestDeleteQuotaRow(DesktopQuotaRow? row)
    {
        PendingDeleteQuotaRow = row;
    }

    /// <summary>
    /// [CancelDeleteQuotaRow] Quota 削除確認バナーを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteQuotaRow()
    {
        PendingDeleteQuotaRow = null;
    }

    /// <summary>
    /// [ConfirmDeleteQuotaRowAsync] 削除確認後に指定 Quota 設定を API で削除し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmDeleteQuotaRowAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopQuotaRow? target = PendingDeleteQuotaRow;
        PendingDeleteQuotaRow = null;
        if (target is null) return;

        bool ok = await _apiClient.DeleteQuotaAsync(target.Id, ct);
        if (!ok)
        {
            SetQuotaFeedback(_apiClient.LastErrorMessage ?? "Quota 設定の削除に失敗しました。", isError: true);
            return;
        }

        SetQuotaFeedback($"「{target.PrincipalDisplayName}」の Quota 設定を削除しました。", isError: false);
        await LoadQuotasAsync(ct);
    });

    /// <summary>
    /// [RunTempGcAsync] 一時ファイル手動 GC を実行し、サマリーカードおよび Raw JSON を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task RunTempGcAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsTempGcRunning = true;
        try
        {
            DesktopTempGcResult? res = await _apiClient.RunTempGcDetailedAsync(ct);
            if (res is null)
            {
                _lastTempGcResult = null;
                HasTempGcResult = true;
                TempGcStatusBadgeText = "エラー";
                TempGcStatusBadgeBackground = "#7F1D1D";
                TempGcStatusBadgeForeground = "#FECACA";
                TempGcCardBackground = "#2A1215";
                TempGcCardBorderBrush = "#EF4444";
                TempGcExecutedAtDisplay = FormatUiDateTime(DateTimeOffset.UtcNow, "yyyy/MM/dd HH:mm:ss");
                TempGcDeletedFilesDisplay = "0 件";
                TempGcFreedSpaceDisplay = "0 B";
                TempGcErrorMessage = _apiClient.LastErrorMessage ?? "手動 GC の実行に失敗しました。";
                TempGcRawJson = JsonSerializer.Serialize(new { error = TempGcErrorMessage }, PrettyJsonOptions);
                OperationFeedback = TempGcErrorMessage;
                return;
            }

            _lastTempGcResult = res;
            ApplyTempGcResultDisplay(res);
            OperationFeedback = $"手動 GC 完了: 削除 {res.DeletedTempFiles} 件 / 解放 {StorageSizeHelper.FormatBytes(res.FreedBytes)}";
        }
        finally
        {
            IsTempGcRunning = false;
        }
    });

    /// <summary>
    /// [SaveQuotaAndRunGcAsync] 互換用コマンド：GUID が指定されていれば Quota 更新を行い、一時ファイル GC を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveQuotaAndRunGcAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (Guid.TryParse(QuotaPrincipalIdText, out Guid pid))
        {
            await _apiClient.UpsertQuotaAsync("User", pid, QuotaMaxBytes, ct);
        }

        DesktopTempGcResult? res = await _apiClient.RunTempGcDetailedAsync(ct);
        if (res is not null)
        {
            _lastTempGcResult = res;
            ApplyTempGcResultDisplay(res);
        }

        OperationFeedback = res is not null ? "Quota / GC completed." : "GC failed.";
    });

    /// <summary>
    /// [SetQuotaFeedback] SCR-032 上段カードのインライン通知バナー表示を更新します。
    /// </summary>
    private void SetQuotaFeedback(string message, bool isError)
    {
        QuotaFeedbackMessage = message;
        OperationFeedback = message;
        if (isError)
        {
            QuotaFeedbackBackground = "#3B1114";
            QuotaFeedbackBorderBrush = "#EF4444";
            QuotaFeedbackForeground = "#FECACA";
        }
        else
        {
            QuotaFeedbackBackground = "#062E24";
            QuotaFeedbackBorderBrush = "#22C55E";
            QuotaFeedbackForeground = "#86EFAC";
        }
    }

    /// <summary>
    /// [RebuildQuotaPrincipalOptions] 選択中種別に応じてユーザー名またはグループ名選択肢を構築します。
    /// </summary>
    private void RebuildQuotaPrincipalOptions(Guid? preferredId = null)
    {
        Guid? targetId = preferredId ?? SelectedQuotaPrincipal?.Id;
        QuotaPrincipalOptions.Clear();

        if (string.Equals(SelectedQuotaPrincipalType, "Group", StringComparison.OrdinalIgnoreCase))
        {
            foreach (DesktopFtpGroup g in Groups)
            {
                QuotaPrincipalOptions.Add(new DesktopQuotaPrincipalOption(g.Id, g.Name));
            }
        }
        else
        {
            foreach (DesktopFtpUser u in Users)
            {
                QuotaPrincipalOptions.Add(new DesktopQuotaPrincipalOption(u.Id, u.Username));
            }
        }

        SelectedQuotaPrincipal = (targetId is { } tid
                ? QuotaPrincipalOptions.FirstOrDefault(o => o.Id == tid)
                : null)
            ?? QuotaPrincipalOptions.FirstOrDefault();
    }

    /// <summary>
    /// [RebuildQuotaRows] キャッシュ済み Quotas を名前解決・容量整形・表示タイムゾーン変換して QuotaRows を再構築します。
    /// </summary>
    private void RebuildQuotaRows()
    {
        Dictionary<Guid, string> userMap = Users.ToDictionary(u => u.Id, u => u.Username);
        Dictionary<Guid, string> groupMap = Groups.ToDictionary(g => g.Id, g => g.Name);

        QuotaRows.Clear();
        foreach (DesktopQuota q in Quotas)
        {
            bool isGroup = string.Equals(q.PrincipalType, "Group", StringComparison.OrdinalIgnoreCase);
            string resolvedName = isGroup
                ? (groupMap.TryGetValue(q.PrincipalId, out string? gn) ? gn : $"未登録 ({q.PrincipalId.ToString("D")[..8]}…)")
                : (userMap.TryGetValue(q.PrincipalId, out string? un) ? un : $"未登録 ({q.PrincipalId.ToString("D")[..8]}…)");

            bool hasLimit = q.MaxBytes > 0;
            double pct = StorageSizeHelper.CalculateUsagePercent(q.UsedBytesCached, q.MaxBytes);
            string usedText = StorageSizeHelper.FormatBytes(q.UsedBytesCached);
            string usageDisplay = hasLimit
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{usedText} ({pct:0.0}%)")
                : usedText;
            string barColor = pct >= 90 ? "#EF4444" : (pct >= 75 ? "#F59E0B" : "#38BDF8");

            QuotaRows.Add(new DesktopQuotaRow(
                q.Id,
                isGroup ? "Group" : "User",
                isGroup ? "#3B0764" : "#0F766E",
                isGroup ? "#E9D5FF" : "#CCFBF1",
                q.PrincipalId,
                resolvedName,
                q.MaxBytes,
                StorageSizeHelper.FormatBytes(q.MaxBytes, zeroAsUnlimited: true),
                q.UsedBytesCached,
                usageDisplay,
                pct,
                hasLimit,
                barColor,
                q.UpdatedAtUtc is { } uat ? FormatUiDateTime(uat, "yyyy/MM/dd HH:mm:ss") : "-",
                q));
        }

        IsQuotasEmpty = QuotaRows.Count == 0;
    }

    /// <summary>
    /// [ApplyTempGcResultDisplay] 手動 GC 実行結果サマリーと Raw JSON 表示プロパティを更新します。
    /// </summary>
    private void ApplyTempGcResultDisplay(DesktopTempGcResult res)
    {
        HasTempGcResult = true;
        TempGcStatusBadgeText = "成功";
        TempGcStatusBadgeBackground = "#064E3B";
        TempGcStatusBadgeForeground = "#A7F3D0";
        TempGcCardBackground = "#062E24";
        TempGcCardBorderBrush = "#22C55E";
        TempGcExecutedAtDisplay = FormatUiDateTime(res.ExecutedAtUtc, "yyyy/MM/dd HH:mm:ss");
        TempGcDeletedFilesDisplay = $"{res.DeletedTempFiles} 件";
        TempGcFreedSpaceDisplay = StorageSizeHelper.FormatBytes(res.FreedBytes);
        TempGcErrorMessage = string.Empty;
        TempGcRawJson = JsonSerializer.Serialize(res, PrettyJsonOptions);
    }

    /// <summary>
    /// [AddAdditionalServerIp] 追加入力されたサーバーIPアドレスを重複チェックの上で AdditionalServerIps へ追加します。
    /// </summary>
    /// <remarks>
    /// 注意点：大文字・小文字を区別せず重複判定を行います。
    /// </remarks>
    [RelayCommand]
    public void AddAdditionalServerIp()
    {
        string ip = NewAdditionalIpInput.Trim();
        if (!string.IsNullOrEmpty(ip) && !AdditionalServerIps.Contains(ip, StringComparer.OrdinalIgnoreCase))
        {
            AdditionalServerIps.Add(ip);
            NewAdditionalIpInput = string.Empty;
        }
    }

    /// <summary>
    /// [RemoveAdditionalServerIp] 選択中の追加サーバーIPアドレスを AdditionalServerIps から削除します。
    /// </summary>
    /// <remarks>
    /// 注意点：SelectedAdditionalIp が空または null の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public void RemoveAdditionalServerIp()
    {
        if (!string.IsNullOrEmpty(SelectedAdditionalIp))
        {
            AdditionalServerIps.Remove(SelectedAdditionalIp);
        }
    }

    /// <summary>
    /// [AddExcludedIp] 追加入力された除外IPアドレスを重複チェックの上で ExcludedIps へ追加します。
    /// </summary>
    /// <remarks>
    /// 注意点：大文字・小文字を区別せず重複判定を行います。
    /// </remarks>
    [RelayCommand]
    public void AddExcludedIp()
    {
        string ip = NewExcludedIpInput.Trim();
        if (!string.IsNullOrEmpty(ip) && !ExcludedIps.Contains(ip, StringComparer.OrdinalIgnoreCase))
        {
            ExcludedIps.Add(ip);
            NewExcludedIpInput = string.Empty;
        }
    }

    /// <summary>
    /// [RemoveExcludedIp] 選択中の除外IPアドレスを ExcludedIps から削除します。
    /// </summary>
    /// <remarks>
    /// 注意点：SelectedExcludedIp が空または null の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public void RemoveExcludedIp()
    {
        if (!string.IsNullOrEmpty(SelectedExcludedIp))
        {
            ExcludedIps.Remove(SelectedExcludedIp);
        }
    }

    /// <summary>
    /// [LoadSettingsAsync] 管理APIからサーバー設定全体を取得し、各設定プロパティへ反映します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：取得失敗時は既存の画面入力値を保持し OperationFeedback にエラーメッセージを表示します。
    /// </remarks>
    [RelayCommand]
    public Task LoadSettingsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        try
        {
            DesktopLocalNetworkAddresses? localIps = await _apiClient.GetLocalNetworkAddressesAsync(ct);
            if (localIps is not null)
            {
                LocalIpv4Addresses.Clear();
                foreach (string ip in localIps.Ipv4Addresses) LocalIpv4Addresses.Add(ip);
                LocalIpv6Addresses.Clear();
                foreach (string ip in localIps.Ipv6Addresses) LocalIpv6Addresses.Add(ip);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // ローカル IP 一覧取得失敗時は設定ロード自体を止めない
        }

        DesktopServerSettings? d = await _apiClient.GetSettingsAsync(ct);
        if (d is null)
        {
            OperationFeedback = _apiClient.LastErrorMessage ?? "サーバー設定の取得に失敗しました。";
            return;
        }

        ApplyDualStackBindSettingsToUi(d);
        SettingBindAddress = string.IsNullOrWhiteSpace(d.BindAddress) ? "0.0.0.0" : d.BindAddress;
        SettingServerName = string.IsNullOrWhiteSpace(d.ServerName) ? "JinraiFTPD" : d.ServerName;
        SettingTlsVersionPolicy = d.TlsVersionPolicy;
        SelectedTlsPolicyOption = TlsPolicyOptions.FirstOrDefault(o => o.Value == d.TlsVersionPolicy) ?? TlsPolicyOptions[0];
        SettingExplicitFtpsEnabled = d.ExplicitFtpsEnabled;
        SettingFtpPort = d.ExplicitFtpsPort > 0 ? d.ExplicitFtpsPort : d.FtpPort;
        SettingImplicitFtpsEnabled = d.ImplicitFtpsEnabled;
        SettingImplicitFtpsPort = d.ImplicitFtpsPort;
        AllowPlaintextFtpWarning = d.PlainFtpEnabled || d.AllowPlaintextFtp;
        SettingPlainFtpPort = d.PlainFtpPort > 0 ? d.PlainFtpPort : 2121;
        SettingHttpsPort = d.ManagementPort > 0 ? d.ManagementPort : d.ManagementHttpsPort;
        ApplyManagementBindSettingsToUi(d.ManagementBindAddresses, SettingHttpsPort);
        SettingCurrentClientIp = string.IsNullOrWhiteSpace(d.CurrentClientIp) ? "-" : d.CurrentClientIp;
        SettingManagementAlwaysAllowLocalhost = d.ManagementAlwaysAllowLocalhost;
        SettingManagementAllowedClientsText = string.Join(
            Environment.NewLine,
            d.ManagementAllowedClients ?? ["127.0.0.1", "::1"]);
        SettingAdminLockoutEnabled = d.AdminLockoutEnabled;
        SettingAdminMaxFailedAttempts = d.AdminMaxFailedAttempts > 0 ? d.AdminMaxFailedAttempts : 5;
        SettingAdminLockoutDurationHours = Math.Max(0, d.AdminLockoutDurationHours);
        SettingFtpLockoutEnabled = d.FtpLockoutEnabled;
        SettingFtpMaxFailedAttempts = d.FtpMaxFailedAttempts > 0 ? d.FtpMaxFailedAttempts : 5;
        SettingFtpLockoutDurationHours = Math.Max(0, d.FtpLockoutDurationHours);
        SettingRestartNoticeMessage = string.Empty;
        SettingRequireProtP = d.RequireProtP;
        SettingPasvExternalIp = d.PasvExternalIp ?? string.Empty;
        SettingAutoDetectExternalIp = d.AutoDetectExternalIp;
        SettingIpCheckMode = string.IsNullOrWhiteSpace(d.IpCheckMode) ? "Strict" : d.IpCheckMode;
        SettingMaxNormalUsers = d.MaxNormalUsers > 0 ? d.MaxNormalUsers : d.MaxConnections;
        SettingMaxConnectionsPerIp = d.MaxConnectionsPerIp;
        SettingPasvMin = d.PasvPortMin;
        SettingPasvMax = d.PasvPortMax;
        SettingIdleTimeoutSeconds = d.IdleTimeoutSeconds;
        SettingGlobalDownloadSpeedLimitKbps = d.GlobalDownloadSpeedLimitKbps;
        SettingGlobalUploadSpeedLimitKbps = d.GlobalUploadSpeedLimitKbps;
        SettingShowHiddenFiles = d.ShowHiddenFiles;
        SettingCheckDataConnectionIp = d.CheckDataConnectionIp;
        SettingEnableReverseDnsLookup = d.EnableReverseDnsLookup;
        SettingDisableNoopCommand = d.DisableNoopCommand;
        SettingEnableUploadCrc32Check = d.EnableUploadCrc32Check;
        SettingShowUnauthorizedFiles = d.ShowUnauthorizedFiles;
        SettingInputPacketQuotaEnabled = d.InputPacketQuotaEnabled;
        SettingInputPacketQuotaMb = d.InputPacketQuotaMb;
        SettingInputPacketWindowMinutes = d.InputPacketWindowMinutes;
        SettingOutputPacketQuotaEnabled = d.OutputPacketQuotaEnabled;
        SettingOutputPacketQuotaMb = d.OutputPacketQuotaMb;
        SettingOutputPacketWindowMinutes = d.OutputPacketWindowMinutes;
        SettingAutoMultiIpDataConnection = d.AutoMultiIpDataConnection;

        AdditionalServerIps.Clear();
        if (d.AdditionalServerIps is not null)
        {
            foreach (string ip in d.AdditionalServerIps) AdditionalServerIps.Add(ip);
        }

        ExcludedIps.Clear();
        if (d.ExcludedIps is not null)
        {
            foreach (string ip in d.ExcludedIps) ExcludedIps.Add(ip);
        }

        SettingEnableFileLogging = d.EnableFileLogging;
        SettingLogDirectory = string.IsNullOrWhiteSpace(d.LogDirectory) ? "logs" : d.LogDirectory;
        SettingFileLogLevel = string.IsNullOrWhiteSpace(d.FileLogLevel) ? "INFO" : d.FileLogLevel.ToUpperInvariant();
        SettingMaxLogFileSizeMb = d.MaxLogFileSizeMb > 0 ? d.MaxLogFileSizeMb : 50;
        SettingLogRetentionDays = Math.Clamp(d.LogRetentionDays, 0, 3650);
        SettingLogCompressArchive = d.LogCompressArchive;
        SelectedLogRetentionOption = LogRetentionOptions.FirstOrDefault(o => o.Days == d.LogRetentionDays) ?? LogRetentionOptions[0];
        SelectedConcurrentPolicyOption = ConcurrentPolicyOptions.FirstOrDefault(o => o.Value == d.AdminConcurrentSessionPolicy)
            ?? ConcurrentPolicyOptions[0];
        ApplyDisplayTimeZoneToUi(d.DisplayTimeZone);
        ApplyNotificationSettingsToUi(d);
        ApplyIpBlockSettingsToUi(d);
        _ = LoadIpBlocksAsync(ct);

        SessionTimeoutOption? matchedTimeout = SessionTimeoutOptions.FirstOrDefault(o => o.Seconds == d.AdminSessionTimeoutSeconds);
        if (matchedTimeout is not null)
        {
            SelectedSessionTimeoutOption = matchedTimeout;
        }
        else if (d.AdminSessionTimeoutSeconds > 0)
        {
            SelectedSessionTimeoutOption = SessionTimeoutOptions[^1];
            SettingCustomSessionTimeoutMinutes = Math.Max(1, (int)Math.Round(d.AdminSessionTimeoutSeconds / 60.0));
        }
        else
        {
            SelectedSessionTimeoutOption = SessionTimeoutOptions[0];
        }

        SettingGenerationText = $"ConfigGeneration: {d.Generation}";
        OperationFeedback = $"Generation={d.Generation} のサーバー設定を読み込みました。";
    });

    /// <summary>
    /// [SaveSettingsAsync] 画面で編集されたサーバー設定を管理APIへ送信し、即時適用後の設定世代を表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：セッションタイムアウト任意指定時は最低1分（60秒）以上として送信します。
    /// </remarks>
    [RelayCommand]
    public Task SaveSettingsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        SettingIpv4BindError = string.Empty;
        SettingIpv6BindError = string.Empty;

        string[] mgmtBindAddrs = ReadManagementBindAddressesFromUi();
        if (mgmtBindAddrs.Length == 0)
        {
            OperationFeedback = "管理画面の待受 IP アドレスを 1 件以上指定してください。";
            return;
        }

        string tlsPolicy = SelectedTlsPolicyOption?.Value ?? SettingTlsVersionPolicy;
        int sessionTimeoutSec = SelectedSessionTimeoutOption?.Seconds is int presetSec
            ? presetSec
            : Math.Max(1, SettingCustomSessionTimeoutMinutes) * 60;
        ServerBindConfiguration bindCfg = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(
            SettingBindIpFamily,
            SettingIpv4BindMode,
            SettingIpv4CustomAddress,
            SettingIpv6BindMode,
            SettingIpv6CustomAddress,
            SettingBindAddress);

        DesktopServerSettings? saved = await _apiClient.UpdateSettingsFullAsync(AttachIpBlockSettings(AttachNotificationSettings(new DesktopServerSettings(
            FtpPort: SettingFtpPort,
            ImplicitFtpsPort: SettingImplicitFtpsPort,
            ManagementHttpsPort: SettingHttpsPort,
            PasvPortMin: SettingPasvMin,
            PasvPortMax: SettingPasvMax,
            AllowPlaintextFtp: AllowPlaintextFtpWarning,
            RequireProtP: SettingRequireProtP,
            MaxConnections: SettingMaxNormalUsers,
            MaxConnectionsPerIp: SettingMaxConnectionsPerIp,
            Generation: 0,
            PasvExternalIp: string.IsNullOrWhiteSpace(SettingPasvExternalIp) ? null : SettingPasvExternalIp.Trim(),
            IdleTimeoutSeconds: SettingIdleTimeoutSeconds,
            BindAddress: bindCfg.LegacyBindAddress,
            ServerName: string.IsNullOrWhiteSpace(SettingServerName) ? "JinraiFTPD" : SettingServerName.Trim(),
            TlsVersionPolicy: tlsPolicy,
            ExplicitFtpsEnabled: SettingExplicitFtpsEnabled,
            ExplicitFtpsPort: SettingFtpPort,
            ImplicitFtpsEnabled: SettingImplicitFtpsEnabled,
            PlainFtpEnabled: AllowPlaintextFtpWarning,
            PlainFtpPort: SettingPlainFtpPort,
            AutoDetectExternalIp: SettingAutoDetectExternalIp,
            IpCheckMode: SettingIpCheckMode,
            MaxNormalUsers: SettingMaxNormalUsers,
            ShowHiddenFiles: SettingShowHiddenFiles,
            CheckDataConnectionIp: SettingCheckDataConnectionIp,
            EnableReverseDnsLookup: SettingEnableReverseDnsLookup,
            DisableNoopCommand: SettingDisableNoopCommand,
            EnableUploadCrc32Check: SettingEnableUploadCrc32Check,
            ShowUnauthorizedFiles: SettingShowUnauthorizedFiles,
            GlobalDownloadSpeedLimitKbps: SettingGlobalDownloadSpeedLimitKbps,
            GlobalUploadSpeedLimitKbps: SettingGlobalUploadSpeedLimitKbps,
            InputPacketQuotaEnabled: SettingInputPacketQuotaEnabled,
            InputPacketQuotaMb: SettingInputPacketQuotaMb,
            InputPacketWindowMinutes: SettingInputPacketWindowMinutes,
            OutputPacketQuotaEnabled: SettingOutputPacketQuotaEnabled,
            OutputPacketQuotaMb: SettingOutputPacketQuotaMb,
            OutputPacketWindowMinutes: SettingOutputPacketWindowMinutes,
            AutoMultiIpDataConnection: SettingAutoMultiIpDataConnection,
            AdditionalServerIps: AdditionalServerIps.ToArray(),
            ExcludedIps: ExcludedIps.ToArray(),
            EnableFileLogging: SettingEnableFileLogging,
            LogDirectory: string.IsNullOrWhiteSpace(SettingLogDirectory) ? "logs" : SettingLogDirectory.Trim(),
            FileLogLevel: string.IsNullOrWhiteSpace(SettingFileLogLevel) ? "INFO" : SettingFileLogLevel,
            MaxLogFileSizeMb: SettingMaxLogFileSizeMb,
            LogRetentionDays: Math.Clamp(SettingLogRetentionDays, 0, 3650),
            AdminSessionTimeoutSeconds: sessionTimeoutSec,
            ManagementBindAddresses: mgmtBindAddrs,
            ManagementPort: SettingHttpsPort,
            ManagementAllowedClients: ReadManagementAllowedClientsFromUi(),
            ManagementAlwaysAllowLocalhost: SettingManagementAlwaysAllowLocalhost,
            AdminLockoutEnabled: SettingAdminLockoutEnabled,
            AdminMaxFailedAttempts: SettingAdminMaxFailedAttempts,
            AdminLockoutDurationHours: SettingAdminLockoutDurationHours,
            FtpLockoutEnabled: SettingFtpLockoutEnabled,
            FtpMaxFailedAttempts: SettingFtpMaxFailedAttempts,
            FtpLockoutDurationHours: SettingFtpLockoutDurationHours,
            AdminConcurrentSessionPolicy: SelectedConcurrentPolicyOption?.Value ?? "Allow",
            DisplayTimeZone: SelectedDisplayTimeZoneOption?.Id ?? ActiveDisplayTimeZone,
            BindIpFamily: bindCfg.BindIpFamily,
            Ipv4BindMode: bindCfg.Ipv4BindMode,
            Ipv4CustomAddress: bindCfg.Ipv4CustomAddress,
            Ipv6BindMode: bindCfg.Ipv6BindMode,
            Ipv6CustomAddress: bindCfg.Ipv6CustomAddress,
            LogCompressArchive: SettingLogCompressArchive))), ct);

        if (saved is null)
        {
            string errMsg = _apiClient.LastErrorMessage ?? "サーバー設定の保存に失敗しました。";
            ApplyDualStackBindValidationError(errMsg);
            OperationFeedback = errMsg;
            return;
        }

        ApplyDualStackBindSettingsToUi(saved);
        SettingBindAddress = string.IsNullOrWhiteSpace(saved.BindAddress) ? "0.0.0.0" : saved.BindAddress;

        string[] savedAddrs = (saved.ManagementBindAddresses ?? mgmtBindAddrs).ToArray();
        int savedPort = saved.ManagementPort > 0 ? saved.ManagementPort : saved.ManagementHttpsPort;
        bool changedLocally = _loadedManagementPort != savedPort
            || !_loadedManagementBindAddresses.SequenceEqual(savedAddrs, StringComparer.OrdinalIgnoreCase);
        bool needsRestart = saved.RequiresRestart || changedLocally;

        ApplyManagementBindSettingsToUi(savedAddrs, savedPort);
        ApplyDisplayTimeZoneToUi(saved.DisplayTimeZone);
        ApplyNotificationSettingsToUi(saved);
        ApplyIpBlockSettingsToUi(saved);
        RefreshAllTimestampDisplays();
        if (!string.IsNullOrWhiteSpace(saved.CurrentClientIp))
        {
            SettingCurrentClientIp = saved.CurrentClientIp;
        }
        SettingManagementAlwaysAllowLocalhost = saved.ManagementAlwaysAllowLocalhost;
        if (saved.ManagementAllowedClients is not null)
        {
            SettingManagementAllowedClientsText = string.Join(Environment.NewLine, saved.ManagementAllowedClients);
        }
        SettingRestartNoticeMessage = needsRestart
            ? "管理画面の待受アドレス/ポート変更はサーバー再起動後に反映されます。"
            : string.Empty;
        SettingGenerationText = needsRestart
            ? $"ConfigGeneration: {saved.Generation} (要再起動)"
            : $"ConfigGeneration: {saved.Generation} (即時適用済み)";
        OperationFeedback = needsRestart
            ? $"ConfigGeneration={saved.Generation} でサーバー設定を保存しました。管理画面の待受アドレス/ポート変更はサーバー再起動後に反映されます。"
            : $"ConfigGeneration={saved.Generation} でサーバー設定を保存・適用しました。";
    });

    /// <summary>
    /// [ApplyDualStackBindSettingsToUi] 取得・保存したサーバー設定（旧 bindAddress 含む）からデュアルスタック待受 UI プロパティを同期します。
    /// </summary>
    private void ApplyDualStackBindSettingsToUi(DesktopServerSettings d)
    {
        ServerBindConfiguration resolved = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(
            d.BindIpFamily,
            d.Ipv4BindMode,
            d.Ipv4CustomAddress,
            d.Ipv6BindMode,
            d.Ipv6CustomAddress,
            d.BindAddress);

        SettingBindIpFamily = resolved.BindIpFamily;
        SettingIpv4BindMode = resolved.Ipv4BindMode;
        SettingIpv4CustomAddress = resolved.Ipv4CustomAddress ?? string.Empty;
        SettingIpv6BindMode = resolved.Ipv6BindMode;
        SettingIpv6CustomAddress = resolved.Ipv6CustomAddress ?? string.Empty;
        SettingIpv4BindError = string.Empty;
        SettingIpv6BindError = string.Empty;
    }

    /// <summary>
    /// [ApplyDualStackBindValidationError] 保存失敗エラーメッセージから IPv4 / IPv6 カスタム IP 欄の直下エラー表示を更新します。
    /// </summary>
    private void ApplyDualStackBindValidationError(string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(errorMessage))
        {
            return;
        }

        string[] parts = errorMessage.Split(" / ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string part in parts)
        {
            if (part.Contains("IPv4", StringComparison.Ordinal))
            {
                SettingIpv4BindError = string.IsNullOrEmpty(SettingIpv4BindError) ? part : $"{SettingIpv4BindError} / {part}";
            }
            else if (part.Contains("IPv6", StringComparison.Ordinal))
            {
                SettingIpv6BindError = string.IsNullOrEmpty(SettingIpv6BindError) ? part : $"{SettingIpv6BindError} / {part}";
            }
            else if (part.Contains("ネットワークインターフェースに存在しません", StringComparison.Ordinal))
            {
                if (IsIpv4ModeCustom && !string.IsNullOrWhiteSpace(SettingIpv4CustomAddress) && part.Contains(SettingIpv4CustomAddress.Trim(), StringComparison.Ordinal))
                {
                    SettingIpv4BindError = part;
                }
                if (IsIpv6ModeCustom && !string.IsNullOrWhiteSpace(SettingIpv6CustomAddress) && part.Contains(SettingIpv6CustomAddress.Trim(), StringComparison.Ordinal))
                {
                    SettingIpv6BindError = part;
                }
            }
        }
    }

    /// <summary>
    /// [ApplyManagementBindSettingsToUi] 管理画面待受アドレス一覧とポート番号を SCR-040 ViewModel プロパティへ反映します。
    /// </summary>
    private void ApplyManagementBindSettingsToUi(IReadOnlyList<string>? addresses, int port)
    {
        string[] normalized = addresses is { Count: > 0 }
            ? addresses.Select(a => a.Trim()).Where(a => !string.IsNullOrEmpty(a)).ToArray()
            : ["127.0.0.1", "::1"];
        if (normalized.Length == 0)
        {
            normalized = ["127.0.0.1", "::1"];
        }

        _loadedManagementBindAddresses = normalized;
        _loadedManagementPort = port > 0 ? port : 8443;

        if (normalized.Length == 2
            && normalized.Contains("127.0.0.1", StringComparer.OrdinalIgnoreCase)
            && normalized.Contains("::1", StringComparer.OrdinalIgnoreCase))
        {
            SettingManagementBindMode = "localhost";
            SettingManagementBindCustomText = string.Empty;
        }
        else if (normalized.Length == 1 && normalized[0] == "0.0.0.0")
        {
            SettingManagementBindMode = "all";
            SettingManagementBindCustomText = string.Empty;
        }
        else
        {
            SettingManagementBindMode = "custom";
            SettingManagementBindCustomText = string.Join(Environment.NewLine, normalized);
        }
    }

    /// <summary>
    /// [ReadManagementBindAddressesFromUi] SCR-040 の選択プリセットおよびカスタム入力欄から待受 IP アドレス配列を生成します。
    /// </summary>
    private string[] ReadManagementBindAddressesFromUi() => SettingManagementBindMode switch
    {
        "localhost" => ["127.0.0.1", "::1"],
        "all" => ["0.0.0.0"],
        _ => SettingManagementBindCustomText
            .Split([',', ';', '\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray(),
    };

    /// <summary>
    /// [ReadManagementAllowedClientsFromUi] SCR-040 の管理画面アクセス許可リスト入力欄からエントリ配列を生成します。
    /// </summary>
    private string[] ReadManagementAllowedClientsFromUi() =>
        SettingManagementAllowedClientsText
            .Split([',', ';', '\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>
    /// [LoadCertificatesAsync] SCR-041 右上「再読込」から現在適用中証明書カードおよび登録済み証明書一覧を取得し、完了・失敗フィードバックを表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand(CanExecute = nameof(CanReloadCertificates))]
    public Task LoadCertificatesAsync(CancellationToken ct = default) => RunSafeAsync(() =>
        LoadCertificatesCoreAsync(loadDraft: true, ct, showReloadFeedback: true));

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
    /// [ShowCertReloadFeedback] SCR-041 右上ヘッダ近傍の一覧更新フィードバックを表示し、指定時間後に自動消去します。
    /// </summary>
    /// <param name="message">表示するメッセージ（空文字の場合は即時非表示）。</param>
    /// <param name="isError">エラー表示時は true。</param>
    private void ShowCertReloadFeedback(string message, bool isError)
    {
        if (_certReloadFeedbackCts is not null)
        {
            try
            {
                _certReloadFeedbackCts.Cancel();
            }
            catch
            {
                // Ignore cancellation exceptions
            }
            _certReloadFeedbackCts.Dispose();
            _certReloadFeedbackCts = null;
        }

        IsCertReloadFeedbackError = isError;
        CertReloadFeedback = message;
        if (string.IsNullOrWhiteSpace(message) || CertReloadFeedbackDuration <= TimeSpan.Zero)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _certReloadFeedbackCts = cts;
        TimeSpan delay = CertReloadFeedbackDuration;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, cts.Token);
                if (!cts.IsCancellationRequested)
                {
                    await InvokeOnUiThreadAsync(() =>
                    {
                        if (!cts.IsCancellationRequested)
                        {
                            CertReloadFeedback = string.Empty;
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored when replaced or cancelled
            }
        }, CancellationToken.None);
    }

    private async Task LoadCertificatesCoreAsync(
        bool loadDraft,
        CancellationToken ct,
        bool showReloadFeedback = false,
        bool keepProgressSelection = false,
        bool preserveManagementSwitchBanner = false)
    {
        IsCertificatesLoading = true;
        string? loadError = null;
        try
        {
            if (!keepProgressSelection)
            {
                ResetAcmeProgressSelectionUi();
            }

            if (loadDraft && CanAdminister)
            {
                try
                {
                    await LoadAcmeWizardDraftAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception draftEx)
                {
                    // ドラフト復元失敗で証明書一覧の初期化を止めない
                    OperationFeedback = $"ウィザードドラフトの復元に失敗しました: {draftEx.Message}";
                }

                if (keepProgressSelection && SelectedProgressCertificateId is not null)
                {
                    try
                    {
                        await RefreshAcmeVerificationProgressAsync(SelectedProgressCertificateId, allowEmptyPanel: false, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // 進捗取得失敗で証明書一覧の初期化を止めない
                    }
                }
            }

            DesktopCertificatesOverview? overview = await _apiClient.GetCertificatesOverviewAsync(ct);
            if (overview is null)
            {
                loadError = _apiClient.LastErrorMessage ?? "証明書一覧の取得に失敗しました。";
                ApplyCertificateLoadErrorState(loadError);
                if (showReloadFeedback)
                {
                    ShowCertReloadFeedback(loadError, isError: true);
                }
                return;
            }

            _lastCertOverview = overview;
            RebuildCertificateDisplays();
            if (overview.ManagementCertSwitched)
            {
                string switchDetail = overview.FallbackTriggered
                    ? (string.IsNullOrWhiteSpace(overview.FallbackManagementCertificateName)
                        ? "管理画面の TLS 証明書が無効状態だったためフォールバック証明書へ切り替わりました。"
                        : $"管理画面の TLS 証明書が無効状態だったためフォールバック証明書 '{overview.FallbackManagementCertificateName}' へ切り替わりました。")
                    : "管理画面の TLS 証明書を再反映しました。新しい証明書で再接続してください。";
                HandleManagementTlsCertificateSwitched(switchDetail);
                string statusMsg = overview.FallbackMessage ?? switchDetail;
                CertStatusFeedback = statusMsg;
                IsCertFeedbackError = false;
                OperationFeedback = statusMsg;
                if (showReloadFeedback)
                {
                    ShowCertReloadFeedback(statusMsg, isError: false);
                }
            }
            else
            {
                if (!preserveManagementSwitchBanner)
                {
                    IsManagementTlsCertSwitched = false;
                    _isManagementTlsSwitchPending = false;
                    _managementTlsSwitchStartedUtc = null;
                }

                if (overview.FallbackTriggered)
                {
                    string ftpsTarget = string.IsNullOrWhiteSpace(overview.FallbackFtpsCertificateName)
                        ? "システム既定自己署名証明書"
                        : overview.FallbackFtpsCertificateName;
                    string fallbackMsg = overview.FallbackMessage
                        ?? $"無効な FTPS 証明書を検出し、フォールバック証明書 '{ftpsTarget}' へ切り替えました。";
                    CertStatusFeedback = fallbackMsg;
                    IsCertFeedbackError = false;
                    OperationFeedback = fallbackMsg;
                    if (showReloadFeedback)
                    {
                        ShowCertReloadFeedback(fallbackMsg, isError: false);
                    }
                }
                else if (showReloadFeedback)
                {
                    string timeText = FormatUiDateTime(UtcNowProvider(), "HH:mm:ss");
                    string msg = $"証明書一覧を更新しました({timeText})";
                    ShowCertReloadFeedback(msg, isError: false);
                    OperationFeedback = msg;
                }
            }
        }
        catch (Exception ex) when (ex is AuthenticationException || ex is HttpRequestException { StatusCode: null })
        {
            if (IsManagementTlsCertSwitched
                || IsWithinManagementTlsSwitchWindow()
                || (_pendingAcmeJobAppliesManagementTls && IsAcmeProgressRunning))
            {
                HandleManagementTlsCertificateSwitched(ex.Message);
                return;
            }

            loadError = $"サーバーへの接続が切断されました: {ex.Message}";
            ApplyCertificateLoadErrorState(loadError);
            if (showReloadFeedback)
            {
                ShowCertReloadFeedback(loadError, isError: true);
            }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loadError = $"証明書一覧の読み込みに失敗しました: {ex.Message}";
            ApplyCertificateLoadErrorState(loadError);
            if (showReloadFeedback)
            {
                ShowCertReloadFeedback(loadError, isError: true);
            }
        }
        finally
        {
            IsCertificatesLoading = false;
            if (string.Equals(FtpsActiveCertName, "読み込み中...", StringComparison.Ordinal))
            {
                FtpsActiveCertName = loadError is null ? "未設定" : "取得失敗";
            }
            if (string.Equals(MgmtActiveCertName, "読み込み中...", StringComparison.Ordinal))
            {
                MgmtActiveCertName = loadError is null ? "未設定" : "取得失敗";
            }
        }
    }

    /// <summary>
    /// [ApplyCertificateLoadErrorState] SCR-041 の初期ロードまたは再読込が失敗した際に各表示領域から「読み込み中...」を解除しエラーを提示します。
    /// </summary>
    /// <param name="errorMessage">表示するエラーメッセージ。</param>
    private void ApplyCertificateLoadErrorState(string errorMessage)
    {
        CertStatusFeedback = errorMessage;
        IsCertFeedbackError = true;
        OperationFeedback = errorMessage;
        FtpsActiveCertName = "取得失敗";
        MgmtActiveCertName = "取得失敗";
        HasNoCertificates = CertificateRows.Count == 0;
        if (HasNoCertificates)
        {
            CertificatesEmptyMessage = $"証明書一覧を取得できませんでした: {errorMessage}";
        }
    }

    /// <summary>
    /// [SelectCertTab] SCR-041 下段タブ（acme / manual）を切り替えます。
    /// </summary>
    /// <param name="tabKey">タブ識別子（"acme" または "manual"）。</param>
    [RelayCommand]
    public void SelectCertTab(string? tabKey)
    {
        IsCertTabAcme = !string.Equals(tabKey, "manual", StringComparison.OrdinalIgnoreCase);
        ClearManualCertError();
    }

    /// <summary>
    /// [LoadCertPemFromFileAsync] ローカルの .pem / .crt ファイルから公開証明書を読み込みプレビューを更新します。
    /// </summary>
    [RelayCommand]
    public async Task LoadCertPemFromFileAsync()
    {
        if (PickTextFileAsync is null) return;
        string? text = await PickTextFileAsync("PEM 証明書ファイルを選択 (.pem / .crt)");
        if (!string.IsNullOrWhiteSpace(text))
        {
            CertPem = text;
            PreviewManualCertificate();
        }
    }

    /// <summary>
    /// [LoadPrivateKeyPemFromFileAsync] ローカルの .key / .pem ファイルから秘密鍵を読み込みプレビューを更新します。
    /// </summary>
    [RelayCommand]
    public async Task LoadPrivateKeyPemFromFileAsync()
    {
        if (PickTextFileAsync is null) return;
        string? text = await PickTextFileAsync("PEM 秘密鍵ファイルを選択 (.key / .pem)");
        if (!string.IsNullOrWhiteSpace(text))
        {
            CertPrivateKeyPem = text;
            PreviewManualCertificate();
        }
    }

    /// <summary>
    /// [PreviewManualCertificate] 入力中の PEM 証明書および秘密鍵をローカル解析し、ドメイン・有効期限・鍵整合性プレビューを更新します。
    /// </summary>
    [RelayCommand]
    public void PreviewManualCertificate()
    {
        if (string.IsNullOrWhiteSpace(CertPem))
        {
            ManualCertPreviewSummary = "PEM 証明書を読み込むか貼り付けるとドメイン・有効期限・鍵整合性を表示します。";
            ManualCertPreviewColor = "#94A3B8";
            return;
        }

        CertificateMetadataPreview? meta = TlsCertificateHelper.ParseCertificatePem(CertPem);
        if (meta is null)
        {
            ManualCertPreviewSummary = "有効な PEM 証明書として解析できませんでした。形式をご確認ください。";
            ManualCertPreviewColor = "#FECACA";
            return;
        }

        string keyStatus = "秘密鍵未入力";
        bool keyError = false;
        if (!string.IsNullOrWhiteSpace(CertPrivateKeyPem))
        {
            (bool matched, string? errMsg, _) = TlsCertificateHelper.VerifyCertificateAndKeyMatch(CertPem, CertPrivateKeyPem);
            keyStatus = matched ? "一致 (OK)" : $"不一致 ({errMsg})";
            keyError = !matched;
        }

        int rem = TlsCertificateHelper.CalculateRemainingDays(meta.NotAfterUtc, DateTimeOffset.UtcNow);
        string expStr = FormatUiDateTime(meta.NotAfterUtc, "yyyy/MM/dd HH:mm:ss");
        ManualCertPreviewSummary =
            $"ドメイン: {string.Join(", ", meta.Domains)}\n" +
            $"発行者: {meta.Issuer}\n" +
            $"有効期限: {expStr}(残り {rem} 日)\n" +
            $"秘密鍵チェック: {keyStatus}";
        ManualCertPreviewColor = keyError || rem <= 0 ? "#FECACA" : (rem < 30 ? "#FDE68A" : "#86EFAC");
    }

    /// <summary>
    /// [ClearManualCertError] 手動インポートタブ内インライン検証エラー表示を消去します。
    /// </summary>
    private void ClearManualCertError() => ManualCertErrorMessage = string.Empty;

    /// <summary>
    /// [SetManualCertErrors] 複数のエラーメッセージを箇条書き（・...）形式で手動インポートタブ上部へ表示します。
    /// </summary>
    /// <param name="errors">表示するエラーメッセージ一覧。</param>
    private void SetManualCertErrors(IEnumerable<string> errors)
    {
        string[] lines = errors
            .Select(e => (e ?? string.Empty).Trim().TrimStart('・', '•').Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .Distinct(StringComparer.Ordinal)
            .Select(e => $"・{e}")
            .ToArray();
        ManualCertErrorMessage = lines.Length == 0 ? string.Empty : string.Join("\n", lines);
    }

    /// <summary>
    /// [ValidateManualCertInputs] 手動インポート入力欄の必須項目および PEM ヘッダー形式を事前検証します。
    /// </summary>
    /// <returns>日本語エラーメッセージ一覧（正常時は空）。</returns>
    private IReadOnlyList<string> ValidateManualCertInputs()
    {
        var errors = new List<string>();
        string name = (CertName ?? string.Empty).Trim();
        string certPem = (CertPem ?? string.Empty).Trim();
        string keyPem = (CertPrivateKeyPem ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(name))
        {
            errors.Add("証明書表示名を入力してください。");
        }
        else if (name.Length > 256)
        {
            errors.Add("証明書表示名は 256 文字以内で入力してください。");
        }

        if (string.IsNullOrEmpty(certPem))
        {
            errors.Add("PEM 証明書を入力してください。");
        }
        else if (!certPem.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
        {
            errors.Add("PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。");
        }

        if (string.IsNullOrEmpty(keyPem))
        {
            errors.Add("PEM 秘密鍵を入力してください。");
        }
        else if (!keyPem.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
        {
            errors.Add("PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。");
        }

        return errors;
    }

    /// <summary>
    /// [UploadCertificateAsync] PEM 形式の手動インポート証明書および秘密鍵を管理 API へ登録します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task UploadCertificateAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearManualCertError();
        IReadOnlyList<string> validationErrors = ValidateManualCertInputs();
        if (validationErrors.Count > 0)
        {
            SetManualCertErrors(validationErrors);
            return;
        }

        bool affectsMgmt = ManualCertApplyImmediately && IsManagementUsage(ManualCertUsage);
        if (affectsMgmt)
        {
            MarkManagementTlsSwitchPending();
        }

        bool ok = await _apiClient.UploadCertificateAsync(
            CertName,
            ManualCertUsage,
            CertPem,
            CertPrivateKeyPem,
            ct,
            isActive: ManualCertApplyImmediately);
        if (!ok)
        {
            if (affectsMgmt && !IsManagementTlsCertSwitched)
            {
                _isManagementTlsSwitchPending = false;
                _managementTlsSwitchStartedUtc = null;
            }
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "証明書のインポートに失敗しました。"];
            SetManualCertErrors(apiErrors);
            return;
        }

        ClearManualCertError();
        CertStatusFeedback = $"証明書 '{CertName}' をインポートしました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
        await LoadCertificatesCoreAsync(loadDraft: false, ct);
    });

    /// <summary>
    /// [LoadAcmeWizardDraftAsync] サーバーへ永続化された ACME ウィザードドラフト・DNS-01 待機状態・再利用 EAB を復元します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task LoadAcmeWizardDraftAsync(CancellationToken ct = default)
    {
        DesktopAcmeWizardDraftResponse? draft = await _apiClient.GetAcmeWizardDraftAsync(ct);
        if (draft is null)
        {
            return;
        }

        _savedZeroSslEabKid = draft.SavedZeroSslEabKid;
        _savedZeroSslEabHmacKey = draft.SavedZeroSslEabHmacKey;
        HasSavedZeroSslEab = draft.HasSavedZeroSslEab
            && !string.IsNullOrWhiteSpace(_savedZeroSslEabKid)
            && !string.IsNullOrWhiteSpace(_savedZeroSslEabHmacKey);

        if (!draft.HasDraft || draft.Payload is null)
        {
            _acmeWizardResumedAtUtc = null;
            RefreshAcmeWizardTimestampTexts();
            return;
        }

        _suppressAcmeDraftAutoSave = true;
        try
        {
            DesktopAcmeWizardPayload p = draft.Payload;
            AcmeProvider = string.IsNullOrWhiteSpace(p.AcmeProvider) ? "LetsEncrypt" : p.AcmeProvider;
            AcmeCustomDirectoryUrl = p.CustomDirectoryUrl ?? string.Empty;
            AcmeEabKid = draft.EabKid ?? string.Empty;
            AcmeEabHmacKey = draft.EabHmacKey ?? string.Empty;
            AcmeUsage = string.IsNullOrWhiteSpace(p.Usage) ? "Ftps" : p.Usage;
            AcmeCertName = p.CertName ?? string.Empty;
            AcmeEmail = p.Email ?? string.Empty;
            AcmeDomainsText = p.DomainsText ?? string.Empty;
            AcmeChallengeType = string.IsNullOrWhiteSpace(p.ChallengeType) ? "Http01BuiltIn" : p.ChallengeType;
            AcmeHttpPort = p.HttpPort > 0 ? p.HttpPort : 80;
            AcmeWebrootPath = p.WebrootPath ?? string.Empty;
            AcmeUseReverseProxyOnly = p.UseReverseProxyOnly;
            IsAcmeHookBuilderMode = p.IsHookBuilderMode;
            AcmeHookChallengeType = string.IsNullOrWhiteSpace(p.HookChallengeType) ? "dns-01" : p.HookChallengeType;
            AcmeHookCreateScriptPath = p.HookCreateScriptPath ?? string.Empty;
            AcmeHookCleanupScriptPath = p.HookCleanupScriptPath ?? string.Empty;
            AcmeHookArguments = p.HookArguments ?? string.Empty;
            AcmeHookSelectedTemplate = string.IsNullOrWhiteSpace(p.HookSelectedTemplate) ? AcmeHookTemplateKind.WindowsDns : p.HookSelectedTemplate;
            HookDnsServer = p.HookDnsServer ?? "192.168.1.10";
            HookDnsZone = p.HookDnsZone ?? "example.com";
            HookTsigKeyPath = p.HookTsigKeyPath ?? @"C:\JinraiFTPD\keys\acme-tsig.key";
            HookNsupdatePath = p.HookNsupdatePath ?? @"C:\Program Files\ISC BIND 9\bin\nsupdate.exe";
            HookHttpTransferMethod = string.IsNullOrWhiteSpace(p.HookHttpTransferMethod) ? "Smb" : p.HookHttpTransferMethod;
            HookRemoteWebrootPath = p.HookRemoteWebrootPath ?? @"\\web-pc\webroot";
            HookScpSshKeyPath = p.HookScpSshKeyPath ?? @"C:\JinraiFTPD\keys\id_ed25519";
            HookTeraTermHost = p.HookTeraTermHost ?? "192.168.1.20";
            HookTeraTermPort = p.HookTeraTermPort > 0 ? p.HookTeraTermPort : 22;
            HookTeraTermUsername = p.HookTeraTermUsername ?? "acme";
            HookTeraTermAuthMode = string.IsNullOrWhiteSpace(p.HookTeraTermAuthMode) ? "KeyFile" : p.HookTeraTermAuthMode;
            HookTeraTermKeyFilePath = p.HookTeraTermKeyFilePath ?? @"C:\JinraiFTPD\keys\id_ed25519";
            HookTeraTermPasswordFilePath = p.HookTeraTermPasswordFilePath ?? string.Empty;
            HookTeraTermMacroExePath = p.HookTeraTermMacroExePath ?? AcmeHookScriptGenerator.DefaultTeraTermMacroExePath;
            HookTeraTermRemoteWebrootPath = p.HookTeraTermRemoteWebrootPath ?? "/var/www/html";
            HookTeraTermRemoteTsigKeyPath = p.HookTeraTermRemoteTsigKeyPath ?? "/etc/bind/acme-tsig.key";
            HookGenericChallengeType = string.IsNullOrWhiteSpace(p.HookGenericChallengeType) ? "dns-01" : p.HookGenericChallengeType;
            AcmeHookDeployDirectory = p.HookDeployDirectory ?? AcmeHookScriptGenerator.DefaultDeployDirectory;
            AcmeAutoRenewEnabled = p.AutoRenewEnabled;
            AcmeRenewBeforeDays = p.RenewBeforeDays > 0 ? p.RenewBeforeDays : 30;
            AcmeApplyImmediately = p.ApplyImmediately;

            AcmeWizardStep = Math.Clamp(draft.CurrentStep, 1, 4);
            if (AcmeWizardStep == 4)
            {
                RebuildAcmeWizardSummary();
            }

            if (draft.PendingCertificateId is { } pendingId && draft.PendingDnsChallenges.Count > 0)
            {
                UpdatePendingDnsChallenges(pendingId, draft.PendingDnsChallenges);
            }

            _acmeWizardResumedAtUtc = draft.UpdatedAtUtc;
            _acmeWizardLastSavedAtUtc = draft.UpdatedAtUtc;
            RefreshAcmeWizardTimestampTexts();
        }
        finally
        {
            _suppressAcmeDraftAutoSave = false;
        }
    }

    /// <summary>
    /// [SaveAcmeWizardDraftNowAsync] 現在のウィザード入力内容をサーバーの SQLite ドラフトへ即座に保存します（ZeroSSL API キーは送信しません）。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task SaveAcmeWizardDraftNowAsync(CancellationToken ct = default)
    {
        if (_suppressAcmeDraftAutoSave)
        {
            return;
        }

        _acmeDraftDebounceCts?.Cancel();
        DesktopAcmeWizardDraftSaveResponse? saved = await _apiClient.SaveAcmeWizardDraftAsync(
            AcmeWizardStep,
            BuildCurrentAcmeWizardPayload(),
            string.IsNullOrWhiteSpace(AcmeEabKid) ? null : AcmeEabKid.Trim(),
            string.IsNullOrWhiteSpace(AcmeEabHmacKey) ? null : AcmeEabHmacKey.Trim(),
            ct);

        if (saved is not null)
        {
            _acmeWizardLastSavedAtUtc = saved.UpdatedAtUtc;
            await InvokeOnUiThreadAsync(RefreshAcmeWizardTimestampTexts);
        }
    }

    /// <summary>
    /// [RequestAbortAcmeWizard] 「ウィザードを中止」確認ダイアログを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestAbortAcmeWizard()
    {
        IsAcmeWizardAbortConfirmOpen = true;
    }

    /// <summary>
    /// [CancelAbortAcmeWizard] ウィザード中止確認ダイアログを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelAbortAcmeWizard()
    {
        IsAcmeWizardAbortConfirmOpen = false;
    }

    /// <summary>
    /// [ConfirmAbortAcmeWizardAsync] DELETE /api/v1/certificates/acme/wizard-draft を実行し、入力内容および DNS-01 待機状態を完全初期化します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmAbortAcmeWizardAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsAcmeWizardAbortConfirmOpen = false;
        PauseAcmeProgressPolling();
        bool ok = await _apiClient.DeleteAcmeWizardDraftAsync(ct);
        if (!ok)
        {
            CertStatusFeedback = _apiClient.LastErrorMessage ?? "ウィザードの中止処理に失敗しました。";
            IsCertFeedbackError = true;
            OperationFeedback = CertStatusFeedback;
            return;
        }

        ClearLocalAcmeProgressUi();
        SelectedProgressCertificateId = null;
        SyncCertificateRowProgressSelection();
        ClearCertErrorDetails();
        ResetAcmeWizardToInitialState();
        CertStatusFeedback = "ウィザードを中止し、入力内容・検証進捗および待機中の DNS-01 チャレンジをリセットしました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
        await LoadCertificatesCoreAsync(loadDraft: false, ct);
    });

    /// <summary>
    /// [ReuseSavedZeroSslEab] 保持されている直近の ZeroSSL EAB 認証情報を入力欄へ補完します。
    /// </summary>
    [RelayCommand]
    public void ReuseSavedZeroSslEab()
    {
        if (!HasSavedZeroSslEab || string.IsNullOrWhiteSpace(_savedZeroSslEabKid) || string.IsNullOrWhiteSpace(_savedZeroSslEabHmacKey))
        {
            return;
        }

        _suppressAcmeDraftAutoSave = true;
        try
        {
            AcmeEabKid = _savedZeroSslEabKid;
            AcmeEabHmacKey = _savedZeroSslEabHmacKey;
        }
        finally
        {
            _suppressAcmeDraftAutoSave = false;
        }

        IsZeroSslEabFetchError = false;
        ZeroSslEabFetchMessage = "前回取得した ZeroSSL EAB 認証情報を入力欄へセットしました。";
        _ = SaveAcmeWizardDraftNowAsync();
    }

    private DesktopAcmeWizardPayload BuildCurrentAcmeWizardPayload() => new(
        AcmeProvider: AcmeProvider,
        CustomDirectoryUrl: AcmeCustomDirectoryUrl,
        Usage: AcmeUsage,
        CertName: AcmeCertName,
        Email: AcmeEmail,
        DomainsText: AcmeDomainsText,
        ChallengeType: AcmeChallengeType,
        HttpPort: AcmeHttpPort,
        WebrootPath: AcmeWebrootPath,
        UseReverseProxyOnly: AcmeUseReverseProxyOnly,
        IsHookBuilderMode: IsAcmeHookBuilderMode,
        HookChallengeType: AcmeHookChallengeType,
        HookCreateScriptPath: AcmeHookCreateScriptPath,
        HookCleanupScriptPath: AcmeHookCleanupScriptPath,
        HookArguments: AcmeHookArguments,
        HookSelectedTemplate: AcmeHookSelectedTemplate,
        HookDnsServer: HookDnsServer,
        HookDnsZone: HookDnsZone,
        HookTsigKeyPath: HookTsigKeyPath,
        HookNsupdatePath: HookNsupdatePath,
        HookHttpTransferMethod: HookHttpTransferMethod,
        HookRemoteWebrootPath: HookRemoteWebrootPath,
        HookScpSshKeyPath: HookScpSshKeyPath,
        HookTeraTermHost: HookTeraTermHost,
        HookTeraTermPort: HookTeraTermPort,
        HookTeraTermUsername: HookTeraTermUsername,
        HookTeraTermAuthMode: HookTeraTermAuthMode,
        HookTeraTermKeyFilePath: HookTeraTermKeyFilePath,
        HookTeraTermMacroExePath: HookTeraTermMacroExePath,
        HookTeraTermRemoteWebrootPath: HookTeraTermRemoteWebrootPath,
        HookTeraTermRemoteTsigKeyPath: HookTeraTermRemoteTsigKeyPath,
        HookGenericChallengeType: HookGenericChallengeType,
        HookDeployDirectory: AcmeHookDeployDirectory,
        AutoRenewEnabled: AcmeAutoRenewEnabled,
        RenewBeforeDays: AcmeRenewBeforeDays,
        ApplyImmediately: AcmeApplyImmediately,
        HookTeraTermPasswordFilePath: HookTeraTermPasswordFilePath);

    private void ResetAcmeWizardToInitialState()
    {
        _suppressAcmeDraftAutoSave = true;
        try
        {
            _acmeDraftDebounceCts?.Cancel();
            AcmeProvider = "LetsEncrypt";
            AcmeCustomDirectoryUrl = string.Empty;
            AcmeEabKid = string.Empty;
            AcmeEabHmacKey = string.Empty;
            ZeroSslApiKey = string.Empty;
            ZeroSslEabFetchMessage = string.Empty;
            IsZeroSslEabFetchError = false;
            AcmeCertName = string.Empty;
            AcmeEmail = string.Empty;
            AcmeDomainsText = string.Empty;
            AcmeUsage = "Ftps";
            AcmeChallengeType = "Http01BuiltIn";
            AcmeHttpPort = 80;
            AcmeWebrootPath = string.Empty;
            AcmeUseReverseProxyOnly = false;
            IsAcmeHookBuilderMode = false;
            AcmeHookChallengeType = "dns-01";
            AcmeHookCreateScriptPath = string.Empty;
            AcmeHookCleanupScriptPath = string.Empty;
            AcmeHookArguments = string.Empty;
            AcmeHookSelectedTemplate = AcmeHookTemplateKind.WindowsDns;
            HookDnsServer = "192.168.1.10";
            HookDnsZone = "example.com";
            HookTsigKeyPath = @"C:\JinraiFTPD\keys\acme-tsig.key";
            HookNsupdatePath = @"C:\Program Files\ISC BIND 9\bin\nsupdate.exe";
            HookHttpTransferMethod = "Smb";
            HookRemoteWebrootPath = @"\\web-pc\webroot";
            HookScpSshKeyPath = @"C:\JinraiFTPD\keys\id_ed25519";
            HookTeraTermHost = "192.168.1.20";
            HookTeraTermPort = 22;
            HookTeraTermUsername = "acme";
            HookTeraTermAuthMode = "KeyFile";
            HookTeraTermKeyFilePath = @"C:\JinraiFTPD\keys\id_ed25519";
            HookTeraTermPasswordFilePath = string.Empty;
            HookTeraTermMacroExePath = AcmeHookScriptGenerator.DefaultTeraTermMacroExePath;
            HookTeraTermRemoteWebrootPath = "/var/www/html";
            HookTeraTermRemoteTsigKeyPath = "/etc/bind/acme-tsig.key";
            HookGenericChallengeType = "dns-01";
            AcmeHookDeployDirectory = AcmeHookScriptGenerator.DefaultDeployDirectory;
            AcmeHookBuilderFeedback = string.Empty;
            AcmeAutoRenewEnabled = true;
            AcmeRenewBeforeDays = 30;
            AcmeApplyImmediately = true;
            AcmeWizardStepError = string.Empty;
            AcmeWizardStep = 1;
            IsAcmeWizardAbortConfirmOpen = false;
            UpdatePendingDnsChallenges(null, []);
            _acmeWizardResumedAtUtc = null;
            _acmeWizardLastSavedAtUtc = null;
            RefreshAcmeWizardTimestampTexts();
            RebuildAcmeWizardSummary();
        }
        finally
        {
            _suppressAcmeDraftAutoSave = false;
        }
    }

    private void RefreshAcmeWizardTimestampTexts()
    {
        if (_acmeWizardResumedAtUtc is { } resumed)
        {
            HasAcmeWizardResumeBanner = true;
            AcmeWizardResumeBannerText = $"前回の作業途中から再開しています(最終保存: {FormatUiDateTime(resumed, "yyyy/MM/dd HH:mm:ss")})";
        }
        else
        {
            HasAcmeWizardResumeBanner = false;
            AcmeWizardResumeBannerText = string.Empty;
        }

        AcmeWizardAutoSaveStatusText = _acmeWizardLastSavedAtUtc is { } saved
            ? $"自動保存済み {FormatUiDateTime(saved, "HH:mm:ss")}"
            : string.Empty;
    }

    private void ScheduleAcmeDraftAutoSave()
    {
        if (_suppressAcmeDraftAutoSave)
        {
            return;
        }

        _acmeDraftDebounceCts?.Cancel();
        _acmeDraftDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _acmeDraftDebounceCts = cts;
        CancellationToken token = cts.Token;
        TimeSpan delay = AcmeDraftAutoSaveDebounceDelay;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token);
                if (!token.IsCancellationRequested)
                {
                    await SaveAcmeWizardDraftNowAsync(token);
                }
            }
            catch (OperationCanceledException)
            {
                // Debounced out
            }
            catch
            {
                // Background auto-save errors are non-fatal
            }
        }, CancellationToken.None);
    }

    /// <summary>
    /// [SelectAcmeChallenge] SCR-041 ウィザード Step 2 のカード選択からチャレンジ方式を更新します。
    /// </summary>
    /// <param name="challengeType">選択するチャレンジ方式識別子。</param>
    [RelayCommand]
    public void SelectAcmeChallenge(string? challengeType)
    {
        if (string.IsNullOrWhiteSpace(challengeType)) return;
        AcmeChallengeType = challengeType.Trim();
        AcmeWizardStepError = string.Empty;
        if (AcmeChallengeType == "Dns01Manual")
        {
            AcmeAutoRenewEnabled = false;
        }
        ScheduleAcmeDraftAutoSave();
    }

    /// <summary>
    /// [AcmeWizardPrev] SCR-041 ウィザードを前のステップへ戻します。
    /// </summary>
    [RelayCommand]
    public void AcmeWizardPrev()
    {
        AcmeWizardStepError = string.Empty;
        if (AcmeWizardStep > 1)
        {
            AcmeWizardStep--;
            _ = SaveAcmeWizardDraftNowAsync();
        }
    }

    /// <summary>
    /// [AcmeWizardNext] 現在ステップの入力内容を検証し、問題がなければ次のステップへ進みます。
    /// </summary>
    [RelayCommand]
    public void AcmeWizardNext()
    {
        AcmeValidationResult check = ValidateCurrentAcmeWizardStep(AcmeWizardStep);
        if (!check.IsValid)
        {
            AcmeWizardStepError = string.Join("\n", check.Errors);
            return;
        }

        AcmeWizardStepError = string.Empty;
        if (AcmeWizardStep < 4)
        {
            AcmeWizardStep++;
            if (AcmeWizardStep == 4)
            {
                RebuildAcmeWizardSummary();
            }
            _ = SaveAcmeWizardDraftNowAsync();
        }
    }

    /// <summary>
    /// [GoToAcmeWizardStep] 既に通過済みのステップへ戻る際にウィザードステップを切り替えます。
    /// </summary>
    /// <param name="stepText">移動先のステップ番号文字列（1〜4）。</param>
    [RelayCommand]
    public void GoToAcmeWizardStep(string? stepText)
    {
        if (!int.TryParse(stepText, out int targetStep) || targetStep < 1 || targetStep >= AcmeWizardStep)
        {
            return;
        }

        AcmeWizardStepError = string.Empty;
        AcmeWizardStep = targetStep;
        _ = SaveAcmeWizardDraftNowAsync();
    }

    /// <summary>
    /// [SetAcmeHookMode] 外部フックスクリプト設定のモード A（直接パス指定）とモード B（生成ビルダー）を切り替えます。
    /// </summary>
    /// <param name="mode">"Builder" または "Direct"。</param>
    [RelayCommand]
    public void SetAcmeHookMode(string? mode)
    {
        IsAcmeHookBuilderMode = string.Equals(mode, "Builder", StringComparison.OrdinalIgnoreCase);
        if (IsAcmeHookBuilderMode)
        {
            RegenerateAcmeHookScripts();
        }
        ScheduleAcmeDraftAutoSave();
    }

    /// <summary>
    /// [SelectZeroSslEabFetchMode] ZeroSSL EAB 自動取得の方式（email / apiKey）を切り替えます。
    /// </summary>
    /// <param name="mode">取得モード（"email" または "apiKey"）。</param>
    [RelayCommand]
    public void SelectZeroSslEabFetchMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return;
        ZeroSslEabFetchMode = string.Equals(mode.Trim(), "apiKey", StringComparison.OrdinalIgnoreCase)
            ? "apiKey"
            : "email";
        ZeroSslEabFetchMessage = string.Empty;
        IsZeroSslEabFetchError = false;
    }

    /// <summary>
    /// [FetchZeroSslEabAsync] バックエンド API 経由で ZeroSSL の EAB KID / HMAC Key を自動取得し入力欄へ反映します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task FetchZeroSslEabAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        string mode = IsZeroSslEabApiKeyMode ? "apiKey" : "email";
        string email = AcmeEmail.Trim();
        string apiKey = ZeroSslApiKey.Trim();

        if (mode == "email")
        {
            if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || !email.Contains('.'))
            {
                IsZeroSslEabFetchError = true;
                ZeroSslEabFetchMessage = "Step 1 右側の「連絡先メールアドレス」欄へ有効なメールアドレスを入力してから実行してください。";
                return;
            }
        }
        else if (string.IsNullOrWhiteSpace(apiKey))
        {
            IsZeroSslEabFetchError = true;
            ZeroSslEabFetchMessage = "ZeroSSL API キーを入力してから実行してください。";
            return;
        }

        IsFetchingZeroSslEab = true;
        IsZeroSslEabFetchError = false;
        ZeroSslEabFetchMessage = "ZeroSSL から EAB 認証情報を取得しています...";
        try
        {
            DesktopZeroSslEabResult? res = await _apiClient.FetchZeroSslEabAsync(
                mode,
                mode == "email" ? email : null,
                mode == "apiKey" ? apiKey : null,
                ct);

            if (res is null)
            {
                string err = _apiClient.LastErrorMessage ?? "ZeroSSL EAB の自動取得に失敗しました。";
                IsZeroSslEabFetchError = true;
                ZeroSslEabFetchMessage = $"{err} 下部の「ZeroSSL 管理画面から手動で EAB を取得する手順」もご確認ください。";
                OperationFeedback = ZeroSslEabFetchMessage;
                return;
            }

            AcmeEabKid = res.EabKid;
            AcmeEabHmacKey = res.EabHmacKey;
            _savedZeroSslEabKid = res.EabKid;
            _savedZeroSslEabHmacKey = res.EabHmacKey;
            HasSavedZeroSslEab = true;
            IsZeroSslEabFetchError = false;
            ZeroSslEabFetchMessage = "ZeroSSL EAB 認証情報を自動取得し、上の EAB KID / HMAC Key 欄へセットしました。";
            OperationFeedback = ZeroSslEabFetchMessage;
            await SaveAcmeWizardDraftNowAsync(ct);
        }
        finally
        {
            IsFetchingZeroSslEab = false;
        }
    });

    /// <summary>
    /// [ApplyHookDeployPaths] 配置先フォルダから create / cleanup スクリプトパスを自動生成しフック設定欄へセットします。
    /// </summary>
    [RelayCommand]
    public void ApplyHookDeployPaths()
    {
        AcmeHookDeployPaths paths = AcmeHookScriptGenerator.BuildDeployPaths(
            AcmeHookDeployDirectory,
            AcmeHookSelectedTemplate,
            HookGenericChallengeType);
        AcmeHookCreateScriptPath = paths.CreateScriptPath;
        AcmeHookCleanupScriptPath = paths.CleanupScriptPath;
        AcmeHookChallengeType = paths.ChallengeType;
        AcmeHookBuilderFeedback = $"フック設定へ自動セットしました ({paths.ChallengeType}): create={paths.CreateScriptPath} / cleanup={paths.CleanupScriptPath}";
        CertStatusFeedback = $"外部フック設定へ配置パスを反映しました ({paths.ChallengeType})";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
        _ = SaveAcmeWizardDraftNowAsync();
    }

    /// <summary>
    /// [CopyGeneratedHookFileAsync] 生成されたサンプルスクリプトの指定ファイル内容をクリップボードへコピーします。
    /// </summary>
    /// <param name="file">コピー対象の生成ファイル。</param>
    [RelayCommand]
    public async Task CopyGeneratedHookFileAsync(AcmeHookGeneratedFile? file)
    {
        if (file is null) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(file.Content);
        }

        AcmeHookBuilderFeedback = $"{file.FileName} の内容をクリップボードへコピーしました。";
        OperationFeedback = AcmeHookBuilderFeedback;
    }

    /// <summary>
    /// [SaveGeneratedHookFileAsync] 生成されたサンプルスクリプトの指定ファイルを保存ダイアログ経由で保存します。
    /// </summary>
    /// <param name="file">保存対象の生成ファイル。</param>
    [RelayCommand]
    public async Task SaveGeneratedHookFileAsync(AcmeHookGeneratedFile? file)
    {
        if (file is null) return;
        if (SaveTextFileAsync is null)
        {
            AcmeHookBuilderFeedback = "ファイル保存ダイアログは現在の環境では利用できません。";
            return;
        }

        bool saved = await SaveTextFileAsync(file.FileName, file.Content);
        if (saved)
        {
            AcmeHookBuilderFeedback = $"{file.FileName} を保存しました。";
            OperationFeedback = AcmeHookBuilderFeedback;
        }
    }

    /// <summary>
    /// [ValidateCurrentAcmeWizardStep] 指定されたウィザードステップ番号の入力を検証します。
    /// </summary>
    private AcmeValidationResult ValidateCurrentAcmeWizardStep(int step)
    {
        IReadOnlyList<string> domains = TlsCertificateHelper.ParseCommaSeparatedDomains(AcmeDomainsText);
        return step switch
        {
            1 => AcmeHookScriptGenerator.ValidateWizardStep1(
                AcmeProvider,
                AcmeCustomDirectoryUrl,
                AcmeEmail,
                AcmeEabKid,
                AcmeEabHmacKey,
                domains,
                AcmeUsage),
            2 => AcmeHookScriptGenerator.ValidateWizardStep2(AcmeChallengeType, domains),
            3 => AcmeHookScriptGenerator.ValidateWizardStep3(
                AcmeChallengeType,
                new AcmeChallengeConfigModel(
                    HttpPort: AcmeHttpPort,
                    WebrootPath: AcmeWebrootPath,
                    UseReverseProxyOnly: AcmeUseReverseProxyOnly,
                    CreateScriptPath: AcmeHookCreateScriptPath,
                    CleanupScriptPath: AcmeHookCleanupScriptPath,
                    HookArguments: AcmeHookArguments,
                    HookChallengeType: AcmeHookChallengeType),
                domains),
            _ => new AcmeValidationResult(true, []),
        };
    }

    /// <summary>
    /// [RebuildAcmeWizardSummary] Step 4 に表示する設定内容確認サマリー文字列を再構築します。
    /// </summary>
    private void RebuildAcmeWizardSummary()
    {
        IReadOnlyList<string> domains = TlsCertificateHelper.ParseCommaSeparatedDomains(AcmeDomainsText);
        string caSummary = AcmeProvider == "Custom" ? $"Custom ({AcmeCustomDirectoryUrl.Trim()})" : AcmeProvider;
        string challengeSummary = AcmeChallengeType switch
        {
            "Http01BuiltIn" => $"HTTP-01 内蔵待受 (ポート: {AcmeHttpPort})",
            "Http01Webroot" => AcmeUseReverseProxyOnly ? "HTTP-01 リバースプロキシ専用" : $"HTTP-01 Webroot ({AcmeWebrootPath.Trim()})",
            "Dns01Manual" => "DNS-01 手動 TXT レコード登録(2ステップ)",
            "ExternalHook" => $"外部フックスクリプト ({AcmeHookChallengeType}: {AcmeHookCreateScriptPath.Trim()})",
            _ => AcmeChallengeType,
        };

        var sb = new StringBuilder();
        sb.AppendLine($"CA プロバイダ : {caSummary}");
        sb.AppendLine($"証明書表示名  : {(string.IsNullOrWhiteSpace(AcmeCertName) ? "(自動命名)" : AcmeCertName.Trim())}");
        sb.AppendLine($"適用用途      : {AcmeUsage}");
        sb.AppendLine($"連絡先メール  : {AcmeEmail.Trim()}");
        sb.AppendLine($"対象ドメイン  : {(domains.Count > 0 ? string.Join(", ", domains) : "-")}");
        sb.Append($"認証方式・詳細: {challengeSummary}");
        if (AcmeChallengeType == "ExternalHook" && !string.IsNullOrWhiteSpace(AcmeHookCleanupScriptPath))
        {
            sb.Append($"\nCleanupフック : {AcmeHookCleanupScriptPath.Trim()}");
        }
        AcmeWizardSummaryText = sb.ToString();
    }

    /// <summary>
    /// [RegenerateAcmeHookScripts] 現在のビルダー設定からサンプルスクリプト群を再生成してプレビューを更新します。
    /// </summary>
    public void RegenerateAcmeHookScripts()
    {
        var opts = new AcmeHookScriptOptions
        {
            DnsServer = HookDnsServer,
            DnsZone = HookDnsZone,
            TsigKeyPath = HookTsigKeyPath,
            NsupdatePath = HookNsupdatePath,
            HttpTransferMethod = HookHttpTransferMethod,
            RemoteWebrootPath = HookRemoteWebrootPath,
            ScpSshKeyPath = HookScpSshKeyPath,
            TeraTermHost = HookTeraTermHost,
            TeraTermPort = HookTeraTermPort,
            TeraTermUsername = HookTeraTermUsername,
            TeraTermAuthMode = HookTeraTermAuthMode,
            TeraTermKeyFilePath = HookTeraTermKeyFilePath,
            TeraTermPasswordFilePath = HookTeraTermPasswordFilePath,
            TeraTermMacroExePath = HookTeraTermMacroExePath,
            TeraTermRemoteWebrootPath = HookTeraTermRemoteWebrootPath,
            TeraTermRemoteTsigKeyPath = HookTeraTermRemoteTsigKeyPath,
            GenericChallengeType = HookGenericChallengeType,
        };

        AcmeHookScriptResult res = AcmeHookScriptGenerator.Generate(AcmeHookSelectedTemplate, opts);
        AcmeHookSecurityNotice = res.SecurityNotice;
        GeneratedAcmeHookFiles.Clear();
        foreach (AcmeHookGeneratedFile f in res.Files)
        {
            GeneratedAcmeHookFiles.Add(f);
        }
    }

    partial void OnSelectedAcmeHookTemplateOptionChanged(AcmeHookTemplateOption value)
    {
        if (value is not null && !string.Equals(AcmeHookSelectedTemplate, value.Key, StringComparison.Ordinal))
        {
            AcmeHookSelectedTemplate = value.Key;
        }
    }

    partial void OnAcmeHookSelectedTemplateChanged(string value)
    {
        AcmeHookTemplateOption? matched = AcmeHookTemplateOptions.FirstOrDefault(o => string.Equals(o.Key, value, StringComparison.Ordinal));
        if (matched is not null && !Equals(SelectedAcmeHookTemplateOption, matched))
        {
            SelectedAcmeHookTemplateOption = matched;
        }
        RegenerateAcmeHookScripts();
        ScheduleAcmeDraftAutoSave();
    }

    partial void OnAcmeProviderChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeCustomDirectoryUrlChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeEabKidChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeEabHmacKeyChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeCertNameChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeEmailChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeDomainsTextChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeUsageChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeHttpPortChanged(int value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeWebrootPathChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeUseReverseProxyOnlyChanged(bool value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeHookChallengeTypeChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeHookCreateScriptPathChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeHookCleanupScriptPathChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeHookArgumentsChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeHookDeployDirectoryChanged(string value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeAutoRenewEnabledChanged(bool value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeRenewBeforeDaysChanged(int value) => ScheduleAcmeDraftAutoSave();
    partial void OnAcmeApplyImmediatelyChanged(bool value) => ScheduleAcmeDraftAutoSave();

    partial void OnHookDnsServerChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookDnsZoneChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTsigKeyPathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookNsupdatePathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookHttpTransferMethodChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookRemoteWebrootPathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookScpSshKeyPathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermHostChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermPortChanged(int value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermUsernameChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermAuthModeChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermKeyFilePathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermPasswordFilePathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermMacroExePathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermRemoteWebrootPathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookTeraTermRemoteTsigKeyPathChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }
    partial void OnHookGenericChallengeTypeChanged(string value) { RegenerateAcmeHookScripts(); ScheduleAcmeDraftAutoSave(); }

    /// <summary>
    /// [SubmitAcmeOrderAsync] ACME v2 無料証明書取得オーダーを送信し、結果に応じて発行反映または DNS-01 待機パネルを表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SubmitAcmeOrderAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        foreach (int step in new[] { 1, 2, 3 })
        {
            AcmeValidationResult check = ValidateCurrentAcmeWizardStep(step);
            if (!check.IsValid)
            {
                AcmeWizardStep = step;
                AcmeWizardStepError = string.Join("\n", check.Errors);
                return;
            }
        }
        AcmeWizardStepError = string.Empty;
        ClearCertErrorDetails();
        IsAcmeSubmitting = true;
        IsAcmeVerifying = true;
        AcmeBusyMessage = "ACME 検証ジョブを開始しています...";
        CertStatusFeedback = AcmeBusyMessage;
        IsCertFeedbackError = false;
        bool affectsMgmt = IsManagementUsage(AcmeUsage) && AcmeApplyImmediately;
        _pendingAcmeJobAppliesManagementTls = affectsMgmt;
        if (affectsMgmt && AcmeChallengeType != "Dns01Manual")
        {
            MarkManagementTlsSwitchPending();
        }
        bool startedBackground = false;
        try
        {
            IReadOnlyList<string> domains = TlsCertificateHelper.ParseCommaSeparatedDomains(AcmeDomainsText);
            var payload = new
            {
                name = string.IsNullOrWhiteSpace(AcmeCertName) ? null : AcmeCertName.Trim(),
                usage = AcmeUsage,
                acmeProvider = AcmeProvider,
                customDirectoryUrl = string.IsNullOrWhiteSpace(AcmeCustomDirectoryUrl) ? null : AcmeCustomDirectoryUrl.Trim(),
                email = AcmeEmail.Trim(),
                domains,
                challengeType = AcmeChallengeType,
                eabKid = string.IsNullOrWhiteSpace(AcmeEabKid) ? null : AcmeEabKid.Trim(),
                eabHmacKey = string.IsNullOrWhiteSpace(AcmeEabHmacKey) ? null : AcmeEabHmacKey.Trim(),
                autoRenewEnabled = AcmeChallengeType != "Dns01Manual" && AcmeAutoRenewEnabled,
                renewBeforeDays = Math.Clamp(AcmeRenewBeforeDays, 1, 90),
                applyImmediately = AcmeApplyImmediately,
                challengeConfig = new
                {
                    httpPort = AcmeHttpPort,
                    webrootPath = string.IsNullOrWhiteSpace(AcmeWebrootPath) ? null : AcmeWebrootPath.Trim(),
                    useReverseProxyOnly = AcmeUseReverseProxyOnly,
                    createScriptPath = string.IsNullOrWhiteSpace(AcmeHookCreateScriptPath) ? null : AcmeHookCreateScriptPath.Trim(),
                    cleanupScriptPath = string.IsNullOrWhiteSpace(AcmeHookCleanupScriptPath) ? null : AcmeHookCleanupScriptPath.Trim(),
                    hookArguments = string.IsNullOrWhiteSpace(AcmeHookArguments) ? null : AcmeHookArguments.Trim(),
                    hookChallengeType = AcmeHookChallengeType,
                },
            };

            DesktopAcmeOrderResult? res = await _apiClient.OrderAcmeCertificateAsync(payload, ct);
            if (res is null)
            {
                if (_apiClient.LastStartedAcmeProgress is { HasProgress: true } started)
                {
                    startedBackground = string.Equals(started.Status, "Running", StringComparison.OrdinalIgnoreCase);
                    if (started.CertificateId is { } startedCid)
                    {
                        SelectedProgressCertificateId = startedCid;
                        SyncCertificateRowProgressSelection();
                    }
                    ApplyAcmeVerificationProgress(started, allowCompletionReload: false);
                    if (startedBackground)
                    {
                        StartAcmeProgressPolling();
                    }
                    CertStatusFeedback = started.SummaryMessage ?? "バックグラウンドで ACME 検証を実行中です...";
                    IsCertFeedbackError = false;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                _pendingAcmeJobAppliesManagementTls = false;
                ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "ACME 証明書の取得に失敗しました。", _apiClient.LastAcmeError);
                return;
            }

            _pendingAcmeJobAppliesManagementTls = false;
            ClearCertErrorDetails();
            UpdatePendingDnsChallenges(res.Certificate.Id, res.PendingDnsChallenges);
            if (res.PendingDnsChallenges.Count > 0)
            {
                await SaveAcmeWizardDraftNowAsync(ct);
            }
            else
            {
                ResetAcmeWizardToInitialState();
            }
            CertStatusFeedback = res.Message;
            IsCertFeedbackError = false;
            OperationFeedback = res.Message;
            await LoadCertificatesCoreAsync(loadDraft: false, ct);
        }
        finally
        {
            IsAcmeSubmitting = false;
            if (!startedBackground)
            {
                IsAcmeVerifying = false;
                AcmeBusyMessage = string.Empty;
            }
        }
    });

    /// <summary>
    /// [CompleteActivePendingDnsAsync] 待機パネルで表示中の DNS-01 証明書に対して検証および発行完了を実行します。
    /// </summary>
    [RelayCommand]
    public Task CompleteActivePendingDnsAsync(CancellationToken ct = default)
        => _activePendingDnsCertId is { } certId
            ? RunSafeAsync(async () => await CompleteDns01InternalAsync(certId, ct))
            : Task.CompletedTask;

    /// <summary>
    /// [RecheckActivePendingDnsAsync] 待機パネルで表示中の DNS-01 証明書に対して CA 側の認証状況再確認を実行します。
    /// </summary>
    [RelayCommand]
    public Task RecheckActivePendingDnsAsync(CancellationToken ct = default)
        => _activePendingDnsCertId is { } certId
            ? RunSafeAsync(async () => await RecheckAcmeInternalAsync(certId, ct))
            : Task.CompletedTask;

    /// <summary>
    /// [RecheckAcmeCertificateRowAsync] 一覧行から選択された待機中証明書の認証状況再確認を実行します。
    /// </summary>
    [RelayCommand]
    public Task RecheckAcmeCertificateRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null ? Task.CompletedTask : RunSafeAsync(async () => await RecheckAcmeInternalAsync(row.Id, ct));

    /// <summary>
    /// [CompleteAcmeDns01RowAsync] 一覧行から選択された DNS-01 待機中証明書の検証・発行完了を実行します。
    /// </summary>
    [RelayCommand]
    public Task CompleteAcmeDns01RowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null ? Task.CompletedTask : RunSafeAsync(async () => await CompleteDns01InternalAsync(row.Id, ct));

    /// <summary>
    /// [ApplyCertificateToFtpsRowAsync] 指定行の証明書を FTPS サーバー用として即時適用します。
    /// </summary>
    [RelayCommand]
    public Task ApplyCertificateToFtpsRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null || !row.CanApplyToFtps ? Task.CompletedTask : ApplyCertificateInternalAsync(row.Id, "Ftps", ct);

    /// <summary>
    /// [ApplyCertificateToMgmtRowAsync] 指定行の証明書を管理画面 HTTPS 用として即時適用します。
    /// </summary>
    [RelayCommand]
    public Task ApplyCertificateToMgmtRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null || !row.CanApplyToManagement ? Task.CompletedTask : ApplyCertificateInternalAsync(row.Id, "ManagementHttps", ct);

    /// <summary>
    /// [ReissueCertificateRowAsync] 指定行の ACME 証明書を新しい秘密鍵で今すぐ更新／再取得します。
    /// </summary>
    [RelayCommand]
    public Task ReissueCertificateRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null
            ? Task.CompletedTask
            : RunSafeAsync(async () =>
            {
                ClearCertErrorDetails();
                IsAcmeVerifying = true;
                AcmeBusyMessage = "ACME 証明書の更新・再取得ジョブを開始しています...";
                CertStatusFeedback = AcmeBusyMessage;
                IsCertFeedbackError = false;
                bool affectsMgmt = row.Raw.IsActiveForManagement || IsManagementUsage(row.Raw.Usage);
                _pendingAcmeJobAppliesManagementTls = affectsMgmt;
                if (affectsMgmt)
                {
                    MarkManagementTlsSwitchPending();
                }
                SelectedProgressCertificateId = row.Id;
                SyncCertificateRowProgressSelection();
                bool startedBackground = false;
                try
                {
                    DesktopAcmeOrderResult? res = await _apiClient.ReissueCertificateAsync(row.Id, applyAfterReissue: true, ct);
                    if (res is null)
                    {
                        if (_apiClient.LastStartedAcmeProgress is { HasProgress: true } started)
                        {
                            startedBackground = string.Equals(started.Status, "Running", StringComparison.OrdinalIgnoreCase);
                            SelectedProgressCertificateId = started.CertificateId ?? row.Id;
                            SyncCertificateRowProgressSelection();
                            ApplyAcmeVerificationProgress(started, allowCompletionReload: false);
                            if (startedBackground)
                            {
                                StartAcmeProgressPolling();
                            }
                            CertStatusFeedback = started.SummaryMessage ?? "バックグラウンドで証明書を更新中です...";
                            IsCertFeedbackError = false;
                            OperationFeedback = CertStatusFeedback;
                            return;
                        }

                        _pendingAcmeJobAppliesManagementTls = false;
                        ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "証明書の再取得に失敗しました。", _apiClient.LastAcmeError);
                        return;
                    }

                    _pendingAcmeJobAppliesManagementTls = false;
                    ClearCertErrorDetails();
                    UpdatePendingDnsChallenges(res.Certificate.Id, res.PendingDnsChallenges);
                    CertStatusFeedback = res.Message;
                    IsCertFeedbackError = false;
                    OperationFeedback = res.Message;
                    await LoadCertificatesCoreAsync(loadDraft: false, ct);
                }
                finally
                {
                    if (!startedBackground)
                    {
                        IsAcmeVerifying = false;
                        AcmeBusyMessage = string.Empty;
                    }
                }
            });

    /// <summary>
    /// [OpenRevokeCertModal] 指定行の ACME 証明書を失効させる確認モーダルを開きます。
    /// </summary>
    [RelayCommand]
    public void OpenRevokeCertModal(CertificateRowItem? row)
    {
        if (row is null) return;
        RevokeTargetCertificateId = row.Id;
        RevokeTargetCertificateName = $"{row.Name} ({row.DomainsDisplay})";
        RevokeSelectedReason = "Unspecified";
        RevokeReissueAfter = false;
        IsCertRevokeModalOpen = true;
    }

    /// <summary>
    /// [CancelRevokeCertModal] 証明書失効確認モーダルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelRevokeCertModal()
    {
        IsCertRevokeModalOpen = false;
        RevokeTargetCertificateId = null;
    }

    /// <summary>
    /// [ConfirmRevokeCertModalAsync] 失効理由・再取得設定で CA への証明書失効 (Revoke) を実行し、管理画面証明書フォールバック時は専用切替通知を表示します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmRevokeCertModalAsync(CancellationToken ct = default)
    {
        if (RevokeTargetCertificateId is not { } targetId)
        {
            return Task.CompletedTask;
        }

        string reason = RevokeSelectedReason;
        bool reissueAfter = RevokeReissueAfter;
        CertificateRowItem? targetRow = CertificateRows.FirstOrDefault(r => r.Id == targetId);
        bool affectsMgmt = targetRow is not null
            && (targetRow.Raw.IsActiveForManagement || (reissueAfter && IsManagementUsage(targetRow.Raw.Usage)));
        IsCertRevokeModalOpen = false;
        RevokeTargetCertificateId = null;

        return RunSafeAsync(async () =>
        {
            ClearCertErrorDetails();
            if (affectsMgmt)
            {
                MarkManagementTlsSwitchPending();
            }

            DesktopCertificateRevokeResult? res = await _apiClient.RevokeCertificateAsync(
                targetId,
                reason,
                reissueAfter,
                applyAfterReissue: true,
                ct);
            if (res is null)
            {
                if (IsManagementTlsCertSwitched)
                {
                    return;
                }
                if (affectsMgmt)
                {
                    _isManagementTlsSwitchPending = false;
                    _managementTlsSwitchStartedUtc = null;
                }
                ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "証明書の失効 (Revoke) に失敗しました。", _apiClient.LastAcmeError);
                return;
            }

            ClearCertErrorDetails();
            if (res.ReissuedCertificate is not null && res.PendingDnsChallenges.Count > 0)
            {
                UpdatePendingDnsChallenges(res.ReissuedCertificate.Id, res.PendingDnsChallenges);
            }

            if (res.ManagementCertSwitched)
            {
                string switchDetail = string.IsNullOrWhiteSpace(res.FallbackManagementCertificateName)
                    ? "管理画面の TLS 証明書がフォールバック証明書へ切り替わりました。"
                    : $"管理画面の TLS 証明書がフォールバック証明書 '{res.FallbackManagementCertificateName}' へ切り替わりました。";
                HandleManagementTlsCertificateSwitched(switchDetail);
                CertStatusFeedback = res.Message;
                IsCertFeedbackError = false;
                OperationFeedback = res.Message;
                return;
            }

            if (affectsMgmt && !IsManagementTlsCertSwitched)
            {
                _isManagementTlsSwitchPending = false;
                _managementTlsSwitchStartedUtc = null;
            }

            string feedback = res.Message;
            if (res.FallbackApplied &&
                !string.IsNullOrWhiteSpace(res.FallbackFtpsCertificateName) &&
                !feedback.Contains(res.FallbackFtpsCertificateName, StringComparison.Ordinal))
            {
                feedback += $"(FTPS フォールバック先: {res.FallbackFtpsCertificateName})";
            }

            CertStatusFeedback = feedback;
            IsCertFeedbackError = false;
            OperationFeedback = feedback;
            await LoadCertificatesCoreAsync(loadDraft: false, ct);
        });
    }

    /// <summary>
    /// [DeleteCertificateRowAsync] 指定行の非アクティブまたは失効済み証明書を削除します。
    /// </summary>
    [RelayCommand]
    public Task DeleteCertificateRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null
            ? Task.CompletedTask
            : RunSafeAsync(async () =>
            {
                bool ok = await _apiClient.DeleteCertificateAsync(row.Id, ct);
                if (!ok)
                {
                    CertStatusFeedback = _apiClient.LastErrorMessage ?? "証明書の削除に失敗しました。";
                    IsCertFeedbackError = true;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                CertStatusFeedback = $"証明書 '{row.Name}' を削除しました。";
                IsCertFeedbackError = false;
                OperationFeedback = CertStatusFeedback;
                await LoadCertificatesCoreAsync(loadDraft: false, ct);
            });

    /// <summary>
    /// [CopyDnsTextAsync] DNS-01 待機パネルのレコード名または TXT 値をクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyDnsTextAsync(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(value);
        }

        CertStatusFeedback = $"コピーしました: {value}";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
    }

    /// <summary>
    /// [CopyPendingDnsBind9Async] DNS-01 待機中 TXT レコードの BIND9 ゾーンファイル形式文字列をクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyPendingDnsBind9Async()
    {
        if (string.IsNullOrWhiteSpace(PendingDnsBind9ZoneText)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(PendingDnsBind9ZoneText);
        }

        CertStatusFeedback = "BIND9 ゾーンファイル形式の TXT レコードをコピーしました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
    }

    /// <summary>
    /// [CopyPendingDnsDigAsync] 反映確認用の dig コマンド例をクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyPendingDnsDigAsync()
    {
        if (string.IsNullOrWhiteSpace(PendingDnsDigVerifyCommand)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(PendingDnsDigVerifyCommand);
        }

        CertStatusFeedback = "反映確認用 dig コマンドをコピーしました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
    }

    /// <summary>
    /// [CopyCertErrorDetailsAsync] 表示中の ACME 検証エラー詳細ログをクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyCertErrorDetailsAsync()
    {
        if (string.IsNullOrWhiteSpace(CertErrorDetailsText)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(CertErrorDetailsText);
        }

        OperationFeedback = "検証エラー詳細ログをクリップボードへコピーしました。";
    }

    /// <summary>
    /// [ClearCertErrorDetails] ACME 詳細エラーログ表示をリセットして非表示にします。
    /// </summary>
    private void ClearCertErrorDetails()
    {
        HasCertErrorDetails = false;
        CertErrorDetailsText = string.Empty;
        IsCertErrorDetailsExpanded = false;
    }

    /// <summary>
    /// [ApplyAcmeFailureFeedback] ACME 操作失敗時の要約赤バナーおよび詳細診断ログ表示を更新します。
    /// </summary>
    /// <param name="fallbackMessage">フォールバック用エラーメッセージ。</param>
    /// <param name="err">サーバーまたはクライアントが保持する構造化エラー情報。</param>
    private void ApplyAcmeFailureFeedback(string fallbackMessage, DesktopAcmeOperationError? err)
    {
        string summary = !string.IsNullOrWhiteSpace(err?.Message) ? err.Message : fallbackMessage;
        CertStatusFeedback = summary;
        IsCertFeedbackError = true;
        OperationFeedback = summary;

        if (err is null)
        {
            ClearCertErrorDetails();
            return;
        }

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(err.TargetDomain))
            sb.AppendLine($"対象ドメイン      : {err.TargetDomain}");
        if (!string.IsNullOrWhiteSpace(err.ExpectedTxtRecordName))
            sb.AppendLine($"期待 TXT レコード : {err.ExpectedTxtRecordName}");
        if (!string.IsNullOrWhiteSpace(err.ExpectedTxtValue))
            sb.AppendLine($"期待 TXT 値       : {err.ExpectedTxtValue}");
        if (!string.IsNullOrWhiteSpace(err.AcmeStatus))
            sb.AppendLine($"ACME ステータス   : {err.AcmeStatus}");
        if (!string.IsNullOrWhiteSpace(err.AcmeErrorType))
            sb.AppendLine($"CA エラー種別     : {err.AcmeErrorType}");
        if (!string.IsNullOrWhiteSpace(err.AcmeErrorDetail))
            sb.AppendLine($"CA エラー詳細     : {err.AcmeErrorDetail}");
        if (err.DiagnosticLogs is { Count: > 0 })
        {
            if (sb.Length > 0) sb.AppendLine();
            sb.AppendLine("--- 時系列診断ログ ---");
            foreach (string line in err.DiagnosticLogs)
            {
                sb.AppendLine(line);
            }
        }

        string formatted = sb.ToString().TrimEnd();
        CertErrorDetailsText = formatted;
        HasCertErrorDetails = !string.IsNullOrWhiteSpace(formatted);
    }

    /// <summary>
    /// [SelectCertificateProgressRowAsync] 証明書一覧テーブルのラジオボタン選択時に対象証明書の検証進捗を取得・表示します。
    /// </summary>
    /// <param name="row">選択された証明書行。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SelectCertificateProgressRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null ? Task.CompletedTask : RunSafeAsync(() => SelectCertificateProgressAsync(row.Id, ct));

    /// <summary>
    /// [SelectCertificateProgressAsync] 指定された証明書 ID に対応する進捗パネルを表示し、Running 中であればライブポーリングを開始します。
    /// </summary>
    /// <param name="certificateId">選択対象の証明書 ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task SelectCertificateProgressAsync(Guid certificateId, CancellationToken ct = default)
    {
        PauseAcmeProgressPolling();
        SelectedProgressCertificateId = certificateId;
        SyncCertificateRowProgressSelection();
        await RefreshAcmeVerificationProgressAsync(certificateId, allowEmptyPanel: true, ct);
    }

    /// <summary>
    /// [CloseAcmeProgressPanel] サーバー上の進捗データは削除せず、進捗パネルを閉じて一覧ラジオ選択を解除します。
    /// </summary>
    [RelayCommand]
    public void CloseAcmeProgressPanel() => ResetAcmeProgressSelectionUi();

    /// <summary>
    /// [ResetAcmeProgressSelectionUi] 進捗データの削除を行わずに進捗パネル表示とラジオ選択状態を初期非表示へ戻します。
    /// </summary>
    public void ResetAcmeProgressSelectionUi()
    {
        SelectedProgressCertificateId = null;
        SyncCertificateRowProgressSelection();
        ClearLocalAcmeProgressUi();
    }

    /// <summary>
    /// [ClearAcmeVerificationProgressAsync] DELETE /api/v1/certificates/acme/verification-progress を実行し進捗ログを削除して一覧を再読込します。
    /// </summary>
    [RelayCommand]
    public Task ClearAcmeVerificationProgressAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        Guid? targetCertId = SelectedProgressCertificateId;
        bool ok = await _apiClient.ClearAcmeVerificationProgressAsync(targetCertId, ct);
        if (!ok)
        {
            CertStatusFeedback = _apiClient.LastErrorMessage ?? "検証進捗のクリアに失敗しました。";
            IsCertFeedbackError = true;
            OperationFeedback = CertStatusFeedback;
            return;
        }

        ResetAcmeProgressSelectionUi();
        ClearCertErrorDetails();
        CertStatusFeedback = string.Empty;
        IsCertFeedbackError = false;
        await LoadCertificatesCoreAsync(loadDraft: false, ct, showReloadFeedback: false, keepProgressSelection: false);
    });

    /// <summary>
    /// [CopyAcmeProgressLogsAsync] 進捗パネルに表示中の時系列診断ログをクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyAcmeProgressLogsAsync()
    {
        if (string.IsNullOrWhiteSpace(AcmeProgressLogsText)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(AcmeProgressLogsText);
        }

        OperationFeedback = "ACME 検証診断ログをクリップボードへコピーしました。";
    }

    /// <summary>
    /// [RefreshAcmeVerificationProgressAsync] サーバーから最新の ACME 検証進捗を取得してパネルを復元・更新します。
    /// </summary>
    public Task RefreshAcmeVerificationProgressAsync(CancellationToken ct = default)
        => RefreshAcmeVerificationProgressAsync(SelectedProgressCertificateId, allowEmptyPanel: false, ct);

    /// <summary>
    /// [RefreshAcmeVerificationProgressAsync] 指定された証明書 ID（省略時は直近）の ACME 検証進捗を取得してパネルを更新します。
    /// </summary>
    /// <param name="certificateId">取得対象の証明書 ID。</param>
    /// <param name="allowEmptyPanel">進捗未存在時にも「検証進捗ログはありません」パネルを表示する場合は true。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task RefreshAcmeVerificationProgressAsync(
        Guid? certificateId,
        bool allowEmptyPanel,
        CancellationToken ct = default)
    {
        if (!CanAdminister) return;
        DesktopAcmeVerificationProgress? prog = await _apiClient.GetAcmeVerificationProgressAsync(certificateId, ct);
        bool wasRunning = string.Equals(_lastAppliedAcmeProgressStatus, "Running", StringComparison.OrdinalIgnoreCase);
        ApplyAcmeVerificationProgress(
            prog,
            allowCompletionReload: wasRunning && prog is not null && !string.Equals(prog.Status, "Running", StringComparison.OrdinalIgnoreCase),
            allowEmptyPanel: allowEmptyPanel,
            requestedCertificateId: certificateId);
        if (prog is { HasProgress: true } && string.Equals(prog.Status, "Running", StringComparison.OrdinalIgnoreCase))
        {
            StartAcmeProgressPolling();
        }
    }

    /// <summary>
    /// [PauseAcmeProgressPolling] メニュー遷移時にライブ進捗ポーリングのみを一時停止します（表示状態は維持します）。
    /// </summary>
    public void PauseAcmeProgressPolling()
    {
        if (_acmeProgressPollCts is not null)
        {
            try
            {
                _acmeProgressPollCts.Cancel();
            }
            catch
            {
                // Ignore cancellation exceptions
            }
            _acmeProgressPollCts.Dispose();
            _acmeProgressPollCts = null;
        }
    }

    /// <summary>
    /// [StartAcmeProgressPolling] SCR-041 表示中にバックグラウンド検証ジョブの進捗ポーリングを開始します。
    /// </summary>
    private void StartAcmeProgressPolling()
    {
        if (_acmeProgressPollCts is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _acmeProgressPollCts = cts;
        _ = PollAcmeProgressLoopAsync(cts.Token);
    }

    /// <summary>
    /// [PollAcmeProgressLoopAsync] SCR-041 表示かつ未切断・認証済み状態の間、一定間隔で選択中証明書の進捗を取得して UI を更新します。
    /// </summary>
    private async Task PollAcmeProgressLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(AcmeProgressPollInterval, ct);
                if (ct.IsCancellationRequested || !IsAuthenticated || IsConnectionLost ||
                    !HasAcmeProgress || !string.Equals(ActiveScreenId, "SCR-041", StringComparison.Ordinal))
                {
                    break;
                }

                Guid? targetId = SelectedProgressCertificateId;
                DesktopAcmeVerificationProgress? prog = await _apiClient.GetAcmeVerificationProgressAsync(targetId, ct);
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                await InvokeOnUiThreadAsync(() =>
                {
                    bool wasRunning = string.Equals(_lastAppliedAcmeProgressStatus, "Running", StringComparison.OrdinalIgnoreCase);
                    ApplyAcmeVerificationProgress(
                        prog,
                        allowCompletionReload: wasRunning && prog is not null && !string.Equals(prog.Status, "Running", StringComparison.OrdinalIgnoreCase),
                        allowEmptyPanel: false,
                        requestedCertificateId: targetId);
                });

                if (prog is null || !prog.HasProgress || !string.Equals(prog.Status, "Running", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // ポーリング停止時は正常終了
        }
        catch
        {
            // 一時エラー時は安全にループを終了
        }
        finally
        {
            PauseAcmeProgressPolling();
        }
    }

    /// <summary>
    /// [ClearLocalAcmeProgressUi] デスクトップ UI 上の ACME 進捗パネル表示および関連一時状態を初期化します。
    /// </summary>
    private void ClearLocalAcmeProgressUi()
    {
        PauseAcmeProgressPolling();
        _lastAppliedAcmeProgressStatus = string.Empty;
        _lastAppliedAcmeProgressLogText = string.Empty;
        HasAcmeProgress = false;
        HasAcmeProgressEmptyMessage = false;
        AcmeProgressEmptyMessage = string.Empty;
        AcmeProgressStatus = string.Empty;
        AcmeProgressStatusLabel = string.Empty;
        AcmeProgressTargetDomain = "-";
        AcmeProgressAttemptDisplay = "#0";
        AcmeProgressElapsedDisplay = "0 秒 / 180 秒";
        AcmeProgressPercent = 0;
        AcmeProgressLastAcmeStatus = "-";
        AcmeProgressLogsText = string.Empty;
        HasAcmeProgressErrorGuidance = false;
        AcmeProgressErrorGuidance = string.Empty;
        IsAcmeVerifying = false;
        AcmeBusyMessage = string.Empty;
    }

    /// <summary>
    /// [ApplyAcmeVerificationProgress] 取得した進捗 DTO を各表示プロパティへ反映し、完了・失敗時の画面遷移や再読込を制御します。
    /// </summary>
    private void ApplyAcmeVerificationProgress(
        DesktopAcmeVerificationProgress? prog,
        bool allowCompletionReload,
        bool allowEmptyPanel = false,
        Guid? requestedCertificateId = null)
    {
        if (prog is null || !prog.HasProgress)
        {
            if (allowEmptyPanel)
            {
                PauseAcmeProgressPolling();
                _lastAppliedAcmeProgressStatus = string.Empty;
                _lastAppliedAcmeProgressLogText = string.Empty;
                HasAcmeProgress = true;
                HasAcmeProgressEmptyMessage = true;
                AcmeProgressEmptyMessage = "この証明書の検証進捗ログはありません";
                AcmeProgressStatus = string.Empty;
                AcmeProgressStatusLabel = "進捗ログなし";
                AcmeProgressBadgeBackground = "#334155";
                AcmeProgressBadgeForeground = "#CBD5E1";
                CertificateRowItem? matched = CertificateRows.FirstOrDefault(r => r.Id == (prog?.CertificateId ?? requestedCertificateId));
                AcmeProgressTargetDomain = matched?.DomainsDisplay ?? "-";
                AcmeProgressAttemptDisplay = "#0";
                AcmeProgressElapsedDisplay = "0 秒 / 180 秒";
                AcmeProgressPercent = 0;
                AcmeProgressBarColor = "#475569";
                AcmeProgressLastAcmeStatus = "-";
                AcmeProgressLogsText = string.Empty;
                HasAcmeProgressErrorGuidance = false;
                AcmeProgressErrorGuidance = string.Empty;
                return;
            }

            ClearLocalAcmeProgressUi();
            return;
        }

        HasAcmeProgressEmptyMessage = false;
        AcmeProgressEmptyMessage = string.Empty;
        if (prog.CertificateId is { } progCid && SelectedProgressCertificateId != progCid)
        {
            SelectedProgressCertificateId = progCid;
            SyncCertificateRowProgressSelection();
        }

        string status = prog.Status ?? "Running";
        bool isRunning = string.Equals(status, "Running", StringComparison.OrdinalIgnoreCase);
        _lastAppliedAcmeProgressStatus = status;

        HasAcmeProgress = true;
        AcmeProgressStatus = status;
        (AcmeProgressStatusLabel, AcmeProgressBadgeForeground, AcmeProgressBadgeBackground, AcmeProgressBarColor) = status switch
        {
            "Succeeded" => ("検証成功・発行完了", "#86EFAC", "#064E3B", "#22C55E"),
            "Failed" => ("検証失敗", "#FECACA", "#7F1D1D", "#EF4444"),
            "Cancelled" => ("中止済み", "#CBD5E1", "#334155", "#64748B"),
            _ => ("検証実行中...", "#FDE68A", "#78350F", "#38BDF8"),
        };

        AcmeProgressTargetDomain = string.IsNullOrWhiteSpace(prog.TargetDomain) ? "-" : prog.TargetDomain;
        AcmeProgressAttemptDisplay = $"#{prog.CurrentAttempt}";
        int timeoutSec = Math.Max(1, prog.TimeoutSeconds);
        int elapsedSec = Math.Max(0, prog.ElapsedSeconds);
        AcmeProgressElapsedDisplay = $"{elapsedSec} 秒 / {timeoutSec} 秒";
        AcmeProgressPercent = string.Equals(status, "Succeeded", StringComparison.OrdinalIgnoreCase)
            ? 100
            : Math.Min(100, Math.Max(isRunning ? 5 : 0, Math.Round(elapsedSec * 100.0 / timeoutSec)));
        AcmeProgressLastAcmeStatus = string.IsNullOrWhiteSpace(prog.LastAcmeStatus) ? "-" : prog.LastAcmeStatus;

        if (string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            var gsb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(prog.ErrorSummary)) gsb.AppendLine(prog.ErrorSummary);
            if (!string.IsNullOrWhiteSpace(prog.AcmeErrorType) || !string.IsNullOrWhiteSpace(prog.AcmeErrorDetail))
            {
                gsb.AppendLine($"CA 詳細: {prog.AcmeErrorDetail ?? string.Empty} {(string.IsNullOrWhiteSpace(prog.AcmeErrorType) ? string.Empty : $"({prog.AcmeErrorType})")}".Trim());
            }
            gsb.Append("案内: ZeroSSL 等の CA 側で検証に時間がかかっている場合があります。しばらく待ってから一覧の「認証状況を再確認」ボタンをお試しください。");
            AcmeProgressErrorGuidance = gsb.ToString().TrimEnd();
            HasAcmeProgressErrorGuidance = true;
        }
        else
        {
            AcmeProgressErrorGuidance = string.Empty;
            HasAcmeProgressErrorGuidance = false;
        }

        string logs = prog.DiagnosticLogs is { Count: > 0 }
            ? string.Join(Environment.NewLine, prog.DiagnosticLogs)
            : string.Empty;
        bool appended = !string.Equals(logs, _lastAppliedAcmeProgressLogText, StringComparison.Ordinal);
        _lastAppliedAcmeProgressLogText = logs;
        AcmeProgressLogsText = logs;
        if (appended)
        {
            ScrollAcmeProgressLogsToEnd?.Invoke();
        }

        if (isRunning)
        {
            IsAcmeVerifying = true;
            AcmeBusyMessage = prog.SummaryMessage ?? "DNS 反映と ACME 検証を実行中...(最大 180 秒)";
            return;
        }

        IsAcmeVerifying = false;
        AcmeBusyMessage = string.Empty;
        PauseAcmeProgressPolling();

        if (allowCompletionReload && string.Equals(status, "Succeeded", StringComparison.OrdinalIgnoreCase))
        {
            bool affectsMgmt = _pendingAcmeJobAppliesManagementTls || (AcmeApplyImmediately && IsManagementUsage(AcmeUsage));
            _pendingAcmeJobAppliesManagementTls = false;
            if (affectsMgmt)
            {
                MarkManagementTlsSwitchPending();
            }
            ClearCertErrorDetails();
            if (prog.OperationType is "Dns01Complete" or "AcmeOrder" or "AcmeRecheck")
            {
                UpdatePendingDnsChallenges(null, []);
                ResetAcmeWizardToInitialState();
            }
            CertStatusFeedback = prog.SummaryMessage ?? "ACME 検証に成功し、証明書を発行しました。";
            IsCertFeedbackError = false;
            OperationFeedback = CertStatusFeedback;
            _ = RunSafeAsync(() => LoadCertificatesCoreAsync(loadDraft: false, CancellationToken.None, showReloadFeedback: false, keepProgressSelection: true));
        }
        else if (allowCompletionReload && string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            _pendingAcmeJobAppliesManagementTls = false;
            ApplyAcmeFailureFeedback(
                prog.ErrorSummary ?? "ACME 検証に失敗しました。",
                new DesktopAcmeOperationError(
                    Message: prog.ErrorSummary ?? "ACME 検証に失敗しました。",
                    Error: prog.ErrorSummary,
                    AcmeErrorType: prog.AcmeErrorType,
                    AcmeErrorDetail: prog.AcmeErrorDetail,
                    AcmeStatus: prog.LastAcmeStatus,
                    TargetDomain: prog.TargetDomain,
                    ExpectedTxtRecordName: prog.ExpectedTxtRecordName,
                    ExpectedTxtValue: prog.ExpectedTxtValue,
                    DiagnosticLogs: prog.DiagnosticLogs));
            _ = RunSafeAsync(() => LoadCertificatesCoreAsync(loadDraft: false, CancellationToken.None, showReloadFeedback: false, keepProgressSelection: true));
        }
        else if (!isRunning)
        {
            _pendingAcmeJobAppliesManagementTls = false;
        }
    }

    /// <summary>
    /// [RecheckAcmeInternalAsync] 待機中証明書の認証状況再確認をバックグラウンドジョブで開始し、対象ラジオ選択とリアルタイム進捗表示を行います。
    /// </summary>
    private async Task RecheckAcmeInternalAsync(Guid certId, CancellationToken ct)
    {
        ClearCertErrorDetails();
        SelectedProgressCertificateId = certId;
        SyncCertificateRowProgressSelection();
        IsAcmeVerifying = true;
        AcmeBusyMessage = "CA 側の認証状況を再確認しています...";
        CertStatusFeedback = AcmeBusyMessage;
        IsCertFeedbackError = false;
        bool affectsMgmt = AcmeApplyImmediately && (IsManagementUsage(AcmeUsage)
            || (_lastCertOverview?.Items.FirstOrDefault(c => c.Id == certId) is { } matchedCert && IsManagementUsage(matchedCert.Usage)));
        _pendingAcmeJobAppliesManagementTls = affectsMgmt;
        if (affectsMgmt)
        {
            MarkManagementTlsSwitchPending();
        }
        bool startedBackground = false;
        try
        {
            DesktopAcmeOrderResult? res = await _apiClient.RecheckAcmeCertificateAsync(certId, AcmeApplyImmediately, ct);
            if (res is null)
            {
                if (_apiClient.LastStartedAcmeProgress is { HasProgress: true } started)
                {
                    startedBackground = string.Equals(started.Status, "Running", StringComparison.OrdinalIgnoreCase);
                    SelectedProgressCertificateId = started.CertificateId ?? certId;
                    SyncCertificateRowProgressSelection();
                    ApplyAcmeVerificationProgress(started, allowCompletionReload: false);
                    if (startedBackground)
                    {
                        StartAcmeProgressPolling();
                    }
                    CertStatusFeedback = started.SummaryMessage ?? "CA 側の認証状況を再確認しています...";
                    IsCertFeedbackError = false;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                _pendingAcmeJobAppliesManagementTls = false;
                ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "認証状況の再確認に失敗しました。", _apiClient.LastAcmeError);
                return;
            }

            _pendingAcmeJobAppliesManagementTls = false;
            ClearCertErrorDetails();
            UpdatePendingDnsChallenges(null, []);
            ResetAcmeWizardToInitialState();
            CertStatusFeedback = res.Message;
            IsCertFeedbackError = false;
            OperationFeedback = res.Message;
            await LoadCertificatesCoreAsync(loadDraft: false, ct, showReloadFeedback: false, keepProgressSelection: false);
        }
        finally
        {
            if (!startedBackground)
            {
                IsAcmeVerifying = false;
                AcmeBusyMessage = string.Empty;
            }
        }
    }

    /// <summary>
    /// [CompleteDns01InternalAsync] DNS-01 手動チャレンジの検証・発行完了をバックグラウンドジョブで開始し、リアルタイム進捗ポーリングを開始します。
    /// </summary>
    private async Task CompleteDns01InternalAsync(Guid certId, CancellationToken ct)
    {
        ClearCertErrorDetails();
        SelectedProgressCertificateId = certId;
        SyncCertificateRowProgressSelection();
        IsAcmeVerifying = true;
        AcmeBusyMessage = "DNS-01 バックグラウンド検証を開始しています...";
        CertStatusFeedback = AcmeBusyMessage;
        IsCertFeedbackError = false;
        bool affectsMgmt = AcmeApplyImmediately && (IsManagementUsage(AcmeUsage)
            || (_lastCertOverview?.Items.FirstOrDefault(c => c.Id == certId) is { } matchedCert && IsManagementUsage(matchedCert.Usage)));
        _pendingAcmeJobAppliesManagementTls = affectsMgmt;
        if (affectsMgmt)
        {
            MarkManagementTlsSwitchPending();
        }
        bool startedBackground = false;
        try
        {
            DesktopAcmeOrderResult? res = await _apiClient.CompleteAcmeDns01Async(certId, AcmeApplyImmediately, ct);
            if (res is null)
            {
                if (_apiClient.LastStartedAcmeProgress is { HasProgress: true } started)
                {
                    startedBackground = string.Equals(started.Status, "Running", StringComparison.OrdinalIgnoreCase);
                    SelectedProgressCertificateId = started.CertificateId ?? certId;
                    SyncCertificateRowProgressSelection();
                    ApplyAcmeVerificationProgress(started, allowCompletionReload: false);
                    if (startedBackground)
                    {
                        StartAcmeProgressPolling();
                    }
                    CertStatusFeedback = started.SummaryMessage ?? "DNS 反映と ACME 検証をバックグラウンドで実行中...";
                    IsCertFeedbackError = false;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                _pendingAcmeJobAppliesManagementTls = false;
                ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "ACME サーバーによる DNS-01 検証に失敗しました。", _apiClient.LastAcmeError);
                return;
            }

            _pendingAcmeJobAppliesManagementTls = false;
            ClearCertErrorDetails();
            UpdatePendingDnsChallenges(null, []);
            ResetAcmeWizardToInitialState();
            CertStatusFeedback = res.Message;
            IsCertFeedbackError = false;
            OperationFeedback = res.Message;
            await LoadCertificatesCoreAsync(loadDraft: false, ct);
        }
        finally
        {
            if (!startedBackground)
            {
                IsAcmeVerifying = false;
                AcmeBusyMessage = string.Empty;
            }
        }
    }

    private Task ApplyCertificateInternalAsync(Guid certId, string usage, CancellationToken ct) => RunSafeAsync(async () =>
    {
        bool affectsMgmt = IsManagementUsage(usage);
        if (affectsMgmt)
        {
            MarkManagementTlsSwitchPending();
        }

        bool ok = await _apiClient.ApplyCertificateAsync(certId, usage, ct);
        if (!ok)
        {
            if (affectsMgmt && !IsManagementTlsCertSwitched)
            {
                _isManagementTlsSwitchPending = false;
                _managementTlsSwitchStartedUtc = null;
            }
            CertStatusFeedback = _apiClient.LastErrorMessage ?? "証明書の適用に失敗しました。";
            IsCertFeedbackError = true;
            OperationFeedback = CertStatusFeedback;
            return;
        }

        CertStatusFeedback = $"証明書を {usage} へ適用しました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
        await LoadCertificatesCoreAsync(loadDraft: false, ct, preserveManagementSwitchBanner: affectsMgmt);
    });

    /// <summary>
    /// [UpdatePendingDnsChallenges] 待機中の DNS-01 TXT レコード一覧および BIND9 ゾーン形式・dig 確認コマンド表示を更新します。
    /// </summary>
    /// <param name="certId">待機中証明書 ID（未存在時は <see langword="null"/>）。</param>
    /// <param name="list">待機中の TXT チャレンジ項目一覧。</param>
    public void UpdatePendingDnsChallenges(Guid? certId, IReadOnlyList<DesktopPendingDnsChallenge> list)
    {
        _activePendingDnsCertId = list.Count > 0 ? certId : null;
        PendingDnsChallengeItems.Clear();
        foreach (DesktopPendingDnsChallenge item in list)
        {
            PendingDnsChallengeItems.Add(item);
        }

        HasPendingDnsChallenges = PendingDnsChallengeItems.Count > 0;
        PendingDnsBind9ZoneText = TlsCertificateHelper.FormatBind9TxtZoneBlock(
            PendingDnsChallengeItems.Select(x => (x.RecordName, x.TxtValue)));
        PendingDnsDigVerifyCommand = TlsCertificateHelper.FormatDigVerifyCommand(
            PendingDnsChallengeItems.Select(x => x.RecordName));
    }

    /// <summary>
    /// [SyncCertificateRowProgressSelection] 証明書一覧テーブル各行の進捗ラジオ選択状態（IsProgressSelected）を同期します。
    /// </summary>
    private void SyncCertificateRowProgressSelection()
    {
        for (int i = 0; i < CertificateRows.Count; i++)
        {
            CertificateRowItem row = CertificateRows[i];
            bool selected = SelectedProgressCertificateId is { } sid && row.Id == sid;
            if (row.IsProgressSelected != selected)
            {
                CertificateRows[i] = row with { IsProgressSelected = selected };
            }
        }
    }

    /// <summary>
    /// [RebuildCertificateDisplays] 保持中の証明書概要データへ現在の displayTimeZone を適用し上段カードと一覧を再構築します。
    /// </summary>
    private void RebuildCertificateDisplays()
    {
        if (_lastCertOverview is null) return;

        ApplyActiveCard(_lastCertOverview.ActiveFtps, isFtps: true);
        ApplyActiveCard(_lastCertOverview.ActiveManagement, isFtps: false);

        Guid? activeFtpsId = _lastCertOverview.ActiveFtps?.CertificateId;
        Guid? activeMgmtId = _lastCertOverview.ActiveManagement?.CertificateId;

        CertificateRows.Clear();
        foreach (DesktopCertificateDetail c in _lastCertOverview.Items)
        {
            bool isAppliedFtps = activeFtpsId.HasValue ? c.Id == activeFtpsId.Value : c.IsActiveForFtps;
            bool isAppliedMgmt = activeMgmtId.HasValue ? c.Id == activeMgmtId.Value : c.IsActiveForManagement;
            var usageTags = new List<string>();
            if (c.IsActiveForFtps) usageTags.Add("FTPS適用中");
            if (c.IsActiveForManagement) usageTags.Add("管理画面適用中");
            string usageDisplay = usageTags.Count > 0 ? string.Join(" / ", usageTags) : c.Usage;
            string domains = c.Domains.Count > 0 ? string.Join(", ", c.Domains) : (string.IsNullOrWhiteSpace(c.Subject) ? "-" : c.Subject);
            string method = string.Equals(c.SourceType, "Acme", StringComparison.OrdinalIgnoreCase)
                ? $"ACME ({c.AcmeProvider ?? "-"} / {c.ChallengeType ?? "-"})"
                : "手動インポート";
            string exp = FormatUiDateTime(c.NotAfterUtc, "yyyy/MM/dd HH:mm:ss");
            (string remText, string remFg, string remBg) = FormatRemainingDaysBadge(c.RemainingDays, c.Status);
            (string stLabel, string stFg, string stBg) = FormatCertStatusBadge(c.Status);
            bool canApply = c.Status is not ("Revoked" or "PendingChallenge");
            bool isAcme = string.Equals(c.SourceType, "Acme", StringComparison.OrdinalIgnoreCase);
            bool canSelectProg = isAcme || c.HasVerificationProgress;
            bool isProgSelected = SelectedProgressCertificateId is { } sid && sid == c.Id;

            CertificateRows.Add(new CertificateRowItem(
                Id: c.Id,
                Name: c.Name,
                UsageDisplay: usageDisplay,
                DomainsDisplay: domains,
                IssuerDisplay: string.IsNullOrWhiteSpace(c.Issuer) ? "-" : c.Issuer,
                MethodDisplay: method,
                ExpirationDisplay: exp,
                RemainingBadgeText: remText,
                RemainingBadgeColor: remFg,
                RemainingBadgeBackground: remBg,
                StatusLabel: stLabel,
                StatusBadgeColor: stFg,
                StatusBadgeBackground: stBg,
                CanApply: canApply,
                CanCompleteDns01: isAcme && c.Status == "PendingChallenge",
                CanReissue: isAcme && c.Status != "PendingChallenge",
                CanRevoke: isAcme && c.Status != "Revoked",
                CanDelete: (!(c.IsActiveForFtps || c.IsActiveForManagement)) || c.Status == "Revoked",
                Raw: c,
                HasVerificationProgress: c.HasVerificationProgress,
                VerificationStatus: c.VerificationStatus,
                CanSelectProgress: canSelectProg,
                IsProgressSelected: isProgSelected,
                IsActiveForFtps: isAppliedFtps,
                IsActiveForManagement: isAppliedMgmt));
        }

        DesktopCertificateDetail? pending = _lastCertOverview.Items.FirstOrDefault(i => i.Status == "PendingChallenge" && i.PendingDnsChallenges.Count > 0);
        if (pending is not null)
        {
            UpdatePendingDnsChallenges(pending.Id, pending.PendingDnsChallenges);
        }

        HasNoCertificates = CertificateRows.Count == 0;
        CertificatesEmptyMessage = HasNoCertificates
            ? "登録済み証明書はありません(上段の規定自己署名証明書で稼働中)"
            : string.Empty;
    }

    private void ApplyActiveCard(DesktopActiveCertificateCard? card, bool isFtps)
    {
        string name = card?.Name ?? "未設定";
        string domains = card is not null
            ? (card.Domains.Count > 0 ? string.Join(", ", card.Domains) : (string.IsNullOrWhiteSpace(card.Subject) ? "-" : card.Subject))
            : "-";
        string issuer = card?.Issuer ?? "-";
        string expiry = card?.NotAfterUtc is { } dt ? FormatUiDateTime(dt, "yyyy/MM/dd HH:mm:ss") : "-";
        (string remText, string remColor, _) = card is not null
            ? FormatRemainingDaysBadge(card.RemainingDays, card.Status)
            : ("-", "#94A3B8", "#1E293B");
        string sourceLabel = card is null
            ? "-"
            : card.IsFallbackSelfSigned
                ? "自己署名 (規定)"
                : card.SourceType == "Acme" ? "ACME" : "手動";

        if (isFtps)
        {
            FtpsActiveCertName = name;
            FtpsActiveCertDomains = domains;
            FtpsActiveCertIssuer = issuer;
            FtpsActiveCertExpiry = expiry;
            FtpsActiveCertRemainingText = remText;
            FtpsActiveCertRemainingColor = remColor;
            FtpsActiveCertSourceLabel = sourceLabel;
        }
        else
        {
            MgmtActiveCertName = name;
            MgmtActiveCertDomains = domains;
            MgmtActiveCertIssuer = issuer;
            MgmtActiveCertExpiry = expiry;
            MgmtActiveCertRemainingText = remText;
            MgmtActiveCertRemainingColor = remColor;
            MgmtActiveCertSourceLabel = sourceLabel;
        }
    }

    private static (string Text, string Foreground, string Background) FormatRemainingDaysBadge(int days, string status)
    {
        if (status == "Revoked") return ("失効済", "#FECACA", "#7F1D1D");
        if (status == "PendingChallenge") return ("認証待機中", "#FDE68A", "#78350F");
        if (days <= 0 || status == "Expired") return ($"期限切れ ({days}日)", "#FECACA", "#7F1D1D");
        if (days < 30) return ($"残り {days} 日 (更新推奨)", "#FDE68A", "#78350F");
        return ($"残り {days} 日", "#86EFAC", "#064E3B");
    }

    private static (string Label, string Foreground, string Background) FormatCertStatusBadge(string status) => status switch
    {
        "Active" => ("適用中", "#86EFAC", "#064E3B"),
        "PendingChallenge" => ("待機中", "#FDE68A", "#78350F"),
        "Revoked" => ("失効済", "#FECACA", "#7F1D1D"),
        "Expired" => ("期限切れ", "#FECACA", "#7F1D1D"),
        _ => ("待機 / 非適用", "#CBD5E1", "#1E293B"),
    };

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
            ActiveSessionRows.Add(new DesktopActiveSessionRow(
                s.SessionId,
                s.AdminUserId,
                s.Username,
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
    /// [UpdatePasskeyAvailability] 接続先 URL と OS 環境に基づいて Desktop パスキー利用可否・案内メッセージを更新します。
    /// </summary>
    private void UpdatePasskeyAvailability()
    {
        if (!WindowsWebAuthnService.IsSupported)
        {
            CanManageDesktopPasskey = false;
            CanUseDesktopPasskey = false;
            PasskeyNoticeMessage = "Windows 10/11 以外の環境ではネイティブパスキーを利用できません。TOTP または Web 管理 UI をご利用ください。";
            return;
        }

        if (!WindowsWebAuthnService.TryResolveOrigin(ConnectedServerUrl, out string origin, out bool isIpHost) || string.IsNullOrEmpty(origin) || isIpHost)
        {
            CanManageDesktopPasskey = false;
            CanUseDesktopPasskey = false;
            PasskeyNoticeMessage = "パスキーは https://localhost:8443/ またはドメイン名で接続時に利用できます。IP アドレス直接接続では利用できません。";
            return;
        }

        CanManageDesktopPasskey = true;
        CanUseDesktopPasskey = HasPasskeys;
        PasskeyNoticeMessage = string.Empty;
    }

    /// <summary>
    /// [InitializeDefaultAuditDateRange] 適用中表示タイムゾーンにおける当日日付を開始日・終了日へ設定します。
    /// </summary>
    /// <param name="overrideNowUtc">テスト等で使用する任意基準 UTC 時刻（省略時は UtcNowProvider）。</param>
    internal void InitializeDefaultAuditDateRange(DateTimeOffset? overrideNowUtc = null)
    {
        DateOnly today = DisplayTimeZoneHelper.GetTodayDate(overrideNowUtc ?? UtcNowProvider(), ActiveDisplayTimeZone);
        DateTime dt = today.ToDateTime(TimeOnly.MinValue);
        _suppressAuditAutoReload = true;
        try
        {
            AuditStartDate = dt;
            AuditEndDate = dt;
            AuditCurrentPage = 1;
            AuditDateValidationError = string.Empty;
        }
        finally
        {
            _suppressAuditAutoReload = false;
        }
    }

    /// <summary>
    /// [SetAuditRangeToday] 監査ログの期間フィルタを適用中タイムゾーンの当日に設定して 1 ページ目から検索します。
    /// </summary>
    [RelayCommand]
    public Task SetAuditRangeTodayAsync(CancellationToken ct = default)
    {
        _auditDateUserModified = true;
        InitializeDefaultAuditDateRange();
        return IsAuthenticated ? LoadAuditLogsAsync(ct) : Task.CompletedTask;
    }

    /// <summary>
    /// [SetAuditRangeLast7DaysAsync] 監査ログの期間フィルタを直近 7 日間へ設定して 1 ページ目から検索します。
    /// </summary>
    [RelayCommand]
    public Task SetAuditRangeLast7DaysAsync(CancellationToken ct = default)
    {
        _auditDateUserModified = true;
        DateOnly today = DisplayTimeZoneHelper.GetTodayDate(UtcNowProvider(), ActiveDisplayTimeZone);
        DateOnly start = today.AddDays(-6);
        _suppressAuditAutoReload = true;
        try
        {
            AuditStartDate = start.ToDateTime(TimeOnly.MinValue);
            AuditEndDate = today.ToDateTime(TimeOnly.MinValue);
            AuditCurrentPage = 1;
            AuditDateValidationError = string.Empty;
        }
        finally
        {
            _suppressAuditAutoReload = false;
        }

        return IsAuthenticated ? LoadAuditLogsAsync(ct) : Task.CompletedTask;
    }

    /// <summary>
    /// [ClearAuditDateRangeAsync] 監査ログの期間フィルタをクリアして全期間から 1 ページ目を取得します。
    /// </summary>
    [RelayCommand]
    public Task ClearAuditDateRangeAsync(CancellationToken ct = default)
    {
        _auditDateUserModified = true;
        _suppressAuditAutoReload = true;
        try
        {
            AuditStartDate = null;
            AuditEndDate = null;
            AuditCurrentPage = 1;
            AuditDateValidationError = string.Empty;
        }
        finally
        {
            _suppressAuditAutoReload = false;
        }

        return IsAuthenticated ? LoadAuditLogsAsync(ct) : Task.CompletedTask;
    }

    /// <summary>
    /// [SearchAuditLogsAsync] ページ番号を 1 へリセットし、現在の条件で監査ログを検索します。
    /// </summary>
    [RelayCommand]
    public Task SearchAuditLogsAsync(CancellationToken ct = default)
    {
        AuditCurrentPage = 1;
        return LoadAuditLogsAsync(ct);
    }

    /// <summary>
    /// [AuditPreviousPageAsync] 監査ログの前のページを取得します。
    /// </summary>
    [RelayCommand]
    public Task AuditPreviousPageAsync(CancellationToken ct = default)
    {
        if (!AuditHasPreviousPage || AuditCurrentPage <= 1)
        {
            return Task.CompletedTask;
        }

        AuditCurrentPage--;
        return LoadAuditLogsAsync(ct);
    }

    /// <summary>
    /// [AuditNextPageAsync] 監査ログの次のページを取得します。
    /// </summary>
    [RelayCommand]
    public Task AuditNextPageAsync(CancellationToken ct = default)
    {
        if (!AuditHasNextPage)
        {
            return Task.CompletedTask;
        }

        AuditCurrentPage++;
        return LoadAuditLogsAsync(ct);
    }

    /// <summary>
    /// [LoadAuditLogsAsync] 期間・フィルタ・ページング条件を検証して監査ログ一覧を取得し、表示を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadAuditLogsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!TryBuildAuditDateRange(out DateTimeOffset? fromUtc, out DateTimeOffset? toUtc))
        {
            return;
        }

        DesktopAuditLogPage? result = await _apiClient.GetAuditLogsPagedAsync(
            fromUtc: fromUtc,
            toUtc: toUtc,
            page: AuditCurrentPage,
            pageSize: SelectedAuditPageSize,
            category: SelectedAuditCategoryFilter,
            result: SelectedAuditResultFilter,
            keyword: AuditSearchQuery,
            ct: ct);

        if (result is null)
        {
            AuditLogs.Clear();
            ApplyPagedAuditMetadata(0, 1, SelectedAuditPageSize, 0, false, false);
            RebuildAuditLogRows();
            OperationFeedback = _apiClient.LastErrorMessage ?? "監査ログの取得に失敗しました。";
            return;
        }

        ApplyPagedAuditResponse(result);
        AuditRawJsonText = JsonSerializer.Serialize(result, PrettyJsonOptions);
        OperationFeedback = AuditTotalCount == 0
            ? "指定された期間・条件に一致する監査ログはありません"
            : $"監査ログを読み込みました。{AuditPaginationSummaryText}です。";
    });

    /// <summary>
    /// [VerifyAuditLogsAsync] 監査ログの現在ページを取得し、ハッシュチェーン全体の改ざん検知検証を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：検証結果は AuditIntegritySummary、詳細ステータスカード、および OperationFeedback へ反映されます。
    /// </remarks>
    [RelayCommand]
    public Task VerifyAuditLogsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopAuditLogPage? pageRes = null;
        if (TryBuildAuditDateRange(out DateTimeOffset? fromUtc, out DateTimeOffset? toUtc))
        {
            pageRes = await _apiClient.GetAuditLogsPagedAsync(
                fromUtc: fromUtc,
                toUtc: toUtc,
                page: AuditCurrentPage,
                pageSize: SelectedAuditPageSize,
                category: SelectedAuditCategoryFilter,
                result: SelectedAuditResultFilter,
                keyword: AuditSearchQuery,
                ct: ct);
            if (pageRes is not null)
            {
                ApplyPagedAuditResponse(pageRes);
            }
        }

        DesktopAuditIntegrity? res = await _apiClient.VerifyAuditIntegrityAsync(ct);
        _lastAuditIntegrity = res;
        ApplyAuditIntegrityDisplay(res);
        AuditRawJsonText = JsonSerializer.Serialize(new { integrity = res, logs = pageRes }, PrettyJsonOptions);
        OperationFeedback = $"Audit verification: {AuditIntegritySummary}";
    });

    /// <summary>
    /// [HandleAuditDateFilterChanged] 開始日・終了日の変更時に整合性チェックを行い、妥当であれば 1 ページ目から再検索します。
    /// </summary>
    private void HandleAuditDateFilterChanged()
    {
        if (_suppressAuditAutoReload) return;
        _auditDateUserModified = true;
        AuditCurrentPage = 1;
        if (!TryBuildAuditDateRange(out _, out _))
        {
            return;
        }

        if (IsAuthenticated && IsScr043)
        {
            _ = LoadAuditLogsAsync();
        }
    }

    /// <summary>
    /// [DebounceAuditSearchReloadAsync] キーワード連続入力時の過剰な API 呼び出しを抑制するため 300ms 待機後に再読込を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    private async Task DebounceAuditSearchReloadAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(300, ct);
            await InvokeOnUiThreadAsync(() =>
            {
                if (IsAuthenticated && IsScr043)
                {
                    _ = LoadAuditLogsAsync();
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer input
        }
    }

    /// <summary>
    /// [TryBuildAuditDateRange] 入力された開始日・終了日を表示タイムゾーンの UTC 範囲へ変換・検証します。
    /// </summary>
    /// <param name="fromUtc">変換後の開始 UTC 日時。</param>
    /// <param name="toUtc">変換後の終了 UTC 日時。</param>
    /// <returns>範囲が有効な場合は true、逆転エラー時は false。</returns>
    private bool TryBuildAuditDateRange(out DateTimeOffset? fromUtc, out DateTimeOffset? toUtc)
    {
        DateOnly? start = AuditStartDate.HasValue ? DateOnly.FromDateTime(AuditStartDate.Value) : null;
        DateOnly? end = AuditEndDate.HasValue ? DateOnly.FromDateTime(AuditEndDate.Value) : null;
        bool valid = DisplayTimeZoneHelper.TryGetDateRangeUtc(start, end, ActiveDisplayTimeZone, out fromUtc, out toUtc, out string? error);
        if (!valid)
        {
            AuditDateValidationError = error ?? "開始日は終了日以前の日付を指定してください。";
            OperationFeedback = AuditDateValidationError;
            return false;
        }

        AuditDateValidationError = string.Empty;
        return true;
    }

    /// <summary>
    /// [ApplyPagedAuditResponse] API から取得したページング済み監査ログレスポンスをコレクションと状態プロパティへ反映します。
    /// </summary>
    /// <param name="result">取得したページレスポンス。</param>
    private void ApplyPagedAuditResponse(DesktopAuditLogPage result)
    {
        AuditLogs.Clear();
        foreach (DesktopAuditLog l in result.Items)
        {
            AuditLogs.Add(l);
        }

        ApplyPagedAuditMetadata(
            result.TotalCount,
            result.Page,
            result.PageSize,
            result.TotalPages,
            result.HasPreviousPage,
            result.HasNextPage);
        RebuildAuditLogRows();
    }

    /// <summary>
    /// [ApplyPagedAuditMetadata] ページネーション状態の各種表示プロパティを更新します。
    /// </summary>
    private void ApplyPagedAuditMetadata(
        int totalCount,
        int page,
        int pageSize,
        int totalPages,
        bool hasPreviousPage,
        bool hasNextPage)
    {
        AuditTotalCount = totalCount;
        AuditCurrentPage = Math.Max(1, page);
        AuditTotalPages = Math.Max(0, totalPages);
        AuditHasPreviousPage = hasPreviousPage;
        AuditHasNextPage = hasNextPage;
        IsAuditLogEmpty = totalCount == 0 || AuditLogs.Count == 0;

        if (IsAuditLogEmpty)
        {
            AuditPaginationSummaryText = "全 0 件(ページ 0 / 0)";
            AuditLogCountText = "0 件";
        }
        else
        {
            int start = (AuditCurrentPage - 1) * pageSize + 1;
            int end = start + AuditLogs.Count - 1;
            AuditPaginationSummaryText = $"全 {totalCount} 件中 {start}〜{end} 件を表示(ページ {AuditCurrentPage} / {AuditTotalPages})";
            AuditLogCountText = AuditPaginationSummaryText;
        }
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

    /// <summary>
    /// [RebuildAuditLogRows] サーバーから取得済みの現在ページ AuditLogs を表示タイムゾーンで整形し AuditLogRows を再構築します。
    /// </summary>
    private void RebuildAuditLogRows()
    {
        Guid? prevSelectedId = SelectedAuditLogRow?.Id;
        AuditLogRows.Clear();

        foreach (DesktopAuditLog item in AuditLogs)
        {
            string cat = ClassifyAuditCategory(item.Action);
            bool isFail = IsAuditFailureResult(item.Result);

            (string catBg, string catFg) = cat switch
            {
                "AUTH" => ("#1E3A8A", "#BFDBFE"),
                "SETTINGS" => ("#3B0764", "#E9D5FF"),
                "USER" => ("#0F766E", "#CCFBF1"),
                "VFS" => ("#78350F", "#FEF3C7"),
                _ => ("#1E293B", "#CBD5E1"),
            };

            string resBg = isFail ? "#7F1D1D" : "#064E3B";
            string resFg = isFail ? "#FECACA" : "#A7F3D0";
            string actor = string.IsNullOrWhiteSpace(item.ActorId)
                ? item.ActorType
                : $"{item.ActorType}: {item.ActorId}";
            string shortHash = !string.IsNullOrEmpty(item.EntryHash) && item.EntryHash.Length > 12
                ? $"{item.EntryHash[..12]}…"
                : (string.IsNullOrEmpty(item.EntryHash) ? "-" : item.EntryHash);

            AuditLogRows.Add(new DesktopAuditLogRow(
                item.Id,
                FormatUiDateTime(item.OccurredAtUtc, "yyyy/MM/dd HH:mm:ss"),
                cat,
                catBg,
                catFg,
                item.Action,
                item.Result,
                isFail,
                resBg,
                resFg,
                actor,
                string.IsNullOrWhiteSpace(item.SourceIp) ? "-" : item.SourceIp,
                string.IsNullOrWhiteSpace(item.TargetResource) ? "-" : item.TargetResource,
                shortHash,
                item.EntryHash,
                item.PrevHash,
                PrettyFormatAuditJson(item.DetailJson),
                item));
        }

        IsAuditLogEmpty = AuditLogs.Count == 0;
        if (prevSelectedId is { } selId)
        {
            SelectedAuditLogRow = AuditLogRows.FirstOrDefault(r => r.Id == selId);
        }
    }

    /// <summary>
    /// [ApplyAuditIntegrityDisplay] ハッシュチェーン整合性検証結果をステータスカード用プロパティへ反映します。
    /// </summary>
    /// <param name="res">検証結果 DTO。</param>
    private void ApplyAuditIntegrityDisplay(DesktopAuditIntegrity? res)
    {
        if (res is null)
        {
            HasAuditIntegrityResult = true;
            IsAuditIntegrityValid = false;
            AuditIntegritySummary = "検証失敗";
            AuditIntegrityStatusTitle = "⚠ ハッシュチェーン整合性検証に失敗しました";
            AuditIntegrityVerifiedAtText = FormatUiDateTime(DateTimeOffset.UtcNow, "yyyy/MM/dd HH:mm:ss");
            AuditIntegrityCheckedCountText = "-";
            AuditIntegrityDetailText = _apiClient.LastErrorMessage ?? "サーバーから検証結果を取得できませんでした。";
            AuditIntegrityCardBackground = "#2A1215";
            AuditIntegrityCardBorderBrush = "#EF4444";
            AuditIntegrityStatusForeground = "#FECACA";
            return;
        }

        HasAuditIntegrityResult = true;
        IsAuditIntegrityValid = res.IsValid;
        AuditIntegritySummary = $"Valid={res.IsValid}, Checked={res.CheckedCount}";
        AuditIntegrityCheckedCountText = $"{res.CheckedCount} 件";
        AuditIntegrityVerifiedAtText = res.VerifiedAtUtc is { } vat
            ? FormatUiDateTime(vat, "yyyy/MM/dd HH:mm:ss")
            : FormatUiDateTime(DateTimeOffset.UtcNow, "yyyy/MM/dd HH:mm:ss");

        if (res.IsValid)
        {
            AuditIntegrityStatusTitle = $"✓ ハッシュチェーン整合性: 正常(全 {res.CheckedCount} 件の改ざんなし)";
            AuditIntegrityDetailText = res.CheckedCount > 0
                ? $"先頭ハッシュ: {res.FirstEntryHash ?? "-"}\n末尾ハッシュ: {res.LastEntryHash ?? "-"}"
                : "監査ログレコードは 0 件です。ジェネシス状態で正常です。";
            AuditIntegrityCardBackground = "#062E24";
            AuditIntegrityCardBorderBrush = "#22C55E";
            AuditIntegrityStatusForeground = "#86EFAC";
        }
        else
        {
            AuditIntegrityStatusTitle = "⚠ ハッシュチェーン不整合(改ざんの可能性)を検出しました";
            AuditIntegrityDetailText = $"不整合レコード ID: {res.MismatchRecordId?.ToString() ?? "-"}\n期待値 PrevHash: {res.ExpectedPrevHash ?? "-"}\n実測値 PrevHash: {res.ActualPrevHash ?? "-"}";
            AuditIntegrityCardBackground = "#3B1114";
            AuditIntegrityCardBorderBrush = "#EF4444";
            AuditIntegrityStatusForeground = "#FECACA";
        }
    }

    /// <summary>
    /// [ClassifyAuditCategory] 監査ログのアクション名から表示用カテゴリを分類します。
    /// </summary>
    /// <param name="action">アクション文字列。</param>
    /// <returns>カテゴリ文字列。</returns>
    private static string ClassifyAuditCategory(string? action)
    {
        string a = (action ?? string.Empty).ToUpperInvariant();
        if (a.Contains("LOGIN", StringComparison.Ordinal) || a.Contains("MFA", StringComparison.Ordinal)
            || a.Contains("TOTP", StringComparison.Ordinal) || a.Contains("PASSKEY", StringComparison.Ordinal)
            || a.Contains("SESSION", StringComparison.Ordinal) || a.Contains("BOOTSTRAP", StringComparison.Ordinal)
            || a.Contains("LOGOUT", StringComparison.Ordinal) || a.Contains("LOCK", StringComparison.Ordinal))
        {
            return "AUTH";
        }

        if (a.Contains("SETTING", StringComparison.Ordinal) || a.Contains("CERT", StringComparison.Ordinal)
            || a.Contains("TLS", StringComparison.Ordinal) || a.Contains("ACL_CLIENT", StringComparison.Ordinal))
        {
            return "SETTINGS";
        }

        if (a.Contains("USER", StringComparison.Ordinal) || a.Contains("GROUP", StringComparison.Ordinal)
            || a.Contains("ADMIN", StringComparison.Ordinal))
        {
            return "USER";
        }

        if (a.Contains("MOUNT", StringComparison.Ordinal) || a.Contains("ACL", StringComparison.Ordinal)
            || a.Contains("QUOTA", StringComparison.Ordinal) || a.Contains("GC", StringComparison.Ordinal)
            || a.Contains("VFS", StringComparison.Ordinal))
        {
            return "VFS";
        }

        return "OTHER";
    }

    /// <summary>
    /// [IsAuditFailureResult] 監査ログ結果が失敗または拒否系であるかを判定します。
    /// </summary>
    /// <param name="result">結果文字列。</param>
    /// <returns>失敗系の場合は true。</returns>
    private static bool IsAuditFailureResult(string? result)
    {
        string u = (result ?? string.Empty).ToUpperInvariant();
        return u.Contains("FAIL", StringComparison.Ordinal) || u.Contains("DENY", StringComparison.Ordinal)
            || u.Contains("DENIED", StringComparison.Ordinal) || u.Contains("ERROR", StringComparison.Ordinal)
            || u.Contains("BLOCK", StringComparison.Ordinal) || u.Contains("LOCK", StringComparison.Ordinal);
    }

    /// <summary>
    /// [PrettyFormatAuditJson] 詳細 JSON 文字列をインデント整形して返します。
    /// </summary>
    /// <param name="raw">整形前の JSON 文字列。</param>
    /// <returns>整形後の文字列。</returns>
    private static string PrettyFormatAuditJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "{}";
        try
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            return JsonSerializer.Serialize(doc.RootElement, PrettyJsonOptions);
        }
        catch
        {
            return raw;
        }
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

    /// <summary>
    /// [LoadSystemInfoAsync] 認証済み管理者向けに GET /api/v1/system/info を呼び出し SCR-050 表示項目を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadSystemInfoAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopSystemInfo? info = await _apiClient.GetSystemInfoAsync(ct);
        if (info is null)
        {
            HelpCopyFeedbackMessage = _apiClient.LastErrorMessage ?? "システム情報の取得に失敗しました。";
            OperationFeedback = HelpCopyFeedbackMessage;
            return;
        }

        _lastSystemInfo = info;
        SystemProductName = string.IsNullOrWhiteSpace(info.ProductName) ? "JinraiFTPD" : info.ProductName;
        SystemHostVersion = info.HostVersion;
        SystemEngineVersion = info.EngineVersion;
        SystemDotnetRuntime = info.DotnetRuntime;
        SystemOsDescription = info.OsDescription;
        SystemDataDirectory = info.DataDirectory;
        SystemServerStartedAtDisplay = FormatUiDateTime(info.ServerStartedAtUtc, "yyyy/MM/dd HH:mm:ss");
        OperationFeedback = "システム・バージョン情報を更新しました。";
    });

    /// <summary>
    /// [BuildEnvironmentInfoCopyText] 不具合報告や調査用に貼り付けやすい整形済み環境情報テキストを生成します。
    /// </summary>
    /// <returns>環境情報サマリーテキスト。</returns>
    public string BuildEnvironmentInfoCopyText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Product        : {SystemProductName}");
        sb.AppendLine($"Desktop App    : {DesktopAppVersion}");
        sb.AppendLine($"Host Version   : {SystemHostVersion}");
        sb.AppendLine($"Rust Engine    : {SystemEngineVersion}");
        sb.AppendLine($".NET Runtime   : {SystemDotnetRuntime}");
        sb.AppendLine($"OS             : {SystemOsDescription}");
        sb.AppendLine($"DataDirectory  : {SystemDataDirectory}");
        sb.AppendLine($"ServerStarted  : {SystemServerStartedAtDisplay} (TimeZone: {ActiveDisplayTimeZone})");
        sb.Append($"Endpoint       : {ConnectedServerUrl}");
        return sb.ToString();
    }

    /// <summary>
    /// [CopyEnvironmentInfoAsync] 整形済み環境情報テキストをクリップボードへコピーし通知メッセージを表示します。
    /// </summary>
    [RelayCommand]
    public async Task CopyEnvironmentInfoAsync()
    {
        string text = BuildEnvironmentInfoCopyText();
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(text);
        }

        HelpCopyFeedbackMessage = "環境情報をクリップボードへコピーしました。";
        OperationFeedback = HelpCopyFeedbackMessage;
    }

    /// <summary>
    /// [CopyCliCommandAsync] 指定された CLI 復旧コマンドをクリップボードへコピーします。
    /// </summary>
    /// <param name="command">コピー対象の CLI コマンド文字列。</param>
    [RelayCommand]
    public async Task CopyCliCommandAsync(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(command);
        }

        HelpCopyFeedbackMessage = $"コピーしました: {command}";
        OperationFeedback = HelpCopyFeedbackMessage;
    }

    /// <summary>
    /// [ResolveDesktopAppVersion] Desktop アセンブリのバージョン文字列を解決します。
    /// </summary>
    private static string ResolveDesktopAppVersion()
    {
        Assembly asm = typeof(MainWindowViewModel).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
        }

        return asm.GetName().Version?.ToString(3) ?? "0.1.0";
    }

    /// <summary>
    /// [OnFolderBrowserSelectedEntryChanged] フォルダ参照一覧で行が選択された際に下部「選択中のパス」を同期更新します。
    /// </summary>
    /// <param name="value">選択されたエントリ（未選択時は null）。</param>
    /// <remarks>
    /// 注意点：行選択が解除された場合は現在表示中のフォルダパスをフォールバックとして設定します。
    /// </remarks>
    partial void OnFolderBrowserSelectedEntryChanged(FolderBrowserEntryItem? value)
    {
        if (value is not null)
        {
            FolderBrowserSelectedPath = value.FullPath;
        }
        else if (!string.IsNullOrWhiteSpace(FolderBrowserCurrentPath))
        {
            FolderBrowserSelectedPath = FolderBrowserCurrentPath;
        }
        else
        {
            FolderBrowserSelectedPath = null;
        }
    }

    /// <summary>
    /// [OpenFolderBrowserAsync] 指定した物理パス入力欄向けにサーバー側フォルダ参照モーダルを開き、ドライブ一覧を読み込みます。
    /// </summary>
    /// <param name="targetKey">反映先を識別するキー（"SetupStep4" / "VfsEditor" / "MountWizard"）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：モーダルを開いた直後に GET /api/v1/system/filesystem/browse のルート一覧を取得します。
    /// </remarks>
    [RelayCommand]
    public Task OpenFolderBrowserAsync(string? targetKey, CancellationToken ct = default)
    {
        FolderBrowserTargetKey = string.IsNullOrWhiteSpace(targetKey) ? "VfsEditor" : targetKey.Trim();
        FolderBrowserCurrentPath = null;
        FolderBrowserParentPath = null;
        FolderBrowserSelectedEntry = null;
        FolderBrowserSelectedPath = null;
        FolderBrowserErrorMessage = null;
        FolderBrowserEntries.Clear();
        FolderBrowserBreadcrumbs.Clear();
        IsFolderBrowserEmpty = false;
        IsFolderBrowserOpen = true;
        return LoadFolderBrowserPathAsync(null, ct);
    }

    /// <summary>
    /// [LoadFolderBrowserPathAsync] 指定したサーバー側パスのドライブまたはサブディレクトリ一覧を API から取得して表示を更新します。
    /// </summary>
    /// <param name="path">参照対象のサーバー側パス（null または空文字でルートドライブ一覧）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：403/404 等のサーバーエラー時はモーダル内のエラーバナーへ詳細を表示します。
    /// </remarks>
    [RelayCommand]
    public Task LoadFolderBrowserPathAsync(string? path, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        FolderBrowserIsLoading = true;
        FolderBrowserErrorMessage = null;
        try
        {
            DesktopFilesystemBrowseResponse? resp = await _apiClient.BrowseFilesystemAsync(path, ct);
            if (resp is null)
            {
                FolderBrowserErrorMessage = _apiClient.LastErrorMessage ?? "フォルダ一覧の取得に失敗しました。";
                return;
            }

            FolderBrowserCurrentPath = string.IsNullOrWhiteSpace(resp.CurrentPath) ? null : resp.CurrentPath;
            FolderBrowserParentPath = string.IsNullOrWhiteSpace(resp.ParentPath) ? null : resp.ParentPath;
            FolderBrowserEntries.Clear();
            foreach (DesktopFilesystemEntry entry in resp.Entries)
            {
                bool isDrive = string.Equals(entry.Kind, "Drive", StringComparison.OrdinalIgnoreCase);
                FolderBrowserEntries.Add(new FolderBrowserEntryItem(
                    Name: entry.Name,
                    FullPath: entry.FullPath,
                    Kind: entry.Kind,
                    Label: string.IsNullOrWhiteSpace(entry.Label) ? entry.Name : entry.Label,
                    IconText: isDrive ? "[Drive]" : "[Dir]",
                    SecondaryPathText: isDrive ? entry.FullPath : string.Empty));
            }

            IsFolderBrowserEmpty = FolderBrowserEntries.Count == 0;
            RebuildFolderBreadcrumbs(FolderBrowserCurrentPath);
            FolderBrowserSelectedEntry = null;
            FolderBrowserSelectedPath = FolderBrowserCurrentPath;
        }
        finally
        {
            FolderBrowserIsLoading = false;
        }
    });

    /// <summary>
    /// [NavigateFolderBrowserUpAsync] 1 つ上の親フォルダ（ドライブ直下時はドライブ一覧）へ移動します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ルートドライブ一覧を表示中の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public Task NavigateFolderBrowserUpAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(FolderBrowserCurrentPath))
        {
            return Task.CompletedTask;
        }

        return LoadFolderBrowserPathAsync(FolderBrowserParentPath, ct);
    }

    /// <summary>
    /// [RefreshFolderBrowserAsync] 現在開いているフォルダ一覧をサーバーから再取得します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：現在パスをそのまま再取得します。
    /// </remarks>
    [RelayCommand]
    public Task RefreshFolderBrowserAsync(CancellationToken ct = default)
        => LoadFolderBrowserPathAsync(FolderBrowserCurrentPath, ct);

    /// <summary>
    /// [OpenFolderBrowserEntryAsync] 指定されたドライブまたはフォルダエントリの下位階層を開きます。
    /// </summary>
    /// <param name="entry">開くエントリ（null の場合は現在選択中のエントリを使用）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ダブルクリックまたは行内「開く」ボタンから呼び出されます。
    /// </remarks>
    [RelayCommand]
    public Task OpenFolderBrowserEntryAsync(FolderBrowserEntryItem? entry, CancellationToken ct = default)
    {
        FolderBrowserEntryItem? target = entry ?? FolderBrowserSelectedEntry;
        if (target is null || string.IsNullOrWhiteSpace(target.FullPath))
        {
            return Task.CompletedTask;
        }

        return LoadFolderBrowserPathAsync(target.FullPath, ct);
    }

    /// <summary>
    /// [ConfirmFolderBrowser] 選択中のパスを対象の物理パス入力欄へセミコロン連結（重複時はスキップ通知）してモーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：余分な空白・末尾セミコロンを正規化し、大文字・小文字および末尾区切り文字違いの重複を防止します。
    /// </remarks>
    [RelayCommand]
    public void ConfirmFolderBrowser()
    {
        if (string.IsNullOrWhiteSpace(FolderBrowserSelectedPath))
        {
            return;
        }

        string currentValue = FolderBrowserTargetKey switch
        {
            "SetupStep4" => SetupMountPhysicalPaths,
            "MountWizard" => MountWizardPhysicalPaths,
            "AcmeWebroot" => AcmeWebrootPath,
            "AcmeHookDeploy" => AcmeHookDeployDirectory,
            _ => VfsPhysicalPathsText,
        };

        if (FolderBrowserTargetKey == "AcmeWebroot")
        {
            AcmeWebrootPath = FolderBrowserSelectedPath.Trim();
            IsFolderBrowserOpen = false;
            OperationFeedback = $"Webroot パスを設定しました: {AcmeWebrootPath}";
            return;
        }

        if (FolderBrowserTargetKey == "AcmeHookDeploy")
        {
            AcmeHookDeployDirectory = FolderBrowserSelectedPath.Trim();
            IsFolderBrowserOpen = false;
            OperationFeedback = $"配置先フォルダを設定しました: {AcmeHookDeployDirectory}";
            return;
        }

        PhysicalPathAppendResult result = PhysicalPathHelper.AppendPath(currentValue, FolderBrowserSelectedPath);
        switch (FolderBrowserTargetKey)
        {
            case "SetupStep4":
                SetupMountPhysicalPaths = result.CombinedPaths;
                break;
            case "MountWizard":
                MountWizardPhysicalPaths = result.CombinedPaths;
                break;
            default:
                VfsPhysicalPathsText = result.CombinedPaths;
                break;
        }

        IsFolderBrowserOpen = false;
        OperationFeedback = result.IsDuplicate
            ? "すでに追加済みのパスです"
            : $"物理パスを追加しました: {result.NormalizedAddedPath}";
    }

    /// <summary>
    /// [CancelFolderBrowser] 何も変更せずにサーバー側フォルダ参照モーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：入力欄の既存値は一切変更されません。
    /// </remarks>
    [RelayCommand]
    public void CancelFolderBrowser()
    {
        IsFolderBrowserOpen = false;
    }

    /// <summary>
    /// [RebuildFolderBreadcrumbs] 現在のサーバー側パスを階層ごとのパンくずリストへ分解して構築します。
    /// </summary>
    /// <param name="currentPath">現在のフルパス（ルートドライブ一覧時は null）。</param>
    /// <remarks>
    /// 注意点：Windows ドライブパス・UNC パス・Linux POSIX パスのすべてに対応します。
    /// </remarks>
    private void RebuildFolderBreadcrumbs(string? currentPath)
    {
        FolderBrowserBreadcrumbs.Clear();
        FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem("ドライブ一覧", null));
        if (string.IsNullOrWhiteSpace(currentPath))
        {
            return;
        }

        if (currentPath.Length >= 3 && char.IsAsciiLetter(currentPath[0]) && currentPath[1] == ':' && currentPath[2] == '\\')
        {
            string driveRoot = currentPath[..3];
            FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(driveRoot, driveRoot));
            string[] segments = currentPath[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            string acc = driveRoot;
            foreach (string seg in segments)
            {
                acc = acc.EndsWith('\\') ? $"{acc}{seg}" : $"{acc}\\{seg}";
                FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(seg, acc));
            }
            return;
        }

        if (currentPath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            string[] parts = currentPath[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                string shareRoot = $@"\\{parts[0]}\{parts[1]}";
                FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(shareRoot, shareRoot));
                string acc = shareRoot;
                for (int i = 2; i < parts.Length; i++)
                {
                    acc = $@"{acc}\{parts[i]}";
                    FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(parts[i], acc));
                }
            }
            else
            {
                FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(currentPath, currentPath));
            }
            return;
        }

        FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem("/", "/"));
        string[] posixSegments = currentPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string posixAcc = string.Empty;
        foreach (string seg in posixSegments)
        {
            posixAcc = $"{posixAcc}/{seg}";
            FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(seg, posixAcc));
        }
    }
}
