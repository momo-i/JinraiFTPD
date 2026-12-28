// ============================================================================
// ファイル名 : MainWindowViewModel.Settings.cs
// 機能概要   : サーバー設定・デュアルスタック待受制御・表示タイムゾーン・ログ保持設定ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-28
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// サーバー設定・デュアルスタック待受制御・表示タイムゾーン・ログ保持設定ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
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
    [ObservableProperty] private bool _settingPreferPostQuantumKeyExchange = true;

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
    [NotifyPropertyChangedFor(nameof(CanReloadServerSettings))]
    [NotifyPropertyChangedFor(nameof(CanSaveServerSettings))]
    private bool _isSettingsActionBusy;

    /// <summary>SCR-040 の再読み込みボタンが操作可能かどうかを返します。</summary>
    public bool CanReloadServerSettings => !IsSettingsActionBusy;

    /// <summary>SCR-040 の保存ボタンが操作可能かどうかを返します（最高管理者かつ非通信時）。</summary>
    public bool CanSaveServerSettings => CanAdminister && !IsSettingsActionBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSec1Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec2Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec3Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec4Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec5Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec6Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec7Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec8Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec9Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec10Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec11Feedback))]
    [NotifyPropertyChangedFor(nameof(HasFooterSettingsFeedback))]
    private string? _activeSettingsFeedbackSection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSec1Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec2Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec3Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec4Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec5Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec6Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec7Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec8Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec9Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec10Feedback))]
    [NotifyPropertyChangedFor(nameof(HasSec11Feedback))]
    [NotifyPropertyChangedFor(nameof(HasFooterSettingsFeedback))]
    private string _settingsFeedbackMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SettingsFeedbackBackground))]
    [NotifyPropertyChangedFor(nameof(SettingsFeedbackBorderBrush))]
    [NotifyPropertyChangedFor(nameof(SettingsFeedbackForeground))]
    private bool _isSettingsFeedbackError;

    public bool HasSec1Feedback => IsSectionFeedbackVisible("sec1");
    public bool HasSec2Feedback => IsSectionFeedbackVisible("sec2");
    public bool HasSec3Feedback => IsSectionFeedbackVisible("sec3");
    public bool HasSec4Feedback => IsSectionFeedbackVisible("sec4");
    public bool HasSec5Feedback => IsSectionFeedbackVisible("sec5");
    public bool HasSec6Feedback => IsSectionFeedbackVisible("sec6");
    public bool HasSec7Feedback => IsSectionFeedbackVisible("sec7");
    public bool HasSec8Feedback => IsSectionFeedbackVisible("sec8");
    public bool HasSec9Feedback => IsSectionFeedbackVisible("sec9");
    public bool HasSec10Feedback => IsSectionFeedbackVisible("sec10");
    public bool HasSec11Feedback => IsSectionFeedbackVisible("sec11");
    public bool HasFooterSettingsFeedback =>
        string.IsNullOrEmpty(ActiveSettingsFeedbackSection) && !string.IsNullOrWhiteSpace(SettingsFeedbackMessage);

    public string SettingsFeedbackBackground => IsSettingsFeedbackError ? "#450A0A" : "#064E3B";
    public string SettingsFeedbackBorderBrush => IsSettingsFeedbackError ? "#EF4444" : "#22C55E";
    public string SettingsFeedbackForeground => IsSettingsFeedbackError ? "#FECACA" : "#86EFAC";

    private static readonly HashSet<string> ValidSettingsSectionKeys = new(StringComparer.Ordinal)
    {
        "sec1", "sec2", "sec3", "sec4", "sec5", "sec6", "sec7", "sec8", "sec9", "sec10", "sec11",
    };

    private bool IsSectionFeedbackVisible(string key) =>
        string.Equals(ActiveSettingsFeedbackSection, key, StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(SettingsFeedbackMessage);

    private static string? NormalizeSettingsSectionKey(string? sectionKey)
    {
        if (string.IsNullOrWhiteSpace(sectionKey))
        {
            return null;
        }

        string trimmed = sectionKey.Trim().ToLowerInvariant();
        return ValidSettingsSectionKeys.Contains(trimmed) ? trimmed : null;
    }

    private void ClearSettingsSectionFeedback()
    {
        ActiveSettingsFeedbackSection = null;
        SettingsFeedbackMessage = string.Empty;
        IsSettingsFeedbackError = false;
    }

    private void SetSettingsSectionFeedback(string? sectionKey, string message, bool isError)
    {
        ActiveSettingsFeedbackSection = NormalizeSettingsSectionKey(sectionKey);
        IsSettingsFeedbackError = isError;
        SettingsFeedbackMessage = message;
    }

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
        new(0, "無限 (0秒 / 既定)"),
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
    public Task LoadSettingsAsync(CancellationToken ct = default) =>
        LoadSettingsCoreAsync(sectionKey: null, isManualReload: false, ct);

    /// <summary>
    /// [ReloadServerSettingsAsync] 指定セクションの操作としてサーバー設定全体を再読み込みし、直下へフィードバックを表示します。
    /// </summary>
    /// <param name="sectionKey">操作元セクション識別子（<c>sec1</c>〜<c>sec11</c>、省略時はフッター表示）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ReloadServerSettingsAsync(string? sectionKey = null, CancellationToken ct = default) =>
        LoadSettingsCoreAsync(sectionKey, isManualReload: true, ct);

    private Task LoadSettingsCoreAsync(string? sectionKey, bool isManualReload, CancellationToken ct) => RunSafeAsync(async () =>
    {
        if (IsSettingsActionBusy)
        {
            return;
        }

        ClearSettingsSectionFeedback();
        IsSettingsActionBusy = true;
        try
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
                string errMsg = _apiClient.LastErrorMessage ?? "サーバー設定の取得に失敗しました。";
                SetSettingsSectionFeedback(sectionKey, errMsg, isError: true);
                OperationFeedback = errMsg;
                return;
            }

            ApplyDualStackBindSettingsToUi(d);
            SettingBindAddress = string.IsNullOrWhiteSpace(d.BindAddress) ? "0.0.0.0" : d.BindAddress;
            SettingServerName = string.IsNullOrWhiteSpace(d.ServerName) ? "JinraiFTPD" : d.ServerName;
            SettingTlsVersionPolicy = d.TlsVersionPolicy;
            SelectedTlsPolicyOption = TlsPolicyOptions.FirstOrDefault(o => o.Value == d.TlsVersionPolicy) ?? TlsPolicyOptions[0];
            SettingPreferPostQuantumKeyExchange = d.PreferPostQuantumKeyExchange;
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
            ApplySftpSettingsToUi(d);
            ApplyAccessControlSettingsToUi(d);
            ApplyShareLinkSettingsToUi(d);
            await LoadSshHostKeysInternalAsync(ct);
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
            string loadedMsg = $"Generation={d.Generation} のサーバー設定を読み込みました。";
            OperationFeedback = loadedMsg;
            if (isManualReload)
            {
                SetSettingsSectionFeedback(sectionKey, loadedMsg, isError: false);
            }
        }
        finally
        {
            IsSettingsActionBusy = false;
        }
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
    public Task SaveSettingsAsync(CancellationToken ct = default) =>
        SaveSettingsCoreAsync(sectionKey: null, ct);

    /// <summary>
    /// [SaveServerSettingsAsync] 指定セクションの操作として画面全体のサーバー設定を保存し、直下へフィードバックを表示します。
    /// </summary>
    /// <param name="sectionKey">操作元セクション識別子（<c>sec1</c>〜<c>sec11</c>、省略時はフッター表示）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveServerSettingsAsync(string? sectionKey = null, CancellationToken ct = default) =>
        SaveSettingsCoreAsync(sectionKey, ct);

    private Task SaveSettingsCoreAsync(string? sectionKey, CancellationToken ct) => RunSafeAsync(async () =>
    {
        if (IsSettingsActionBusy || !CanAdminister)
        {
            return;
        }

        ClearSettingsSectionFeedback();
        SettingIpv4BindError = string.Empty;
        SettingIpv6BindError = string.Empty;

        string[] mgmtBindAddrs = ReadManagementBindAddressesFromUi();
        if (mgmtBindAddrs.Length == 0)
        {
            const string msg = "管理画面の待受 IP アドレスを 1 件以上指定してください。";
            SetSettingsSectionFeedback(sectionKey, msg, isError: true);
            OperationFeedback = msg;
            return;
        }

        if (!TryParseWarningDaysText(SettingAccountExpiryWarningDaysText, out int[] expiryWarningDays, out string? expiryDaysError))
        {
            SetSettingsSectionFeedback(sectionKey, expiryDaysError!, isError: true);
            OperationFeedback = expiryDaysError!;
            return;
        }

        IsSettingsActionBusy = true;
        try
        {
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

            DesktopServerSettings? saved = await _apiClient.UpdateSettingsFullAsync(AttachShareLinkSettings(AttachAccessControlSettings(AttachSftpSettings(AttachIpBlockSettings(AttachNotificationSettings(new DesktopServerSettings(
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
                LogCompressArchive: SettingLogCompressArchive,
                PreferPostQuantumKeyExchange: SettingPreferPostQuantumKeyExchange)))), expiryWarningDays)), ct);

            if (saved is null)
            {
                string errMsg = _apiClient.LastErrorMessage ?? "サーバー設定の保存に失敗しました。";
                ApplyDualStackBindValidationError(errMsg);
                SetSettingsSectionFeedback(sectionKey, errMsg, isError: true);
                OperationFeedback = errMsg;
                return;
            }

            ApplyDualStackBindSettingsToUi(saved);
            SettingPreferPostQuantumKeyExchange = saved.PreferPostQuantumKeyExchange;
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
            ApplySftpSettingsToUi(saved);
            ApplyAccessControlSettingsToUi(saved);
            ApplyShareLinkSettingsToUi(saved);
            await LoadSshHostKeysInternalAsync(ct, showFeedback: false, preserveFeedback: true);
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
            string savedMsg = needsRestart
                ? $"ConfigGeneration={saved.Generation} でサーバー設定を保存しました。管理画面の待受アドレス/ポート変更はサーバー再起動後に反映されます。"
                : $"ConfigGeneration={saved.Generation} でサーバー設定を保存・適用しました。";
            SetSettingsSectionFeedback(sectionKey, savedMsg, isError: false);
            OperationFeedback = savedMsg;
        }
        finally
        {
            IsSettingsActionBusy = false;
        }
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
            else if (part.Contains("ネットワークインターフェースに存在しません。", StringComparison.Ordinal))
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

}
