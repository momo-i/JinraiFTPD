// ============================================================================
// ファイル名 : MainWindowViewModel.Backups.cs
// 機能概要   : 手動暗号化バックアップのエクスポート・プレビュー・リストアロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// 手動暗号化バックアップのエクスポート・プレビュー・リストアロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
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

}
