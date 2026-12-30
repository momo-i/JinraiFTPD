// ============================================================================
// ファイル名 : MainWindowViewModel.Quotas.cs
// 機能概要   : ストレージ Quota 管理および一時ファイルガベージコレクションロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// ストレージ Quota 管理および一時ファイルガベージコレクションロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    [ObservableProperty]
    private string _quotaPrincipalIdText = string.Empty;

    [ObservableProperty]
    private long _quotaMaxBytes = 1_073_741_824;

    /// <summary>
    /// [DesktopQuotaPrincipalOption] SCR-032 の Quota 対象選択ドロップダウン項目を表します。
    /// </summary>
    /// <param name="Id">プリンシパル GUID。</param>
    /// <param name="DisplayName">ユーザー名またはグループ名。</param>
    public sealed record DesktopQuotaPrincipalOption(Guid Id, string DisplayName);

    /// <summary>
    /// [DesktopQuotaRow] SCR-032 登録済み Quota 一覧テーブル用の整形済み行レコードです。
    /// </summary>
    public sealed record DesktopQuotaRow(
        Guid Id,
        string PrincipalType,
        string PrincipalBadgeBackground,
        string PrincipalBadgeForeground,
        Guid PrincipalId,
        string PrincipalDisplayName,
        long MaxBytes,
        string MaxBytesDisplay,
        long UsedBytesCached,
        string UsageDisplay,
        double UsagePercent,
        bool ShowUsageBar,
        string UsageBarForeground,
        string UpdatedAtDisplay,
        DesktopQuota Raw);

    public IReadOnlyList<string> QuotaPrincipalTypeOptions { get; } = ["User", "Group"];
    public IReadOnlyList<string> QuotaUnitOptions => StorageSizeHelper.CapacityUnits;

    [ObservableProperty]
    private string _selectedQuotaPrincipalType = "User";

    public ObservableCollection<DesktopQuotaPrincipalOption> QuotaPrincipalOptions { get; } = [];

    [ObservableProperty]
    private DesktopQuotaPrincipalOption? _selectedQuotaPrincipal;

    [ObservableProperty]
    private decimal? _quotaLimitValue = 1m;

    [ObservableProperty]
    private string _selectedQuotaUnit = "GB";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQuotaLimitInputEnabled))]
    private bool _isQuotaUnlimited;

    /// <summary>無制限チェックが OFF の場合のみ容量数値・単位入力を有効化します。</summary>
    public bool IsQuotaLimitInputEnabled => !IsQuotaUnlimited;

    [ObservableProperty]
    private string _quotaFeedbackMessage = string.Empty;

    [ObservableProperty]
    private string _quotaFeedbackBackground = "#062E24";

    [ObservableProperty]
    private string _quotaFeedbackBorderBrush = "#22C55E";

    [ObservableProperty]
    private string _quotaFeedbackForeground = "#86EFAC";

    [ObservableProperty]
    private bool _isQuotasEmpty = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingDeleteQuota))]
    private DesktopQuotaRow? _pendingDeleteQuotaRow;

    /// <summary>Quota 削除確認バナーの表示可否を返します。</summary>
    public bool HasPendingDeleteQuota => PendingDeleteQuotaRow is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunTempGc))]
    [NotifyPropertyChangedFor(nameof(TempGcButtonText))]
    private bool _isTempGcRunning;

    /// <summary>操作権限があり、かつ GC 実行中でない場合のみ手動 GC ボタンを有効にします。</summary>
    public bool CanRunTempGc => CanOperate && !IsTempGcRunning;

    /// <summary>手動 GC ボタンの表示ラベルを返します。</summary>
    public string TempGcButtonText => IsTempGcRunning ? "手動 GC を実行中..." : "手動 GC を実行";

    [ObservableProperty]
    private bool _hasTempGcResult;

    [ObservableProperty]
    private string _tempGcStatusBadgeText = string.Empty;

    [ObservableProperty]
    private string _tempGcStatusBadgeBackground = "#064E3B";

    [ObservableProperty]
    private string _tempGcStatusBadgeForeground = "#A7F3D0";

    [ObservableProperty]
    private string _tempGcCardBackground = "#062E24";

    [ObservableProperty]
    private string _tempGcCardBorderBrush = "#22C55E";

    [ObservableProperty]
    private string _tempGcExecutedAtDisplay = "-";

    [ObservableProperty]
    private string _tempGcDeletedFilesDisplay = "0 件";

    [ObservableProperty]
    private string _tempGcFreedSpaceDisplay = "0 B";

    [ObservableProperty]
    private string _tempGcErrorMessage = string.Empty;

    private DesktopTempGcResult? _lastTempGcResult;

    partial void OnSelectedQuotaPrincipalTypeChanged(string value)
    {
        RebuildQuotaPrincipalOptions();
    }


    public ObservableCollection<DesktopQuota> Quotas { get; } = [];
    public ObservableCollection<DesktopQuotaRow> QuotaRows { get; } = [];

    /// <summary>
    /// [LoadQuotasAsync] Quota 一覧と FTP ユーザー／グループ一覧を取得し、対象選択肢と一覧テーブルを更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadQuotasAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        Guid? prevPrincipalId = SelectedQuotaPrincipal?.Id;

        Task<IReadOnlyList<DesktopQuota>> quotasTask = _apiClient.GetQuotasAsync(ct);
        Task<IReadOnlyList<DesktopFtpUser>> usersTask = _apiClient.GetUsersAsync(ct);
        Task<IReadOnlyList<DesktopFtpGroup>> groupsTask = _apiClient.GetGroupsAsync(ct);
        await Task.WhenAll(quotasTask, usersTask, groupsTask);

        Users.Clear();
        foreach (DesktopFtpUser u in usersTask.Result) Users.Add(u);

        Groups.Clear();
        foreach (DesktopFtpGroup g in groupsTask.Result) Groups.Add(g);

        Quotas.Clear();
        foreach (DesktopQuota q in quotasTask.Result) Quotas.Add(q);

        RebuildQuotaPrincipalOptions(prevPrincipalId);
        RebuildQuotaRows();
        _ = LoadRetentionDataAsync(ct);
        _ = LoadSmbCredentialProfilesAsync(ct);
        _ = LoadSmbSharesAsync(ct);
        OperationFeedback = $"クォータ設定を {QuotaRows.Count} 件読み込みました。";
    });

    /// <summary>
    /// [ApplyQuotaPreset] プリセットボタンの指定（"100 MB" / "1 GB" / "10 GB" / "100 GB"）を入力欄へ適用します。
    /// </summary>
    /// <param name="preset">プリセット表記文字列。</param>
    [RelayCommand]
    public void ApplyQuotaPreset(string? preset)
    {
        if (string.IsNullOrWhiteSpace(preset)) return;
        string[] parts = preset.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2 && decimal.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out decimal val))
        {
            IsQuotaUnlimited = false;
            QuotaLimitValue = val;
            SelectedQuotaUnit = parts[1].ToUpperInvariant();
        }
    }

    /// <summary>
    /// [SaveQuotaAsync] 選択中の対象および単位換算済みバイト数で Quota 設定を保存し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveQuotaAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SelectedQuotaPrincipal is null)
        {
            SetQuotaFeedback("対象ユーザーまたはグループを選択してください。", isError: true);
            return;
        }

        decimal inputVal = QuotaLimitValue ?? 0m;
        if (!StorageSizeHelper.TryToBytes(inputVal, SelectedQuotaUnit, IsQuotaUnlimited, out long bytes, out string? err))
        {
            SetQuotaFeedback(err ?? "上限容量の入力が不正です。", isError: true);
            return;
        }

        QuotaMaxBytes = bytes;
        QuotaPrincipalIdText = SelectedQuotaPrincipal.Id.ToString("D");

        bool ok = await _apiClient.UpsertQuotaAsync(SelectedQuotaPrincipalType, SelectedQuotaPrincipal.Id, bytes, ct);
        if (!ok)
        {
            SetQuotaFeedback(_apiClient.LastErrorMessage ?? "クォータ設定の保存に失敗しました。", isError: true);
            return;
        }

        SetQuotaFeedback($"「{SelectedQuotaPrincipal.DisplayName}」のクォータ上限({StorageSizeHelper.FormatBytes(bytes, true)})を保存しました。", isError: false);
        await LoadQuotasAsync(ct);
    });

    /// <summary>
    /// [EditQuotaRow] 選択された一覧行の Quota 対象と容量設定を上部フォームへ読み込みます。
    /// </summary>
    /// <param name="row">編集対象の Quota 行。</param>
    [RelayCommand]
    public void EditQuotaRow(DesktopQuotaRow? row)
    {
        if (row is null) return;
        SelectedQuotaPrincipalType = string.Equals(row.PrincipalType, "Group", StringComparison.OrdinalIgnoreCase)
            ? "Group"
            : "User";
        RebuildQuotaPrincipalOptions(row.PrincipalId);

        (decimal value, string unit, bool isUnlimited) = StorageSizeHelper.FromBytesToInput(row.MaxBytes);
        IsQuotaUnlimited = isUnlimited;
        QuotaLimitValue = value;
        SelectedQuotaUnit = unit;
        SetQuotaFeedback($"対象「{row.PrincipalDisplayName}」を編集フォームへ読み込みました。", isError: false);
    }

    /// <summary>
    /// [RequestDeleteQuotaRow] 指定された Quota 行の削除確認バナーを表示します。
    /// </summary>
    /// <param name="row">削除確認対象の Quota 行。</param>
    [RelayCommand]
    public void RequestDeleteQuotaRow(DesktopQuotaRow? row)
    {
        PendingDeleteQuotaRow = row;
    }

    /// <summary>
    /// [CancelDeleteQuotaRow] Quota 削除確認バナーを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelDeleteQuotaRow()
    {
        PendingDeleteQuotaRow = null;
    }

    /// <summary>
    /// [ConfirmDeleteQuotaRowAsync] 削除確認後に指定 Quota 設定を API で削除し、一覧を再読込します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task ConfirmDeleteQuotaRowAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopQuotaRow? target = PendingDeleteQuotaRow;
        PendingDeleteQuotaRow = null;
        if (target is null) return;

        bool ok = await _apiClient.DeleteQuotaAsync(target.Id, ct);
        if (!ok)
        {
            SetQuotaFeedback(_apiClient.LastErrorMessage ?? "クォータ設定の削除に失敗しました。", isError: true);
            return;
        }

        SetQuotaFeedback($"「{target.PrincipalDisplayName}」のクォータ設定を削除しました。", isError: false);
        await LoadQuotasAsync(ct);
    });

    /// <summary>
    /// [RunTempGcAsync] 一時ファイル手動 GC を実行し、サマリーカードおよび Raw JSON を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task RunTempGcAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        IsTempGcRunning = true;
        try
        {
            DesktopTempGcResult? res = await _apiClient.RunTempGcDetailedAsync(ct);
            if (res is null)
            {
                _lastTempGcResult = null;
                HasTempGcResult = true;
                TempGcStatusBadgeText = "エラー";
                TempGcStatusBadgeBackground = "#7F1D1D";
                TempGcStatusBadgeForeground = "#FECACA";
                TempGcCardBackground = "#2A1215";
                TempGcCardBorderBrush = "#EF4444";
                TempGcExecutedAtDisplay = FormatUiDateTime(DateTimeOffset.UtcNow, "yyyy/MM/dd HH:mm:ss");
                TempGcDeletedFilesDisplay = "0 件";
                TempGcFreedSpaceDisplay = "0 B";
                TempGcErrorMessage = _apiClient.LastErrorMessage ?? "手動 GC の実行に失敗しました。";
                OperationFeedback = TempGcErrorMessage;
                return;
            }

            _lastTempGcResult = res;
            ApplyTempGcResultDisplay(res);
            OperationFeedback = $"手動 GC 完了: 削除 {res.DeletedTempFiles} 件 / 解放 {StorageSizeHelper.FormatBytes(res.FreedBytes)}";
        }
        finally
        {
            IsTempGcRunning = false;
        }
    });

    /// <summary>
    /// [SaveQuotaAndRunGcAsync] 互換用コマンド：GUID が指定されていれば Quota 更新を行い、一時ファイル GC を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveQuotaAndRunGcAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (Guid.TryParse(QuotaPrincipalIdText, out Guid pid))
        {
            await _apiClient.UpsertQuotaAsync("User", pid, QuotaMaxBytes, ct);
        }

        DesktopTempGcResult? res = await _apiClient.RunTempGcDetailedAsync(ct);
        if (res is not null)
        {
            _lastTempGcResult = res;
            ApplyTempGcResultDisplay(res);
        }

        OperationFeedback = res is not null ? "Quota / GC completed." : "GC failed.";
    });

    /// <summary>
    /// [SetQuotaFeedback] SCR-032 上段カードのインライン通知バナー表示を更新します。
    /// </summary>
    private void SetQuotaFeedback(string message, bool isError)
    {
        QuotaFeedbackMessage = message;
        OperationFeedback = message;
        if (isError)
        {
            QuotaFeedbackBackground = "#3B1114";
            QuotaFeedbackBorderBrush = "#EF4444";
            QuotaFeedbackForeground = "#FECACA";
        }
        else
        {
            QuotaFeedbackBackground = "#062E24";
            QuotaFeedbackBorderBrush = "#22C55E";
            QuotaFeedbackForeground = "#86EFAC";
        }
    }

    /// <summary>
    /// [RebuildQuotaPrincipalOptions] 選択中種別に応じてユーザー名またはグループ名選択肢を構築します。
    /// </summary>
    private void RebuildQuotaPrincipalOptions(Guid? preferredId = null)
    {
        Guid? targetId = preferredId ?? SelectedQuotaPrincipal?.Id;
        QuotaPrincipalOptions.Clear();

        if (string.Equals(SelectedQuotaPrincipalType, "Group", StringComparison.OrdinalIgnoreCase))
        {
            foreach (DesktopFtpGroup g in Groups)
            {
                QuotaPrincipalOptions.Add(new DesktopQuotaPrincipalOption(g.Id, g.Name));
            }
        }
        else
        {
            foreach (DesktopFtpUser u in Users)
            {
                QuotaPrincipalOptions.Add(new DesktopQuotaPrincipalOption(u.Id, u.Username));
            }
        }

        SelectedQuotaPrincipal = (targetId is { } tid
                ? QuotaPrincipalOptions.FirstOrDefault(o => o.Id == tid)
                : null)
            ?? QuotaPrincipalOptions.FirstOrDefault();
    }

    /// <summary>
    /// [RebuildQuotaRows] キャッシュ済み Quotas を名前解決・容量整形・表示タイムゾーン変換して QuotaRows を再構築します。
    /// </summary>
    private void RebuildQuotaRows()
    {
        Dictionary<Guid, string> userMap = Users.ToDictionary(u => u.Id, u => u.Username);
        Dictionary<Guid, string> groupMap = Groups.ToDictionary(g => g.Id, g => g.Name);

        QuotaRows.Clear();
        foreach (DesktopQuota q in Quotas)
        {
            bool isGroup = string.Equals(q.PrincipalType, "Group", StringComparison.OrdinalIgnoreCase);
            string resolvedName = isGroup
                ? (groupMap.TryGetValue(q.PrincipalId, out string? gn) ? gn : $"未登録 ({q.PrincipalId.ToString("D")[..8]}...)")
                : (userMap.TryGetValue(q.PrincipalId, out string? un) ? un : $"未登録 ({q.PrincipalId.ToString("D")[..8]}...)");

            bool hasLimit = q.MaxBytes > 0;
            double pct = StorageSizeHelper.CalculateUsagePercent(q.UsedBytesCached, q.MaxBytes);
            string usedText = StorageSizeHelper.FormatBytes(q.UsedBytesCached);
            string usageDisplay = hasLimit
                ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{usedText} ({pct:0.0}%)")
                : usedText;
            string barColor = pct >= 90 ? "#EF4444" : (pct >= 75 ? "#F59E0B" : "#38BDF8");

            QuotaRows.Add(new DesktopQuotaRow(
                q.Id,
                isGroup ? "Group" : "User",
                isGroup ? "#3B0764" : "#0F766E",
                isGroup ? "#E9D5FF" : "#CCFBF1",
                q.PrincipalId,
                resolvedName,
                q.MaxBytes,
                StorageSizeHelper.FormatBytes(q.MaxBytes, zeroAsUnlimited: true),
                q.UsedBytesCached,
                usageDisplay,
                pct,
                hasLimit,
                barColor,
                q.UpdatedAtUtc is { } uat ? FormatUiDateTime(uat, "yyyy/MM/dd HH:mm:ss") : "-",
                q));
        }

        IsQuotasEmpty = QuotaRows.Count == 0;
    }

    /// <summary>
    /// [ApplyTempGcResultDisplay] 手動 GC 実行結果サマリー表示プロパティを更新します。
    /// </summary>
    private void ApplyTempGcResultDisplay(DesktopTempGcResult res)
    {
        HasTempGcResult = true;
        TempGcStatusBadgeText = "成功";
        TempGcStatusBadgeBackground = "#064E3B";
        TempGcStatusBadgeForeground = "#A7F3D0";
        TempGcCardBackground = "#062E24";
        TempGcCardBorderBrush = "#22C55E";
        TempGcExecutedAtDisplay = FormatUiDateTime(res.ExecutedAtUtc, "yyyy/MM/dd HH:mm:ss");
        TempGcDeletedFilesDisplay = $"{res.DeletedTempFiles} 件";
        TempGcFreedSpaceDisplay = StorageSizeHelper.FormatBytes(res.FreedBytes);
        TempGcErrorMessage = string.Empty;
    }

}
