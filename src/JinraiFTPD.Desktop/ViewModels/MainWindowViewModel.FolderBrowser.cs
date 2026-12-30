// ============================================================================
// ファイル名 : MainWindowViewModel.FolderBrowser.cs
// 機能概要   : サーバー側フォルダ参照モーダルの状態管理・階層移動・パンくず構築ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// サーバー側フォルダ参照モーダルの状態管理・階層移動・パンくず構築ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// [FolderBrowserEntryItem] サーバー側フォルダ参照モーダルの 1 行（ドライブまたはディレクトリ）を表すレコードです。
    /// </summary>
    /// <param name="Name">エントリ名。</param>
    /// <param name="FullPath">サーバー側フルパス。</param>
    /// <param name="Kind">種別（"Drive" または "Directory"）。</param>
    /// <param name="Label">表示ラベル。</param>
    /// <param name="IconText">表示アイコン文字列。</param>
    /// <param name="SecondaryPathText">補助パス表示文字列。</param>
    public sealed record FolderBrowserEntryItem(
        string Name,
        string FullPath,
        string Kind,
        string Label,
        string IconText,
        string SecondaryPathText);

    /// <summary>
    /// [FolderBreadcrumbItem] サーバー側フォルダ参照モーダルのパンくず階層項目を表すレコードです。
    /// </summary>
    /// <param name="DisplayName">パンくず表示名。</param>
    /// <param name="TargetPath">クリック時に遷移する対象フルパス（ルート一覧は null）。</param>
    public sealed record FolderBreadcrumbItem(string DisplayName, string? TargetPath);

    [ObservableProperty]
    private bool _isFolderBrowserOpen;

    [ObservableProperty]
    private string _folderBrowserDirectPathInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAutoBackupFolderBrowserTarget))]
    [NotifyPropertyChangedFor(nameof(CanConfirmFolderBrowser))]
    [NotifyPropertyChangedFor(nameof(FolderBrowserSelectedPathDisplay))]
    private string _folderBrowserTargetKey = "VfsEditor";

    /// <summary>定期自動バックアップ保存先ディレクトリ選択モードかどうかを返します。</summary>
    public bool IsAutoBackupFolderBrowserTarget =>
        string.Equals(FolderBrowserTargetKey, "AutoBackupDir", StringComparison.Ordinal);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderBrowserCurrentPathDisplay))]
    [NotifyPropertyChangedFor(nameof(CanNavigateFolderBrowserUp))]
    [NotifyPropertyChangedFor(nameof(FolderBrowserEmptyHint))]
    private string? _folderBrowserCurrentPath;

    [ObservableProperty]
    private string? _folderBrowserParentPath;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderBrowserSelectedPathDisplay))]
    [NotifyPropertyChangedFor(nameof(CanConfirmFolderBrowser))]
    private string? _folderBrowserSelectedPath;

    [ObservableProperty]
    private FolderBrowserEntryItem? _folderBrowserSelectedEntry;

    [ObservableProperty]
    private bool _folderBrowserIsLoading;

    [ObservableProperty]
    private bool _isFolderBrowserEmpty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFolderBrowserError))]
    private string? _folderBrowserErrorMessage;

    /// <summary>現在表示中のサーバー側フォルダパス表示文字列を取得します。</summary>
    public string FolderBrowserCurrentPathDisplay =>
        string.IsNullOrWhiteSpace(FolderBrowserCurrentPath) ? "サーバーのドライブ一覧" : FolderBrowserCurrentPath;

    /// <summary>親フォルダ（またはドライブ一覧）へ戻れるかどうかを取得します。</summary>
    public bool CanNavigateFolderBrowserUp => !string.IsNullOrWhiteSpace(FolderBrowserCurrentPath);

    /// <summary>下部バーへ表示する選択中パス文字列を取得します。</summary>
    public string FolderBrowserSelectedPathDisplay
    {
        get
        {
            if (string.IsNullOrWhiteSpace(FolderBrowserSelectedPath))
            {
                return "(未選択)";
            }

            if (IsAutoBackupFolderBrowserTarget
                && !RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory(FolderBrowserSelectedPath, out _))
            {
                return $"{FolderBrowserSelectedPath} (サブフォルダを選択してください)";
            }

            return FolderBrowserSelectedPath;
        }
    }

    /// <summary>「追加」ボタンを押下可能かどうかを取得します。</summary>
    public bool CanConfirmFolderBrowser =>
        !string.IsNullOrWhiteSpace(FolderBrowserSelectedPath)
        && (!IsAutoBackupFolderBrowserTarget
            || RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory(FolderBrowserSelectedPath, out _));

    /// <summary>モーダル内のエラーメッセージが存在するかどうかを取得します。</summary>
    public bool HasFolderBrowserError => !string.IsNullOrWhiteSpace(FolderBrowserErrorMessage);

    /// <summary>一覧が 0 件のときに表示する案内メッセージを取得します。</summary>
    public string FolderBrowserEmptyHint => string.IsNullOrWhiteSpace(FolderBrowserCurrentPath)
        ? "利用可能なドライブが見つかりませんでした。"
        : "サブフォルダがありません(現在のフォルダを追加する場合は「追加」を押してください)";

    /// <summary>フォルダ参照モーダルに表示するドライブ・サブディレクトリ一覧です。</summary>
    public ObservableCollection<FolderBrowserEntryItem> FolderBrowserEntries { get; } = [];

    /// <summary>フォルダ参照モーダルに表示するパンくず階層一覧です。</summary>
    public ObservableCollection<FolderBreadcrumbItem> FolderBrowserBreadcrumbs { get; } = [];


    /// <summary>
    /// [OnFolderBrowserSelectedEntryChanged] フォルダ参照一覧で行が選択された際に下部「選択中のパス」を同期更新します。
    /// </summary>
    /// <param name="value">選択されたエントリ（未選択時は null）。</param>
    /// <remarks>
    /// 注意点：行選択が解除された場合は現在表示中のフォルダパスをフォールバックとして設定します。
    /// </remarks>
    partial void OnFolderBrowserSelectedEntryChanged(FolderBrowserEntryItem? value)
    {
        if (value is not null)
        {
            FolderBrowserSelectedPath = value.FullPath;
        }
        else if (!string.IsNullOrWhiteSpace(FolderBrowserCurrentPath))
        {
            FolderBrowserSelectedPath = FolderBrowserCurrentPath;
        }
        else
        {
            FolderBrowserSelectedPath = null;
        }
    }

    /// <summary>
    /// [OpenFolderBrowserAsync] 指定した物理パス入力欄向けにサーバー側フォルダ参照モーダルを開き、ドライブ一覧を読み込みます。
    /// </summary>
    /// <param name="targetKey">反映先を識別するキー（"SetupStep4" / "VfsEditor" / "MountWizard"）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：モーダルを開いた直後に GET /api/v1/system/filesystem/browse のルート一覧を取得します。
    /// </remarks>
    [RelayCommand]
    public Task OpenFolderBrowserAsync(string? targetKey, CancellationToken ct = default)
    {
        FolderBrowserTargetKey = string.IsNullOrWhiteSpace(targetKey) ? "VfsEditor" : targetKey.Trim();
        FolderBrowserCurrentPath = null;
        FolderBrowserParentPath = null;
        FolderBrowserDirectPathInput = string.Empty;
        FolderBrowserSelectedEntry = null;
        FolderBrowserSelectedPath = null;
        FolderBrowserErrorMessage = null;
        FolderBrowserEntries.Clear();
        FolderBrowserBreadcrumbs.Clear();
        IsFolderBrowserEmpty = false;
        IsFolderBrowserOpen = true;
        return LoadFolderBrowserPathAsync(null, ct);
    }

    /// <summary>
    /// [LoadFolderBrowserPathAsync] 指定したサーバー側パスのドライブまたはサブディレクトリ一覧を API から取得して表示を更新します。
    /// </summary>
    /// <param name="path">参照対象のサーバー側パス（null または空文字でルートドライブ一覧）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：403/404 等のサーバーエラー時はモーダル内のエラーバナーへ詳細を表示します。
    /// </remarks>
    [RelayCommand]
    public Task LoadFolderBrowserPathAsync(string? path, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        FolderBrowserIsLoading = true;
        FolderBrowserErrorMessage = null;
        try
        {
            DesktopFilesystemBrowseResponse? resp = await _apiClient.BrowseFilesystemAsync(path, ct, IsAutoBackupFolderBrowserTarget);
            if (resp is null)
            {
                FolderBrowserErrorMessage = _apiClient.LastErrorMessage ?? "フォルダ一覧の取得に失敗しました。";
                return;
            }

            FolderBrowserCurrentPath = string.IsNullOrWhiteSpace(resp.CurrentPath) ? null : resp.CurrentPath;
            FolderBrowserParentPath = string.IsNullOrWhiteSpace(resp.ParentPath) ? null : resp.ParentPath;
            FolderBrowserDirectPathInput = FolderBrowserCurrentPath ?? string.Empty;
            FolderBrowserEntries.Clear();
            foreach (DesktopFilesystemEntry entry in resp.Entries)
            {
                string label = string.IsNullOrWhiteSpace(entry.Label) ? entry.Name : entry.Label;
                bool isNetworkShare = string.Equals(entry.Kind, "NetworkShare", StringComparison.OrdinalIgnoreCase);
                bool isVirtualDrive = isNetworkShare && SmbSharePathHelper.IsDriveLetterPath(entry.FullPath);
                bool isDrive = string.Equals(entry.Kind, "Drive", StringComparison.OrdinalIgnoreCase);
                bool isNetworkDrive = isDrive && label.Contains(@"\\", StringComparison.Ordinal);
                string iconText = isVirtualDrive
                    ? "[仮想]"
                    : isNetworkShare
                        ? "[SMB]"
                        : isNetworkDrive
                            ? "[Net]"
                            : isDrive
                                ? "[Drive]"
                                : "[Dir]";
                string secondaryPath = (isDrive || isNetworkShare) ? entry.FullPath : string.Empty;

                FolderBrowserEntries.Add(new FolderBrowserEntryItem(
                    Name: entry.Name,
                    FullPath: entry.FullPath,
                    Kind: entry.Kind,
                    Label: label,
                    IconText: iconText,
                    SecondaryPathText: secondaryPath));
            }

            IsFolderBrowserEmpty = FolderBrowserEntries.Count == 0;
            RebuildFolderBreadcrumbs(FolderBrowserCurrentPath);
            FolderBrowserSelectedEntry = null;
            FolderBrowserSelectedPath = FolderBrowserCurrentPath;
        }
        finally
        {
            FolderBrowserIsLoading = false;
        }
    });

    /// <summary>
    /// [NavigateFolderBrowserDirectPathAsync] 直接入力欄のローカルパスまたは UNC パス（\\server\share\folder）へ移動します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：先頭のバックスラッシュ <c>\\</c> を保持するため <see cref="string.Trim()"/> のみを行い、空欄の場合はルート一覧へ戻ります。
    /// </remarks>
    [RelayCommand]
    public Task NavigateFolderBrowserDirectPathAsync(CancellationToken ct = default)
    {
        string raw = (FolderBrowserDirectPathInput ?? string.Empty).Trim();
        return LoadFolderBrowserPathAsync(string.IsNullOrEmpty(raw) ? null : raw, ct);
    }

    /// <summary>
    /// [NavigateFolderBrowserUpAsync] 1 つ上の親フォルダ（ドライブ直下時はドライブ一覧）へ移動します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ルートドライブ一覧を表示中の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public Task NavigateFolderBrowserUpAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(FolderBrowserCurrentPath))
        {
            return Task.CompletedTask;
        }

        return LoadFolderBrowserPathAsync(FolderBrowserParentPath, ct);
    }

    /// <summary>
    /// [RefreshFolderBrowserAsync] 現在開いているフォルダ一覧をサーバーから再取得します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：現在パスをそのまま再取得します。
    /// </remarks>
    [RelayCommand]
    public Task RefreshFolderBrowserAsync(CancellationToken ct = default)
        => LoadFolderBrowserPathAsync(FolderBrowserCurrentPath, ct);

    /// <summary>
    /// [OpenFolderBrowserEntryAsync] 指定されたドライブまたはフォルダエントリの下位階層を開きます。
    /// </summary>
    /// <param name="entry">開くエントリ（null の場合は現在選択中のエントリを使用）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：ダブルクリックまたは行内「開く」ボタンから呼び出されます。
    /// </remarks>
    [RelayCommand]
    public Task OpenFolderBrowserEntryAsync(FolderBrowserEntryItem? entry, CancellationToken ct = default)
    {
        FolderBrowserEntryItem? target = entry ?? FolderBrowserSelectedEntry;
        if (target is null || string.IsNullOrWhiteSpace(target.FullPath))
        {
            return Task.CompletedTask;
        }

        return LoadFolderBrowserPathAsync(target.FullPath, ct);
    }

    /// <summary>
    /// [ConfirmFolderBrowser] 選択中のパスを対象の物理パス入力欄へセミコロン連結（重複時はスキップ通知）してモーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：余分な空白・末尾セミコロンを正規化し、大文字・小文字および末尾区切り文字違いの重複を防止します。
    /// </remarks>
    [RelayCommand]
    public void ConfirmFolderBrowser()
    {
        if (string.IsNullOrWhiteSpace(FolderBrowserSelectedPath))
        {
            return;
        }

        string currentValue = FolderBrowserTargetKey switch
        {
            "SetupStep4" => SetupMountPhysicalPaths,
            "MountWizard" => MountWizardPhysicalPaths,
            "AcmeWebroot" => AcmeWebrootPath,
            "AcmeHookDeploy" => AcmeHookDeployDirectory,
            _ => VfsPhysicalPathsText,
        };

        if (FolderBrowserTargetKey == "AcmeWebroot")
        {
            AcmeWebrootPath = FolderBrowserSelectedPath.Trim();
            IsFolderBrowserOpen = false;
            OperationFeedback = $"Webroot パスを設定しました: {AcmeWebrootPath}";
            return;
        }

        if (FolderBrowserTargetKey == "AcmeHookDeploy")
        {
            AcmeHookDeployDirectory = FolderBrowserSelectedPath.Trim();
            IsFolderBrowserOpen = false;
            OperationFeedback = $"配置先フォルダを設定しました: {AcmeHookDeployDirectory}";
            return;
        }

        if (IsAutoBackupFolderBrowserTarget)
        {
            string selectedDir = FolderBrowserSelectedPath.Trim();
            if (!RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory(selectedDir, out string? safetyError))
            {
                FolderBrowserErrorMessage = safetyError ?? "ドライブルートおよび OS の重要システム領域は選択できません。配下の専用サブフォルダを選択してください。";
                return;
            }

            AutoBackupDirectory = selectedDir;
            IsFolderBrowserOpen = false;
            string okMsg = $"保存先ディレクトリを設定しました: {AutoBackupDirectory}";
            BackupAutoFeedbackMessage = okMsg;
            OperationFeedback = okMsg;
            return;
        }

        PhysicalPathAppendResult result = PhysicalPathHelper.AppendPath(currentValue, FolderBrowserSelectedPath);
        switch (FolderBrowserTargetKey)
        {
            case "SetupStep4":
                SetupMountPhysicalPaths = result.CombinedPaths;
                break;
            case "MountWizard":
                MountWizardPhysicalPaths = result.CombinedPaths;
                break;
            default:
                VfsPhysicalPathsText = result.CombinedPaths;
                break;
        }

        IsFolderBrowserOpen = false;
        OperationFeedback = result.IsDuplicate
            ? "すでに追加済みのパスです。"
            : $"物理パスを追加しました: {result.NormalizedAddedPath}";
    }

    /// <summary>
    /// [CancelFolderBrowser] 何も変更せずにサーバー側フォルダ参照モーダルを閉じます。
    /// </summary>
    /// <remarks>
    /// 注意点：入力欄の既存値は一切変更されません。
    /// </remarks>
    [RelayCommand]
    public void CancelFolderBrowser()
    {
        IsFolderBrowserOpen = false;
    }

    /// <summary>
    /// [RebuildFolderBreadcrumbs] 現在のサーバー側パスを階層ごとのパンくずリストへ分解して構築します。
    /// </summary>
    /// <param name="currentPath">現在のフルパス（ルートドライブ一覧時は null）。</param>
    /// <remarks>
    /// 注意点：Windows ドライブパス・UNC パス・Linux POSIX パスのすべてに対応します。
    /// </remarks>
    private void RebuildFolderBreadcrumbs(string? currentPath)
    {
        FolderBrowserBreadcrumbs.Clear();
        FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem("ドライブ一覧", null));
        if (string.IsNullOrWhiteSpace(currentPath))
        {
            return;
        }

        if (currentPath.Length >= 3 && char.IsAsciiLetter(currentPath[0]) && currentPath[1] == ':' && currentPath[2] == '\\')
        {
            string driveRoot = currentPath[..3];
            FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(driveRoot, driveRoot));
            string[] segments = currentPath[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            string acc = driveRoot;
            foreach (string seg in segments)
            {
                acc = acc.EndsWith('\\') ? $"{acc}{seg}" : $"{acc}\\{seg}";
                FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(seg, acc));
            }
            return;
        }

        if (currentPath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            string[] parts = currentPath[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                string shareRoot = $@"\\{parts[0]}\{parts[1]}";
                FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(shareRoot, shareRoot));
                string acc = shareRoot;
                for (int i = 2; i < parts.Length; i++)
                {
                    acc = $@"{acc}\{parts[i]}";
                    FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(parts[i], acc));
                }
            }
            else
            {
                FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(currentPath, currentPath));
            }
            return;
        }

        FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem("/", "/"));
        string[] posixSegments = currentPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string posixAcc = string.Empty;
        foreach (string seg in posixSegments)
        {
            posixAcc = $"{posixAcc}/{seg}";
            FolderBrowserBreadcrumbs.Add(new FolderBreadcrumbItem(seg, posixAcc));
        }
    }
}
