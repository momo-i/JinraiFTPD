// ============================================================================
// ファイル名 : MainWindowViewModel.Cluster.cs
// 機能概要   : クラスタ / 同期画面 (SCR-047) およびダッシュボード概要表示の ViewModel ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2027-01-02
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>[ClusterRoleChoice] クラスタ役割ドロップダウン用の値と表示ラベル対です。</summary>
public sealed record ClusterRoleChoice(string Value, string Label);

/// <summary>[DesktopClusterPeerRow] ピア一覧表示用行レコードです。</summary>
public sealed record DesktopClusterPeerRow(
    DesktopClusterPeer Peer,
    string StatusLabel,
    string StatusBackground,
    string StatusForeground,
    string EnabledLabel,
    string RoleLabel,
    string PinLabel,
    string SecretPrefixDisplay,
    string LastSyncDisplay,
    string ErrorDisplay,
    bool HasError);

/// <summary>[ClusterLogResultChoice] 同期履歴の結果フィルタ選択肢です。</summary>
public sealed record ClusterLogResultChoice(string Value, string Label);

/// <summary>[DesktopClusterSyncLogRow] 同期・分散通知履歴一覧表示用行レコードです。</summary>
public sealed record DesktopClusterSyncLogRow(
    string CompletedAtDisplay,
    string DirectionLabel,
    string TriggerLabel,
    string PeerDisplay,
    string RevisionDisplay,
    string SizeDisplay,
    string ResultLabel,
    string ResultForeground,
    string Message,
    string ResultBadgeBackground = "#064E3B",
    string ResultBadgeBorderBrush = "#10B981");

/// <summary>[DesktopClusterPathMappingRow] レプリカ用 VFS 物理パス置換マップ一覧行レコードです。</summary>
public sealed record DesktopClusterPathMappingRow(
    string SourcePrefix,
    string TargetPrefix,
    string NoteDisplay,
    string? Note);

/// <summary>[DesktopClusterMissingVfsPathRow] 欠損ローカル VFS パス警告一覧行レコードです。</summary>
public sealed record DesktopClusterMissingVfsPathRow(
    string MappingSummary,
    string Reason);

public sealed partial class MainWindowViewModel
{
    public IReadOnlyList<ClusterRoleChoice> ClusterRoleOptions { get; } =
    [
        new("standalone", "スタンドアロン (無効)"),
        new("primary", "プライマリ (同期元)"),
        new("replica", "レプリカ (同期先)"),
    ];

    public IReadOnlyList<ClusterRoleChoice> ClusterPeerRoleOptions { get; } =
    [
        new("replica", "レプリカ"),
        new("primary", "プライマリ"),
    ];

    public IReadOnlyList<ClusterLogResultChoice> ClusterLogResultFilterOptions { get; } =
    [
        new("all", "すべて"),
        new("success", "成功"),
        new("failure", "失敗"),
    ];

    public IReadOnlyList<int> ClusterLogPageSizeOptions { get; } = [20, 50, 100, 200];

    public ObservableCollection<DesktopClusterPeerRow> ClusterPeerRows { get; } = [];
    public ObservableCollection<DesktopClusterSyncLogRow> ClusterSyncLogRows { get; } = [];
    public ObservableCollection<DesktopClusterPathMappingRow> ClusterPathMappingRows { get; } = [];
    public ObservableCollection<DesktopClusterMissingVfsPathRow> ClusterMissingVfsPathRows { get; } = [];

    private bool _suppressClusterLogAutoReload;
    [ObservableProperty] private ClusterLogResultChoice? _selectedClusterLogResultFilter;
    [ObservableProperty] private int _selectedClusterLogPageSize = 20;
    [ObservableProperty] private int _clusterLogCurrentPage = 1;
    [ObservableProperty] private int _clusterLogTotalPages;
    [ObservableProperty] private int _clusterLogTotalCount;
    [ObservableProperty] private bool _clusterLogHasPreviousPage;
    [ObservableProperty] private bool _clusterLogHasNextPage;
    [ObservableProperty] private string _clusterLogPaginationSummaryText = "全 0 件 (ページ 0 / 0)";

    [ObservableProperty] private bool _isClusterBusy;
    [ObservableProperty] private bool _isClusterConfigSaving;
    [ObservableProperty] private bool _isClusterSyncRunning;
    [ObservableProperty] private string _clusterErrorMessage = string.Empty;
    [ObservableProperty] private string _clusterFeedbackMessage = string.Empty;

    [ObservableProperty] private string _clusterSelfRole = "standalone";
    [ObservableProperty] private string _clusterSelfRoleLabel = "スタンドアロン";
    [ObservableProperty] private string _clusterSelfNodeId = "-";
    [ObservableProperty] private string _clusterSelfCertSha256 = string.Empty;
    [ObservableProperty] private string _clusterSelfCertSha256Display = "(未取得)";
    [ObservableProperty] private string _clusterSelfCertMetaText = string.Empty;
    [ObservableProperty] private long _clusterSelfRevision;
    [ObservableProperty] private string _clusterSelfLastSyncDisplay = "-";
    [ObservableProperty] private string _clusterSelfPeerSummary = "有効 0 件 / 正常 0 件 / エラー 0 件";
    [ObservableProperty] private bool _isClusterStandalone = true;
    [ObservableProperty] private bool _canExecuteClusterManualSync;
    [ObservableProperty] private string _clusterManualSyncButtonText = "手動同期 (単独稼働中は無効)";

