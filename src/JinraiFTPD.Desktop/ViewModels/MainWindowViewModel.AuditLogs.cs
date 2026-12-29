// ============================================================================
// ファイル名 : MainWindowViewModel.AuditLogs.cs
// 機能概要   : 監査ログ検索・期間フィルタ・ページング・ハッシュチェーン整合性検証・表示整形ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// 監査ログ検索・期間フィルタ・ページング・ハッシュチェーン整合性検証・表示整形ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// [DesktopAuditDetailItem] 選択レコード詳細に表示する日本語ラベル付きキー/値項目です。
    /// </summary>
    public sealed record DesktopAuditDetailItem(string Label, string Value, bool IsMultiline = false);

    /// <summary>
    /// [DesktopAuditLogRow] SCR-043 監査ログ一覧・詳細表示用の整形済み行レコードです。
    /// </summary>
    public sealed record DesktopAuditLogRow(
        Guid Id,
        string TimestampDisplay,
        string Category,
        string CategoryBadgeBackground,
        string CategoryBadgeForeground,
        string Action,
        string Result,
        bool IsFailureResult,
        string ResultBadgeBackground,
        string ResultBadgeForeground,
        string ActorDisplay,
        string SourceIp,
        string TargetResource,
        string ShortEntryHash,
        string EntryHash,
        string PrevHash,
        string DetailJsonPretty,
        DesktopAuditLog Raw,
        string ActorDetailDisplay = "",
        IReadOnlyList<DesktopAuditDetailItem>? DetailItems = null,
        bool HasDetailItems = false);


    [ObservableProperty]
    private string _auditIntegritySummary = "未検証";

    [ObservableProperty]
    private bool _hasAuditIntegrityResult;

    [ObservableProperty]
    private bool _isAuditIntegrityValid;

    [ObservableProperty]
    private string _auditIntegrityStatusTitle = "整合性検証: 未実行(上の「ハッシュチェーン整合性検証を実行」を押してください)";

    [ObservableProperty]
    private string _auditIntegrityVerifiedAtText = "-";

    [ObservableProperty]
    private string _auditIntegrityCheckedCountText = "0 件";

    [ObservableProperty]
    private string _auditIntegrityDetailText = string.Empty;

    [ObservableProperty]
    private string _auditIntegrityCardBackground = "#0F172A";

    [ObservableProperty]
    private string _auditIntegrityCardBorderBrush = "#334155";

    [ObservableProperty]
    private string _auditIntegrityStatusForeground = "#CBD5E1";

    public IReadOnlyList<string> AuditCategoryFilterOptions { get; } = ["ALL", "AUTH", "SETTINGS", "USER", "VFS", "OTHER"];
    public IReadOnlyList<string> AuditResultFilterOptions { get; } = ["ALL", "SUCCESS", "FAILURE"];
    public IReadOnlyList<int> AuditPageSizeOptions { get; } = [20, 50, 100, 200];

    [ObservableProperty]
    private DateTime? _auditStartDate;

    [ObservableProperty]
    private DateTime? _auditEndDate;

    [ObservableProperty]
    private string _auditDateValidationError = string.Empty;

    [ObservableProperty]
    private string _selectedAuditCategoryFilter = "ALL";

    [ObservableProperty]
    private string _selectedAuditResultFilter = "ALL";

    [ObservableProperty]
    private string _auditSearchQuery = string.Empty;

    [ObservableProperty]
    private int _selectedAuditPageSize = 50;

    [ObservableProperty]
    private int _auditCurrentPage = 1;

    [ObservableProperty]
    private int _auditTotalPages;

    [ObservableProperty]
    private int _auditTotalCount;

    [ObservableProperty]
    private bool _auditHasPreviousPage;

    [ObservableProperty]
    private bool _auditHasNextPage;

    [ObservableProperty]
    private bool _isAuditLogEmpty = true;

    [ObservableProperty]
    private string _auditPaginationSummaryText = "全 0 件(ページ 0 / 0)";

    [ObservableProperty]
    private string _auditLogCountText = "0 件";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedAuditLog))]
    [NotifyPropertyChangedFor(nameof(HasSelectedAuditDetailItems))]
    [NotifyPropertyChangedFor(nameof(IsSelectedAuditDetailEmpty))]
    private DesktopAuditLogRow? _selectedAuditLogRow;

    /// <summary>監査ログ行が選択されているかどうかを返します。</summary>
    public bool HasSelectedAuditLog => SelectedAuditLogRow is not null;

    /// <summary>選択中の監査ログに表示可能な構造化詳細項目があるかどうかを返します。</summary>
    public bool HasSelectedAuditDetailItems => SelectedAuditLogRow is { HasDetailItems: true };

    /// <summary>選択中の監査ログに構造化詳細項目が存在しないかどうかを返します。</summary>
    public bool IsSelectedAuditDetailEmpty => SelectedAuditLogRow is { HasDetailItems: false };

    private IReadOnlyList<DesktopActiveAdminSession> _cachedActiveSessions = [];
    private DesktopAuditIntegrity? _lastAuditIntegrity;
    private DesktopSystemInfo? _lastSystemInfo;
    private bool _suppressAuditAutoReload;
    private bool _auditDateUserModified;
    private CancellationTokenSource? _auditSearchDebounceCts;
    private static readonly JsonSerializerOptions PrettyJsonOptions = new() { WriteIndented = true };

    partial void OnAuditStartDateChanged(DateTime? value) => HandleAuditDateFilterChanged();
    partial void OnAuditEndDateChanged(DateTime? value) => HandleAuditDateFilterChanged();

    partial void OnSelectedAuditCategoryFilterChanged(string value)
    {
        if (_suppressAuditAutoReload) return;
        AuditCurrentPage = 1;
        if (IsAuthenticated && IsScr043) _ = LoadAuditLogsAsync();
    }

    partial void OnSelectedAuditResultFilterChanged(string value)
    {
        if (_suppressAuditAutoReload) return;
        AuditCurrentPage = 1;
        if (IsAuthenticated && IsScr043) _ = LoadAuditLogsAsync();
    }

    partial void OnAuditSearchQueryChanged(string value)
    {
        if (_suppressAuditAutoReload) return;
        AuditCurrentPage = 1;
        if (!IsAuthenticated || !IsScr043) return;
        CancelAndDisposeCts(ref _auditSearchDebounceCts);
        var cts = new CancellationTokenSource();
        _auditSearchDebounceCts = cts;
        _ = DebounceAuditSearchReloadAsync(cts.Token);
    }

    /// <summary>
    /// [OnSelectedAuditPageSizeChanged] 表示件数変更時にページ番号を 1 へリセットし、SCR-043 表示中なら再取得します。
    /// </summary>
    /// <param name="value">変更後の表示件数。</param>
    partial void OnSelectedAuditPageSizeChanged(int value)
    {
        if (_suppressAuditAutoReload) return;
        AuditCurrentPage = 1;
        if (IsAuthenticated && IsScr043)
        {
            _ = LoadAuditLogsAsync();
        }
    }


    public ObservableCollection<DesktopAuditLog> AuditLogs { get; } = [];
    public ObservableCollection<DesktopAuditLogRow> AuditLogRows { get; } = [];


    /// <summary>
    /// [InitializeDefaultAuditDateRange] 適用中表示タイムゾーンにおける当日日付を開始日・終了日へ設定します。
    /// </summary>
    /// <param name="overrideNowUtc">テスト等で使用する任意基準 UTC 時刻（省略時は UtcNowProvider）。</param>
    internal void InitializeDefaultAuditDateRange(DateTimeOffset? overrideNowUtc = null)
    {
        DateOnly today = DisplayTimeZoneHelper.GetTodayDate(overrideNowUtc ?? UtcNowProvider(), ActiveDisplayTimeZone);
        DateTime dt = today.ToDateTime(TimeOnly.MinValue);
        _suppressAuditAutoReload = true;
        try
        {
            AuditStartDate = dt;
            AuditEndDate = dt;
            AuditCurrentPage = 1;
            AuditDateValidationError = string.Empty;
        }
        finally
        {
            _suppressAuditAutoReload = false;
        }
    }

    /// <summary>
    /// [SetAuditRangeToday] 監査ログの期間フィルタを適用中タイムゾーンの当日に設定して 1 ページ目から検索します。
    /// </summary>
    [RelayCommand]
    public Task SetAuditRangeTodayAsync(CancellationToken ct = default)
    {
        _auditDateUserModified = true;
        InitializeDefaultAuditDateRange();
        return IsAuthenticated ? LoadAuditLogsAsync(ct) : Task.CompletedTask;
    }

    /// <summary>
    /// [SetAuditRangeLast7DaysAsync] 監査ログの期間フィルタを直近 7 日間へ設定して 1 ページ目から検索します。
    /// </summary>
    [RelayCommand]
    public Task SetAuditRangeLast7DaysAsync(CancellationToken ct = default)
    {
        _auditDateUserModified = true;
        DateOnly today = DisplayTimeZoneHelper.GetTodayDate(UtcNowProvider(), ActiveDisplayTimeZone);
        DateOnly start = today.AddDays(-6);
        _suppressAuditAutoReload = true;
        try
        {
            AuditStartDate = start.ToDateTime(TimeOnly.MinValue);
            AuditEndDate = today.ToDateTime(TimeOnly.MinValue);
            AuditCurrentPage = 1;
            AuditDateValidationError = string.Empty;
        }
        finally
        {
            _suppressAuditAutoReload = false;
        }

        return IsAuthenticated ? LoadAuditLogsAsync(ct) : Task.CompletedTask;
    }

    /// <summary>
    /// [ClearAuditDateRangeAsync] 監査ログの期間フィルタをクリアして全期間から 1 ページ目を取得します。
    /// </summary>
    [RelayCommand]
    public Task ClearAuditDateRangeAsync(CancellationToken ct = default)
    {
        _auditDateUserModified = true;
        _suppressAuditAutoReload = true;
        try
        {
            AuditStartDate = null;
            AuditEndDate = null;
            AuditCurrentPage = 1;
            AuditDateValidationError = string.Empty;
        }
        finally
        {
            _suppressAuditAutoReload = false;
        }

        return IsAuthenticated ? LoadAuditLogsAsync(ct) : Task.CompletedTask;
    }

    /// <summary>
    /// [SearchAuditLogsAsync] ページ番号を 1 へリセットし、現在の条件で監査ログを検索します。
    /// </summary>
    [RelayCommand]
    public Task SearchAuditLogsAsync(CancellationToken ct = default)
    {
        AuditCurrentPage = 1;
        return LoadAuditLogsAsync(ct);
    }

    /// <summary>
    /// [AuditPreviousPageAsync] 監査ログの前のページを取得します。
    /// </summary>
    [RelayCommand]
    public Task AuditPreviousPageAsync(CancellationToken ct = default)
    {
        if (!AuditHasPreviousPage || AuditCurrentPage <= 1)
        {
            return Task.CompletedTask;
        }

        AuditCurrentPage--;
        return LoadAuditLogsAsync(ct);
    }

    /// <summary>
    /// [AuditNextPageAsync] 監査ログの次のページを取得します。
    /// </summary>
    [RelayCommand]
    public Task AuditNextPageAsync(CancellationToken ct = default)
    {
        if (!AuditHasNextPage)
        {
            return Task.CompletedTask;
        }

        AuditCurrentPage++;
        return LoadAuditLogsAsync(ct);
    }

    /// <summary>
    /// [LoadAuditLogsAsync] 期間・フィルタ・ページング条件を検証して監査ログ一覧を取得し、表示を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadAuditLogsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!TryBuildAuditDateRange(out DateTimeOffset? fromUtc, out DateTimeOffset? toUtc))
        {
            return;
        }

        DesktopAuditLogPage? result = await _apiClient.GetAuditLogsPagedAsync(
            fromUtc: fromUtc,
            toUtc: toUtc,
            page: AuditCurrentPage,
            pageSize: SelectedAuditPageSize,
            category: SelectedAuditCategoryFilter,
            result: SelectedAuditResultFilter,
            keyword: AuditSearchQuery,
            ct: ct);

        if (result is null)
        {
            AuditLogs.Clear();
            ApplyPagedAuditMetadata(0, 1, SelectedAuditPageSize, 0, false, false);
            RebuildAuditLogRows();
            OperationFeedback = _apiClient.LastErrorMessage ?? "監査ログの取得に失敗しました。";
            return;
        }

        ApplyPagedAuditResponse(result);
        OperationFeedback = AuditTotalCount == 0
            ? "指定された期間・条件に一致する監査ログはありません。"
            : $"監査ログを読み込みました。{AuditPaginationSummaryText}です。";
    });

    /// <summary>
    /// [VerifyAuditLogsAsync] 監査ログの現在ページを取得し、ハッシュチェーン全体の改ざん検知検証を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：検証結果は AuditIntegritySummary、詳細ステータスカード、および OperationFeedback へ反映されます。
    /// </remarks>
    [RelayCommand]
    public Task VerifyAuditLogsAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopAuditLogPage? pageRes = null;
        if (TryBuildAuditDateRange(out DateTimeOffset? fromUtc, out DateTimeOffset? toUtc))
        {
            pageRes = await _apiClient.GetAuditLogsPagedAsync(
                fromUtc: fromUtc,
                toUtc: toUtc,
                page: AuditCurrentPage,
                pageSize: SelectedAuditPageSize,
                category: SelectedAuditCategoryFilter,
                result: SelectedAuditResultFilter,
                keyword: AuditSearchQuery,
                ct: ct);
            if (pageRes is not null)
            {
                ApplyPagedAuditResponse(pageRes);
            }
        }

        DesktopAuditIntegrity? res = await _apiClient.VerifyAuditIntegrityAsync(ct);
        _lastAuditIntegrity = res;
        ApplyAuditIntegrityDisplay(res);
        OperationFeedback = $"Audit verification: {AuditIntegritySummary}";
    });

    /// <summary>
    /// [HandleAuditDateFilterChanged] 開始日・終了日の変更時に整合性チェックを行い、妥当であれば 1 ページ目から再検索します。
    /// </summary>
    private void HandleAuditDateFilterChanged()
    {
        if (_suppressAuditAutoReload) return;
        _auditDateUserModified = true;
        AuditCurrentPage = 1;
        if (!TryBuildAuditDateRange(out _, out _))
        {
            return;
        }

        if (IsAuthenticated && IsScr043)
        {
            _ = LoadAuditLogsAsync();
        }
    }

    /// <summary>
    /// [DebounceAuditSearchReloadAsync] キーワード連続入力時の過剰な API 呼び出しを抑制するため 300ms 待機後に再読込を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    private async Task DebounceAuditSearchReloadAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(300, ct);
            await InvokeOnUiThreadAsync(() =>
            {
                if (IsAuthenticated && IsScr043)
                {
                    _ = LoadAuditLogsAsync();
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer input
        }
    }

    /// <summary>
    /// [TryBuildAuditDateRange] 入力された開始日・終了日を表示タイムゾーンの UTC 範囲へ変換・検証します。
    /// </summary>
    /// <param name="fromUtc">変換後の開始 UTC 日時。</param>
    /// <param name="toUtc">変換後の終了 UTC 日時。</param>
    /// <returns>範囲が有効な場合は true、逆転エラー時は false。</returns>
    private bool TryBuildAuditDateRange(out DateTimeOffset? fromUtc, out DateTimeOffset? toUtc)
    {
        DateOnly? start = AuditStartDate.HasValue ? DateOnly.FromDateTime(AuditStartDate.Value) : null;
        DateOnly? end = AuditEndDate.HasValue ? DateOnly.FromDateTime(AuditEndDate.Value) : null;
        bool valid = DisplayTimeZoneHelper.TryGetDateRangeUtc(start, end, ActiveDisplayTimeZone, out fromUtc, out toUtc, out string? error);
        if (!valid)
        {
            AuditDateValidationError = error ?? "開始日は終了日以前の日付を指定してください。";
            OperationFeedback = AuditDateValidationError;
            return false;
        }

        AuditDateValidationError = string.Empty;
        return true;
    }

    /// <summary>
    /// [ApplyPagedAuditResponse] API から取得したページング済み監査ログレスポンスをコレクションと状態プロパティへ反映します。
    /// </summary>
    /// <param name="result">取得したページレスポンス。</param>
    private void ApplyPagedAuditResponse(DesktopAuditLogPage result)
    {
        AuditLogs.Clear();
        foreach (DesktopAuditLog l in result.Items)
        {
            AuditLogs.Add(l);
        }

        ApplyPagedAuditMetadata(
            result.TotalCount,
            result.Page,
            result.PageSize,
            result.TotalPages,
            result.HasPreviousPage,
            result.HasNextPage);
        RebuildAuditLogRows();
    }

    /// <summary>
    /// [ApplyPagedAuditMetadata] ページネーション状態の各種表示プロパティを更新します。
    /// </summary>
    private void ApplyPagedAuditMetadata(
        int totalCount,
        int page,
        int pageSize,
        int totalPages,
        bool hasPreviousPage,
        bool hasNextPage)
    {
        AuditTotalCount = totalCount;
        AuditCurrentPage = Math.Max(1, page);
        AuditTotalPages = Math.Max(0, totalPages);
        AuditHasPreviousPage = hasPreviousPage;
        AuditHasNextPage = hasNextPage;
        IsAuditLogEmpty = totalCount == 0 || AuditLogs.Count == 0;

        if (IsAuditLogEmpty)
        {
            AuditPaginationSummaryText = "全 0 件(ページ 0 / 0)";
            AuditLogCountText = "0 件";
        }
        else
        {
            int start = (AuditCurrentPage - 1) * pageSize + 1;
            int end = start + AuditLogs.Count - 1;
            AuditPaginationSummaryText = $"全 {totalCount} 件中 {start}〜{end} 件を表示(ページ {AuditCurrentPage} / {AuditTotalPages})";
            AuditLogCountText = AuditPaginationSummaryText;
        }
    }


    /// <summary>
    /// [RebuildAuditLogRows] サーバーから取得済みの現在ページ AuditLogs を表示タイムゾーンで整形し AuditLogRows を再構築します。
    /// </summary>
    private void RebuildAuditLogRows()
    {
        Guid? prevSelectedId = SelectedAuditLogRow?.Id;
        AuditLogRows.Clear();

        foreach (DesktopAuditLog item in AuditLogs)
        {
            string cat = ClassifyAuditCategory(item.Action);
            bool isFail = IsAuditFailureResult(item.Result);

            (string catBg, string catFg) = cat switch
            {
                "AUTH" => ("#1E3A8A", "#BFDBFE"),
                "SETTINGS" => ("#3B0764", "#E9D5FF"),
                "USER" => ("#0F766E", "#CCFBF1"),
                "VFS" => ("#78350F", "#FEF3C7"),
                _ => ("#1E293B", "#CBD5E1"),
            };

            string resBg = isFail ? "#7F1D1D" : "#064E3B";
            string resFg = isFail ? "#FECACA" : "#A7F3D0";
            string actorDisplayName = !string.IsNullOrWhiteSpace(item.ActorDisplayName)
                ? item.ActorDisplayName
                : (item.ActorId ?? string.Empty);
            string actor = string.IsNullOrWhiteSpace(actorDisplayName)
                ? item.ActorType
                : $"{item.ActorType}: {actorDisplayName}";
            string actorDetail = !string.IsNullOrWhiteSpace(item.ActorId)
                && !string.IsNullOrWhiteSpace(actorDisplayName)
                && !string.Equals(actorDisplayName, item.ActorId, StringComparison.OrdinalIgnoreCase)
                ? $"{actor} (ID: {item.ActorId})"
                : actor;
            string shortHash = !string.IsNullOrEmpty(item.EntryHash) && item.EntryHash.Length > 12
                ? $"{item.EntryHash[..12]}..."
                : (string.IsNullOrEmpty(item.EntryHash) ? "-" : item.EntryHash);

            IReadOnlyList<DesktopAuditDetailItem> detailItems = ParseAuditDetailItems(item.DetailJson);
            AuditLogRows.Add(new DesktopAuditLogRow(
                item.Id,
                FormatUiDateTime(item.OccurredAtUtc, "yyyy/MM/dd HH:mm:ss"),
                cat,
                catBg,
                catFg,
                item.Action,
                item.Result,
                isFail,
                resBg,
                resFg,
                actor,
                string.IsNullOrWhiteSpace(item.SourceIp) ? "-" : item.SourceIp,
                string.IsNullOrWhiteSpace(item.TargetResource) ? "-" : item.TargetResource,
                shortHash,
                item.EntryHash,
                item.PrevHash,
                PrettyFormatAuditJson(item.DetailJson),
                item,
                actorDetail,
                detailItems,
                detailItems.Count > 0));
        }

        IsAuditLogEmpty = AuditLogs.Count == 0;
        if (prevSelectedId is { } selId)
        {
            SelectedAuditLogRow = AuditLogRows.FirstOrDefault(r => r.Id == selId);
        }
    }

    /// <summary>
    /// [ApplyAuditIntegrityDisplay] ハッシュチェーン整合性検証結果をステータスカード用プロパティへ反映します。
    /// </summary>
    /// <param name="res">検証結果 DTO。</param>
    private void ApplyAuditIntegrityDisplay(DesktopAuditIntegrity? res)
    {
        if (res is null)
        {
            HasAuditIntegrityResult = true;
            IsAuditIntegrityValid = false;
            AuditIntegritySummary = "検証失敗";
            AuditIntegrityStatusTitle = "⚠ ハッシュチェーン整合性検証に失敗しました";
            AuditIntegrityVerifiedAtText = FormatUiDateTime(DateTimeOffset.UtcNow, "yyyy/MM/dd HH:mm:ss");
            AuditIntegrityCheckedCountText = "-";
            AuditIntegrityDetailText = _apiClient.LastErrorMessage ?? "サーバーから検証結果を取得できませんでした。";
            AuditIntegrityCardBackground = "#2A1215";
            AuditIntegrityCardBorderBrush = "#EF4444";
            AuditIntegrityStatusForeground = "#FECACA";
            return;
        }

        HasAuditIntegrityResult = true;
        IsAuditIntegrityValid = res.IsValid;
        AuditIntegritySummary = $"Valid={res.IsValid}, Checked={res.CheckedCount}";
        AuditIntegrityCheckedCountText = $"{res.CheckedCount} 件";
        AuditIntegrityVerifiedAtText = res.VerifiedAtUtc is { } vat
            ? FormatUiDateTime(vat, "yyyy/MM/dd HH:mm:ss")
            : FormatUiDateTime(DateTimeOffset.UtcNow, "yyyy/MM/dd HH:mm:ss");

        if (res.IsValid)
        {
            AuditIntegrityStatusTitle = $"✓ ハッシュチェーン整合性: 正常(全 {res.CheckedCount} 件の改ざんなし)";
            AuditIntegrityDetailText = res.CheckedCount > 0
                ? $"先頭ハッシュ: {res.FirstEntryHash ?? "-"}\n末尾ハッシュ: {res.LastEntryHash ?? "-"}"
                : "監査ログレコードは 0 件です。ジェネシス状態で正常です。";
            AuditIntegrityCardBackground = "#062E24";
            AuditIntegrityCardBorderBrush = "#22C55E";
            AuditIntegrityStatusForeground = "#86EFAC";
        }
        else
        {
            AuditIntegrityStatusTitle = "⚠ ハッシュチェーン不整合(改ざんの可能性)を検出しました";
            AuditIntegrityDetailText = $"不整合レコード ID: {res.MismatchRecordId?.ToString() ?? "-"}\n期待値 PrevHash: {res.ExpectedPrevHash ?? "-"}\n実測値 PrevHash: {res.ActualPrevHash ?? "-"}";
            AuditIntegrityCardBackground = "#3B1114";
            AuditIntegrityCardBorderBrush = "#EF4444";
            AuditIntegrityStatusForeground = "#FECACA";
        }
    }

    /// <summary>
    /// [ClassifyAuditCategory] 監査ログのアクション名から表示用カテゴリを分類します。
    /// </summary>
    /// <param name="action">アクション文字列。</param>
    /// <returns>カテゴリ文字列。</returns>
    private static string ClassifyAuditCategory(string? action)
    {
        string a = (action ?? string.Empty).ToUpperInvariant();
        if (a.Contains("LOGIN", StringComparison.Ordinal) || a.Contains("MFA", StringComparison.Ordinal)
            || a.Contains("TOTP", StringComparison.Ordinal) || a.Contains("PASSKEY", StringComparison.Ordinal)
            || a.Contains("SESSION", StringComparison.Ordinal) || a.Contains("BOOTSTRAP", StringComparison.Ordinal)
            || a.Contains("LOGOUT", StringComparison.Ordinal) || a.Contains("LOCK", StringComparison.Ordinal))
        {
            return "AUTH";
        }

        if (a.Contains("SETTING", StringComparison.Ordinal) || a.Contains("CERT", StringComparison.Ordinal)
            || a.Contains("TLS", StringComparison.Ordinal) || a.Contains("ACL_CLIENT", StringComparison.Ordinal))
        {
            return "SETTINGS";
        }

        if (a.Contains("USER", StringComparison.Ordinal) || a.Contains("GROUP", StringComparison.Ordinal)
            || a.Contains("ADMIN", StringComparison.Ordinal))
        {
            return "USER";
        }

        if (a.Contains("MOUNT", StringComparison.Ordinal) || a.Contains("ACL", StringComparison.Ordinal)
            || a.Contains("QUOTA", StringComparison.Ordinal) || a.Contains("GC", StringComparison.Ordinal)
            || a.Contains("VFS", StringComparison.Ordinal))
        {
            return "VFS";
        }

        return "OTHER";
    }

    /// <summary>
    /// [IsAuditFailureResult] 監査ログ結果が失敗または拒否系であるかを判定します。
    /// </summary>
    /// <param name="result">結果文字列。</param>
    /// <returns>失敗系の場合は true。</returns>
    private static bool IsAuditFailureResult(string? result)
    {
        string u = (result ?? string.Empty).ToUpperInvariant();
        return u.Contains("FAIL", StringComparison.Ordinal) || u.Contains("DENY", StringComparison.Ordinal)
            || u.Contains("DENIED", StringComparison.Ordinal) || u.Contains("ERROR", StringComparison.Ordinal)
            || u.Contains("BLOCK", StringComparison.Ordinal) || u.Contains("LOCK", StringComparison.Ordinal);
    }

    /// <summary>
    /// [PrettyFormatAuditJson] 詳細 JSON 文字列をインデント整形して返します。
    /// </summary>
    /// <param name="raw">整形前の JSON 文字列。</param>
    /// <returns>整形後の文字列。</returns>
    private static string PrettyFormatAuditJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "{}";
        try
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            return JsonSerializer.Serialize(doc.RootElement, PrettyJsonOptions);
        }
        catch
        {
            return raw;
        }
    }

    private static readonly Dictionary<string, string> AuditDetailKeyLabels = new(StringComparer.Ordinal)
    {
        ["mode"] = "認証方式",
        ["deviceName"] = "デバイス名",
        ["kex"] = "鍵交換アルゴリズム",
        ["kexAlgorithm"] = "鍵交換アルゴリズム",
        ["reason"] = "理由",
        ["username"] = "ユーザー名",
        ["userName"] = "ユーザー名",
        ["role"] = "ロール",
        ["ip"] = "接続元 IP",
        ["remoteIp"] = "接続元 IP",
        ["sourceIp"] = "接続元 IP",
        ["clientIp"] = "接続元 IP",
        ["format"] = "出力形式",
        ["from"] = "開始日時",
        ["to"] = "終了日時",
        ["count"] = "件数",
        ["totalCount"] = "合計件数",
        ["generation"] = "設定世代",
        ["protocol"] = "プロトコル",
        ["port"] = "ポート",
        ["virtualPath"] = "仮想パス",
        ["physicalPath"] = "物理パス",
        ["mountId"] = "マウント ID",
        ["providerType"] = "ストレージ種別",
        ["isReadOnly"] = "読み取り専用",
        ["isEnabled"] = "有効状態",
        ["enabled"] = "有効状態",
        ["status"] = "状態",
        ["message"] = "メッセージ",
        ["error"] = "エラー",
        ["fileName"] = "ファイル名",
        ["sizeBytes"] = "サイズ (バイト)",
        ["direction"] = "方向",
        ["peerName"] = "ピア名",
        ["nodeId"] = "ノード ID",
        ["shareId"] = "共有リンク ID",
        ["moduleId"] = "モジュール ID",
        ["fingerprint"] = "フィンガープリント",
        ["subject"] = "サブジェクト",
        ["issuer"] = "発行者",
        ["category"] = "カテゴリ",
        ["categories"] = "対象カテゴリ",
        ["retentionDays"] = "保持日数",
        ["backupDirectory"] = "保存先ディレクトリ",
        ["scheduleFrequency"] = "実行スケジュール",
        ["timeOfDay"] = "実行時刻",
        ["config"] = "設定内容",
    };

    /// <summary>
    /// [ParseAuditDetailItems] 詳細 JSON を日本語ラベル付きキー/値項目一覧へ変換します。
    /// </summary>
    /// <param name="raw">DB に保存された詳細 JSON 文字列。</param>
    /// <returns>構造化されたキー/値項目一覧(空・<c>{}</c>・null の場合は空リスト)。</returns>
    public static IReadOnlyList<DesktopAuditDetailItem> ParseAuditDetailItems(string? raw)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == "{}" || string.Equals(trimmed, "null", StringComparison.Ordinal))
        {
            return [];
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(trimmed);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                string val = FormatJsonDetailValue(root, out bool isMulti);
                return [new DesktopAuditDetailItem("詳細", val, isMulti)];
            }

            List<DesktopAuditDetailItem> items = [];
            foreach (JsonProperty prop in root.EnumerateObject())
            {
                string label = AuditDetailKeyLabels.TryGetValue(prop.Name, out string? mapped) ? mapped : prop.Name;
                string value = FormatJsonDetailValue(prop.Value, out bool isMulti);
                items.Add(new DesktopAuditDetailItem(label, value, isMulti));
            }

            return items;
        }
        catch
        {
            return [new DesktopAuditDetailItem("詳細", trimmed, trimmed.Contains('\n'))];
        }
    }

    /// <summary>
    /// [FormatJsonDetailValue] <see cref="JsonElement"/> を読みやすい表示文字列へ変換します。
    /// </summary>
    private static string FormatJsonDetailValue(JsonElement element, out bool isMultiline)
    {
        isMultiline = false;
        switch (element.ValueKind)
        {
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return "-";
            case JsonValueKind.True:
                return "はい (true)";
            case JsonValueKind.False:
                return "いいえ (false)";
            case JsonValueKind.String:
                string str = element.GetString() ?? string.Empty;
                isMultiline = str.Contains('\n');
                return str;
            case JsonValueKind.Array:
                if (element.GetArrayLength() == 0)
                {
                    return "(なし)";
                }

                bool allPrimitive = true;
                List<string> parts = [];
                foreach (JsonElement item in element.EnumerateArray())
                {
                    if (item.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        allPrimitive = false;
                        break;
                    }

                    parts.Add(item.ValueKind == JsonValueKind.Null ? "-" : item.ToString());
                }

                if (allPrimitive)
                {
                    return string.Join(", ", parts);
                }

                isMultiline = true;
                return JsonSerializer.Serialize(element, PrettyJsonOptions);
            case JsonValueKind.Object:
                isMultiline = true;
                return JsonSerializer.Serialize(element, PrettyJsonOptions);
            default:
                return element.ToString();
        }
    }

}
