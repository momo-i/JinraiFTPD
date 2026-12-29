// ============================================================================
// ファイル名 : MainWindowViewModel.IpBlocks.cs
// 機能概要   : SCR-040 セクション 9 自動 IP ブロック設定・ブロック中 IP 一覧・手動追加/解除の状態およびコマンド管理
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [IpBlockRowItem] Desktop 一覧テーブルへ表示するブロック中 IP 行の表示用レコードです。
/// </summary>
public sealed record IpBlockRowItem(
    string IpAddress,
    string BlockTypeDisplay,
    string TypeBadgeBackground,
    string TypeBadgeBorder,
    string TypeBadgeForeground,
    string Reason,
    string BlockedAtDisplay,
    string ExpiresAtDisplay,
    DateTimeOffset BlockedAtUtc,
    DateTimeOffset? ExpiresAtUtc);

public sealed partial class MainWindowViewModel
{
    private IReadOnlyList<DesktopIpBlockItem> _rawIpBlocks = [];

    [ObservableProperty] private bool _settingAutoIpBlockEnabled = true;
    [ObservableProperty] private int _settingAutoIpBlockMaxFailures = 5;
    [ObservableProperty] private int _settingAutoIpBlockWindowMinutes = 10;
    [ObservableProperty] private int _settingAutoIpBlockDurationMinutes = 30;
    [ObservableProperty] private bool _settingAutoIpBlockMonitorFtp = true;
    [ObservableProperty] private bool _settingAutoIpBlockMonitorManagement = true;
    [ObservableProperty] private string _settingAutoIpBlockWhitelistText = "127.0.0.1, ::1";
    [ObservableProperty] private bool _settingPasswordSprayProtectionEnabled = true;
    [ObservableProperty] private int _settingPasswordSprayUniqueUsersThreshold = 5;
    [ObservableProperty] private int _settingPasswordSprayWindowMinutes = 10;
    [ObservableProperty] private int _settingPasswordSprayDistributedThreshold = 20;

