// ============================================================================
// ファイル名 : DesktopModuleRowItem.LogForwarder.cs
// 機能概要   : SIEM & ログ転送モジュール（jinrai.observability.logforwarder）向け Desktop 編集状態・選択肢・検証ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

public sealed partial class DesktopModuleRowItem
{
    /// <summary>SIEM &amp; ログ転送モジュールのマニフェスト識別子。</summary>
    public const string LogForwarderModuleId = "jinrai.observability.logforwarder";

    private Func<DesktopModuleRowItem, Task>? _testLogForwarderAction;

    // 初期スナップショット
    private string _initialLfServerName = string.Empty;
    private string _initialLfMinSeverity = "Info";
    private string _initialLfQueueCapacity = "4096";
    private bool _initialLfEvLoginSuccess = true;
    private bool _initialLfEvLoginFailed = true;
    private bool _initialLfEvFileTransfer = true;
    private bool _initialLfEvFileChange = true;
    private bool _initialLfEvSecurity = true;
    private bool _initialLfEvAudit = true;

    private bool _initialLfSyslogEnabled;
    private string _initialLfSyslogProtocol = "Tls";
    private string _initialLfSyslogHost = string.Empty;
    private string _initialLfSyslogPort = "6514";
    private string _initialLfSyslogFormat = "Rfc5424";
    private string _initialLfSyslogFacility = "16";
    private string _initialLfSyslogAppName = "jinraiftpd";
    private bool _initialLfSyslogOctetCounting = true;
    private bool _initialLfAllowPlaintextSyslog;
    private bool _initialLfSyslogAllowUntrusted;
    private string _initialLfSyslogTimeoutSeconds = "5";

    private bool _initialLfSiemEnabled;
    private string _initialLfSiemEndpointUrl = string.Empty;
    private string _initialLfSiemAuthMode = "None";
    private string _initialLfSiemAuthHeaderName = "X-API-Key";
    private bool _initialLfHasSiemAuthToken;
    private string _initialLfSiemPayloadFormat = "JsonArray";
    private string _initialLfSiemMaxBatchSize = "50";
    private string _initialLfSiemFlushIntervalSeconds = "5";
    private string _initialLfSiemTimeoutSeconds = "10";
    private bool _initialLfAllowPlaintextHttp;

    private bool _initialLfWinLogEnabled;
    private string _initialLfWinLogSourceName = "JinraiFTPD";
    private bool _suppressLfPortAutoSwitch;

    /// <summary>本行が SIEM &amp; ログ転送モジュールかどうかを取得します。</summary>
    public bool IsLogForwarderModule { get; private set; }

    /// <summary>既存の SIEM 認証トークンが設定済み（マスク済み）かどうかを取得します。</summary>
    public bool HasExistingLfSiemAuthToken { get; private set; }

    /// <summary>SIEM 認証トークン入力欄へ文字入力可能かどうかを取得します。</summary>
    public bool CanTypeLfSiemAuthToken => !ClearLfSiemAuthToken;

    /// <summary>非 Windows 環境での Windows イベントログ利用不可注意書きを表示すべきかを取得します。</summary>
    public bool ShowNonWindowsEventLogNotice => !OperatingSystem.IsWindows();

    /// <summary>無効/異常時に接続テスト前提案内を表示すべきかを取得します。</summary>
    public bool ShowLogForwarderTestHint => IsLogForwarderModule && !IsEnabledState;

    /// <summary>接続テストボタンを実行可能かどうかを取得します。</summary>
    public bool CanTestLogForwarder => IsLogForwarderModule && IsEnabledState && !IsTestingLogForwarder;

    /// <summary>接続テストボタンラベルを取得します。</summary>
    public string LogForwarderTestButtonText => IsTestingLogForwarder ? "確認中..." : "接続テスト (SIEM & ログ転送 疎通確認)";

    /// <summary>接続テスト結果バナーを表示すべきかを取得します。</summary>
    public bool HasLogForwarderTestResult => !string.IsNullOrWhiteSpace(LogForwarderTestResultMessage);

