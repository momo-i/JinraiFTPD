// ============================================================================
// ファイル名 : MainWindowViewModel.AutoBackup.cs
// 機能概要   : SCR-044 定期自動バックアップ設定・容量監視・サーバー内バックアップ一覧(20件ページング)・手動削除・選択リストア状態管理
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtualFTP.Core;
using VirtualFTP.Desktop.Services;

namespace VirtualFTP.Desktop.ViewModels;

/// <summary>
/// [BackupRetentionPresetOption] 保持日数プリセット選択肢を表します。
/// </summary>
/// <param name="Key">選択キー(<c>0</c>, <c>7</c>, <c>14</c>, <c>30</c>, <c>365</c>, <c>custom</c>)。</param>
/// <param name="Label">日本語表示名。</param>
public sealed record BackupRetentionPresetOption(string Key, string Label);

/// <summary>
/// [BackupScheduleOption] スケジュール頻度や曜日のコンボボックス選択肢を表します。
/// </summary>
/// <param name="Value">内部値。</param>
/// <param name="Label">日本語表示名。</param>
public sealed record BackupScheduleOption(string Value, string Label);

/// <summary>
/// [BackupFileRowItem] Desktop 一覧へ表示するサーバー内バックアップファイル行モデルです。
/// </summary>
public sealed partial class BackupFileRowItem : ObservableObject
{
    public BackupFileRowItem(
        string fileName,
        DateTimeOffset createdAtUtc,
        long sizeBytes,
        string sizeDisplay,
        string createdAtDisplay,
        string kind,
        string kindDisplay,
        bool isSelected)
    {
        FileName = fileName;
        CreatedAtUtc = createdAtUtc;
        SizeBytes = sizeBytes;
        SizeDisplay = sizeDisplay;
        CreatedAtDisplay = createdAtDisplay;
        Kind = kind;
        KindDisplay = kindDisplay;
        BadgeBackground = kind == "PreRestore" ? "#451A03" : "#082F49";
        BadgeBorder = kind == "PreRestore" ? "#F59E0B" : "#38BDF8";
        BadgeForeground = kind == "PreRestore" ? "#FDE68A" : "#BAE6FD";
        _isSelected = isSelected;
    }