    [ObservableProperty] private string _manualBlockIpInput = string.Empty;
    [ObservableProperty] private string _manualBlockReasonInput = string.Empty;
    [ObservableProperty] private int _manualBlockDurationMinutes = 30;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIpBlockError))]
    private string _ipBlockErrorMessage = string.Empty;
    public bool HasIpBlockError => !string.IsNullOrWhiteSpace(IpBlockErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIpBlockFeedback))]
    private string _ipBlockFeedbackMessage = string.Empty;
    public bool HasIpBlockFeedback => !string.IsNullOrWhiteSpace(IpBlockFeedbackMessage);

    [ObservableProperty] private bool _isIpBlockClearConfirmVisible;
    [ObservableProperty] private bool _hasEmptyIpBlockList = true;

    public ObservableCollection<IpBlockRowItem> IpBlockRows { get; } = [];

    /// <summary>
    /// [LoadIpBlocksAsync] サーバーから現在ブロック中の IP 一覧を取得してテーブル表示を更新します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理タスク。</returns>
    [RelayCommand]
    public Task LoadIpBlocksAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IpBlockErrorMessage = string.Empty;
        IReadOnlyList<DesktopIpBlockItem>? items = await _apiClient.GetIpBlocksAsync(ct);
        if (items is null)
        {
            IpBlockErrorMessage = _apiClient.LastErrorMessage ?? "ブロック中の IP 一覧取得に失敗しました。";
            return;
        }

        _rawIpBlocks = items;
        RebuildIpBlockRows();
    });

    /// <summary>
    /// [AddManualIpBlockAsync] 手動ブロックフォームの入力内容で IP アドレスをブロック一覧へ追加します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理タスク。</returns>
    [RelayCommand]
    public Task AddManualIpBlockAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IpBlockErrorMessage = string.Empty;
        IpBlockFeedbackMessage = string.Empty;
        string ip = ManualBlockIpInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(ip))
        {
            IpBlockErrorMessage = "ブロック対象の IP アドレスを入力してください。";
            return;
        }

        string? msg = await _apiClient.AddManualIpBlockAsync(
            ip,
            string.IsNullOrWhiteSpace(ManualBlockReasonInput) ? null : ManualBlockReasonInput.Trim(),
            Math.Clamp(ManualBlockDurationMinutes, 0, 525_600),
            ct);
        if (msg is null)
        {
            IpBlockErrorMessage = _apiClient.LastErrorMessage ?? "手動ブロックの追加に失敗しました。";
            return;
        }

        ManualBlockIpInput = string.Empty;
        ManualBlockReasonInput = string.Empty;
        IpBlockFeedbackMessage = msg;
        OperationFeedback = msg;

        IReadOnlyList<DesktopIpBlockItem>? items = await _apiClient.GetIpBlocksAsync(ct);
        if (items is not null)
        {
            _rawIpBlocks = items;
            RebuildIpBlockRows();
        }
    });

    /// <summary>
    /// [UnblockIpAsync] 指定された IP アドレスのブロックを即時解除して一覧を再読込します。
    /// </summary>
    /// <param name="ipAddress">解除対象の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理タスク。</returns>
    [RelayCommand]
    public Task UnblockIpAsync(string? ipAddress, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return;
        }

        IpBlockErrorMessage = string.Empty;
        IpBlockFeedbackMessage = string.Empty;
        string? msg = await _apiClient.RemoveIpBlockAsync(ipAddress.Trim(), ct);
        if (msg is null)
        {
            IpBlockErrorMessage = _apiClient.LastErrorMessage ?? "IP ブロックの解除に失敗しました。";
            return;
        }

        IpBlockFeedbackMessage = msg;
        OperationFeedback = msg;

        IReadOnlyList<DesktopIpBlockItem>? items = await _apiClient.GetIpBlocksAsync(ct);
        if (items is not null)
        {
            _rawIpBlocks = items;
            RebuildIpBlockRows();
        }
    });

    /// <summary>
    /// [RequestClearAllIpBlocks] すべてのブロック IP 一括解除確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestClearAllIpBlocks()
    {
        IpBlockErrorMessage = string.Empty;
        IsIpBlockClearConfirmVisible = true;
    }

    /// <summary>
    /// [CancelClearAllIpBlocks] すべてのブロック IP 一括解除確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelClearAllIpBlocks()
    {
        IsIpBlockClearConfirmVisible = false;
    }

    /// <summary>
    /// [ConfirmClearAllIpBlocksAsync] 確認後に現在ブロック中の全 IP アドレスを一括解除します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理タスク。</returns>
    [RelayCommand]
    public Task ConfirmClearAllIpBlocksAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsIpBlockClearConfirmVisible = false;
        IpBlockErrorMessage = string.Empty;
        IpBlockFeedbackMessage = string.Empty;

        DesktopIpBlockClearResult? res = await _apiClient.ClearAllIpBlocksAsync(ct);
        if (res is null)
        {
            IpBlockErrorMessage = _apiClient.LastErrorMessage ?? "IP ブロックの一括解除に失敗しました。";
            return;
        }

        IpBlockFeedbackMessage = res.Message;
        OperationFeedback = res.Message;
        _rawIpBlocks = [];
        RebuildIpBlockRows();
    });

    private void ApplyIpBlockSettingsToUi(DesktopServerSettings d)
    {
        SettingAutoIpBlockEnabled = d.AutoIpBlockEnabled;
        SettingAutoIpBlockMaxFailures = Math.Clamp(d.AutoIpBlockMaxFailures, 1, 100);
        SettingAutoIpBlockWindowMinutes = Math.Clamp(d.AutoIpBlockWindowMinutes, 1, 1440);
        SettingAutoIpBlockDurationMinutes = Math.Clamp(d.AutoIpBlockDurationMinutes, 0, 525_600);
        SettingAutoIpBlockMonitorFtp = d.AutoIpBlockMonitorFtp;
        SettingAutoIpBlockMonitorManagement = d.AutoIpBlockMonitorManagement;
        IReadOnlyList<string> whitelist = d.AutoIpBlockWhitelist is { Count: > 0 }
            ? d.AutoIpBlockWhitelist
            : IpAddressCidrHelper.DefaultWhitelist;
        SettingAutoIpBlockWhitelistText = string.Join(", ", whitelist);
        SettingPasswordSprayProtectionEnabled = d.PasswordSprayProtectionEnabled;
        SettingPasswordSprayUniqueUsersThreshold = Math.Clamp(d.PasswordSprayUniqueUsersThreshold, 2, 100);
        SettingPasswordSprayWindowMinutes = Math.Clamp(d.PasswordSprayWindowMinutes, 1, 1440);
        SettingPasswordSprayDistributedThreshold = Math.Clamp(d.PasswordSprayDistributedThreshold, 5, 1000);
    }

    private DesktopServerSettings AttachIpBlockSettings(DesktopServerSettings baseSettings) => baseSettings with
    {
        AutoIpBlockEnabled = SettingAutoIpBlockEnabled,
        AutoIpBlockMaxFailures = Math.Clamp(SettingAutoIpBlockMaxFailures, 1, 100),
        AutoIpBlockWindowMinutes = Math.Clamp(SettingAutoIpBlockWindowMinutes, 1, 1440),
        AutoIpBlockDurationMinutes = Math.Clamp(SettingAutoIpBlockDurationMinutes, 0, 525_600),
        AutoIpBlockMonitorFtp = SettingAutoIpBlockMonitorFtp,
        AutoIpBlockMonitorManagement = SettingAutoIpBlockMonitorManagement,
        AutoIpBlockWhitelist = IpAddressCidrHelper.ParseWhitelistEntries(SettingAutoIpBlockWhitelistText),
        PasswordSprayProtectionEnabled = SettingPasswordSprayProtectionEnabled,
        PasswordSprayUniqueUsersThreshold = Math.Clamp(SettingPasswordSprayUniqueUsersThreshold, 2, 100),
        PasswordSprayWindowMinutes = Math.Clamp(SettingPasswordSprayWindowMinutes, 1, 1440),
        PasswordSprayDistributedThreshold = Math.Clamp(SettingPasswordSprayDistributedThreshold, 5, 1000),
    };

    private void RefreshIpBlockTimestamps() => RebuildIpBlockRows();

    private void RebuildIpBlockRows()
    {
        IpBlockRows.Clear();
        foreach (DesktopIpBlockItem item in _rawIpBlocks)
        {
            bool isManual = string.Equals(item.BlockType, IpBlockTypes.Manual, StringComparison.OrdinalIgnoreCase);
            IpBlockRows.Add(new IpBlockRowItem(
                IpAddress: item.IpAddress,
                BlockTypeDisplay: isManual ? "手動" : "自動",
                TypeBadgeBackground: isManual ? "#451A03" : "#450A0A",
                TypeBadgeBorder: isManual ? "#F59E0B" : "#EF4444",
                TypeBadgeForeground: isManual ? "#FDE68A" : "#FECACA",
                Reason: string.IsNullOrWhiteSpace(item.Reason) ? "-" : item.Reason,
                BlockedAtDisplay: FormatUiDateTime(item.BlockedAtUtc, "yyyy/MM/dd HH:mm:ss"),
                ExpiresAtDisplay: item.ExpiresAtUtc is { } exp ? FormatUiDateTime(exp, "yyyy/MM/dd HH:mm:ss") : "無期限",
                BlockedAtUtc: item.BlockedAtUtc,
                ExpiresAtUtc: item.ExpiresAtUtc));
        }

        HasEmptyIpBlockList = IpBlockRows.Count == 0;
    }
}