    /// <summary>接続テスト結果バナー背景色を取得します。</summary>
    public string LogForwarderTestBannerBackground => ResolveHealthBannerPalette(IsLogForwarderTestSuccess).Background;

    /// <summary>接続テスト結果バナー枠線色を取得します。</summary>
    public string LogForwarderTestBannerBorder => ResolveHealthBannerPalette(IsLogForwarderTestSuccess).Border;

    /// <summary>接続テスト結果バナー文字色を取得します。</summary>
    public string LogForwarderTestBannerForeground => ResolveHealthBannerPalette(IsLogForwarderTestSuccess).Foreground;

    /// <summary>接続テスト実行コマンドを取得します。</summary>
    public IAsyncRelayCommand? TestLogForwarderCommand { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTestLogForwarder))]
    [NotifyPropertyChangedFor(nameof(LogForwarderTestButtonText))]
    private bool _isTestingLogForwarder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogForwarderTestResult))]
    private string _logForwarderTestResultMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LogForwarderTestBannerBackground))]
    [NotifyPropertyChangedFor(nameof(LogForwarderTestBannerBorder))]
    [NotifyPropertyChangedFor(nameof(LogForwarderTestBannerForeground))]
    private bool _isLogForwarderTestSuccess;

    // 編集プロパティ
    [ObservableProperty] private string _editLfServerName = string.Empty;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedLfMinSeverityOption))] private string _editLfMinSeverity = "Info";
    [ObservableProperty] private string _editLfQueueCapacity = "4096";
    [ObservableProperty] private bool _editLfEvLoginSuccess = true;
    [ObservableProperty] private bool _editLfEvLoginFailed = true;
    [ObservableProperty] private bool _editLfEvFileTransfer = true;
    [ObservableProperty] private bool _editLfEvFileChange = true;
    [ObservableProperty] private bool _editLfEvSecurity = true;
    [ObservableProperty] private bool _editLfEvAudit = true;

    [ObservableProperty] private bool _editLfSyslogEnabled;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedLfSyslogProtocolOption))] private string _editLfSyslogProtocol = "Tls";
    [ObservableProperty] private string _editLfSyslogHost = string.Empty;
    [ObservableProperty] private string _editLfSyslogPort = "6514";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedLfSyslogFormatOption))] private string _editLfSyslogFormat = "Rfc5424";
    [ObservableProperty] private string _editLfSyslogFacility = "16";
    [ObservableProperty] private string _editLfSyslogAppName = "jinraiftpd";
    [ObservableProperty] private bool _editLfSyslogOctetCounting = true;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LfAllowPlaintextSyslogBadgeText))]
    [NotifyPropertyChangedFor(nameof(LfAllowPlaintextSyslogBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(LfAllowPlaintextSyslogBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(LfAllowPlaintextSyslogBadgeForeground))]
    private bool _editLfAllowPlaintextSyslog;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LfSyslogUntrustedCertBadgeText))]
    [NotifyPropertyChangedFor(nameof(LfSyslogUntrustedCertBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(LfSyslogUntrustedCertBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(LfSyslogUntrustedCertBadgeForeground))]
    private bool _editLfSyslogAllowUntrusted;
    [ObservableProperty] private string _editLfSyslogTimeoutSeconds = "5";

    [ObservableProperty] private bool _editLfSiemEnabled;
    [ObservableProperty] private string _editLfSiemEndpointUrl = string.Empty;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedLfSiemAuthModeOption))] private string _editLfSiemAuthMode = "None";
    [ObservableProperty] private string _editLfSiemAuthHeaderName = "X-API-Key";
    [ObservableProperty] private string _editLfSiemAuthToken = string.Empty;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanTypeLfSiemAuthToken))] private bool _clearLfSiemAuthToken;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(SelectedLfSiemPayloadFormatOption))] private string _editLfSiemPayloadFormat = "JsonArray";
    [ObservableProperty] private string _editLfSiemMaxBatchSize = "50";
    [ObservableProperty] private string _editLfSiemFlushIntervalSeconds = "5";
    [ObservableProperty] private string _editLfSiemTimeoutSeconds = "10";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LfAllowPlaintextHttpBadgeText))]
    [NotifyPropertyChangedFor(nameof(LfAllowPlaintextHttpBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(LfAllowPlaintextHttpBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(LfAllowPlaintextHttpBadgeForeground))]
    private bool _editLfAllowPlaintextHttp;

    [ObservableProperty] private bool _editLfWinLogEnabled;
    [ObservableProperty] private string _editLfWinLogSourceName = "JinraiFTPD";

    // 表示選択肢
    public IReadOnlyList<DesktopModuleSelectOption> LfSeverityDisplayOptions { get; } =
    [
        new("Info", "Info (すべて)"),
        new("Notice", "Notice 以上"),
        new("Warning", "Warning 以上"),
        new("Error", "Error のみ"),
    ];

    public IReadOnlyList<DesktopModuleSelectOption> LfSyslogProtocolDisplayOptions { get; } =
    [
        new("Tls", "TLS (推奨・既定ポート 6514)"),
        new("Tcp", "TCP (平文・既定ポート 514)"),
        new("Udp", "UDP (平文・既定ポート 514)"),
    ];

    public IReadOnlyList<DesktopModuleSelectOption> LfSyslogFormatDisplayOptions { get; } =
    [
        new("Rfc5424", "RFC 5424 (推奨)"),
        new("Cef", "CEF (Common Event Format)"),
        new("Json", "JSON (RFC 5424 ヘッダー付き)"),
    ];

    public IReadOnlyList<DesktopModuleSelectOption> LfSiemAuthModeDisplayOptions { get; } =
    [
        new("None", "認証なし"),
        new("Bearer", "Bearer トークン"),
        new("SplunkHec", "Splunk HEC"),
        new("CustomHeader", "カスタムヘッダー"),
    ];

    public IReadOnlyList<DesktopModuleSelectOption> LfSiemPayloadFormatDisplayOptions { get; } =
    [
        new("JsonArray", "JSON 配列"),
        new("Ndjson", "NDJSON (改行区切り JSON)"),
        new("SplunkHecJson", "Splunk HEC JSON"),
    ];

    public DesktopModuleSelectOption? SelectedLfMinSeverityOption
    {
        get => FindSelectOption(LfSeverityDisplayOptions, EditLfMinSeverity);
        set { if (value is not null && !string.Equals(EditLfMinSeverity, value.Value, StringComparison.Ordinal)) EditLfMinSeverity = value.Value; }
    }

    public DesktopModuleSelectOption? SelectedLfSyslogProtocolOption
    {
        get => FindSelectOption(LfSyslogProtocolDisplayOptions, EditLfSyslogProtocol);
        set { if (value is not null && !string.Equals(EditLfSyslogProtocol, value.Value, StringComparison.Ordinal)) EditLfSyslogProtocol = value.Value; }
    }

    public DesktopModuleSelectOption? SelectedLfSyslogFormatOption
    {
        get => FindSelectOption(LfSyslogFormatDisplayOptions, EditLfSyslogFormat);
        set { if (value is not null && !string.Equals(EditLfSyslogFormat, value.Value, StringComparison.Ordinal)) EditLfSyslogFormat = value.Value; }
    }

    public DesktopModuleSelectOption? SelectedLfSiemAuthModeOption
    {
        get => FindSelectOption(LfSiemAuthModeDisplayOptions, EditLfSiemAuthMode);
        set { if (value is not null && !string.Equals(EditLfSiemAuthMode, value.Value, StringComparison.Ordinal)) EditLfSiemAuthMode = value.Value; }
    }

    public DesktopModuleSelectOption? SelectedLfSiemPayloadFormatOption
    {
        get => FindSelectOption(LfSiemPayloadFormatDisplayOptions, EditLfSiemPayloadFormat);
        set { if (value is not null && !string.Equals(EditLfSiemPayloadFormat, value.Value, StringComparison.Ordinal)) EditLfSiemPayloadFormat = value.Value; }
    }

    // ポリシーバッジ（拒否=赤 / 許可=緑）
    public string LfAllowPlaintextSyslogBadgeText => ResolvePolicyTonePalette(!EditLfAllowPlaintextSyslog, "平文拒否", "平文許可").BadgeText;
    public string LfAllowPlaintextSyslogBadgeBackground => ResolvePolicyTonePalette(!EditLfAllowPlaintextSyslog, "平文拒否", "平文許可").Background;
    public string LfAllowPlaintextSyslogBadgeBorder => ResolvePolicyTonePalette(!EditLfAllowPlaintextSyslog, "平文拒否", "平文許可").Border;
    public string LfAllowPlaintextSyslogBadgeForeground => ResolvePolicyTonePalette(!EditLfAllowPlaintextSyslog, "平文拒否", "平文許可").Foreground;

    public string LfSyslogUntrustedCertBadgeText => ResolvePolicyTonePalette(!EditLfSyslogAllowUntrusted, "未検証拒否", "未検証許可").BadgeText;
    public string LfSyslogUntrustedCertBadgeBackground => ResolvePolicyTonePalette(!EditLfSyslogAllowUntrusted, "未検証拒否", "未検証許可").Background;
    public string LfSyslogUntrustedCertBadgeBorder => ResolvePolicyTonePalette(!EditLfSyslogAllowUntrusted, "未検証拒否", "未検証許可").Border;
    public string LfSyslogUntrustedCertBadgeForeground => ResolvePolicyTonePalette(!EditLfSyslogAllowUntrusted, "未検証拒否", "未検証許可").Foreground;

    public string LfAllowPlaintextHttpBadgeText => ResolvePolicyTonePalette(!EditLfAllowPlaintextHttp, "平文拒否", "平文許可").BadgeText;
    public string LfAllowPlaintextHttpBadgeBackground => ResolvePolicyTonePalette(!EditLfAllowPlaintextHttp, "平文拒否", "平文許可").Background;
    public string LfAllowPlaintextHttpBadgeBorder => ResolvePolicyTonePalette(!EditLfAllowPlaintextHttp, "平文拒否", "平文許可").Border;
    public string LfAllowPlaintextHttpBadgeForeground => ResolvePolicyTonePalette(!EditLfAllowPlaintextHttp, "平文拒否", "平文許可").Foreground;

    partial void OnIsTestingLogForwarderChanged(bool value)
        => TestLogForwarderCommand?.NotifyCanExecuteChanged();

    partial void OnClearLfSiemAuthTokenChanged(bool value)
    {
        if (value) EditLfSiemAuthToken = string.Empty;
    }

    partial void OnEditLfSyslogProtocolChanged(string value)
    {
        if (_suppressLfPortAutoSwitch) return;
        string trimmedPort = (EditLfSyslogPort ?? string.Empty).Trim();
        if (string.Equals(value, "Tls", StringComparison.OrdinalIgnoreCase) && trimmedPort == "514")
        {
            EditLfSyslogPort = "6514";
        }
        else if (!string.Equals(value, "Tls", StringComparison.OrdinalIgnoreCase) && trimmedPort == "6514")
        {
            EditLfSyslogPort = "514";
        }
    }

    /// <summary>
    /// [InitializeLogForwarderSettings] API 応答 JSON から SIEM &amp; ログ転送設定スナップショットおよびコマンドを初期化します。
    /// </summary>
    private void InitializeLogForwarderSettings(
        JsonElement? effectiveSettings,
        Func<DesktopModuleRowItem, Task>? testLogForwarderAction)
    {
        _testLogForwarderAction = testLogForwarderAction;
        if (!IsLogForwarderModule)
        {
            return;
        }

        _initialLfServerName = ReadStringSetting(effectiveSettings, "ServerName", string.Empty);
        _initialLfMinSeverity = ReadStringSetting(effectiveSettings, "MinimumSeverity", "Info");
        _initialLfQueueCapacity = ReadLongSetting(effectiveSettings, "QueueCapacity", 4096).ToString(CultureInfo.InvariantCulture);

        List<string> evList = ReadStringArraySetting(effectiveSettings, "Events");
        if (evList.Count == 0)
        {
            _initialLfEvLoginSuccess = true;
            _initialLfEvLoginFailed = true;
            _initialLfEvFileTransfer = true;
            _initialLfEvFileChange = true;
            _initialLfEvSecurity = true;
            _initialLfEvAudit = true;
        }
        else
        {
            _initialLfEvLoginSuccess = evList.Contains("LoginSuccess", StringComparer.OrdinalIgnoreCase);
            _initialLfEvLoginFailed = evList.Contains("LoginFailed", StringComparer.OrdinalIgnoreCase);
            _initialLfEvFileTransfer = evList.Contains("FileTransfer", StringComparer.OrdinalIgnoreCase);
            _initialLfEvFileChange = evList.Contains("FileChange", StringComparer.OrdinalIgnoreCase);
            _initialLfEvSecurity = evList.Contains("Security", StringComparer.OrdinalIgnoreCase);
            _initialLfEvAudit = evList.Contains("Audit", StringComparer.OrdinalIgnoreCase);
        }

        _initialLfSyslogEnabled = ReadBoolSetting(effectiveSettings, "SyslogEnabled", false);
        _initialLfSyslogProtocol = ReadStringSetting(effectiveSettings, "SyslogProtocol", "Tls");
        _initialLfSyslogHost = ReadStringSetting(effectiveSettings, "SyslogHost", string.Empty);
        _initialLfSyslogPort = ReadLongSetting(effectiveSettings, "SyslogPort", 6514).ToString(CultureInfo.InvariantCulture);
        _initialLfSyslogFormat = ReadStringSetting(effectiveSettings, "SyslogFormat", "Rfc5424");
        _initialLfSyslogFacility = ReadLongSetting(effectiveSettings, "SyslogFacility", 16).ToString(CultureInfo.InvariantCulture);
        _initialLfSyslogAppName = ReadStringSetting(effectiveSettings, "SyslogAppName", "jinraiftpd");
        _initialLfSyslogOctetCounting = ReadBoolSetting(effectiveSettings, "SyslogUseOctetCounting", true);
        _initialLfAllowPlaintextSyslog = ReadBoolSetting(effectiveSettings, "AllowPlaintextSyslog", false);
        _initialLfSyslogAllowUntrusted = ReadBoolSetting(effectiveSettings, "SyslogAllowUntrustedCertificate", false);
        _initialLfSyslogTimeoutSeconds = ReadLongSetting(effectiveSettings, "SyslogTimeoutSeconds", 5).ToString(CultureInfo.InvariantCulture);

        _initialLfSiemEnabled = ReadBoolSetting(effectiveSettings, "SiemHttpEnabled", false);
        _initialLfSiemEndpointUrl = ReadStringSetting(effectiveSettings, "SiemEndpointUrl", string.Empty);
        _initialLfSiemAuthMode = ReadStringSetting(effectiveSettings, "SiemAuthMode", "None");
        _initialLfSiemAuthHeaderName = ReadStringSetting(effectiveSettings, "SiemAuthHeaderName", "X-API-Key");
        string tokenMarker = ReadStringSetting(effectiveSettings, "SiemAuthToken", string.Empty);
        _initialLfHasSiemAuthToken = string.Equals(tokenMarker, MaskedSecretPlaceholder, StringComparison.Ordinal);
        HasExistingLfSiemAuthToken = _initialLfHasSiemAuthToken;
        _initialLfSiemPayloadFormat = ReadStringSetting(effectiveSettings, "SiemPayloadFormat", "JsonArray");
        _initialLfSiemMaxBatchSize = ReadLongSetting(effectiveSettings, "SiemMaxBatchSize", 50).ToString(CultureInfo.InvariantCulture);
        _initialLfSiemFlushIntervalSeconds = ReadLongSetting(effectiveSettings, "SiemFlushIntervalSeconds", 5).ToString(CultureInfo.InvariantCulture);
        _initialLfSiemTimeoutSeconds = ReadLongSetting(effectiveSettings, "SiemTimeoutSeconds", 10).ToString(CultureInfo.InvariantCulture);
        _initialLfAllowPlaintextHttp = ReadBoolSetting(effectiveSettings, "AllowPlaintextHttp", false);

        _initialLfWinLogEnabled = ReadBoolSetting(effectiveSettings, "WindowsEventLogEnabled", false);
        _initialLfWinLogSourceName = ReadStringSetting(effectiveSettings, "WindowsEventSourceName", "JinraiFTPD");

        TestLogForwarderCommand = new AsyncRelayCommand(
            () => _testLogForwarderAction is not null ? _testLogForwarderAction(this) : Task.CompletedTask,
            () => CanTestLogForwarder);
    }

    /// <summary>
    /// [ResetLogForwarderEditFields] SIEM &amp; ログ転送設定の編集フィールドを初期値へ戻します。
    /// </summary>
    private void ResetLogForwarderEditFields()
    {
        EditLfServerName = _initialLfServerName;
        EditLfMinSeverity = _initialLfMinSeverity;
        EditLfQueueCapacity = _initialLfQueueCapacity;
        EditLfEvLoginSuccess = _initialLfEvLoginSuccess;
        EditLfEvLoginFailed = _initialLfEvLoginFailed;
        EditLfEvFileTransfer = _initialLfEvFileTransfer;
        EditLfEvFileChange = _initialLfEvFileChange;
        EditLfEvSecurity = _initialLfEvSecurity;
        EditLfEvAudit = _initialLfEvAudit;

        _suppressLfPortAutoSwitch = true;
        try
        {
            EditLfSyslogEnabled = _initialLfSyslogEnabled;
            EditLfSyslogProtocol = _initialLfSyslogProtocol;
            EditLfSyslogHost = _initialLfSyslogHost;
            EditLfSyslogPort = _initialLfSyslogPort;
            EditLfSyslogFormat = _initialLfSyslogFormat;
            EditLfSyslogFacility = _initialLfSyslogFacility;
            EditLfSyslogAppName = _initialLfSyslogAppName;
            EditLfSyslogOctetCounting = _initialLfSyslogOctetCounting;
            EditLfAllowPlaintextSyslog = _initialLfAllowPlaintextSyslog;
            EditLfSyslogAllowUntrusted = _initialLfSyslogAllowUntrusted;
            EditLfSyslogTimeoutSeconds = _initialLfSyslogTimeoutSeconds;
        }
        finally
        {
            _suppressLfPortAutoSwitch = false;
        }

        EditLfSiemEnabled = _initialLfSiemEnabled;
        EditLfSiemEndpointUrl = _initialLfSiemEndpointUrl;
        EditLfSiemAuthMode = _initialLfSiemAuthMode;
        EditLfSiemAuthHeaderName = _initialLfSiemAuthHeaderName;
        EditLfSiemAuthToken = string.Empty;
        ClearLfSiemAuthToken = false;
        EditLfSiemPayloadFormat = _initialLfSiemPayloadFormat;
        EditLfSiemMaxBatchSize = _initialLfSiemMaxBatchSize;
        EditLfSiemFlushIntervalSeconds = _initialLfSiemFlushIntervalSeconds;
        EditLfSiemTimeoutSeconds = _initialLfSiemTimeoutSeconds;
        EditLfAllowPlaintextHttp = _initialLfAllowPlaintextHttp;

        EditLfWinLogEnabled = _initialLfWinLogEnabled;
        EditLfWinLogSourceName = _initialLfWinLogSourceName;
    }

    /// <summary>
    /// [TryBuildLogForwarderUpdateRequest] SIEM &amp; ログ転送設定の更新リクエスト DTO を構築・検証します。
    /// </summary>
    private bool TryBuildLogForwarderUpdateRequest(out DesktopModuleUpdateRequest? request, out string? errorMessage)
    {
        request = null;
        errorMessage = null;

        if (!TryParseIntField(EditLfQueueCapacity, "QueueCapacity", out int queueCap, out errorMessage)
            || !TryParseIntField(EditLfSyslogPort, "SyslogPort", out int syslogPort, out errorMessage)
            || !TryParseIntField(EditLfSyslogFacility, "SyslogFacility", out int syslogFacility, out errorMessage)
            || !TryParseIntField(EditLfSyslogTimeoutSeconds, "SyslogTimeoutSeconds", out int syslogTimeout, out errorMessage)
            || !TryParseIntField(EditLfSiemMaxBatchSize, "SiemMaxBatchSize", out int siemBatch, out errorMessage)
            || !TryParseIntField(EditLfSiemFlushIntervalSeconds, "SiemFlushIntervalSeconds", out int siemFlush, out errorMessage)
            || !TryParseIntField(EditLfSiemTimeoutSeconds, "SiemTimeoutSeconds", out int siemTimeout, out errorMessage))
        {
            return false;
        }

        var events = new List<string>();
        if (EditLfEvLoginSuccess) events.Add("LoginSuccess");
        if (EditLfEvLoginFailed) events.Add("LoginFailed");
        if (EditLfEvFileTransfer) events.Add("FileTransfer");
        if (EditLfEvFileChange) events.Add("FileChange");
        if (EditLfEvSecurity) events.Add("Security");
        if (EditLfEvAudit) events.Add("Audit");

        string resolvedToken = ResolveSecretForUpdate(ClearLfSiemAuthToken, EditLfSiemAuthToken, HasExistingLfSiemAuthToken);

        var settings = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ServerName"] = (EditLfServerName ?? string.Empty).Trim(),
            ["MinimumSeverity"] = string.IsNullOrWhiteSpace(EditLfMinSeverity) ? "Info" : EditLfMinSeverity.Trim(),
            ["Events"] = events,
            ["QueueCapacity"] = queueCap,
            ["SyslogEnabled"] = EditLfSyslogEnabled,
            ["SyslogProtocol"] = string.IsNullOrWhiteSpace(EditLfSyslogProtocol) ? "Tls" : EditLfSyslogProtocol.Trim(),
            ["SyslogHost"] = (EditLfSyslogHost ?? string.Empty).Trim(),
            ["SyslogPort"] = syslogPort,
            ["SyslogFormat"] = string.IsNullOrWhiteSpace(EditLfSyslogFormat) ? "Rfc5424" : EditLfSyslogFormat.Trim(),
            ["SyslogFacility"] = syslogFacility,
            ["SyslogAppName"] = string.IsNullOrWhiteSpace(EditLfSyslogAppName) ? "jinraiftpd" : EditLfSyslogAppName.Trim(),
            ["SyslogUseOctetCounting"] = EditLfSyslogOctetCounting,
            ["AllowPlaintextSyslog"] = EditLfAllowPlaintextSyslog,
            ["SyslogAllowUntrustedCertificate"] = EditLfSyslogAllowUntrusted,
            ["SyslogTimeoutSeconds"] = syslogTimeout,
            ["SiemHttpEnabled"] = EditLfSiemEnabled,
            ["SiemEndpointUrl"] = (EditLfSiemEndpointUrl ?? string.Empty).Trim(),
            ["SiemAuthMode"] = string.IsNullOrWhiteSpace(EditLfSiemAuthMode) ? "None" : EditLfSiemAuthMode.Trim(),
            ["SiemAuthHeaderName"] = string.IsNullOrWhiteSpace(EditLfSiemAuthHeaderName) ? "X-API-Key" : EditLfSiemAuthHeaderName.Trim(),
            ["SiemAuthToken"] = resolvedToken,
            ["SiemPayloadFormat"] = string.IsNullOrWhiteSpace(EditLfSiemPayloadFormat) ? "JsonArray" : EditLfSiemPayloadFormat.Trim(),
            ["SiemMaxBatchSize"] = siemBatch,
            ["SiemFlushIntervalSeconds"] = siemFlush,
            ["SiemTimeoutSeconds"] = siemTimeout,
            ["AllowPlaintextHttp"] = EditLfAllowPlaintextHttp,
            ["WindowsEventLogEnabled"] = EditLfWinLogEnabled,
            ["WindowsEventSourceName"] = string.IsNullOrWhiteSpace(EditLfWinLogSourceName) ? "JinraiFTPD" : EditLfWinLogSourceName.Trim(),
        };

        request = new DesktopModuleUpdateRequest(EditEnabled, settings);
        return true;
    }

    private static bool TryParseIntField(string? raw, string fieldName, out int value, out string? errorMessage)
    {
        if (int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            errorMessage = null;
            return true;
        }

        errorMessage = $"{fieldName} には整数を入力してください。";
        return false;
    }
}

