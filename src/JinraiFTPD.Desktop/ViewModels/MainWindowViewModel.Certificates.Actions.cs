// ============================================================================
// ファイル名 : MainWindowViewModel.Certificates.Actions.cs
// 機能概要   : 同一証明書上書き確認パネルおよび既定自己署名証明書切替（FTPS / 管理画面独立）の Desktop UI ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// 同一証明書上書き確認パネルおよび既定自己署名証明書への切替 UI ロジック。
/// </summary>
public sealed partial class MainWindowViewModel
{
    private sealed record PendingManualCertUploadRequest(
        string Name,
        string Usage,
        string CertPem,
        string PrivateKeyPem,
        bool IsActive,
        bool AutoReloadEnabled,
        string? SourceCertFilePath,
        string? SourceKeyFilePath,
        DesktopCertificateDuplicateConflict Conflict);

    private PendingManualCertUploadRequest? _pendingDuplicateUpload;

    [ObservableProperty] private bool _isManualCertDuplicateConfirmOpen;
    [ObservableProperty] private string _manualCertDuplicateTitle = string.Empty;
    [ObservableProperty] private string _manualCertDuplicateDetails = string.Empty;
    [ObservableProperty] private string _manualCertDuplicateConfirmMessage = string.Empty;

    [ObservableProperty] private bool _canFallbackFtpsToDefaultSelfSigned;
    [ObservableProperty] private bool _canFallbackMgmtToDefaultSelfSigned;
    [ObservableProperty] private bool _isFtpsFallbackConfirmOpen;
    [ObservableProperty] private bool _isMgmtFallbackConfirmOpen;

    /// <summary>
    /// [ClearManualCertDuplicateConfirm] 手動インポートタブの同一証明書上書き確認パネルを閉じ、保持中の再送情報を破棄します。
    /// </summary>
    private void ClearManualCertDuplicateConfirm()
    {
        _pendingDuplicateUpload = null;
        IsManualCertDuplicateConfirmOpen = false;
        ManualCertDuplicateTitle = string.Empty;
        ManualCertDuplicateDetails = string.Empty;
        ManualCertDuplicateConfirmMessage = string.Empty;
    }

    /// <summary>
    /// [ShowManualCertDuplicateConfirm] HTTP 409（DUPLICATE_CERTIFICATE）応答内容をもとにインライン警告確認パネルを表示します。
    /// </summary>
    private void ShowManualCertDuplicateConfirm(PendingManualCertUploadRequest pending)
    {
        _pendingDuplicateUpload = pending;
        DesktopCertificateDuplicateConflict c = pending.Conflict;
        var stateTags = new List<string>();
        if (c.IsActiveForFtps) stateTags.Add("FTPS 適用中");
        if (c.IsActiveForManagement) stateTags.Add("管理画面適用中");
        string stateLabel = stateTags.Count > 0 ? string.Join(" / ", stateTags) : "待機中";

        ManualCertDuplicateTitle = "同じ証明書 (サムプリント一致) がすでに登録されています。";
        ManualCertDuplicateConfirmMessage = "既存の証明書を上書き更新しますか？適用中の場合は即座に再反映されます。";
        string chainLine = c.ExistingChainCount > 0 && c.IncomingChainCount > 0
            ? $"\n証明書チェーン枚数: {c.ExistingChainCount} 枚 → {c.IncomingChainCount} 枚"
            : string.Empty;
        ManualCertDuplicateDetails = $"既存登録名: {c.ExistingCertificateName}\n現在の適用状態: {stateLabel}{chainLine}";
        IsManualCertDuplicateConfirmOpen = true;
    }

    /// <summary>
    /// [CancelOverwriteDuplicateCertificate] 同一証明書の上書き確認パネルをキャンセルして閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelOverwriteDuplicateCertificate() => ClearManualCertDuplicateConfirm();

