// ============================================================================
// ファイル名 : MainWindowViewModel.Certificates.AutoReload.cs
// 機能概要   : 手動インポート TLS 証明書のファイル監視自動更新 UI 状態・編集モーダル・即時確認コマンド
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// 手動インポート TLS 証明書のファイル監視自動更新 UI ロジック。
/// </summary>
public sealed partial class MainWindowViewModel
{
    [ObservableProperty] private bool _manualCertAutoReloadEnabled;
    [ObservableProperty] private string _manualCertSourceCertPath = string.Empty;
    [ObservableProperty] private string _manualCertSourceKeyPath = string.Empty;

    [ObservableProperty] private bool _isCertAutoReloadModalOpen;
    [ObservableProperty] private Guid? _autoReloadTargetCertificateId;
    [ObservableProperty] private string _autoReloadTargetCertificateName = string.Empty;
    [ObservableProperty] private bool _autoReloadEditEnabled;
    [ObservableProperty] private string _autoReloadEditCertPath = string.Empty;
    [ObservableProperty] private string _autoReloadEditKeyPath = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAutoReloadModalError))]
    private string _autoReloadModalErrorMessage = string.Empty;

    /// <summary>ファイル監視自動更新設定モーダル内にエラーメッセージがあるかを返します。</summary>
    public bool HasAutoReloadModalError => !string.IsNullOrWhiteSpace(AutoReloadModalErrorMessage);

    /// <summary>
    /// [ValidateAutoReloadPathsInput] 手動インポートまたは設定モーダルで指定された監視ファイルパスを事前検証します。
    /// </summary>
    /// <param name="enabled">自動更新有効フラグ。</param>
    /// <param name="certPath">証明書 PEM ファイルパス。</param>
    /// <param name="keyPath">秘密鍵 PEM ファイルパス。</param>
    /// <returns>検証エラーメッセージ一覧。</returns>
    private static IReadOnlyList<string> ValidateAutoReloadPathsInput(bool enabled, string? certPath, string? keyPath)
    {
        var errors = new List<string>();
        if (!enabled)
        {
            return errors;
        }

        if (string.IsNullOrWhiteSpace(certPath))
        {
            errors.Add("ファイル監視による自動更新を有効にする場合は証明書ファイルパスを指定してください。");
        }

        if (string.IsNullOrWhiteSpace(keyPath))
        {
            errors.Add("ファイル監視による自動更新を有効にする場合は秘密鍵ファイルパスを指定してください。");
        }

        return errors;
    }

    /// <summary>
    /// [OpenAutoReloadModal] 指定行の手動インポート証明書に対するファイル監視自動更新設定モーダルを開きます。
    /// </summary>
    /// <param name="row">対象の証明書一覧行。</param>
    [RelayCommand]
    public void OpenAutoReloadModal(CertificateRowItem? row)
    {
        if (row is null || !row.CanEditAutoReload)
        {
            return;
        }

        AutoReloadTargetCertificateId = row.Id;
        AutoReloadTargetCertificateName = row.Name;
        AutoReloadEditEnabled = row.Raw.AutoReloadEnabled;
        AutoReloadEditCertPath = row.Raw.SourceCertFilePath ?? string.Empty;
        AutoReloadEditKeyPath = row.Raw.SourceKeyFilePath ?? string.Empty;
        AutoReloadModalErrorMessage = string.Empty;
        IsCertAutoReloadModalOpen = true;
    }

    /// <summary>
    /// [CancelAutoReloadModal] ファイル監視自動更新設定モーダルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelAutoReloadModal()
    {
        IsCertAutoReloadModalOpen = false;
        AutoReloadTargetCertificateId = null;
        AutoReloadModalErrorMessage = string.Empty;
    }

    /// <summary>
    /// [SaveAutoReloadModalAsync] モーダルで編集したファイル監視自動更新設定を管理 API へ保存します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task SaveAutoReloadModalAsync(CancellationToken ct = default)
    {
        if (AutoReloadTargetCertificateId is not { } targetId)
        {
            return Task.CompletedTask;
        }

        string certPath = AutoReloadEditCertPath.Trim();
        string keyPath = AutoReloadEditKeyPath.Trim();
        IReadOnlyList<string> errors = ValidateAutoReloadPathsInput(AutoReloadEditEnabled, certPath, keyPath);
        if (errors.Count > 0)
        {
            AutoReloadModalErrorMessage = FormatBulletLines(errors);
            return Task.CompletedTask;
        }

        return RunSafeAsync(async () =>
        {
            DesktopCertificateDetail? updated = await _apiClient.UpdateCertificateAutoReloadAsync(
                targetId,
                AutoReloadEditEnabled,
                string.IsNullOrWhiteSpace(certPath) ? null : certPath,
                string.IsNullOrWhiteSpace(keyPath) ? null : keyPath,
                ct);
            if (updated is null)
            {
                AutoReloadModalErrorMessage = _apiClient.LastErrorMessages.Count > 0
                    ? FormatBulletLines(_apiClient.LastErrorMessages)
                    : (_apiClient.LastErrorMessage ?? "ファイル監視設定の保存に失敗しました。");
                return;
            }

            IsCertAutoReloadModalOpen = false;
            AutoReloadTargetCertificateId = null;
            AutoReloadModalErrorMessage = string.Empty;
            CertStatusFeedback = $"証明書 '{updated.Name}' のファイル監視自動更新設定を保存しました。";
            IsCertFeedbackError = false;
            OperationFeedback = CertStatusFeedback;
            await LoadCertificatesCoreAsync(loadDraft: false, ct);
        });
    }

    /// <summary>
    /// [CheckCertificateAutoReloadNowRowAsync] 指定行の監視ファイルを即時確認・検証し、更新があれば無停止反映します。
    /// </summary>
    /// <param name="row">対象の証明書一覧行。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task CheckCertificateAutoReloadNowRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null || !row.CanCheckAutoReloadNow
            ? Task.CompletedTask
            : RunSafeAsync(async () =>
            {
                DesktopCertificateAutoReloadCheckResult? res = await _apiClient.CheckCertificateAutoReloadNowAsync(row.Id, ct);
                if (res is null)
                {
                    CertStatusFeedback = _apiClient.LastErrorMessage ?? "監視ファイルの確認に失敗しました。";
                    IsCertFeedbackError = true;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                bool hasErr = !res.Reloaded && !res.Skipped;
                CertStatusFeedback = res.Message;
                IsCertFeedbackError = hasErr;
                OperationFeedback = res.Message;

                if (res.ManagementCertSwitched)
                {
                    HandleManagementTlsCertificateSwitched("監視ファイルから管理画面の TLS 証明書を更新しました。新しい証明書で再接続してください。");
                }

                await LoadCertificatesCoreAsync(loadDraft: false, ct, preserveManagementSwitchBanner: res.ManagementCertSwitched);
            });
}

