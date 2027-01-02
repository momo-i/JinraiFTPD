// ============================================================================
// ファイル名 : MainWindowViewModel.Stats.cs
// 機能概要   : Desktop UI SCR-048 統計情報一覧および SCR-010 本日の統計サマリーの ViewModel ロジック
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// Desktop UI の統計情報一覧 (<c>SCR-048</c>) と本日の統計サマリーを管理する partial ViewModel。
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>統計画面の選択オプションレコード。</summary>
    public sealed record StatsOptionItem(string Value, string Label);

    /// <summary>転送統計テーブル表示行。</summary>
    public sealed record TransferStatDisplayRow(
        string Period,
        string Username,
        string GroupName,
        string Protocol,
        string DownloadText,
        string UploadText,
        string TransferCountText,
        string ErrorCountText);

    /// <summary>アクセスログ統計テーブル表示行。</summary>
    public sealed record AccessStatDisplayRow(
        string Period,
        string EventLabel,
        string Target,
        string Component,
        string EventCountText,
        string ErrorCountText);

    /// <summary>システムログ統計テーブル表示行。</summary>
    public sealed record SystemStatDisplayRow(
        string Period,
        string Level,
        string Component,
        string EventCountText,
        string ErrorCountText);

    public IReadOnlyList<StatsOptionItem> StatsGranularityOptions { get; } =
    [
        new("day", "日別"),
        new("month", "月別"),
        new("year", "年別"),
    ];

    public IReadOnlyList<StatsOptionItem> StatsProtocolOptions { get; } =
    [
        new("ALL", "すべて"),
        new("FTPS", "FTPS"),
        new("FTP", "FTP"),
        new("SFTP", "SFTP"),
        new("HTTPS", "HTTPS"),
    ];

    public IReadOnlyList<StatsOptionItem> StatsLevelOptions { get; } =
    [
        new("ALL", "すべて"),
        new("TRACE", "TRACE"),
        new("DEBUG", "DEBUG"),
        new("INFO", "INFO"),
        new("NOTICE", "NOTICE"),
        new("WARN", "WARN"),
        new("ERROR", "ERROR"),
        new("FATAL", "FATAL"),
    ];

    public ObservableCollection<string> StatsGroupOptions { get; } = ["ALL"];
    public ObservableCollection<TransferStatDisplayRow> TransferStatRows { get; } = [];
    public ObservableCollection<AccessStatDisplayRow> AccessStatRows { get; } = [];
    public ObservableCollection<SystemStatDisplayRow> SystemStatRows { get; } = [];

    [ObservableProperty] private string _todayStatsDateText = "-";
    [ObservableProperty] private string _todayStatsTransferBytesText = "0 B / 0 B";
    [ObservableProperty] private string _todayStatsTransferCountText = "完了 0 件 / エラー 0 件";
    [ObservableProperty] private string _todayStatsLoginText = "0 / 0";
    [ObservableProperty] private string _todayStatsIpBlockText = "0 件";
    [ObservableProperty] private string _todayStatsWarnErrorText = "0 件";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatsTransfersTab))]
    [NotifyPropertyChangedFor(nameof(IsStatsAccessTab))]
    [NotifyPropertyChangedFor(nameof(IsStatsSystemTab))]
    [NotifyPropertyChangedFor(nameof(IsStatsLogTab))]
    private string _statsActiveTab = "transfers";

    public bool IsStatsTransfersTab => StatsActiveTab == "transfers";
    public bool IsStatsAccessTab => StatsActiveTab == "access";
    public bool IsStatsSystemTab => StatsActiveTab == "system";
    public bool IsStatsLogTab => StatsActiveTab is "access" or "system";

    [ObservableProperty] private StatsOptionItem? _selectedStatsGranularity;
    [ObservableProperty] private string _statsFromDateText = DateTime.Today.AddDays(-29).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    [ObservableProperty] private string _statsToDateText = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    [ObservableProperty] private string _statsFilterUser = string.Empty;
    [ObservableProperty] private string _selectedStatsGroup = "ALL";
    [ObservableProperty] private StatsOptionItem? _selectedStatsProtocol;
    [ObservableProperty] private string _statsFilterKeyword = string.Empty;
    [ObservableProperty] private StatsOptionItem? _selectedStatsLevel;
    [ObservableProperty] private string _statsTimeZoneBadgeText = string.Empty;
    [ObservableProperty] private string _statsErrorMessage = string.Empty;
    [ObservableProperty] private string _statsFeedbackMessage = string.Empty;

    [ObservableProperty] private string _statsTransferDlTotalText = "0 B";
    [ObservableProperty] private string _statsTransferUlTotalText = "0 B";
    [ObservableProperty] private string _statsTransferCountTotalText = "0 件";
    [ObservableProperty] private string _statsTransferErrTotalText = "0 件";
    [ObservableProperty] private string _statsTransferUsersTotalText = "0 名";

    [ObservableProperty] private string _statsAccessOkTotalText = "0 件";
    [ObservableProperty] private string _statsAccessFailTotalText = "0 件";
    [ObservableProperty] private string _statsAccessBlockTotalText = "0 件";
    [ObservableProperty] private string _statsAccessAclTotalText = "0 件";

    [ObservableProperty] private string _statsSystemInfoTotalText = "0 件";
    [ObservableProperty] private string _statsSystemWarnTotalText = "0 件";
    [ObservableProperty] private string _statsSystemErrTotalText = "0 件";
    [ObservableProperty] private string _statsSystemAllTotalText = "0 件";

    /// <summary>
    /// [RefreshTodayStatsSummaryAsync] ダッシュボード「本日の統計サマリー」を更新します。
    /// </summary>
    public async Task RefreshTodayStatsSummaryAsync(CancellationToken ct = default)
    {
        try
        {
            DesktopTodayStatsSummary? s = await _apiClient.GetTodayStatsSummaryAsync(ct);
            if (s is null) return;
            await InvokeOnUiThreadAsync(() =>
            {
                TodayStatsDateText = $"{s.DateDisplay} ({s.DisplayTimeZone})";
                TodayStatsTransferBytesText = $"{FormatTelemetryBytes(s.DownloadBytes)} / {FormatTelemetryBytes(s.UploadBytes)}";
                TodayStatsTransferCountText = $"完了 {s.TransferCount:N0} 件 / エラー {s.TransferErrorCount:N0} 件";
                TodayStatsLoginText = $"{s.LoginSuccessCount:N0} / {s.LoginFailureCount:N0}";
                TodayStatsIpBlockText = $"{s.IpBlockCount:N0} 件";
                TodayStatsWarnErrorText = $"{s.WarnErrorLogCount:N0} 件";
            });
        }
        catch
        {
            // Ignore transient dashboard summary fetch errors
        }
    }

    /// <summary>
    /// [OpenStatsFromDashboard] ダッシュボードから統計情報画面の指定タブへ遷移します。
    /// </summary>
    [RelayCommand]
    public void OpenStatsFromDashboard(string? tab)
    {
        string targetTab = tab is "access" or "system" ? tab : "transfers";
        StatsActiveTab = targetTab;
        string today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        StatsFromDateText = today;
        StatsToDateText = today;
        NavigateToScreenId("SCR-048");
    }

    /// <summary>
    /// [SelectStatsTabAsync] 統計画面のタブを切り替えて最新データを再取得します。
    /// </summary>
    [RelayCommand]
    public Task SelectStatsTabAsync(string? tab)
    {
        StatsActiveTab = tab is "access" or "system" ? tab : "transfers";
        return LoadStatsScreenAsync();
    }

    /// <summary>
    /// [LoadStatsScreenAsync] 現在のタブ・粒度・期間・フィルタで統計 API を取得します。
    /// </summary>
    [RelayCommand]
    public Task LoadStatsScreenAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        StatsErrorMessage = string.Empty;
        StatsFeedbackMessage = string.Empty;
        SelectedStatsGranularity ??= StatsGranularityOptions[0];
        SelectedStatsProtocol ??= StatsProtocolOptions[0];
        SelectedStatsLevel ??= StatsLevelOptions[0];

        string gran = SelectedStatsGranularity.Value;
        string? from = string.IsNullOrWhiteSpace(StatsFromDateText) ? null : StatsFromDateText.Trim();
        string? to = string.IsNullOrWhiteSpace(StatsToDateText) ? null : StatsToDateText.Trim();

        if (IsStatsTransfersTab)
        {
            DesktopTransferStatsResponse? data = await _apiClient.GetTransferStatsAsync(
                gran, from, to, StatsFilterUser, SelectedStatsGroup, SelectedStatsProtocol.Value, ct);
            if (data is null)
            {
                StatsErrorMessage = _apiClient.LastErrorMessage ?? "転送統計の取得に失敗しました。";
                return;
            }

            await InvokeOnUiThreadAsync(() =>
            {
                StatsTimeZoneBadgeText = $"表示タイムゾーン: {data.DisplayTimeZone} / 集計: {data.GeneratedAtDisplay}";
                StatsTransferDlTotalText = FormatTelemetryBytes(data.Summary.TotalDownloadBytes);
                StatsTransferUlTotalText = FormatTelemetryBytes(data.Summary.TotalUploadBytes);
                StatsTransferCountTotalText = $"{data.Summary.TotalTransferCount:N0} 件";
                StatsTransferErrTotalText = $"{data.Summary.TotalErrorCount:N0} 件";
                StatsTransferUsersTotalText = $"{data.Summary.UniqueUsers:N0} 名";

                string prevGrp = SelectedStatsGroup;
                StatsGroupOptions.Clear();
                StatsGroupOptions.Add("ALL");
                foreach (string g in data.AvailableGroups) StatsGroupOptions.Add(g);
                SelectedStatsGroup = StatsGroupOptions.Contains(prevGrp) ? prevGrp : "ALL";

                TransferStatRows.Clear();
                foreach (DesktopTransferStatRow row in data.Items)
                {
                    TransferStatRows.Add(new TransferStatDisplayRow(
                        row.Period,
                        row.Username,
                        row.GroupName,
                        row.Protocol,
                        FormatTelemetryBytes(row.DownloadBytes),
                        FormatTelemetryBytes(row.UploadBytes),
                        row.TransferCount.ToString("N0", CultureInfo.InvariantCulture),
                        row.ErrorCount.ToString("N0", CultureInfo.InvariantCulture)));
                }
            });
            return;
        }

        DesktopLogStatsResponse? logData = await _apiClient.GetLogStatsAsync(
            gran, from, to, StatsFilterKeyword, SelectedStatsLevel.Value, ct);
        if (logData is null)
        {
            StatsErrorMessage = _apiClient.LastErrorMessage ?? "ログ統計の取得に失敗しました。";
            return;
        }

        await InvokeOnUiThreadAsync(() =>
        {
            StatsTimeZoneBadgeText = $"表示タイムゾーン: {logData.DisplayTimeZone} / 集計: {logData.GeneratedAtDisplay}";
            StatsAccessOkTotalText = $"{logData.AccessSummary.LoginSuccessCount:N0} 件";
            StatsAccessFailTotalText = $"{logData.AccessSummary.LoginFailureCount:N0} 件";
            StatsAccessBlockTotalText = $"{logData.AccessSummary.IpBlockCount:N0} 件";
            StatsAccessAclTotalText = $"{logData.AccessSummary.AclDeniedCount:N0} 件";
            StatsSystemInfoTotalText = $"{logData.SystemSummary.InfoCount + logData.SystemSummary.NoticeCount:N0} 件";
            StatsSystemWarnTotalText = $"{logData.SystemSummary.WarnCount:N0} 件";
            StatsSystemErrTotalText = $"{logData.SystemSummary.ErrorCount + logData.SystemSummary.FatalCount:N0} 件";
            StatsSystemAllTotalText = $"{logData.SystemSummary.TotalEvents:N0} 件";

            AccessStatRows.Clear();
            foreach (DesktopAccessStatRow r in logData.AccessItems)
            {
                string label = r.EventType switch
                {
                    "LOGIN_SUCCESS" => "ログイン成功",
                    "LOGIN_FAILURE" => "ログイン失敗",
                    "IP_BLOCK" => "IP ブロック",
                    "ACL_DENIED" => "ACL 拒否",
                    _ => r.EventType,
                };
                AccessStatRows.Add(new AccessStatDisplayRow(
                    r.Period, label, r.Target, r.Component,
                    r.EventCount.ToString("N0", CultureInfo.InvariantCulture),
                    r.ErrorCount.ToString("N0", CultureInfo.InvariantCulture)));
            }

            SystemStatRows.Clear();
            foreach (DesktopSystemStatRow r in logData.SystemItems)
            {
                SystemStatRows.Add(new SystemStatDisplayRow(
                    r.Period, r.Level, r.Component,
                    r.EventCount.ToString("N0", CultureInfo.InvariantCulture),
                    r.ErrorCount.ToString("N0", CultureInfo.InvariantCulture)));
            }
        });
    });

    /// <summary>
    /// [ExportStatsCsvAsync] 現在のフィルタ条件のまま CSV (UTF-8 BOM 付) を出力します。
    /// </summary>
    [RelayCommand]
    public Task ExportStatsCsvAsync(CancellationToken ct = default) => ExportStatsCoreAsync("csv", ct);

    /// <summary>
    /// [ExportStatsJsonAsync] 現在のフィルタ条件のまま JSON を出力します。
    /// </summary>
    [RelayCommand]
    public Task ExportStatsJsonAsync(CancellationToken ct = default) => ExportStatsCoreAsync("json", ct);

    private Task ExportStatsCoreAsync(string format, CancellationToken ct) => RunSafeAsync(async () =>
    {
        StatsErrorMessage = string.Empty;
        StatsFeedbackMessage = string.Empty;
        string gran = (SelectedStatsGranularity ?? StatsGranularityOptions[0]).Value;
        DesktopBinaryDownloadResult? dl = await _apiClient.ExportStatsAsync(
            format,
            StatsActiveTab,
            gran,
            StatsFromDateText,
            StatsToDateText,
            StatsFilterUser,
            SelectedStatsGroup,
            (SelectedStatsProtocol ?? StatsProtocolOptions[0]).Value,
            StatsFilterKeyword,
            (SelectedStatsLevel ?? StatsLevelOptions[0]).Value,
            ct);
        if (dl is null)
        {
            StatsErrorMessage = _apiClient.LastErrorMessage ?? "統計データのエクスポートに失敗しました。";
            return;
        }

        if (SaveBinaryFileAsync is not null)
        {
            bool saved = await SaveBinaryFileAsync(dl.FileName, dl.ContentBytes);
            if (!saved)
            {
                StatsFeedbackMessage = "統計データの保存をキャンセルしました。";
                return;
            }
        }

        StatsFeedbackMessage = $"統計データ ({dl.FileName}) を {format.ToUpperInvariant()} 形式で出力しました。";
    });
}