    /// <summary>
    /// [ConfirmOverwriteDuplicateCertificateAsync] 既存証明書を上書き更新するフラグ付きで手動インポートを再送信します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmOverwriteDuplicateCertificateAsync(CancellationToken ct = default)
    {
        if (_pendingDuplicateUpload is not { } pending)
        {
            return Task.CompletedTask;
        }

        return RunSafeAsync(async () =>
        {
            bool affectsMgmt = pending.Conflict.IsActiveForManagement
                || (pending.IsActive && IsManagementUsage(pending.Usage));
            if (affectsMgmt)
            {
                MarkManagementTlsSwitchPending();
            }

            DesktopCertificateUploadResult res = await _apiClient.UploadCertificateWithResultAsync(
                pending.Name,
                pending.Usage,
                pending.CertPem,
                pending.PrivateKeyPem,
                ct,
                isActive: pending.IsActive,
                autoReloadEnabled: pending.AutoReloadEnabled,
                sourceCertFilePath: pending.SourceCertFilePath,
                sourceKeyFilePath: pending.SourceKeyFilePath,
                overwriteExisting: true,
                overwriteCertificateId: pending.Conflict.ExistingCertificateId);

            if (!res.Succeeded)
            {
                if (affectsMgmt && IsManagementTlsCertSwitched)
                {
                    ClearManualCertDuplicateConfirm();
                    return;
                }

                if (affectsMgmt)
                {
                    _isManagementTlsSwitchPending = false;
                    _managementTlsSwitchStartedUtc = null;
                }

                IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                    ? _apiClient.LastErrorMessages
                    : [res.Message ?? _apiClient.LastErrorMessage ?? "証明書の上書き更新に失敗しました。"];
                SetManualCertErrors(apiErrors);
                return;
            }

            ClearManualCertDuplicateConfirm();
            ClearManualCertError();
            ManualCertAutoReloadEnabled = false;
            ManualCertSourceCertPath = string.Empty;
            ManualCertSourceKeyPath = string.Empty;
            string okMsg = res.Message ?? $"既存の証明書 '{pending.Conflict.ExistingCertificateName}' を上書き更新しました。";
            CertStatusFeedback = okMsg;
            IsCertFeedbackError = false;
            OperationFeedback = okMsg;
            if (res.ManagementCertSwitched)
            {
                HandleManagementTlsCertificateSwitched("管理画面の TLS 証明書を上書き更新しました。新しい証明書で再接続してください。");
            }

            await LoadCertificatesCoreAsync(loadDraft: false, ct, preserveManagementSwitchBanner: res.ManagementCertSwitched);
        });
    }

    /// <summary>[OpenFtpsFallbackConfirm] FTPS 既定自己署名証明書切替の確認パネルを開きます。</summary>
    [RelayCommand]
    public void OpenFtpsFallbackConfirm()
    {
        if (CanFallbackFtpsToDefaultSelfSigned)
        {
            IsFtpsFallbackConfirmOpen = true;
        }
    }

    /// <summary>[CancelFtpsFallbackConfirm] FTPS 既定自己署名証明書切替の確認パネルを閉じます。</summary>
    [RelayCommand]
    public void CancelFtpsFallbackConfirm() => IsFtpsFallbackConfirmOpen = false;

    /// <summary>[ConfirmFtpsFallbackToSelfSignedAsync] FTPS サーバー用証明書をシステム既定自己署名証明書へ戻します。</summary>
    [RelayCommand]
    public Task ConfirmFtpsFallbackToSelfSignedAsync(CancellationToken ct = default)
        => ExecuteFallbackToSelfSignedInternalAsync("Ftps", ct);

    /// <summary>[OpenMgmtFallbackConfirm] 管理画面既定自己署名証明書切替の確認パネルを開きます。</summary>
    [RelayCommand]
    public void OpenMgmtFallbackConfirm()
    {
        if (CanFallbackMgmtToDefaultSelfSigned)
        {
            IsMgmtFallbackConfirmOpen = true;
        }
    }

    /// <summary>[CancelMgmtFallbackConfirm] 管理画面既定自己署名証明書切替の確認パネルを閉じます。</summary>
    [RelayCommand]
    public void CancelMgmtFallbackConfirm() => IsMgmtFallbackConfirmOpen = false;

    /// <summary>[ConfirmMgmtFallbackToSelfSignedAsync] 管理画面 HTTPS 用証明書をシステム既定自己署名証明書へ戻します。</summary>
    [RelayCommand]
    public Task ConfirmMgmtFallbackToSelfSignedAsync(CancellationToken ct = default)
        => ExecuteFallbackToSelfSignedInternalAsync("ManagementHttps", ct);

    private Task ExecuteFallbackToSelfSignedInternalAsync(string target, CancellationToken ct) => RunSafeAsync(async () =>
    {
        bool isMgmt = string.Equals(target, "ManagementHttps", StringComparison.OrdinalIgnoreCase);
        if (isMgmt)
        {
            IsMgmtFallbackConfirmOpen = false;
            MarkManagementTlsSwitchPending();
        }
        else
        {
            IsFtpsFallbackConfirmOpen = false;
        }

        DesktopCertificateFallbackResult? res = await _apiClient.FallbackCertificateToSelfSignedAsync(target, ct);
        if (res is null)
        {
            if (isMgmt && IsManagementTlsCertSwitched)
            {
                return;
            }

            if (isMgmt)
            {
                _isManagementTlsSwitchPending = false;
                _managementTlsSwitchStartedUtc = null;
            }

            CertStatusFeedback = _apiClient.LastErrorMessage ?? "既定の自己署名証明書への切替に失敗しました。";
            IsCertFeedbackError = true;
            OperationFeedback = CertStatusFeedback;
            return;
        }

        CertStatusFeedback = res.Message;
        IsCertFeedbackError = false;
        OperationFeedback = res.Message;
        if (res.ManagementCertSwitched)
        {
            HandleManagementTlsCertificateSwitched("管理画面の TLS 証明書をシステム既定自己署名証明書へ戻しました。新しい証明書で再接続してください。");
        }

        await LoadCertificatesCoreAsync(loadDraft: false, ct, preserveManagementSwitchBanner: res.ManagementCertSwitched);
    });
}