    public string FileName { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public long SizeBytes { get; }
    public string SizeDisplay { get; }
    public string CreatedAtDisplay { get; }
    public string Kind { get; }
    public string KindDisplay { get; }
    public string BadgeBackground { get; }
    public string BadgeBorder { get; }
    public string BadgeForeground { get; }

    [ObservableProperty] private bool _isSelected;
}

public sealed partial class MainWindowViewModel
{
    private DesktopAutoBackupSettings? _lastAutoBackupSettings;
    private DesktopBackupFileList? _lastBackupFileList;
    private string _pendingDeleteServerBackupFileName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBackupExportTab))]
    [NotifyPropertyChangedFor(nameof(IsBackupAutoTab))]
    [NotifyPropertyChangedFor(nameof(IsBackupFilesTab))]
    [NotifyPropertyChangedFor(nameof(IsBackupRestoreTab))]
    private string _activeBackupTab = "export";

    /// <summary>SCR-044 の「バックアップ作成」タブがアクティブかどうかを取得します。</summary>
    public bool IsBackupExportTab => ActiveBackupTab == "export";

    /// <summary>SCR-044 の「定期自動バックアップ」タブがアクティブかどうかを取得します。</summary>
    public bool IsBackupAutoTab => ActiveBackupTab == "auto";

    /// <summary>SCR-044 の「サーバー内バックアップ一覧」タブがアクティブかどうかを取得します。</summary>
    public bool IsBackupFilesTab => ActiveBackupTab == "files";

    /// <summary>SCR-044 の「リストア」タブがアクティブかどうかを取得します。</summary>
    public bool IsBackupRestoreTab => ActiveBackupTab == "restore";

    public ObservableCollection<BackupScheduleOption> AutoBackupFrequencyOptions { get; } =
    [
        new("Daily", "毎日"),
        new("Weekly", "毎週"),
    ];

    public ObservableCollection<BackupScheduleOption> AutoBackupDayOfWeekOptions { get; } =
    [
        new("0", "日曜日"),
        new("1", "月曜日"),
        new("2", "火曜日"),
        new("3", "水曜日"),
        new("4", "木曜日"),
        new("5", "金曜日"),
        new("6", "土曜日"),
    ];

    public ObservableCollection<BackupRetentionPresetOption> AutoBackupRetentionPresetOptions { get; } =
    [
        new("0", "0日(無制限)"),
        new("7", "7日"),
        new("14", "14日"),
        new("30", "30日"),
        new("365", "365日"),
        new("custom", "指定日数"),
    ];

    [ObservableProperty] private bool _autoBackupEnabled;
    [ObservableProperty] private BackupScheduleOption? _selectedAutoBackupFrequency;
    [ObservableProperty] private BackupScheduleOption? _selectedAutoBackupDayOfWeek;
    [ObservableProperty] private string _autoBackupTimeOfDay = "03:00";
    [ObservableProperty] private string _autoBackupDirectory = string.Empty;
    [ObservableProperty] private bool _isAutoBackupAllMode = true;
    [ObservableProperty] private bool _isAutoBackupCustomMode;
    [ObservableProperty] private bool _autoBackupServerSettings = true;
    [ObservableProperty] private bool _autoBackupFtpUsersAndGroups = true;
    [ObservableProperty] private bool _autoBackupVfsAndAcl = true;
    [ObservableProperty] private bool _autoBackupTlsCertificates = true;
    [ObservableProperty] private bool _autoBackupAdminAccounts = true;
    [ObservableProperty] private string _autoBackupPassphrase = string.Empty;
    [ObservableProperty] private string _autoBackupPassphraseConfirm = string.Empty;
    [ObservableProperty] private string _autoBackupPassphraseStatusText = "暗号化パスフレーズ: 未設定";
    [ObservableProperty] private bool _isAutoBackupPassphraseConfigured;
    [ObservableProperty] private BackupRetentionPresetOption? _selectedAutoBackupRetentionPreset;
    [ObservableProperty] private int _autoBackupCustomRetentionDays = 30;
    [ObservableProperty] private bool _autoBackupKeepAtLeastOne = true;

    [ObservableProperty] private string _autoBackupDriveSummaryText = "ドライブ容量: 未取得";
    [ObservableProperty] private string _autoBackupDrivePercentText = "-";
    [ObservableProperty] private double _autoBackupDriveUsagePercent;
    [ObservableProperty] private string _autoBackupDriveBarForeground = "#10B981";
    [ObservableProperty] private bool _hasAutoBackupDriveWarning;
    [ObservableProperty] private string _autoBackupDriveWarningText = string.Empty;
    [ObservableProperty] private string _autoBackupLastRunDisplayText = "最終実行: 未実行";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupAutoError))]
    private string _backupAutoErrorMessage = string.Empty;
    public bool HasBackupAutoError => !string.IsNullOrWhiteSpace(BackupAutoErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupAutoFeedback))]
    private string _backupAutoFeedbackMessage = string.Empty;
    public bool HasBackupAutoFeedback => !string.IsNullOrWhiteSpace(BackupAutoFeedbackMessage);

    public bool IsAutoBackupWeeklySelected => SelectedAutoBackupFrequency?.Value == "Weekly";
    public bool IsAutoBackupCustomRetentionSelected => SelectedAutoBackupRetentionPreset?.Key == "custom";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupFilesError))]
    private string _backupFilesErrorMessage = string.Empty;
    public bool HasBackupFilesError => !string.IsNullOrWhiteSpace(BackupFilesErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupFilesFeedback))]
    private string _backupFilesFeedbackMessage = string.Empty;
    public bool HasBackupFilesFeedback => !string.IsNullOrWhiteSpace(BackupFilesFeedbackMessage);

    [ObservableProperty] private string _backupFilesDriveSummaryText = "保存先ドライブ: 未取得";
    [ObservableProperty] private int _backupFilesPruneDays = 30;
    [ObservableProperty] private bool _backupFilesPruneKeepAtLeastOne = true;
    [ObservableProperty] private bool _isBackupPruneConfirmVisible;
    [ObservableProperty] private string _backupPruneConfirmMessage = string.Empty;
    [ObservableProperty] private bool _isServerBackupDeleteConfirmVisible;
    [ObservableProperty] private string _serverBackupDeleteConfirmMessage = string.Empty;

    public ObservableCollection<BackupFileRowItem> ServerBackupFileRows { get; } = [];
    [ObservableProperty] private bool _hasEmptyServerBackupFiles = true;
    [ObservableProperty] private int _backupFilesCurrentPage = 1;
    [ObservableProperty] private int _backupFilesTotalPages;
    [ObservableProperty] private bool _canBackupFilesPrevPage;
    [ObservableProperty] private bool _canBackupFilesNextPage;
    [ObservableProperty] private string _backupFilesPageSummaryText = "全 0 件";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanProceedSelectedServerBackupToRestore))]
    private string _selectedServerBackupFileName = string.Empty;
    public bool CanProceedSelectedServerBackupToRestore => !string.IsNullOrWhiteSpace(SelectedServerBackupFileName);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBackupRestoreFromServerFile))]
    [NotifyPropertyChangedFor(nameof(IsBackupRestoreFromLocalFile))]
    [NotifyPropertyChangedFor(nameof(CanUseStoredPassphraseForRestore))]
    private string _backupRestoreSourceServerFileName = string.Empty;
    public bool IsBackupRestoreFromServerFile => !string.IsNullOrWhiteSpace(BackupRestoreSourceServerFileName);
    public bool IsBackupRestoreFromLocalFile => !IsBackupRestoreFromServerFile;
    public bool CanUseStoredPassphraseForRestore => IsBackupRestoreFromServerFile && IsAutoBackupPassphraseConfigured;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsManualBackupRestorePassphraseEnabled))]
    private bool _backupRestoreUseStoredPassphrase;
    public bool IsManualBackupRestorePassphraseEnabled => !BackupRestoreUseStoredPassphrase;

    partial void OnSelectedAutoBackupFrequencyChanged(BackupScheduleOption? value)
        => OnPropertyChanged(nameof(IsAutoBackupWeeklySelected));

    partial void OnSelectedAutoBackupRetentionPresetChanged(BackupRetentionPresetOption? value)
        => OnPropertyChanged(nameof(IsAutoBackupCustomRetentionSelected));

    partial void OnIsAutoBackupAllModeChanged(bool value)
    {
        if (value)
        {
            IsAutoBackupCustomMode = false;
            AutoBackupServerSettings = true;
            AutoBackupFtpUsersAndGroups = true;
            AutoBackupVfsAndAcl = true;
            AutoBackupTlsCertificates = true;
            AutoBackupAdminAccounts = true;
        }
    }

    partial void OnIsAutoBackupCustomModeChanged(bool value)
    {
        if (value)
        {
            IsAutoBackupAllMode = false;
        }
    }

    partial void OnBackupRestoreUseStoredPassphraseChanged(bool value)
    {
        if (value)
        {
            BackupRestorePassphrase = string.Empty;
        }
    }

    /// <summary>
    /// [SelectBackupTab] SCR-044 内のタブ(export / auto / files / restore)を切り替えます。
    /// </summary>
    /// <param name="tabKey">タブ識別子。</param>
    [RelayCommand]
    public void SelectBackupTab(string? tabKey)
    {
        string normalized = tabKey is "export" or "auto" or "files" or "restore" ? tabKey : "export";
        ActiveBackupTab = normalized;
        if (normalized == "auto")
        {
            _ = LoadAutoBackupSettingsAsync();
        }
        else if (normalized == "files")
        {
            _ = LoadBackupFilesAsync(Math.Max(1, BackupFilesCurrentPage));
        }
    }

    /// <summary>
    /// [LoadAutoBackupSettingsAsync] 定期自動バックアップ設定と保存先ドライブ容量状況を読み込みます。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task LoadAutoBackupSettingsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        BackupAutoErrorMessage = string.Empty;
        DesktopAutoBackupSettings? d = await _apiClient.GetAutoBackupSettingsAsync(ct);
        if (d is null)
        {
            BackupAutoErrorMessage = FormatBulletLines(
                _apiClient.LastErrorMessages.Count > 0
                    ? _apiClient.LastErrorMessages
                    : [_apiClient.LastErrorMessage ?? "定期自動バックアップ設定の取得に失敗しました。"]);
            return;
        }

        ApplyAutoBackupSettingsToUi(d);
    });

    /// <summary>
    /// [SaveAutoBackupSettingsAsync] 定期自動バックアップ設定を検証しサーバーへ保存します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task SaveAutoBackupSettingsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        BackupAutoErrorMessage = string.Empty;
        BackupAutoFeedbackMessage = string.Empty;

        string mode = IsAutoBackupAllMode ? "all" : "custom";
        List<string> cats = CollectSelectedAutoBackupCategories();
        int retentionDays = ResolveSelectedAutoBackupRetentionDays();

        var errors = new List<string>();
        if (!IsAutoBackupAllMode && cats.Count == 0)
        {
            errors.Add("バックアップ対象カテゴリを 1 つ以上選択してください。");
        }
        if (IsAutoBackupCustomRetentionSelected && retentionDays is < 1 or > 3650)
        {
            errors.Add("保持日数は 1〜3650 日の範囲で入力してください。");
        }
        if (!string.IsNullOrEmpty(AutoBackupPassphrase) || !string.IsNullOrEmpty(AutoBackupPassphraseConfirm))
        {
            if (AutoBackupPassphrase.Length < 12)
            {
                errors.Add("暗号化パスフレーズは 12 文字以上で入力してください。");
            }
            if (!string.Equals(AutoBackupPassphrase, AutoBackupPassphraseConfirm, StringComparison.Ordinal))
            {
                errors.Add("確認用パスフレーズが一致しません。");
            }
        }
        if (errors.Count > 0)
        {
            BackupAutoErrorMessage = FormatBulletLines(errors);
            return;
        }

        string freq = SelectedAutoBackupFrequency?.Value ?? "Daily";
        int dow = int.TryParse(SelectedAutoBackupDayOfWeek?.Value, CultureInfo.InvariantCulture, out int parsedDow) ? parsedDow : 0;

        DesktopAutoBackupSettings? saved = await _apiClient.UpdateAutoBackupSettingsAsync(
            new DesktopAutoBackupSettingsUpdate(
                Enabled: AutoBackupEnabled,
                ScheduleFrequency: freq,
                DayOfWeek: dow,
                TimeOfDay: AutoBackupTimeOfDay?.Trim() ?? "03:00",
                BackupDirectory: string.IsNullOrWhiteSpace(AutoBackupDirectory) ? null : AutoBackupDirectory.Trim(),
                Mode: mode,
                Categories: IsAutoBackupAllMode ? AllBackupCategoryMetadata.Select(m => m.Key).ToArray() : cats,
                Passphrase: string.IsNullOrEmpty(AutoBackupPassphrase) ? null : AutoBackupPassphrase,
                ConfirmPassphrase: string.IsNullOrEmpty(AutoBackupPassphraseConfirm) ? null : AutoBackupPassphraseConfirm,
                RetentionDays: retentionDays,
                KeepAtLeastOne: AutoBackupKeepAtLeastOne),
            ct);

        if (saved is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "定期自動バックアップ設定の保存に失敗しました。"];
            BackupAutoErrorMessage = FormatBulletLines(apiErrors);
            return;
        }

        AutoBackupPassphrase = string.Empty;
        AutoBackupPassphraseConfirm = string.Empty;
        ApplyAutoBackupSettingsToUi(saved);
        BackupAutoFeedbackMessage = "定期自動バックアップ設定を保存しました。";
        OperationFeedback = "定期自動バックアップ設定を保存しました。";
    });

    /// <summary>
    /// [RunAutoBackupNowAsync] 現在の定期設定で即時バックアップを実行し結果を反映します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task RunAutoBackupNowAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        BackupAutoErrorMessage = string.Empty;
        BackupAutoFeedbackMessage = string.Empty;

        DesktopAutoBackupRunResult? res = await _apiClient.RunAutoBackupNowAsync(ct);
        DesktopAutoBackupSettings? latest = await _apiClient.GetAutoBackupSettingsAsync(ct);
        if (latest is not null)
        {
            ApplyAutoBackupSettingsToUi(latest);
        }
        await LoadBackupFilesInternalAsync(1, ct);

        if (res is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "即時バックアップの実行に失敗しました。"];
            BackupAutoErrorMessage = FormatBulletLines(apiErrors);
            OperationFeedback = apiErrors[0];
            return;
        }

        BackupAutoFeedbackMessage = res.Message;
        OperationFeedback = res.Message;
    });

    /// <summary>
    /// [LoadBackupFilesAsync] サーバー内バックアップ一覧(20 件/ページ)を読み込みます。
    /// </summary>
    /// <param name="page">取得対象ページ番号(null 時は 1 ページ目)。</param>
    [RelayCommand]
    public Task LoadBackupFilesAsync(int? page = null, CancellationToken ct = default) => RunSafeAsync(() => LoadBackupFilesInternalAsync(page ?? 1, ct));

    /// <summary>
    /// [BackupFilesPrevPageAsync] サーバー内バックアップ一覧の前のページを読み込みます。
    /// </summary>
    [RelayCommand]
    public Task BackupFilesPrevPageAsync(CancellationToken ct = default) =>
        RunSafeAsync(() => LoadBackupFilesInternalAsync(Math.Max(1, BackupFilesCurrentPage - 1), ct));

    /// <summary>
    /// [BackupFilesNextPageAsync] サーバー内バックアップ一覧の次のページを読み込みます。
    /// </summary>
    [RelayCommand]
    public Task BackupFilesNextPageAsync(CancellationToken ct = default) =>
        RunSafeAsync(() => LoadBackupFilesInternalAsync(BackupFilesCurrentPage + 1, ct));

    /// <summary>
    /// [SelectServerBackupFile] 一覧テーブルでラジオ選択されたサーバー内バックアップを記録します。
    /// </summary>
    /// <param name="row">選択行。</param>
    [RelayCommand]
    public void SelectServerBackupFile(BackupFileRowItem? row)
    {
        if (row is null) return;
        foreach (BackupFileRowItem item in ServerBackupFileRows)
        {
            item.IsSelected = ReferenceEquals(item, row);
        }
        SelectedServerBackupFileName = row.FileName;
    }

    /// <summary>
    /// [DownloadServerBackupFileAsync] サーバー内バックアップファイルを保存先ダイアログ経由でダウンロードします。
    /// </summary>
    /// <param name="row">対象行。</param>
    [RelayCommand]
    public Task DownloadServerBackupFileAsync(BackupFileRowItem? row, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (row is null) return;
        BackupFilesErrorMessage = string.Empty;
        BackupFilesFeedbackMessage = string.Empty;

        DesktopBackupExportResult? dl = await _apiClient.DownloadServerBackupFileAsync(row.FileName, ct);
        if (dl is null)
        {
            BackupFilesErrorMessage = FormatBulletLines([_apiClient.LastErrorMessage ?? "バックアップファイルのダウンロードに失敗しました。"]);
            return;
        }

        if (SaveBackupFileAsync is not null)
        {
            bool saved = await SaveBackupFileAsync(dl.FileName, dl.ContentUtf8);
            if (!saved)
            {
                BackupFilesFeedbackMessage = "保存がキャンセルされました。";
                return;
            }
        }

        BackupFilesFeedbackMessage = $"バックアップファイルを保存しました({dl.FileName})";
    });

    /// <summary>
    /// [RequestDeleteServerBackupFile] 個別バックアップファイル削除の確認パネルを表示します。
    /// </summary>
    /// <param name="row">削除対象行。</param>
    [RelayCommand]
    public void RequestDeleteServerBackupFile(BackupFileRowItem? row)
    {
        if (row is null) return;
        _pendingDeleteServerBackupFileName = row.FileName;
        ServerBackupDeleteConfirmMessage = $"バックアップファイル '{row.FileName}' を削除しますか？この操作は取り消せません。";
        IsServerBackupDeleteConfirmVisible = true;
    }

    /// <summary>
    /// [CancelDeleteServerBackupFile] 個別バックアップ削除確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteServerBackupFile()
    {
        _pendingDeleteServerBackupFileName = string.Empty;
        IsServerBackupDeleteConfirmVisible = false;
    }

    /// <summary>
    /// [ConfirmDeleteServerBackupFileAsync] サーバー内バックアップファイルを個別削除します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task ConfirmDeleteServerBackupFileAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        string target = _pendingDeleteServerBackupFileName;
        IsServerBackupDeleteConfirmVisible = false;
        _pendingDeleteServerBackupFileName = string.Empty;
        if (string.IsNullOrWhiteSpace(target)) return;

        BackupFilesErrorMessage = string.Empty;
        BackupFilesFeedbackMessage = string.Empty;
        DesktopBackupFileDeleteResult? res = await _apiClient.DeleteServerBackupFileAsync(target, ct);
        if (res is null)
        {
            BackupFilesErrorMessage = FormatBulletLines([_apiClient.LastErrorMessage ?? "バックアップの削除に失敗しました。"]);
            return;
        }

        if (string.Equals(SelectedServerBackupFileName, target, StringComparison.Ordinal))
        {
            SelectedServerBackupFileName = string.Empty;
        }

        BackupFilesFeedbackMessage = res.Message;
        await LoadBackupFilesInternalAsync(Math.Max(1, BackupFilesCurrentPage), ct);
        DesktopAutoBackupSettings? latest = await _apiClient.GetAutoBackupSettingsAsync(ct);
        if (latest is not null) ApplyAutoBackupSettingsToUi(latest);
    });

    /// <summary>
    /// [RequestPruneBackupFiles] 古いバックアップ手動一括削除の確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestPruneBackupFiles()
    {
        BackupFilesErrorMessage = string.Empty;
        BackupFilesFeedbackMessage = string.Empty;
        if (BackupFilesPruneDays is < 1 or > 3650)
        {
            BackupFilesErrorMessage = FormatBulletLines(["削除対象の日数は 1〜3650 日の範囲で入力してください。"]);
            return;
        }

        BackupPruneConfirmMessage = BackupFilesPruneKeepAtLeastOne
            ? $"{BackupFilesPruneDays} 日より古いバックアップファイルを一括削除しますか？(最新の 1 世代は保護されます)"
            : $"{BackupFilesPruneDays} 日より古いバックアップファイルをすべて一括削除しますか？この操作は取り消せません。";
        IsBackupPruneConfirmVisible = true;
    }

    /// <summary>
    /// [CancelPruneBackupFiles] 手動一括削除確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelPruneBackupFiles() => IsBackupPruneConfirmVisible = false;

    /// <summary>
    /// [ConfirmPruneBackupFilesAsync] 指定日数より古いサーバー内バックアップを一括削除します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task ConfirmPruneBackupFilesAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsBackupPruneConfirmVisible = false;
        BackupFilesErrorMessage = string.Empty;
        BackupFilesFeedbackMessage = string.Empty;

        DesktopBackupFilesPruneResult? res = await _apiClient.PruneBackupFilesAsync(
            BackupFilesPruneDays,
            BackupFilesPruneKeepAtLeastOne,
            ct);
        if (res is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "古いバックアップの一括削除に失敗しました。"];
            BackupFilesErrorMessage = FormatBulletLines(apiErrors);
            return;
        }

        BackupFilesFeedbackMessage = res.Message;
        OperationFeedback = res.Message;
        await LoadBackupFilesInternalAsync(1, ct);
        DesktopAutoBackupSettings? latest = await _apiClient.GetAutoBackupSettingsAsync(ct);
        if (latest is not null) ApplyAutoBackupSettingsToUi(latest);
    });

    /// <summary>
    /// [ProceedSelectedServerBackupToRestore] 一覧で選択中のサーバー内バックアップをリストアタブへ引き継ぎます。
    /// </summary>
    [RelayCommand]
    public void ProceedSelectedServerBackupToRestore()
    {
        BackupFilesErrorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(SelectedServerBackupFileName))
        {
            BackupFilesErrorMessage = FormatBulletLines(["リストア対象のバックアップを一覧から選択してください。"]);
            return;
        }

        BackupRestoreSourceServerFileName = SelectedServerBackupFileName;
        BackupRestoreFileName = string.Empty;
        BackupRestoreFileContent = string.Empty;
        HasBackupPreview = false;
        _lastBackupPreview = null;
        BackupPreviewSummaries.Clear();
        IsBackupRestoreConfirmVisible = false;
        BackupRestoreErrorMessage = string.Empty;
        BackupRestoreFeedbackMessage = string.Empty;
        ActiveBackupTab = "restore";
    }

    /// <summary>
    /// [SwitchRestoreToLocalFileMode] リストアタブをローカルファイル選択モードへ戻します。
    /// </summary>
    [RelayCommand]
    public void SwitchRestoreToLocalFileMode()
    {
        BackupRestoreSourceServerFileName = string.Empty;
        BackupRestoreUseStoredPassphrase = false;
        HasBackupPreview = false;
        _lastBackupPreview = null;
        BackupPreviewSummaries.Clear();
        IsBackupRestoreConfirmVisible = false;
    }

    private async Task LoadBackupFilesInternalAsync(int page, CancellationToken ct)
    {
        BackupFilesErrorMessage = string.Empty;
        DesktopBackupFileList? list = await _apiClient.GetBackupFilesAsync(Math.Max(1, page), 20, ct);
        if (list is null)
        {
            BackupFilesErrorMessage = FormatBulletLines(
                _apiClient.LastErrorMessages.Count > 0
                    ? _apiClient.LastErrorMessages
                    : [_apiClient.LastErrorMessage ?? "サーバー内バックアップ一覧の取得に失敗しました。"]);
            return;
        }

        _lastBackupFileList = list;
        IsAutoBackupPassphraseConfigured = list.PassphraseConfigured;
        OnPropertyChanged(nameof(CanUseStoredPassphraseForRestore));
        RebuildBackupFileRows();
    }

    private void RebuildBackupFileRows()
    {
        ServerBackupFileRows.Clear();
        DesktopBackupFileList? list = _lastBackupFileList;
        if (list is null)
        {
            HasEmptyServerBackupFiles = true;
            return;
        }

        BackupFilesDriveSummaryText =
            $"保存先({list.BackupDirectory}) / ドライブ {list.DriveName} 使用率 {list.DriveUsagePercent:F1}% (空き: {StorageSizeHelper.FormatBytes(list.DriveAvailableBytes)})";
        BackupFilesCurrentPage = list.Page;
        BackupFilesTotalPages = list.TotalPages;
        CanBackupFilesPrevPage = list.HasPreviousPage;
        CanBackupFilesNextPage = list.HasNextPage;

        if (list.TotalCount == 0)
        {
            BackupFilesPageSummaryText = "全 0 件";
            HasEmptyServerBackupFiles = true;
            SelectedServerBackupFileName = string.Empty;
            return;
        }

        int from = (list.Page - 1) * list.PageSize + 1;
        int to = Math.Min(list.TotalCount, list.Page * list.PageSize);
        BackupFilesPageSummaryText = $"全 {list.TotalCount} 件中 {from}〜{to} 件を表示(ページ {list.Page} / {list.TotalPages})";

        bool selectedStillVisible = false;
        foreach (DesktopBackupFileItem item in list.Items)
        {
            bool isSel = string.Equals(item.FileName, SelectedServerBackupFileName, StringComparison.Ordinal);
            if (isSel) selectedStillVisible = true;
            ServerBackupFileRows.Add(new BackupFileRowItem(
                item.FileName,
                item.CreatedAtUtc,
                item.SizeBytes,
                StorageSizeHelper.FormatBytes(item.SizeBytes),
                FormatUiDateTime(item.CreatedAtUtc, "yyyy/MM/dd HH:mm:ss"),
                item.Kind,
                item.KindDisplay,
                isSel));
        }

        if (!selectedStillVisible)
        {
            SelectedServerBackupFileName = string.Empty;
        }
        HasEmptyServerBackupFiles = ServerBackupFileRows.Count == 0;
    }

    private void ApplyAutoBackupSettingsToUi(DesktopAutoBackupSettings d)
    {
        _lastAutoBackupSettings = d;
        AutoBackupEnabled = d.Enabled;
        SelectedAutoBackupFrequency = AutoBackupFrequencyOptions.FirstOrDefault(
            o => string.Equals(o.Value, d.ScheduleFrequency, StringComparison.OrdinalIgnoreCase))
            ?? AutoBackupFrequencyOptions[0];
        SelectedAutoBackupDayOfWeek = AutoBackupDayOfWeekOptions.FirstOrDefault(
            o => o.Value == d.DayOfWeek.ToString(CultureInfo.InvariantCulture))
            ?? AutoBackupDayOfWeekOptions[0];
        AutoBackupTimeOfDay = d.TimeOfDay;
        AutoBackupDirectory = string.IsNullOrWhiteSpace(d.BackupDirectory) ? d.DefaultBackupDirectory : d.BackupDirectory;

        bool isCustom = string.Equals(d.Mode, "custom", StringComparison.OrdinalIgnoreCase);
        IsAutoBackupAllMode = !isCustom;
        IsAutoBackupCustomMode = isCustom;
        var set = new HashSet<string>(d.Categories ?? [], StringComparer.Ordinal);
        AutoBackupServerSettings = !isCustom || set.Contains("serverSettings");
        AutoBackupFtpUsersAndGroups = !isCustom || set.Contains("ftpUsersAndGroups");
        AutoBackupVfsAndAcl = !isCustom || set.Contains("vfsAndAcl");
        AutoBackupTlsCertificates = !isCustom || set.Contains("tlsCertificates");
        AutoBackupAdminAccounts = !isCustom || set.Contains("adminAccounts");

        IsAutoBackupPassphraseConfigured = d.PassphraseConfigured;
        OnPropertyChanged(nameof(CanUseStoredPassphraseForRestore));
        AutoBackupPassphraseStatusText = d.PassphraseConfigured
            ? "暗号化パスフレーズ: 設定済み(変更しない場合は空欄)"
            : "暗号化パスフレーズ: 未設定(有効化時に 12 文字以上必須)";

        string retKey = d.RetentionDays is 0 or 7 or 14 or 30 or 365
            ? d.RetentionDays.ToString(CultureInfo.InvariantCulture)
            : "custom";
        SelectedAutoBackupRetentionPreset = AutoBackupRetentionPresetOptions.FirstOrDefault(o => o.Key == retKey)
            ?? AutoBackupRetentionPresetOptions[3];
        if (retKey == "custom" && d.RetentionDays > 0)
        {
            AutoBackupCustomRetentionDays = d.RetentionDays;
        }
        AutoBackupKeepAtLeastOne = d.KeepAtLeastOne;

        AutoBackupDriveSummaryText = $"保存先ドライブ({d.DriveName})空き容量: {StorageSizeHelper.FormatBytes(d.DriveAvailableBytes)} / {StorageSizeHelper.FormatBytes(d.DriveTotalBytes)}";
        AutoBackupDriveUsagePercent = Math.Clamp(d.DriveUsagePercent, 0, 100);
        AutoBackupDrivePercentText = $"使用率 {d.DriveUsagePercent:F1}%";
        AutoBackupDriveBarForeground = d.DriveUsagePercent >= 80 ? "#EF4444" : (d.DriveUsagePercent >= 65 ? "#F59E0B" : "#10B981");
        HasAutoBackupDriveWarning = d.DriveCapacityWarning;
        AutoBackupDriveWarningText = d.DriveCapacityWarning
            ? $"保存先ドライブの使用率が 80% 以上(現在 {d.DriveUsagePercent:F1}%)のため、自動・即時バックアップは停止されます。古いバックアップを削除してください。"
            : string.Empty;

        RefreshAutoBackupTimestamps();
    }

    /// <summary>
    /// [RefreshAutoBackupTimestamps] 表示タイムゾーン変更時に定期バックアップ実行日時・一覧日時表示を再構築します。
    /// </summary>
    private void RefreshAutoBackupTimestamps()
    {
        if (_lastAutoBackupSettings is not null)
        {
            AutoBackupLastRunDisplayText = _lastAutoBackupSettings.LastRunAtUtc is { } lastAt
                ? $"最終実行({FormatUiDateTime(lastAt, "yyyy/MM/dd HH:mm:ss")}) / 状態: {_lastAutoBackupSettings.LastRunStatus ?? "-"} - {_lastAutoBackupSettings.LastRunMessage ?? string.Empty}"
                : "最終実行: 未実行";
        }
        if (_lastBackupFileList is not null)
        {
            RebuildBackupFileRows();
        }
    }

    private List<string> CollectSelectedAutoBackupCategories()
    {
        var list = new List<string>(5);
        if (AutoBackupServerSettings) list.Add("serverSettings");
        if (AutoBackupFtpUsersAndGroups) list.Add("ftpUsersAndGroups");
        if (AutoBackupVfsAndAcl) list.Add("vfsAndAcl");
        if (AutoBackupTlsCertificates) list.Add("tlsCertificates");
        if (AutoBackupAdminAccounts) list.Add("adminAccounts");
        return list;
    }

    private int ResolveSelectedAutoBackupRetentionDays()
    {
        string key = SelectedAutoBackupRetentionPreset?.Key ?? "30";
        if (key == "custom")
        {
            return AutoBackupCustomRetentionDays;
        }
        return int.TryParse(key, CultureInfo.InvariantCulture, out int days) ? days : 30;
    }
}
