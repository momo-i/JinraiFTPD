// ============================================================================
// ファイル名 : MainWindowViewModel.LogExport.cs
// 機能概要   : SCR-040 ログローテーション設定および SCR-043 監査ログエクスポート・ログファイル一覧ダウンロード状態管理
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-26
// ============================================================================

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [AuditExportFormatOption] SCR-043 監査ログエクスポートの出力形式選択肢を表します。
/// </summary>
/// <param name="Value">API へ送信する形式識別子(<c>csv</c> / <c>json</c>)。</param>
/// <param name="Label">UI 上に表示する日本語ラベル。</param>
public sealed record AuditExportFormatOption(string Value, string Label);

/// <summary>
/// [LogFileRowItem] SCR-043 アクセスログ・システムログ一覧テーブルの 1 行表示用モデルです。
/// </summary>
public sealed record LogFileRowItem(
    string FileName,
    string Category,
    string CategoryDisplay,
    DateTimeOffset LastModifiedUtc,
    string LastModifiedDisplay,
    long SizeBytes,
    string SizeDisplay,
    string BadgeBackground,
    string BadgeBorder,
    string BadgeForeground);

public sealed partial class MainWindowViewModel
{
    private readonly List<DesktopLogFileItem> _lastLogFileItems = [];

    /// <summary>
    /// バイナリダウンロード結果(UTF-8 BOM 付き CSV / JSON / .gz ログ等)を保存するダイアログコールバックです。
    /// </summary>
    public Func<string, byte[], Task<bool>>? SaveBinaryFileAsync { get; set; }

    [ObservableProperty] private int _settingLogRetentionDays = 30;
    [ObservableProperty] private bool _settingLogCompressArchive = true;

    [ObservableProperty] private DateTime? _auditExportStartDate;
    [ObservableProperty] private DateTime? _auditExportEndDate;

    public IReadOnlyList<AuditExportFormatOption> AuditExportFormatOptions { get; } =
    [
        new("csv", "CSV(UTF-8 BOM 付き)"),
        new("json", "JSON"),
    ];

    [ObservableProperty] private AuditExportFormatOption? _selectedAuditExportFormat;

