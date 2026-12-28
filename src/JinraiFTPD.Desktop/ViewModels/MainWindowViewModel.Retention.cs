// ============================================================================
// ファイル名 : MainWindowViewModel.Retention.cs
// 機能概要   : SCR-032 VFS ファイル保持ポリシー（自動アーカイブ・手動削除専用・Dry-Run・履歴）の ViewModel ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-28
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// VFS ファイル保持ポリシー管理（SCR-032 下段）ViewModel ロジック。
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>保持ポリシー一覧行表示用レコードです。</summary>
    public sealed record DesktopRetentionPolicyRow(
        DesktopVfsRetentionPolicy Policy,
        string ActionBadgeText,
        string ActionBadgeBackground,
        string ActionBadgeBorder,
        string ActionBadgeForeground,
        string ScheduleDisplay,
        string RetentionDaysDisplay,
        bool IsDeleteAction);

    /// <summary>Dry-Run プレビュー行表示用レコードです。</summary>
    public sealed record DesktopRetentionPreviewRow(
        string RelativePath,
        string SizeDisplay,
        string TimestampDisplay,
        string PlannedAction);

    /// <summary>保持ポリシー実行履歴行表示用レコードです。</summary>
    public sealed record DesktopRetentionHistoryRow(
        string StartedAtDisplay,
        string PolicyName,
        string Action,
        string Trigger,
        string Status,
        string SummaryDisplay,
        string Message);

    public IReadOnlyList<string> RetentionActionOptions { get; } =
    [
        VfsRetentionActions.ArchiveZip,
        VfsRetentionActions.ArchiveMove,
        VfsRetentionActions.Delete,
    ];

    public IReadOnlyList<string> RetentionAgeBasisOptions { get; } =
    [
        VfsRetentionAgeBases.LastWriteTimeUtc,
        VfsRetentionAgeBases.CreationTimeUtc,
    ];

    public ObservableCollection<DesktopRetentionPolicyRow> RetentionPolicyRows { get; } = [];
    public ObservableCollection<DesktopVfsRetentionMountCandidate> RetentionMountCandidates { get; } = [];
    public ObservableCollection<DesktopRetentionPreviewRow> RetentionPreviewRows { get; } = [];
    public ObservableCollection<DesktopRetentionHistoryRow> RetentionHistoryRows { get; } = [];

    [ObservableProperty]
    private bool _isRetentionBusy;

    [ObservableProperty]
    private bool _retentionSchedulerEnabled;

    [ObservableProperty]
    private int _retentionCheckIntervalMinutes = VfsRetentionSchedulerSettings.DefaultIntervalMinutes;

    [ObservableProperty]
    private int _retentionMaxFilesPerRun = VfsRetentionSchedulerSettings.DefaultMaxFilesPerRun;

    [ObservableProperty]
    private string _retentionFeedbackMessage = string.Empty;

    [ObservableProperty]
    private string _retentionErrorMessage = string.Empty;

    [ObservableProperty]
    private string _retentionEditingPolicyId = string.Empty;

    [ObservableProperty]
    private string _retentionFormTitle = "保持ポリシーの新規作成";

    [ObservableProperty]
    private string _retentionSaveButtonText = "ポリシーを作成";

    [ObservableProperty]
    private string _retentionNameInput = string.Empty;

    [ObservableProperty]
    private string _retentionTargetVirtualPathInput = "/";

    [ObservableProperty]
    private DesktopVfsRetentionMountCandidate? _selectedRetentionMountCandidate;

    [ObservableProperty]
    private int _retentionDaysInput = 30;

    [ObservableProperty]
    private string _retentionAgeBasisInput = VfsRetentionAgeBases.LastWriteTimeUtc;

    [ObservableProperty]
    private string _retentionActionInput = VfsRetentionActions.ArchiveZip;

    [ObservableProperty]
    private string _retentionArchiveDestinationInput = string.Empty;

    [ObservableProperty]
    private string _retentionFilePatternInput = "*";

    [ObservableProperty]
    private string _retentionExcludePatternsInput = string.Empty;

    [ObservableProperty]
    private bool _retentionIncludeSubdirectoriesInput = true;

    [ObservableProperty]
    private bool _retentionDeleteEmptyDirectoriesInput;

    [ObservableProperty]
    private bool _retentionEnabledInput;

    [ObservableProperty]
    private DesktopRetentionPolicyRow? _pendingDeleteRunPolicyRow;

    [ObservableProperty]
    private bool _confirmManualDeleteChecked;

    [ObservableProperty]
    private bool _hasRetentionPreview;

    [ObservableProperty]
    private string _retentionPreviewTitle = string.Empty;

    [ObservableProperty]
    private string _retentionPreviewSummary = string.Empty;

    public bool IsRetentionEditing => !string.IsNullOrEmpty(RetentionEditingPolicyId);
    public bool IsRetentionDeleteSelected => string.Equals(RetentionActionInput, VfsRetentionActions.Delete, StringComparison.Ordinal);
    public bool IsRetentionArchiveSelected => !IsRetentionDeleteSelected;
    public bool HasPendingDeleteRunPolicy => PendingDeleteRunPolicyRow is not null;
    public bool CanExecuteConfirmedManualDelete => HasPendingDeleteRunPolicy && ConfirmManualDeleteChecked && CanAdminister && !IsRetentionBusy;
    public bool IsRetentionPoliciesEmpty => RetentionPolicyRows.Count == 0;
    public bool IsRetentionHistoryEmpty => RetentionHistoryRows.Count == 0;

    partial void OnRetentionEditingPolicyIdChanged(string value)
    {
        OnPropertyChanged(nameof(IsRetentionEditing));
    }

    partial void OnRetentionActionInputChanged(string value)
    {
        OnPropertyChanged(nameof(IsRetentionDeleteSelected));
        OnPropertyChanged(nameof(IsRetentionArchiveSelected));
    }

    partial void OnSelectedRetentionMountCandidateChanged(DesktopVfsRetentionMountCandidate? value)
    {
        if (value is not null && !string.IsNullOrWhiteSpace(value.VirtualPath))
        {
            RetentionTargetVirtualPathInput = value.VirtualPath;
        }
    }

    partial void OnPendingDeleteRunPolicyRowChanged(DesktopRetentionPolicyRow? value)
    {
        OnPropertyChanged(nameof(HasPendingDeleteRunPolicy));
        OnPropertyChanged(nameof(CanExecuteConfirmedManualDelete));
    }

    partial void OnConfirmManualDeleteCheckedChanged(bool value)
    {
        OnPropertyChanged(nameof(CanExecuteConfirmedManualDelete));
    }

    partial void OnIsRetentionBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanExecuteConfirmedManualDelete));
    }

    /// <summary>[LoadRetentionDataAsync] スケジュール設定・ポリシー一覧・マウント候補・履歴を取得します。</summary>
    [RelayCommand]
    public async Task LoadRetentionDataAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated) return;

        DesktopVfsRetentionSettings? st = await _apiClient.GetRetentionSettingsAsync(ct);
        if (st is not null)
        {
            RetentionSchedulerEnabled = st.SchedulerEnabled;
            RetentionCheckIntervalMinutes = st.CheckIntervalMinutes;
            RetentionMaxFilesPerRun = st.MaxFilesPerRun;
        }
        else if (string.IsNullOrEmpty(RetentionErrorMessage))
        {
            RetentionErrorMessage = _apiClient.LastErrorMessage ?? "保持ポリシースケジュール設定の取得に失敗しました。";
        }

        DesktopVfsRetentionPoliciesResponse? polResp = await _apiClient.GetRetentionPoliciesAsync(ct);
        if (polResp is not null)
        {
            RetentionMountCandidates.Clear();
            foreach (DesktopVfsRetentionMountCandidate m in polResp.MountCandidates)
            {
                RetentionMountCandidates.Add(m);
            }

            RetentionPolicyRows.Clear();
            foreach (DesktopVfsRetentionPolicy p in polResp.Policies)
            {
                RetentionPolicyRows.Add(ToPolicyRow(p));
            }
            OnPropertyChanged(nameof(IsRetentionPoliciesEmpty));
        }
        else if (string.IsNullOrEmpty(RetentionErrorMessage))
        {
            RetentionErrorMessage = _apiClient.LastErrorMessage ?? "保持ポリシー一覧の取得に失敗しました。";
        }

        List<DesktopVfsRetentionRunResult>? hist = await _apiClient.GetRetentionHistoryAsync(50, ct);
        if (hist is not null)
        {
            RetentionHistoryRows.Clear();
            foreach (DesktopVfsRetentionRunResult r in hist)
            {
                RetentionHistoryRows.Add(new DesktopRetentionHistoryRow(
                    FormatUiDateTime(r.StartedAtUtc, "yyyy/MM/dd HH:mm:ss"),
                    r.PolicyName,
                    r.Action,
                    r.Trigger,
                    r.Status,
                    $"{r.ProcessedCount} 件 / {FormatBytes(r.ReclaimedBytes)}",
                    r.SummaryMessage));
            }
            OnPropertyChanged(nameof(IsRetentionHistoryEmpty));
        }
        else if (string.IsNullOrEmpty(RetentionErrorMessage))
        {
            RetentionErrorMessage = _apiClient.LastErrorMessage ?? "保持ポリシー実行履歴の取得に失敗しました。";
        }
    }

    /// <summary>[SaveRetentionSettingsAsync] 定期アーカイブスケジュール設定を保存します。</summary>
    [RelayCommand]
    public async Task SaveRetentionSettingsAsync()
    {
        if (IsRetentionBusy || !CanAdminister) return;
        IsRetentionBusy = true;
        RetentionErrorMessage = string.Empty;
        RetentionFeedbackMessage = string.Empty;
        try
        {
            DesktopVfsRetentionSettings? saved = await _apiClient.SaveRetentionSettingsAsync(
                new DesktopVfsRetentionSettings(
                    RetentionSchedulerEnabled,
                    RetentionCheckIntervalMinutes,
                    RetentionMaxFilesPerRun));
            if (saved is null)
            {
                RetentionErrorMessage = _apiClient.LastErrorMessage ?? "スケジュール設定の保存に失敗しました。";
                return;
            }

            RetentionSchedulerEnabled = saved.SchedulerEnabled;
            RetentionCheckIntervalMinutes = saved.CheckIntervalMinutes;
            RetentionMaxFilesPerRun = saved.MaxFilesPerRun;
            RetentionFeedbackMessage = saved.SchedulerEnabled
                ? $"定期アーカイブ設定を保存しました。{saved.CheckIntervalMinutes} 分間隔・上限 {saved.MaxFilesPerRun} 件で実行されます。削除ポリシーは常に手動のみです。"
                : "定期アーカイブ設定を無効として保存しました。";
        }
        finally
        {
            IsRetentionBusy = false;
        }
    }

    /// <summary>[SaveRetentionPolicyAsync] 保持ポリシーを新規作成または更新します。</summary>
    [RelayCommand]
    public async Task SaveRetentionPolicyAsync()
    {
        if (IsRetentionBusy || !CanAdminister) return;
        IsRetentionBusy = true;
        RetentionErrorMessage = string.Empty;
        RetentionFeedbackMessage = string.Empty;
        try
        {
            var req = new DesktopVfsRetentionPolicyUpsertRequest(
                RetentionNameInput.Trim(),
                RetentionEnabledInput,
                RetentionTargetVirtualPathInput.Trim(),
                RetentionIncludeSubdirectoriesInput,
                string.IsNullOrWhiteSpace(RetentionFilePatternInput) ? "*" : RetentionFilePatternInput.Trim(),
                RetentionExcludePatternsInput.Trim(),
                RetentionAgeBasisInput,
                RetentionDaysInput,
                RetentionActionInput,
                string.IsNullOrWhiteSpace(RetentionArchiveDestinationInput) ? null : RetentionArchiveDestinationInput.Trim(),
                RetentionDeleteEmptyDirectoriesInput);

            bool isEdit = IsRetentionEditing;
            DesktopVfsRetentionPolicy? saved = isEdit
                ? await _apiClient.UpdateRetentionPolicyAsync(RetentionEditingPolicyId, req)
                : await _apiClient.CreateRetentionPolicyAsync(req);

            if (saved is null)
            {
                RetentionErrorMessage = _apiClient.LastErrorMessage ?? "保持ポリシーの保存に失敗しました。";
                return;
            }

            RetentionFeedbackMessage = isEdit ? "保持ポリシーを更新しました。" : "保持ポリシーを作成しました。";
            ResetRetentionForm();
            await LoadRetentionDataAsync();
        }
        finally
        {
            IsRetentionBusy = false;
        }
    }

    /// <summary>[EditRetentionPolicy] 選択されたポリシーを編集フォームへ読み込みます。</summary>
    [RelayCommand]
    public void EditRetentionPolicy(DesktopRetentionPolicyRow? row)
    {
        if (row is null) return;
        DesktopVfsRetentionPolicy p = row.Policy;
        RetentionEditingPolicyId = p.Id;
        RetentionFormTitle = $"保持ポリシーを編集: {p.Name}";
        RetentionSaveButtonText = "変更を保存";
        RetentionNameInput = p.Name;
        RetentionTargetVirtualPathInput = p.TargetVirtualPath;
        RetentionDaysInput = p.RetentionDays;
        RetentionAgeBasisInput = p.AgeBasis;
        RetentionActionInput = p.Action;
        RetentionArchiveDestinationInput = p.ArchiveDestinationPath ?? string.Empty;
        RetentionFilePatternInput = p.FilePattern;
        RetentionExcludePatternsInput = p.ExcludePatterns;
        RetentionIncludeSubdirectoriesInput = p.IncludeSubdirectories;
        RetentionDeleteEmptyDirectoriesInput = p.DeleteEmptyDirectories;
        RetentionEnabledInput = p.Enabled;
    }

    /// <summary>[ResetRetentionForm] 編集フォームを新規作成状態へ戻します。</summary>
    [RelayCommand]
    public void ResetRetentionForm()
    {
        RetentionEditingPolicyId = string.Empty;
        RetentionFormTitle = "保持ポリシーの新規作成";
        RetentionSaveButtonText = "ポリシーを作成";
        RetentionNameInput = string.Empty;
        RetentionTargetVirtualPathInput = "/";
        RetentionDaysInput = 30;
        RetentionAgeBasisInput = VfsRetentionAgeBases.LastWriteTimeUtc;
        RetentionActionInput = VfsRetentionActions.ArchiveZip;
        RetentionArchiveDestinationInput = string.Empty;
        RetentionFilePatternInput = "*";
        RetentionExcludePatternsInput = string.Empty;
        RetentionIncludeSubdirectoriesInput = true;
        RetentionDeleteEmptyDirectoriesInput = false;
        RetentionEnabledInput = false;
    }

    /// <summary>[DeleteRetentionPolicyAsync] 指定ポリシー定義を DB から削除します。</summary>
    [RelayCommand]
    public async Task DeleteRetentionPolicyAsync(DesktopRetentionPolicyRow? row)
    {
        if (row is null || IsRetentionBusy || !CanAdminister) return;
        IsRetentionBusy = true;
        RetentionErrorMessage = string.Empty;
        RetentionFeedbackMessage = string.Empty;
        try
        {
            bool ok = await _apiClient.DeleteRetentionPolicyAsync(row.Policy.Id);
            if (!ok)
            {
                RetentionErrorMessage = _apiClient.LastErrorMessage ?? "保持ポリシーの削除に失敗しました。";
                return;
            }

            if (RetentionEditingPolicyId == row.Policy.Id) ResetRetentionForm();
            RetentionFeedbackMessage = $"保持ポリシー「{row.Policy.Name}」を削除しました。";
            await LoadRetentionDataAsync();
        }
        finally
        {
            IsRetentionBusy = false;
        }
    }

    /// <summary>[DryRunRetentionPolicyAsync] 指定ポリシーの Dry-Run プレビューを実行します。</summary>
    [RelayCommand]
    public async Task DryRunRetentionPolicyAsync(DesktopRetentionPolicyRow? row)
    {
        if (row is null || IsRetentionBusy) return;
        IsRetentionBusy = true;
        RetentionErrorMessage = string.Empty;
        RetentionFeedbackMessage = string.Empty;
        try
        {
            DesktopVfsRetentionRunResult? res = await _apiClient.DryRunRetentionPolicyAsync(row.Policy.Id);
            if (res is null)
            {
                RetentionErrorMessage = _apiClient.LastErrorMessage ?? "テスト実行 (Dry-Run) に失敗しました。";
                return;
            }

            ApplyRetentionPreview(res);
            RetentionFeedbackMessage = res.SummaryMessage;
        }
        finally
        {
            IsRetentionBusy = false;
        }
    }

    /// <summary>[RequestManualRunRetentionPolicyAsync] 手動実行を開始します。Delete の場合は確認パネルを開きます。</summary>
    [RelayCommand]
    public async Task RequestManualRunRetentionPolicyAsync(DesktopRetentionPolicyRow? row)
    {
        if (row is null || IsRetentionBusy || !CanAdminister) return;
        if (row.IsDeleteAction)
        {
            PendingDeleteRunPolicyRow = row;
            ConfirmManualDeleteChecked = false;
            return;
        }

        await ExecuteRetentionPolicyCoreAsync(row.Policy.Id, confirmDelete: false);
    }

    /// <summary>[ConfirmManualDeleteRunAsync] 明示承認後に confirmDelete=true で手動削除を実行します。</summary>
    [RelayCommand]
    public async Task ConfirmManualDeleteRunAsync()
    {
        DesktopRetentionPolicyRow? target = PendingDeleteRunPolicyRow;
        if (target is null || !ConfirmManualDeleteChecked || !CanAdminister || IsRetentionBusy) return;
        PendingDeleteRunPolicyRow = null;
        ConfirmManualDeleteChecked = false;
        await ExecuteRetentionPolicyCoreAsync(target.Policy.Id, confirmDelete: true);
    }

    /// <summary>[CancelManualDeleteRun] 手動削除確認パネルを閉じます。</summary>
    [RelayCommand]
    public void CancelManualDeleteRun()
    {
        PendingDeleteRunPolicyRow = null;
        ConfirmManualDeleteChecked = false;
    }

    /// <summary>[RunAllArchivePoliciesAsync] 有効なアーカイブ系ポリシーのみを一括実行します。</summary>
    [RelayCommand]
    public async Task RunAllArchivePoliciesAsync()
    {
        if (IsRetentionBusy || !CanAdminister) return;
        IsRetentionBusy = true;
        RetentionErrorMessage = string.Empty;
        RetentionFeedbackMessage = string.Empty;
        try
        {
            List<DesktopVfsRetentionRunResult>? results = await _apiClient.RunAllArchiveRetentionPoliciesAsync(dryRun: false);
            if (results is null)
            {
                RetentionErrorMessage = _apiClient.LastErrorMessage ?? "アーカイブ一括実行に失敗しました。";
                return;
            }

            RetentionFeedbackMessage = $"有効なアーカイブポリシーを一括実行しました。{results.Count} 件を評価しました。削除ポリシーは常に対象外です。";
            await LoadRetentionDataAsync();
        }
        finally
        {
            IsRetentionBusy = false;
        }
    }

    /// <summary>[CloseRetentionPreview] Dry-Run プレビュー表示を閉じます。</summary>
    [RelayCommand]
    public void CloseRetentionPreview()
    {
        HasRetentionPreview = false;
        RetentionPreviewRows.Clear();
    }

    private async Task ExecuteRetentionPolicyCoreAsync(string policyId, bool confirmDelete)
    {
        IsRetentionBusy = true;
        RetentionErrorMessage = string.Empty;
        RetentionFeedbackMessage = string.Empty;
        try
        {
            DesktopVfsRetentionRunResult? res = await _apiClient.RunRetentionPolicyAsync(policyId, confirmDelete);
            if (res is null)
            {
                RetentionErrorMessage = _apiClient.LastErrorMessage ?? "保持ポリシーの実行に失敗しました。";
                return;
            }

            RetentionFeedbackMessage = res.SummaryMessage;
            await LoadRetentionDataAsync();
        }
        finally
        {
            IsRetentionBusy = false;
        }
    }

    private void ApplyRetentionPreview(DesktopVfsRetentionRunResult res)
    {
        RetentionPreviewTitle = $"Dry-Run プレビュー: {res.PolicyName}";
        RetentionPreviewSummary = res.SummaryMessage;
        RetentionPreviewRows.Clear();
        foreach (DesktopVfsRetentionPreviewFile f in res.PreviewFiles)
        {
            RetentionPreviewRows.Add(new DesktopRetentionPreviewRow(
                f.RelativePath,
                FormatBytes(f.SizeBytes),
                FormatUiDateTime(f.BasisTimestampUtc, "yyyy/MM/dd HH:mm:ss"),
                f.PlannedAction));
        }
        HasRetentionPreview = true;
    }

    private static DesktopRetentionPolicyRow ToPolicyRow(DesktopVfsRetentionPolicy p)
    {
        bool isDelete = string.Equals(p.Action, VfsRetentionActions.Delete, StringComparison.Ordinal);
        bool isMove = string.Equals(p.Action, VfsRetentionActions.ArchiveMove, StringComparison.Ordinal);
        return new DesktopRetentionPolicyRow(
            Policy: p,
            ActionBadgeText: isDelete ? "Delete (手動のみ)" : p.Action,
            ActionBadgeBackground: isDelete ? "#7F1D1D" : (isMove ? "#064E3B" : "#082F49"),
            ActionBadgeBorder: isDelete ? "#EF4444" : (isMove ? "#22C55E" : "#38BDF8"),
            ActionBadgeForeground: isDelete ? "#FECACA" : (isMove ? "#BBF7D0" : "#BAE6FD"),
            ScheduleDisplay: isDelete ? "対象外 (手動のみ)" : (p.Enabled ? "有効" : "無効"),
            RetentionDaysDisplay: $"{p.RetentionDays} 日",
            IsDeleteAction: isDelete);
    }
}

