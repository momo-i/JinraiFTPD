// ============================================================================
// ファイル名 : MainWindowViewModel.Modules.cs
// 機能概要   : Desktop 管理画面（モジュール管理）の一覧表示・有効化切替・設定編集・ClamAV / LDAP 疎通確認管理
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-26
// ============================================================================

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [DesktopModuleRowItem] Desktop のモジュール管理画面へ表示するモジュール 1 件分の表示・編集モデルです。
/// </summary>
public sealed partial class DesktopModuleRowItem : ObservableObject
{
    /// <summary>Webhook 通知モジュールのマニフェスト識別子。</summary>
    public const string WebhookModuleId = "jinrai.notifications.webhook";

    /// <summary>ClamAV モジュールのマニフェスト識別子。</summary>
    public const string ClamAvModuleId = "jinrai.security.clamav";

    /// <summary>S3 互換ストレージモジュールのマニフェスト識別子。</summary>
    public const string S3StorageModuleId = "jinrai.storage.s3";

    /// <summary>LDAP / Active Directory 認証モジュールのマニフェスト識別子。</summary>
    public const string LdapAuthModuleId = "jinrai.auth.ldap";

    /// <summary>マスク値として扱われる固定プレースホルダー。</summary>
    public const string MaskedSecretPlaceholder = "********";

    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Func<DesktopModuleRowItem, Task>? _testClamAvHealthAction;
    private readonly Func<DesktopModuleRowItem, Task>? _testLdapHealthAction;
    private readonly Func<DesktopModuleRowItem, Task>? _saveModuleAction;
    private readonly Action? _openEventNotificationSettingsAction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardBackground))]
    [NotifyPropertyChangedFor(nameof(CardBorderBrush))]
    private bool _isHighlighted;

    /// <summary>モジュールカードの背景色（ハイライト時は強調色）を取得します。</summary>
    public string CardBackground => IsHighlighted ? "#0C1E33" : "#0F172A";

    /// <summary>モジュールカードの枠線色（ハイライト時はシアン強調）を取得します。</summary>
    public string CardBorderBrush => IsHighlighted ? "#38BDF8" : "#334155";

    // 初期設定スナップショット（キャンセル時のフォームリセット用）
    private readonly bool _initialConfiguredEnabled;
    private readonly string _initialWebhookUrl = string.Empty;
    private readonly bool _initialHasSigningSecret;
    private readonly bool _initialEventPostLogin;
    private readonly bool _initialEventPostUpload;
    private readonly bool _initialEventPostDelete;
    private readonly bool _initialEventMalwareDetected;
    private readonly string _initialWebhookTimeoutSeconds = "5";
    private readonly bool _initialAllowInsecureHttp;
    private readonly string _initialWebhookServerName = string.Empty;

    private readonly string _initialClamAvHost = "127.0.0.1";
    private readonly string _initialClamAvPort = "3310";
    private readonly string _initialClamAvUnixSocketPath = string.Empty;
    private readonly string _initialClamAvTimeoutSeconds = "30";
    private readonly string _initialClamAvFailurePolicy = "FailClose";
    private readonly string _initialClamAvMaxScanSizeBytes = "26214400";
    private readonly string _initialClamAvMaxScanSizePolicy = "FailClose";
    private readonly string _initialClamAvChunkSizeBytes = "65536";

    private readonly string _initialS3DefaultEndpoint = string.Empty;
    private readonly string _initialS3DefaultRegion = "us-east-1";
    private readonly string _initialS3DefaultAccessKeyId = string.Empty;
    private readonly bool _initialHasS3DefaultSecret;
    private readonly bool _initialS3DefaultForcePathStyle = true;
    private readonly string _initialS3TimeoutSeconds = "60";
    private readonly string _initialS3MultipartThresholdBytes = "16777216";
    private readonly string _initialS3MultipartPartSizeBytes = "8388608";
    private readonly string _initialS3MaxRenameObjects = "1000";

    private readonly string _initialLdapHost = string.Empty;
    private readonly string _initialLdapPort = "636";
    private readonly string _initialLdapSecurityMode = "Ldaps";
    private readonly bool _initialLdapAllowUntrustedCertificate;
    private readonly string _initialLdapTimeoutSeconds = "10";
    private readonly string _initialLdapBaseDn = string.Empty;
    private readonly string _initialLdapBindDn = string.Empty;
    private readonly bool _initialHasLdapBindPassword;
    private readonly string _initialLdapUserDnTemplate = string.Empty;
    private readonly string _initialLdapUserSearchFilter = "(&(objectClass=person)(|(uid={username})(sAMAccountName={username})))";
    private readonly string _initialLdapUserSearchScope = "Subtree";
    private readonly string _initialLdapSubjectIdAttribute = "entryUUID";
    private readonly string _initialLdapDisplayNameAttribute = "displayName";
    private readonly string _initialLdapGroupMemberOfAttribute = "memberOf";
    private readonly string _initialLdapGroupSearchBaseDn = string.Empty;
    private readonly string _initialLdapGroupSearchFilter = string.Empty;
    private readonly string _initialLdapGroupNameAttribute = "cn";
    private readonly string _initialLdapGroupMappingText = string.Empty;
    private readonly string _initialLdapDefaultGroup = string.Empty;
    private readonly string _initialLdapRequiredGroupsText = string.Empty;
    private readonly string _initialLdapDefaultUserLevel = "Normal";
    private readonly string _initialLdapDefaultHomeVirtualPath = "/";
    private readonly string _initialLdapPriority = "200";
    private bool _suppressLdapPortAutoSwitch;

    private readonly string _initialGenericSettingsJson = "{}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTestLdapHealth))]
    [NotifyPropertyChangedFor(nameof(LdapHealthButtonText))]
    private bool _isTestingLdapHealth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLdapHealthResult))]
    private string _ldapHealthResultMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LdapHealthBannerBackground))]
    [NotifyPropertyChangedFor(nameof(LdapHealthBannerBorder))]
    [NotifyPropertyChangedFor(nameof(LdapHealthBannerForeground))]
    private bool _isLdapHealthSuccess;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTestClamAvHealth))]
    [NotifyPropertyChangedFor(nameof(ClamAvHealthButtonText))]
    private bool _isTestingClamAvHealth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClamAvHealthResult))]
    private string _clamAvHealthResultMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClamAvHealthBannerBackground))]
    [NotifyPropertyChangedFor(nameof(ClamAvHealthBannerBorder))]
    [NotifyPropertyChangedFor(nameof(ClamAvHealthBannerForeground))]
    private bool _isClamAvHealthSuccess;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReadOnlyMode))]
    [NotifyPropertyChangedFor(nameof(EditToggleButtonText))]
    private bool _canEdit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditToggleButtonText))]
    private bool _isEditing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveEdit))]
    [NotifyPropertyChangedFor(nameof(SaveButtonText))]
    private bool _isSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditError))]
    private string _editErrorMessage = string.Empty;

    [ObservableProperty]
    private bool _editEnabled;

    // Webhook 編集フィールド
    [ObservableProperty]
    private string _editWebhookUrl = string.Empty;

    [ObservableProperty]
    private string _editSigningSecret = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTypeSigningSecret))]
    private bool _clearSigningSecret;

    [ObservableProperty]
    private bool _editEventPostLogin = true;

    [ObservableProperty]
    private bool _editEventPostUpload = true;

    [ObservableProperty]
    private bool _editEventPostDelete = true;

    [ObservableProperty]
    private bool _editEventMalwareDetected = true;

    [ObservableProperty]
    private string _editWebhookTimeoutSeconds = "5";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WebhookAllowInsecureHttpBadgeText))]
    [NotifyPropertyChangedFor(nameof(WebhookAllowInsecureHttpBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(WebhookAllowInsecureHttpBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(WebhookAllowInsecureHttpBadgeForeground))]
    private bool _editAllowInsecureHttp;

    [ObservableProperty]
    private string _editWebhookServerName = string.Empty;

    // ClamAV 編集フィールド
    [ObservableProperty]
    private string _editClamAvHost = "127.0.0.1";

    [ObservableProperty]
    private string _editClamAvPort = "3310";

    [ObservableProperty]
    private string _editClamAvUnixSocketPath = string.Empty;

    [ObservableProperty]
    private string _editClamAvTimeoutSeconds = "30";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedClamAvFailurePolicyOption))]
    [NotifyPropertyChangedFor(nameof(IsClamAvFailurePolicyDeny))]
    [NotifyPropertyChangedFor(nameof(ClamAvFailurePolicyBadgeText))]
    [NotifyPropertyChangedFor(nameof(ClamAvFailurePolicyBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(ClamAvFailurePolicyBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(ClamAvFailurePolicyBadgeForeground))]
    [NotifyPropertyChangedFor(nameof(ClamAvFailurePolicyAccentBorder))]
    private string _editClamAvFailurePolicy = "FailClose";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditClamAvMaxScanSizeMibHint))]
    private string _editClamAvMaxScanSizeBytes = "26214400";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedClamAvMaxScanSizePolicyOption))]
    [NotifyPropertyChangedFor(nameof(IsClamAvMaxScanSizePolicyDeny))]
    [NotifyPropertyChangedFor(nameof(ClamAvMaxScanSizePolicyBadgeText))]
    [NotifyPropertyChangedFor(nameof(ClamAvMaxScanSizePolicyBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(ClamAvMaxScanSizePolicyBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(ClamAvMaxScanSizePolicyBadgeForeground))]
    [NotifyPropertyChangedFor(nameof(ClamAvMaxScanSizePolicyAccentBorder))]
    private string _editClamAvMaxScanSizePolicy = "FailClose";

    [ObservableProperty]
    private string _editClamAvChunkSizeBytes = "65536";

    // S3 互換ストレージ 編集フィールド
    [ObservableProperty]
    private string _editS3DefaultEndpoint = string.Empty;

    [ObservableProperty]
    private string _editS3DefaultRegion = "us-east-1";

    [ObservableProperty]
    private string _editS3DefaultAccessKeyId = string.Empty;

    [ObservableProperty]
    private string _editS3DefaultSecretAccessKey = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTypeS3DefaultSecret))]
    private bool _clearS3DefaultSecret;

    [ObservableProperty]
    private bool _editS3DefaultForcePathStyle = true;

    [ObservableProperty]
    private string _editS3TimeoutSeconds = "60";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditS3MultipartThresholdMibHint))]
    private string _editS3MultipartThresholdBytes = "16777216";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditS3MultipartPartSizeMibHint))]
    private string _editS3MultipartPartSizeBytes = "8388608";

    [ObservableProperty]
    private string _editS3MaxRenameObjects = "1000";

    // LDAP 認証モジュール編集フィールド
    [ObservableProperty]
    private string _editLdapHost = string.Empty;

    [ObservableProperty]
    private string _editLdapPort = "636";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLdapPlainWarning))]
    [NotifyPropertyChangedFor(nameof(SelectedLdapSecurityModeOption))]
    private string _editLdapSecurityMode = "Ldaps";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLdapUntrustedCertWarning))]
    [NotifyPropertyChangedFor(nameof(LdapAllowUntrustedCertBadgeText))]
    [NotifyPropertyChangedFor(nameof(LdapAllowUntrustedCertBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(LdapAllowUntrustedCertBadgeBorder))]
    [NotifyPropertyChangedFor(nameof(LdapAllowUntrustedCertBadgeForeground))]
    private bool _editLdapAllowUntrustedCertificate;

    [ObservableProperty]
    private string _editLdapTimeoutSeconds = "10";

    [ObservableProperty]
    private string _editLdapBaseDn = string.Empty;

    [ObservableProperty]
    private string _editLdapBindDn = string.Empty;

    [ObservableProperty]
    private string _editLdapBindPassword = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTypeLdapBindPassword))]
    private bool _clearLdapBindPassword;

    [ObservableProperty]
    private string _editLdapUserDnTemplate = string.Empty;

    [ObservableProperty]
    private string _editLdapUserSearchFilter = "(&(objectClass=person)(|(uid={username})(sAMAccountName={username})))";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedLdapUserSearchScopeOption))]
    private string _editLdapUserSearchScope = "Subtree";

    [ObservableProperty]
    private string _editLdapSubjectIdAttribute = "entryUUID";

    [ObservableProperty]
    private string _editLdapDisplayNameAttribute = "displayName";

    [ObservableProperty]
    private string _editLdapGroupMemberOfAttribute = "memberOf";

    [ObservableProperty]
    private string _editLdapGroupSearchBaseDn = string.Empty;

    [ObservableProperty]
    private string _editLdapGroupSearchFilter = string.Empty;

    [ObservableProperty]
    private string _editLdapGroupNameAttribute = "cn";

    [ObservableProperty]
    private string _editLdapGroupMappingText = string.Empty;

    [ObservableProperty]
    private string _editLdapDefaultGroup = string.Empty;

    [ObservableProperty]
    private string _editLdapRequiredGroupsText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedLdapDefaultUserLevelOption))]
    private string _editLdapDefaultUserLevel = "Normal";

    [ObservableProperty]
    private string _editLdapDefaultHomeVirtualPath = "/";

    [ObservableProperty]
    private string _editLdapPriority = "200";

    // 汎用フォールバック JSON 編集フィールド
    [ObservableProperty]
    private string _editGenericSettingsJson = "{}";

    /// <summary>
    /// [DesktopModuleRowItem] API 応答 DTO から Desktop 表示・編集行モデルを初期化します。
    /// </summary>
    /// <param name="source">管理 API から取得したモジュール DTO。</param>
    /// <param name="testClamAvHealthAction">ClamAV 疎通確認ボタン押下時に実行する非同期ハンドラ（任意）。</param>
    /// <param name="canEdit">最高管理者（<c>SuperAdmin</c>）として編集操作が可能かどうか。</param>
    /// <param name="saveModuleAction">設定保存ボタン押下時に実行する非同期ハンドラ（任意）。</param>
    /// <param name="testLdapHealthAction">LDAP 疎通確認ボタン押下時に実行する非同期ハンドラ（任意）。</param>
    /// <param name="openEventNotificationSettingsAction">サーバー設定「8. イベント通知(Webhook / メール)」へ遷移するハンドラ（任意）。</param>
    public DesktopModuleRowItem(
        DesktopModuleStatusItem source,
        Func<DesktopModuleRowItem, Task>? testClamAvHealthAction = null,
        bool canEdit = false,
        Func<DesktopModuleRowItem, Task>? saveModuleAction = null,
        Func<DesktopModuleRowItem, Task>? testLdapHealthAction = null,
        Action? openEventNotificationSettingsAction = null,
        Func<DesktopModuleRowItem, Task>? testLogForwarderAction = null,
        Func<DesktopModuleRowItem, Task>? testMetricsAction = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        _testClamAvHealthAction = testClamAvHealthAction;
        _testLdapHealthAction = testLdapHealthAction;
        _saveModuleAction = saveModuleAction;
        _openEventNotificationSettingsAction = openEventNotificationSettingsAction;
        _canEdit = canEdit;

        Id = source.Id;
        Name = string.IsNullOrWhiteSpace(source.Name) ? source.Id : source.Name;
        Version = source.Version;
        VersionDisplay = string.IsNullOrWhiteSpace(source.Version) ? "-" : $"v{source.Version}";
        Category = string.IsNullOrWhiteSpace(source.Category) ? "General" : source.Category;
        Description = source.Description ?? string.Empty;
        DefaultEnabled = source.DefaultEnabled;
        DefaultEnabledDisplay = source.DefaultEnabled ? "有効" : "無効";

        IReadOnlyList<string> deps = source.Dependencies ?? [];
        HasDependencies = deps.Count > 0;
        DependenciesText = HasDependencies ? string.Join(", ", deps) : "-";

        State = source.State ?? "Disabled";
        (StateDisplay, StateBadgeBackground, StateBadgeBorder, StateBadgeForeground) =
            ResolveStateBadgeVisuals(State);

        IsEnabledState = string.Equals(State, "Enabled", StringComparison.OrdinalIgnoreCase);
        ConfiguredEnabled = source.ConfiguredEnabled;
        RestartRequired = source.RestartRequired;
        ShowRestartRequiredBadge = RestartRequired;
        RestartRequiredBadgeText = $"再起動待ち (次回起動時: {(ConfiguredEnabled ? "有効" : "無効")})";

        ErrorMessage = source.ErrorMessage ?? string.Empty;
        HasErrorMessage = string.Equals(State, "Error", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(ErrorMessage);

        JsonElement? effectiveSettings = source.ConfiguredSettings is { ValueKind: JsonValueKind.Object }
            ? source.ConfiguredSettings
            : source.Settings;

        if (effectiveSettings is { ValueKind: JsonValueKind.Object } settingsElem
            && settingsElem.EnumerateObject().Any())
        {
            SettingsJson = JsonSerializer.Serialize(settingsElem, IndentedJsonOptions);
            HasSettings = true;
        }
        else
        {
            SettingsJson = string.Empty;
            HasSettings = false;
        }

        IsClamAvModule = string.Equals(Id, ClamAvModuleId, StringComparison.OrdinalIgnoreCase);
        IsNotificationsWebhookModule = string.Equals(Id, WebhookModuleId, StringComparison.OrdinalIgnoreCase);
        IsS3StorageModule = string.Equals(Id, S3StorageModuleId, StringComparison.OrdinalIgnoreCase);
        IsLdapAuthModule = string.Equals(Id, LdapAuthModuleId, StringComparison.OrdinalIgnoreCase);
        IsLogForwarderModule = string.Equals(Id, LogForwarderModuleId, StringComparison.OrdinalIgnoreCase);
        IsMetricsModule = string.Equals(Id, MetricsModuleId, StringComparison.OrdinalIgnoreCase);
        IsGenericConfigurableModule = !IsClamAvModule && !IsNotificationsWebhookModule && !IsS3StorageModule && !IsLdapAuthModule && !IsLogForwarderModule && !IsMetricsModule;

        InitializeLogForwarderSettings(effectiveSettings, testLogForwarderAction);
        InitializeMetricsSettings(effectiveSettings, testMetricsAction);

        _initialConfiguredEnabled = ConfiguredEnabled;
        if (IsNotificationsWebhookModule)
        {
            _initialWebhookUrl = ReadStringSetting(effectiveSettings, "WebhookUrl", string.Empty);
            string secretMarker = ReadStringSetting(effectiveSettings, "SigningSecret", string.Empty);
            _initialHasSigningSecret = string.Equals(secretMarker, MaskedSecretPlaceholder, StringComparison.Ordinal);
            HasExistingSigningSecret = _initialHasSigningSecret;

            List<string> evList = ReadStringArraySetting(effectiveSettings, "Events");
            if (evList.Count == 0)
            {
                _initialEventPostLogin = true;
                _initialEventPostUpload = true;
                _initialEventPostDelete = true;
                _initialEventMalwareDetected = true;
            }
            else
            {
                _initialEventPostLogin = evList.Contains("PostLogin", StringComparer.OrdinalIgnoreCase);
                _initialEventPostUpload = evList.Contains("PostUpload", StringComparer.OrdinalIgnoreCase);
                _initialEventPostDelete = evList.Contains("PostDelete", StringComparer.OrdinalIgnoreCase);
                _initialEventMalwareDetected = evList.Contains("MalwareDetected", StringComparer.OrdinalIgnoreCase);
            }

            _initialWebhookTimeoutSeconds = ReadLongSetting(effectiveSettings, "TimeoutSeconds", 5).ToString(CultureInfo.InvariantCulture);
            _initialAllowInsecureHttp = ReadBoolSetting(effectiveSettings, "AllowInsecureHttp", false);
            _initialWebhookServerName = ReadStringSetting(effectiveSettings, "ServerName", string.Empty);
        }
        else if (IsClamAvModule)
        {
            _initialClamAvHost = ReadStringSetting(effectiveSettings, "Host", "127.0.0.1");
            _initialClamAvPort = ReadLongSetting(effectiveSettings, "Port", 3310).ToString(CultureInfo.InvariantCulture);
            _initialClamAvUnixSocketPath = ReadStringSetting(effectiveSettings, "UnixSocketPath", string.Empty);
            _initialClamAvTimeoutSeconds = ReadLongSetting(effectiveSettings, "TimeoutSeconds", 30).ToString(CultureInfo.InvariantCulture);
            string rawPolicy = ReadStringSetting(effectiveSettings, "FailurePolicy", "FailClose");
            _initialClamAvFailurePolicy = string.Equals(rawPolicy, "FailOpen", StringComparison.OrdinalIgnoreCase) ? "FailOpen" : "FailClose";
            _initialClamAvMaxScanSizeBytes = ReadLongSetting(effectiveSettings, "MaxScanSizeBytes", 26_214_400L).ToString(CultureInfo.InvariantCulture);
            string rawMaxPolicy = ReadStringSetting(effectiveSettings, "MaxScanSizePolicy", "FailClose");
            _initialClamAvMaxScanSizePolicy = string.Equals(rawMaxPolicy, "FailOpen", StringComparison.OrdinalIgnoreCase) ? "FailOpen" : "FailClose";
            _initialClamAvChunkSizeBytes = ReadLongSetting(effectiveSettings, "ChunkSizeBytes", 65_536).ToString(CultureInfo.InvariantCulture);
        }
        else if (IsS3StorageModule)
        {
            _initialS3DefaultEndpoint = ReadStringSetting(effectiveSettings, "DefaultEndpoint", string.Empty);
            _initialS3DefaultRegion = ReadStringSetting(effectiveSettings, "DefaultRegion", "us-east-1");
            _initialS3DefaultAccessKeyId = ReadStringSetting(effectiveSettings, "DefaultAccessKeyId", string.Empty);
            string s3SecretMarker = ReadStringSetting(effectiveSettings, "DefaultSecretAccessKey", string.Empty);
            _initialHasS3DefaultSecret = string.Equals(s3SecretMarker, MaskedSecretPlaceholder, StringComparison.Ordinal);
            HasExistingS3DefaultSecret = _initialHasS3DefaultSecret;
            _initialS3DefaultForcePathStyle = ReadBoolSetting(effectiveSettings, "DefaultForcePathStyle", true);
            _initialS3TimeoutSeconds = ReadLongSetting(effectiveSettings, "TimeoutSeconds", 60).ToString(CultureInfo.InvariantCulture);
            _initialS3MultipartThresholdBytes = ReadLongSetting(effectiveSettings, "MultipartThresholdBytes", 16_777_216L).ToString(CultureInfo.InvariantCulture);
            _initialS3MultipartPartSizeBytes = ReadLongSetting(effectiveSettings, "MultipartPartSizeBytes", 8_388_608L).ToString(CultureInfo.InvariantCulture);
            _initialS3MaxRenameObjects = ReadLongSetting(effectiveSettings, "MaxRenameObjects", 1_000).ToString(CultureInfo.InvariantCulture);
        }
        else if (IsLdapAuthModule)
        {
            _initialLdapHost = ReadStringSetting(effectiveSettings, "Host", string.Empty);
            _initialLdapPort = ReadLongSetting(effectiveSettings, "Port", 636).ToString(CultureInfo.InvariantCulture);
            string rawSecMode = ReadStringSetting(effectiveSettings, "SecurityMode", "Ldaps");
            _initialLdapSecurityMode = rawSecMode.Trim().ToLowerInvariant() switch
            {
                "starttls" => "StartTls",
                "plain" => "Plain",
                _ => "Ldaps",
            };
            _initialLdapAllowUntrustedCertificate = ReadBoolSetting(effectiveSettings, "AllowUntrustedCertificate", false);
            _initialLdapTimeoutSeconds = ReadLongSetting(effectiveSettings, "TimeoutSeconds", 10).ToString(CultureInfo.InvariantCulture);
            _initialLdapBaseDn = ReadStringSetting(effectiveSettings, "BaseDn", string.Empty);
            _initialLdapBindDn = ReadStringSetting(effectiveSettings, "BindDn", string.Empty);
            string bindPwdMarker = ReadStringSetting(effectiveSettings, "BindPassword", string.Empty);
            _initialHasLdapBindPassword = string.Equals(bindPwdMarker, MaskedSecretPlaceholder, StringComparison.Ordinal);
            HasExistingLdapBindPassword = _initialHasLdapBindPassword;
            _initialLdapUserDnTemplate = ReadStringSetting(effectiveSettings, "UserDnTemplate", string.Empty);
            _initialLdapUserSearchFilter = ReadStringSetting(effectiveSettings, "UserSearchFilter", "(&(objectClass=person)(|(uid={username})(sAMAccountName={username})))");
            string rawScope = ReadStringSetting(effectiveSettings, "UserSearchScope", "Subtree");
            _initialLdapUserSearchScope = rawScope.Trim().ToLowerInvariant() switch
            {
                "onelevel" => "OneLevel",
                "base" => "Base",
                _ => "Subtree",
            };
            _initialLdapSubjectIdAttribute = ReadStringSetting(effectiveSettings, "SubjectIdAttribute", "entryUUID");
            _initialLdapDisplayNameAttribute = ReadStringSetting(effectiveSettings, "DisplayNameAttribute", "displayName");
            _initialLdapGroupMemberOfAttribute = ReadStringSetting(effectiveSettings, "GroupMemberOfAttribute", "memberOf");
            _initialLdapGroupSearchBaseDn = ReadStringSetting(effectiveSettings, "GroupSearchBaseDn", string.Empty);
            _initialLdapGroupSearchFilter = ReadStringSetting(effectiveSettings, "GroupSearchFilter", string.Empty);
            _initialLdapGroupNameAttribute = ReadStringSetting(effectiveSettings, "GroupNameAttribute", "cn");
            _initialLdapGroupMappingText = FormatLdapGroupMappingText(effectiveSettings);
            _initialLdapDefaultGroup = ReadStringSetting(effectiveSettings, "DefaultGroup", string.Empty);
            _initialLdapRequiredGroupsText = string.Join(Environment.NewLine, ReadStringArraySetting(effectiveSettings, "RequiredGroups"));
            string rawLevel = ReadStringSetting(effectiveSettings, "DefaultUserLevel", "Normal");
            _initialLdapDefaultUserLevel = rawLevel.Trim().ToLowerInvariant() switch
            {
                "root" => "Root",
                "super" => "Super",
                "guest" => "Guest",
                _ => "Normal",
            };
            _initialLdapDefaultHomeVirtualPath = ReadStringSetting(effectiveSettings, "DefaultHomeVirtualPath", "/");
            _initialLdapPriority = ReadLongSetting(effectiveSettings, "Priority", 200).ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            _initialGenericSettingsJson = HasSettings ? SettingsJson : "{}";
        }

        ResetEditFields();

        if (IsClamAvModule)
        {
            TestClamAvHealthCommand = new AsyncRelayCommand(
                () => _testClamAvHealthAction is not null ? _testClamAvHealthAction(this) : Task.CompletedTask,
                () => CanTestClamAvHealth);
        }

        if (IsLdapAuthModule)
        {
            TestLdapHealthCommand = new AsyncRelayCommand(
                () => _testLdapHealthAction is not null ? _testLdapHealthAction(this) : Task.CompletedTask,
                () => CanTestLdapHealth);
        }

        ToggleEditCommand = new RelayCommand(ToggleEdit);
        CancelEditCommand = new RelayCommand(CancelEdit);
        SaveEditCommand = new AsyncRelayCommand(
            () => _saveModuleAction is not null ? _saveModuleAction(this) : Task.CompletedTask,
            () => CanSaveEdit);
    }

    /// <summary>モジュール一意識別子を取得します。</summary>
    public string Id { get; }

    /// <summary>モジュール表示名を取得します。</summary>
    public string Name { get; }

    /// <summary>セマンティックバージョン文字列を取得します。</summary>
    public string Version { get; }

    /// <summary>バッジ表示用のバージョン表記を取得します。</summary>
    public string VersionDisplay { get; }

    /// <summary>機能カテゴリを取得します。</summary>
    public string Category { get; }

    /// <summary>モジュール概要説明を取得します。</summary>
    public string Description { get; }

    /// <summary>既定有効状態を取得します。</summary>
    public bool DefaultEnabled { get; }

    /// <summary>日本語表記の既定状態を取得します。</summary>
    public string DefaultEnabledDisplay { get; }

    /// <summary>依存モジュール ID のカンマ区切り文字列を取得します。</summary>
    public string DependenciesText { get; }

    /// <summary>依存モジュールが存在するかを取得します。</summary>
    public bool HasDependencies { get; }

    /// <summary>稼働状態文字列（<c>Enabled</c> / <c>Disabled</c> / <c>Error</c>）を取得します。</summary>
    public string State { get; }

    /// <summary>状態バッジ表示テキストを取得します。</summary>
    public string StateDisplay { get; }

    /// <summary>状態バッジ背景色を取得します。</summary>
    public string StateBadgeBackground { get; }

    /// <summary>状態バッジ枠線色を取得します。</summary>
    public string StateBadgeBorder { get; }

    /// <summary>状態バッジ前景色を取得します。</summary>
    public string StateBadgeForeground { get; }

    /// <summary>保存済み有効化設定を取得します。</summary>
    public bool ConfiguredEnabled { get; }

    /// <summary>再起動が必要かどうかを取得します。</summary>
    public bool RestartRequired { get; }

    /// <summary>カード内に「再起動待ち」バッジを表示すべきかを取得します。</summary>
    public bool ShowRestartRequiredBadge { get; }

    /// <summary>「再起動待ち」バッジ表示テキストを取得します。</summary>
    public string RestartRequiredBadgeText { get; }

    /// <summary>異常発生時のエラーメッセージを取得します。</summary>
    public string ErrorMessage { get; }

    /// <summary>エラーメッセージ表示が必要かを取得します。</summary>
    public bool HasErrorMessage { get; }

    /// <summary>整形済みのマスク済みモジュール設定 JSON 文字列を取得します。</summary>
    public string SettingsJson { get; }

    /// <summary>設定項目が存在するかを取得します。</summary>
    public bool HasSettings { get; }

    /// <summary>設定項目が存在しないかを取得します。</summary>
    public bool HasNoSettings => !HasSettings;

    /// <summary>本行が ClamAV モジュール（<c>jinrai.security.clamav</c>）かどうかを取得します。</summary>
    public bool IsClamAvModule { get; }

    /// <summary>本行がカスタム Webhook 通知モジュール（<c>jinrai.notifications.webhook</c>）かどうかを取得します。</summary>
    public bool IsNotificationsWebhookModule { get; }

    /// <summary>
    /// [OpenEventNotificationSettings] サーバー設定「8. イベント通知(Webhook / メール)」へ遷移します。
    /// </summary>
    [RelayCommand]
    private void OpenEventNotificationSettings() => _openEventNotificationSettingsAction?.Invoke();

    /// <summary>本行が S3 互換ストレージモジュール（<c>jinrai.storage.s3</c>）かどうかを取得します。</summary>
    public bool IsS3StorageModule { get; }

    /// <summary>既存の S3 既定シークレットアクセスキーが設定済み（マスク済み）かどうかを取得します。</summary>
    public bool HasExistingS3DefaultSecret { get; }

    /// <summary>S3 既定シークレット入力欄へ文字入力可能かどうかを取得します。</summary>
    public bool CanTypeS3DefaultSecret => !ClearS3DefaultSecret;

    /// <summary>S3 <c>MultipartThresholdBytes</c> に対する MiB 換算目安テキストを取得します。</summary>
    public string EditS3MultipartThresholdMibHint
    {
        get
        {
            if (long.TryParse(EditS3MultipartThresholdBytes?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes) && bytes > 0)
            {
                double mib = bytes / (1024.0 * 1024.0);
                return $"目安: 約 {mib:F2} MiB";
            }

            return "1 以上のバイト数を入力してください。";
        }
    }

    /// <summary>S3 <c>MultipartPartSizeBytes</c> に対する MiB 換算目安テキストを取得します。</summary>
    public string EditS3MultipartPartSizeMibHint
    {
        get
        {
            if (long.TryParse(EditS3MultipartPartSizeBytes?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes) && bytes >= 5_242_880L)
            {
                double mib = bytes / (1024.0 * 1024.0);
                return $"目安: 約 {mib:F2} MiB (最小 5 MiB = 5242880 バイト以上)";
            }

            return "S3 仕様により最小 5 MiB (5242880 バイト) 以上が必要です。";
        }
    }

    /// <summary>専用フォーム以外の汎用 JSON 編集モジュールかどうかを取得します。</summary>
    public bool IsGenericConfigurableModule { get; }

    /// <summary>現在モジュールが <c>Enabled</c> 状態かどうかを取得します。</summary>
    public bool IsEnabledState { get; }

    /// <summary>無効/異常時に接続テスト前提案内を表示すべきかを取得します。</summary>
    public bool ShowClamAvHealthHint => IsClamAvModule && !IsEnabledState;

    /// <summary>ClamAV 接続テストボタンを実行可能かどうかを取得します。</summary>
    public bool CanTestClamAvHealth => IsClamAvModule && IsEnabledState && !IsTestingClamAvHealth;

    /// <summary>ClamAV 接続テストボタンに表示するラベル文字列を取得します。</summary>
    public string ClamAvHealthButtonText => IsTestingClamAvHealth ? "確認中..." : "接続テスト (ClamAV 疎通確認)";

    /// <summary>ClamAV 接続テスト結果バナーを表示すべきかを取得します。</summary>
    public bool HasClamAvHealthResult => !string.IsNullOrWhiteSpace(ClamAvHealthResultMessage);

    /// <summary>ClamAV 接続テスト結果バナーの背景色を取得します。</summary>
    public string ClamAvHealthBannerBackground => ResolveHealthBannerPalette(IsClamAvHealthSuccess).Background;

    /// <summary>ClamAV 接続テスト結果バナーの枠線色を取得します。</summary>
    public string ClamAvHealthBannerBorder => ResolveHealthBannerPalette(IsClamAvHealthSuccess).Border;

    /// <summary>ClamAV 接続テスト結果バナーの文字色を取得します。</summary>
    public string ClamAvHealthBannerForeground => ResolveHealthBannerPalette(IsClamAvHealthSuccess).Foreground;

    /// <summary>既存の Webhook シークレットが設定済み（マスク済み）かどうかを取得します。</summary>
    public bool HasExistingSigningSecret { get; }

    /// <summary>署名シークレット入力欄へ文字入力可能かどうかを取得します。</summary>
    public bool CanTypeSigningSecret => !ClearSigningSecret;

    /// <summary>「設定を編集」／閲覧専用時は「設定詳細を表示」トグルボタンの表示テキストを取得します。</summary>
    public string EditToggleButtonText => CanEdit
        ? (IsEditing ? "編集を閉じる" : "設定を編集")
        : (IsEditing ? "設定詳細を閉じる" : "設定詳細を表示");

    /// <summary>設定保存ボタンが押下可能かどうかを取得します。</summary>
    public bool CanSaveEdit => CanEdit && !IsSaving;

    /// <summary>保存ボタンの表示テキストを取得します。</summary>
    public string SaveButtonText => IsSaving ? "保存中..." : "保存";

    /// <summary>編集フォーム内にエラーメッセージを表示すべきかを取得します。</summary>
    public bool HasEditError => !string.IsNullOrWhiteSpace(EditErrorMessage);

    /// <summary>ClamAV ポリシー選択肢一覧を取得します。</summary>
    public IReadOnlyList<string> ClamAvFailurePolicyOptions { get; } = ["FailClose", "FailOpen"];

    /// <summary>ClamAV <c>MaxScanSizeBytes</c> に対する MiB 換算目安テキストを取得します。</summary>
    public string EditClamAvMaxScanSizeMibHint
    {
        get
        {
            if (long.TryParse(EditClamAvMaxScanSizeBytes?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long bytes) && bytes > 0)
            {
                double mib = bytes / (1024.0 * 1024.0);
                return $"目安: 約 {mib:F2} MiB";
            }

            return "1 以上のバイト数を入力してください。";
        }
    }

    /// <summary>ClamAV 接続テストを実行するコマンドを取得します。</summary>
    public IAsyncRelayCommand? TestClamAvHealthCommand { get; }

    /// <summary>LDAP 認証モジュールかどうかを取得します。</summary>
    public bool IsLdapAuthModule { get; }

    /// <summary>既存の LDAP <c>BindPassword</c> が設定済み（マスク済み）かどうかを取得します。</summary>
    public bool HasExistingLdapBindPassword { get; }

    /// <summary>LDAP <c>BindPassword</c> 入力欄へ文字入力可能かどうかを取得します。</summary>
    public bool CanTypeLdapBindPassword => !ClearLdapBindPassword;

    /// <summary>LDAP セキュリティモード選択肢を取得します。</summary>
    public IReadOnlyList<string> LdapSecurityModeOptions { get; } = ["Ldaps", "StartTls", "Plain"];

    /// <summary>LDAP 検索スコープ選択肢を取得します。</summary>
    public IReadOnlyList<string> LdapSearchScopeOptions { get; } = ["Subtree", "OneLevel", "Base"];

    /// <summary>LDAP 既定権限レベル選択肢を取得します。</summary>
    public IReadOnlyList<string> LdapUserLevelOptions { get; } = ["Normal", "Guest", "Super", "Root"];

    /// <summary>平文 LDAP 警告を表示すべきかを取得します。</summary>
    public bool ShowLdapPlainWarning => string.Equals(EditLdapSecurityMode, "Plain", StringComparison.OrdinalIgnoreCase);

    /// <summary>自己署名証明書許可警告を表示すべきかを取得します。</summary>
    public bool ShowLdapUntrustedCertWarning => EditLdapAllowUntrustedCertificate;

    /// <summary>無効/異常時に LDAP 接続テスト前提案内を表示すべきかを取得します。</summary>
    public bool ShowLdapHealthHint => IsLdapAuthModule && !IsEnabledState;

    /// <summary>LDAP 接続テストボタンを実行可能かどうかを取得します。</summary>
    public bool CanTestLdapHealth => IsLdapAuthModule && IsEnabledState && !IsTestingLdapHealth;

    /// <summary>LDAP 接続テストボタンに表示するラベル文字列を取得します。</summary>
    public string LdapHealthButtonText => IsTestingLdapHealth ? "確認中..." : "接続テスト (LDAP 疎通確認)";

    /// <summary>LDAP 接続テスト結果バナーを表示すべきかを取得します。</summary>
    public bool HasLdapHealthResult => !string.IsNullOrWhiteSpace(LdapHealthResultMessage);

    /// <summary>LDAP 接続テスト結果バナーの背景色を取得します。</summary>
    public string LdapHealthBannerBackground => ResolveHealthBannerPalette(IsLdapHealthSuccess).Background;

    /// <summary>LDAP 接続テスト結果バナーの枠線色を取得します。</summary>
    public string LdapHealthBannerBorder => ResolveHealthBannerPalette(IsLdapHealthSuccess).Border;

    /// <summary>LDAP 接続テスト結果バナーの文字色を取得します。</summary>
    public string LdapHealthBannerForeground => ResolveHealthBannerPalette(IsLdapHealthSuccess).Foreground;

    private readonly record struct HealthBannerPalette(string Background, string Border, string Foreground);

    private static HealthBannerPalette ResolveHealthBannerPalette(bool isSuccess) => isSuccess
        ? new HealthBannerPalette("#064E3B", "#22C55E", "#86EFAC")
        : new HealthBannerPalette("#450A0A", "#EF4444", "#FECACA");

    private static string ResolveSecretForUpdate(bool clearRequested, string? input, bool hadExisting)
    {
        if (clearRequested)
        {
            return string.Empty;
        }

        if (!string.IsNullOrEmpty(input))
        {
            return input;
        }

        return hadExisting ? MaskedSecretPlaceholder : string.Empty;
    }

    /// <summary>LDAP 接続テストを実行するコマンドを取得します。</summary>
    public IAsyncRelayCommand? TestLdapHealthCommand { get; }

    /// <summary>編集パネルの表示状態を切り替えるコマンドを取得します。</summary>
    public IRelayCommand ToggleEditCommand { get; }

    /// <summary>編集内容を破棄して編集パネルを閉じるコマンドを取得します。</summary>
    public IRelayCommand CancelEditCommand { get; }

    /// <summary>編集内容を <c>PUT /api/v1/modules/{id}</c> へ保存するコマンドを取得します。</summary>
    public IAsyncRelayCommand SaveEditCommand { get; }

    /// <summary>
    /// [ResetEditFields] 現在の入力フィールドをサーバー取得時の初期値へ戻します。
    /// </summary>
    public void ResetEditFields()
    {
        EditEnabled = _initialConfiguredEnabled;
        EditErrorMessage = string.Empty;

        EditWebhookUrl = _initialWebhookUrl;
        EditSigningSecret = string.Empty;
        ClearSigningSecret = false;
        EditEventPostLogin = _initialEventPostLogin;
        EditEventPostUpload = _initialEventPostUpload;
        EditEventPostDelete = _initialEventPostDelete;
        EditEventMalwareDetected = _initialEventMalwareDetected;
        EditWebhookTimeoutSeconds = _initialWebhookTimeoutSeconds;
        EditAllowInsecureHttp = _initialAllowInsecureHttp;
        EditWebhookServerName = _initialWebhookServerName;

        EditClamAvHost = _initialClamAvHost;
        EditClamAvPort = _initialClamAvPort;
        EditClamAvUnixSocketPath = _initialClamAvUnixSocketPath;
        EditClamAvTimeoutSeconds = _initialClamAvTimeoutSeconds;
        EditClamAvFailurePolicy = _initialClamAvFailurePolicy;
        EditClamAvMaxScanSizeBytes = _initialClamAvMaxScanSizeBytes;
        EditClamAvMaxScanSizePolicy = _initialClamAvMaxScanSizePolicy;
        EditClamAvChunkSizeBytes = _initialClamAvChunkSizeBytes;

        EditS3DefaultEndpoint = _initialS3DefaultEndpoint;
        EditS3DefaultRegion = _initialS3DefaultRegion;
        EditS3DefaultAccessKeyId = _initialS3DefaultAccessKeyId;
        EditS3DefaultSecretAccessKey = string.Empty;
        ClearS3DefaultSecret = false;
        EditS3DefaultForcePathStyle = _initialS3DefaultForcePathStyle;
        EditS3TimeoutSeconds = _initialS3TimeoutSeconds;
        EditS3MultipartThresholdBytes = _initialS3MultipartThresholdBytes;
        EditS3MultipartPartSizeBytes = _initialS3MultipartPartSizeBytes;
        EditS3MaxRenameObjects = _initialS3MaxRenameObjects;

        _suppressLdapPortAutoSwitch = true;
        try
        {
            EditLdapHost = _initialLdapHost;
            EditLdapSecurityMode = _initialLdapSecurityMode;
            EditLdapPort = _initialLdapPort;
            EditLdapAllowUntrustedCertificate = _initialLdapAllowUntrustedCertificate;
            EditLdapTimeoutSeconds = _initialLdapTimeoutSeconds;
            EditLdapBaseDn = _initialLdapBaseDn;
            EditLdapBindDn = _initialLdapBindDn;
            EditLdapBindPassword = string.Empty;
            ClearLdapBindPassword = false;
            EditLdapUserDnTemplate = _initialLdapUserDnTemplate;
            EditLdapUserSearchFilter = _initialLdapUserSearchFilter;
            EditLdapUserSearchScope = _initialLdapUserSearchScope;
            EditLdapSubjectIdAttribute = _initialLdapSubjectIdAttribute;
            EditLdapDisplayNameAttribute = _initialLdapDisplayNameAttribute;
            EditLdapGroupMemberOfAttribute = _initialLdapGroupMemberOfAttribute;
            EditLdapGroupSearchBaseDn = _initialLdapGroupSearchBaseDn;
            EditLdapGroupSearchFilter = _initialLdapGroupSearchFilter;
            EditLdapGroupNameAttribute = _initialLdapGroupNameAttribute;
            EditLdapGroupMappingText = _initialLdapGroupMappingText;
            EditLdapDefaultGroup = _initialLdapDefaultGroup;
            EditLdapRequiredGroupsText = _initialLdapRequiredGroupsText;
            EditLdapDefaultUserLevel = _initialLdapDefaultUserLevel;
            EditLdapDefaultHomeVirtualPath = _initialLdapDefaultHomeVirtualPath;
            EditLdapPriority = _initialLdapPriority;
        }
        finally
        {
            _suppressLdapPortAutoSwitch = false;
        }

        EditGenericSettingsJson = _initialGenericSettingsJson;
        if (IsLogForwarderModule)
        {
            ResetLogForwarderEditFields();
        }

        if (IsMetricsModule)
        {
            ResetMetricsEditFields();
        }
    }

    /// <summary>
    /// [TryBuildUpdateRequest] 編集フォームの現在値から <see cref="DesktopModuleUpdateRequest"/> を構築します。
    /// </summary>
    /// <param name="request">構築された更新リクエスト（失敗時は <see langword="null"/>）。</param>
    /// <param name="errorMessage">入力パースエラー時のメッセージ。</param>
    /// <returns>リクエスト構築に成功した場合は <see langword="true"/>。</returns>
    public bool TryBuildUpdateRequest(out DesktopModuleUpdateRequest? request, out string? errorMessage)
    {
        request = null;
        errorMessage = null;

        if (IsNotificationsWebhookModule)
        {
            if (!int.TryParse(EditWebhookTimeoutSeconds?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeoutSec))
            {
                errorMessage = "TimeoutSeconds には整数を入力してください。";
                return false;
            }

            string resolvedSecret = ResolveSecretForUpdate(ClearSigningSecret, EditSigningSecret, HasExistingSigningSecret);

            var events = new List<string>();
            if (EditEventPostLogin) events.Add("PostLogin");
            if (EditEventPostUpload) events.Add("PostUpload");
            if (EditEventPostDelete) events.Add("PostDelete");
            if (EditEventMalwareDetected) events.Add("MalwareDetected");

            var settings = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["WebhookUrl"] = (EditWebhookUrl ?? string.Empty).Trim(),
                ["SigningSecret"] = resolvedSecret,
                ["Events"] = events,
                ["TimeoutSeconds"] = timeoutSec,
                ["AllowInsecureHttp"] = EditAllowInsecureHttp,
                ["ServerName"] = (EditWebhookServerName ?? string.Empty).Trim(),
            };

            request = new DesktopModuleUpdateRequest(EditEnabled, settings);
            return true;
        }

        if (IsClamAvModule)
        {
            if (!int.TryParse(EditClamAvPort?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port))
            {
                errorMessage = "Port には整数を入力してください。";
                return false;
            }

            if (!int.TryParse(EditClamAvTimeoutSeconds?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeoutSec))
            {
                errorMessage = "TimeoutSeconds には整数を入力してください。";
                return false;
            }

            if (!long.TryParse(EditClamAvMaxScanSizeBytes?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long maxSizeBytes))
            {
                errorMessage = "MaxScanSizeBytes には整数を入力してください。";
                return false;
            }

            if (!int.TryParse(EditClamAvChunkSizeBytes?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int chunkSizeBytes))
            {
                errorMessage = "ChunkSizeBytes には整数を入力してください。";
                return false;
            }

            var settings = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["Host"] = (EditClamAvHost ?? string.Empty).Trim(),
                ["Port"] = port,
                ["UnixSocketPath"] = (EditClamAvUnixSocketPath ?? string.Empty).Trim(),
                ["TimeoutSeconds"] = timeoutSec,
                ["FailurePolicy"] = string.IsNullOrWhiteSpace(EditClamAvFailurePolicy) ? "FailClose" : EditClamAvFailurePolicy.Trim(),
                ["MaxScanSizeBytes"] = maxSizeBytes,
                ["MaxScanSizePolicy"] = string.IsNullOrWhiteSpace(EditClamAvMaxScanSizePolicy) ? "FailClose" : EditClamAvMaxScanSizePolicy.Trim(),
                ["ChunkSizeBytes"] = chunkSizeBytes,
            };

            request = new DesktopModuleUpdateRequest(EditEnabled, settings);
            return true;
        }

        if (IsS3StorageModule)
        {
            if (!int.TryParse(EditS3TimeoutSeconds?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeoutSec))
            {
                errorMessage = "TimeoutSeconds には整数を入力してください。";
                return false;
            }

            if (!long.TryParse(EditS3MultipartThresholdBytes?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long thresholdBytes))
            {
                errorMessage = "MultipartThresholdBytes には整数を入力してください。";
                return false;
            }

            if (!long.TryParse(EditS3MultipartPartSizeBytes?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long partSizeBytes))
            {
                errorMessage = "MultipartPartSizeBytes には整数を入力してください。";
                return false;
            }

            if (partSizeBytes < 5L * 1024L * 1024L)
            {
                errorMessage = "MultipartPartSizeBytes は 5 MiB(5242880 バイト)以上を指定してください。";
                return false;
            }

            if (!int.TryParse(EditS3MaxRenameObjects?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxRename))
            {
                errorMessage = "MaxRenameObjects には整数を入力してください。";
                return false;
            }

            string resolvedS3Secret = ResolveSecretForUpdate(ClearS3DefaultSecret, EditS3DefaultSecretAccessKey, HasExistingS3DefaultSecret);

            var settings = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["DefaultEndpoint"] = (EditS3DefaultEndpoint ?? string.Empty).Trim(),
                ["DefaultRegion"] = (EditS3DefaultRegion ?? string.Empty).Trim(),
                ["DefaultAccessKeyId"] = (EditS3DefaultAccessKeyId ?? string.Empty).Trim(),
                ["DefaultSecretAccessKey"] = resolvedS3Secret,
                ["DefaultForcePathStyle"] = EditS3DefaultForcePathStyle,
                ["TimeoutSeconds"] = timeoutSec,
                ["MultipartThresholdBytes"] = thresholdBytes,
                ["MultipartPartSizeBytes"] = partSizeBytes,
                ["MaxRenameObjects"] = maxRename,
            };

            request = new DesktopModuleUpdateRequest(EditEnabled, settings);
            return true;
        }

        if (IsLdapAuthModule)
        {
            if (!int.TryParse(EditLdapPort?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port))
            {
                errorMessage = "Port には整数を入力してください。";
                return false;
            }

            if (!int.TryParse(EditLdapTimeoutSeconds?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeoutSec))
            {
                errorMessage = "TimeoutSeconds には整数を入力してください。";
                return false;
            }

            if (!int.TryParse(EditLdapPriority?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int priority))
            {
                errorMessage = "Priority には整数を入力してください。";
                return false;
            }

            if (!TryParseLdapGroupMappingText(EditLdapGroupMappingText, out Dictionary<string, string> mappingDict, out string? mappingErr))
            {
                errorMessage = mappingErr ?? "GroupMapping の形式が不正です。";
                return false;
            }

            List<string> requiredGroups = ParseLdapRequiredGroupsText(EditLdapRequiredGroupsText);

            string resolvedBindPwd = ResolveSecretForUpdate(ClearLdapBindPassword, EditLdapBindPassword, HasExistingLdapBindPassword);

            var settings = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["Host"] = (EditLdapHost ?? string.Empty).Trim(),
                ["Port"] = port,
                ["SecurityMode"] = string.IsNullOrWhiteSpace(EditLdapSecurityMode) ? "Ldaps" : EditLdapSecurityMode.Trim(),
                ["AllowUntrustedCertificate"] = EditLdapAllowUntrustedCertificate,
                ["TimeoutSeconds"] = timeoutSec,
                ["BaseDn"] = (EditLdapBaseDn ?? string.Empty).Trim(),
                ["BindDn"] = (EditLdapBindDn ?? string.Empty).Trim(),
                ["BindPassword"] = resolvedBindPwd,
                ["UserDnTemplate"] = (EditLdapUserDnTemplate ?? string.Empty).Trim(),
                ["UserSearchFilter"] = (EditLdapUserSearchFilter ?? string.Empty).Trim(),
                ["UserSearchScope"] = string.IsNullOrWhiteSpace(EditLdapUserSearchScope) ? "Subtree" : EditLdapUserSearchScope.Trim(),
                ["SubjectIdAttribute"] = (EditLdapSubjectIdAttribute ?? string.Empty).Trim(),
                ["DisplayNameAttribute"] = (EditLdapDisplayNameAttribute ?? string.Empty).Trim(),
                ["GroupMemberOfAttribute"] = (EditLdapGroupMemberOfAttribute ?? string.Empty).Trim(),
                ["GroupSearchBaseDn"] = (EditLdapGroupSearchBaseDn ?? string.Empty).Trim(),
                ["GroupSearchFilter"] = (EditLdapGroupSearchFilter ?? string.Empty).Trim(),
                ["GroupNameAttribute"] = (EditLdapGroupNameAttribute ?? string.Empty).Trim(),
                ["GroupMapping"] = mappingDict,
                ["DefaultGroup"] = (EditLdapDefaultGroup ?? string.Empty).Trim(),
                ["RequiredGroups"] = requiredGroups,
                ["DefaultUserLevel"] = string.IsNullOrWhiteSpace(EditLdapDefaultUserLevel) ? "Normal" : EditLdapDefaultUserLevel.Trim(),
                ["DefaultHomeVirtualPath"] = string.IsNullOrWhiteSpace(EditLdapDefaultHomeVirtualPath) ? "/" : EditLdapDefaultHomeVirtualPath.Trim(),
                ["Priority"] = priority,
            };

            request = new DesktopModuleUpdateRequest(EditEnabled, settings);
            return true;
        }

        if (IsLogForwarderModule)
        {
            return TryBuildLogForwarderUpdateRequest(out request, out errorMessage);
        }

        if (IsMetricsModule)
        {
            return TryBuildMetricsUpdateRequest(out request, out errorMessage);
        }

        try
        {
            string rawJson = string.IsNullOrWhiteSpace(EditGenericSettingsJson) ? "{}" : EditGenericSettingsJson;
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                errorMessage = "Settings は JSON オブジェクト形式で入力してください。";
                return false;
            }

            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.Clone();
            }

            request = new DesktopModuleUpdateRequest(EditEnabled, dict);
            return true;
        }
        catch (JsonException ex)
        {
            errorMessage = $"Settings JSON の構文が不正です: {ex.Message}";
            return false;
        }
    }

    partial void OnIsTestingClamAvHealthChanged(bool value)
    {
        TestClamAvHealthCommand?.NotifyCanExecuteChanged();
    }

    partial void OnIsTestingLdapHealthChanged(bool value)
    {
        TestLdapHealthCommand?.NotifyCanExecuteChanged();
    }

    partial void OnClearLdapBindPasswordChanged(bool value)
    {
        if (value)
        {
            EditLdapBindPassword = string.Empty;
        }
    }

    partial void OnEditLdapSecurityModeChanged(string value)
    {
        if (_suppressLdapPortAutoSwitch)
        {
            return;
        }

        string trimmedPort = (EditLdapPort ?? string.Empty).Trim();
        if (string.Equals(value, "Ldaps", StringComparison.OrdinalIgnoreCase) && trimmedPort == "389")
        {
            EditLdapPort = "636";
        }
        else if ((string.Equals(value, "StartTls", StringComparison.OrdinalIgnoreCase)
                  || string.Equals(value, "Plain", StringComparison.OrdinalIgnoreCase))
                 && trimmedPort == "636")
        {
            EditLdapPort = "389";
        }
    }

    /// <summary>
    /// [FormatLdapGroupMappingText] <c>GroupMapping</c> JSON オブジェクトを <c>外部グループまたはDN =&gt; JinraiFTPDグループ名</c> 形式の複数行テキストへ変換します。
    /// </summary>
    public static string FormatLdapGroupMappingText(JsonElement? settings)
    {
        if (!TryGetSettingProperty(settings, "GroupMapping", out JsonElement mapElem) || mapElem.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        var lines = new List<string>();
        foreach (JsonProperty prop in mapElem.EnumerateObject())
        {
            string key = (prop.Name ?? string.Empty).Trim();
            string val = prop.Value.ValueKind == JsonValueKind.String ? (prop.Value.GetString() ?? string.Empty).Trim() : string.Empty;
            if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(val))
            {
                lines.Add($"{key} => {val}");
            }
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// [TryParseLdapGroupMappingText] <c>=&gt;</c> 区切りの複数行テキストを <c>GroupMapping</c> 辞書へ変換・検証します。
    /// </summary>
    public static bool TryParseLdapGroupMappingText(
        string? rawText,
        out Dictionary<string, string> result,
        out string? errorMessage)
    {
        result = new Dictionary<string, string>(StringComparer.Ordinal);
        errorMessage = null;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return true;
        }

        string[] lines = rawText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            int sepIdx = line.IndexOf("=>", StringComparison.Ordinal);
            if (sepIdx < 0)
            {
                errorMessage = $"GroupMapping {i + 1} 行目の形式が不正です。「外部グループ名またはDN => JinraiFTPDグループ名」形式で入力してください。";
                return false;
            }

            string source = line[..sepIdx].Trim();
            string target = line[(sepIdx + 2)..].Trim();
            if (source.Length == 0 || target.Length == 0)
            {
                errorMessage = $"GroupMapping {i + 1} 行目では「=>」の左右両方にグループ名または DN を指定してください。";
                return false;
            }

            result[source] = target;
        }

        return true;
    }

    /// <summary>
    /// [ParseLdapRequiredGroupsText] 改行区切りの必須グループテキストを重複除去済みリストへ変換します。
    /// </summary>
    public static List<string> ParseLdapRequiredGroupsText(string? rawText)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return list;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in rawText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string trimmed = raw.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                list.Add(trimmed);
            }
        }

        return list;
    }

    partial void OnIsSavingChanged(bool value)
    {
        SaveEditCommand.NotifyCanExecuteChanged();
    }

    partial void OnCanEditChanged(bool value)
    {
        if (!value)
        {
            ResetEditFields();
        }

        SaveEditCommand.NotifyCanExecuteChanged();
    }

    partial void OnClearSigningSecretChanged(bool value)
    {
        if (value)
        {
            EditSigningSecret = string.Empty;
        }
    }

    partial void OnClearS3DefaultSecretChanged(bool value)
    {
        if (value)
        {
            EditS3DefaultSecretAccessKey = string.Empty;
        }
    }

    private void ToggleEdit()
    {
        if (IsEditing)
        {
            IsEditing = false;
            ResetEditFields();
        }
        else
        {
            ResetEditFields();
            IsEditing = true;
        }
    }

    private void CancelEdit()
    {
        IsEditing = false;
        ResetEditFields();
    }

    private static bool TryGetSettingProperty(JsonElement? settings, string key, out JsonElement value)
    {
        value = default;
        if (settings is not { ValueKind: JsonValueKind.Object } obj)
        {
            return false;
        }

        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        return false;
    }

    private static string ReadStringSetting(JsonElement? settings, string key, string fallback)
    {
        if (!TryGetSettingProperty(settings, key, out JsonElement elem))
        {
            return fallback;
        }

        return elem.ValueKind switch
        {
            JsonValueKind.String => elem.GetString() ?? fallback,
            JsonValueKind.Null or JsonValueKind.Undefined => fallback,
            _ => elem.ToString(),
        };
    }

    private static long ReadLongSetting(JsonElement? settings, string key, long fallback)
    {
        if (!TryGetSettingProperty(settings, key, out JsonElement elem))
        {
            return fallback;
        }

        if (elem.ValueKind == JsonValueKind.Number && elem.TryGetInt64(out long l))
        {
            return l;
        }

        if (elem.ValueKind == JsonValueKind.String
            && long.TryParse(elem.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
        {
            return parsed;
        }

        return fallback;
    }

    private static bool ReadBoolSetting(JsonElement? settings, string key, bool fallback)
    {
        if (!TryGetSettingProperty(settings, key, out JsonElement elem))
        {
            return fallback;
        }

        if (elem.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (elem.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        if (elem.ValueKind == JsonValueKind.String && bool.TryParse(elem.GetString()?.Trim(), out bool parsed))
        {
            return parsed;
        }

        return fallback;
    }

    private static List<string> ReadStringArraySetting(JsonElement? settings, string key)
    {
        var result = new List<string>();
        if (!TryGetSettingProperty(settings, key, out JsonElement elem) || elem.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (JsonElement item in elem.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                string? val = item.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    result.Add(val.Trim());
                }
            }
        }

        return result;
    }

    private static (string Label, string Background, string Border, string Foreground) ResolveStateBadgeVisuals(string state)
    {
        if (string.Equals(state, "Enabled", StringComparison.OrdinalIgnoreCase))
        {
            return ("有効 (Enabled)", "#064E3B", "#22C55E", "#86EFAC");
        }

        if (string.Equals(state, "Error", StringComparison.OrdinalIgnoreCase))
        {
            return ("異常 (Error)", "#7F1D1D", "#EF4444", "#FECACA");
        }

        return ("無効 (Disabled)", "#1E293B", "#64748B", "#CBD5E1");
    }
}

public sealed partial class MainWindowViewModel
{
    /// <summary>モジュール管理画面に表示する組み込みモジュール一覧コレクションを取得します。</summary>
    public ObservableCollection<DesktopModuleRowItem> ModuleItems { get; } = [];

    /// <summary>ログイン中ユーザーがモジュールの有効化・設定編集を行えるか（<c>SuperAdmin</c>）を取得します。</summary>
    public bool CanEditModules => CanAdminister;

    /// <summary>非 <c>SuperAdmin</c> ロール向けの読み取り専用案内を表示すべきかを取得します。</summary>
    public bool ShowModulesReadOnlyNotice => !CanAdminister;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoModules))]
    [NotifyPropertyChangedFor(nameof(CanReloadModules))]
    private bool _isModulesLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadModules))]
    private bool _isClamAvHealthTesting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadModules))]
    private bool _isLdapHealthTesting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadModules))]
    private bool _isModuleSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowModulesRestartNowButton))]
    private bool _hasModulesRestartRequired;

    /// <summary>「今すぐサーバーを再起動」ボタンをモジュール再起動バナーに表示可能かどうかを取得します。</summary>
    public bool ShowModulesRestartNowButton => HasModulesRestartRequired && CanAdminister;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadModules))]
    private bool _isLogForwarderHealthTesting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadModules))]
    private bool _isMetricsHealthTesting;

    /// <summary>「再読み込み」ボタンが押下可能かどうかを取得します。</summary>
    public bool CanReloadModules => !IsModulesLoading && !IsClamAvHealthTesting && !IsLdapHealthTesting && !IsLogForwarderHealthTesting && !IsMetricsHealthTesting && !IsModuleSaving;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModulesError))]
    [NotifyPropertyChangedFor(nameof(HasNoModules))]
    private string _modulesErrorMessage = string.Empty;

    /// <summary>モジュール管理画面にエラーメッセージを表示すべきかを取得します。</summary>
    public bool HasModulesError => !string.IsNullOrWhiteSpace(ModulesErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModulesFeedback))]
    private string _modulesFeedbackMessage = string.Empty;

    /// <summary>モジュール管理画面に成功通知バナーを表示すべきかを取得します。</summary>
    public bool HasModulesFeedback => !string.IsNullOrWhiteSpace(ModulesFeedbackMessage);

    [ObservableProperty]
    private string _modulesSummaryText = string.Empty;

    private string? _pendingHighlightModuleId;

    [ObservableProperty]
    private string _highlightedModuleId = string.Empty;

    /// <summary>
    /// [OpenCustomWebhookModule] モジュール管理画面（SCR-045）へ遷移し、<c>jinrai.notifications.webhook</c> カードを強調表示します。
    /// </summary>
    [RelayCommand]
    public void OpenCustomWebhookModule()
    {
        if (IsConnectionLost)
        {
            return;
        }

        _pendingHighlightModuleId = DesktopModuleRowItem.WebhookModuleId;
        HighlightedModuleId = DesktopModuleRowItem.WebhookModuleId;
        ScreenNavigationItem modulesNav = NavigationItems.FirstOrDefault(n => n.ScreenId == "SCR-045")
            ?? new ScreenNavigationItem("SCR-045", "モジュール管理");
        NavigateTo(modulesNav);
        ApplyModuleHighlight(DesktopModuleRowItem.WebhookModuleId);
    }

    private void ApplyModuleHighlight(string? moduleId)
    {
        string target = moduleId?.Trim() ?? string.Empty;
        foreach (DesktopModuleRowItem item in ModuleItems)
        {
            item.IsHighlighted = !string.IsNullOrEmpty(target)
                && string.Equals(item.Id, target, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>読み込み完了済み・エラーなし状態でモジュールが 0 件かを取得します。</summary>
    public bool HasNoModules => !IsModulesLoading && !HasModulesError && ModuleItems.Count == 0;

    /// <summary>
    /// [RefreshModuleEditPermissions] ロール変更に応じて現在表示中のモジュール行の編集権限を更新します。
    /// </summary>
    public void RefreshModuleEditPermissions()
    {
        foreach (DesktopModuleRowItem item in ModuleItems)
        {
            item.CanEdit = CanAdminister;
        }
    }

    /// <summary>
    /// [ReloadModulesAsync] モジュール一覧を「再読み込み」ボタン押下時モードで再取得します。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    private Task ReloadModulesAsync() => LoadModulesAsync(manualRefresh: true);

    /// <summary>
    /// [LoadModulesAsync] 管理 API <c>GET /api/v1/modules</c> を呼び出して <see cref="ModuleItems"/> を更新します。
    /// </summary>
    /// <param name="manualRefresh">手動再読み込み操作による更新通知を出す場合は <see langword="true"/>。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public Task LoadModulesAsync(bool manualRefresh = false, CancellationToken ct = default)
        => LoadModulesInternalAsync(manualRefresh: manualRefresh, feedbackMessage: null, ct: ct);

    /// <summary>
    /// [SaveModuleConfigurationAsync] 対象モジュールの編集フォーム内容を <c>PUT /api/v1/modules/{id}</c> へ保存します。
    /// </summary>
    /// <param name="row">保存対象のモジュール行モデル。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task SaveModuleConfigurationAsync(DesktopModuleRowItem row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanAdminister)
        {
            row.EditErrorMessage = "モジュールの有効化および設定変更は最高管理者(SuperAdmin)のみ操作できます。";
            return;
        }

        if (IsModuleSaving || IsModulesLoading || row.IsSaving)
        {
            return;
        }

        if (!row.TryBuildUpdateRequest(out DesktopModuleUpdateRequest? request, out string? parseError) || request is null)
        {
            row.EditErrorMessage = parseError ?? "入力内容が不正です。";
            return;
        }

        IsModuleSaving = true;
        row.IsSaving = true;
        row.EditErrorMessage = string.Empty;

        string? successFeedback = null;
        try
        {
            DesktopModuleUpdateResult? updated = await _apiClient.UpdateModuleAsync(row.Id, request, ct);
            if (updated is null)
            {
                string detail = _apiClient.LastErrorMessages.Count > 0
                    ? string.Join(Environment.NewLine, _apiClient.LastErrorMessages)
                    : (string.IsNullOrWhiteSpace(_apiClient.LastErrorMessage)
                        ? "モジュール設定の保存に失敗しました。"
                        : _apiClient.LastErrorMessage!);
                row.EditErrorMessage = detail;
                return;
            }

            successFeedback = "モジュール設定を保存しました。";
        }
        catch (Exception ex)
        {
            row.EditErrorMessage = $"モジュール設定の保存中にエラーが発生しました: {ex.Message}";
            return;
        }
        finally
        {
            row.IsSaving = false;
            IsModuleSaving = false;
        }

        await LoadModulesInternalAsync(manualRefresh: false, feedbackMessage: successFeedback, ct: ct);
    }

    private async Task LoadModulesInternalAsync(
        bool manualRefresh,
        string? feedbackMessage,
        CancellationToken ct)
    {
        if (IsModulesLoading || IsClamAvHealthTesting || IsLdapHealthTesting || IsLogForwarderHealthTesting || IsMetricsHealthTesting || IsModuleSaving)
        {
            return;
        }

        IsModulesLoading = true;
        ModulesErrorMessage = string.Empty;
        if (manualRefresh || !string.IsNullOrWhiteSpace(feedbackMessage))
        {
            ModulesFeedbackMessage = string.Empty;
        }

        if (manualRefresh)
        {
            HighlightedModuleId = string.Empty;
        }

        try
        {
            IReadOnlyList<DesktopModuleStatusItem>? items = await _apiClient.GetModulesAsync(ct);
            if (items is null)
            {
                ModuleItems.Clear();
                HasModulesRestartRequired = false;
                ModulesSummaryText = string.Empty;
                ModulesErrorMessage = string.IsNullOrWhiteSpace(_apiClient.LastErrorMessage)
                    ? "モジュール一覧の取得に失敗しました。"
                    : _apiClient.LastErrorMessage!;
                return;
            }

            ModuleItems.Clear();
            int enabledCount = 0;
            int disabledCount = 0;
            int errorCount = 0;
            bool anyRestartRequired = false;

            foreach (DesktopModuleStatusItem item in items)
            {
                ModuleItems.Add(new DesktopModuleRowItem(
                    item,
                    testClamAvHealthAction: r => TestClamAvHealthAsync(r),
                    canEdit: CanAdminister,
                    saveModuleAction: r => SaveModuleConfigurationAsync(r),
                    testLdapHealthAction: r => TestLdapHealthAsync(r),
                    openEventNotificationSettingsAction: () => JumpToSettingsSection("scr040-sec-8"),
                    testLogForwarderAction: r => TestLogForwarderAsync(r),
                    testMetricsAction: r => TestMetricsAsync(r)));

                if (item.RestartRequired)
                {
                    anyRestartRequired = true;
                }

                if (string.Equals(item.State, "Enabled", StringComparison.OrdinalIgnoreCase))
                {
                    enabledCount++;
                }
                else if (string.Equals(item.State, "Error", StringComparison.OrdinalIgnoreCase))
                {
                    errorCount++;
                }
                else
                {
                    disabledCount++;
                }
            }

            HasModulesRestartRequired = anyRestartRequired;
            string? highlightTarget = !string.IsNullOrWhiteSpace(_pendingHighlightModuleId)
                ? _pendingHighlightModuleId
                : HighlightedModuleId;
            if (!string.IsNullOrWhiteSpace(highlightTarget))
            {
                ApplyModuleHighlight(highlightTarget);
            }
            _pendingHighlightModuleId = null;
            ModulesSummaryText = $"合計 {items.Count} 件 (有効: {enabledCount} / 無効: {disabledCount} / 異常: {errorCount})";
            if (!string.IsNullOrWhiteSpace(feedbackMessage))
            {
                ModulesFeedbackMessage = feedbackMessage;
            }
            else if (manualRefresh)
            {
                ModulesFeedbackMessage = $"モジュール一覧を更新しました({items.Count} 件)";
            }
        }
        catch (Exception ex)
        {
            ModuleItems.Clear();
            HasModulesRestartRequired = false;
            ModulesSummaryText = string.Empty;
            ModulesErrorMessage = $"モジュール一覧の取得に失敗しました: {ex.Message}";
        }
        finally
        {
            IsModulesLoading = false;
            OnPropertyChanged(nameof(HasNoModules));
        }
    }

    /// <summary>
    /// [TestClamAvHealthAsync] ClamAV 疎通確認 API（<c>GET /api/v1/modules/clamav/health</c>）を呼び出し、対象行の結果表示を更新します。
    /// </summary>
    /// <param name="row">対象の ClamAV モジュール行モデル。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public Task TestClamAvHealthAsync(DesktopModuleRowItem row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        return RunModuleHealthCheckAsync(
            canRun: () => row.CanTestClamAvHealth,
            setGlobalTesting: v => IsClamAvHealthTesting = v,
            setRowTesting: v => row.IsTestingClamAvHealth = v,
            invokeApiAsync: token => _apiClient.GetClamAvHealthAsync(token),
            applyResult: (isSuccess, message) =>
            {
                row.IsClamAvHealthSuccess = isSuccess;
                row.ClamAvHealthResultMessage = message;
            },
            formatResult: (res, checkedAt) =>
            {
                string endpointType = string.IsNullOrWhiteSpace(res.EndpointType) ? "Tcp" : res.EndpointType;
                if (res.Reachable)
                {
                    string versionText = string.IsNullOrWhiteSpace(res.Version) ? "不明" : res.Version;
                    return (true, $"接続正常 (ClamAV: {versionText} / 接続種別: {endpointType} / 確認時刻: {checkedAt})");
                }

                return (false, $"接続失敗: ClamAV (clamd) へ接続できませんでした(接続種別: {endpointType} / 確認時刻: {checkedAt})");
            },
            ct);
    }

    /// <summary>
    /// [TestLdapHealthAsync] LDAP 疎通確認 API（<c>GET /api/v1/modules/ldap/health</c>）を呼び出し、対象行の結果表示を更新します。
    /// </summary>
    /// <param name="row">対象の LDAP モジュール行モデル。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public Task TestLdapHealthAsync(DesktopModuleRowItem row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        return RunModuleHealthCheckAsync(
            canRun: () => row.CanTestLdapHealth,
            setGlobalTesting: v => IsLdapHealthTesting = v,
            setRowTesting: v => row.IsTestingLdapHealth = v,
            invokeApiAsync: token => _apiClient.GetLdapHealthAsync(token),
            applyResult: (isSuccess, message) =>
            {
                row.IsLdapHealthSuccess = isSuccess;
                row.LdapHealthResultMessage = message;
            },
            formatResult: (res, checkedAt) =>
            {
                string secMode = string.IsNullOrWhiteSpace(res.SecurityMode) ? "Ldaps" : res.SecurityMode;
                string endpoint = string.IsNullOrWhiteSpace(res.Endpoint) ? "-" : res.Endpoint;
                string bindText = res.BindSucceeded ? "成功" : "失敗";
                string baseDnText = res.BaseDnChecked ? "確認済み" : "失敗";
                if (res.Reachable)
                {
                    return (true, $"接続正常 (方式: {secMode} / 接続先: {endpoint} / Bind: {bindText} / BaseDN: {baseDnText} / 応答時間: {res.LatencyMs} ms / 確認時刻: {checkedAt})");
                }

                string detail = string.IsNullOrWhiteSpace(res.Message) ? "LDAP サーバーへ接続できませんでした。" : res.Message;
                return (false, $"接続失敗: {detail} (方式: {secMode} / 接続先: {endpoint} / Bind: {bindText} / BaseDN: {baseDnText} / 確認時刻: {checkedAt})");
            },
            ct);
    }

    /// <summary>
    /// [TestLogForwarderAsync] SIEM &amp; ログ転送接続テスト API（<c>POST /api/v1/modules/jinrai.observability.logforwarder/test</c>）を呼び出します。
    /// </summary>
    public Task TestLogForwarderAsync(DesktopModuleRowItem row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        return RunModuleHealthCheckAsync(
            canRun: () => row.CanTestLogForwarder,
            setGlobalTesting: v => IsLogForwarderHealthTesting = v,
            setRowTesting: v => row.IsTestingLogForwarder = v,
            invokeApiAsync: token => _apiClient.TestLogForwarderAsync(token),
            applyResult: (isSuccess, message) =>
            {
                row.IsLogForwarderTestSuccess = isSuccess;
                row.LogForwarderTestResultMessage = message;
            },
            formatResult: (res, checkedAt) =>
            {
                string details = string.Join(" / ", res.Results.Select(item =>
                    $"{item.Sink}: {(item.Succeeded ? "成功" : "失敗")} ({item.LatencyMs} ms) - {item.Message}"));
                string text = string.IsNullOrWhiteSpace(details)
                    ? $"{res.Summary} (確認時刻: {checkedAt})"
                    : $"{res.Summary} [{details}] (確認時刻: {checkedAt})";
                return (res.AllSucceeded, text);
            },
            ct);
    }

    /// <summary>
    /// [TestMetricsAsync] 監視メトリクス連携接続テスト API（<c>POST /api/v1/modules/jinrai.observability.metrics/test</c>）を呼び出します。
    /// </summary>
    public Task TestMetricsAsync(DesktopModuleRowItem row, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        return RunModuleHealthCheckAsync(
            canRun: () => row.CanTestMetrics,
            setGlobalTesting: v => IsMetricsHealthTesting = v,
            setRowTesting: v => row.IsTestingMetrics = v,
            invokeApiAsync: token => _apiClient.TestMetricsAsync(token),
            applyResult: (isSuccess, message) =>
            {
                row.IsMetricsTestSuccess = isSuccess;
                row.MetricsTestResultMessage = message;
            },
            formatResult: (res, checkedAt) =>
            {
                string details = string.Join(" / ", res.Results.Select(item =>
                    $"{item.Sink}: {(item.Succeeded ? "成功" : "失敗")} ({item.LatencyMs} ms) - {item.Message}"));
                string text = string.IsNullOrWhiteSpace(details)
                    ? $"{res.Summary} (確認時刻: {checkedAt})"
                    : $"{res.Summary} [{details}] (確認時刻: {checkedAt})";
                return (res.AllSucceeded, text);
            },
            ct);
    }

    /// <summary>
    /// [RunModuleHealthCheckAsync] モジュール疎通確認 API 呼び出しの排他制御・例外処理・結果反映を共通化します。
    /// </summary>
    private async Task RunModuleHealthCheckAsync<TResponse>(
        Func<bool> canRun,
        Action<bool> setGlobalTesting,
        Action<bool> setRowTesting,
        Func<CancellationToken, Task<TResponse?>> invokeApiAsync,
        Action<bool, string> applyResult,
        Func<TResponse, string, (bool IsSuccess, string Message)> formatResult,
        CancellationToken ct)
        where TResponse : class
    {
        if (!canRun() || IsModulesLoading || IsClamAvHealthTesting || IsLdapHealthTesting || IsLogForwarderHealthTesting || IsMetricsHealthTesting || IsModuleSaving)
        {
            return;
        }

        setGlobalTesting(true);
        setRowTesting(true);

        try
        {
            TResponse? res = await invokeApiAsync(ct);
            string checkedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");

            if (res is null)
            {
                string reason = string.IsNullOrWhiteSpace(_apiClient.LastErrorMessage)
                    ? "疎通確認に失敗しました。"
                    : _apiClient.LastErrorMessage!;
                applyResult(false, $"接続テストに失敗しました: {reason} (確認時刻: {checkedAt})");
                return;
            }

            (bool isSuccess, string message) = formatResult(res, checkedAt);
            applyResult(isSuccess, message);
        }
        catch (Exception ex)
        {
            applyResult(false, $"接続テストに失敗しました: {ex.Message}");
        }
        finally
        {
            setRowTesting(false);
            setGlobalTesting(false);
        }
    }
}
