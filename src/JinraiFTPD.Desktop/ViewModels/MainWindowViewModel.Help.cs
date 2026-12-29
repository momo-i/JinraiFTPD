// ============================================================================
// ファイル名 : MainWindowViewModel.Help.cs
// 機能概要   : システム情報・ヘルプガイド・CLI リファレンス・OSS ライセンス表示ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// システム情報・ヘルプガイド・CLI リファレンス・OSS ライセンス表示ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// [HelpTipItem] SCR-050 メニュー別操作ガイドの1項目を表します。
    /// </summary>
    /// <param name="Title">対象画面およびタイトル。</param>
    /// <param name="Details">操作ガイド本文。</param>
    public sealed record HelpTipItem(string Title, string Details);

    /// <summary>
    /// [CliCommandItem] SCR-050 CLI 保守・緊急復旧コマンド早見表の1行を表します。
    /// </summary>
    /// <param name="Command">実行コマンド文字列。</param>
    /// <param name="Description">コマンド用途の説明。</param>
    public sealed record CliCommandItem(string Command, string Description);

    /// <summary>
    /// [OssLicenseItem] SCR-050 OSS ライセンス一覧の1行を表します。
    /// </summary>
    /// <param name="LibraryName">ライブラリ・プロジェクト名。</param>
    /// <param name="License">ライセンス種別。</param>
    /// <param name="Description">主な用途。</param>
    public sealed record OssLicenseItem(string LibraryName, string License, string Description);

    public IReadOnlyList<HelpTipItem> HelpTipItems { get; } =
    [
        new(
            "ダッシュボード(ライブ監視・システムログ・切断制御)",
            "システムログのリアルタイム確認、接続中クライアントの詳細表示および強制切断を行えます。"),
        new(
            "FTP ユーザー・グループ・Union VFS マウント & ACL",
            "ユーザー・グループ管理、Union VFS マウント、詳細アクセス権 (ACL)、および S3 互換ストレージマウントを設定できます。"),
        new(
            "ストレージ管理(クォータ・一時ファイル手動 GC)",
            "ユーザー・グループ別の容量上限設定および残留一時ファイルの手動 GC を実行できます。"),
        new(
            "サーバー設定(待受設定・ACL・ロック・多重ログイン・表示タイムゾーン)",
            "待受アドレス・ポート、IP アクセス制御、アカウントロック、多重ログイン制御、通知、表示タイムゾーンを管理します。"),
        new(
            "管理者 & 資格情報(TOTP・パスキー・アクティブセッション)",
            "TOTP およびパスキー (FIDO2 / WebAuthn) の登録、別端末セッションの強制ログアウトを行います。"),
        new(
            "ログ管理 & 監査",
            "日付・カテゴリ・キーワードによる監査ログ検索、SHA-256 ハッシュチェーン整合性検証、およびシステム・アクセスログファイルの閲覧とダウンロードを行えます。"),
        new(
            "モジュール管理",
            "公式モジュールの有効化・設定編集・接続テストを行えます。詳細は上部のマニュアルを参照してください。"),
    ];

    public IReadOnlyList<CliCommandItem> CliCommandItems { get; } =
    [
        new("JinraiFTPD.Host.exe help", "全サブコマンドとグローバルオプションの一覧・ヘルプを表示します。"),
        new("JinraiFTPD.Host.exe version", "JinraiFTPD Host / .NET ランタイム / 同梱 Rust エンジンのバージョンを表示します。"),
        new("JinraiFTPD.Host.exe admin unlock --user <管理者ID>", "連続失敗等でロックされた管理者アカウントのロック状態と失敗回数を解除します。"),
        new("JinraiFTPD.Host.exe admin reset-password --user <管理者ID>", "対話マスク入力で管理者パスワードを再設定し、ロックを解除します。"),
        new("JinraiFTPD.Host.exe admin reset-mfa --user <管理者ID>", "パスキー削除・TOTP 再発行・ロック解除を実行し、再設定用 URI を表示します。"),
        new("JinraiFTPD.Host.exe --data-dir <パス>", "指定したデータディレクトリ(DB・証明書・トークン格納先)でサーバーを起動します。"),
    ];

    public IReadOnlyList<OssLicenseItem> OssLicenseItems { get; } =
    [
        new("ASP.NET Core / .NET 10 Runtime", "MIT", "管理 API / Web UI ホスティング・基盤ランタイム"),
        new("Avalonia UI", "MIT", "クロスプラットフォーム デスクトップ管理コンソール UI"),
        new("CommunityToolkit.Mvvm", "MIT", "デスクトップ UI の MVVM バインディング・コマンド基盤"),
        new("Entity Framework Core / Microsoft.Data.Sqlite / Npgsql", "MIT / PostgreSQL", "SQLite WAL / PostgreSQL データ永続化層"),
        new("Fido2 / Fido2.AspNet (Fido2NetLib)", "MIT", "WebAuthn / FIDO2 パスキーチャレンジ検証"),
        new("FluentValidation / QRCoder / BouncyCastle.Cryptography", "Apache-2.0 / MIT", "入力検証・TOTP QR 生成・X.509/TLS 暗号処理"),
        new("Rust / Tokio / Rustls / Tonic (Protobuf / gRPC)", "MIT / Apache-2.0", "高速非同期 FTP/FTPS データプレーンエンジン & IPC"),
    ];

    /// <summary>Desktop 管理アプリのビルドバージョン文字列を取得します。</summary>
    public string DesktopAppVersion { get; } = ResolveDesktopAppVersion();

    [ObservableProperty]
    private string _systemProductName = "JinraiFTPD";

    [ObservableProperty]
    private string _systemHostVersion = "-";

    [ObservableProperty]
    private string _systemEngineVersion = "-";

    [ObservableProperty]
    private string _systemDotnetRuntime = "-";

    [ObservableProperty]
    private string _systemOsDescription = "-";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenLocalDataFolder))]
    [NotifyPropertyChangedFor(nameof(CanCopyDataDirectoryPath))]
    private string _systemDataDirectory = "-";

    [ObservableProperty]
    private string _systemServerStartedAtDisplay = "-";

    [ObservableProperty]
    private string _helpCopyFeedbackMessage = string.Empty;

    private const string DefaultOnlineDocsUrl = "https://momo-i.github.io/JinraiFTPD/";
    private const string DefaultGlossaryUrl = "https://momo-i.github.io/JinraiFTPD/glossary/";
    private const string DefaultLocalDocsPath = "/docs/index.html";
    private const string DefaultDocsArchiveFileName = "jinraiftpd-docs-vX.Y.Z.zip";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLocalDocsMissingActions))]
    [NotifyPropertyChangedFor(nameof(ShowOpenLocalDataFolderButton))]
    [NotifyPropertyChangedFor(nameof(CanOpenLocalDataFolder))]
    private bool _localDocsAvailable;

    [ObservableProperty]
    private string _localDocsHintText = "ローカルマニュアルの配置状況を確認しています...";

    [ObservableProperty]
    private string _onlineDocsUrl = DefaultOnlineDocsUrl;

    [ObservableProperty]
    private string _glossaryDocsUrl = DefaultGlossaryUrl;

    [ObservableProperty]
    private string _docsReleasePageUrl = UpdateVersionComparer.DefaultReleasesPageUrl;

    [ObservableProperty]
    private string? _localDocsRelativeUrl;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocsActionFeedback))]
    private string _docsActionFeedbackMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DocsActionFeedbackBackground))]
    [NotifyPropertyChangedFor(nameof(DocsActionFeedbackBorder))]
    [NotifyPropertyChangedFor(nameof(DocsActionFeedbackForeground))]
    private bool _isDocsActionFeedbackError;

    /// <summary>ローカルマニュアル未配置時の補助アクション行を表示するかどうか。</summary>
    public bool ShowLocalDocsMissingActions => !LocalDocsAvailable;

    /// <summary>Windows 上でローカルサーバー接続中かどうか。</summary>
    public bool IsWindowsLocalDocsHost =>
        (IsWindowsPlatformProvider?.Invoke() ?? OperatingSystem.IsWindows()) && IsLocalServerConnection;

    /// <summary>「データフォルダを開く」ボタンを表示するかどうか（Windows かつローカル接続かつ未配置時）。</summary>
    public bool ShowOpenLocalDataFolderButton => ShowLocalDocsMissingActions && IsWindowsLocalDocsHost;

    /// <summary>「データフォルダを開く」ボタンが有効かどうか。</summary>
    public bool CanOpenLocalDataFolder =>
        ShowOpenLocalDataFolderButton
        && !string.IsNullOrWhiteSpace(SystemDataDirectory)
        && SystemDataDirectory != "-";

    /// <summary>「データフォルダパスをコピー」ボタンが有効かどうか。</summary>
    public bool CanCopyDataDirectoryPath =>
        !string.IsNullOrWhiteSpace(SystemDataDirectory)
        && SystemDataDirectory != "-";

    /// <summary>ドキュメント操作フィードバックを表示するかどうか。</summary>
    public bool HasDocsActionFeedback => !string.IsNullOrWhiteSpace(DocsActionFeedbackMessage);

    /// <summary>ドキュメント操作フィードバックの背景色。</summary>
    public string DocsActionFeedbackBackground => IsDocsActionFeedbackError ? "#450A0A" : "#062E24";

    /// <summary>ドキュメント操作フィードバックの枠線色。</summary>
    public string DocsActionFeedbackBorder => IsDocsActionFeedbackError ? "#EF4444" : "#22C55E";

    /// <summary>ドキュメント操作フィードバックの文字色。</summary>
    public string DocsActionFeedbackForeground => IsDocsActionFeedbackError ? "#FECACA" : "#86EFAC";

    /// <summary>外部 URL を開く処理（テスト用に差し替え可能）。</summary>
    public Action<string>? OpenExternalUrl { get; set; }

    /// <summary>Windows 実行環境判定フック（テスト用に差し替え可能）。</summary>
    public Func<bool>? IsWindowsPlatformProvider { get; set; }

    /// <summary>ディレクトリ存在確認フック（テスト用に差し替え可能）。</summary>
    public Func<string, bool>? DirectoryExistsProvider { get; set; }

    /// <summary>ローカルデータフォルダ起動フック（テスト用に差し替え可能）。</summary>
    public Action<string>? OpenLocalFolderAction { get; set; }

    /// <summary>スヌーズ期間選択肢（日数と表示ラベル対）です。</summary>
    public sealed record UpdateSnoozeOption(int Days, string Label);

    private static readonly TimeSpan UpdateStatusPollInterval = TimeSpan.FromMinutes(15);
    private CancellationTokenSource? _updatePollCts;

    /// <summary>定期アップデート確認間隔の選択肢（時間）。</summary>
    public IReadOnlyList<int> UpdateCheckIntervalOptions { get; } = [1, 6, 12, 24, 72, 168];

    /// <summary>ヘッダー通知バナー用のスヌーズ日数選択肢。</summary>
    public IReadOnlyList<UpdateSnoozeOption> BannerSnoozeOptions { get; } =
    [
        new(1, "1日後"),
        new(3, "3日後"),
        new(7, "7日後"),
    ];

    /// <summary>ヘルプ画面（SCR-050）用のスヌーズ日数選択肢。</summary>
    public IReadOnlyList<UpdateSnoozeOption> HelpSnoozeOptions { get; } =
    [
        new(1, "1日後"),
        new(3, "3日後"),
        new(7, "7日後"),
        new(14, "14日後"),
        new(30, "30日後"),
    ];

    [ObservableProperty]
    private UpdateSnoozeOption? _selectedBannerSnoozeOption;

    [ObservableProperty]
    private UpdateSnoozeOption? _selectedHelpSnoozeOption;

    [ObservableProperty]
    private bool _hasUpdateAvailable;

    [ObservableProperty]
    private bool _shouldShowUpdateBanner;

    [ObservableProperty]
    private bool _isUpdateSkipped;

    [ObservableProperty]
    private bool _isUpdateSnoozed;

    [ObservableProperty]
    private bool _hasUpdateSuppression;

    [ObservableProperty]
    private string _updateBannerText = string.Empty;

    [ObservableProperty]
    private string _updateSuppressionStatusText = string.Empty;

    /// <summary>整形済みリリースノート Markdown ブロックコレクション。</summary>
    public ObservableCollection<ReleaseNotesBlock> UpdateReleaseNoteBlocks { get; } = [];

    [ObservableProperty]
    private bool _isUpdateChecking;

    [ObservableProperty]
    private string _updateCurrentVersion = "-";

    [ObservableProperty]
    private string _updateLatestVersion = "-";

    [ObservableProperty]
    private string _updateStatusText = "未確認";

    [ObservableProperty]
    private string _updateStatusBadgeBackground = "#78350F";

    [ObservableProperty]
    private string _updateStatusBadgeBorder = "#F59E0B";

    [ObservableProperty]
    private string _updateStatusBadgeForeground = "#FDE68A";

    [ObservableProperty]
    private string _updateLastCheckedDisplay = "-";

    [ObservableProperty]
    private string _updatePublishedAtDisplay = "-";

    [ObservableProperty]
    private string _updateReleaseName = string.Empty;

    [ObservableProperty]
    private string _updateReleaseUrl = UpdateVersionComparer.DefaultReleasesPageUrl;

    [ObservableProperty]
    private string _updateReleaseNotesSummary = string.Empty;

    [ObservableProperty]
    private bool _hasUpdateReleaseNotes;

    [ObservableProperty]
    private string _updateErrorMessage = string.Empty;

    [ObservableProperty]
    private string _updateFeedbackMessage = string.Empty;

    private DateTimeOffset? _lastUpdateCheckedAtUtc;

    [ObservableProperty]
    private bool _updateCheckEnabled = true;

    [ObservableProperty]
    private int _updateCheckIntervalHours = UpdateCheckSettings.DefaultIntervalHours;

    /// <summary>アップデート確認設定を変更できるか（SuperAdmin のみ true）。</summary>
    public bool CanEditUpdateSettings => CanAdminister;

    /// <summary>
    /// [LoadSystemInfoAsync] 認証済み管理者向けに GET /api/v1/system/info を呼び出し SCR-050 表示項目を更新します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task LoadSystemInfoAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        UpdateFeedbackMessage = string.Empty;
        DesktopSystemInfo? info = await _apiClient.GetSystemInfoAsync(ct);
        if (info is null)
        {
            HelpCopyFeedbackMessage = _apiClient.LastErrorMessage ?? "システム情報の取得に失敗しました。";
            OperationFeedback = HelpCopyFeedbackMessage;
            return;
        }

        _lastSystemInfo = info;
        SystemProductName = string.IsNullOrWhiteSpace(info.ProductName) ? "JinraiFTPD" : info.ProductName;
        SystemHostVersion = info.HostVersion;
        SystemEngineVersion = info.EngineVersion;
        SystemDotnetRuntime = info.DotnetRuntime;
        SystemOsDescription = info.OsDescription;
        SystemDataDirectory = info.DataDirectory;
        SystemServerStartedAtDisplay = FormatUiDateTime(info.ServerStartedAtUtc, "yyyy/MM/dd HH:mm:ss");
        DocsActionFeedbackMessage = string.Empty;
        IsDocsActionFeedbackError = false;
        OnlineDocsUrl = IsAllowedOnlineDocsUrl(info.OnlineDocsUrl) ? info.OnlineDocsUrl : DefaultOnlineDocsUrl;
        GlossaryDocsUrl = IsAllowedOnlineDocsUrl(info.GlossaryUrl) ? info.GlossaryUrl : DefaultGlossaryUrl;
        DocsReleasePageUrl = UpdateVersionComparer.SanitizeReleaseUrl(info.ReleasePageUrl);
        LocalDocsAvailable = info.LocalDocsAvailable;
        LocalDocsRelativeUrl = info.LocalDocsAvailable ? (info.LocalDocsUrl ?? DefaultLocalDocsPath) : null;
        if (info.LocalDocsAvailable)
        {
            LocalDocsHintText = string.IsNullOrWhiteSpace(info.LocalDocsPath)
                ? "ローカルマニュアルを利用できます。"
                : $"ローカルマニュアルを検出しました: {info.LocalDocsPath}";
        }
        else
        {
            string archiveName = string.IsNullOrWhiteSpace(info.LocalDocsArchiveFileName)
                ? DefaultDocsArchiveFileName
                : info.LocalDocsArchiveFileName;
            string installDir = !string.IsNullOrWhiteSpace(info.LocalDocsInstallDirectory)
                ? info.LocalDocsInstallDirectory
                : (!string.IsNullOrWhiteSpace(info.DataDirectory)
                    ? Path.Combine(Path.TrimEndingDirectorySeparator(info.DataDirectory), "docs")
                    : "<データディレクトリ>");
            LocalDocsHintText = $"ローカルマニュアルは未配置です。{archiveName} を {installDir} へ展開してください。";
        }
        await LoadUpdateStatusAsync(ct);
        OperationFeedback = "システム・バージョン情報を更新しました。";
    });

    /// <summary>
    /// [LoadUpdateStatusAsync] GET /api/v1/system/update-status を取得して SCR-050 およびナビゲーションバッジを更新します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task LoadUpdateStatusAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated)
        {
            ResetUpdateUiOnLogout();
            return;
        }

        DesktopUpdateStatus? status = await _apiClient.GetUpdateStatusAsync(ct);
        if (status is null)
        {
            return;
        }

        ApplyUpdateStatus(status);
    }

    /// <summary>
    /// [CheckForUpdatesNowAsync] POST /api/v1/system/update-check を呼び出して手動で最新バージョンを確認します。
    /// </summary>
    [RelayCommand]
    public async Task CheckForUpdatesNowAsync()
    {
        if (IsUpdateChecking) return;
        IsUpdateChecking = true;
        DateTimeOffset? prevCheckedAtUtc = _lastUpdateCheckedAtUtc;
        UpdateErrorMessage = string.Empty;
        UpdateFeedbackMessage = string.Empty;
        try
        {
            DesktopUpdateStatus? status = await _apiClient.TriggerUpdateCheckAsync();
            if (status is null)
            {
                UpdateErrorMessage = _apiClient.LastErrorMessage ?? "アップデート確認に失敗しました。";
                OperationFeedback = UpdateErrorMessage;
                return;
            }

            ApplyUpdateStatus(status);
            if (string.IsNullOrWhiteSpace(status.LastError))
            {
                UpdateFeedbackMessage = BuildManualUpdateCheckFeedback(status, prevCheckedAtUtc);
                OperationFeedback = UpdateFeedbackMessage;
            }
            else
            {
                OperationFeedback = status.LastError;
            }
        }
        finally
        {
            IsUpdateChecking = false;
        }
    }

    /// <summary>
    /// [ClearUpdateFeedback] アップデート確認のステータス通知メッセージをクリアして非表示にします。
    /// </summary>
    [RelayCommand]
    public void ClearUpdateFeedback() => UpdateFeedbackMessage = string.Empty;

    /// <summary>
    /// [ClearUpdateError] アップデート確認のエラー通知メッセージをクリアして非表示にします。
    /// </summary>
    [RelayCommand]
    public void ClearUpdateError() => UpdateErrorMessage = string.Empty;

    /// <summary>
    /// [BuildManualUpdateCheckFeedback] 手動アップデート確認 API 応答から表示用フィードバック文言を生成します。
    /// </summary>
    public static string BuildManualUpdateCheckFeedback(
        DesktopUpdateStatus status,
        DateTimeOffset? previousLastCheckedAtUtc)
    {
        if (!status.Enabled || status.Status == UpdateCheckStatuses.Disabled)
        {
            return "アップデート確認は無効に設定されています。";
        }

        if (status.UpdateAvailable || status.Status == UpdateCheckStatuses.UpdateAvailable)
        {
            return !string.IsNullOrWhiteSpace(status.LatestVersion)
                ? $"新しいバージョン (v{status.LatestVersion}) が利用可能です。"
                : "新しいバージョンが利用可能です。";
        }

        bool isCached = previousLastCheckedAtUtc.HasValue
            && status.LastCheckedAtUtc.HasValue
            && previousLastCheckedAtUtc.Value == status.LastCheckedAtUtc.Value;
        return isCached
            ? "更新がありません。(キャッシュ済みの最新確認結果です)"
            : "更新がありません。";
    }

    /// <summary>
    /// [SaveUpdateSettingsAsync] 自動確認 ON/OFF および確認間隔を PUT /api/v1/system/update-settings へ保存します。
    /// </summary>
    [RelayCommand]
    public async Task SaveUpdateSettingsAsync()
    {
        if (IsUpdateChecking || !CanAdminister) return;
        IsUpdateChecking = true;
        UpdateErrorMessage = string.Empty;
        UpdateFeedbackMessage = string.Empty;
        try
        {
            DesktopUpdateStatus? status = await _apiClient.SaveUpdateCheckSettingsAsync(
                UpdateCheckEnabled,
                UpdateCheckIntervalHours);
            if (status is null)
            {
                UpdateErrorMessage = _apiClient.LastErrorMessage ?? "アップデート確認設定の保存に失敗しました。";
                OperationFeedback = UpdateErrorMessage;
                return;
            }

            ApplyUpdateStatus(status);
            UpdateFeedbackMessage = status.Enabled
                ? $"定期アップデート確認を有効にしました。間隔: {status.CheckIntervalHours} 時間ごとです。"
                : "起動時・定期アップデート確認を無効にしました。";
            OperationFeedback = UpdateFeedbackMessage;
        }
        finally
        {
            IsUpdateChecking = false;
        }
    }

    /// <summary>
    /// [OpenReleasePage] 検証済みの GitHub Releases URL を既定ブラウザで開きます。
    /// </summary>
    [RelayCommand]
    public void OpenReleasePage() => OpenSafeExternalUrl(UpdateVersionComparer.SanitizeReleaseUrl(UpdateReleaseUrl));

    /// <summary>
    /// [OpenExternalMarkdownLink] リリースノート Markdown 内の安全な HTTPS リンクを既定ブラウザで開きます。
    /// </summary>
    [RelayCommand]
    public void OpenExternalMarkdownLink(string? url)
    {
        if (!ReleaseNotesMarkdownParser.IsSafeHttpsUrl(url, out string safeUrl))
        {
            return;
        }

        OpenSafeExternalUrl(safeUrl);
    }

    private void OpenSafeExternalUrl(string safeUrl)
    {
        if (OpenExternalUrl is not null)
        {
            OpenExternalUrl(safeUrl);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(safeUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            UpdateErrorMessage = $"ブラウザの起動に失敗しました: {ex.Message}";
        }
    }

    /// <summary>
    /// [OpenHelpForUpdate] ヘッダー通知バナーの「詳細を確認」から SCR-050 を開きます。
    /// </summary>
    [RelayCommand]
    public void OpenHelpForUpdate()
    {
        if (IsConnectionLost)
        {
            return;
        }

        ScreenNavigationItem helpNav = NavigationItems.FirstOrDefault(n => n.ScreenId == "SCR-050")
            ?? new ScreenNavigationItem("SCR-050", "ヘルプ & バージョン情報");
        NavigateTo(helpNav);
    }

    /// <summary>
    /// [SnoozeUpdateFromBannerAsync] ヘッダー更新バナーから指定日数だけ再通知をスヌーズします。
    /// </summary>
    [RelayCommand]
    public Task SnoozeUpdateFromBannerAsync()
        => SaveUpdateNotificationPreferenceAsync(
            UpdateNotificationPreferenceActions.Snooze,
            SelectedBannerSnoozeOption?.Days ?? UpdateCheckSettings.DefaultSnoozeDays);

    /// <summary>
    /// [SnoozeUpdateFromHelpAsync] SCR-050 から指定日数だけ再通知をスヌーズします。
    /// </summary>
    [RelayCommand]
    public Task SnoozeUpdateFromHelpAsync()
        => SaveUpdateNotificationPreferenceAsync(
            UpdateNotificationPreferenceActions.Snooze,
            SelectedHelpSnoozeOption?.Days ?? UpdateCheckSettings.DefaultSnoozeDays);

    /// <summary>
    /// [SkipCurrentUpdateVersionAsync] 現在検出されている最新バージョンの通知をスキップします。
    /// </summary>
    [RelayCommand]
    public Task SkipCurrentUpdateVersionAsync()
        => SaveUpdateNotificationPreferenceAsync(UpdateNotificationPreferenceActions.Skip, null);

    /// <summary>
    /// [ClearUpdateSuppressionAsync] スキップ／スヌーズの通知抑制設定をすべて解除します。
    /// </summary>
    [RelayCommand]
    public Task ClearUpdateSuppressionAsync()
        => SaveUpdateNotificationPreferenceAsync(UpdateNotificationPreferenceActions.Clear, null);

    private async Task SaveUpdateNotificationPreferenceAsync(string action, int? snoozeDays)
    {
        if (!IsAuthenticated || IsUpdateChecking)
        {
            return;
        }

        IsUpdateChecking = true;
        UpdateErrorMessage = string.Empty;
        UpdateFeedbackMessage = string.Empty;
        try
        {
            string? targetVer = action == UpdateNotificationPreferenceActions.Clear
                ? null
                : UpdateVersionComparer.NormalizeVersionTag(UpdateLatestVersion);
            if (targetVer == "-") targetVer = null;

            DesktopUpdateStatus? status = await _apiClient.SaveUpdateNotificationPreferenceAsync(
                action,
                targetVer,
                snoozeDays);
            if (status is null)
            {
                UpdateErrorMessage = _apiClient.LastErrorMessage ?? "通知抑制設定の更新に失敗しました。";
                OperationFeedback = UpdateErrorMessage;
                return;
            }

            ApplyUpdateStatus(status);
            UpdateFeedbackMessage = action switch
            {
                UpdateNotificationPreferenceActions.Skip => $"v{status.SkippedVersion ?? status.LatestVersion ?? "-"} の更新通知をスキップしました。",
                UpdateNotificationPreferenceActions.Snooze => $"{snoozeDays ?? UpdateCheckSettings.DefaultSnoozeDays} 日間、更新通知をスヌーズしました。",
                _ => "更新通知の抑制設定を解除しました。",
            };
            OperationFeedback = UpdateFeedbackMessage;
        }
        finally
        {
            IsUpdateChecking = false;
        }
    }

    /// <summary>
    /// [StartUpdateStatusPollingLoop] ログイン中にキャッシュ済みアップデート状態を 15 分周期で軽量取得します。
    /// </summary>
    public void StartUpdateStatusPollingLoop()
    {
        StopUpdateStatusPollingLoop();
        if (!IsAuthenticated || !EnableBackgroundHealthPolling)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _updatePollCts = cts;
        _ = RunUpdateStatusPollingAsync(cts.Token);
    }

    /// <summary>
    /// [StopUpdateStatusPollingLoop] アップデート状態定期同期タイマーを停止します。
    /// </summary>
    public void StopUpdateStatusPollingLoop()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _updatePollCts, null);
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private async Task RunUpdateStatusPollingAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(UpdateStatusPollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (!IsAuthenticated || IsConnectionLost)
                {
                    break;
                }

                await LoadUpdateStatusAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown on logout / disconnect
        }
    }

    /// <summary>
    /// [ApplyUpdateStatus] 取得したアップデート状態 DTO を ViewModel プロパティへ反映します。
    /// </summary>
    /// <param name="status">API から取得した状態 DTO。</param>
    public void ApplyUpdateStatus(DesktopUpdateStatus status)
    {
        OnPropertyChanged(nameof(CanEditUpdateSettings));
        UpdateCurrentVersion = string.IsNullOrWhiteSpace(status.CurrentVersion) ? "-" : $"v{status.CurrentVersion}";
        UpdateLatestVersion = string.IsNullOrWhiteSpace(status.LatestVersion) ? "-" : $"v{status.LatestVersion}";
        UpdateLastCheckedDisplay = status.LastCheckedAtUtc.HasValue
            ? FormatUiDateTime(status.LastCheckedAtUtc.Value, "yyyy/MM/dd HH:mm:ss")
            : "-";
        _lastUpdateCheckedAtUtc = status.LastCheckedAtUtc;
        UpdatePublishedAtDisplay = status.PublishedAtUtc.HasValue
            ? FormatUiDateTime(status.PublishedAtUtc.Value, "yyyy/MM/dd HH:mm:ss")
            : "-";
        HasUpdateAvailable = status.UpdateAvailable;
        IsUpdateSkipped = status.IsSkipped;
        IsUpdateSnoozed = status.IsSnoozed;
        HasUpdateSuppression = status.IsSkipped || status.IsSnoozed;
        ShouldShowUpdateBanner = IsAuthenticated
            && (status.ShouldShowBanner || (status.UpdateAvailable && !status.IsSkipped && !status.IsSnoozed && !status.ShouldShowBanner && status.SkippedVersion is null && status.SnoozedUntilUtc is null));
        if (!status.ShouldShowBanner && (status.IsSkipped || status.IsSnoozed))
        {
            ShouldShowUpdateBanner = false;
        }
        else
        {
            ShouldShowUpdateBanner = IsAuthenticated && status.ShouldShowBanner;
        }

        UpdateBannerText = !string.IsNullOrWhiteSpace(status.LatestVersion)
            ? $"新しいバージョン (v{status.LatestVersion}) が利用可能です。"
            : "新しいバージョンが利用可能です。";

        if (status.IsSkipped)
        {
            string skipVer = status.SkippedVersion ?? status.LatestVersion ?? "-";
            UpdateSuppressionStatusText = $"v{skipVer} をスキップ中です(さらに新しいバージョンが出ると再通知されます)";
        }
        else if (status.IsSnoozed)
        {
            string untilStr = status.SnoozedUntilUtc.HasValue
                ? FormatUiDateTime(status.SnoozedUntilUtc.Value, "yyyy/MM/dd HH:mm")
                : "-";
            UpdateSuppressionStatusText = $"{untilStr} までスヌーズ中です(さらに新しいバージョンが出ると自動解除されます)";
        }
        else
        {
            UpdateSuppressionStatusText = string.Empty;
        }

        UpdateReleaseName = string.IsNullOrWhiteSpace(status.ReleaseName)
            ? (string.IsNullOrWhiteSpace(status.LatestVersion) ? string.Empty : $"v{status.LatestVersion}")
            : status.ReleaseName;
        UpdateReleaseUrl = UpdateVersionComparer.SanitizeReleaseUrl(status.ReleaseUrl);
        UpdateReleaseNotesSummary = status.ReleaseNotesSummary?.Trim() ?? string.Empty;
        HasUpdateReleaseNotes = UpdateReleaseNotesSummary.Length > 0;
        UpdateReleaseNoteBlocks.Clear();
        foreach (ReleaseNotesBlock block in ReleaseNotesMarkdownParser.Parse(UpdateReleaseNotesSummary))
        {
            UpdateReleaseNoteBlocks.Add(block);
        }

        UpdateCheckEnabled = status.Enabled;
        UpdateCheckIntervalHours = status.CheckIntervalHours is >= UpdateCheckSettings.MinIntervalHours and <= UpdateCheckSettings.MaxIntervalHours
            ? status.CheckIntervalHours
            : UpdateCheckSettings.DefaultIntervalHours;
        UpdateErrorMessage = status.LastError ?? string.Empty;

        if (status.Status == UpdateCheckStatuses.UpdateAvailable || status.UpdateAvailable)
        {
            UpdateStatusText = status.IsSkipped
                ? "スキップ中"
                : (status.IsSnoozed ? "スヌーズ中" : "新バージョンあり");
            UpdateStatusBadgeBackground = "#78350F";
            UpdateStatusBadgeBorder = "#F59E0B";
            UpdateStatusBadgeForeground = "#FDE68A";
        }
        else if (status.Status == UpdateCheckStatuses.UpToDate)
        {
            UpdateStatusText = "最新です";
            UpdateStatusBadgeBackground = "#064E3B";
            UpdateStatusBadgeBorder = "#22C55E";
            UpdateStatusBadgeForeground = "#BBF7D0";
        }
        else if (status.Status == UpdateCheckStatuses.Disabled || !status.Enabled)
        {
            UpdateStatusText = "無効";
            UpdateStatusBadgeBackground = "#334155";
            UpdateStatusBadgeBorder = "#64748B";
            UpdateStatusBadgeForeground = "#E2E8F0";
        }
        else if (status.Status == UpdateCheckStatuses.Error)
        {
            UpdateStatusText = "確認エラー";
            UpdateStatusBadgeBackground = "#7F1D1D";
            UpdateStatusBadgeBorder = "#EF4444";
            UpdateStatusBadgeForeground = "#FECACA";
        }
        else
        {
            UpdateStatusText = "未確認";
            UpdateStatusBadgeBackground = "#78350F";
            UpdateStatusBadgeBorder = "#F59E0B";
            UpdateStatusBadgeForeground = "#FDE68A";
        }
    }

    /// <summary>
    /// [ResetUpdateUiOnLogout] ログアウト・セッション失効・切断時にアップデート通知バッジおよび一時表示を初期化します。
    /// </summary>
    private void ResetUpdateUiOnLogout()
    {
        StopUpdateStatusPollingLoop();
        _lastUpdateCheckedAtUtc = null;
        HasUpdateAvailable = false;
        ShouldShowUpdateBanner = false;
        IsUpdateSkipped = false;
        IsUpdateSnoozed = false;
        HasUpdateSuppression = false;
        UpdateBannerText = string.Empty;
        UpdateSuppressionStatusText = string.Empty;
        UpdateReleaseNoteBlocks.Clear();
        UpdateErrorMessage = string.Empty;
        UpdateFeedbackMessage = string.Empty;
    }

    /// <summary>
    /// [BuildEnvironmentInfoCopyText] 不具合報告や調査用に貼り付けやすい整形済み環境情報テキストを生成します。
    /// </summary>
    /// <returns>環境情報サマリーテキスト。</returns>
    public string BuildEnvironmentInfoCopyText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Product        : {SystemProductName}");
        sb.AppendLine($"Desktop App    : {DesktopAppVersion}");
        sb.AppendLine($"Host Version   : {SystemHostVersion}");
        sb.AppendLine($"Rust Engine    : {SystemEngineVersion}");
        sb.AppendLine($".NET Runtime   : {SystemDotnetRuntime}");
        sb.AppendLine($"OS             : {SystemOsDescription}");
        sb.AppendLine($"DataDirectory  : {SystemDataDirectory}");
        sb.AppendLine($"ServerStarted  : {SystemServerStartedAtDisplay} (TimeZone: {ActiveDisplayTimeZone})");
        sb.Append($"Endpoint       : {ConnectedServerUrl}");
        return sb.ToString();
    }

    /// <summary>
    /// [CopyEnvironmentInfoAsync] 整形済み環境情報テキストをクリップボードへコピーし通知メッセージを表示します。
    /// </summary>
    [RelayCommand]
    public async Task CopyEnvironmentInfoAsync()
    {
        string text = BuildEnvironmentInfoCopyText();
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(text);
        }

        HelpCopyFeedbackMessage = "環境情報をクリップボードへコピーしました。";
        OperationFeedback = HelpCopyFeedbackMessage;
    }

    /// <summary>
    /// [CopyCliCommandAsync] 指定された CLI 復旧コマンドをクリップボードへコピーします。
    /// </summary>
    /// <param name="command">コピー対象の CLI コマンド文字列。</param>
    [RelayCommand]
    public async Task CopyCliCommandAsync(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(command);
        }

        HelpCopyFeedbackMessage = $"コピーしました: {command}";
        OperationFeedback = HelpCopyFeedbackMessage;
    }

    /// <summary>
    /// [OpenOnlineDocs] GitHub Pages のオンラインマニュアルを既定ブラウザで安全に開きます。
    /// </summary>
    [RelayCommand]
    public void OpenOnlineDocs()
    {
        string target = IsAllowedOnlineDocsUrl(OnlineDocsUrl) ? OnlineDocsUrl : DefaultOnlineDocsUrl;
        OpenUrlSafely(target);
    }

    /// <summary>
    /// [OpenGlossaryDocs] オンライン用語集を既定ブラウザで安全に開きます。
    /// </summary>
    [RelayCommand]
    public void OpenGlossaryDocs()
    {
        string target = IsAllowedOnlineDocsUrl(GlossaryDocsUrl) ? GlossaryDocsUrl : DefaultGlossaryUrl;
        OpenUrlSafely(target);
    }

    /// <summary>
    /// [OpenLocalDocs] 検出済みのローカルマニュアル URL を既定ブラウザで安全に開きます。
    /// </summary>
    [RelayCommand]
    public void OpenLocalDocs()
    {
        if (!LocalDocsAvailable)
        {
            return;
        }

        string relative = !string.IsNullOrWhiteSpace(LocalDocsRelativeUrl) && LocalDocsRelativeUrl.StartsWith("/docs/", StringComparison.Ordinal)
            ? LocalDocsRelativeUrl
            : DefaultLocalDocsPath;
        if (Uri.TryCreate(ConnectedServerUrl, UriKind.Absolute, out Uri? baseUri)
            && (baseUri.Scheme == Uri.UriSchemeHttp || baseUri.Scheme == Uri.UriSchemeHttps))
        {
            var combined = new Uri(baseUri, relative);
            OpenUrlSafely(combined.AbsoluteUri);
        }
    }

    /// <summary>
    /// [OpenDocsReleasePage] 稼働バージョンに対応する GitHub Releases ページを既定ブラウザで安全に開きます。
    /// </summary>
    [RelayCommand]
    public void OpenDocsReleasePage()
        => OpenUrlSafely(UpdateVersionComparer.SanitizeReleaseUrl(DocsReleasePageUrl));

    /// <summary>
    /// [OpenDataDirectory] Windows かつローカルサーバー接続時にデータフォルダをエクスプローラーで安全に開きます。
    /// </summary>
    [RelayCommand]
    public void OpenDataDirectory()
    {
        if (!IsWindowsLocalDocsHost)
        {
            return;
        }

        Func<string, bool> exists = DirectoryExistsProvider ?? Directory.Exists;
        if (!TryValidateLocalFolderPath(SystemDataDirectory, exists, out string safePath, out string errorMessage))
        {
            IsDocsActionFeedbackError = true;
            DocsActionFeedbackMessage = errorMessage;
            OperationFeedback = errorMessage;
            return;
        }

        try
        {
            if (OpenLocalFolderAction is not null)
            {
                OpenLocalFolderAction(safePath);
            }
            else
            {
                var psi = new ProcessStartInfo("explorer.exe")
                {
                    UseShellExecute = false,
                };
                psi.ArgumentList.Add(safePath);
                Process.Start(psi);
            }

            IsDocsActionFeedbackError = false;
            DocsActionFeedbackMessage = $"データフォルダを開きました: {safePath}";
            OperationFeedback = DocsActionFeedbackMessage;
        }
        catch (Exception ex)
        {
            IsDocsActionFeedbackError = true;
            DocsActionFeedbackMessage = $"データフォルダを開けませんでした: {ex.Message}";
            OperationFeedback = DocsActionFeedbackMessage;
        }
    }

    /// <summary>
    /// [CopyDataDirectoryPathAsync] サーバーのデータフォルダパスをクリップボードへコピーし通知します。
    /// </summary>
    [RelayCommand]
    public async Task CopyDataDirectoryPathAsync()
    {
        if (string.IsNullOrWhiteSpace(SystemDataDirectory) || SystemDataDirectory == "-")
        {
            IsDocsActionFeedbackError = true;
            DocsActionFeedbackMessage = "データフォルダのパスを取得できませんでした。";
            OperationFeedback = DocsActionFeedbackMessage;
            return;
        }

        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(SystemDataDirectory);
        }

        IsDocsActionFeedbackError = false;
        DocsActionFeedbackMessage = "データフォルダのパスをコピーしました。";
        OperationFeedback = DocsActionFeedbackMessage;
    }

    /// <summary>
    /// [TryValidateLocalFolderPath] エクスプローラーで開くローカルフォルダパスに不正な制御文字・トラバーサルがなく実在するかを検証します。
    /// </summary>
    /// <param name="rawPath">検証対象のフォルダパス。</param>
    /// <param name="directoryExists">存在確認デリゲート。</param>
    /// <param name="fullPath">正規化済みの絶対パス。</param>
    /// <param name="errorMessage">不正時の日本語エラーメッセージ。</param>
    /// <returns>安全かつ実在するフォルダパスの場合は <see langword="true"/>。</returns>
    public static bool TryValidateLocalFolderPath(
        string? rawPath,
        Func<string, bool> directoryExists,
        out string fullPath,
        out string errorMessage)
    {
        fullPath = string.Empty;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPath) || rawPath.Trim() == "-")
        {
            errorMessage = "データフォルダのパスが取得できていません。";
            return false;
        }

        string trimmed = rawPath.Trim();
        if (trimmed.Any(char.IsControl)
            || trimmed.Contains("..", StringComparison.Ordinal)
            || !Path.IsPathFullyQualified(trimmed))
        {
            errorMessage = "データフォルダのパス形式が不正なため起動を中止しました。";
            return false;
        }

        string normalized;
        try
        {
            normalized = Path.GetFullPath(trimmed);
        }
        catch (Exception)
        {
            errorMessage = "データフォルダのパスを正規化できませんでした。";
            return false;
        }

        if (!directoryExists(normalized))
        {
            errorMessage = $"指定されたデータフォルダが存在しません: {normalized}";
            return false;
        }

        fullPath = normalized;
        return true;
    }

    /// <summary>
    /// [IsAllowedOnlineDocsUrl] オンラインマニュアル URL が許可された HTTPS ホストかを検証します。
    /// </summary>
    /// <param name="url">検証対象 URL。</param>
    /// <returns>許可された URL の場合は <c>true</c>。</returns>
    private static bool IsAllowedOnlineDocsUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
           && uri.Scheme == Uri.UriSchemeHttps
           && string.Equals(uri.Host, "momo-i.github.io", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// [OpenUrlSafely] テスト用フックまたは OS 既定ブラウザで指定 URL を開きます。
    /// </summary>
    /// <param name="url">開く URL。</param>
    private void OpenUrlSafely(string url)
    {
        if (OpenExternalUrl is not null)
        {
            OpenExternalUrl(url);
            return;
        }

        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    /// <summary>
    /// [ResolveDesktopAppVersion] Desktop アセンブリのバージョン文字列を解決します。
    /// </summary>
    private static string ResolveDesktopAppVersion()
        => AppVersionInfo.Resolve(typeof(MainWindowViewModel).Assembly);

}
