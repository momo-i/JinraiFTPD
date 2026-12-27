// ============================================================================
// ファイル名 : MainWindowViewModel.ShareLinks.cs
// 機能概要   : セキュア共有リンク設定 (SCR-040) および管理画面 (SCR-046) の ViewModel ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [DesktopShareLinkRow] 共有リンク一覧テーブル表示用の行モデルです。
/// </summary>
public sealed record DesktopShareLinkRow(
    Guid Id,
    string TokenPrefixDisplay,
    string ShareType,
    string ShareTypeLabel,
    string DisplayName,
    string OwnerUsername,
    string VirtualPath,
    string PasswordLabel,
    string UsageDisplay,
    string ExpiresAtDisplay,
    string Status,
    string StatusLabel,
    string StatusBadgeBackground,
    string StatusBadgeForeground,
    bool IsRevoked,
    bool CanRevoke,
    DesktopShareLink Source);

/// <summary>
/// [DesktopShareLinkAccessLogRow] 共有リンクアクセス履歴表示用の行モデルです。
/// </summary>
public sealed record DesktopShareLinkAccessLogRow(
    string AccessedAtDisplay,
    string ClientIp,
    string ActionLabel,
    string FileNameDisplay,
    string BytesDisplay,
    string ResultDisplay,
    bool Succeeded);

/// <summary>
/// [DesktopShareLinkOwnerOption] 共有リンク作成時のオーナーユーザー選択肢モデルです。
/// </summary>
public sealed record DesktopShareLinkOwnerOption(Guid Id, string Username);

/// <summary>
/// セキュア共有リンク設定および管理画面（SCR-046）を担当する partial クラスです。
/// </summary>
public sealed partial class MainWindowViewModel
{
    private readonly List<DesktopShareLink> _allShareLinks = [];
    private Guid? _pendingShareLinkActionId;
    private string _pendingShareLinkActionKind = string.Empty;

    // --- サーバー設定 (SCR-040) 5 項目 ---
    [ObservableProperty] private bool _settingShareLinksEnabled;
    [ObservableProperty] private string _settingShareLinkPublicBaseUrl = string.Empty;
    [ObservableProperty] private int _settingShareLinkDefaultExpiryHours = 72;
    [ObservableProperty] private int _settingShareLinkMaxExpiryDays = 30;
    [ObservableProperty] private int _settingShareLinkDefaultMaxUploadSizeMb = 100;