    [ObservableProperty] private ClusterRoleChoice? _selectedClusterRoleOption;
    [ObservableProperty] private string _clusterNodeNameInput = string.Empty;
    [ObservableProperty] private int _clusterSyncIntervalInput = 300;
    [ObservableProperty] private bool _clusterPushNotificationsEnabledInput = true;
    [ObservableProperty] private bool _clusterScopeSettings = true;
    [ObservableProperty] private bool _clusterScopeUsers = true;
    [ObservableProperty] private bool _clusterScopeVfs = true;
    [ObservableProperty] private bool _clusterScopeCerts = true;
    [ObservableProperty] private bool _clusterScopeIpBlocks = true;
    [ObservableProperty] private bool _clusterScopeShareLinks = true;
    [ObservableProperty] private string _clusterMapSourceInput = string.Empty;
    [ObservableProperty] private string _clusterMapTargetInput = string.Empty;
    [ObservableProperty] private string _clusterMapNoteInput = string.Empty;
    [ObservableProperty] private string _clusterMapErrorMessage = string.Empty;
    [ObservableProperty] private bool _clusterAutoCreateMissingVfsSubdirectoriesInput;
    [ObservableProperty] private string _clusterMissingVfsSummaryText = string.Empty;

    [ObservableProperty] private bool _hasOneTimeClusterSecret;
    [ObservableProperty] private string _oneTimeClusterSecretTitle = "共有シークレット (1 回限り表示)";
    [ObservableProperty] private string _oneTimeClusterSecret = string.Empty;

    [ObservableProperty] private DesktopClusterPeerRow? _pendingDeleteClusterPeerRow;
    [ObservableProperty] private string _pendingDeleteClusterPeerMessage = string.Empty;

    [ObservableProperty] private bool _isClusterPeerModalOpen;
    [ObservableProperty] private bool _isEditingClusterPeer;
    [ObservableProperty] private Guid? _editingClusterPeerId;
    [ObservableProperty] private string _clusterPeerModalTitle = "ピアノードの追加";
    [ObservableProperty] private string _clusterPeerModalError = string.Empty;
    [ObservableProperty] private string _clusterPeerNameInput = string.Empty;
    [ObservableProperty] private string _clusterPeerNodeIdInput = string.Empty;
    [ObservableProperty] private ClusterRoleChoice? _selectedClusterPeerRoleOption;
    [ObservableProperty] private string _clusterPeerUrlInput = string.Empty;
    [ObservableProperty] private string _clusterPeerPinInput = string.Empty;
    [ObservableProperty] private string _clusterPeerSecretInput = string.Empty;
    [ObservableProperty] private string _clusterPeerSecretHint = string.Empty;
    [ObservableProperty] private bool _clusterPeerRotateSecretChecked;
    [ObservableProperty] private bool _clusterPeerEnabledInput = true;

    // ダッシュボード概要表示用 (primary / replica 時のみ表示)
    [ObservableProperty] private bool _showDashboardClusterCard;
    [ObservableProperty] private string _dashboardClusterRoleLabel = "スタンドアロン";
    [ObservableProperty] private string _dashboardClusterSummaryText = string.Empty;
    [ObservableProperty] private string _dashboardClusterActionText = "クラスタ / 同期を開く";
    [ObservableProperty] private bool _showDashboardClusterMissingVfsWarning;
    [ObservableProperty] private string _dashboardClusterMissingVfsText = string.Empty;

    public bool CanManageCluster => string.Equals(CurrentRole, "SuperAdmin", StringComparison.Ordinal);
    public bool ShowClusterReadOnlyNotice => !CanManageCluster;
    public bool HasClusterError => !string.IsNullOrEmpty(ClusterErrorMessage);
    public bool HasClusterFeedback => !string.IsNullOrEmpty(ClusterFeedbackMessage);
    public bool HasClusterSelfCertSha256 => !string.IsNullOrEmpty(ClusterSelfCertSha256);
    public bool IsClusterRoleReplicaSelected => string.Equals(SelectedClusterRoleOption?.Value, "replica", StringComparison.OrdinalIgnoreCase);
    public bool IsClusterRoleStandaloneSelected => !string.Equals(SelectedClusterRoleOption?.Value, "primary", StringComparison.OrdinalIgnoreCase) && !IsClusterRoleReplicaSelected;
    public bool CanEditClusterSyncScope => CanManageCluster && !IsClusterRoleReplicaSelected;
    public bool ShowClusterPathMappingsSection => IsClusterRoleReplicaSelected;
    public bool IsClusterPathMappingsEmpty => ClusterPathMappingRows.Count == 0;
    public bool HasClusterMapError => !string.IsNullOrEmpty(ClusterMapErrorMessage);
    public bool HasClusterMissingVfsPaths => ClusterMissingVfsPathRows.Count > 0;
    public bool HasPendingDeleteClusterPeer => PendingDeleteClusterPeerRow is not null;
    public bool HasClusterPeerModalError => !string.IsNullOrEmpty(ClusterPeerModalError);
    public bool IsClusterPeersEmpty => ClusterPeerRows.Count == 0;
    public bool IsClusterLogsEmpty => ClusterSyncLogRows.Count == 0;
    public bool IsNewClusterPeer => !IsEditingClusterPeer;

