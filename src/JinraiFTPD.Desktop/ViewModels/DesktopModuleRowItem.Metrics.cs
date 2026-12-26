// ============================================================================
// ファイル名 : DesktopModuleRowItem.Metrics.cs
// 機能概要   : 監視メトリクス連携モジュール（jinrai.observability.metrics）向け Desktop 編集状態・バッジ・検証ロジック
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
    /// <summary>監視メトリクス連携モジュールのマニフェスト識別子。</summary>
    public const string MetricsModuleId = "jinrai.observability.metrics";

    private Func<DesktopModuleRowItem, Task>? _testMetricsAction;

    // 初期スナップショット
    private bool _initialMetPromEnabled;
    private string _initialMetPromPath = "/metrics";
    private bool _initialMetPromRequireAuth = true;
    private bool _initialMetHasPromBearerToken;
    private string _initialMetPromAllowedCidrs = "127.0.0.1, ::1";

    private bool _initialMetZabbixEnabled;
    private string _initialMetZabbixServerHost = string.Empty;
    private string _initialMetZabbixServerPort = "10051";
    private string _initialMetZabbixHostName = string.Empty;
    private string _initialMetZabbixKeyPrefix = "jinraiftpd.";
    private string _initialMetZabbixPushIntervalSeconds = "60";
    private string _initialMetZabbixTimeoutSeconds = "5";
    private bool _initialMetAllowPlaintextZabbix;

    /// <summary>本行が監視メトリクス連携モジュールかどうかを取得します。</summary>
    public bool IsMetricsModule { get; private set; }

    /// <summary>既存の Bearer トークンが設定済み（マスク済み）かどうかを取得します。</summary>
    public bool HasExistingMetPromBearerToken { get; private set; }

    /// <summary>Bearer トークン入力欄へ文字入力可能かどうかを取得します。</summary>
    public bool CanTypeMetPromBearerToken => !ClearMetPromBearerToken;

    /// <summary>無効/異常時に接続テスト前提案内を表示すべきかを取得します。</summary>
    public bool ShowMetricsTestHint => IsMetricsModule && !IsEnabledState;

    /// <summary>接続テストボタンを実行可能かどうかを取得します。</summary>
    public bool CanTestMetrics => IsMetricsModule && IsEnabledState && !IsTestingMetrics;

    /// <summary>接続テストボタンラベルを取得します。</summary>
    public string MetricsTestButtonText => IsTestingMetrics ? "確認中..." : "接続テスト (監視メトリクス連携 疎通確認)";

    /// <summary>接続テスト結果バナーを表示すべきかを取得します。</summary>
    public bool HasMetricsTestResult => !string.IsNullOrWhiteSpace(MetricsTestResultMessage);

    /// <summary>接続テスト結果バナー背景色を取得します。</summary>
    public string MetricsTestBannerBackground => ResolveHealthBannerPalette(IsMetricsTestSuccess).Background;

    /// <summary>接続テスト結果バナー枠線色を取得します。</summary>
    public string MetricsTestBannerBorder => ResolveHealthBannerPalette(IsMetricsTestSuccess).Border;

    /// <summary>接続テスト結果バナー文字色を取得します。</summary>
    public string MetricsTestBannerForeground => ResolveHealthBannerPalette(IsMetricsTestSuccess).Foreground;

    /// <summary>接続テスト実行コマンドを取得します。</summary>
    public IAsyncRelayCommand? TestMetricsCommand { get; private set; }

    /// <summary>Prometheus Bearer 認証バッジ文言を取得します。</summary>
    public string MetPromAuthBadgeText => EditMetPromRequireAuth ? "認証必須" : "認証なし";

    /// <summary>Prometheus Bearer 認証バッジ背景色を取得します。</summary>
    public string MetPromAuthBadgeBackground => EditMetPromRequireAuth ? "#064E3B" : "#7F1D1D";

    /// <summary>Prometheus Bearer 認証バッジ枠線色を取得します。</summary>
    public string MetPromAuthBadgeBorder => EditMetPromRequireAuth ? "#10B981" : "#EF4444";

    /// <summary>Prometheus Bearer 認証バッジ文字色を取得します。</summary>
    public string MetPromAuthBadgeForeground => EditMetPromRequireAuth ? "#A7F3D0" : "#FECACA";

    /// <summary>Zabbix 平文許可バッジ文言を取得します。</summary>
    public string MetAllowPlaintextZabbixBadgeText => EditMetAllowPlaintextZabbix ? "平文許可" : "平文拒否";

    /// <summary>Zabbix 平文許可バッジ背景色を取得します。</summary>
    public string MetAllowPlaintextZabbixBadgeBackground => EditMetAllowPlaintextZabbix ? "#7F1D1D" : "#064E3B";

    /// <summary>Zabbix 平文許可バッジ枠線色を取得します。</summary>
    public string MetAllowPlaintextZabbixBadgeBorder => EditMetAllowPlaintextZabbix ? "#EF4444" : "#10B981";

    /// <summary>Zabbix 平文許可バッジ文字色を取得します。</summary>
    public string MetAllowPlaintextZabbixBadgeForeground => EditMetAllowPlaintextZabbix ? "#FECACA" : "#A7F3D0";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTestMetrics))]
    [NotifyPropertyChangedFor(nameof(MetricsTestButtonText))]
    private bool _isTestingMetrics;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMetricsTestResult))]
    private string _metricsTestResultMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetricsTestBannerBackground))]
    [NotifyPropertyChangedFor(nameof(MetricsTestBannerBorder))]
    [NotifyPropertyChangedFor(nameof(MetricsTestBannerForeground))]
    private bool _isMetricsTestSuccess;

    [ObservableProperty] private bool _editMetPromEnabled;
    [ObservableProperty] private string _editMetPromPath = "/metrics";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetPromAuthBadgeText))]
    [NotifyPropertyChangedFor(nameof(MetPromAuthBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(MetPromAuthBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(MetPromAuthBadgeForeground))]
    private bool _editMetPromRequireAuth = true;

    [ObservableProperty] private string _editMetPromBearerToken = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTypeMetPromBearerToken))]
    private bool _clearMetPromBearerToken;

    [ObservableProperty] private string _editMetPromAllowedCidrs = "127.0.0.1, ::1";

    [ObservableProperty] private bool _editMetZabbixEnabled;
    [ObservableProperty] private string _editMetZabbixServerHost = string.Empty;
    [ObservableProperty] private string _editMetZabbixServerPort = "10051";
    [ObservableProperty] private string _editMetZabbixHostName = string.Empty;
    [ObservableProperty] private string _editMetZabbixKeyPrefix = "jinraiftpd.";
    [ObservableProperty] private string _editMetZabbixPushIntervalSeconds = "60";
    [ObservableProperty] private string _editMetZabbixTimeoutSeconds = "5";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MetAllowPlaintextZabbixBadgeText))]
    [NotifyPropertyChangedFor(nameof(MetAllowPlaintextZabbixBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(MetAllowPlaintextZabbixBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(MetAllowPlaintextZabbixBadgeForeground))]
    private bool _editMetAllowPlaintextZabbix;

    partial void OnIsTestingMetricsChanged(bool value)
        => TestMetricsCommand?.NotifyCanExecuteChanged();

    partial void OnClearMetPromBearerTokenChanged(bool value)
    {
        if (value) EditMetPromBearerToken = string.Empty;
    }

    /// <summary>
    /// [InitializeMetricsSettings] API 応答 JSON から監視メトリクス連携設定スナップショットおよびコマンドを初期化します。
    /// </summary>
    private void InitializeMetricsSettings(
        JsonElement? effectiveSettings,
        Func<DesktopModuleRowItem, Task>? testMetricsAction)
    {
        _testMetricsAction = testMetricsAction;
        if (!IsMetricsModule)
        {
            return;
        }

        _initialMetPromEnabled = ReadBoolSetting(effectiveSettings, "PrometheusEnabled", false);
        _initialMetPromPath = ReadStringSetting(effectiveSettings, "PrometheusPath", "/metrics");
        _initialMetPromRequireAuth = ReadBoolSetting(effectiveSettings, "PrometheusRequireAuth", true);
        string tokenMarker = ReadStringSetting(effectiveSettings, "PrometheusBearerToken", string.Empty);
        _initialMetHasPromBearerToken = string.Equals(tokenMarker, MaskedSecretPlaceholder, StringComparison.Ordinal);
        HasExistingMetPromBearerToken = _initialMetHasPromBearerToken;
        _initialMetPromAllowedCidrs = ReadStringSetting(effectiveSettings, "PrometheusAllowedCidrs", "127.0.0.1, ::1");

        _initialMetZabbixEnabled = ReadBoolSetting(effectiveSettings, "ZabbixEnabled", false);
        _initialMetZabbixServerHost = ReadStringSetting(effectiveSettings, "ZabbixServerHost", string.Empty);
        _initialMetZabbixServerPort = ReadLongSetting(effectiveSettings, "ZabbixServerPort", 10051).ToString(CultureInfo.InvariantCulture);
        _initialMetZabbixHostName = ReadStringSetting(effectiveSettings, "ZabbixHostName", string.Empty);
        _initialMetZabbixKeyPrefix = ReadStringSetting(effectiveSettings, "ZabbixKeyPrefix", "jinraiftpd.");
        _initialMetZabbixPushIntervalSeconds = ReadLongSetting(effectiveSettings, "ZabbixPushIntervalSeconds", 60).ToString(CultureInfo.InvariantCulture);
        _initialMetZabbixTimeoutSeconds = ReadLongSetting(effectiveSettings, "ZabbixTimeoutSeconds", 5).ToString(CultureInfo.InvariantCulture);
        _initialMetAllowPlaintextZabbix = ReadBoolSetting(effectiveSettings, "AllowPlaintextZabbix", false);

        TestMetricsCommand = new AsyncRelayCommand(
            () => _testMetricsAction is not null ? _testMetricsAction(this) : Task.CompletedTask,
            () => CanTestMetrics);
    }

    /// <summary>
    /// [ResetMetricsEditFields] 監視メトリクス連携設定の編集フィールドを初期値へ戻します。
    /// </summary>
    private void ResetMetricsEditFields()
    {
        EditMetPromEnabled = _initialMetPromEnabled;
        EditMetPromPath = _initialMetPromPath;
        EditMetPromRequireAuth = _initialMetPromRequireAuth;
        EditMetPromBearerToken = string.Empty;
        ClearMetPromBearerToken = false;
        EditMetPromAllowedCidrs = _initialMetPromAllowedCidrs;

        EditMetZabbixEnabled = _initialMetZabbixEnabled;
        EditMetZabbixServerHost = _initialMetZabbixServerHost;
        EditMetZabbixServerPort = _initialMetZabbixServerPort;
        EditMetZabbixHostName = _initialMetZabbixHostName;
        EditMetZabbixKeyPrefix = _initialMetZabbixKeyPrefix;
        EditMetZabbixPushIntervalSeconds = _initialMetZabbixPushIntervalSeconds;
        EditMetZabbixTimeoutSeconds = _initialMetZabbixTimeoutSeconds;
        EditMetAllowPlaintextZabbix = _initialMetAllowPlaintextZabbix;
    }

    /// <summary>
    /// [TryBuildMetricsUpdateRequest] 監視メトリクス連携設定の更新リクエスト DTO を構築・検証します。
    /// </summary>
    private bool TryBuildMetricsUpdateRequest(out DesktopModuleUpdateRequest? request, out string? errorMessage)
    {
        request = null;
        errorMessage = null;

        if (!TryParseIntField(EditMetZabbixServerPort, "ZabbixServerPort", out int zbxPort, out errorMessage)
            || !TryParseIntField(EditMetZabbixPushIntervalSeconds, "ZabbixPushIntervalSeconds", out int zbxInterval, out errorMessage)
            || !TryParseIntField(EditMetZabbixTimeoutSeconds, "ZabbixTimeoutSeconds", out int zbxTimeout, out errorMessage))
        {
            return false;
        }

        string resolvedToken = ResolveSecretForUpdate(ClearMetPromBearerToken, EditMetPromBearerToken, HasExistingMetPromBearerToken);

        var settings = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["PrometheusEnabled"] = EditMetPromEnabled,
            ["PrometheusPath"] = string.IsNullOrWhiteSpace(EditMetPromPath) ? "/metrics" : EditMetPromPath.Trim(),
            ["PrometheusRequireAuth"] = EditMetPromRequireAuth,
            ["PrometheusBearerToken"] = resolvedToken,
            ["PrometheusAllowedCidrs"] = (EditMetPromAllowedCidrs ?? string.Empty).Trim(),
            ["ZabbixEnabled"] = EditMetZabbixEnabled,
            ["ZabbixServerHost"] = (EditMetZabbixServerHost ?? string.Empty).Trim(),
            ["ZabbixServerPort"] = zbxPort,
            ["ZabbixHostName"] = (EditMetZabbixHostName ?? string.Empty).Trim(),
            ["ZabbixKeyPrefix"] = string.IsNullOrWhiteSpace(EditMetZabbixKeyPrefix) ? "jinraiftpd." : EditMetZabbixKeyPrefix.Trim(),
            ["ZabbixPushIntervalSeconds"] = zbxInterval,
            ["ZabbixTimeoutSeconds"] = zbxTimeout,
            ["AllowPlaintextZabbix"] = EditMetAllowPlaintextZabbix,
        };

        request = new DesktopModuleUpdateRequest(EditEnabled, settings);
        return true;
    }
}

