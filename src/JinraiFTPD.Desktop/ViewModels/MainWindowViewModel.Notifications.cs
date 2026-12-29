// ============================================================================
// ファイル名 : MainWindowViewModel.Notifications.cs
// 機能概要   : SCR-040 イベント通知設定(Webhook / SMTP メール)およびサイドバーのサーバー設定サブメニュー展開・ジャンプ状態管理
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [SettingsSectionNavItem] サイドバーの SCR-040 サブメニューに表示するセクション項目と選択状態を表します。
/// </summary>
public sealed partial class SettingsSectionNavItem : ObservableObject
{
    public string SectionId { get; }
    public string Title { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowBackground))]
    [NotifyPropertyChangedFor(nameof(RowForeground))]
    private bool _isActive;

    /// <summary>
    /// [SettingsSectionNavItem] セクション ID と表示タイトルでインスタンスを初期化します。
    /// </summary>
    /// <param name="sectionId">ジャンプ先セクション識別子。</param>
    /// <param name="title">サイドバーに表示する見出し。</param>
    public SettingsSectionNavItem(string sectionId, string title)
    {
        SectionId = sectionId;
        Title = title;
    }

    public string RowBackground => IsActive ? "#0369A1" : "#1E293B";
    public string RowForeground => IsActive ? "#F8FAFC" : "#CBD5E1";
}

/// <summary>
/// [NotificationSelectChoice] Webhook 種別 / SMTP 暗号化方式ドロップダウン用の API 値と表示ラベル対です。
/// </summary>
/// <param name="Value">API 送信値。</param>
/// <param name="Label">UI 表示名。</param>
public sealed record NotificationSelectChoice(string Value, string Label);

