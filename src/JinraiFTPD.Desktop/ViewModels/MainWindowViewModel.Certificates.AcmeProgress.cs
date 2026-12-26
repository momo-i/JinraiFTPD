// ============================================================================
// ファイル名 : MainWindowViewModel.Certificates.AcmeProgress.cs
// 機能概要   : ACME 検証ジョブのバックグラウンド進捗ポーリング・DNS-01 待機チャレンジ制御ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================

using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// ACME 検証ジョブのバックグラウンド進捗ポーリング・DNS-01 待機チャレンジ制御ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    // ACME バックグラウンド検証進捗パネル状態
    private CancellationTokenSource? _acmeProgressPollCts;
    private string _lastAppliedAcmeProgressLogText = string.Empty;
    private string _lastAppliedAcmeProgressStatus = string.Empty;

    /// <summary>ACME 進捗パネルの自動スクロール要求時に UI 側から設定されるコールバックです。</summary>
    public Action? ScrollAcmeProgressLogsToEnd { get; set; }

    /// <summary>ACME 検証進捗ポーリング間隔（規定: 1500ms、単体テストで短縮可能）。</summary>
    public TimeSpan AcmeProgressPollInterval { get; set; } = TimeSpan.FromMilliseconds(1500);

    [ObservableProperty] private bool _hasAcmeProgress;
    [ObservableProperty] private Guid? _selectedProgressCertificateId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAcmeProgressClearButton))]
    private bool _hasAcmeProgressEmptyMessage;

    [ObservableProperty] private string _acmeProgressEmptyMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAcmeProgressRunning))]
    [NotifyPropertyChangedFor(nameof(IsAcmeProgressSucceeded))]
    [NotifyPropertyChangedFor(nameof(IsAcmeProgressTerminal))]
    [NotifyPropertyChangedFor(nameof(ShowAcmeProgressClearButton))]
    [NotifyPropertyChangedFor(nameof(CanClearAcmeProgress))]
    [NotifyPropertyChangedFor(nameof(AcmeProgressClearButtonText))]
    [NotifyPropertyChangedFor(nameof(AcmeProgressClearButtonBackground))]
    [NotifyPropertyChangedFor(nameof(CanExecutePendingDnsVerify))]
    private string _acmeProgressStatus = string.Empty;

    [ObservableProperty] private string _acmeProgressStatusLabel = string.Empty;
    [ObservableProperty] private string _acmeProgressBadgeBackground = "#78350F";
    [ObservableProperty] private string _acmeProgressBadgeForeground = "#FDE68A";
    [ObservableProperty] private string _acmeProgressTargetDomain = "-";
    [ObservableProperty] private string _acmeProgressAttemptDisplay = "#0";
    [ObservableProperty] private string _acmeProgressElapsedDisplay = "0 秒 / 180 秒";
    [ObservableProperty] private double _acmeProgressPercent;
    [ObservableProperty] private string _acmeProgressBarColor = "#38BDF8";
    [ObservableProperty] private string _acmeProgressLastAcmeStatus = "-";
    [ObservableProperty] private string _acmeProgressLogsText = string.Empty;
    [ObservableProperty] private bool _hasAcmeProgressErrorGuidance;
    [ObservableProperty] private string _acmeProgressErrorGuidance = string.Empty;

    /// <summary>現在バックグラウンド ACME 検証ジョブが Running 中かを返します。</summary>
    public bool IsAcmeProgressRunning => string.Equals(AcmeProgressStatus, "Running", StringComparison.OrdinalIgnoreCase);

    /// <summary>ACME 検証ジョブが正常完了（Succeeded）状態かを返します。</summary>
    public bool IsAcmeProgressSucceeded => string.Equals(AcmeProgressStatus, "Succeeded", StringComparison.OrdinalIgnoreCase);

    /// <summary>ACME 検証ジョブが終了状態（Succeeded / Failed / Cancelled）かを返します。</summary>
    public bool IsAcmeProgressTerminal => AcmeProgressStatus is "Succeeded" or "Failed" or "Cancelled";

    /// <summary>終了状態に応じたクリアボタンを表示するかを返します（Running 中・空ログ表示時は誤操作防止のため非表示）。</summary>
    public bool ShowAcmeProgressClearButton => CanAdminister && IsAcmeProgressTerminal && !HasAcmeProgressEmptyMessage;

    /// <summary>「進捗をクリア」ボタンを押下可能か（SuperAdmin かつ非 Running 中）を返します。</summary>
    public bool CanClearAcmeProgress => CanAdminister && !IsAcmeProgressRunning;

    /// <summary>完了状態に応じたクリアボタン文言を返します。</summary>
    public string AcmeProgressClearButtonText => IsAcmeProgressSucceeded
        ? "完了ログを閉じる(クリア)"
        : "ログをクリア";

    /// <summary>完了状態に応じたクリアボタン背景色を返します。</summary>
    public string AcmeProgressClearButtonBackground => IsAcmeProgressSucceeded ? "#0284C7" : "#DC2626";

    /// <summary>ACME 検証正常完了時のパネル上部案内文言を返します。</summary>
    public string AcmeProgressSuccessNotice => "証明書の発行が完了しました。内容を確認したら「完了ログを閉じる(クリア)」ボタンで非表示にできます。";

    [ObservableProperty] private bool _hasPendingDnsChallenges;
    [ObservableProperty] private string _pendingDnsBind9ZoneText = string.Empty;
    [ObservableProperty] private string _pendingDnsDigVerifyCommand = string.Empty;

    // ACME ウィザード ドラフト自動保存・再開・中止・再利用 EAB 状態

    /// <summary>
    /// [SubmitAcmeOrderAsync] ACME v2 無料証明書取得オーダーを送信し、結果に応じて発行反映または DNS-01 待機パネルを表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SubmitAcmeOrderAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        foreach (int step in new[] { 1, 2, 3 })
        {
            AcmeValidationResult check = ValidateCurrentAcmeWizardStep(step);
            if (!check.IsValid)
            {
                AcmeWizardStep = step;
                AcmeWizardStepError = string.Join("\n", check.Errors);
                return;
            }
        }
        AcmeWizardStepError = string.Empty;
        ClearCertErrorDetails();
        IsAcmeSubmitting = true;
        IsAcmeVerifying = true;
        AcmeBusyMessage = "ACME 検証ジョブを開始しています...";
        CertStatusFeedback = AcmeBusyMessage;
        IsCertFeedbackError = false;
        bool affectsMgmt = IsManagementUsage(AcmeUsage) && AcmeApplyImmediately;
        _pendingAcmeJobAppliesManagementTls = affectsMgmt;
        if (affectsMgmt && AcmeChallengeType != "Dns01Manual")
        {
            MarkManagementTlsSwitchPending();
        }
        bool startedBackground = false;
        try
        {
            IReadOnlyList<string> domains = TlsCertificateHelper.ParseCommaSeparatedDomains(AcmeDomainsText);
            var payload = new
            {
                name = string.IsNullOrWhiteSpace(AcmeCertName) ? null : AcmeCertName.Trim(),
                usage = AcmeUsage,
                acmeProvider = AcmeProvider,
                customDirectoryUrl = string.IsNullOrWhiteSpace(AcmeCustomDirectoryUrl) ? null : AcmeCustomDirectoryUrl.Trim(),
                email = AcmeEmail.Trim(),
                domains,
                challengeType = AcmeChallengeType,
                eabKid = string.IsNullOrWhiteSpace(AcmeEabKid) ? null : AcmeEabKid.Trim(),
                eabHmacKey = string.IsNullOrWhiteSpace(AcmeEabHmacKey) ? null : AcmeEabHmacKey.Trim(),
                autoRenewEnabled = AcmeChallengeType != "Dns01Manual" && AcmeAutoRenewEnabled,
                renewBeforeDays = Math.Clamp(AcmeRenewBeforeDays, 1, 90),
                applyImmediately = AcmeApplyImmediately,
                challengeConfig = new
                {
                    httpPort = AcmeHttpPort,
                    webrootPath = string.IsNullOrWhiteSpace(AcmeWebrootPath) ? null : AcmeWebrootPath.Trim(),
                    useReverseProxyOnly = AcmeUseReverseProxyOnly,
                    createScriptPath = string.IsNullOrWhiteSpace(AcmeHookCreateScriptPath) ? null : AcmeHookCreateScriptPath.Trim(),
                    cleanupScriptPath = string.IsNullOrWhiteSpace(AcmeHookCleanupScriptPath) ? null : AcmeHookCleanupScriptPath.Trim(),
                    hookArguments = string.IsNullOrWhiteSpace(AcmeHookArguments) ? null : AcmeHookArguments.Trim(),
                    hookChallengeType = AcmeHookChallengeType,
                },
            };

            DesktopAcmeOrderResult? res = await _apiClient.OrderAcmeCertificateAsync(payload, ct);
            if (res is null)
            {
                if (_apiClient.LastStartedAcmeProgress is { HasProgress: true } started)
                {
                    startedBackground = string.Equals(started.Status, "Running", StringComparison.OrdinalIgnoreCase);
                    if (started.CertificateId is { } startedCid)
                    {
                        SelectedProgressCertificateId = startedCid;
                        SyncCertificateRowProgressSelection();
                    }
                    ApplyAcmeVerificationProgress(started, allowCompletionReload: false);
                    if (startedBackground)
                    {
                        StartAcmeProgressPolling();
                    }
                    CertStatusFeedback = started.SummaryMessage ?? "バックグラウンドで ACME 検証を実行中です...";
                    IsCertFeedbackError = false;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                _pendingAcmeJobAppliesManagementTls = false;
                ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "ACME 証明書の取得に失敗しました。", _apiClient.LastAcmeError);
                return;
            }

            _pendingAcmeJobAppliesManagementTls = false;
            ClearCertErrorDetails();
            UpdatePendingDnsChallenges(res.Certificate.Id, res.PendingDnsChallenges);
            if (res.PendingDnsChallenges.Count > 0)
            {
                await SaveAcmeWizardDraftNowAsync(ct);
            }
            else
            {
                ResetAcmeWizardToInitialState();
            }
            CertStatusFeedback = res.Message;
            IsCertFeedbackError = false;
            OperationFeedback = res.Message;
            await LoadCertificatesCoreAsync(loadDraft: false, ct);
        }
        finally
        {
            IsAcmeSubmitting = false;
            if (!startedBackground)
            {
                IsAcmeVerifying = false;
                AcmeBusyMessage = string.Empty;
            }
        }
    });

    /// <summary>
    /// [CompleteActivePendingDnsAsync] 待機パネルで表示中の DNS-01 証明書に対して検証および発行完了を実行します。
    /// </summary>
    [RelayCommand]
    public Task CompleteActivePendingDnsAsync(CancellationToken ct = default)
        => _activePendingDnsCertId is { } certId
            ? RunSafeAsync(async () => await CompleteDns01InternalAsync(certId, ct))
            : Task.CompletedTask;

    /// <summary>
    /// [RecheckActivePendingDnsAsync] 待機パネルで表示中の DNS-01 証明書に対して CA 側の認証状況再確認を実行します。
    /// </summary>
    [RelayCommand]
    public Task RecheckActivePendingDnsAsync(CancellationToken ct = default)
        => _activePendingDnsCertId is { } certId
            ? RunSafeAsync(async () => await RecheckAcmeInternalAsync(certId, ct))
            : Task.CompletedTask;

    /// <summary>
    /// [RecheckAcmeCertificateRowAsync] 一覧行から選択された待機中証明書の認証状況再確認を実行します。
    /// </summary>
    [RelayCommand]
    public Task RecheckAcmeCertificateRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null ? Task.CompletedTask : RunSafeAsync(async () => await RecheckAcmeInternalAsync(row.Id, ct));

    /// <summary>
    /// [CompleteAcmeDns01RowAsync] 一覧行から選択された DNS-01 待機中証明書の検証・発行完了を実行します。
    /// </summary>
    [RelayCommand]
    public Task CompleteAcmeDns01RowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null ? Task.CompletedTask : RunSafeAsync(async () => await CompleteDns01InternalAsync(row.Id, ct));


    /// <summary>
    /// [SelectCertificateProgressRowAsync] 証明書一覧テーブルのラジオボタン選択時に対象証明書の検証進捗を取得・表示します。
    /// </summary>
    /// <param name="row">選択された証明書行。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SelectCertificateProgressRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null ? Task.CompletedTask : RunSafeAsync(() => SelectCertificateProgressAsync(row.Id, ct));

    /// <summary>
    /// [SelectCertificateProgressAsync] 指定された証明書 ID に対応する進捗パネルを表示し、Running 中であればライブポーリングを開始します。
    /// </summary>
    /// <param name="certificateId">選択対象の証明書 ID。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task SelectCertificateProgressAsync(Guid certificateId, CancellationToken ct = default)
    {
        PauseAcmeProgressPolling();
        SelectedProgressCertificateId = certificateId;
        SyncCertificateRowProgressSelection();
        await RefreshAcmeVerificationProgressAsync(certificateId, allowEmptyPanel: true, ct);
    }

    /// <summary>
    /// [CloseAcmeProgressPanel] サーバー上の進捗データは削除せず、進捗パネルを閉じて一覧ラジオ選択を解除します。
    /// </summary>
    [RelayCommand]
    public void CloseAcmeProgressPanel() => ResetAcmeProgressSelectionUi();

    /// <summary>
    /// [ResetAcmeProgressSelectionUi] 進捗データの削除を行わずに進捗パネル表示とラジオ選択状態を初期非表示へ戻します。
    /// </summary>
    public void ResetAcmeProgressSelectionUi()
    {
        SelectedProgressCertificateId = null;
        SyncCertificateRowProgressSelection();
        ClearLocalAcmeProgressUi();
    }

    /// <summary>
    /// [ClearAcmeVerificationProgressAsync] DELETE /api/v1/certificates/acme/verification-progress を実行し進捗ログを削除して一覧を再読込します。
    /// </summary>
    [RelayCommand]
    public Task ClearAcmeVerificationProgressAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        Guid? targetCertId = SelectedProgressCertificateId;
        bool ok = await _apiClient.ClearAcmeVerificationProgressAsync(targetCertId, ct);
        if (!ok)
        {
            CertStatusFeedback = _apiClient.LastErrorMessage ?? "検証進捗のクリアに失敗しました。";
            IsCertFeedbackError = true;
            OperationFeedback = CertStatusFeedback;
            return;
        }

        ResetAcmeProgressSelectionUi();
        ClearCertErrorDetails();
        CertStatusFeedback = string.Empty;
        IsCertFeedbackError = false;
        await LoadCertificatesCoreAsync(loadDraft: false, ct, showReloadFeedback: false, keepProgressSelection: false);
    });

    /// <summary>
    /// [CopyAcmeProgressLogsAsync] 進捗パネルに表示中の時系列診断ログをクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyAcmeProgressLogsAsync()
    {
        if (string.IsNullOrWhiteSpace(AcmeProgressLogsText)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(AcmeProgressLogsText);
        }

        OperationFeedback = "ACME 検証診断ログをクリップボードへコピーしました。";
    }

    /// <summary>
    /// [RefreshAcmeVerificationProgressAsync] サーバーから最新の ACME 検証進捗を取得してパネルを復元・更新します。
    /// </summary>
    public Task RefreshAcmeVerificationProgressAsync(CancellationToken ct = default)
        => RefreshAcmeVerificationProgressAsync(SelectedProgressCertificateId, allowEmptyPanel: false, ct);

    /// <summary>
    /// [RefreshAcmeVerificationProgressAsync] 指定された証明書 ID（省略時は直近）の ACME 検証進捗を取得してパネルを更新します。
    /// </summary>
    /// <param name="certificateId">取得対象の証明書 ID。</param>
    /// <param name="allowEmptyPanel">進捗未存在時にも「検証進捗ログはありません」パネルを表示する場合は true。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task RefreshAcmeVerificationProgressAsync(
        Guid? certificateId,
        bool allowEmptyPanel,
        CancellationToken ct = default)
    {
        if (!CanAdminister) return;
        DesktopAcmeVerificationProgress? prog = await _apiClient.GetAcmeVerificationProgressAsync(certificateId, ct);
        bool wasRunning = string.Equals(_lastAppliedAcmeProgressStatus, "Running", StringComparison.OrdinalIgnoreCase);
        ApplyAcmeVerificationProgress(
            prog,
            allowCompletionReload: wasRunning && prog is not null && !string.Equals(prog.Status, "Running", StringComparison.OrdinalIgnoreCase),
            allowEmptyPanel: allowEmptyPanel,
            requestedCertificateId: certificateId);
        if (prog is { HasProgress: true } && string.Equals(prog.Status, "Running", StringComparison.OrdinalIgnoreCase))
        {
            StartAcmeProgressPolling();
        }
    }

    /// <summary>
    /// [CancelAndDisposeCts] 指定された <see cref="CancellationTokenSource"/> フィールドをアトミックに取得・キャンセル・破棄します。
    /// </summary>
    /// <param name="ctsField">キャンセルおよび破棄対象の参照フィールド。</param>
    private static void CancelAndDisposeCts(ref CancellationTokenSource? ctsField)
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref ctsField, null);
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch
        {
            // Ignore cancellation exceptions
        }

        try
        {
            cts.Dispose();
        }
        catch
        {
            // Ignore dispose exceptions
        }
    }

    /// <summary>
    /// [PauseAcmeProgressPolling] メニュー遷移時にライブ進捗ポーリングのみを一時停止します（表示状態は維持します）。
    /// </summary>
    public void PauseAcmeProgressPolling()
    {
        CancelAndDisposeCts(ref _acmeProgressPollCts);
    }

    /// <summary>
    /// [StartAcmeProgressPolling] SCR-041 表示中にバックグラウンド検証ジョブの進捗ポーリングを開始します。
    /// </summary>
    private void StartAcmeProgressPolling()
    {
        var cts = new CancellationTokenSource();
        if (Interlocked.CompareExchange(ref _acmeProgressPollCts, cts, null) is not null)
        {
            cts.Dispose();
            return;
        }

        _ = PollAcmeProgressLoopAsync(cts, cts.Token);
    }

    /// <summary>
    /// [PollAcmeProgressLoopAsync] SCR-041 表示かつ未切断・認証済み状態の間、一定間隔で選択中証明書の進捗を取得して UI を更新します。
    /// </summary>
    /// <param name="ownerCts">このポーリングループに紐づく所有側 <see cref="CancellationTokenSource"/>。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    private async Task PollAcmeProgressLoopAsync(CancellationTokenSource ownerCts, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(AcmeProgressPollInterval, ct);
                if (ct.IsCancellationRequested || !IsAuthenticated || IsConnectionLost ||
                    !HasAcmeProgress || !string.Equals(ActiveScreenId, "SCR-041", StringComparison.Ordinal))
                {
                    break;
                }

                Guid? targetId = SelectedProgressCertificateId;
                DesktopAcmeVerificationProgress? prog = await _apiClient.GetAcmeVerificationProgressAsync(targetId, ct);
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                await InvokeOnUiThreadAsync(() =>
                {
                    bool wasRunning = string.Equals(_lastAppliedAcmeProgressStatus, "Running", StringComparison.OrdinalIgnoreCase);
                    ApplyAcmeVerificationProgress(
                        prog,
                        allowCompletionReload: wasRunning && prog is not null && !string.Equals(prog.Status, "Running", StringComparison.OrdinalIgnoreCase),
                        allowEmptyPanel: false,
                        requestedCertificateId: targetId);
                });

                if (prog is null || !prog.HasProgress || !string.Equals(prog.Status, "Running", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // ポーリング停止時は正常終了
        }
        catch
        {
            // 一時エラー時は安全にループを終了
        }
        finally
        {
            if (ReferenceEquals(Interlocked.CompareExchange(ref _acmeProgressPollCts, null, ownerCts), ownerCts))
            {
                try
                {
                    ownerCts.Dispose();
                }
                catch
                {
                    // Ignore dispose exceptions
                }
            }
        }
    }

    /// <summary>
    /// [ClearLocalAcmeProgressUi] デスクトップ UI 上の ACME 進捗パネル表示および関連一時状態を初期化します。
    /// </summary>
    private void ClearLocalAcmeProgressUi()
    {
        PauseAcmeProgressPolling();
        _lastAppliedAcmeProgressStatus = string.Empty;
        _lastAppliedAcmeProgressLogText = string.Empty;
        HasAcmeProgress = false;
        HasAcmeProgressEmptyMessage = false;
        AcmeProgressEmptyMessage = string.Empty;
        AcmeProgressStatus = string.Empty;
        AcmeProgressStatusLabel = string.Empty;
        AcmeProgressTargetDomain = "-";
        AcmeProgressAttemptDisplay = "#0";
        AcmeProgressElapsedDisplay = "0 秒 / 180 秒";
        AcmeProgressPercent = 0;
        AcmeProgressLastAcmeStatus = "-";
        AcmeProgressLogsText = string.Empty;
        HasAcmeProgressErrorGuidance = false;
        AcmeProgressErrorGuidance = string.Empty;
        IsAcmeVerifying = false;
        AcmeBusyMessage = string.Empty;
    }

    /// <summary>
    /// [ApplyAcmeVerificationProgress] 取得した進捗 DTO を各表示プロパティへ反映し、完了・失敗時の画面遷移や再読込を制御します。
    /// </summary>
    private void ApplyAcmeVerificationProgress(
        DesktopAcmeVerificationProgress? prog,
        bool allowCompletionReload,
        bool allowEmptyPanel = false,
        Guid? requestedCertificateId = null)
    {
        if (prog is null || !prog.HasProgress)
        {
            if (allowEmptyPanel)
            {
                PauseAcmeProgressPolling();
                _lastAppliedAcmeProgressStatus = string.Empty;
                _lastAppliedAcmeProgressLogText = string.Empty;
                HasAcmeProgress = true;
                HasAcmeProgressEmptyMessage = true;
                AcmeProgressEmptyMessage = "この証明書の検証進捗ログはありません。";
                AcmeProgressStatus = string.Empty;
                AcmeProgressStatusLabel = "進捗ログなし";
                AcmeProgressBadgeBackground = "#334155";
                AcmeProgressBadgeForeground = "#CBD5E1";
                CertificateRowItem? matched = CertificateRows.FirstOrDefault(r => r.Id == (prog?.CertificateId ?? requestedCertificateId));
                AcmeProgressTargetDomain = matched?.DomainsDisplay ?? "-";
                AcmeProgressAttemptDisplay = "#0";
                AcmeProgressElapsedDisplay = "0 秒 / 180 秒";
                AcmeProgressPercent = 0;
                AcmeProgressBarColor = "#475569";
                AcmeProgressLastAcmeStatus = "-";
                AcmeProgressLogsText = string.Empty;
                HasAcmeProgressErrorGuidance = false;
                AcmeProgressErrorGuidance = string.Empty;
                return;
            }

            ClearLocalAcmeProgressUi();
            return;
        }

        HasAcmeProgressEmptyMessage = false;
        AcmeProgressEmptyMessage = string.Empty;
        if (prog.CertificateId is { } progCid && SelectedProgressCertificateId != progCid)
        {
            SelectedProgressCertificateId = progCid;
            SyncCertificateRowProgressSelection();
        }

        string status = prog.Status ?? "Running";
        bool isRunning = string.Equals(status, "Running", StringComparison.OrdinalIgnoreCase);
        _lastAppliedAcmeProgressStatus = status;

        HasAcmeProgress = true;
        AcmeProgressStatus = status;
        (AcmeProgressStatusLabel, AcmeProgressBadgeForeground, AcmeProgressBadgeBackground, AcmeProgressBarColor) = status switch
        {
            "Succeeded" => ("検証成功・発行完了", "#86EFAC", "#064E3B", "#22C55E"),
            "Failed" => ("検証失敗", "#FECACA", "#7F1D1D", "#EF4444"),
            "Cancelled" => ("中止済み", "#CBD5E1", "#334155", "#64748B"),
            _ => ("検証実行中...", "#FDE68A", "#78350F", "#38BDF8"),
        };

        AcmeProgressTargetDomain = string.IsNullOrWhiteSpace(prog.TargetDomain) ? "-" : prog.TargetDomain;
        AcmeProgressAttemptDisplay = $"#{prog.CurrentAttempt}";
        int timeoutSec = Math.Max(1, prog.TimeoutSeconds);
        int elapsedSec = Math.Max(0, prog.ElapsedSeconds);
        AcmeProgressElapsedDisplay = $"{elapsedSec} 秒 / {timeoutSec} 秒";
        AcmeProgressPercent = string.Equals(status, "Succeeded", StringComparison.OrdinalIgnoreCase)
            ? 100
            : Math.Min(100, Math.Max(isRunning ? 5 : 0, Math.Round(elapsedSec * 100.0 / timeoutSec)));
        AcmeProgressLastAcmeStatus = string.IsNullOrWhiteSpace(prog.LastAcmeStatus) ? "-" : prog.LastAcmeStatus;

        if (string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            var gsb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(prog.ErrorSummary)) gsb.AppendLine(prog.ErrorSummary);
            if (!string.IsNullOrWhiteSpace(prog.AcmeErrorType) || !string.IsNullOrWhiteSpace(prog.AcmeErrorDetail))
            {
                gsb.AppendLine($"CA 詳細: {prog.AcmeErrorDetail ?? string.Empty} {(string.IsNullOrWhiteSpace(prog.AcmeErrorType) ? string.Empty : $"({prog.AcmeErrorType})")}".Trim());
            }
            gsb.Append("案内: ZeroSSL 等の CA 側で検証に時間がかかっている場合があります。しばらく待ってから一覧の「認証状況を再確認」ボタンをお試しください。");
            AcmeProgressErrorGuidance = gsb.ToString().TrimEnd();
            HasAcmeProgressErrorGuidance = true;
        }
        else
        {
            AcmeProgressErrorGuidance = string.Empty;
            HasAcmeProgressErrorGuidance = false;
        }

        string logs = prog.DiagnosticLogs is { Count: > 0 }
            ? string.Join(Environment.NewLine, prog.DiagnosticLogs)
            : string.Empty;
        bool appended = !string.Equals(logs, _lastAppliedAcmeProgressLogText, StringComparison.Ordinal);
        _lastAppliedAcmeProgressLogText = logs;
        AcmeProgressLogsText = logs;
        if (appended)
        {
            ScrollAcmeProgressLogsToEnd?.Invoke();
        }

        if (isRunning)
        {
            IsAcmeVerifying = true;
            AcmeBusyMessage = prog.SummaryMessage ?? "DNS 反映と ACME 検証を実行中...(最大 180 秒)";
            return;
        }

        IsAcmeVerifying = false;
        AcmeBusyMessage = string.Empty;
        PauseAcmeProgressPolling();

        if (allowCompletionReload && string.Equals(status, "Succeeded", StringComparison.OrdinalIgnoreCase))
        {
            bool affectsMgmt = _pendingAcmeJobAppliesManagementTls || (AcmeApplyImmediately && IsManagementUsage(AcmeUsage));
            _pendingAcmeJobAppliesManagementTls = false;
            if (affectsMgmt)
            {
                MarkManagementTlsSwitchPending();
            }
            ClearCertErrorDetails();
            if (prog.OperationType is "Dns01Complete" or "AcmeOrder" or "AcmeRecheck")
            {
                UpdatePendingDnsChallenges(null, []);
                ResetAcmeWizardToInitialState();
            }
            CertStatusFeedback = prog.SummaryMessage ?? "ACME 検証に成功し、証明書を発行しました。";
            IsCertFeedbackError = false;
            OperationFeedback = CertStatusFeedback;
            _ = RunSafeAsync(() => LoadCertificatesCoreAsync(loadDraft: false, CancellationToken.None, showReloadFeedback: false, keepProgressSelection: true));
        }
        else if (allowCompletionReload && string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase))
        {
            _pendingAcmeJobAppliesManagementTls = false;
            ApplyAcmeFailureFeedback(
                prog.ErrorSummary ?? "ACME 検証に失敗しました。",
                new DesktopAcmeOperationError(
                    Message: prog.ErrorSummary ?? "ACME 検証に失敗しました。",
                    Error: prog.ErrorSummary,
                    AcmeErrorType: prog.AcmeErrorType,
                    AcmeErrorDetail: prog.AcmeErrorDetail,
                    AcmeStatus: prog.LastAcmeStatus,
                    TargetDomain: prog.TargetDomain,
                    ExpectedTxtRecordName: prog.ExpectedTxtRecordName,
                    ExpectedTxtValue: prog.ExpectedTxtValue,
                    DiagnosticLogs: prog.DiagnosticLogs));
            _ = RunSafeAsync(() => LoadCertificatesCoreAsync(loadDraft: false, CancellationToken.None, showReloadFeedback: false, keepProgressSelection: true));
        }
        else if (!isRunning)
        {
            _pendingAcmeJobAppliesManagementTls = false;
        }
    }

    /// <summary>
    /// [RecheckAcmeInternalAsync] 待機中証明書の認証状況再確認をバックグラウンドジョブで開始し、対象ラジオ選択とリアルタイム進捗表示を行います。
    /// </summary>
    private async Task RecheckAcmeInternalAsync(Guid certId, CancellationToken ct)
    {
        ClearCertErrorDetails();
        SelectedProgressCertificateId = certId;
        SyncCertificateRowProgressSelection();
        IsAcmeVerifying = true;
        AcmeBusyMessage = "CA 側の認証状況を再確認しています...";
        CertStatusFeedback = AcmeBusyMessage;
        IsCertFeedbackError = false;
        bool affectsMgmt = AcmeApplyImmediately && (IsManagementUsage(AcmeUsage)
            || (_lastCertOverview?.Items.FirstOrDefault(c => c.Id == certId) is { } matchedCert && IsManagementUsage(matchedCert.Usage)));
        _pendingAcmeJobAppliesManagementTls = affectsMgmt;
        if (affectsMgmt)
        {
            MarkManagementTlsSwitchPending();
        }
        bool startedBackground = false;
        try
        {
            DesktopAcmeOrderResult? res = await _apiClient.RecheckAcmeCertificateAsync(certId, AcmeApplyImmediately, ct);
            if (res is null)
            {
                if (_apiClient.LastStartedAcmeProgress is { HasProgress: true } started)
                {
                    startedBackground = string.Equals(started.Status, "Running", StringComparison.OrdinalIgnoreCase);
                    SelectedProgressCertificateId = started.CertificateId ?? certId;
                    SyncCertificateRowProgressSelection();
                    ApplyAcmeVerificationProgress(started, allowCompletionReload: false);
                    if (startedBackground)
                    {
                        StartAcmeProgressPolling();
                    }
                    CertStatusFeedback = started.SummaryMessage ?? "CA 側の認証状況を再確認しています...";
                    IsCertFeedbackError = false;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                _pendingAcmeJobAppliesManagementTls = false;
                ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "認証状況の再確認に失敗しました。", _apiClient.LastAcmeError);
                return;
            }

            _pendingAcmeJobAppliesManagementTls = false;
            ClearCertErrorDetails();
            UpdatePendingDnsChallenges(null, []);
            ResetAcmeWizardToInitialState();
            CertStatusFeedback = res.Message;
            IsCertFeedbackError = false;
            OperationFeedback = res.Message;
            await LoadCertificatesCoreAsync(loadDraft: false, ct, showReloadFeedback: false, keepProgressSelection: false);
        }
        finally
        {
            if (!startedBackground)
            {
                IsAcmeVerifying = false;
                AcmeBusyMessage = string.Empty;
            }
        }
    }

    /// <summary>
    /// [CompleteDns01InternalAsync] DNS-01 手動チャレンジの検証・発行完了をバックグラウンドジョブで開始し、リアルタイム進捗ポーリングを開始します。
    /// </summary>
    private async Task CompleteDns01InternalAsync(Guid certId, CancellationToken ct)
    {
        ClearCertErrorDetails();
        SelectedProgressCertificateId = certId;
        SyncCertificateRowProgressSelection();
        IsAcmeVerifying = true;
        AcmeBusyMessage = "DNS-01 バックグラウンド検証を開始しています...";
        CertStatusFeedback = AcmeBusyMessage;
        IsCertFeedbackError = false;
        bool affectsMgmt = AcmeApplyImmediately && (IsManagementUsage(AcmeUsage)
            || (_lastCertOverview?.Items.FirstOrDefault(c => c.Id == certId) is { } matchedCert && IsManagementUsage(matchedCert.Usage)));
        _pendingAcmeJobAppliesManagementTls = affectsMgmt;
        if (affectsMgmt)
        {
            MarkManagementTlsSwitchPending();
        }
        bool startedBackground = false;
        try
        {
            DesktopAcmeOrderResult? res = await _apiClient.CompleteAcmeDns01Async(certId, AcmeApplyImmediately, ct);
            if (res is null)
            {
                if (_apiClient.LastStartedAcmeProgress is { HasProgress: true } started)
                {
                    startedBackground = string.Equals(started.Status, "Running", StringComparison.OrdinalIgnoreCase);
                    SelectedProgressCertificateId = started.CertificateId ?? certId;
                    SyncCertificateRowProgressSelection();
                    ApplyAcmeVerificationProgress(started, allowCompletionReload: false);
                    if (startedBackground)
                    {
                        StartAcmeProgressPolling();
                    }
                    CertStatusFeedback = started.SummaryMessage ?? "DNS 反映と ACME 検証をバックグラウンドで実行中...";
                    IsCertFeedbackError = false;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                _pendingAcmeJobAppliesManagementTls = false;
                ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "ACME サーバーによる DNS-01 検証に失敗しました。", _apiClient.LastAcmeError);
                return;
            }

            _pendingAcmeJobAppliesManagementTls = false;
            ClearCertErrorDetails();
            UpdatePendingDnsChallenges(null, []);
            ResetAcmeWizardToInitialState();
            CertStatusFeedback = res.Message;
            IsCertFeedbackError = false;
            OperationFeedback = res.Message;
            await LoadCertificatesCoreAsync(loadDraft: false, ct);
        }
        finally
        {
            if (!startedBackground)
            {
                IsAcmeVerifying = false;
                AcmeBusyMessage = string.Empty;
            }
        }
    }


    /// <summary>
    /// [UpdatePendingDnsChallenges] 待機中の DNS-01 TXT レコード一覧および BIND9 ゾーン形式・dig 確認コマンド表示を更新します。
    /// </summary>
    /// <param name="certId">待機中証明書 ID（未存在時は <see langword="null"/>）。</param>
    /// <param name="list">待機中の TXT チャレンジ項目一覧。</param>
    public void UpdatePendingDnsChallenges(Guid? certId, IReadOnlyList<DesktopPendingDnsChallenge> list)
    {
        _activePendingDnsCertId = list.Count > 0 ? certId : null;
        PendingDnsChallengeItems.Clear();
        foreach (DesktopPendingDnsChallenge item in list)
        {
            PendingDnsChallengeItems.Add(item);
        }

        HasPendingDnsChallenges = PendingDnsChallengeItems.Count > 0;
        PendingDnsBind9ZoneText = TlsCertificateHelper.FormatBind9TxtZoneBlock(
            PendingDnsChallengeItems.Select(x => (x.RecordName, x.TxtValue)));
        PendingDnsDigVerifyCommand = TlsCertificateHelper.FormatDigVerifyCommand(
            PendingDnsChallengeItems.Select(x => x.RecordName));
    }

}
