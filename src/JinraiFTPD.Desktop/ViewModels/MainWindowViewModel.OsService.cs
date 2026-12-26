// ============================================================================
// ファイル名 : MainWindowViewModel.OsService.cs
// 機能概要   : Desktop ダッシュボードの「OS サービス管理」パネル状態・コマンドおよび昇格操作制御
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-26
// ============================================================================

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

public sealed partial class MainWindowViewModel
{
    private IOsServiceElevatedRunner _osServiceElevatedRunner = new ProcessOsServiceElevatedRunner();
    private string? _pendingOsServiceAction;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OsHostingModeDisplay))]
    [NotifyPropertyChangedFor(nameof(IsOsServiceConsoleGuideVisible))]
    [NotifyPropertyChangedFor(nameof(CanInstallOsService))]
    [NotifyPropertyChangedFor(nameof(CanUninstallOsService))]
    [NotifyPropertyChangedFor(nameof(CanStartOsService))]
    [NotifyPropertyChangedFor(nameof(CanStopOsService))]
    private string _osHostingMode = "Console";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OsServiceRegisteredDisplay))]
    [NotifyPropertyChangedFor(nameof(IsOsServiceConsoleGuideVisible))]
    [NotifyPropertyChangedFor(nameof(CanInstallOsService))]
    [NotifyPropertyChangedFor(nameof(CanUninstallOsService))]
    [NotifyPropertyChangedFor(nameof(CanStartOsService))]
    [NotifyPropertyChangedFor(nameof(CanStopOsService))]
    private bool _isOsServiceInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OsServiceRegisteredDisplay))]
    [NotifyPropertyChangedFor(nameof(IsWindowsServerHost))]
    [NotifyPropertyChangedFor(nameof(OsServiceInstallCommandDisplay))]
    [NotifyPropertyChangedFor(nameof(OsServiceConsoleGuideDesc))]
    [NotifyPropertyChangedFor(nameof(OsServiceRemoteGuideText))]
    private string _osServiceName = "JinraiFTPD";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWindowsServerHost))]
    [NotifyPropertyChangedFor(nameof(OsServiceInstallCommandDisplay))]
    [NotifyPropertyChangedFor(nameof(OsServiceConsoleGuideDesc))]
    [NotifyPropertyChangedFor(nameof(OsServiceRemoteGuideText))]
    private string _osPlatform = OperatingSystem.IsWindows() ? "Windows" : (OperatingSystem.IsLinux() ? "Linux" : "Unknown");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OsServiceInstallCommandDisplay))]
    [NotifyPropertyChangedFor(nameof(OsServiceRemoteGuideText))]
    private string _osServiceInstallCommand = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanInstallOsService))]
    [NotifyPropertyChangedFor(nameof(CanUninstallOsService))]
    [NotifyPropertyChangedFor(nameof(CanStartOsService))]
    [NotifyPropertyChangedFor(nameof(CanStopOsService))]
    private bool _isOsServiceBusy;

    [ObservableProperty]
    private bool _isOsServiceConfirmVisible;

    [ObservableProperty]
    private string _osServiceConfirmMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOsServiceFeedback))]
    private string _osServiceFeedbackMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOsServiceError))]
    private string _osServiceErrorMessage = string.Empty;

    /// <summary>現在接続先がローカルホスト（localhost / 127.0.0.1 / ::1）かどうか。</summary>
    public bool IsLocalServerConnection => IsLocalhostServerUrl(ConnectedServerUrl);

    /// <summary>現在接続先がリモートサーバーかどうか。</summary>
    public bool IsRemoteServerConnection => !IsLocalServerConnection;

    /// <summary>現在の動作モード表示ラベル。</summary>
    public string OsHostingModeDisplay => OsHostingMode switch
    {
        "WindowsService" => "Windows サービス稼働中",
        "Systemd" => "systemd 稼働中",
        _ => "コンソール起動中",
    };

    /// <summary>OS サービス登録状態の表示テキスト。</summary>
    public string OsServiceRegisteredDisplay =>
        IsOsServiceInstalled ? $"登録済み({OsServiceName})" : "未登録";

    /// <summary>接続先サーバーが Windows OS で稼働しているかどうかを返します。</summary>
    public bool IsWindowsServerHost =>
        string.Equals(OsPlatform, "Windows", StringComparison.OrdinalIgnoreCase)
        || (string.Equals(OsPlatform, "Unknown", StringComparison.OrdinalIgnoreCase)
            && string.Equals(OsServiceName, "JinraiFTPD", StringComparison.Ordinal));

    /// <summary>コンソール起動中にサービス未登録の案内カードを表示するかどうかを返します。</summary>
    public bool IsOsServiceConsoleGuideVisible => OsHostingMode == "Console" && !IsOsServiceInstalled;

    /// <summary>対象サーバーの OS に応じたサービス登録推奨コマンドを返します。</summary>
    public string OsServiceInstallCommandDisplay =>
        !string.IsNullOrWhiteSpace(OsServiceInstallCommand)
            ? OsServiceInstallCommand
            : (IsWindowsServerHost
                ? @".\JinraiFTPD.Host.exe service install"
                : "sudo /opt/jinraiftpd/JinraiFTPD.Host service install");

    /// <summary>コンソール起動中のサービス登録案内テキスト(OS 別)を返します。</summary>
    public string OsServiceConsoleGuideDesc => IsWindowsServerHost
        ? "常駐運用を行う場合は、下の「サービスとして登録」ボタン、または管理者権限の PowerShell・コマンドプロンプトから以下のコマンドを実行してください。"
        : "常駐運用を行う場合は、下の「サービスとして登録」ボタン、または管理者権限のターミナルから以下のコマンドを実行してください。";

    /// <summary>リモート接続時の OS サービス登録案内テキスト(OS 別)を返します。</summary>
    public string OsServiceRemoteGuideText => IsWindowsServerHost
        ? $"リモートサーバーへ接続中のため、Desktop UI からの OS サービス登録・制御ボタンは無効化されています。対象サーバーの管理者権限 PowerShell またはコマンドプロンプトで {OsServiceInstallCommandDisplay} を実行してください。"
        : $"リモートサーバーへ接続中のため、Desktop UI からの OS サービス登録・制御ボタンは無効化されています。対象サーバーのターミナルで {OsServiceInstallCommandDisplay} を実行してください。";

    /// <summary>成功メッセージが表示可能かどうか。</summary>
    public bool HasOsServiceFeedback => !string.IsNullOrWhiteSpace(OsServiceFeedbackMessage);

    /// <summary>エラーメッセージが表示可能かどうか。</summary>
    public bool HasOsServiceError => !string.IsNullOrWhiteSpace(OsServiceErrorMessage);

    /// <summary>「サービスとして登録」ボタンを有効にするか。</summary>
    public bool CanInstallOsService =>
        IsLocalServerConnection && CanAdminister && !IsOsServiceBusy && !IsOsServiceInstalled;

    /// <summary>「サービス登録を解除」ボタンを有効にするか。</summary>
    public bool CanUninstallOsService =>
        IsLocalServerConnection && CanAdminister && !IsOsServiceBusy && IsOsServiceInstalled;

    /// <summary>「サービス開始」ボタンを有効にするか。</summary>
    public bool CanStartOsService =>
        IsLocalServerConnection && CanAdminister && !IsOsServiceBusy && IsOsServiceInstalled
        && OsHostingMode == "Console";

    /// <summary>「サービス停止」ボタンを有効にするか。</summary>
    public bool CanStopOsService =>
        IsLocalServerConnection && CanAdminister && !IsOsServiceBusy && IsOsServiceInstalled
        && OsHostingMode is "WindowsService" or "Systemd";

    /// <summary>
    /// [SetOsServiceElevatedRunnerForTests] 単体テスト向けに OS サービス昇格コマンドランナーを差し替えます。
    /// </summary>
    /// <param name="runner">差し替えるランナー。</param>
    public void SetOsServiceElevatedRunnerForTests(IOsServiceElevatedRunner runner)
    {
        _osServiceElevatedRunner = runner;
    }

    partial void OnConnectedServerUrlChanged(string value)
    {
        NotifyOsServiceCapabilityProperties();
    }

    partial void OnCurrentRoleChanged(string value)
    {
        NotifyOsServiceCapabilityProperties();
        RefreshModuleEditPermissions();
    }

    /// <summary>
    /// [RefreshOsServiceStatusCommand] OS サービス動作モード・登録状態を管理 API から再取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表す Task。</returns>
    [RelayCommand]
    public Task RefreshOsServiceStatusAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        await LoadOsServiceStatusInternalAsync(ct);
    });

    /// <summary>
    /// [RequestOsServiceActionCommand] 登録・解除・開始・停止ボタン押下時に確認ダイアログボックスを表示します。
    /// </summary>
    /// <param name="action">操作種別（install / uninstall / start / stop）。</param>
    [RelayCommand]
    public void RequestOsServiceAction(string? action)
    {
        OsServiceFeedbackMessage = string.Empty;
        OsServiceErrorMessage = string.Empty;
        if (!IsLocalServerConnection)
        {
            OsServiceErrorMessage = "リモート接続先の OS サービス操作は実行できません。対象サーバー上で直接 CLI コマンドを実行してください。";
            return;
        }

        if (!CanAdminister)
        {
            OsServiceErrorMessage = "OS サービス操作には SuperAdmin 権限が必要です。";
            return;
        }

        string normalized = (action ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized is not ("install" or "uninstall" or "start" or "stop"))
        {
            OsServiceErrorMessage = "不明なサービス操作が指定されました。";
            return;
        }

        _pendingOsServiceAction = normalized;
        OsServiceConfirmMessage = normalized switch
        {
            "install" => $"管理者権限へ昇格して '{OsServiceName}' を OS サービスとして登録し自動起動を有効化します。続行しますか？",
            "uninstall" => $"管理者権限へ昇格して '{OsServiceName}' サービスを停止・登録解除します。設定とデータベースは保持されます。続行しますか？",
            "start" => $"管理者権限へ昇格して '{OsServiceName}' サービスを開始します。続行しますか？",
            "stop" => $"管理者権限へ昇格して稼働中の '{OsServiceName}' サービスを停止します。接続が一時切断される場合があります。続行しますか？",
            _ => string.Empty,
        };
        IsOsServiceConfirmVisible = true;
    }

    /// <summary>
    /// [CancelOsServiceActionCommand] OS サービス操作の確認プロンプトを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelOsServiceAction()
    {
        _pendingOsServiceAction = null;
        OsServiceConfirmMessage = string.Empty;
        IsOsServiceConfirmVisible = false;
    }

    /// <summary>
    /// [ConfirmOsServiceActionCommand] 確認後に管理者権限昇格で <c>JinraiFTPD.Host service &lt;subcommand&gt;</c> を実行し、状態を更新します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表す Task。</returns>
    [RelayCommand]
    public async Task ConfirmOsServiceActionAsync(CancellationToken ct = default)
    {
        string? action = _pendingOsServiceAction;
        IsOsServiceConfirmVisible = false;
        OsServiceConfirmMessage = string.Empty;
        _pendingOsServiceAction = null;
        if (string.IsNullOrWhiteSpace(action))
        {
            return;
        }

        OsServiceFeedbackMessage = string.Empty;
        OsServiceErrorMessage = string.Empty;
        IsOsServiceBusy = true;
        try
        {
            OsServiceElevationResult result = await _osServiceElevatedRunner.RunServiceCommandAsync(action, ct);
            if (!result.Succeeded)
            {
                OsServiceErrorMessage = result.ErrorMessage ?? "OS サービス操作に失敗しました。";
                return;
            }

            try
            {
                await LoadOsServiceStatusInternalAsync(ct);
            }
            catch
            {
                // Service start/stop may momentarily restart the host endpoint
            }

            OsServiceFeedbackMessage = action switch
            {
                "install" => $"'{OsServiceName}' を OS サービスとして登録しました。",
                "uninstall" => $"'{OsServiceName}' の OS サービス登録を解除しました。",
                "start" => $"'{OsServiceName}' サービスを開始しました。",
                "stop" => $"'{OsServiceName}' サービスを停止しました。",
                _ => "OS サービス操作を完了しました。",
            };
        }
        finally
        {
            IsOsServiceBusy = false;
        }
    }

    /// <summary>
    /// [LoadOsServiceStatusInternalAsync] <c>GET /api/v1/system/status</c> から動作モードとサービス登録状態を反映します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表す Task。</returns>
    public async Task LoadOsServiceStatusInternalAsync(CancellationToken ct = default)
    {
        DesktopSystemStatus? status = await _apiClient.GetSystemStatusAsync(ct);
        if (status is null)
        {
            return;
        }

        await InvokeOnUiThreadAsync(() =>
        {
            OsHostingMode = string.IsNullOrWhiteSpace(status.HostingMode) ? "Console" : status.HostingMode;
            IsOsServiceInstalled = status.IsServiceInstalled;
            OsServiceName = string.IsNullOrWhiteSpace(status.ServiceName)
                ? (OperatingSystem.IsWindows() ? "JinraiFTPD" : "jinraiftpd")
                : status.ServiceName;
            OsPlatform = !string.IsNullOrWhiteSpace(status.OsPlatform)
                && !string.Equals(status.OsPlatform, "Unknown", StringComparison.OrdinalIgnoreCase)
                ? status.OsPlatform
                : (string.Equals(OsServiceName, "JinraiFTPD", StringComparison.Ordinal)
                    ? "Windows"
                    : (string.Equals(OsServiceName, "jinraiftpd", StringComparison.Ordinal) ? "Linux" : "Unknown"));
            OsServiceInstallCommand = (status.ServiceInstallCommand ?? string.Empty).Trim();
            NotifyOsServiceCapabilityProperties();
        });
    }

    private void NotifyOsServiceCapabilityProperties()
    {
        OnPropertyChanged(nameof(IsLocalServerConnection));
        OnPropertyChanged(nameof(IsRemoteServerConnection));
        OnPropertyChanged(nameof(OsHostingModeDisplay));
        OnPropertyChanged(nameof(OsServiceRegisteredDisplay));
        OnPropertyChanged(nameof(IsWindowsServerHost));
        OnPropertyChanged(nameof(IsOsServiceConsoleGuideVisible));
        OnPropertyChanged(nameof(OsServiceInstallCommandDisplay));
        OnPropertyChanged(nameof(OsServiceConsoleGuideDesc));
        OnPropertyChanged(nameof(OsServiceRemoteGuideText));
        OnPropertyChanged(nameof(CanInstallOsService));
        OnPropertyChanged(nameof(CanUninstallOsService));
        OnPropertyChanged(nameof(CanStartOsService));
        OnPropertyChanged(nameof(CanStopOsService));
        OnPropertyChanged(nameof(CanKickSelectedSessions));
        OnPropertyChanged(nameof(IsWindowsLocalDocsHost));
        OnPropertyChanged(nameof(ShowOpenLocalDataFolderButton));
        OnPropertyChanged(nameof(CanOpenLocalDataFolder));
    }

    private static bool IsLocalhostServerUrl(string? serverUrl)
    {
        if (string.IsNullOrWhiteSpace(serverUrl) || !Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        string host = uri.Host.Trim('[', ']');
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(host, "::1", StringComparison.Ordinal);
    }
}