public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// SCR-040 内の指定セクションへスムーズスクロールする UI コールバックです。
    /// </summary>
    public Action<string>? ScrollToSettingsSection { get; set; }

    public IReadOnlyList<SettingsSectionNavItem> SettingsSectionItems { get; } =
    [
        new("scr040-sec-1", "1. 基本ネットワーク・TLS"),
        new("scr040-sec-2", "2. 接続制限・プロトコル"),
        new("scr040-sec-3", "3. クォータ & マルチ IP"),
        new("scr040-sec-4", "4. ログ出力・ローテーション"),
        new("scr040-sec-5", "5. 管理画面待受・許可リスト"),
        new("scr040-sec-6", "6. アカウントロック & 多重ログイン"),
        new("scr040-sec-7", "7. 表示タイムゾーン"),
        new("scr040-sec-8", "8. イベント通知(Webhook / メール)"),
        new("scr040-sec-9", "9. 自動 IP ブロック"),
        new("scr040-sec-10", "10. ログローテーション設定"),
        new("scr040-sec-11", "11. セキュア共有リンク設定"),
        new("scr040-sec-12", "12. 祝日カレンダー設定"),
    ];

    public ObservableCollection<NotificationSelectChoice> WebhookTypeOptions { get; } =
    [
        new(NotificationWebhookTypes.Discord, "Discord"),
        new(NotificationWebhookTypes.Slack, "Slack"),
        new(NotificationWebhookTypes.GenericJson, "汎用 JSON"),
    ];

    public ObservableCollection<NotificationSelectChoice> SmtpSecurityOptions { get; } =
    [
        new(NotificationSmtpSecurityModes.StartTls, "STARTTLS"),
        new(NotificationSmtpSecurityModes.SslTls, "SSL/TLS(SMTPS)"),
        new(NotificationSmtpSecurityModes.None, "なし"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SettingsSubmenuChevron))]
    private bool _isSettingsSubmenuExpanded;

    public string SettingsSubmenuChevron => IsSettingsSubmenuExpanded ? "▾" : "▸";

    [ObservableProperty] private string _activeSettingsSectionId = "scr040-sec-1";

    [ObservableProperty] private bool _settingNotifyTlsAutoRenewFailure = true;
    [ObservableProperty] private bool _settingNotifyTlsCertExpiring = true;
    [ObservableProperty] private bool _settingNotifyLoginBruteForce = true;
    [ObservableProperty] private bool _settingNotifyServerLifecycle;
    [ObservableProperty] private bool _settingNotifyStorageWarning = true;
    [ObservableProperty] private bool _settingNotifyClusterSyncFailed = true;
    [ObservableProperty] private int _settingNotificationCooldownSeconds = 300;

    [ObservableProperty] private bool _settingWebhookEnabled;
    [ObservableProperty] private NotificationSelectChoice? _selectedWebhookTypeOption;
    [ObservableProperty] private string _settingWebhookUrl = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebhookTestFeedback))]
    [NotifyPropertyChangedFor(nameof(WebhookTestBackground))]
    [NotifyPropertyChangedFor(nameof(WebhookTestBorderBrush))]
    [NotifyPropertyChangedFor(nameof(WebhookTestForeground))]
    private string _webhookTestFeedback = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WebhookTestBackground))]
    [NotifyPropertyChangedFor(nameof(WebhookTestBorderBrush))]
    [NotifyPropertyChangedFor(nameof(WebhookTestForeground))]
    private bool _isWebhookTestError;

    [ObservableProperty] private bool _isTestingWebhook;
    public bool HasWebhookTestFeedback => !string.IsNullOrWhiteSpace(WebhookTestFeedback);
    public string WebhookTestBackground => IsWebhookTestError ? "#450A0A" : "#052E16";
    public string WebhookTestBorderBrush => IsWebhookTestError ? "#EF4444" : "#22C55E";
    public string WebhookTestForeground => IsWebhookTestError ? "#FECACA" : "#86EFAC";

    [ObservableProperty] private bool _settingEmailEnabled;
    [ObservableProperty] private string _settingSmtpHost = string.Empty;
    [ObservableProperty] private int _settingSmtpPort = 587;
    [ObservableProperty] private NotificationSelectChoice? _selectedSmtpSecurityOption;
    [ObservableProperty] private string _settingSmtpUsername = string.Empty;
    [ObservableProperty] private string _settingSmtpPasswordInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SmtpPasswordStatusText))]
    private bool _isSmtpPasswordConfigured;

    public string SmtpPasswordStatusText => IsSmtpPasswordConfigured
        ? "[設定済み - 空欄のまま保存すると既存パスワードを維持]"
        : "[未設定]";

    [ObservableProperty] private string _settingEmailFrom = string.Empty;
    [ObservableProperty] private string _settingEmailTo = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEmailTestFeedback))]
    [NotifyPropertyChangedFor(nameof(EmailTestBackground))]
    [NotifyPropertyChangedFor(nameof(EmailTestBorderBrush))]
    [NotifyPropertyChangedFor(nameof(EmailTestForeground))]
    private string _emailTestFeedback = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmailTestBackground))]
    [NotifyPropertyChangedFor(nameof(EmailTestBorderBrush))]
    [NotifyPropertyChangedFor(nameof(EmailTestForeground))]
    private bool _isEmailTestError;

    [ObservableProperty] private bool _isTestingEmail;
    public bool HasEmailTestFeedback => !string.IsNullOrWhiteSpace(EmailTestFeedback);
    public string EmailTestBackground => IsEmailTestError ? "#450A0A" : "#052E16";
    public string EmailTestBorderBrush => IsEmailTestError ? "#EF4444" : "#22C55E";
    public string EmailTestForeground => IsEmailTestError ? "#FECACA" : "#86EFAC";

    /// <summary>
    /// [ToggleSettingsSubmenu] サイドバー内の SCR-040 サブメニュー展開状態をトグルします。
    /// </summary>
    [RelayCommand]
    public void ToggleSettingsSubmenu()
    {
        IsSettingsSubmenuExpanded = !IsSettingsSubmenuExpanded;
        if (IsSettingsSubmenuExpanded)
        {
            HighlightSettingsSection(ActiveSettingsSectionId);
        }
    }

    /// <summary>
    /// [JumpToSettingsSection] SCR-040 が非表示なら遷移したうえで指定セクションへスクロールジャンプします。
    /// </summary>
    /// <param name="sectionId">ジャンプ先セクション ID。</param>
    [RelayCommand]
    public void JumpToSettingsSection(string? sectionId)
    {
        if (string.IsNullOrWhiteSpace(sectionId) || IsConnectionLost)
        {
            return;
        }

        if (!string.Equals(ActiveScreenId, "SCR-040", StringComparison.Ordinal))
        {
            ScreenNavigationItem? settingsNav = NavigationItems.FirstOrDefault(n => n.ScreenId == "SCR-040")
                ?? new ScreenNavigationItem("SCR-040", "サーバー設定");
            NavigateTo(settingsNav);
        }

        IsSettingsSubmenuExpanded = true;
        HighlightSettingsSection(sectionId);
        ScrollToSettingsSection?.Invoke(sectionId);
    }

    /// <summary>
    /// [UpdateActiveSettingsSectionFromScroll] スクロール位置変化に応じて現在表示中のセクションハイライトを更新します。
    /// </summary>
    /// <param name="sectionId">現在表示中のセクション ID。</param>
    public void UpdateActiveSettingsSectionFromScroll(string sectionId)
    {
        if (!string.Equals(ActiveSettingsSectionId, sectionId, StringComparison.Ordinal))
        {
            HighlightSettingsSection(sectionId);
        }
    }

    /// <summary>
    /// [TestWebhookNotificationAsync] 現在入力中の Webhook 設定でテスト送信を実行します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task TestWebhookNotificationAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsTestingWebhook = true;
        WebhookTestFeedback = string.Empty;
        IsWebhookTestError = false;
        try
        {
            string whType = SelectedWebhookTypeOption?.Value ?? NotificationWebhookTypes.Discord;
            DesktopNotificationTestResult res = await _apiClient.TestWebhookNotificationAsync(
                whType,
                SettingWebhookUrl?.Trim() ?? string.Empty,
                ct);
            IsWebhookTestError = !res.Success;
            WebhookTestFeedback = res.Message;
            OperationFeedback = res.Message;
        }
        finally
        {
            IsTestingWebhook = false;
        }
    });

    /// <summary>
    /// [TestEmailNotificationAsync] 現在入力中の SMTP 設定でテストメール送信を実行します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task TestEmailNotificationAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsTestingEmail = true;
        EmailTestFeedback = string.Empty;
        IsEmailTestError = false;
        try
        {
            string sec = SelectedSmtpSecurityOption?.Value ?? NotificationSmtpSecurityModes.StartTls;
            DesktopNotificationTestResult res = await _apiClient.TestEmailNotificationAsync(
                SettingSmtpHost?.Trim() ?? string.Empty,
                SettingSmtpPort > 0 ? SettingSmtpPort : 587,
                sec,
                SettingSmtpUsername,
                string.IsNullOrEmpty(SettingSmtpPasswordInput) ? null : SettingSmtpPasswordInput,
                SettingEmailFrom?.Trim() ?? string.Empty,
                SettingEmailTo?.Trim() ?? string.Empty,
                ct);
            IsEmailTestError = !res.Success;
            EmailTestFeedback = res.Message;
            OperationFeedback = res.Message;
        }
        finally
        {
            IsTestingEmail = false;
        }
    });

    private void OnNavigatedForSettingsSubmenu(string previousScreenId, string nextScreenId)
    {
        if (string.Equals(nextScreenId, "SCR-040", StringComparison.Ordinal))
        {
            IsSettingsSubmenuExpanded = !string.Equals(previousScreenId, "SCR-040", StringComparison.Ordinal) || !IsSettingsSubmenuExpanded;
            HighlightSettingsSection(ActiveSettingsSectionId);
        }
        else
        {
            IsSettingsSubmenuExpanded = false;
        }
    }

    private void ResetSettingsSubmenuState()
    {
        IsSettingsSubmenuExpanded = false;
        HighlightSettingsSection("scr040-sec-1");
    }

    private void HighlightSettingsSection(string sectionId)
    {
        ActiveSettingsSectionId = string.IsNullOrWhiteSpace(sectionId) ? "scr040-sec-1" : sectionId;
        foreach (SettingsSectionNavItem item in SettingsSectionItems)
        {
            item.IsActive = string.Equals(item.SectionId, ActiveSettingsSectionId, StringComparison.Ordinal);
        }
    }

    private void ApplyNotificationSettingsToUi(DesktopServerSettings d)
    {
        SettingNotifyTlsAutoRenewFailure = d.NotifyOnTlsAutoRenewFailure;
        SettingNotifyTlsCertExpiring = d.NotifyOnTlsCertExpiring;
        SettingNotifyLoginBruteForce = d.NotifyOnLoginBruteForce;
        SettingNotifyServerLifecycle = d.NotifyOnServerLifecycle;
        SettingNotifyStorageWarning = d.NotifyOnStorageWarning;
        SettingNotifyClusterSyncFailed = d.NotifyOnClusterSyncFailed;
        SettingNotificationCooldownSeconds = Math.Clamp(d.NotificationCooldownSeconds, 0, 86_400);
        SettingWebhookEnabled = d.NotificationWebhookEnabled;
        SelectedWebhookTypeOption = WebhookTypeOptions.FirstOrDefault(
            o => string.Equals(o.Value, d.NotificationWebhookType, StringComparison.OrdinalIgnoreCase)) ?? WebhookTypeOptions[0];
        SettingWebhookUrl = d.NotificationWebhookUrl ?? string.Empty;
        SettingEmailEnabled = d.NotificationEmailEnabled;
        SettingSmtpHost = d.NotificationSmtpHost ?? string.Empty;
        SettingSmtpPort = d.NotificationSmtpPort > 0 ? d.NotificationSmtpPort : 587;
        SelectedSmtpSecurityOption = SmtpSecurityOptions.FirstOrDefault(
            o => string.Equals(o.Value, d.NotificationSmtpSecurity, StringComparison.OrdinalIgnoreCase)) ?? SmtpSecurityOptions[0];
        SettingSmtpUsername = d.NotificationSmtpUsername ?? string.Empty;
        SettingSmtpPasswordInput = string.Empty;
        IsSmtpPasswordConfigured = d.NotificationSmtpPasswordConfigured;
        SettingEmailFrom = d.NotificationEmailFrom ?? string.Empty;
        SettingEmailTo = d.NotificationEmailTo ?? string.Empty;
        WebhookTestFeedback = string.Empty;
        IsWebhookTestError = false;
        EmailTestFeedback = string.Empty;
        IsEmailTestError = false;
    }

    private DesktopServerSettings AttachNotificationSettings(DesktopServerSettings baseSettings) => baseSettings with
    {
        NotifyOnTlsAutoRenewFailure = SettingNotifyTlsAutoRenewFailure,
        NotifyOnTlsCertExpiring = SettingNotifyTlsCertExpiring,
        NotifyOnLoginBruteForce = SettingNotifyLoginBruteForce,
        NotifyOnServerLifecycle = SettingNotifyServerLifecycle,
        NotifyOnStorageWarning = SettingNotifyStorageWarning,
        NotifyOnClusterSyncFailed = SettingNotifyClusterSyncFailed,
        NotificationCooldownSeconds = Math.Clamp(SettingNotificationCooldownSeconds, 0, 86_400),
        NotificationWebhookEnabled = SettingWebhookEnabled,
        NotificationWebhookType = SelectedWebhookTypeOption?.Value ?? NotificationWebhookTypes.Discord,
        NotificationWebhookUrl = string.IsNullOrWhiteSpace(SettingWebhookUrl) ? null : SettingWebhookUrl.Trim(),
        NotificationEmailEnabled = SettingEmailEnabled,
        NotificationSmtpHost = string.IsNullOrWhiteSpace(SettingSmtpHost) ? null : SettingSmtpHost.Trim(),
        NotificationSmtpPort = SettingSmtpPort is >= 1 and <= 65_535 ? SettingSmtpPort : 587,
        NotificationSmtpSecurity = SelectedSmtpSecurityOption?.Value ?? NotificationSmtpSecurityModes.StartTls,
        NotificationSmtpUsername = string.IsNullOrWhiteSpace(SettingSmtpUsername) ? null : SettingSmtpUsername.Trim(),
        NotificationSmtpPassword = string.IsNullOrEmpty(SettingSmtpPasswordInput) ? null : SettingSmtpPasswordInput,
        NotificationEmailFrom = string.IsNullOrWhiteSpace(SettingEmailFrom) ? null : SettingEmailFrom.Trim(),
        NotificationEmailTo = string.IsNullOrWhiteSpace(SettingEmailTo) ? null : SettingEmailTo.Trim(),
    };
}