    partial void OnClusterErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasClusterError));
    partial void OnClusterFeedbackMessageChanged(string value) => OnPropertyChanged(nameof(HasClusterFeedback));
    partial void OnClusterSelfCertSha256Changed(string value) => OnPropertyChanged(nameof(HasClusterSelfCertSha256));
    partial void OnClusterMapErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasClusterMapError));
    partial void OnSelectedClusterRoleOptionChanged(ClusterRoleChoice? value)
    {
        OnPropertyChanged(nameof(IsClusterRoleReplicaSelected));
        OnPropertyChanged(nameof(IsClusterRoleStandaloneSelected));
        OnPropertyChanged(nameof(CanEditClusterSyncScope));
        OnPropertyChanged(nameof(ShowClusterPathMappingsSection));
    }
    partial void OnPendingDeleteClusterPeerRowChanged(DesktopClusterPeerRow? value) => OnPropertyChanged(nameof(HasPendingDeleteClusterPeer));
    partial void OnClusterPeerModalErrorChanged(string value) => OnPropertyChanged(nameof(HasClusterPeerModalError));
    partial void OnIsEditingClusterPeerChanged(bool value) => OnPropertyChanged(nameof(IsNewClusterPeer));
    partial void OnSelectedClusterLogResultFilterChanged(ClusterLogResultChoice? value)
    {
        if (_suppressClusterLogAutoReload) return;
        ClusterLogCurrentPage = 1;
        if (IsAuthenticated) _ = LoadClusterLogsAsync(1);
    }
    partial void OnSelectedClusterLogPageSizeChanged(int value)
    {
        if (_suppressClusterLogAutoReload) return;
        ClusterLogCurrentPage = 1;
        if (IsAuthenticated) _ = LoadClusterLogsAsync(1);
    }

    /// <summary>[NavigateToClusterScreen] ダッシュボードから SCR-047 へ遷移します。</summary>
    [RelayCommand]
    public void NavigateToClusterScreen()
    {
        NavigateToScreenId("SCR-047");
        _ = LoadClusterScreenAsync();
    }

    /// <summary>[LoadClusterScreenAsync] ステータス・ピア一覧・同期履歴を直列取得して SCR-047 を更新します。</summary>
    [RelayCommand]
    public async Task LoadClusterScreenAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated) return;
        PendingDeleteClusterPeerRow = null;
        PendingDeleteClusterPeerMessage = string.Empty;

        DesktopClusterStatus? status = await _apiClient.GetClusterStatusAsync(ct);
        if (status is not null)
        {
            ApplyClusterStatusToUi(status);
        }
        else if (string.IsNullOrEmpty(ClusterErrorMessage))
        {
            ClusterErrorMessage = _apiClient.LastErrorMessage ?? "クラスタ状態の取得に失敗しました。";
        }

        List<DesktopClusterPeer>? peers = await _apiClient.GetClusterPeersAsync(ct);
        if (peers is not null)
        {
            ClusterPeerRows.Clear();
            foreach (DesktopClusterPeer p in peers)
            {
                ClusterPeerRows.Add(ToClusterPeerRow(p));
            }
            OnPropertyChanged(nameof(IsClusterPeersEmpty));
        }

        await LoadClusterLogsAsync(ClusterLogCurrentPage, ct);
    }

    /// <summary>[LoadClusterLogsAsync] 結果フィルタ・ページング指定付きで同期履歴を取得し一覧を更新します。</summary>
    [RelayCommand]
    public async Task LoadClusterLogsAsync(int? targetPage = null, CancellationToken ct = default)
    {
        if (!IsAuthenticated) return;
        int reqPage = Math.Max(1, targetPage ?? ClusterLogCurrentPage);
        int reqSize = ClusterLogPageSizeOptions.Contains(SelectedClusterLogPageSize) ? SelectedClusterLogPageSize : 20;
        string reqResult = SelectedClusterLogResultFilter?.Value ?? "all";

        DesktopClusterSyncLogPage? page = await _apiClient.GetClusterLogsPageAsync(reqPage, reqSize, reqResult, ct);
        if (page is null)
        {
            return;
        }

        _suppressClusterLogAutoReload = true;
        try
        {
            SelectedClusterLogResultFilter ??= ClusterLogResultFilterOptions[0];
            ClusterLogCurrentPage = Math.Max(1, page.Page);
            ClusterLogTotalPages = Math.Max(0, page.TotalPages);
            ClusterLogTotalCount = Math.Max(0, page.TotalCount);
            ClusterLogHasPreviousPage = page.HasPreviousPage;
            ClusterLogHasNextPage = page.HasNextPage;
        }
        finally
        {
            _suppressClusterLogAutoReload = false;
        }

        ClusterSyncLogRows.Clear();
        foreach (DesktopClusterSyncLog l in page.Items)
        {
            ClusterSyncLogRows.Add(ToClusterSyncLogRow(l));
        }
        OnPropertyChanged(nameof(IsClusterLogsEmpty));

        if (ClusterLogTotalCount == 0)
        {
            ClusterLogPaginationSummaryText = "全 0 件 (ページ 0 / 0)";
        }
        else
        {
            int startIdx = ((ClusterLogCurrentPage - 1) * reqSize) + 1;
            int endIdx = Math.Min(ClusterLogTotalCount, startIdx + page.Items.Count - 1);
            ClusterLogPaginationSummaryText = $"全 {ClusterLogTotalCount} 件中 {startIdx}〜{endIdx} 件を表示 (ページ {ClusterLogCurrentPage} / {ClusterLogTotalPages})";
        }
    }

    /// <summary>[ClusterLogPreviousPageAsync] 同期履歴の前ページを取得します。</summary>
    [RelayCommand]
    public Task ClusterLogPreviousPageAsync(CancellationToken ct = default) =>
        ClusterLogHasPreviousPage ? LoadClusterLogsAsync(ClusterLogCurrentPage - 1, ct) : Task.CompletedTask;

    /// <summary>[ClusterLogNextPageAsync] 同期履歴の次ページを取得します。</summary>
    [RelayCommand]
    public Task ClusterLogNextPageAsync(CancellationToken ct = default) =>
        ClusterLogHasNextPage ? LoadClusterLogsAsync(ClusterLogCurrentPage + 1, ct) : Task.CompletedTask;

    /// <summary>[RefreshDashboardClusterStatusAsync] ダッシュボード用のクラスタ状態カードを更新します。</summary>
    public async Task RefreshDashboardClusterStatusAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated) return;
        try
        {
            DesktopClusterStatus? status = await _apiClient.GetClusterStatusAsync(ct);
            if (status is not null)
            {
                ApplyDashboardClusterCard(status);
            }
        }
        catch
        {
            // ダッシュボード表示を妨げない
        }
    }

    /// <summary>[CopyClusterSelfNodeIdAsync] 自ノード ID をクリップボードへコピーします。</summary>
    [RelayCommand]
    public async Task CopyClusterSelfNodeIdAsync()
    {
        if (string.IsNullOrWhiteSpace(ClusterSelfNodeId) || ClusterSelfNodeId == "-") return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(ClusterSelfNodeId);
        }

        ClusterErrorMessage = string.Empty;
        ClusterFeedbackMessage = "自ノード ID をクリップボードへコピーしました。";
    }

    /// <summary>[CopyClusterSelfCertSha256Async] 管理 Web UI 証明書 SHA-256 フィンガープリントをクリップボードへコピーします。</summary>
    [RelayCommand]
    public async Task CopyClusterSelfCertSha256Async()
    {
        if (string.IsNullOrWhiteSpace(ClusterSelfCertSha256)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(ClusterSelfCertSha256);
        }

        ClusterErrorMessage = string.Empty;
        ClusterFeedbackMessage = "管理 Web UI 証明書 SHA-256 をクリップボードへコピーしました。";
    }

    /// <summary>[AddClusterPathMapping] レプリカ用 VFS 物理パス置換ルールを一覧へ追加します。</summary>
    [RelayCommand]
    public void AddClusterPathMapping()
    {
        if (!CanManageCluster) return;
        string src = ClusterMapSourceInput.Trim();
        string dst = ClusterMapTargetInput.Trim();
        string note = ClusterMapNoteInput.Trim();
        if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(dst))
        {
            ClusterMapErrorMessage = "置換元プレフィックスと置換先プレフィックスはどちらも必須です。";
            return;
        }

        if (ClusterPathMappingRows.Count >= 64)
        {
            ClusterMapErrorMessage = "物理パス置換マップは最大 64 件まで登録できます。";
            return;
        }

        ClusterMapErrorMessage = string.Empty;
        ClusterPathMappingRows.Add(new DesktopClusterPathMappingRow(src, dst, string.IsNullOrEmpty(note) ? "-" : note, string.IsNullOrEmpty(note) ? null : note));
        ClusterMapSourceInput = string.Empty;
        ClusterMapTargetInput = string.Empty;
        ClusterMapNoteInput = string.Empty;
        OnPropertyChanged(nameof(IsClusterPathMappingsEmpty));
    }

    /// <summary>[RemoveClusterPathMapping] 指定のレプリカ用 VFS 物理パス置換ルールを削除します。</summary>
    [RelayCommand]
    public void RemoveClusterPathMapping(DesktopClusterPathMappingRow? row)
    {
        if (!CanManageCluster || row is null) return;
        ClusterPathMappingRows.Remove(row);
        OnPropertyChanged(nameof(IsClusterPathMappingsEmpty));
    }

    /// <summary>[CopyOneTimeClusterSecretAsync] 1 回限り表示の共有シークレットをクリップボードへコピーします。</summary>
    [RelayCommand]
    public async Task CopyOneTimeClusterSecretAsync()
    {
        if (string.IsNullOrEmpty(OneTimeClusterSecret)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(OneTimeClusterSecret);
        }

        ClusterErrorMessage = string.Empty;
        ClusterFeedbackMessage = "共有シークレットをクリップボードへコピーしました。";
    }

    /// <summary>[CloseOneTimeClusterSecret] 1 回限り表示の共有シークレットを破棄して閉じます。</summary>
    [RelayCommand]
    public void CloseOneTimeClusterSecret()
    {
        OneTimeClusterSecret = string.Empty;
        HasOneTimeClusterSecret = false;
    }

    /// <summary>[SaveClusterConfigAsync] クラスタ設定を PUT /api/v1/cluster/config へ保存します。</summary>
    [RelayCommand]
    public async Task SaveClusterConfigAsync(CancellationToken ct = default)
    {
        if (!CanManageCluster || IsClusterConfigSaving) return;
        IsClusterConfigSaving = true;
        ClusterErrorMessage = string.Empty;
        ClusterFeedbackMessage = string.Empty;
        try
        {
            var req = new DesktopClusterConfigUpdateRequest(
                ClusterRole: SelectedClusterRoleOption?.Value ?? "standalone",
                ClusterNodeName: ClusterNodeNameInput.Trim(),
                ClusterSyncIntervalSeconds: ClusterSyncIntervalInput,
                ClusterPushNotificationsEnabled: ClusterPushNotificationsEnabledInput,
                ClusterSyncScope: new DesktopClusterSyncScope(
                    ClusterScopeSettings,
                    ClusterScopeUsers,
                    ClusterScopeVfs,
                    ClusterScopeCerts,
                    ClusterScopeIpBlocks,
                    ClusterScopeShareLinks),
                LocalPathMappings: ClusterPathMappingRows
                    .Select(static r => new DesktopClusterLocalPathMapping(r.SourcePrefix, r.TargetPrefix, r.Note))
                    .ToArray(),
                AutoCreateMissingVfsSubdirectories: ClusterAutoCreateMissingVfsSubdirectoriesInput);

            DesktopClusterStatus? saved = await _apiClient.UpdateClusterConfigAsync(req, ct);
            if (saved is null)
            {
                ClusterErrorMessage = _apiClient.LastErrorMessage ?? "クラスタ設定の保存に失敗しました。";
                return;
            }

            ClusterFeedbackMessage = "クラスタ設定を保存しました。";
            ApplyClusterStatusToUi(saved);
            await LoadClusterScreenAsync(ct);
        }
        finally
        {
            IsClusterConfigSaving = false;
        }
    }

    /// <summary>[TriggerClusterManualSyncAsync] 役割に応じて即時 Push 通知または Pull 同期を実行します。</summary>
    [RelayCommand]
    public async Task TriggerClusterManualSyncAsync(CancellationToken ct = default)
    {
        if (!CanManageCluster || IsClusterSyncRunning || IsClusterStandalone) return;
        IsClusterSyncRunning = true;
        ClusterErrorMessage = string.Empty;
        ClusterFeedbackMessage = string.Empty;
        try
        {
            DesktopClusterSyncTriggerResponse? res = await _apiClient.TriggerClusterSyncAsync(ct);
            if (res is null)
            {
                ClusterErrorMessage = _apiClient.LastErrorMessage ?? "手動同期の実行に失敗しました。";
                return;
            }

            if (res.Succeeded)
            {
                ClusterFeedbackMessage = res.Message;
            }
            else
            {
                ClusterErrorMessage = res.Message;
            }

            await LoadClusterScreenAsync(ct);
        }
        finally
        {
            IsClusterSyncRunning = false;
        }
    }

    /// <summary>[OpenAddClusterPeerModal] ピア新規追加モーダルを開きます。</summary>
    [RelayCommand]
    public void OpenAddClusterPeerModal()
    {
        if (!CanManageCluster) return;
        IsEditingClusterPeer = false;
        EditingClusterPeerId = null;
        ClusterPeerModalTitle = "ピアノードの追加";
        ClusterPeerModalError = string.Empty;
        ClusterPeerNameInput = string.Empty;
        ClusterPeerNodeIdInput = string.Empty;
        string defaultPeerRole = string.Equals(ClusterSelfRole, "replica", StringComparison.OrdinalIgnoreCase) ? "primary" : "replica";
        SelectedClusterPeerRoleOption = ClusterPeerRoleOptions.First(r => r.Value == defaultPeerRole);
        ClusterPeerUrlInput = string.Empty;
        ClusterPeerPinInput = string.Empty;
        ClusterPeerSecretInput = string.Empty;
        ClusterPeerSecretHint = "空欄で 256-bit 乱数を自動生成します。相手ノードで発行済みの共有シークレットを貼り付けることもできます。";
        ClusterPeerRotateSecretChecked = false;
        ClusterPeerEnabledInput = true;
        IsClusterPeerModalOpen = true;
    }

    /// <summary>[OpenEditClusterPeerModal] ピア編集モーダルを開きます。</summary>
    [RelayCommand]
    public void OpenEditClusterPeerModal(DesktopClusterPeerRow? row)
    {
        if (!CanManageCluster || row is null) return;
        DesktopClusterPeer p = row.Peer;
        IsEditingClusterPeer = true;
        EditingClusterPeerId = p.Id;
        ClusterPeerModalTitle = "ピアノードの編集";
        ClusterPeerModalError = string.Empty;
        ClusterPeerNameInput = p.Name;
        ClusterPeerNodeIdInput = p.PeerNodeId;
        SelectedClusterPeerRoleOption = ClusterPeerRoleOptions.FirstOrDefault(r => string.Equals(r.Value, p.Role, StringComparison.OrdinalIgnoreCase)) ?? ClusterPeerRoleOptions[0];
        ClusterPeerUrlInput = p.EndpointBaseUrl;
        ClusterPeerPinInput = p.PinnedCertSha256 ?? string.Empty;
        ClusterPeerSecretInput = string.Empty;
        ClusterPeerSecretHint = "空欄のまま保存すると現在の共有シークレットを維持します。新しい値を入力するとローテーションします。";
        ClusterPeerRotateSecretChecked = false;
        ClusterPeerEnabledInput = p.IsEnabled;
        IsClusterPeerModalOpen = true;
    }

    /// <summary>[CloseClusterPeerModal] ピア追加・編集モーダルを閉じます。</summary>
    [RelayCommand]
    public void CloseClusterPeerModal()
    {
        IsClusterPeerModalOpen = false;
        ClusterPeerModalError = string.Empty;
    }

    /// <summary>[SaveClusterPeerAsync] モーダル内容でピアを登録または更新します。</summary>
    [RelayCommand]
    public async Task SaveClusterPeerAsync(CancellationToken ct = default)
    {
        if (!CanManageCluster || IsClusterBusy) return;
        IsClusterBusy = true;
        ClusterPeerModalError = string.Empty;
        try
        {
            string name = ClusterPeerNameInput.Trim();
            string peerNodeId = ClusterPeerNodeIdInput.Trim();
            string role = SelectedClusterPeerRoleOption?.Value ?? "replica";
            string url = ClusterPeerUrlInput.Trim();
            string? pin = string.IsNullOrWhiteSpace(ClusterPeerPinInput) ? null : ClusterPeerPinInput.Trim();
            string? secret = string.IsNullOrWhiteSpace(ClusterPeerSecretInput) ? null : ClusterPeerSecretInput.Trim();

            if (!IsEditingClusterPeer)
            {
                DesktopClusterPeerCreateResponse? created = await _apiClient.CreateClusterPeerAsync(
                    new DesktopClusterPeerCreateRequest(peerNodeId, name, role, url, pin, secret, ClusterPeerEnabledInput),
                    ct);
                if (created is null)
                {
                    ClusterPeerModalError = _apiClient.LastErrorMessage ?? "ピアの登録に失敗しました。";
                    return;
                }

                IsClusterPeerModalOpen = false;
                ClusterErrorMessage = string.Empty;
                ClusterFeedbackMessage = $"ピア「{created.Peer.Name}」を登録しました。";
                if (!string.IsNullOrEmpty(created.RawSharedSecret))
                {
                    OneTimeClusterSecretTitle = $"ピア「{created.Peer.Name}」の共有シークレット (1 回限り表示)";
                    OneTimeClusterSecret = created.RawSharedSecret;
                    HasOneTimeClusterSecret = true;
                }
            }
            else if (EditingClusterPeerId is { } id)
            {
                DesktopClusterPeerUpdateResponse? updated = await _apiClient.UpdateClusterPeerAsync(
                    id,
                    new DesktopClusterPeerUpdateRequest(name, url, pin, ClusterPeerEnabledInput, secret, ClusterPeerRotateSecretChecked),
                    ct);
                if (updated is null)
                {
                    ClusterPeerModalError = _apiClient.LastErrorMessage ?? "ピアの更新に失敗しました。";
                    return;
                }

                IsClusterPeerModalOpen = false;
                ClusterErrorMessage = string.Empty;
                ClusterFeedbackMessage = $"ピア「{updated.Peer.Name}」を更新しました。";
                if (!string.IsNullOrEmpty(updated.RawSharedSecret))
                {
                    OneTimeClusterSecretTitle = $"ピア「{updated.Peer.Name}」の共有シークレット (1 回限り表示)";
                    OneTimeClusterSecret = updated.RawSharedSecret;
                    HasOneTimeClusterSecret = true;
                }
            }

            await LoadClusterScreenAsync(ct);
        }
        finally
        {
            IsClusterBusy = false;
        }
    }

    /// <summary>[TestClusterPeerAsync] 指定ピアの疎通確認を実行します。</summary>
    [RelayCommand]
    public async Task TestClusterPeerAsync(DesktopClusterPeerRow? row, CancellationToken ct = default)
    {
        if (!CanManageCluster || row is null || IsClusterBusy) return;
        IsClusterBusy = true;
        ClusterErrorMessage = string.Empty;
        ClusterFeedbackMessage = string.Empty;
        try
        {
            DesktopClusterPeerTestResponse? res = await _apiClient.TestClusterPeerAsync(row.Peer.Id, ct);
            if (res is null)
            {
                ClusterErrorMessage = _apiClient.LastErrorMessage ?? "疎通確認に失敗しました。";
                return;
            }

            if (res.Succeeded)
            {
                ClusterFeedbackMessage = $"ピア「{row.Peer.Name}」への疎通確認に成功しました。相手ノード: {res.RemoteNodeName ?? "-"} / ロール: {FormatClusterRoleLabel(res.RemoteRole)} / リビジョン: #{res.RemoteRevision ?? 0} / 応答時間: {res.LatencyMs} ms";
            }
            else
            {
                ClusterErrorMessage = $"ピア「{row.Peer.Name}」への疎通確認に失敗しました。詳細: {res.Message}";
            }

            await LoadClusterScreenAsync(ct);
        }
        finally
        {
            IsClusterBusy = false;
        }
    }

    /// <summary>[RequestDeleteClusterPeer] ピア削除のインライン確認パネルを表示します。</summary>
    [RelayCommand]
    public void RequestDeleteClusterPeer(DesktopClusterPeerRow? row)
    {
        if (!CanManageCluster || row is null) return;
        PendingDeleteClusterPeerRow = row;
        PendingDeleteClusterPeerMessage = $"ピア「{row.Peer.Name}」({row.Peer.PeerNodeId}) を削除しますか？過去の同期履歴は保持されます。";
    }

    /// <summary>[CancelDeleteClusterPeer] ピア削除確認パネルを閉じます。</summary>
    [RelayCommand]
    public void CancelDeleteClusterPeer()
    {
        PendingDeleteClusterPeerRow = null;
        PendingDeleteClusterPeerMessage = string.Empty;
    }

    /// <summary>[ConfirmDeleteClusterPeerAsync] 確認済みピアを削除します。</summary>
    [RelayCommand]
    public async Task ConfirmDeleteClusterPeerAsync(CancellationToken ct = default)
    {
        DesktopClusterPeerRow? target = PendingDeleteClusterPeerRow;
        if (!CanManageCluster || target is null || IsClusterBusy) return;
        IsClusterBusy = true;
        CancelDeleteClusterPeer();
        ClusterErrorMessage = string.Empty;
        ClusterFeedbackMessage = string.Empty;
        try
        {
            bool ok = await _apiClient.DeleteClusterPeerAsync(target.Peer.Id, ct);
            if (!ok)
            {
                ClusterErrorMessage = _apiClient.LastErrorMessage ?? "ピアの削除に失敗しました。";
                return;
            }

            ClusterFeedbackMessage = $"ピア「{target.Peer.Name}」を削除しました。";
            await LoadClusterScreenAsync(ct);
        }
        finally
        {
            IsClusterBusy = false;
        }
    }

    private void ApplyClusterStatusToUi(DesktopClusterStatus s)
    {
        ClusterSelfRole = (s.ClusterRole ?? "standalone").ToLowerInvariant();
        ClusterSelfRoleLabel = FormatClusterRoleLabel(ClusterSelfRole);
        ClusterSelfNodeId = string.IsNullOrWhiteSpace(s.ClusterNodeId) ? "-" : s.ClusterNodeId;
        ClusterSelfCertSha256 = (s.ManagementCertSha256 ?? string.Empty).Trim();
        ClusterSelfCertSha256Display = string.IsNullOrEmpty(ClusterSelfCertSha256) ? "(未取得)" : ClusterSelfCertSha256;
        if (!string.IsNullOrEmpty(ClusterSelfCertSha256))
        {
            string kind = s.ManagementCertIsSelfSigned ? "自己署名証明書" : "CA 署名証明書";
            string exp = s.ManagementCertNotAfterUtc.HasValue ? FormatUiDateTime(s.ManagementCertNotAfterUtc.Value, "yyyy/MM/dd HH:mm:ss") : "-";
            ClusterSelfCertMetaText = $"{kind} / 有効期限: {exp}";
        }
        else
        {
            ClusterSelfCertMetaText = "管理 Web UI の HTTPS 証明書が未ロードです。";
        }
        ClusterSelfRevision = s.SyncRevision;
        ClusterSelfLastSyncDisplay = s.LastSyncedAtUtc.HasValue ? FormatUiDateTime(s.LastSyncedAtUtc.Value, "yyyy/MM/dd HH:mm:ss") : "-";
        ClusterSelfPeerSummary = $"有効 {s.EnabledPeerCount} 件 / 正常 {s.HealthyPeerCount} 件 / エラー {s.ErrorPeerCount} 件";
        IsClusterStandalone = ClusterSelfRole == "standalone";
        CanExecuteClusterManualSync = CanManageCluster && !IsClusterStandalone;
        ClusterManualSyncButtonText = ClusterSelfRole switch
        {
            "primary" => "全レプリカへ即時 Push 通知",
            "replica" => "プライマリから今すぐ同期",
            _ => "手動同期 (単独稼働中は無効)",
        };

        SelectedClusterRoleOption = ClusterRoleOptions.FirstOrDefault(r => string.Equals(r.Value, ClusterSelfRole, StringComparison.OrdinalIgnoreCase)) ?? ClusterRoleOptions[0];
        ClusterNodeNameInput = s.ClusterNodeName ?? string.Empty;
        ClusterSyncIntervalInput = s.ClusterSyncIntervalSeconds > 0 ? s.ClusterSyncIntervalSeconds : 300;
        ClusterPushNotificationsEnabledInput = s.ClusterPushNotificationsEnabled;
        DesktopClusterSyncScope scope = s.ClusterSyncScope ?? new DesktopClusterSyncScope();
        ClusterScopeSettings = scope.SyncServerSettings;
        ClusterScopeUsers = scope.SyncUsersAndGroups;
        ClusterScopeVfs = scope.SyncVfsAndAcl;
        ClusterScopeCerts = scope.SyncCertificatesAndHostKeys;
        ClusterScopeIpBlocks = scope.SyncIpBlocks;
        ClusterScopeShareLinks = scope.SyncShareLinks;

        ClusterAutoCreateMissingVfsSubdirectoriesInput = s.AutoCreateMissingVfsSubdirectories;
        ClusterPathMappingRows.Clear();
        if (s.LocalPathMappings is not null)
        {
            foreach (DesktopClusterLocalPathMapping m in s.LocalPathMappings)
            {
                ClusterPathMappingRows.Add(new DesktopClusterPathMappingRow(
                    m.SourcePrefix,
                    m.TargetPrefix,
                    string.IsNullOrWhiteSpace(m.Note) ? "-" : m.Note,
                    m.Note));
            }
        }
        OnPropertyChanged(nameof(IsClusterPathMappingsEmpty));

        ClusterMissingVfsPathRows.Clear();
        if (s.MissingLocalVfsPaths is not null)
        {
            foreach (DesktopClusterMissingVfsPathInfo m in s.MissingLocalVfsPaths)
            {
                ClusterMissingVfsPathRows.Add(new DesktopClusterMissingVfsPathRow(
                    $"{m.VirtualPath} : {m.OriginalPhysicalPath} → {m.ResolvedPhysicalPath}",
                    m.Reason));
            }
        }
        ClusterMissingVfsSummaryText = ClusterMissingVfsPathRows.Count > 0
            ? $"存在しないローカル VFS パスが {ClusterMissingVfsPathRows.Count} 件あります。レプリカ用 VFS 物理パス置換マップを確認してください。"
            : string.Empty;
        OnPropertyChanged(nameof(HasClusterMissingVfsPaths));
        OnPropertyChanged(nameof(CanEditClusterSyncScope));

        ApplyDashboardClusterCard(s);
    }

    private void ApplyDashboardClusterCard(DesktopClusterStatus s)
    {
        string role = (s.ClusterRole ?? "standalone").ToLowerInvariant();
        if (role == "standalone")
        {
            ShowDashboardClusterCard = false;
            ShowDashboardClusterMissingVfsWarning = false;
            DashboardClusterMissingVfsText = string.Empty;
            return;
        }

        ShowDashboardClusterCard = true;
        DashboardClusterRoleLabel = FormatClusterRoleLabel(role);
        DashboardClusterSummaryText = $"有効ピア {s.EnabledPeerCount} 件 / 正常 {s.HealthyPeerCount} 件 / エラー {s.ErrorPeerCount} 件 (リビジョン: {s.SyncRevision})";
        int missingCount = s.MissingLocalVfsPathCount;
        ShowDashboardClusterMissingVfsWarning = missingCount > 0;
        DashboardClusterMissingVfsText = missingCount > 0 ? $"存在しないローカル VFS パスが {missingCount} 件あります。" : string.Empty;
        DashboardClusterActionText = (s.ErrorPeerCount > 0 || missingCount > 0) ? "クラスタ / 同期を確認 (警告あり)" : "クラスタ / 同期を開く";
    }

    private DesktopClusterPeerRow ToClusterPeerRow(DesktopClusterPeer p)
    {
        (string label, string bg, string fg) = (p.LastStatus ?? string.Empty).ToLowerInvariant() switch
        {
            "healthy" => ("正常", "#064E3B", "#86EFAC"),
            "syncing" => ("同期中", "#0C4A6E", "#7DD3FC"),
            "error" => ("エラー", "#7F1D1D", "#FECACA"),
            _ => ("未確認", "#334155", "#CBD5E1"),
        };
        string syncDisplay = p.LastSyncedAtUtc.HasValue
            ? $"#{p.LastSyncRevision} / {FormatUiDateTime(p.LastSyncedAtUtc.Value, "yyyy/MM/dd HH:mm:ss")}"
            : $"#{p.LastSyncRevision} / -";
        return new DesktopClusterPeerRow(
            p,
            label,
            bg,
            fg,
            p.IsEnabled ? "有効" : "無効",
            FormatClusterRoleLabel(p.Role),
            string.IsNullOrWhiteSpace(p.PinnedCertSha256) ? "なし (OS CA)" : "指定あり",
            string.IsNullOrWhiteSpace(p.SecretPrefix) ? "-" : $"{p.SecretPrefix}...",
            syncDisplay,
            p.LastErrorMessage ?? "-",
            !string.IsNullOrWhiteSpace(p.LastErrorMessage));
    }

    private DesktopClusterSyncLogRow ToClusterSyncLogRow(DesktopClusterSyncLog l) => new(
        FormatUiDateTime(l.CompletedAtUtc, "yyyy/MM/dd HH:mm:ss"),
        (l.Direction ?? string.Empty).ToLowerInvariant() switch
        {
            "push_notify" => "Push 通知",
            "pull_sync" => "Pull 同期",
            "serve_snapshot" => "スナップショット配信",
            "heartbeat" => "死活確認",
            _ => l.Direction ?? "-",
        },
        (l.Trigger ?? string.Empty).ToLowerInvariant() switch
        {
            "scheduled" => "定期",
            "push" => "Push",
            "manual" => "手動",
            "startup" => "起動時",
            _ => l.Trigger ?? "-",
        },
        string.IsNullOrWhiteSpace(l.PeerName) ? l.PeerNodeId : l.PeerName,
        l.Revision.ToString(),
        FormatBytes(l.PayloadBytes),
        l.Succeeded ? "成功" : "失敗",
        l.Succeeded ? "#86EFAC" : "#FECACA",
        l.Message,
        l.Succeeded ? "#064E3B" : "#7F1D1D",
        l.Succeeded ? "#10B981" : "#EF4444");

    private static string FormatClusterRoleLabel(string? role) => (role ?? string.Empty).ToLowerInvariant() switch
    {
        "primary" => "プライマリ",
        "replica" => "レプリカ",
        _ => "スタンドアロン",
    };
}
