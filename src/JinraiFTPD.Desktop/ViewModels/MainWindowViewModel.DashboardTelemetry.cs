// ============================================================================
// ファイル名 : MainWindowViewModel.DashboardTelemetry.cs
// 機能概要   : Desktop UI ダッシュボードの CPU/メモリ監視・ストレージ容量・動的レイアウト制御ロジック
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-03
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// Desktop UI ダッシュボードの CPU/メモリ・ストレージ容量・動的レイアウト管理を行う partial ViewModel。
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>物理ドライブ一覧表示行。</summary>
    public sealed record PhysicalDriveDisplayRow(
        string DriveLabel,
        string KindAndFs,
        string UsageText,
        string FreeText,
        double UsagePercent,
        string StatusText);

    /// <summary>VFS マウント容量・到達可否一覧表示行。</summary>
    public sealed record VfsMountStorageDisplayRow(
        string VirtualPath,
        string StorageKind,
        string TargetDisplay,
        string CapacityText,
        string UsagePercentText,
        string StatusText);

    /// <summary>動的レイアウト編集アイテム。</summary>
    public sealed partial class DashboardLayoutEditItem(string id, string title, bool visible, int order) : ObservableObject
    {
        public string Id { get; } = id;
        public string Title { get; } = title;
        [ObservableProperty] private bool _visible = visible;
        [ObservableProperty] private int _order = order;
    }

    private static readonly IReadOnlyList<(string Id, string Title)> DefaultDesktopWidgets =
    [
        ("kpi-summary", "サーバー概要 KPI"),
        ("today-stats", "本日の統計サマリー"),
        ("system-telemetry", "CPU・メモリ使用率"),
        ("storage-capacity", "ディスク容量・VFS ストレージ"),
        ("system-log", "SYSTEM LOG"),
        ("traffic-chart", "転送トラフィック"),
        ("server-browser", "SERVER BROWSER & 詳細"),
        ("cluster-status", "クラスタ / 同期状態"),
        ("maintenance", "メンテナンスモード & サーバー制御"),
    ];

    public ObservableCollection<PhysicalDriveDisplayRow> PhysicalDriveRows { get; } = [];
    public ObservableCollection<VfsMountStorageDisplayRow> VfsMountStorageRows { get; } = [];
    public ObservableCollection<DashboardLayoutEditItem> DashboardLayoutItems { get; } = [];

    [ObservableProperty] private string _kpiServerStateText = "取得中";
    [ObservableProperty] private string _kpiActiveConnectionsText = "0";
    [ObservableProperty] private string _kpiActiveTransfersText = "0";
    [ObservableProperty] private string _kpiPqcSessionsText = "0";

    [ObservableProperty] private double _telemetryHostCpuPercent;
    [ObservableProperty] private string _telemetryHostCpuText = "0.0%";
    [ObservableProperty] private double _telemetryHostMemPercent;
    [ObservableProperty] private string _telemetryHostMemText = "0.0%";
    [ObservableProperty] private double _telemetryCombinedCpuPercent;
    [ObservableProperty] private string _telemetryCombinedCpuText = "0.0%";
    [ObservableProperty] private string _telemetryCombinedMemText = "0 B (0.0%)";
    [ObservableProperty] private string _telemetryHostProcText = "CPU 0.0% / メモリ 0 B";
    [ObservableProperty] private string _telemetryEngineBadgeText = "確認中";
    [ObservableProperty] private string _telemetryEngineProcText = "CPU 0.0% / RSS 0 B";
    [ObservableProperty] private string _telemetryUpdatedAtText = "未取得";
    [ObservableProperty] private string _telemetryErrorText = string.Empty;

    [ObservableProperty] private string _storageMetaText = "未取得";
    [ObservableProperty] private string _storageErrorText = string.Empty;
    [ObservableProperty] private bool _isStorageRefreshing;

    [ObservableProperty] private bool _isDashboardLayoutEditing;
    [ObservableProperty] private string _dashboardLayoutFeedbackText = string.Empty;
    [ObservableProperty] private bool _isWidgetKpiVisible = true;
    [ObservableProperty] private bool _isWidgetTodayStatsVisible = true;
    [ObservableProperty] private bool _isWidgetTelemetryVisible = true;
    [ObservableProperty] private bool _isWidgetStorageVisible = true;
    [ObservableProperty] private bool _isWidgetSystemLogVisible = true;
    [ObservableProperty] private bool _isWidgetTrafficVisible = true;
    [ObservableProperty] private bool _isWidgetServerBrowserVisible = true;
    [ObservableProperty] private bool _isWidgetClusterVisible = true;
    [ObservableProperty] private bool _isWidgetMaintenanceVisible = true;

    private CancellationTokenSource? _telemetryPollingCts;
    private CancellationTokenSource? _storagePollingCts;
    private bool _dashboardLayoutLoaded;

    /// <summary>クラスタ概要カードの実効表示可否。</summary>
    public bool ShowDashboardClusterCardWithLayout => ShowDashboardClusterCard && IsWidgetClusterVisible;

    /// <summary>メンテナンス概要カードの実効表示可否。</summary>
    public bool ShowDashboardMaintenanceCardWithLayout => CanAdminister && IsWidgetMaintenanceVisible;

    partial void OnIsWidgetClusterVisibleChanged(bool value) => OnPropertyChanged(nameof(ShowDashboardClusterCardWithLayout));
    partial void OnIsWidgetMaintenanceVisibleChanged(bool value) => OnPropertyChanged(nameof(ShowDashboardMaintenanceCardWithLayout));

    /// <summary>
    /// [UpdateDashboardTelemetryPollingLoop] SCR-010 表示中かつ認証済みの場合に CPU/メモリ・ストレージ分離ポーリングとレイアウト読込を起動します。
    /// </summary>
    private void UpdateDashboardTelemetryPollingLoop()
    {
        CancelAndDisposeCts(ref _telemetryPollingCts);
        CancelAndDisposeCts(ref _storagePollingCts);

        if (!IsAuthenticated || !IsServerConnected || IsConnectionLost ||
            !string.Equals(ActiveScreenId, "SCR-010", StringComparison.Ordinal))
        {
            return;
        }

        if (!_dashboardLayoutLoaded)
        {
            _dashboardLayoutLoaded = true;
            _ = LoadDashboardLayoutAsync();
        }

        var telCts = new CancellationTokenSource();
        _telemetryPollingCts = telCts;
        _ = Task.Run(async () =>
        {
            await RefreshSystemTelemetryAsync(telCts.Token);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
            try
            {
                while (await timer.WaitForNextTickAsync(telCts.Token))
                {
                    if (ActiveScreenId == "SCR-010" && IsAuthenticated && IsWidgetTelemetryVisible)
                    {
                        await RefreshSystemTelemetryAsync(telCts.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        }, telCts.Token);

        var storageCts = new CancellationTokenSource();
        _storagePollingCts = storageCts;
        _ = Task.Run(async () =>
        {
            await RefreshStorageTelemetryCoreAsync(forceRefresh: false, storageCts.Token);
            if (IsWidgetTodayStatsVisible)
            {
                await RefreshTodayStatsSummaryAsync(storageCts.Token);
            }
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
            try
            {
                while (await timer.WaitForNextTickAsync(storageCts.Token))
                {
                    if (ActiveScreenId == "SCR-010" && IsAuthenticated)
                    {
                        if (IsWidgetStorageVisible) await RefreshStorageTelemetryCoreAsync(forceRefresh: false, storageCts.Token);
                        if (IsWidgetTodayStatsVisible) await RefreshTodayStatsSummaryAsync(storageCts.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        }, storageCts.Token);
    }

    /// <summary>
    /// [ApplyDashboardKpiFromSnapshot] スナップショット情報から Desktop KPI カードの表示値を更新します。
    /// </summary>
    private void ApplyDashboardKpiFromSnapshot(DesktopDashboardServerInfo srv)
    {
        KpiServerStateText = srv.ServerState == "running" ? "稼働中" : "停止 / 未接続";
        KpiActiveConnectionsText = srv.ActiveConnections.ToString();
        KpiActiveTransfersText = srv.ActiveTransfers.ToString();
        KpiPqcSessionsText = srv.PostQuantumSessionCount.ToString();
    }

    /// <summary>
    /// [RefreshSystemTelemetryAsync] CPU / メモリ軽量 API を取得して Desktop UI プロパティへ反映します。
    /// </summary>
    public async Task RefreshSystemTelemetryAsync(CancellationToken ct = default)
    {
        try
        {
            DesktopSystemTelemetry? data = await _apiClient.GetSystemTelemetryAsync(ct);
            if (data is null)
            {
                return;
            }

            await InvokeOnUiThreadAsync(() =>
            {
                TelemetryErrorText = string.Empty;
                TelemetryHostCpuPercent = data.Host.CpuUsagePercent;
                TelemetryHostCpuText = $"{data.Host.CpuUsagePercent:0.0}%";
                TelemetryHostMemPercent = data.Host.MemoryUsagePercent;
                TelemetryHostMemText = $"{data.Host.MemoryUsagePercent:0.0}% ({FormatTelemetryBytes(data.Host.MemoryUsedBytes)} / {FormatTelemetryBytes(data.Host.MemoryTotalBytes)})";
                TelemetryCombinedCpuPercent = data.Process.Combined.CpuUsagePercent;
                TelemetryCombinedCpuText = $"{data.Process.Combined.CpuUsagePercent:0.0}%";
                TelemetryCombinedMemText = $"{FormatTelemetryBytes(data.Process.Combined.MemoryBytes)} ({data.Process.Combined.MemoryUsagePercentOfHost:0.0}%)";

                string hostPidSuffix = data.Process.Host.Pid is int hPid ? $" (PID {hPid})" : string.Empty;
                TelemetryHostProcText = $"CPU {data.Process.Host.CpuUsagePercent:0.0}% / メモリ {FormatTelemetryBytes(data.Process.Host.MemoryBytes)}{hostPidSuffix}";

                DesktopEngineProcessResourceMetrics eng = data.Process.Engine;
                TelemetryEngineBadgeText = eng.Connected ? "接続中" : "未接続";
                string engPidSuffix = eng.Pid is int ePid ? $" (PID {ePid})" : string.Empty;
                TelemetryEngineProcText = eng.Connected
                    ? $"CPU {eng.CpuUsagePercent:0.0}% / RSS {FormatTelemetryBytes(eng.MemoryBytes)}{engPidSuffix}"
                    : "未接続 (CPU 0.0% / RSS 0 B)";
                TelemetryUpdatedAtText = $"更新: {data.TimestampUtc.ToLocalTime():HH:mm:ss} ({data.ProcessorCount} 論理コア)";
            });
        }
        catch (OperationCanceledException)
        {
            // Cancelled
        }
        catch
        {
            await InvokeOnUiThreadAsync(() => TelemetryErrorText = "CPU / メモリ情報の取得に失敗しました。");
        }
    }

    /// <summary>
    /// [RefreshStorageTelemetryAsync] 手動「更新」ボタンからキャッシュをバイパスしてストレージ容量を再計測します。
    /// </summary>
    [RelayCommand]
    public Task RefreshStorageTelemetryAsync(CancellationToken ct = default) =>
        RefreshStorageTelemetryCoreAsync(forceRefresh: true, ct);

    /// <summary>
    /// [RefreshStorageTelemetryCoreAsync] ストレージ容量 API を呼び出して物理ドライブ・VFS マウント一覧を更新します。
    /// </summary>
    private async Task RefreshStorageTelemetryCoreAsync(bool forceRefresh, CancellationToken ct)
    {
        if (IsStorageRefreshing)
        {
            return;
        }

        await InvokeOnUiThreadAsync(() => IsStorageRefreshing = true);
        try
        {
            DesktopStorageTelemetry? data = await _apiClient.GetStorageTelemetryAsync(forceRefresh, ct);
            if (data is null)
            {
                return;
            }

            await InvokeOnUiThreadAsync(() =>
            {
                StorageErrorText = string.Empty;
                string cacheTag = data.FromCache ? "キャッシュ" : "最新計測";
                StorageMetaText = $"取得: {data.SampledAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} ({cacheTag} / キャッシュ {data.CacheSeconds} 秒・SMB タイムアウト {data.SmbTimeoutSeconds} 秒)";

                PhysicalDriveRows.Clear();
                foreach (DesktopPhysicalDriveTelemetry d in data.PhysicalDrives)
                {
                    string kindFs = string.Join(" / ", new[] { d.DriveType, d.FileSystem }.Where(static s => !string.IsNullOrWhiteSpace(s)));
                    string statusTxt = !d.Reachable ? "取得不可" : (d.Status == "HIGH" ? "容量注意" : "正常");
                    PhysicalDriveRows.Add(new PhysicalDriveDisplayRow(
                        DriveLabel: string.IsNullOrWhiteSpace(d.Label) ? d.DriveKey : d.Label,
                        KindAndFs: string.IsNullOrWhiteSpace(kindFs) ? "-" : kindFs,
                        UsageText: d.Reachable ? $"{FormatTelemetryBytes(d.UsedBytes)} / {FormatTelemetryBytes(d.TotalBytes)}" : "-",
                        FreeText: d.Reachable ? FormatTelemetryBytes(d.FreeBytes) : "-",
                        UsagePercent: d.UsagePercent,
                        StatusText: statusTxt));
                }

                VfsMountStorageRows.Clear();
                foreach (DesktopVfsMountStorageTelemetry m in data.VfsMounts)
                {
                    string statusTxt = m.Reachable
                        ? (m.Status == "HIGH" ? "容量注意" : "到達可能")
                        : (m.Status == "TIMEOUT" || m.ErrorCode == "TIMEOUT"
                            ? (m.ErrorMessage ?? "タイムアウト")
                            : (m.ErrorMessage ?? "到達不可"));
                    string capTxt = m.Reachable && m.TotalBytes is long total && m.FreeBytes is long free
                        ? $"{FormatTelemetryBytes(free)} / {FormatTelemetryBytes(total)}"
                        : "-";
                    string pctTxt = m.Reachable && m.UsagePercent is double pct ? $"{pct:0.0}%" : "-";
                    VfsMountStorageRows.Add(new VfsMountStorageDisplayRow(
                        VirtualPath: m.VirtualPath,
                        StorageKind: m.StorageKind,
                        TargetDisplay: m.TargetDisplay,
                        CapacityText: capTxt,
                        UsagePercentText: pctTxt,
                        StatusText: statusTxt));
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Cancelled
        }
        catch
        {
            await InvokeOnUiThreadAsync(() => StorageErrorText = "ディスク容量情報の取得に失敗しました。");
        }
        finally
        {
            await InvokeOnUiThreadAsync(() => IsStorageRefreshing = false);
        }
    }

    /// <summary>
    /// [ToggleDashboardLayoutEdit] レイアウト編集パネルの表示・非表示を切り替えます。
    /// </summary>
    [RelayCommand]
    public void ToggleDashboardLayoutEdit()
    {
        IsDashboardLayoutEditing = !IsDashboardLayoutEditing;
        if (IsDashboardLayoutEditing && DashboardLayoutItems.Count == 0)
        {
            ApplyDesktopLayout(new DesktopDashboardLayout(
                1,
                DefaultDesktopWidgets.Select((w, idx) => new DesktopDashboardLayoutWidget(w.Id, true, idx)).ToArray()));
        }
    }

    /// <summary>
    /// [MoveDashboardWidgetUp] レイアウト編集リスト内で指定ウィジェットを 1 つ上へ移動します。
    /// </summary>
    [RelayCommand]
    public void MoveDashboardWidgetUp(DashboardLayoutEditItem? item)
    {
        if (item is null) return;
        int idx = DashboardLayoutItems.IndexOf(item);
        if (idx <= 0) return;
        DashboardLayoutItems.Move(idx, idx - 1);
        ReindexLayoutItems();
    }

    /// <summary>
    /// [MoveDashboardWidgetDown] レイアウト編集リスト内で指定ウィジェットを 1 つ下へ移動します。
    /// </summary>
    [RelayCommand]
    public void MoveDashboardWidgetDown(DashboardLayoutEditItem? item)
    {
        if (item is null) return;
        int idx = DashboardLayoutItems.IndexOf(item);
        if (idx < 0 || idx >= DashboardLayoutItems.Count - 1) return;
        DashboardLayoutItems.Move(idx, idx + 1);
        ReindexLayoutItems();
    }

    /// <summary>
    /// [LoadDashboardLayoutAsync] 保存済みダッシュボードレイアウトを取得して Desktop UI へ反映します。
    /// </summary>
    public async Task LoadDashboardLayoutAsync(CancellationToken ct = default)
    {
        DesktopDashboardLayout? layout = await _apiClient.GetDashboardLayoutAsync(ct);
        if (layout is null)
        {
            return;
        }

        await InvokeOnUiThreadAsync(() => ApplyDesktopLayout(layout));
    }

    /// <summary>
    /// [SaveDashboardLayoutAsync] 編集中のウィジェット表示・順序をサーバーへ保存します。
    /// </summary>
    [RelayCommand]
    public Task SaveDashboardLayoutAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ReindexLayoutItems();
        var payload = new DesktopDashboardLayout(
            SchemaVersion: 1,
            Widgets: DashboardLayoutItems.Select(x => new DesktopDashboardLayoutWidget(x.Id, x.Visible, x.Order)).ToArray(),
            IgnoredStorageMounts: _ignoredStorageMounts);
        DesktopDashboardLayout? saved = await _apiClient.SaveDashboardLayoutAsync(payload, ct);
        if (saved is null)
        {
            DashboardLayoutFeedbackText = "レイアウトの保存に失敗しました。";
            return;
        }

        await InvokeOnUiThreadAsync(() =>
        {
            ApplyDesktopLayout(saved);
            IsDashboardLayoutEditing = false;
            DashboardLayoutFeedbackText = "レイアウトを保存しました。";
        });
    });

    /// <summary>
    /// [ResetDashboardLayoutAsync] ダッシュボードレイアウトを初期配置へ戻します。
    /// </summary>
    [RelayCommand]
    public Task ResetDashboardLayoutAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopDashboardLayout? reset = await _apiClient.ResetDashboardLayoutAsync(ct);
        if (reset is null)
        {
            DashboardLayoutFeedbackText = "初期配置への復元に失敗しました。";
            return;
        }

        await InvokeOnUiThreadAsync(() =>
        {
            ApplyDesktopLayout(reset);
            DashboardLayoutFeedbackText = "初期配置に戻しました。";
        });
    });

    private IReadOnlyList<string>? _ignoredStorageMounts;

    /// <summary>
    /// [ApplyDesktopLayout] サーバーから取得したレイアウト定義を編集リストおよび各セクション表示状態へ適用します。
    /// </summary>
    private void ApplyDesktopLayout(DesktopDashboardLayout layout)
    {
        _ignoredStorageMounts = layout.IgnoredStorageMounts is not null
            ? layout.IgnoredStorageMounts.ToArray()
            : [];
        Dictionary<string, string> titleMap = DefaultDesktopWidgets.ToDictionary(static x => x.Id, static x => x.Title, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<DashboardLayoutEditItem>();

        foreach (DesktopDashboardLayoutWidget w in layout.Widgets.OrderBy(static x => x.Order))
        {
            if (!titleMap.TryGetValue(w.Id, out string? title) || !seen.Add(w.Id))
            {
                continue;
            }
            ordered.Add(new DashboardLayoutEditItem(w.Id, title, w.Visible, ordered.Count));
        }

        foreach ((string id, string title) in DefaultDesktopWidgets)
        {
            if (seen.Add(id))
            {
                ordered.Add(new DashboardLayoutEditItem(id, title, visible: true, ordered.Count));
            }
        }

        DashboardLayoutItems.Clear();
        foreach (DashboardLayoutEditItem item in ordered)
        {
            DashboardLayoutItems.Add(item);
            SetWidgetVisibilityFlag(item.Id, item.Visible);
        }
    }

    /// <summary>
    /// [SetWidgetVisibilityFlag] ウィジェット ID に対応する Desktop 表示フラグを更新します。
    /// </summary>
    private void SetWidgetVisibilityFlag(string id, bool visible)
    {
        switch (id)
        {
            case "kpi-summary": IsWidgetKpiVisible = visible; break;
            case "today-stats": IsWidgetTodayStatsVisible = visible; break;
            case "system-telemetry": IsWidgetTelemetryVisible = visible; break;
            case "storage-capacity": IsWidgetStorageVisible = visible; break;
            case "system-log": IsWidgetSystemLogVisible = visible; break;
            case "traffic-chart": IsWidgetTrafficVisible = visible; break;
            case "server-browser": IsWidgetServerBrowserVisible = visible; break;
            case "cluster-status": IsWidgetClusterVisible = visible; break;
            case "maintenance": IsWidgetMaintenanceVisible = visible; break;
        }
    }

    /// <summary>
    /// [ReindexLayoutItems] 編集リストの順序を 0 始まりの連番へ揃え、各表示フラグへ反映します。
    /// </summary>
    private void ReindexLayoutItems()
    {
        for (int i = 0; i < DashboardLayoutItems.Count; i++)
        {
            DashboardLayoutItems[i].Order = i;
            SetWidgetVisibilityFlag(DashboardLayoutItems[i].Id, DashboardLayoutItems[i].Visible);
        }
    }

    /// <summary>
    /// [FormatTelemetryBytes] バイト値を人間が読みやすい単位 (B / KB / MB / GB / TB) へ整形します。
    /// </summary>
    private static string FormatTelemetryBytes(long bytes)
    {
        double val = Math.Max(0, bytes);
        if (val >= 1024.0 * 1024 * 1024 * 1024) return $"{val / (1024.0 * 1024 * 1024 * 1024):0.00} TB";
        if (val >= 1024.0 * 1024 * 1024) return $"{val / (1024.0 * 1024 * 1024):0.00} GB";
        if (val >= 1024.0 * 1024) return $"{val / (1024.0 * 1024):0.0} MB";
        if (val >= 1024.0) return $"{val / 1024.0:0.0} KB";
        return $"{val:0} B";
    }
}

