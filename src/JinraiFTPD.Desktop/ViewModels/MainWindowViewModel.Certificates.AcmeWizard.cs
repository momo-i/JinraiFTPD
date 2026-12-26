// ============================================================================
// ファイル名 : MainWindowViewModel.Certificates.AcmeWizard.cs
// 機能概要   : ACME 無料証明書取得ウィザード・ZeroSSL EAB・DNS/HTTP 外部フックスクリプト生成・ドラフト自動保存ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-26
// ============================================================================

using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// ACME 無料証明書取得ウィザード・ZeroSSL EAB・DNS/HTTP 外部フックスクリプト生成・ドラフト自動保存ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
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
        new(AcmeHookTemplateKind.HttpRemoteTransfer, "3. HTTP-01: 別 Web サーバーへ転送(SMB / scp PowerShell)"),
        new(AcmeHookTemplateKind.TeraTermHttp01, "4. HTTP-01: Tera Term マクロ(別 Linux Web サーバー SSH 自動配置・4ファイル)"),
        new(AcmeHookTemplateKind.TeraTermDns01, "5. DNS-01: Tera Term マクロ(別 Linux DNS サーバー SSH nsupdate・4ファイル)"),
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
        : "Tera Term の getpassword で使用するパスワードファイルのパスを指定すると、暗号化保存ファイル経由で接続します。未作成の場合は初回実行時に Tera Term 側で入力ダイアログが表示され、暗号化保存されます。空欄時は手動プレースホルダーが出力されます。";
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

        CancelAndDisposeCts(ref _acmeDraftDebounceCts);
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

}
