// ============================================================================
// ファイル名 : MainWindowViewModel.Maintenance.cs
// 機能概要   : メンテナンスモードおよび安全なサーバー停止のグローバルバナー・SCR-010 パネル制御
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-20
// ============================================================================

using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

public sealed partial class MainWindowViewModel
{
    private DesktopMaintenanceStatus? _lastMaintenanceStatus;
    private CancellationTokenSource? _restartPollingCts;

    /// <summary>再起動完了確認ポーリング間隔（テストから短縮可能）。</summary>
    public TimeSpan RestartPollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>再起動完了確認ポーリングのタイムアウト時間（テストから短縮可能）。</summary>
    public TimeSpan RestartPollTimeout { get; set; } = TimeSpan.FromSeconds(120);

    [ObservableProperty] private bool _isGlobalMaintenanceBannerVisible;
    [ObservableProperty] private string _globalMaintenanceBannerText = string.Empty;
    [ObservableProperty] private string _globalMaintenanceBannerBackground = "#78350F";
    [ObservableProperty] private string _globalMaintenanceBannerBorder = "#F59E0B";
    [ObservableProperty] private string _globalMaintenanceBannerForeground = "#FDE68A";

    [ObservableProperty] private string _maintenanceStateBadgeText = "通常稼働";
    [ObservableProperty] private string _maintenanceStateBadgeBackground = "#064E3B";
    [ObservableProperty] private string _maintenanceStateBadgeForeground = "#86EFAC";
    [ObservableProperty] private string _maintenanceActiveSessionsText = "0";
    [ObservableProperty] private string _maintenanceActiveTransfersText = "0";
    [ObservableProperty] private string _maintenanceSafeShutdownText = "通常稼働中";
    [ObservableProperty] private string _maintenanceSafeShutdownForeground = "#CBD5E1";
    [ObservableProperty] private string _maintenanceEnteredAtDisplay = "-";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEnableMaintenanceButton))]
    [NotifyPropertyChangedFor(nameof(CanDisableMaintenanceButton))]
    private bool _isMaintenanceModeActive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEnableMaintenanceButton))]
    [NotifyPropertyChangedFor(nameof(CanDisableMaintenanceButton))]
    [NotifyPropertyChangedFor(nameof(CanExecuteGracefulShutdown))]
    [NotifyPropertyChangedFor(nameof(CanExecuteGracefulRestart))]
    private bool _isMaintenanceShuttingDown;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEnableMaintenanceButton))]
    [NotifyPropertyChangedFor(nameof(CanDisableMaintenanceButton))]
    [NotifyPropertyChangedFor(nameof(CanExecuteGracefulShutdown))]
    [NotifyPropertyChangedFor(nameof(CanExecuteGracefulRestart))]
    private bool _isMaintenanceRestarting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEnableMaintenanceButton))]
    [NotifyPropertyChangedFor(nameof(CanDisableMaintenanceButton))]
    [NotifyPropertyChangedFor(nameof(CanExecuteGracefulShutdown))]
    [NotifyPropertyChangedFor(nameof(CanExecuteGracefulRestart))]
    private bool _isServerRestartWaiting;

    [ObservableProperty] private bool _isServerRestartTimedOut;
    [ObservableProperty] private string _serverRestartWaitingTitle = "サーバーを再起動しています...";
    [ObservableProperty] private string _serverRestartWaitingMessage = "進行中の転送完了と再起動の完了を待機しています(自動復帰します)";
    [ObservableProperty] private string _serverRestartElapsedText = "経過時間: 0 秒";
    [ObservableProperty] private bool _isMaintenanceRestartConfirmVisible;
    [ObservableProperty] private bool _isModulesRestartConfirmVisible;

    /// <summary>「メンテナンスモードを有効にする」ボタンを表示可能かどうかを取得します。</summary>
    public bool CanEnableMaintenanceButton => !IsMaintenanceModeActive && !IsMaintenanceShuttingDown && !IsMaintenanceRestarting && !IsServerRestartWaiting;

    /// <summary>「メンテナンスモードを解除する」ボタンを表示可能かどうかを取得します。</summary>
    public bool CanDisableMaintenanceButton => IsMaintenanceModeActive && !IsMaintenanceShuttingDown && !IsMaintenanceRestarting && !IsServerRestartWaiting;

    /// <summary>「サーバーを安全に停止」ボタンが押下可能かどうかを取得します。</summary>
    public bool CanExecuteGracefulShutdown => !IsMaintenanceShuttingDown && !IsMaintenanceRestarting && !IsServerRestartWaiting;

    /// <summary>「サーバーを安全に再起動」ボタンが押下可能かどうかを取得します。</summary>
    public bool CanExecuteGracefulRestart => CanAdminister && !IsMaintenanceShuttingDown && !IsMaintenanceRestarting && !IsServerRestartWaiting;

    [ObservableProperty] private string _maintenanceReasonInput = string.Empty;
    [ObservableProperty] private int _maintenanceShutdownTimeoutSeconds = 60;
    [ObservableProperty] private bool _isMaintenanceEnableConfirmVisible;
    [ObservableProperty] private bool _isMaintenanceShutdownConfirmVisible;
    [ObservableProperty] private bool _isServerShutdownNoticeVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMaintenanceError))]
    private string _maintenanceErrorMessage = string.Empty;
    public bool HasMaintenanceError => !string.IsNullOrWhiteSpace(MaintenanceErrorMessage);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMaintenanceFeedback))]
    private string _maintenanceFeedbackMessage = string.Empty;
    public bool HasMaintenanceFeedback => !string.IsNullOrWhiteSpace(MaintenanceFeedbackMessage);

    /// <summary>
    /// [LoadMaintenanceStatusAsync] サーバーのメンテナンス状態・接続中セッション数・進行中転送数を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task LoadMaintenanceStatusAsync(CancellationToken ct = default) =>
        RunSafeAsync(() => LoadMaintenanceStatusInternalAsync(ct));

    /// <summary>
    /// [RequestEnableMaintenanceMode] メンテナンスモード有効化の確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestEnableMaintenanceMode()
    {
        MaintenanceErrorMessage = string.Empty;
        MaintenanceFeedbackMessage = string.Empty;
        IsMaintenanceShutdownConfirmVisible = false;
        IsMaintenanceEnableConfirmVisible = true;
    }

    /// <summary>
    /// [CancelEnableMaintenanceMode] メンテナンスモード有効化の確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelEnableMaintenanceMode() => IsMaintenanceEnableConfirmVisible = false;

    /// <summary>
    /// [ConfirmEnableMaintenanceModeAsync] メンテナンスモードを有効化し状態を即時反映します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task ConfirmEnableMaintenanceModeAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        MaintenanceErrorMessage = string.Empty;
        MaintenanceFeedbackMessage = string.Empty;
        IsMaintenanceEnableConfirmVisible = false;

        string? reason = string.IsNullOrWhiteSpace(MaintenanceReasonInput) ? null : MaintenanceReasonInput.Trim();
        DesktopMaintenanceStatus? res = await _apiClient.SetMaintenanceModeAsync(enabled: true, reason, ct);
        if (res is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "メンテナンスモードの有効化に失敗しました。"];
            MaintenanceErrorMessage = FormatBulletLines(apiErrors);
            return;
        }

        ApplyMaintenanceStatusToUi(res);
        string msg = res.Message ?? "メンテナンスモードを有効にしました。";
        MaintenanceFeedbackMessage = msg;
        OperationFeedback = msg;
    });

    /// <summary>
    /// [DisableMaintenanceModeAsync] メンテナンスモードを解除し通常稼働へ戻します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task DisableMaintenanceModeAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        MaintenanceErrorMessage = string.Empty;
        MaintenanceFeedbackMessage = string.Empty;

        DesktopMaintenanceStatus? res = await _apiClient.SetMaintenanceModeAsync(enabled: false, reason: null, ct);
        if (res is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "メンテナンスモードの解除に失敗しました。"];
            MaintenanceErrorMessage = FormatBulletLines(apiErrors);
            return;
        }

        ApplyMaintenanceStatusToUi(res);
        string msg = res.Message ?? "メンテナンスモードを解除しました。";
        MaintenanceFeedbackMessage = msg;
        OperationFeedback = msg;
    });

    /// <summary>
    /// [RequestGracefulShutdown] 安全なサーバー停止の確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestGracefulShutdown()
    {
        MaintenanceErrorMessage = string.Empty;
        MaintenanceFeedbackMessage = string.Empty;
        IsMaintenanceEnableConfirmVisible = false;
        IsMaintenanceRestartConfirmVisible = false;

        if (MaintenanceShutdownTimeoutSeconds is < 0 or > 600)
        {
            MaintenanceErrorMessage = FormatBulletLines(["最大待機時間は 0〜600 秒の範囲で入力してください。"]);
            return;
        }

        IsMaintenanceShutdownConfirmVisible = true;
    }

    /// <summary>
    /// [CancelGracefulShutdown] 安全なサーバー停止の確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelGracefulShutdown() => IsMaintenanceShutdownConfirmVisible = false;

    /// <summary>
    /// [RequestGracefulRestart] 安全なサーバー再起動の確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestGracefulRestart()
    {
        MaintenanceErrorMessage = string.Empty;
        MaintenanceFeedbackMessage = string.Empty;
        IsMaintenanceEnableConfirmVisible = false;
        IsMaintenanceShutdownConfirmVisible = false;

        if (!CanAdminister)
        {
            return;
        }

        if (MaintenanceShutdownTimeoutSeconds is < 0 or > 600)
        {
            MaintenanceErrorMessage = FormatBulletLines(["最大待機時間は 0〜600 秒の範囲で入力してください。"]);
            return;
        }

        IsMaintenanceRestartConfirmVisible = true;
    }

    /// <summary>
    /// [CancelGracefulRestart] 安全なサーバー再起動の確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelGracefulRestart() => IsMaintenanceRestartConfirmVisible = false;

    /// <summary>
    /// [ConfirmGracefulRestartAsync] メンテナンス画面からサーバー再起動 API を実行し自動復帰ポーリングを開始します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmGracefulRestartAsync(CancellationToken ct = default)
    {
        IsMaintenanceRestartConfirmVisible = false;
        string? reason = string.IsNullOrWhiteSpace(MaintenanceReasonInput) ? null : MaintenanceReasonInput.Trim();
        return ExecuteServerRestartAndPollAsync(
            MaintenanceShutdownTimeoutSeconds,
            reason,
            fromModulesScreen: false,
            ct);
    }

    /// <summary>
    /// [RequestModulesRestartNow] モジュール管理バナーの再起動確認パネルを表示します。
    /// </summary>
    [RelayCommand]
    public void RequestModulesRestartNow()
    {
        ModulesErrorMessage = string.Empty;
        if (!CanAdminister)
        {
            return;
        }

        IsModulesRestartConfirmVisible = true;
    }

    /// <summary>
    /// [CancelModulesRestartNow] モジュール管理バナーの再起動確認パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelModulesRestartNow() => IsModulesRestartConfirmVisible = false;

    /// <summary>
    /// [ConfirmModulesRestartNowAsync] モジュール管理画面からサーバー再起動 API を実行し自動復帰ポーリングを開始します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmModulesRestartNowAsync(CancellationToken ct = default)
    {
        IsModulesRestartConfirmVisible = false;
        return ExecuteServerRestartAndPollAsync(
            maxWaitSeconds: 60,
            reason: "モジュール設定変更の反映",
            fromModulesScreen: true,
            ct);
    }

    /// <summary>
    /// [DismissServerRestartWait] 再起動タイムアウト時の待機パネルを閉じます。
    /// </summary>
    [RelayCommand]
    public void DismissServerRestartWait()
    {
        CancelRestartPolling();
        IsServerRestartWaiting = false;
        IsServerRestartTimedOut = false;
    }

    /// <summary>
    /// [ExecuteServerRestartAndPollAsync] 再起動 API 呼び出しと BootId 変化検知による自動復帰ポーリングの共通実行処理です。
    /// </summary>
    public async Task ExecuteServerRestartAndPollAsync(
        int maxWaitSeconds,
        string? reason,
        bool fromModulesScreen,
        CancellationToken ct = default)
    {
        if (!CanAdminister || IsServerRestartWaiting || IsMaintenanceShuttingDown || IsMaintenanceRestarting)
        {
            return;
        }

        if (fromModulesScreen)
        {
            ModulesErrorMessage = string.Empty;
            ModulesFeedbackMessage = string.Empty;
        }
        else
        {
            MaintenanceErrorMessage = string.Empty;
            MaintenanceFeedbackMessage = string.Empty;
        }

        string? preRestartBootId = _lastMaintenanceStatus?.BootId;
        if (string.IsNullOrWhiteSpace(preRestartBootId))
        {
            DesktopMaintenanceStatus? pre = await _apiClient.GetMaintenanceStatusAsync(ct);
            if (!string.IsNullOrWhiteSpace(pre?.BootId))
            {
                preRestartBootId = pre.BootId;
            }
        }

        DesktopSystemRestartResult? startRes = await _apiClient.RestartServerAsync(maxWaitSeconds, reason, ct);
        if (startRes is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "安全なサーバー再起動の開始に失敗しました。"];
            string formatted = FormatBulletLines(apiErrors);
            if (fromModulesScreen)
            {
                ModulesErrorMessage = formatted;
            }
            else
            {
                MaintenanceErrorMessage = formatted;
            }
            return;
        }

        if (!string.IsNullOrWhiteSpace(startRes.BootId))
        {
            preRestartBootId = startRes.BootId;
        }

        ApplyMaintenanceStatusToUi(startRes.Status);
        IsServerRestartTimedOut = false;
        ServerRestartWaitingTitle = "サーバーを再起動しています...";
        ServerRestartWaitingMessage = "進行中の転送完了と再起動の完了を待機しています(自動復帰します)";
        ServerRestartElapsedText = "経過時間: 0 秒";
        IsServerRestartWaiting = true;

        CancelRestartPolling();
        var pollCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _restartPollingCts = pollCts;
        var stopwatch = Stopwatch.StartNew();
        bool sawDisconnect = false;

        try
        {
            while (!pollCts.Token.IsCancellationRequested)
            {
                if (stopwatch.Elapsed >= RestartPollTimeout)
                {
                    IsServerRestartTimedOut = true;
                    IsMaintenanceRestarting = false;
                    ServerRestartWaitingTitle = "再起動確認タイムアウト";
                    ServerRestartWaitingMessage = "再起動の完了確認がタイムアウトしました。手動で再読み込みして稼働状況を確認してください。";
                    return;
                }

                await Task.Delay(RestartPollInterval, pollCts.Token);
                ServerRestartElapsedText = $"経過時間: {(int)stopwatch.Elapsed.TotalSeconds} 秒";

                DesktopRestartPollResult poll = await _apiClient.PollMaintenanceStatusForRestartAsync(pollCts.Token);
                if (poll.StatusCode == 401)
                {
                    IsServerRestartWaiting = false;
                    IsServerRestartTimedOut = false;
                    IsMaintenanceRestarting = false;
                    HandleSessionExpired("サーバーの再起動が完了しました。再度ログインしてください。");
                    return;
                }

                if (poll.Status is not null)
                {
                    string? newBootId = poll.Status.BootId;
                    bool bootChanged = !string.IsNullOrWhiteSpace(preRestartBootId)
                        && !string.IsNullOrWhiteSpace(newBootId)
                        && !string.Equals(newBootId, preRestartBootId, StringComparison.Ordinal);
                    bool recoveredAfterDisconnect = sawDisconnect && !poll.Status.IsRestarting && !poll.Status.IsShuttingDown;

                    if (bootChanged || recoveredAfterDisconnect)
                    {
                        IsServerRestartWaiting = false;
                        IsServerRestartTimedOut = false;
                        ApplyMaintenanceStatusToUi(poll.Status);

                        const string doneMsg = "サーバーの再起動が完了しました。";
                        MaintenanceFeedbackMessage = doneMsg;
                        OperationFeedback = doneMsg;
                        await LoadModulesInternalAsync(manualRefresh: false, feedbackMessage: doneMsg, ct: ct);
                        await LoadMaintenanceStatusInternalAsync(ct);
                        return;
                    }
                }
                else if (poll.NetworkError || poll.StatusCode is 0 or 408 or 502 or 503)
                {
                    sawDisconnect = true;
                }
            }
        }
        catch (OperationCanceledException) when (pollCts.IsCancellationRequested)
        {
            // Cancelled on logout or explicit dismissal
        }
        finally
        {
            if (ReferenceEquals(_restartPollingCts, pollCts))
            {
                _restartPollingCts = null;
            }
            pollCts.Dispose();
        }
    }

    private void CancelRestartPolling()
    {
        CancellationTokenSource? cts = _restartPollingCts;
        _restartPollingCts = null;
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already disposed
            }
        }
    }

    /// <summary>
    /// [ConfirmGracefulShutdownAsync] サーバー停止 API を実行し、終了に伴う切断案内バナーを表示します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    [RelayCommand]
    public Task ConfirmGracefulShutdownAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        MaintenanceErrorMessage = string.Empty;
        MaintenanceFeedbackMessage = string.Empty;
        IsMaintenanceShutdownConfirmVisible = false;

        string? reason = string.IsNullOrWhiteSpace(MaintenanceReasonInput) ? null : MaintenanceReasonInput.Trim();
        DesktopSystemShutdownResult? res = await _apiClient.RequestGracefulShutdownAsync(
            MaintenanceShutdownTimeoutSeconds,
            reason,
            ct);
        if (res is null)
        {
            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [_apiClient.LastErrorMessage ?? "安全なサーバー停止の開始に失敗しました。"];
            MaintenanceErrorMessage = FormatBulletLines(apiErrors);
            return;
        }

        ApplyMaintenanceStatusToUi(res.Status);
        IsServerShutdownNoticeVisible = true;
        const string shutdownFeedback = "安全なサーバー停止を開始しました。進行中の転送完了後、サーバーを終了します。";
        MaintenanceFeedbackMessage = shutdownFeedback;
        OperationFeedback = shutdownFeedback;
    });

    private async Task LoadMaintenanceStatusInternalAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated || !CanAdminister)
        {
            return;
        }

        DesktopMaintenanceStatus? status = await _apiClient.GetMaintenanceStatusAsync(ct);
        if (status is null)
        {
            return;
        }

        await InvokeOnUiThreadAsync(() => ApplyMaintenanceStatusToUi(status));
    }

    private void ApplyHealthMaintenanceBanner(DesktopSystemHealth health)
    {
        UpdateGlobalMaintenanceBanner(health.IsMaintenanceMode, health.MaintenanceReason, health.IsShuttingDown, _lastMaintenanceStatus?.IsRestarting == true);
    }

    private void UpdateGlobalMaintenanceBanner(bool isMaintenance, string? reason, bool isShuttingDown, bool isRestarting = false)
    {
        if (!IsAuthenticated || (!isMaintenance && !isShuttingDown && !isRestarting))
        {
            IsGlobalMaintenanceBannerVisible = false;
            GlobalMaintenanceBannerText = string.Empty;
            return;
        }

        if (isRestarting)
        {
            GlobalMaintenanceBannerBackground = "#78350F";
            GlobalMaintenanceBannerBorder = "#F59E0B";
            GlobalMaintenanceBannerForeground = "#FDE68A";
            GlobalMaintenanceBannerText = string.IsNullOrWhiteSpace(reason)
                ? "サーバー再起動処理中: 進行中の FTP 転送完了後に構成を再読み込みして再起動します。"
                : $"サーバー再起動処理中: 進行中の FTP 転送完了後に再起動します(理由: {reason})";
        }
        else if (isShuttingDown)
        {
            GlobalMaintenanceBannerBackground = "#450A0A";
            GlobalMaintenanceBannerBorder = "#EF4444";
            GlobalMaintenanceBannerForeground = "#FECACA";
            GlobalMaintenanceBannerText = string.IsNullOrWhiteSpace(reason)
                ? "サーバー停止処理中: 進行中の FTP 転送完了後にサーバーを終了します。"
                : $"サーバー停止処理中: 進行中の FTP 転送完了後に終了します(理由: {reason})";
        }
        else
        {
            GlobalMaintenanceBannerBackground = "#78350F";
            GlobalMaintenanceBannerBorder = "#F59E0B";
            GlobalMaintenanceBannerForeground = "#FDE68A";
            GlobalMaintenanceBannerText = string.IsNullOrWhiteSpace(reason)
                ? "メンテナンスモード稼働中: 新規 FTP 接続を停止しています。"
                : $"メンテナンスモード稼働中: 新規 FTP 接続を停止しています(理由: {reason})";
        }

        IsGlobalMaintenanceBannerVisible = true;
    }

    private void ApplyMaintenanceStatusToUi(DesktopMaintenanceStatus status)
    {
        _lastMaintenanceStatus = status;
        IsMaintenanceModeActive = status.IsMaintenanceMode;
        IsMaintenanceShuttingDown = status.IsShuttingDown;
        IsMaintenanceRestarting = status.IsRestarting;
        if (status.IsShuttingDown)
        {
            IsServerShutdownNoticeVisible = true;
        }

        UpdateGlobalMaintenanceBanner(status.IsMaintenanceMode, status.Reason, status.IsShuttingDown, status.IsRestarting);

        if (status.IsRestarting)
        {
            MaintenanceStateBadgeText = "再起動処理中";
            MaintenanceStateBadgeBackground = "#78350F";
            MaintenanceStateBadgeForeground = "#FDE68A";
        }
        else if (status.IsShuttingDown)
        {
            MaintenanceStateBadgeText = "停止処理中";
            MaintenanceStateBadgeBackground = "#450A0A";
            MaintenanceStateBadgeForeground = "#FECACA";
        }
        else if (status.IsMaintenanceMode)
        {
            MaintenanceStateBadgeText = "メンテナンス中";
            MaintenanceStateBadgeBackground = "#78350F";
            MaintenanceStateBadgeForeground = "#FDE68A";
        }
        else
        {
            MaintenanceStateBadgeText = "通常稼働";
            MaintenanceStateBadgeBackground = "#064E3B";
            MaintenanceStateBadgeForeground = "#86EFAC";
        }

        MaintenanceActiveSessionsText = status.ActiveSessionCount.ToString();
        MaintenanceActiveTransfersText = status.ActiveTransferCount.ToString();
        if (status.IsRestarting)
        {
            MaintenanceSafeShutdownText = "サーバー再起動処理中";
            MaintenanceSafeShutdownForeground = "#FDE68A";
        }
        else if (status.IsShuttingDown)
        {
            MaintenanceSafeShutdownText = "サーバー停止処理中";
            MaintenanceSafeShutdownForeground = "#FECACA";
        }
        else if (status.CanShutdownSafely)
        {
            MaintenanceSafeShutdownText = "安全に停止可能";
            MaintenanceSafeShutdownForeground = "#86EFAC";
        }
        else if (status.ActiveTransferCount > 0)
        {
            MaintenanceSafeShutdownText = "転送完了待ち";
            MaintenanceSafeShutdownForeground = "#FDE68A";
        }
        else
        {
            MaintenanceSafeShutdownText = "通常稼働中";
            MaintenanceSafeShutdownForeground = "#CBD5E1";
        }

        RefreshMaintenanceTimestampDisplay();
    }

    private void RefreshMaintenanceTimestampDisplay()
    {
        if (_lastMaintenanceStatus?.EnteredAtUtc is { } entered)
        {
            MaintenanceEnteredAtDisplay = FormatUiDateTime(entered, "yyyy/MM/dd HH:mm:ss");
        }
        else
        {
            MaintenanceEnteredAtDisplay = "-";
        }
    }

    private void ResetMaintenanceUiOnLogout()
    {
        CancelRestartPolling();
        _lastMaintenanceStatus = null;
        IsGlobalMaintenanceBannerVisible = false;
        GlobalMaintenanceBannerText = string.Empty;
        IsMaintenanceModeActive = false;
        IsMaintenanceShuttingDown = false;
        IsMaintenanceRestarting = false;
        IsServerRestartWaiting = false;
        IsServerRestartTimedOut = false;
        IsMaintenanceEnableConfirmVisible = false;
        IsMaintenanceRestartConfirmVisible = false;
        IsMaintenanceShutdownConfirmVisible = false;
        IsModulesRestartConfirmVisible = false;
        IsServerShutdownNoticeVisible = false;
        MaintenanceErrorMessage = string.Empty;
        MaintenanceFeedbackMessage = string.Empty;
        MaintenanceEnteredAtDisplay = "-";
    }
}

