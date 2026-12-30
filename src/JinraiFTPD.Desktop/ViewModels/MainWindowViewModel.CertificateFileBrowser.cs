// ============================================================================
// ファイル名 : MainWindowViewModel.CertificateFileBrowser.cs
// 機能概要   : TLS 証明書ファイル監視パス選択用の拡張子フィルター付きサーバーファイル選択モーダル ViewModel
// 作成者     : momo-i
// 作成日     : 2026-12-30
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
/// TLS 証明書監視パス選択モーダル（SCR-041）ViewModel ロジック。
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// [DesktopCertFileBrowserEntryItem] 証明書ファイル選択モーダルの 1 行を表す表示用レコードです。
    /// </summary>
    public sealed record DesktopCertFileBrowserEntryItem(
        string Name,
        string FullPath,
        string Kind,
        string Label,
        string IconText,
        string SizeDisplay,
        string ModifiedDisplay,
        string SecondaryPathText,
        bool IsFile,
        bool IsNavigable);

    [ObservableProperty]
    private bool _isCertFileBrowserOpen;

    [ObservableProperty]
    private string _certFileBrowserTargetKey = "ManualCert";

    [ObservableProperty]
    private string _certFileBrowserKind = "cert";

    [ObservableProperty]
    private string _certFileBrowserFilterText = "表示対象: .pem / .crt / .cer のみ";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CertFileBrowserCurrentPathDisplay))]
    [NotifyPropertyChangedFor(nameof(CanNavigateCertFileBrowserUp))]
    [NotifyPropertyChangedFor(nameof(CertFileBrowserEmptyHint))]
    private string? _certFileBrowserCurrentPath;

    [ObservableProperty]
    private string? _certFileBrowserParentPath;

    [ObservableProperty]
    private string _certFileBrowserDirectPathInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CertFileBrowserSelectedPathDisplay))]
    [NotifyPropertyChangedFor(nameof(CanConfirmCertFileBrowser))]
    private DesktopCertFileBrowserEntryItem? _certFileBrowserSelectedEntry;

    [ObservableProperty]
    private bool _certFileBrowserIsLoading;

    [ObservableProperty]
    private bool _isCertFileBrowserEmpty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCertFileBrowserError))]
    private string? _certFileBrowserErrorMessage;

    /// <summary>モーダル内の一覧エントリコレクションです。</summary>
    public ObservableCollection<DesktopCertFileBrowserEntryItem> CertFileBrowserEntries { get; } = [];

    /// <summary>現在パス表示文字列を取得します。</summary>
    public string CertFileBrowserCurrentPathDisplay =>
        string.IsNullOrWhiteSpace(CertFileBrowserCurrentPath) ? "サーバーのドライブ一覧" : CertFileBrowserCurrentPath;

    /// <summary>親階層へ移動できるかどうかを返します。</summary>
    public bool CanNavigateCertFileBrowserUp => !string.IsNullOrWhiteSpace(CertFileBrowserCurrentPath);

    /// <summary>選択中ファイルパス表示文字列を取得します。</summary>
    public string CertFileBrowserSelectedPathDisplay =>
        CertFileBrowserSelectedEntry is { IsFile: true } item ? item.FullPath : "(ファイルを選択してください)";

    /// <summary>「このファイルを選択」ボタンを押下可能かどうかを返します。</summary>
    public bool CanConfirmCertFileBrowser => CertFileBrowserSelectedEntry is { IsFile: true };

    /// <summary>エラーメッセージがあるかどうかを返します。</summary>
    public bool HasCertFileBrowserError => !string.IsNullOrWhiteSpace(CertFileBrowserErrorMessage);

    /// <summary>一覧が 0 件のときに表示する案内文言を返します。</summary>
    public string CertFileBrowserEmptyHint => string.IsNullOrWhiteSpace(CertFileBrowserCurrentPath)
        ? "利用可能なドライブ・ネットワーク共有が見つかりませんでした。"
        : "表示対象のファイルまたはサブフォルダがありません。";

    /// <summary>
    /// [OpenCertFileBrowserAsync] 対象入力欄キーに応じて拡張子種別を決定し、サーバーファイル選択モーダルを開きます。
    /// </summary>
    /// <param name="targetKey">反映先キー（"ManualCert" / "ManualKey" / "AutoReloadCert" / "AutoReloadKey"）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task OpenCertFileBrowserAsync(string? targetKey, CancellationToken ct = default)
    {
        if (!CanAdminister)
        {
            return Task.CompletedTask;
        }

        string key = string.IsNullOrWhiteSpace(targetKey) ? "ManualCert" : targetKey.Trim();
        bool isKey = key.EndsWith("Key", StringComparison.OrdinalIgnoreCase);

        CertFileBrowserTargetKey = key;
        CertFileBrowserKind = isKey ? "key" : "cert";
        CertFileBrowserFilterText = isKey
            ? "表示対象: .key / .pem のみ"
            : "表示対象: .pem / .crt / .cer のみ";
        CertFileBrowserCurrentPath = null;
        CertFileBrowserParentPath = null;
        CertFileBrowserDirectPathInput = string.Empty;
        CertFileBrowserSelectedEntry = null;
        CertFileBrowserErrorMessage = null;
        CertFileBrowserEntries.Clear();
        IsCertFileBrowserEmpty = false;
        IsCertFileBrowserOpen = true;
        return LoadCertFileBrowserPathAsync(null, ct);
    }

    /// <summary>
    /// [LoadCertFileBrowserPathAsync] 指定パスの拡張子フィルター済みファイル・フォルダ一覧を API から取得します。
    /// </summary>
    /// <param name="path">参照対象のサーバー側パス（null または空文字でルート一覧）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadCertFileBrowserPathAsync(string? path, CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        CertFileBrowserIsLoading = true;
        CertFileBrowserErrorMessage = null;
        try
        {
            DesktopCertificateFileBrowseResponse? resp = await _apiClient.BrowseCertificateFilesAsync(path, CertFileBrowserKind, ct);
            if (resp is null)
            {
                CertFileBrowserEntries.Clear();
                CertFileBrowserSelectedEntry = null;
                IsCertFileBrowserEmpty = true;
                CertFileBrowserErrorMessage = _apiClient.LastErrorMessage ?? "サーバー上のファイル一覧の取得に失敗しました。";
                return;
            }

            CertFileBrowserCurrentPath = string.IsNullOrWhiteSpace(resp.CurrentPath) ? null : resp.CurrentPath;
            CertFileBrowserParentPath = string.IsNullOrWhiteSpace(resp.ParentPath) ? null : resp.ParentPath;
            CertFileBrowserDirectPathInput = CertFileBrowserCurrentPath ?? string.Empty;
            if (resp.AllowedExtensions.Count > 0)
            {
                CertFileBrowserFilterText = $"表示対象: {string.Join(" / ", resp.AllowedExtensions)} のみ";
            }

            CertFileBrowserEntries.Clear();
            foreach (DesktopCertificateFileBrowseEntry entry in resp.Entries)
            {
                bool isFile = string.Equals(entry.Kind, "File", StringComparison.OrdinalIgnoreCase);
                bool isNetworkShare = string.Equals(entry.Kind, "NetworkShare", StringComparison.OrdinalIgnoreCase);
                bool isDrive = string.Equals(entry.Kind, "Drive", StringComparison.OrdinalIgnoreCase);
                bool isVirtualDrive = isNetworkShare && SmbSharePathHelper.IsDriveLetterPath(entry.FullPath);
                string label = string.IsNullOrWhiteSpace(entry.Label) ? entry.Name : entry.Label;
                bool isNetworkDrive = isDrive && label.Contains(@"\\", StringComparison.Ordinal);

                string iconText = isVirtualDrive
                    ? "[仮想]"
                    : isNetworkShare
                        ? "[SMB]"
                        : isNetworkDrive
                            ? "[Net]"
                            : isDrive
                                ? "[Drive]"
                                : isFile
                                    ? "[File]"
                                    : "[Dir]";

                string sizeDisplay = isFile && entry.SizeBytes is { } sz
                    ? StorageSizeHelper.FormatBytes(sz, false)
                    : string.Empty;
                string modifiedDisplay = isFile && entry.LastWriteTimeUtc is { } dt
                    ? FormatUiDateTime(dt, "yyyy/MM/dd HH:mm:ss")
                    : string.Empty;
                string secondaryPath = (isDrive || isNetworkShare)
                    ? entry.FullPath
                    : (isFile ? $"{sizeDisplay} / {modifiedDisplay}" : string.Empty);

                CertFileBrowserEntries.Add(new DesktopCertFileBrowserEntryItem(
                    Name: entry.Name,
                    FullPath: entry.FullPath,
                    Kind: entry.Kind,
                    Label: label,
                    IconText: iconText,
                    SizeDisplay: sizeDisplay,
                    ModifiedDisplay: modifiedDisplay,
                    SecondaryPathText: secondaryPath,
                    IsFile: isFile,
                    IsNavigable: !isFile));
            }

            CertFileBrowserSelectedEntry = null;
            IsCertFileBrowserEmpty = CertFileBrowserEntries.Count == 0;
        }
        finally
        {
            CertFileBrowserIsLoading = false;
        }
    });

    /// <summary>
    /// [NavigateCertFileBrowserUpAsync] 1 つ上の階層（ルート直下時はドライブ一覧）へ移動します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task NavigateCertFileBrowserUpAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(CertFileBrowserCurrentPath))
        {
            return Task.CompletedTask;
        }

        return LoadCertFileBrowserPathAsync(CertFileBrowserParentPath, ct);
    }

    /// <summary>
    /// [RefreshCertFileBrowserAsync] 現在表示中のディレクトリを再読み込みします。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task RefreshCertFileBrowserAsync(CancellationToken ct = default)
        => LoadCertFileBrowserPathAsync(CertFileBrowserCurrentPath, ct);

    /// <summary>
    /// [NavigateCertFileBrowserDirectPathAsync] 直接入力欄のパスへ移動します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task NavigateCertFileBrowserDirectPathAsync(CancellationToken ct = default)
    {
        string raw = (CertFileBrowserDirectPathInput ?? string.Empty).Trim();
        return LoadCertFileBrowserPathAsync(string.IsNullOrEmpty(raw) ? null : raw, ct);
    }

    /// <summary>
    /// [OpenCertFileBrowserEntryAsync] フォルダ／ドライブなら下位へ移動し、ファイルなら選択確定してモーダルを閉じます。
    /// </summary>
    /// <param name="entry">対象エントリ（null 時は選択中エントリを使用）。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task OpenCertFileBrowserEntryAsync(DesktopCertFileBrowserEntryItem? entry, CancellationToken ct = default)
    {
        DesktopCertFileBrowserEntryItem? target = entry ?? CertFileBrowserSelectedEntry;
        if (target is null)
        {
            return Task.CompletedTask;
        }

        if (target.IsFile)
        {
            CertFileBrowserSelectedEntry = target;
            ConfirmCertFileBrowser();
            return Task.CompletedTask;
        }

        return LoadCertFileBrowserPathAsync(target.FullPath, ct);
    }

    /// <summary>
    /// [ConfirmCertFileBrowser] 選択中のファイルパス（仮想ドライブ表記保持）を元の入力欄へ反映しモーダルを閉じます。
    /// </summary>
    [RelayCommand]
    public void ConfirmCertFileBrowser()
    {
        if (CertFileBrowserSelectedEntry is not { IsFile: true } target)
        {
            return;
        }

        switch (CertFileBrowserTargetKey)
        {
            case "ManualCert":
                ManualCertSourceCertPath = target.FullPath;
                break;
            case "ManualKey":
                ManualCertSourceKeyPath = target.FullPath;
                break;
            case "AutoReloadCert":
                AutoReloadEditCertPath = target.FullPath;
                break;
            case "AutoReloadKey":
                AutoReloadEditKeyPath = target.FullPath;
                break;
        }

        IsCertFileBrowserOpen = false;
    }

    /// <summary>
    /// [CancelCertFileBrowser] 反映先を変更せずファイル選択モーダルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelCertFileBrowser()
    {
        IsCertFileBrowserOpen = false;
    }
}