    [ObservableProperty] private string _logFilesDirectoryLabel = "保存先: logs";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEmptyLogFiles))]
    private bool _hasLogFiles;

    public bool HasEmptyLogFiles => !HasLogFiles;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LogFilesReloadButtonText))]
    [NotifyPropertyChangedFor(nameof(CanReloadLogFiles))]
    private bool _isLoadingLogFiles;

    public string LogFilesReloadButtonText => IsLoadingLogFiles ? "読込中..." : "再読み込み";
    public bool CanReloadLogFiles => !IsLoadingLogFiles;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogExportError))]
    private string _logExportErrorMessage = string.Empty;

    public bool HasLogExportError => !string.IsNullOrWhiteSpace(LogExportErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLogExportFeedback))]
    private string _logExportFeedbackMessage = string.Empty;

    public bool HasLogExportFeedback => !string.IsNullOrWhiteSpace(LogExportFeedbackMessage);

    public ObservableCollection<LogFileRowItem> LogFileRows { get; } = [];

    /// <summary>
    /// [ClearAuditExportRange] 監査ログエクスポートの開始日・終了日入力およびメッセージをクリアします。
    /// </summary>
    [RelayCommand]
    public void ClearAuditExportRange()
    {
        AuditExportStartDate = null;
        AuditExportEndDate = null;
        LogExportErrorMessage = string.Empty;
        LogExportFeedbackMessage = string.Empty;
    }

    /// <summary>
    /// [ExportAuditLogsAsync] 指定された期間と形式(CSV / JSON)で監査ログをダウンロードし、ファイル保存ダイアログを呼び出します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ExportAuditLogsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        LogExportErrorMessage = string.Empty;
        LogExportFeedbackMessage = string.Empty;

        if (AuditExportStartDate.HasValue && AuditExportEndDate.HasValue
            && AuditExportStartDate.Value.Date > AuditExportEndDate.Value.Date)
        {
            LogExportErrorMessage = FormatBulletLines(["開始日は終了日以前を指定してください。"]);
            return;
        }

        string format = SelectedAuditExportFormat?.Value ?? "csv";
        string? fromStr = AuditExportStartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string? toStr = AuditExportEndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        DesktopBinaryDownloadResult? dl = await _apiClient.ExportAuditLogsAsync(format, fromStr, toStr, ct);
        if (dl is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "監査ログのエクスポートに失敗しました。"];
            LogExportErrorMessage = FormatBulletLines(apiErrors);
            return;
        }

        if (SaveBinaryFileAsync is not null)
        {
            bool saved = await SaveBinaryFileAsync(dl.FileName, dl.ContentBytes);
            if (!saved)
            {
                LogExportFeedbackMessage = "監査ログの保存をキャンセルしました。";
                return;
            }
        }

        string msg = $"監査ログ({dl.FileName})を {format.ToUpperInvariant()} 形式でエクスポートしました。";
        LogExportFeedbackMessage = msg;
        OperationFeedback = msg;
    });

    /// <summary>
    /// [LoadLogFilesAsync] サーバー側ログディレクトリ内のアクセスログ・システムログ一覧を取得してテーブル表示を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadLogFilesAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        LogExportErrorMessage = string.Empty;
        IsLoadingLogFiles = true;
        try
        {
            DesktopLogFileList? list = await _apiClient.GetLogFilesAsync(ct);
            if (list is null)
            {
                _lastLogFileItems.Clear();
                RebuildLogFileRows();
                IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                    ? _apiClient.LastErrorMessages
                    : [_apiClient.LastErrorMessage ?? "ログファイル一覧の取得に失敗しました。"];
                LogExportErrorMessage = FormatBulletLines(apiErrors);
                return;
            }

            _lastLogFileItems.Clear();
            _lastLogFileItems.AddRange(list.Files);
            LogFilesDirectoryLabel = $"保存先: {list.LogDirectory} ({list.Files.Count} 件)";
            RebuildLogFileRows();
        }
        finally
        {
            IsLoadingLogFiles = false;
        }
    });

    /// <summary>
    /// [DownloadLogFileAsync] 一覧から選択されたアクセスログまたはシステムログファイル(.log / .gz)をダウンロードして保存します。
    /// </summary>
    /// <param name="row">ダウンロード対象の行アイテム。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task DownloadLogFileAsync(LogFileRowItem? row, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (row is null || string.IsNullOrWhiteSpace(row.FileName))
        {
            return;
        }

        LogExportErrorMessage = string.Empty;
        LogExportFeedbackMessage = string.Empty;

        DesktopBinaryDownloadResult? dl = await _apiClient.DownloadLogFileAsync(row.FileName, ct);
        if (dl is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "ログファイルのダウンロードに失敗しました。"];
            LogExportErrorMessage = FormatBulletLines(apiErrors);
            return;
        }

        if (SaveBinaryFileAsync is not null)
        {
            bool saved = await SaveBinaryFileAsync(dl.FileName, dl.ContentBytes);
            if (!saved)
            {
                LogExportFeedbackMessage = "ログファイルの保存をキャンセルしました。";
                return;
            }
        }

        string msg = $"ログファイル '{dl.FileName}' をダウンロードしました。";
        LogExportFeedbackMessage = msg;
        OperationFeedback = msg;
    });

    /// <summary>
    /// [RefreshLogFileRowTimestamps] 表示タイムゾーン変更時にログファイル一覧の日時表示を再フォーマットします。
    /// </summary>
    private void RefreshLogFileRowTimestamps() => RebuildLogFileRows();

    /// <summary>
    /// [RebuildLogFileRows] キャッシュされたログファイル一覧から表示タイムゾーン適用済みの行モデルを構築します。
    /// </summary>
    private void RebuildLogFileRows()
    {
        LogFileRows.Clear();
        foreach (DesktopLogFileItem item in _lastLogFileItems)
        {
            bool isAccess = string.Equals(item.Category, "Access", StringComparison.OrdinalIgnoreCase);
            LogFileRows.Add(new LogFileRowItem(
                FileName: item.FileName,
                Category: item.Category,
                CategoryDisplay: item.CategoryDisplay,
                LastModifiedUtc: item.LastModifiedUtc,
                LastModifiedDisplay: FormatUiDateTime(item.LastModifiedUtc, "yyyy/MM/dd HH:mm:ss"),
                SizeBytes: item.SizeBytes,
                SizeDisplay: FormatReadableBytes(item.SizeBytes),
                BadgeBackground: isAccess ? "#082F49" : "#1E293B",
                BadgeBorder: isAccess ? "#0284C7" : "#64748B",
                BadgeForeground: isAccess ? "#7DD3FC" : "#E2E8F0"));
        }

        HasLogFiles = LogFileRows.Count > 0;
    }

    /// <summary>
    /// [FormatReadableBytes] バイト数を人間が読みやすい単位(B / KB / MB / GB)文字列へ変換します。
    /// </summary>
    /// <param name="bytes">変換対象のバイト数。</param>
    /// <returns>単位付きのフォーマット済み文字列。</returns>
    private static string FormatReadableBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024L * 1024L) return $"{(bytes / 1024.0):F2} KB";
        if (bytes < 1024L * 1024L * 1024L) return $"{(bytes / (1024.0 * 1024.0)):F2} MB";
        return $"{(bytes / (1024.0 * 1024.0 * 1024.0)):F2} GB";
    }
}