    // --- RBAC & 画面状態 ---
    public bool CanManageShareLinks => CanOperate;
    public bool ShowShareLinksReadOnlyNotice => !CanOperate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowShareLinksDisabledBanner))]
    private bool _shareLinksFeatureEnabled;
    public bool ShowShareLinksDisabledBanner => !ShareLinksFeatureEnabled;

    public IReadOnlyList<NotificationSelectChoice> ShareLinkStatusFilterOptions { get; } =
    [
        new("all", "すべて"),
        new("active", "有効"),
        new("expired", "期限切れ"),
        new("revoked", "失効済み"),
        new("exhausted", "上限到達"),
    ];

    public IReadOnlyList<NotificationSelectChoice> ShareLinkTypeOptions { get; } =
    [
        new("download", "ダウンロード"),
        new("upload", "アップロード"),
    ];

    [ObservableProperty] private NotificationSelectChoice? _selectedShareLinkStatusFilter;
    public ObservableCollection<DesktopShareLinkRow> ShareLinkRows { get; } = [];
    [ObservableProperty] private DesktopShareLinkRow? _selectedShareLinkRow;
    [ObservableProperty] private string _shareLinksCountText = "0 件";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShareLinksError))]
    private string _shareLinksErrorMessage = string.Empty;
    public bool HasShareLinksError => !string.IsNullOrWhiteSpace(ShareLinksErrorMessage);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShareLinksFeedback))]
    private string _shareLinksFeedbackMessage = string.Empty;
    public bool HasShareLinksFeedback => !string.IsNullOrWhiteSpace(ShareLinksFeedbackMessage);
    [ObservableProperty] private bool _isShareLinksEmpty = true;

    // --- インライン確認バー ---
    [ObservableProperty] private bool _isShareLinkConfirmVisible;
    [ObservableProperty] private string _shareLinkConfirmMessage = string.Empty;
    [ObservableProperty] private string _shareLinkConfirmButtonText = "実行";

    // --- 作成モーダル / パネル ---
    [ObservableProperty] private bool _isShareLinkCreateModalOpen;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShareLinkCreateUploadType))]
    [NotifyPropertyChangedFor(nameof(ShareLinkCreateVirtualPathHint))]
    private NotificationSelectChoice? _shareLinkCreateTypeOption;
    public bool IsShareLinkCreateUploadType => string.Equals(ShareLinkCreateTypeOption?.Value, "upload", StringComparison.OrdinalIgnoreCase);
    public string ShareLinkCreateVirtualPathHint => IsShareLinkCreateUploadType
        ? "アップロード共有では保存先ディレクトリの仮想パスを指定してください。例: /incoming"
        : "ダウンロード共有では対象ファイルの仮想パスを指定してください。例: /reports/sample.pdf";

    public ObservableCollection<DesktopShareLinkOwnerOption> ShareLinkOwnerOptions { get; } = [];
    [ObservableProperty] private DesktopShareLinkOwnerOption? _selectedShareLinkOwnerOption;
    [ObservableProperty] private string _shareLinkCreateVirtualPath = string.Empty;
    [ObservableProperty] private string _shareLinkCreateDisplayName = string.Empty;
    [ObservableProperty] private string _shareLinkCreatePassword = string.Empty;
    [ObservableProperty] private int _shareLinkCreateExpiresInHours = 72;
    [ObservableProperty] private int _shareLinkCreateMaxUses;
    [ObservableProperty] private int _shareLinkCreateMaxUploadSizeMb = 100;
    [ObservableProperty] private bool _shareLinkCreateAllowOverwrite;
    [ObservableProperty] private string _shareLinkCreateNote = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShareLinkCreateError))]
    private string _shareLinkCreateErrorMessage = string.Empty;
    public bool HasShareLinkCreateError => !string.IsNullOrWhiteSpace(ShareLinkCreateErrorMessage);

    // --- 1 回限り共有 URL 表示領域 ---
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShareLinkCreateFormVisible))]
    private bool _hasCreatedShareLinkUrl;
    public bool IsShareLinkCreateFormVisible => !HasCreatedShareLinkUrl;
    [ObservableProperty] private string _createdShareLinkUrl = string.Empty;
    [ObservableProperty] private string _createdShareLinkCopyMessage = string.Empty;

    // --- 詳細 & アクセス履歴モーダル ---
    [ObservableProperty] private bool _isShareLinkDetailModalOpen;
    [ObservableProperty] private string _shareLinkDetailSummary = string.Empty;
    public ObservableCollection<DesktopShareLinkAccessLogRow> ShareLinkDetailLogs { get; } = [];
    [ObservableProperty] private bool _isShareLinkDetailLogsEmpty = true;

    partial void OnSelectedShareLinkStatusFilterChanged(NotificationSelectChoice? value) =>
        ApplyShareLinkFilter();

    /// <summary>
    /// [ApplyShareLinkSettingsToUi] サーバー設定 DTO から共有リンク設定 5 項目を ViewModel へ反映します。
    /// </summary>
    private void ApplyShareLinkSettingsToUi(DesktopServerSettings d)
    {
        SettingShareLinksEnabled = d.ShareLinksEnabled;
        SettingShareLinkPublicBaseUrl = d.ShareLinkPublicBaseUrl ?? string.Empty;
        SettingShareLinkDefaultExpiryHours = d.ShareLinkDefaultExpiryHours > 0 ? d.ShareLinkDefaultExpiryHours : 72;
        SettingShareLinkMaxExpiryDays = d.ShareLinkMaxExpiryDays > 0 ? d.ShareLinkMaxExpiryDays : 30;
        SettingShareLinkDefaultMaxUploadSizeMb = d.ShareLinkDefaultMaxUploadSizeMb > 0 ? d.ShareLinkDefaultMaxUploadSizeMb : 100;
        ShareLinksFeatureEnabled = d.ShareLinksEnabled;
    }

    /// <summary>
    /// [AttachShareLinkSettings] 現在の共有リンク設定 5 項目を保存用サーバー設定 DTO へ付与します。
    /// </summary>
    private DesktopServerSettings AttachShareLinkSettings(DesktopServerSettings baseSettings) =>
        baseSettings with
        {
            ShareLinksEnabled = SettingShareLinksEnabled,
            ShareLinkPublicBaseUrl = (SettingShareLinkPublicBaseUrl ?? string.Empty).Trim(),
            ShareLinkDefaultExpiryHours = Math.Clamp(SettingShareLinkDefaultExpiryHours, 1, 8760),
            ShareLinkMaxExpiryDays = Math.Clamp(SettingShareLinkMaxExpiryDays, 1, 365),
            ShareLinkDefaultMaxUploadSizeMb = Math.Clamp(SettingShareLinkDefaultMaxUploadSizeMb, 1, 10240),
        };

    /// <summary>
    /// [LoadShareLinksScreenAsync] 機能状態・共有リンク一覧を取得して SCR-046 を更新します。
    /// </summary>
    [RelayCommand]
    public Task LoadShareLinksScreenAsync(CancellationToken ct = default) =>
        LoadShareLinksScreenCoreAsync(preserveFeedback: false, ct);

    private Task LoadShareLinksScreenCoreAsync(bool preserveFeedback, CancellationToken ct) => RunSafeAsync(async () =>
    {
        if (!preserveFeedback)
        {
            ShareLinksErrorMessage = string.Empty;
            ShareLinksFeedbackMessage = string.Empty;
        }

        CancelShareLinkConfirm();
        SelectedShareLinkStatusFilter ??= ShareLinkStatusFilterOptions[0];

        DesktopServerSettings? settings = await _apiClient.GetSettingsAsync(ct);
        if (settings is not null)
        {
            ApplyShareLinkSettingsToUi(settings);
        }

        IReadOnlyList<DesktopShareLink> list = await _apiClient.GetShareLinksAsync(ct);
        _allShareLinks.Clear();
        _allShareLinks.AddRange(list);
        ApplyShareLinkFilter();
    });

    /// <summary>
    /// [ApplyShareLinkFilter] 選択されたステータスフィルターを適用して一覧行を再構築します。
    /// </summary>
    private void ApplyShareLinkFilter()
    {
        string filter = SelectedShareLinkStatusFilter?.Value ?? "all";
        ShareLinkRows.Clear();

        foreach (DesktopShareLink item in _allShareLinks)
        {
            if (!string.Equals(filter, "all", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(item.Status, filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            (string statusLabel, string bg, string fg) = FormatShareLinkStatusBadge(item.Status);
            string typeLabel = string.Equals(item.ShareType, "upload", StringComparison.OrdinalIgnoreCase)
                ? "アップロード"
                : "ダウンロード";
            string usage = item.MaxUses > 0 ? $"{item.UsedCount} / {item.MaxUses}" : $"{item.UsedCount} / 無制限";
            bool canRevoke = CanManageShareLinks && !item.IsRevoked && string.Equals(item.Status, "active", StringComparison.OrdinalIgnoreCase);

            ShareLinkRows.Add(new DesktopShareLinkRow(
                item.Id,
                $"{item.TokenPrefix}...",
                item.ShareType,
                typeLabel,
                item.DisplayName,
                item.OwnerUsername,
                item.VirtualPath,
                item.HasPassword ? "あり" : "なし",
                usage,
                FormatUiDateTime(item.ExpiresAtUtc, "yyyy/MM/dd HH:mm"),
                item.Status,
                statusLabel,
                bg,
                fg,
                item.IsRevoked,
                canRevoke,
                item));
        }

        ShareLinksCountText = $"{ShareLinkRows.Count} 件";
        IsShareLinksEmpty = ShareLinkRows.Count == 0;
    }

    /// <summary>
    /// [OpenCreateShareLinkModalAsync] オーナーユーザー一覧を取得して新規作成モーダルを初期化・表示します。
    /// </summary>
    [RelayCommand]
    public Task OpenCreateShareLinkModalAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanManageShareLinks)
        {
            ShareLinksErrorMessage = "監査閲覧者ロールのため共有リンクを作成できません。";
            return;
        }

        ShareLinkCreateErrorMessage = string.Empty;
        HasCreatedShareLinkUrl = false;
        CreatedShareLinkUrl = string.Empty;
        CreatedShareLinkCopyMessage = string.Empty;
        ShareLinkCreateTypeOption = ShareLinkTypeOptions[0];
        ShareLinkCreateVirtualPath = string.Empty;
        ShareLinkCreateDisplayName = string.Empty;
        ShareLinkCreatePassword = string.Empty;
        ShareLinkCreateExpiresInHours = SettingShareLinkDefaultExpiryHours > 0 ? SettingShareLinkDefaultExpiryHours : 72;
        ShareLinkCreateMaxUses = 0;
        ShareLinkCreateMaxUploadSizeMb = SettingShareLinkDefaultMaxUploadSizeMb > 0 ? SettingShareLinkDefaultMaxUploadSizeMb : 100;
        ShareLinkCreateAllowOverwrite = false;
        ShareLinkCreateNote = string.Empty;

        ShareLinkOwnerOptions.Clear();
        try
        {
            IReadOnlyList<DesktopFtpUser> users = await _apiClient.GetUsersAsync(ct);
            foreach (DesktopFtpUser u in users.Where(static u => u.IsEnabled))
            {
                ShareLinkOwnerOptions.Add(new DesktopShareLinkOwnerOption(u.Id, u.Username));
            }
        }
        catch
        {
            ShareLinkCreateErrorMessage = "FTP ユーザー一覧を取得できませんでした。";
        }

        SelectedShareLinkOwnerOption = ShareLinkOwnerOptions.FirstOrDefault();
        IsShareLinkCreateModalOpen = true;
    });

    /// <summary>
    /// [CloseCreateShareLinkModal] 作成モーダルを閉じ、1 回限り URL・パスワード入力値を消去します。
    /// </summary>
    [RelayCommand]
    public void CloseCreateShareLinkModal()
    {
        CreatedShareLinkUrl = string.Empty;
        CreatedShareLinkCopyMessage = string.Empty;
        ShareLinkCreatePassword = string.Empty;
        HasCreatedShareLinkUrl = false;
        IsShareLinkCreateModalOpen = false;
    }

    /// <summary>
    /// [SubmitCreateShareLinkAsync] 作成フォームの入力を検証して API へ送信し、成功時に 1 回限り URL を表示します。
    /// </summary>
    [RelayCommand]
    public Task SubmitCreateShareLinkAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (!CanManageShareLinks)
        {
            ShareLinkCreateErrorMessage = "監査閲覧者ロールのため共有リンクを作成できません。";
            return;
        }

        ShareLinkCreateErrorMessage = string.Empty;
        string shareType = ShareLinkCreateTypeOption?.Value ?? "download";
        DesktopShareLinkOwnerOption? owner = SelectedShareLinkOwnerOption;
        string vpath = (ShareLinkCreateVirtualPath ?? string.Empty).Trim();

        if (owner is null)
        {
            ShareLinkCreateErrorMessage = "オーナーユーザーを選択してください。";
            return;
        }

        if (!vpath.StartsWith('/'))
        {
            ShareLinkCreateErrorMessage = "仮想パスは / で始まる形式で指定してください。";
            return;
        }

        string displayName = string.IsNullOrWhiteSpace(ShareLinkCreateDisplayName)
            ? (vpath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "共有リンク")
            : ShareLinkCreateDisplayName.Trim();

        var req = new DesktopShareLinkCreateRequest(
            ShareType: shareType,
            OwnerFtpUserId: owner.Id,
            VirtualPath: vpath,
            DisplayName: displayName,
            Password: string.IsNullOrEmpty(ShareLinkCreatePassword) ? null : ShareLinkCreatePassword,
            ExpiresInHours: Math.Clamp(ShareLinkCreateExpiresInHours, 1, 8760),
            MaxUses: Math.Clamp(ShareLinkCreateMaxUses, 0, 100000),
            MaxUploadSizeBytes: string.Equals(shareType, "upload", StringComparison.OrdinalIgnoreCase)
                ? Math.Clamp(ShareLinkCreateMaxUploadSizeMb, 1, 10240) * 1024L * 1024L
                : null,
            AllowOverwrite: string.Equals(shareType, "upload", StringComparison.OrdinalIgnoreCase) && ShareLinkCreateAllowOverwrite,
            Note: string.IsNullOrWhiteSpace(ShareLinkCreateNote) ? null : ShareLinkCreateNote.Trim());

        DesktopShareLinkCreateResponse? created = await _apiClient.CreateShareLinkAsync(req, ct);
        if (created is null)
        {
            ShareLinkCreateErrorMessage = _apiClient.LastErrorMessage ?? "共有リンクの作成に失敗しました。";
            return;
        }

        ShareLinkCreatePassword = string.Empty;
        CreatedShareLinkUrl = created.ShareUrl;
        CreatedShareLinkCopyMessage = string.Empty;
        HasCreatedShareLinkUrl = true;
        ShareLinksFeedbackMessage = "セキュア共有リンクを作成しました。";
        await LoadShareLinksScreenCoreAsync(preserveFeedback: true, ct);
    });

    /// <summary>
    /// [CopyCreatedShareLinkUrlAsync] 1 回限り表示されている共有 URL をクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyCreatedShareLinkUrlAsync()
    {
        if (string.IsNullOrWhiteSpace(CreatedShareLinkUrl))
        {
            return;
        }

        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(CreatedShareLinkUrl);
            CreatedShareLinkCopyMessage = "共有 URL をクリップボードにコピーしました。";
        }
        else
        {
            CreatedShareLinkCopyMessage = "自動コピーに失敗しました。入力欄を選択して手動でコピーしてください。";
        }
    }

    /// <summary>
    /// [OpenShareLinkDetailAsync] 指定された共有リンクの詳細および直近アクセス履歴モーダルを表示します。
    /// </summary>
    [RelayCommand]
    public Task OpenShareLinkDetailAsync(DesktopShareLinkRow? row, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (row is null)
        {
            return;
        }

        DesktopShareLinkDetail? detail = await _apiClient.GetShareLinkDetailAsync(row.Id, ct);
        if (detail is null)
        {
            ShareLinksErrorMessage = _apiClient.LastErrorMessage ?? "共有リンク詳細の取得に失敗しました。";
            return;
        }

        DesktopShareLink l = detail.Link;
        string typeLabel = string.Equals(l.ShareType, "upload", StringComparison.OrdinalIgnoreCase) ? "アップロード" : "ダウンロード";
        string usage = l.MaxUses > 0 ? $"{l.UsedCount} / {l.MaxUses}" : $"{l.UsedCount} / 無制限";
        ShareLinkDetailSummary =
            $"表示名: {l.DisplayName}\n種別: {typeLabel} / 共有トークン: {l.TokenPrefix}...\nオーナーユーザー: {l.OwnerUsername} / 仮想パス: {l.VirtualPath}\nパスワード保護: {(l.HasPassword ? "あり" : "なし")} / 利用回数: {usage}\n有効期限: {FormatUiDateTime(l.ExpiresAtUtc, "yyyy/MM/dd HH:mm")}\n管理者メモ: {(string.IsNullOrWhiteSpace(l.Note) ? "-" : l.Note)}";

        ShareLinkDetailLogs.Clear();
        foreach (DesktopShareLinkAccessLog log in detail.RecentAccessLogs)
        {
            string actionLabel = log.Action.ToLowerInvariant() switch
            {
                "info" => "情報参照",
                "verify" => "パスワード認証",
                "download" => "ダウンロード",
                "upload" => "アップロード",
                _ => log.Action,
            };
            string result = log.Succeeded
                ? "成功"
                : string.IsNullOrWhiteSpace(log.FailureReason) ? "失敗" : $"失敗 ({log.FailureReason})";
            ShareLinkDetailLogs.Add(new DesktopShareLinkAccessLogRow(
                FormatUiDateTime(log.AccessedAtUtc, "yyyy/MM/dd HH:mm:ss"),
                log.ClientIp,
                actionLabel,
                string.IsNullOrWhiteSpace(log.FileName) ? "-" : log.FileName,
                log.BytesTransferred > 0 ? FormatFileSize(log.BytesTransferred) : "-",
                result,
                log.Succeeded));
        }

        IsShareLinkDetailLogsEmpty = ShareLinkDetailLogs.Count == 0;
        IsShareLinkDetailModalOpen = true;
    });

    /// <summary>
    /// [CloseShareLinkDetailModal] 詳細モーダルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CloseShareLinkDetailModal() => IsShareLinkDetailModalOpen = false;

    /// <summary>
    /// [RequestRevokeShareLink] 失効操作のインライン確認バーを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestRevokeShareLink(DesktopShareLinkRow? row)
    {
        if (row is null || !CanManageShareLinks || !row.CanRevoke)
        {
            return;
        }

        _pendingShareLinkActionId = row.Id;
        _pendingShareLinkActionKind = "revoke";
        ShareLinkConfirmMessage = $"共有リンク「{row.DisplayName}」を失効しますか？失効後は元に戻せません。";
        ShareLinkConfirmButtonText = "失効を実行";
        IsShareLinkConfirmVisible = true;
    }

    /// <summary>
    /// [RequestDeleteShareLink] 削除操作のインライン確認バーを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestDeleteShareLink(DesktopShareLinkRow? row)
    {
        if (row is null || !CanManageShareLinks)
        {
            return;
        }

        _pendingShareLinkActionId = row.Id;
        _pendingShareLinkActionKind = "delete";
        ShareLinkConfirmMessage = $"共有リンク「{row.DisplayName}」と関連アクセス履歴を削除しますか？この操作は元に戻せません。";
        ShareLinkConfirmButtonText = "削除を実行";
        IsShareLinkConfirmVisible = true;
    }

    /// <summary>
    /// [CancelShareLinkConfirm] インライン確認バーを閉じて保留操作を破棄します。
    /// </summary>
    [RelayCommand]
    public void CancelShareLinkConfirm()
    {
        _pendingShareLinkActionId = null;
        _pendingShareLinkActionKind = string.Empty;
        ShareLinkConfirmMessage = string.Empty;
        IsShareLinkConfirmVisible = false;
    }

    /// <summary>
    /// [ConfirmShareLinkActionAsync] インライン確認で承認された失効または削除を実行します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmShareLinkActionAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (_pendingShareLinkActionId is not Guid id || !CanManageShareLinks)
        {
            CancelShareLinkConfirm();
            return;
        }

        string kind = _pendingShareLinkActionKind;
        CancelShareLinkConfirm();

        if (kind == "revoke")
        {
            DesktopShareLink? revoked = await _apiClient.RevokeShareLinkAsync(id, ct);
            if (revoked is null)
            {
                ShareLinksErrorMessage = _apiClient.LastErrorMessage ?? "共有リンクの失効に失敗しました。";
                return;
            }

            ShareLinksFeedbackMessage = "共有リンクを失効しました。";
            await LoadShareLinksScreenCoreAsync(preserveFeedback: true, ct);
        }
        else if (kind == "delete")
        {
            bool ok = await _apiClient.DeleteShareLinkAsync(id, ct);
            if (!ok)
            {
                ShareLinksErrorMessage = _apiClient.LastErrorMessage ?? "共有リンクの削除に失敗しました。";
                return;
            }

            ShareLinksFeedbackMessage = "共有リンクを削除しました。";
            await LoadShareLinksScreenCoreAsync(preserveFeedback: true, ct);
        }
    });

    /// <summary>
    /// [FormatShareLinkStatusBadge] 共有リンクステータスに応じた日本語ラベルと配色を返します。
    /// </summary>
    private static (string Label, string Background, string Foreground) FormatShareLinkStatusBadge(string status) =>
        status.ToLowerInvariant() switch
        {
            "active" => ("有効", "#064E3B", "#86EFAC"),
            "expired" => ("期限切れ", "#78350F", "#FDE68A"),
            "revoked" => ("失効済み", "#7F1D1D", "#FECACA"),
            "exhausted" => ("上限到達", "#334155", "#E2E8F0"),
            _ => (status, "#334155", "#E2E8F0"),
        };

    /// <summary>
    /// [FormatFileSize] 転送バイト数を人間が読みやすい表記へ変換します。
    /// </summary>
    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        string[] units = ["KB", "MB", "GB", "TB"];
        double value = bytes / 1024.0;
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024.0;
            idx++;
        }

        return $"{value:0.##} {units[idx]}";
    }
}
