// ============================================================================
// ファイル名 : MainWindowViewModel.Dashboard.cs
// 機能概要   : ダッシュボード監視・トラフィック履歴グラフ・ライブログ・セッション/転送制御ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2027-01-02
// ============================================================================

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// ダッシュボード監視・トラフィック履歴グラフ・ライブログ・セッション/転送制御ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    // SCR-010 3-Pane Dashboard
    /// <summary>
    /// [DashboardIntervalOption] ダッシュボード自動更新間隔の選択肢を表します。
    /// </summary>
    /// <param name="Seconds">更新間隔（秒）。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardIntervalOption(int Seconds, string Label);
    /// <summary>
    /// [DashboardLogLevelOption] ダッシュボードログのフィルタレベル選択肢を表します。
    /// </summary>
    /// <param name="Level">ログレベル文字列。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardLogLevelOption(string Level, string Label);
    /// <summary>
    /// [DashboardLogDisplayItem] ダッシュボードのログ一覧に表示する1件分の項目を表します。
    /// </summary>
    /// <param name="Id">ログエントリID。</param>
    /// <param name="TimestampText">ローカル時刻文字列。</param>
    /// <param name="LevelText">整形済みログレベル文字列。</param>
    /// <param name="LevelBrush">レベルに応じた表示ブラシ。</param>
    /// <param name="CategoryText">カテゴリ表示文字列。</param>
    /// <param name="Message">ログメッセージ本文。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardLogDisplayItem(
        long Id,
        string TimestampText,
        string LevelText,
        Avalonia.Media.IBrush LevelBrush,
        string CategoryText,
        string Message);
    /// <summary>
    /// [DashboardTreeNodeItem] ダッシュボードの接続ツリーノードを表します。
    /// </summary>
    /// <param name="NodeType">ノード種別（server、summary、client）。</param>
    /// <param name="DisplayText">ノード表示テキスト。</param>
    /// <param name="SessionToken">クライアントノードの場合のセッショントークン（それ以外は null）。</param>
    /// <param name="IsPostQuantumKeyExchange">耐量子ハイブリッド鍵交換が成立しているクライアントセッションかどうか。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardTreeNodeItem(string NodeType, string DisplayText, string? SessionToken, bool IsPostQuantumKeyExchange = false);
    /// <summary>
    /// [DashboardPropertyRow] ダッシュボードインスペクタに表示するプロパティ行を表します。
    /// </summary>
    /// <param name="SettingKey">項目名。</param>
    /// <param name="SettingValue">項目値。</param>
    /// <param name="IsPostQuantumBadge">値横に「PQC ハイブリッド」バッジを表示するかどうか。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public sealed record DashboardPropertyRow(string SettingKey, string SettingValue, bool IsPostQuantumBadge = false);

    /// <summary>
    /// [TrafficRangeOption] トラフィックグラフの表示レンジ選択肢を表します。
    /// </summary>
    /// <param name="Seconds">表示秒数（60 / 300 / 600）。</param>
    /// <param name="Label">表示ラベル。</param>
    public sealed record TrafficRangeOption(int Seconds, string Label);

    private static readonly Avalonia.Media.IBrush BrushInfo = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x38, 0xBD, 0xF8));
    private static readonly Avalonia.Media.IBrush BrushNotice = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0x22, 0xC5, 0x5E));
    private static readonly Avalonia.Media.IBrush BrushWarn = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xF5, 0x9E, 0x0B));
    private static readonly Avalonia.Media.IBrush BrushError = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xEF, 0x44, 0x44));

    public IReadOnlyList<DashboardIntervalOption> DashboardIntervalOptions { get; } =
    [
        new(2, "2秒"),
        new(5, "5秒"),
        new(10, "10秒"),
    ];
    public IReadOnlyList<DashboardIntervalOption> TrafficIntervalOptions { get; } =
    [
        new(1, "1秒"),
        new(2, "2秒"),
        new(5, "5秒"),
        new(10, "10秒"),
    ];
    public IReadOnlyList<TrafficRangeOption> TrafficRangeOptions { get; } =
    [
        new(60, "1分"),
        new(300, "5分"),
        new(600, "10分"),
    ];
    public IReadOnlyList<DashboardLogLevelOption> DashboardLogLevelOptions { get; } =
    [
        new("INFO", "INFO (操作・ログイン・警告・エラー)"),
        new("NOTICE", "NOTICE (ログイン・警告・エラー)"),
        new("WARN", "WARN (異常・エラーのみ)"),
        new("ERROR", "ERROR (エラーのみ)"),
    ];
    public ObservableCollection<DashboardLogDisplayItem> DashboardLogDisplayItems { get; } = [];
    public ObservableCollection<DashboardTreeNodeItem> DashboardTreeNodes { get; } = [];
    public ObservableCollection<DashboardTreeNodeItem> SelectedDashboardTreeNodes { get; } = [];
    public ObservableCollection<DashboardPropertyRow> DashboardInspectorRows { get; } = [];

    [ObservableProperty] private string _dashboardSummary = "未取得";
    [ObservableProperty] private bool _dashboardAutoRefresh = true;
    [ObservableProperty] private DashboardIntervalOption? _selectedDashboardInterval;
    [ObservableProperty] private DashboardLogLevelOption? _selectedDashboardLogLevel;
    [ObservableProperty] private bool _dashboardAutoScroll = true;
    [ObservableProperty] private string _dashboardLogsText = string.Empty;
    [ObservableProperty] private DashboardLogDisplayItem? _selectedDashboardLogItem;
    [ObservableProperty] private DashboardTreeNodeItem? _selectedDashboardTreeNode;
    [ObservableProperty] private string _dashboardInspectorTitle = "サーバー詳細ステータス";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanKickSelectedSessions))]
    private bool _hasSelectedClientNode;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DashboardKickButtonText))]
    [NotifyPropertyChangedFor(nameof(CanKickSelectedSessions))]
    private int _selectedClientCount;
    [ObservableProperty] private string _disconnectSessionId = string.Empty;
    [ObservableProperty] private string _cancelTransferId = string.Empty;

    /// <summary>現在選択中のクライアントセッション ID 一覧を取得します。</summary>
    public IReadOnlyCollection<string> SelectedClientSessionTokens => _selectedClientTokens;

    /// <summary>現在操作可能かつ 1 件以上のクライアントセッションが選択されているかを返します。</summary>
    public bool CanKickSelectedSessions => CanOperate && HasSelectedClientNode;

    /// <summary>選択件数に応じた強制切断ボタン・メニュー文言を返します。</summary>
    public string DashboardKickButtonText =>
        SelectedClientCount >= 2
            ? $"セッション強制切断 (Kick / {SelectedClientCount} 件)"
            : "セッション強制切断 (Kick)";

    [ObservableProperty] private bool _trafficAutoRefresh = true;
    [ObservableProperty] private DashboardIntervalOption? _selectedTrafficInterval;
    [ObservableProperty] private TrafficRangeOption? _selectedTrafficRange;
    [ObservableProperty] private string _trafficOutRateText = "0.00 KB/s";
    [ObservableProperty] private string _trafficInRateText = "0.00 KB/s";
    [ObservableProperty] private string _trafficTotalOutText = "0.00 KB";
    [ObservableProperty] private string _trafficTotalInText = "0.00 KB";
    [ObservableProperty] private Avalonia.Points _outLinePoints = new();
    [ObservableProperty] private Avalonia.Points _outAreaPoints = new();
    [ObservableProperty] private Avalonia.Points _inLinePoints = new();
    [ObservableProperty] private Avalonia.Points _inAreaPoints = new();
    [ObservableProperty] private string _trafficYTick4 = "10.0 KB/s";
    [ObservableProperty] private string _trafficYTick3 = "7.50 KB/s";
    [ObservableProperty] private string _trafficYTick2 = "5.00 KB/s";
    [ObservableProperty] private string _trafficYTick1 = "2.50 KB/s";
    [ObservableProperty] private string _trafficYTick0 = "0 KB/s";
    [ObservableProperty] private string _trafficXTick0 = "--:--:--";
    [ObservableProperty] private string _trafficXTick1 = "--:--:--";
    [ObservableProperty] private string _trafficXTick2 = "--:--:--";
    [ObservableProperty] private string _trafficXTick3 = "--:--:--";
    [ObservableProperty] private string _trafficXTick4 = "--:--:--";

    private readonly List<DesktopDashboardLogEntry> _dashboardLogEntries = [];
    private readonly HashSet<string> _selectedClientTokens = new(StringComparer.Ordinal);
    private bool _isRebuildingDashboardTree;
    private long _dashboardLastLogId;
    private string? _selectedClientToken;
    private DesktopDashboardSnapshot? _lastDashboardSnapshot;
    private DesktopTrafficHistory? _lastTrafficHistory;
    private CancellationTokenSource? _dashboardPollingCts;
    private CancellationTokenSource? _trafficPollingCts;


    /// <summary>
    /// [OnDashboardAutoRefreshChanged] ダッシュボード自動更新の有効・無効変更時にポーリングループを再構成します。
    /// </summary>
    /// <param name="value">新しい自動更新フラグ。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    partial void OnDashboardAutoRefreshChanged(bool value) => UpdateDashboardPollingLoop();

    /// <summary>
    /// [OnSelectedDashboardIntervalChanged] 更新間隔の選択変更時にダッシュボードポーリングループを再起動します。
    /// </summary>
    /// <param name="value">選択された更新間隔オプション。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    partial void OnSelectedDashboardIntervalChanged(DashboardIntervalOption? value) => UpdateDashboardPollingLoop();

    /// <summary>
    /// [OnSelectedDashboardLogLevelChanged] ログフィルタレベル変更時に表示用ログ一覧を再構築します。
    /// </summary>
    /// <param name="value">選択されたログレベルオプション。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    partial void OnSelectedDashboardLogLevelChanged(DashboardLogLevelOption? value) => RebuildDashboardLogDisplayItems();

    /// <summary>
    /// [OnSelectedDashboardTreeNodesChanged] SERVER BROWSER の複数選択集合変更時に選択セッション一覧とインスペクタを同期します。
    /// </summary>
    private void OnSelectedDashboardTreeNodesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_isRebuildingDashboardTree) return;

        var selectedClients = SelectedDashboardTreeNodes
            .Where(n => n.NodeType == "client" && !string.IsNullOrEmpty(n.SessionToken))
            .Select(n => n.SessionToken!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        _selectedClientTokens.Clear();
        foreach (string token in selectedClients)
        {
            _selectedClientTokens.Add(token);
        }

        if (selectedClients.Count == 0)
        {
            _selectedClientToken = null;
        }
        else if (SelectedDashboardTreeNode?.NodeType == "client"
                 && !string.IsNullOrEmpty(SelectedDashboardTreeNode.SessionToken)
                 && _selectedClientTokens.Contains(SelectedDashboardTreeNode.SessionToken))
        {
            _selectedClientToken = SelectedDashboardTreeNode.SessionToken;
        }
        else
        {
            _selectedClientToken = selectedClients[^1];
        }

        SelectedClientCount = _selectedClientTokens.Count;
        HasSelectedClientNode = SelectedClientCount > 0;
        RebuildDashboardInspector();
    }

    /// <summary>
    /// [OnSelectedDashboardTreeNodeChanged] 接続ツリーの単一選択ノード変更時にインスペクタ表示を切り替えます。
    /// </summary>
    /// <param name="value">選択されたツリーノード項目。</param>
    /// <remarks>
    /// 注意点：複数選択コレクション未同期（単体テスト等からの直接代入）にも後方互換対応します。
    /// </remarks>
    partial void OnSelectedDashboardTreeNodeChanged(DashboardTreeNodeItem? value)
    {
        if (_isRebuildingDashboardTree || value is null) return;

        if (SelectedDashboardTreeNodes.Count == 0)
        {
            _selectedClientTokens.Clear();
            if (value.NodeType == "client" && !string.IsNullOrEmpty(value.SessionToken))
            {
                _selectedClientTokens.Add(value.SessionToken);
                _selectedClientToken = value.SessionToken;
            }
            else
            {
                _selectedClientToken = null;
            }
        }
        else if (value.NodeType == "client"
                 && !string.IsNullOrEmpty(value.SessionToken)
                 && _selectedClientTokens.Contains(value.SessionToken))
        {
            _selectedClientToken = value.SessionToken;
        }
        else if (_selectedClientTokens.Count == 0)
        {
            _selectedClientToken = null;
        }

        SelectedClientCount = _selectedClientTokens.Count;
        HasSelectedClientNode = SelectedClientCount > 0;
        RebuildDashboardInspector();
    }

    /// <summary>
    /// [UpdateDashboardPollingLoop] 認証状態と自動更新設定に応じてバックグラウンドのダッシュボード更新ループを開始または停止します。
    /// </summary>
    /// <remarks>
    /// 注意点：既存の CancellationTokenSource をキャンセル・破棄してから新規ループを起動します。
    /// </remarks>
    private void UpdateDashboardPollingLoop()
    {
        CancelAndDisposeCts(ref _dashboardPollingCts);

        if (!IsAuthenticated || !DashboardAutoRefresh || !IsServerConnected || IsConnectionLost ||
            !string.Equals(ActiveScreenId, "SCR-010", StringComparison.Ordinal))
        {
            UpdateTrafficPollingLoop();
            UpdateDashboardTelemetryPollingLoop();
            return;
        }

        int sec = SelectedDashboardInterval?.Seconds ?? 2;
        var cts = new CancellationTokenSource();
        _dashboardPollingCts = cts;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(sec));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    if (ActiveScreenId == "SCR-010" && IsAuthenticated)
                    {
                        await RefreshDashboardAsync(cts.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        }, cts.Token);

        UpdateTrafficPollingLoop();
        UpdateDashboardTelemetryPollingLoop();
    }

    partial void OnTrafficAutoRefreshChanged(bool value) => UpdateTrafficPollingLoop();

    partial void OnSelectedTrafficIntervalChanged(DashboardIntervalOption? value) => UpdateTrafficPollingLoop();

    partial void OnSelectedTrafficRangeChanged(TrafficRangeOption? value)
    {
        if (IsAuthenticated && IsServerConnected && string.Equals(ActiveScreenId, "SCR-010", StringComparison.Ordinal))
        {
            _ = RefreshTrafficHistoryAsync();
        }
    }

    /// <summary>
    /// [UpdateTrafficPollingLoop] 認証状態・表示画面・トラフィック自動更新設定に応じてトラフィックグラフ更新ループを開始または停止します。
    /// </summary>
    private void UpdateTrafficPollingLoop()
    {
        CancelAndDisposeCts(ref _trafficPollingCts);

        if (!IsAuthenticated || !TrafficAutoRefresh || !IsServerConnected || IsConnectionLost ||
            !string.Equals(ActiveScreenId, "SCR-010", StringComparison.Ordinal))
        {
            return;
        }

        int sec = SelectedTrafficInterval?.Seconds ?? 2;
        var cts = new CancellationTokenSource();
        _trafficPollingCts = cts;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(sec));
            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token))
                {
                    if (ActiveScreenId == "SCR-010" && IsAuthenticated)
                    {
                        await RefreshTrafficHistoryAsync(cts.Token);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped
            }
        }, cts.Token);
    }

    /// <summary>
    /// [RefreshTrafficHistoryAsync] 管理 API からトラフィック履歴を取得し、サマリ表示および折れ線グラフ座標を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task RefreshTrafficHistoryAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        int seconds = SelectedTrafficRange?.Seconds ?? 300;
        DesktopTrafficHistory? history = await _apiClient.GetTrafficHistoryAsync(seconds, ct);
        if (history is null) return;

        await InvokeOnUiThreadAsync(() =>
        {
            _lastTrafficHistory = history;
            TrafficOutRateText = FormatTransferRate(history.CurrentOutBytesPerSec);
            TrafficInRateText = FormatTransferRate(history.CurrentInBytesPerSec);
            TrafficTotalOutText = FormatBytes(history.TotalOutBytes);
            TrafficTotalInText = FormatBytes(history.TotalInBytes);
            RebuildTrafficChartGeometry();
        });
    });

    private static string FormatTransferRate(double bytesPerSec)
    {
        if (double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec) || bytesPerSec <= 0)
        {
            return "0.00 KB/s";
        }
        if (bytesPerSec >= 1024d * 1024d)
        {
            return $"{bytesPerSec / (1024d * 1024d):F2} MB/s";
        }
        if (bytesPerSec >= 1024d)
        {
            return $"{bytesPerSec / 1024d:F2} KB/s";
        }
        return $"{bytesPerSec:F0} B/s";
    }

    private static (double MaxBps, string Unit, double Divisor) ComputeTrafficScale(double maxObservedBps)
    {
        if (double.IsNaN(maxObservedBps) || double.IsInfinity(maxObservedBps) || maxObservedBps <= 0)
        {
            return (10d * 1024d, "KB/s", 1024d);
        }

        string unit;
        double divisor;
        if (maxObservedBps >= 1024d * 1024d)
        {
            unit = "MB/s";
            divisor = 1024d * 1024d;
        }
        else if (maxObservedBps >= 1024d)
        {
            unit = "KB/s";
            divisor = 1024d;
        }
        else
        {
            unit = "B/s";
            divisor = 1d;
        }

        double scaled = maxObservedBps / divisor;
        double magnitude = Math.Pow(10d, Math.Floor(Math.Log10(Math.Max(scaled, 1e-6))));
        double normalized = scaled / magnitude;
        double niceNorm = normalized switch
        {
            <= 1d => 1d,
            <= 2d => 2d,
            <= 2.5d => 2.5d,
            <= 5d => 5d,
            _ => 10d,
        };
        double ceiling = Math.Max(divisor == 1024d ? 10d : 1d, niceNorm * magnitude);
        return (ceiling * divisor, unit, divisor);
    }

    private static string FormatTrafficTick(double bps, string unit, double divisor)
    {
        if (bps <= 0) return $"0 {unit}";
        double val = bps / divisor;
        if (val >= 100d) return $"{val:F0} {unit}";
        if (val >= 10d) return $"{val:F1} {unit}";
        return $"{val:F2} {unit}";
    }

    /// <summary>
    /// [RebuildTrafficChartGeometry] 保持中のトラフィック履歴から Avalonia Canvas 向けの折れ線・エリア座標および X/Y 軸目盛り文字列を再計算します。
    /// </summary>
    private void RebuildTrafficChartGeometry()
    {
        const double width = 720d;
        const double height = 160d;

        IReadOnlyList<DesktopTrafficPoint> raw = _lastTrafficHistory?.Points ?? [];
        if (raw.Count == 0)
        {
            OutLinePoints = new();
            OutAreaPoints = new();
            InLinePoints = new();
            InAreaPoints = new();
            TrafficYTick4 = "10.0 KB/s";
            TrafficYTick3 = "7.50 KB/s";
            TrafficYTick2 = "5.00 KB/s";
            TrafficYTick1 = "2.50 KB/s";
            TrafficYTick0 = "0 KB/s";
            TrafficXTick0 = "--:--:--";
            TrafficXTick1 = "--:--:--";
            TrafficXTick2 = "--:--:--";
            TrafficXTick3 = "--:--:--";
            TrafficXTick4 = "--:--:--";
            return;
        }

        IReadOnlyList<DesktopTrafficPoint> pts = raw.Count == 1 ? [raw[0], raw[0]] : raw;
        double maxObs = 0;
        foreach (DesktopTrafficPoint p in pts)
        {
            if (p.OutBytesPerSec > maxObs) maxObs = p.OutBytesPerSec;
            if (p.InBytesPerSec > maxObs) maxObs = p.InBytesPerSec;
        }

        (double maxBps, string unit, double divisor) = ComputeTrafficScale(maxObs);
        TrafficYTick4 = FormatTrafficTick(maxBps, unit, divisor);
        TrafficYTick3 = FormatTrafficTick(maxBps * 0.75d, unit, divisor);
        TrafficYTick2 = FormatTrafficTick(maxBps * 0.50d, unit, divisor);
        TrafficYTick1 = FormatTrafficTick(maxBps * 0.25d, unit, divisor);
        TrafficYTick0 = FormatTrafficTick(0d, unit, divisor);

        int lastIdx = pts.Count - 1;
        TrafficXTick0 = FormatUiDateTime(pts[0].TimestampUtc, "HH:mm:ss");
        TrafficXTick1 = FormatUiDateTime(pts[lastIdx / 4].TimestampUtc, "HH:mm:ss");
        TrafficXTick2 = FormatUiDateTime(pts[lastIdx / 2].TimestampUtc, "HH:mm:ss");
        TrafficXTick3 = FormatUiDateTime(pts[(lastIdx * 3) / 4].TimestampUtc, "HH:mm:ss");
        TrafficXTick4 = FormatUiDateTime(pts[lastIdx].TimestampUtc, "HH:mm:ss");

        var outLine = new Avalonia.Points();
        var outArea = new Avalonia.Points { new Avalonia.Point(0, height) };
        var inLine = new Avalonia.Points();
        var inArea = new Avalonia.Points { new Avalonia.Point(0, height) };

        for (int i = 0; i < pts.Count; i++)
        {
            double x = pts.Count <= 1 ? 0 : (i / (double)(pts.Count - 1)) * width;
            double yOut = height - (Math.Clamp(pts[i].OutBytesPerSec, 0, maxBps) / maxBps) * height;
            double yIn = height - (Math.Clamp(pts[i].InBytesPerSec, 0, maxBps) / maxBps) * height;

            outLine.Add(new Avalonia.Point(x, yOut));
            outArea.Add(new Avalonia.Point(x, yOut));
            inLine.Add(new Avalonia.Point(x, yIn));
            inArea.Add(new Avalonia.Point(x, yIn));
        }

        outArea.Add(new Avalonia.Point(width, height));
        inArea.Add(new Avalonia.Point(width, height));

        OutLinePoints = outLine;
        OutAreaPoints = outArea;
        InLinePoints = inLine;
        InAreaPoints = inArea;
    }

    /// <summary>
    /// [ClearDashboardLogs] 保持しているダッシュボードログおよび画面表示をすべてクリアします。
    /// </summary>
    /// <remarks>
    /// 注意点：サーバー側のログ自体は削除されません。
    /// </remarks>
    [RelayCommand]
    public void ClearDashboardLogs()
    {
        _dashboardLogEntries.Clear();
        DashboardLogDisplayItems.Clear();
        DashboardLogsText = string.Empty;
    }

    /// <summary>
    /// [RefreshDashboardAsync] 管理APIから最新のダッシュボードスナップショットを取得し、UI状態を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：UIコレクションおよびプロパティの更新は UI スレッドへマーシャリングして実行します。
    /// </remarks>
    [RelayCommand]
    public Task RefreshDashboardAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopDashboardSnapshot? snap = await _apiClient.GetDashboardSnapshotAsync(_dashboardLastLogId, ct);
        if (snap is null) return;

        await InvokeOnUiThreadAsync(() =>
        {
            SelectedDashboardLogLevel ??= DashboardLogLevelOptions[0];
            _lastDashboardSnapshot = snap;
            DesktopDashboardServerInfo srv = snap.Server;
            ApplyHealthDisplay(true, srv.ServerState == "running");
            ApplyDashboardExpiringCounts(srv);
            ApplyDashboardKpiFromSnapshot(srv);
            DashboardSummary = $"Conn={srv.ActiveConnections}, Transfers={srv.ActiveTransfers}, Gen={srv.ConfigGeneration}";

            if (snap.Logs.Count > 0)
            {
                foreach (DesktopDashboardLogEntry log in snap.Logs)
                {
                    _dashboardLogEntries.Add(log);
                    if (log.Id > _dashboardLastLogId) _dashboardLastLogId = log.Id;
                }
                if (_dashboardLogEntries.Count > 200)
                {
                    _dashboardLogEntries.RemoveRange(0, _dashboardLogEntries.Count - 200);
                }
                RebuildDashboardLogDisplayItems();
            }

            var aliveTokens = new HashSet<string>(snap.Clients.Select(c => c.SessionToken), StringComparer.Ordinal);
            _selectedClientTokens.RemoveWhere(t => !aliveTokens.Contains(t));
            if (_selectedClientToken is not null && !aliveTokens.Contains(_selectedClientToken))
            {
                _selectedClientToken = _selectedClientTokens.LastOrDefault();
            }
            else if (_selectedClientToken is null && _selectedClientTokens.Count > 0)
            {
                _selectedClientToken = _selectedClientTokens.LastOrDefault();
            }

            _isRebuildingDashboardTree = true;
            try
            {
                DashboardTreeNodes.Clear();
                string icon = srv.ServerState == "running" ? "●" : "■";
                DashboardTreeNodes.Add(new DashboardTreeNodeItem("server", $"{icon} [{srv.ServerName}] FTP ({srv.ServerState})", null));
                DashboardTreeNodes.Add(new DashboardTreeNodeItem("summary", $"  └ {snap.Clients.Count} clients", null));
                foreach (DesktopDashboardSessionDetail c in snap.Clients)
                {
                    string proto = string.IsNullOrWhiteSpace(c.Protocol) ? "FTPS" : c.Protocol.Trim().ToUpperInvariant();
                    DashboardTreeNodes.Add(new DashboardTreeNodeItem("client", $"    ├ [{proto}] {c.Username} : {c.LastCommand}", c.SessionToken, c.IsPostQuantumKeyExchange));
                }

                SelectedDashboardTreeNodes.Clear();
                DashboardTreeNodeItem? focusNode = null;
                foreach (DashboardTreeNodeItem node in DashboardTreeNodes)
                {
                    if (node.NodeType == "client"
                        && node.SessionToken is not null
                        && _selectedClientTokens.Contains(node.SessionToken))
                    {
                        SelectedDashboardTreeNodes.Add(node);
                        if (string.Equals(node.SessionToken, _selectedClientToken, StringComparison.Ordinal))
                        {
                            focusNode = node;
                        }
                    }
                }

                SelectedDashboardTreeNode = focusNode ?? SelectedDashboardTreeNodes.LastOrDefault();
            }
            finally
            {
                _isRebuildingDashboardTree = false;
            }

            SelectedClientCount = _selectedClientTokens.Count;
            HasSelectedClientNode = SelectedClientCount > 0;
            RebuildDashboardInspector();
        });

        await LoadMaintenanceStatusInternalAsync(ct);
        await LoadOsServiceStatusInternalAsync(ct);
        await RefreshDashboardClusterStatusAsync(ct);
    });

    /// <summary>
    /// [GetLogLevelRank] ログレベル文字列を比較用の数値ランクへ変換します。
    /// </summary>
    /// <param name="level">ログレベル文字列（null の場合は INFO 扱い）。</param>
    /// <returns>TRACE=0 から FATAL=6 までの優先度ランク（不明時は 2）。</returns>
    /// <remarks>
    /// 注意点：大文字・小文字を区別せず判定します。
    /// </remarks>
    private static int GetLogLevelRank(string? level) => (level ?? "INFO").ToUpperInvariant() switch
    {
        "TRACE" => 0,
        "DEBUG" => 1,
        "INFO" => 2,
        "NOTICE" => 3,
        "WARN" or "WARNING" => 4,
        "ERROR" or "ERR" => 5,
        "FATAL" or "CRITICAL" => 6,
        _ => 2,
    };

    /// <summary>
    /// [RebuildDashboardLogDisplayItems] 選択中のログレベルフィルタに従ってダッシュボードのログ表示項目とテキストを再構築します。
    /// </summary>
    /// <remarks>
    /// 注意点：自動スクロール有効時は末尾項目を選択状態にします。
    /// </remarks>
    private void RebuildDashboardLogDisplayItems()
    {
        int minRank = GetLogLevelRank(SelectedDashboardLogLevel?.Level ?? "INFO");
        DashboardLogDisplayItems.Clear();
        var lines = new List<string>(_dashboardLogEntries.Count);
        foreach (DesktopDashboardLogEntry log in _dashboardLogEntries)
        {
            string lvl = (log.Level ?? "INFO").ToUpperInvariant();
            if (GetLogLevelRank(lvl) < minRank) continue;

            Avalonia.Media.IBrush brush = lvl switch
            {
                "NOTICE" => BrushNotice,
                "WARN" => BrushWarn,
                "ERROR" or "FATAL" => BrushError,
                _ => BrushInfo,
            };
            string ts = FormatUiDateTime(log.TimestampUtc, "yyyy/MM/dd HH:mm:ss");
            DashboardLogDisplayItems.Add(new DashboardLogDisplayItem(log.Id, ts, $"[{lvl,-6}]", brush, $"[{log.Category}]", log.Message));
            lines.Add($"[{lvl}] {ts} [{log.Category}] {log.Message}");
        }
        DashboardLogsText = string.Join(Environment.NewLine, lines);
        if (DashboardAutoScroll && DashboardLogDisplayItems.Count > 0)
        {
            SelectedDashboardLogItem = DashboardLogDisplayItems[^1];
        }
    }

    /// <summary>
    /// [RebuildDashboardInspector] 選択中のツリーノード（クライアントまたはサーバー）に応じてインスペクタ表示行を再構築します。
    /// </summary>
    /// <remarks>
    /// 注意点：スナップショット未取得時は何もしません。
    /// </remarks>
    private void RebuildDashboardInspector()
    {
        DashboardInspectorRows.Clear();
        if (_lastDashboardSnapshot is null) return;

        if (_selectedClientToken is not null)
        {
            DesktopDashboardSessionDetail? c = (_lastDashboardSnapshot.Clients ?? []).FirstOrDefault(x => x.SessionToken == _selectedClientToken);
            if (c is not null)
            {
                DashboardInspectorTitle = SelectedClientCount >= 2
                    ? $"セッション詳細情報: 選択中 {SelectedClientCount} 件 (表示: {c.Username} / {c.ClientIp})"
                    : $"セッション詳細情報: {c.Username} ({c.ClientIp})";
                DashboardInspectorRows.Add(new("接続元 IP", c.ClientIp));
                string proto = string.IsNullOrWhiteSpace(c.Protocol) ? "FTPS" : c.Protocol.Trim().ToUpperInvariant();
                DashboardInspectorRows.Add(new("プロトコル", proto));
                DashboardInspectorRows.Add(new("鍵交換アルゴリズム", string.IsNullOrWhiteSpace(c.KeyExchangeAlgorithm) ? "-" : c.KeyExchangeAlgorithm, IsPostQuantumBadge: c.IsPostQuantumKeyExchange));
                DashboardInspectorRows.Add(new("ドメイン", string.IsNullOrWhiteSpace(c.DomainName) ? "N/A" : c.DomainName));
                DashboardInspectorRows.Add(new("コメント", string.IsNullOrWhiteSpace(c.Memo) ? "NOT SET" : c.Memo));
                DashboardInspectorRows.Add(new("現在の仮想ディレクトリ", c.CurrentVirtualDirectory));
                DashboardInspectorRows.Add(new("最後のダウンロードスピード", $"{c.LastDownloadSpeedKbps:F2} KB/s"));
                DashboardInspectorRows.Add(new("最後のアップロードスピード", $"{c.LastUploadSpeedKbps:F2} KB/s"));
                DashboardInspectorRows.Add(new("トータルダウンロード", FormatBytes(c.SessionDownloadBytes)));
                DashboardInspectorRows.Add(new("トータルアップロード", FormatBytes(c.SessionUploadBytes)));
                DashboardInspectorRows.Add(new("転送状況", c.TransferDisplay));
                DashboardInspectorRows.Add(new("クライアントタイプ", string.IsNullOrWhiteSpace(c.ClientType) ? "Unknown" : c.ClientType));
                DashboardInspectorRows.Add(new("現在の転送速度", $"{c.RealtimeSpeedKbps:F2} KB/s"));
                DashboardInspectorRows.Add(new("転送残り時間", string.IsNullOrWhiteSpace(c.EstimatedRemainingDisplay) ? "-" : c.EstimatedRemainingDisplay));
                DashboardInspectorRows.Add(new("接続時間", c.ConnectedDurationDisplay));
                DashboardInspectorRows.Add(new("無活動時間", c.IdleDurationDisplay));
                DashboardInspectorRows.Add(new("レート", c.RateLimitDisplay));
                DashboardInspectorRows.Add(new("ダウンロード済み", FormatBytes(c.UserDownloadedBytes)));
                DashboardInspectorRows.Add(new("アップロード済み", FormatBytes(c.UserUploadedBytes)));
                DashboardInspectorRows.Add(new("レベル", c.UserLevel));
                DashboardInspectorRows.Add(new("グループ", c.GroupNames));
                return;
            }
        }

        if (_lastDashboardSnapshot.Server is not { } s) return;
        DashboardInspectorTitle = $"サーバー詳細ステータス: [{s.ServerName}] FTP";
        DashboardInspectorRows.Add(new("アドレス", s.Address));
        DashboardInspectorRows.Add(new("LAN IP", s.LanIps));
        DashboardInspectorRows.Add(new("ポート", s.PortsDisplay));
        DashboardInspectorRows.Add(new("最大ユーザー", s.MaxUsers.ToString()));
        DashboardInspectorRows.Add(new("タイムアウト", $"{s.TimeoutSeconds} sec"));
        DashboardInspectorRows.Add(new("起動日時", FormatUiDateTime(s.StartupTimeUtc, "yyyy/MM/dd HH:mm:ss")));
        DashboardInspectorRows.Add(new("サーバー状態", s.ServerState));
        DashboardInspectorRows.Add(new("総送信量", FormatBytes(s.OutputBytesTotal)));
        DashboardInspectorRows.Add(new("総受信量", FormatBytes(s.InputBytesTotal)));
        int clientCount = (_lastDashboardSnapshot.Clients ?? []).Count;
        DashboardInspectorRows.Add(new("耐量子ハイブリッド鍵交換", s.PreferPostQuantumKeyExchange ? "有効" : "無効"));
        DashboardInspectorRows.Add(new("耐量子保護セッション数", $"{s.PostQuantumSessionCount} / {clientCount} セッション"));
    }


    /// <summary>
    /// [KickSelectedSessionAsync] ダッシュボードで選択中の全 FTP クライアントセッションを一括強制切断します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：完了後は選択状態を解除し、成功・失敗件数を通知してダッシュボードを再取得します。
    /// </remarks>
    [RelayCommand]
    public Task KickSelectedSessionAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        List<string> targets = _selectedClientTokens.Count > 0
            ? _selectedClientTokens.ToList()
            : (!string.IsNullOrEmpty(_selectedClientToken) ? [_selectedClientToken] : []);
        if (targets.Count == 0) return;

        int succeeded = 0;
        int failed = 0;
        foreach (string token in targets)
        {
            bool ok = await _apiClient.DisconnectSessionAsync(token, ct);
            if (ok) succeeded++;
            else failed++;
        }

        _isRebuildingDashboardTree = true;
        try
        {
            _selectedClientTokens.Clear();
            SelectedDashboardTreeNodes.Clear();
            SelectedDashboardTreeNode = null;
            _selectedClientToken = null;
        }
        finally
        {
            _isRebuildingDashboardTree = false;
        }

        SelectedClientCount = 0;
        HasSelectedClientNode = false;

        OperationFeedback = (succeeded, failed) switch
        {
            (1, 0) => "対象セッションを強制切断 (Kick) しました。",
            (> 1, 0) => $"{succeeded} 件のセッションを強制切断 (Kick) しました。",
            (> 0, > 0) => $"{succeeded} 件を強制切断 (Kick) し、{failed} 件に失敗しました。",
            _ => "セッション強制切断に失敗しました。",
        };

        await RefreshDashboardAsync(ct);
    });

    /// <summary>
    /// [DisconnectSessionAsync] 指定されたセッションIDのFTPセッションを切断します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：対象IDは DisconnectSessionId プロパティを参照します。
    /// </remarks>
    [RelayCommand]
    public Task DisconnectSessionAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        bool ok = await _apiClient.DisconnectSessionAsync(DisconnectSessionId, ct);
        OperationFeedback = ok ? "Session disconnected." : "Disconnect failed.";
    });

    /// <summary>
    /// [CancelTransferAsync] 指定された転送IDのファイル転送をキャンセルします。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：対象IDは CancelTransferId プロパティを参照します。
    /// </remarks>
    [RelayCommand]
    public Task CancelTransferAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        bool ok = await _apiClient.CancelTransferAsync(CancelTransferId, ct);
        OperationFeedback = ok ? "Transfer cancelled." : "Cancel failed.";
    });

}
