// ============================================================================
// ファイル名 : MainWindowViewModel.Certificates.cs
// 機能概要   : TLS 証明書一覧/詳細表示・手動アップロード・適用・失効/再発行・バッジ整形ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.ObjectModel;
using System.Security.Authentication;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// TLS 証明書一覧/詳細表示・手動アップロード・適用・失効/再発行・バッジ整形ロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>
    /// [CertificateRowItem] SCR-041 登録済み証明書一覧テーブルの 1 行表示用レコードです。
    /// </summary>
    public sealed record CertificateRowItem(
        Guid Id,
        string Name,
        string UsageDisplay,
        string DomainsDisplay,
        string IssuerDisplay,
        string MethodDisplay,
        string ExpirationDisplay,
        string RemainingBadgeText,
        string RemainingBadgeColor,
        string RemainingBadgeBackground,
        string StatusLabel,
        string StatusBadgeColor,
        string StatusBadgeBackground,
        bool CanApply,
        bool CanCompleteDns01,
        bool CanReissue,
        bool CanRevoke,
        bool CanDelete,
        DesktopCertificateDetail Raw,
        bool HasVerificationProgress = false,
        string? VerificationStatus = null,
        bool CanSelectProgress = false,
        bool IsProgressSelected = false,
        bool IsActiveForFtps = false,
        bool IsActiveForManagement = false,
        bool IsManualCert = false,
        bool AutoReloadEnabled = false,
        string AutoReloadBadgeText = "",
        string AutoReloadPathsText = "",
        string AutoReloadLastCheckText = "",
        string AutoReloadLastErrorText = "",
        bool CanEditAutoReload = false,
        bool CanCheckAutoReloadNow = false)
    {
        /// <summary>監視ファイルパス表示テキストが存在するかを返します。</summary>
        public bool HasAutoReloadPaths => !string.IsNullOrWhiteSpace(AutoReloadPathsText);

        /// <summary>最終ファイル確認日時表示テキストが存在するかを返します。</summary>
        public bool HasAutoReloadLastCheck => !string.IsNullOrWhiteSpace(AutoReloadLastCheckText);

        /// <summary>直近ファイル監視エラー表示テキストが存在するかを返します。</summary>
        public bool HasAutoReloadError => !string.IsNullOrWhiteSpace(AutoReloadLastErrorText);

        /// <summary>この証明書を FTPS 用へ適用可能かどうか（無効状態でなく、かつ現在 FTPS 用として未適用）を返します。</summary>
        public bool CanApplyToFtps => CanApply && !IsActiveForFtps;

        /// <summary>この証明書を管理画面 HTTPS 用へ適用可能かどうか（無効状態でなく、かつ現在管理画面用として未適用）を返します。</summary>
        public bool CanApplyToManagement => CanApply && !IsActiveForManagement;
        /// <summary>進捗ラジオ列に表示する短縮検証ステータス文字列を取得します。</summary>
        public string VerificationStatusMini => VerificationStatus switch
        {
            "Running" => "実行中",
            "Succeeded" => "完了",
            "Failed" => "失敗",
            "Cancelled" => "中止",
            _ => string.Empty,
        };

        /// <summary>短縮検証ステータスの前景色を取得します。</summary>
        public string VerificationStatusColor => VerificationStatus switch
        {
            "Running" => "#FDE68A",
            "Succeeded" => "#86EFAC",
            "Failed" => "#FECACA",
            "Cancelled" => "#CBD5E1",
            _ => "#94A3B8",
        };
    }

    /// <summary>
    /// [CertChoiceOption] SCR-041 ドロップダウン選択肢（CA・用途・チャレンジ方式・失効理由等）を表すレコードです。
    /// </summary>
    public sealed record CertChoiceOption(string Value, string Label);

    private DesktopCertificatesOverview? _lastCertOverview;
    private Guid? _activePendingDnsCertId;

    [ObservableProperty] private string _certName = string.Empty;
    [ObservableProperty] private string _certPem = string.Empty;
    [ObservableProperty] private string _certPrivateKeyPem = string.Empty;
    [ObservableProperty] private string _manualCertUsage = "Ftps";
    [ObservableProperty] private bool _manualCertApplyImmediately = true;
    [ObservableProperty] private string _manualCertPreviewSummary = "PEM 証明書を読み込むか貼り付けるとドメイン・有効期限・鍵整合性を表示します。";
    [ObservableProperty] private string _manualCertPreviewColor = "#94A3B8";

    [ObservableProperty] private string _certStatusFeedback = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CertFeedbackBorderBrush))]
    [NotifyPropertyChangedFor(nameof(CertFeedbackBackground))]
    [NotifyPropertyChangedFor(nameof(CertFeedbackForeground))]
    private bool _isCertFeedbackError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReloadCertificates))]
    [NotifyPropertyChangedFor(nameof(ReloadCertificatesButtonText))]
    private bool _isCertificatesLoading;

    /// <summary>SCR-041 の一覧手動更新フィードバックを自動消去するまでの待機時間（規定: 4.5 秒、単体テストで変更可）。</summary>
    public TimeSpan CertReloadFeedbackDuration { get; set; } = TimeSpan.FromMilliseconds(4500);

    private CancellationTokenSource? _certReloadFeedbackCts;

    /// <summary>SCR-041 右上の「再読込」ボタンを押下可能かを返します。</summary>
    public bool CanReloadCertificates => !IsCertificatesLoading;

    /// <summary>SCR-041 右上の「再読込」ボタンに表示するラベル（読込中は「読込中...」）を返します。</summary>
    public string ReloadCertificatesButtonText => IsCertificatesLoading ? "読込中..." : "再読み込み";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCertReloadFeedback))]
    private string _certReloadFeedback = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CertReloadFeedbackForeground))]
    [NotifyPropertyChangedFor(nameof(CertReloadFeedbackBackground))]
    [NotifyPropertyChangedFor(nameof(CertReloadFeedbackBorderBrush))]
    private bool _isCertReloadFeedbackError;

    /// <summary>SCR-041 右上の更新完了／失敗フィードバックを表示するかを返します。</summary>
    public bool HasCertReloadFeedback => !string.IsNullOrWhiteSpace(CertReloadFeedback);
    /// <summary>一覧更新フィードバック文字色を取得します。</summary>
    public string CertReloadFeedbackForeground => IsCertReloadFeedbackError ? "#FECACA" : "#86EFAC";
    /// <summary>一覧更新フィードバック背景色を取得します。</summary>
    public string CertReloadFeedbackBackground => IsCertReloadFeedbackError ? "#450A0A" : "#064E3B";
    /// <summary>一覧更新フィードバック枠線色を取得します。</summary>
    public string CertReloadFeedbackBorderBrush => IsCertReloadFeedbackError ? "#EF4444" : "#22C55E";
    [ObservableProperty] private bool _hasNoCertificates;
    [ObservableProperty] private string _certificatesEmptyMessage = "登録済み証明書はありません。";
    [ObservableProperty] private bool _hasCertErrorDetails;
    [ObservableProperty] private string _certErrorDetailsText = string.Empty;
    [ObservableProperty] private bool _isCertErrorDetailsExpanded;

    /// <summary>結果フィードバック枠の境界色を取得します。</summary>
    public string CertFeedbackBorderBrush => IsCertFeedbackError ? "#EF4444" : "#22C55E";
    /// <summary>結果フィードバック枠の背景色を取得します。</summary>
    public string CertFeedbackBackground => IsCertFeedbackError ? "#450A0A" : "#064E3B";
    /// <summary>結果フィードバック枠の文字色を取得します。</summary>
    public string CertFeedbackForeground => IsCertFeedbackError ? "#FECACA" : "#86EFAC";

    // 上段アクティブカード表示
    [ObservableProperty] private string _ftpsActiveCertName = "読み込み中...";
    [ObservableProperty] private string _ftpsActiveCertDomains = "-";
    [ObservableProperty] private string _ftpsActiveCertIssuer = "-";
    [ObservableProperty] private string _ftpsActiveCertExpiry = "-";
    [ObservableProperty] private string _ftpsActiveCertRemainingText = "-";
    [ObservableProperty] private string _ftpsActiveCertRemainingColor = "#94A3B8";
    [ObservableProperty] private string _ftpsActiveCertSourceLabel = "-";

    [ObservableProperty] private string _mgmtActiveCertName = "読み込み中...";
    [ObservableProperty] private string _mgmtActiveCertDomains = "-";
    [ObservableProperty] private string _mgmtActiveCertIssuer = "-";
    [ObservableProperty] private string _mgmtActiveCertExpiry = "-";
    [ObservableProperty] private string _mgmtActiveCertRemainingText = "-";
    [ObservableProperty] private string _mgmtActiveCertRemainingColor = "#94A3B8";
    [ObservableProperty] private string _mgmtActiveCertSourceLabel = "-";

    // 下段タブ制御
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCertTabManual))]
    private bool _isCertTabAcme = true;

    public bool IsCertTabManual => !IsCertTabAcme;


    public ObservableCollection<DesktopCertificate> Certificates { get; } = [];

    /// <summary>
    /// [LoadCertificatesAsync] SCR-041 右上「再読込」から現在適用中証明書カードおよび登録済み証明書一覧を取得し、完了・失敗フィードバックを表示します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand(CanExecute = nameof(CanReloadCertificates))]
    public Task LoadCertificatesAsync(CancellationToken ct = default) => RunSafeAsync(() =>
        LoadCertificatesCoreAsync(loadDraft: true, ct, showReloadFeedback: true));


    /// <summary>
    /// [ShowCertReloadFeedback] SCR-041 右上ヘッダ近傍の一覧更新フィードバックを表示し、指定時間後に自動消去します。
    /// </summary>
    /// <param name="message">表示するメッセージ（空文字の場合は即時非表示）。</param>
    /// <param name="isError">エラー表示時は true。</param>
    private void ShowCertReloadFeedback(string message, bool isError)
    {
        CancelAndDisposeCts(ref _certReloadFeedbackCts);

        IsCertReloadFeedbackError = isError;
        CertReloadFeedback = message;
        if (string.IsNullOrWhiteSpace(message) || CertReloadFeedbackDuration <= TimeSpan.Zero)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _certReloadFeedbackCts = cts;
        TimeSpan delay = CertReloadFeedbackDuration;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, cts.Token);
                if (!cts.IsCancellationRequested)
                {
                    await InvokeOnUiThreadAsync(() =>
                    {
                        if (!cts.IsCancellationRequested)
                        {
                            CertReloadFeedback = string.Empty;
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
                // Ignored when replaced or cancelled
            }
        }, CancellationToken.None);
    }

    private async Task LoadCertificatesCoreAsync(
        bool loadDraft,
        CancellationToken ct,
        bool showReloadFeedback = false,
        bool keepProgressSelection = false,
        bool preserveManagementSwitchBanner = false)
    {
        IsCertificatesLoading = true;
        string? loadError = null;
        try
        {
            if (!keepProgressSelection)
            {
                ResetAcmeProgressSelectionUi();
            }

            if (loadDraft && CanAdminister)
            {
                try
                {
                    await LoadAcmeWizardDraftAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception draftEx)
                {
                    // ドラフト復元失敗で証明書一覧の初期化を止めない
                    OperationFeedback = $"ウィザードドラフトの復元に失敗しました: {draftEx.Message}";
                }

                if (keepProgressSelection && SelectedProgressCertificateId is not null)
                {
                    try
                    {
                        await RefreshAcmeVerificationProgressAsync(SelectedProgressCertificateId, allowEmptyPanel: false, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // 進捗取得失敗で証明書一覧の初期化を止めない
                    }
                }
            }

            DesktopCertificatesOverview? overview = await _apiClient.GetCertificatesOverviewAsync(ct);
            if (overview is null)
            {
                loadError = _apiClient.LastErrorMessage ?? "証明書一覧の取得に失敗しました。";
                ApplyCertificateLoadErrorState(loadError);
                if (showReloadFeedback)
                {
                    ShowCertReloadFeedback(loadError, isError: true);
                }
                return;
            }

            _lastCertOverview = overview;
            RebuildCertificateDisplays();
            if (overview.ManagementCertSwitched)
            {
                string switchDetail = overview.FallbackTriggered
                    ? (string.IsNullOrWhiteSpace(overview.FallbackManagementCertificateName)
                        ? "管理画面の TLS 証明書が無効状態だったためフォールバック証明書へ切り替わりました。"
                        : $"管理画面の TLS 証明書が無効状態だったためフォールバック証明書 '{overview.FallbackManagementCertificateName}' へ切り替わりました。")
                    : "管理画面の TLS 証明書を再反映しました。新しい証明書で再接続してください。";
                HandleManagementTlsCertificateSwitched(switchDetail);
                string statusMsg = overview.FallbackMessage ?? switchDetail;
                CertStatusFeedback = statusMsg;
                IsCertFeedbackError = false;
                OperationFeedback = statusMsg;
                if (showReloadFeedback)
                {
                    ShowCertReloadFeedback(statusMsg, isError: false);
                }
            }
            else
            {
                if (!preserveManagementSwitchBanner)
                {
                    IsManagementTlsCertSwitched = false;
                    _isManagementTlsSwitchPending = false;
                    _managementTlsSwitchStartedUtc = null;
                }

                if (overview.FallbackTriggered)
                {
                    string ftpsTarget = string.IsNullOrWhiteSpace(overview.FallbackFtpsCertificateName)
                        ? "システム既定自己署名証明書"
                        : overview.FallbackFtpsCertificateName;
                    string fallbackMsg = overview.FallbackMessage
                        ?? $"無効な FTPS 証明書を検出し、フォールバック証明書 '{ftpsTarget}' へ切り替えました。";
                    CertStatusFeedback = fallbackMsg;
                    IsCertFeedbackError = false;
                    OperationFeedback = fallbackMsg;
                    if (showReloadFeedback)
                    {
                        ShowCertReloadFeedback(fallbackMsg, isError: false);
                    }
                }
                else if (showReloadFeedback)
                {
                    string timeText = FormatUiDateTime(UtcNowProvider(), "HH:mm:ss");
                    string msg = $"証明書一覧を更新しました({timeText})";
                    ShowCertReloadFeedback(msg, isError: false);
                    OperationFeedback = msg;
                }
            }
        }
        catch (Exception ex) when (ex is AuthenticationException || ex is HttpRequestException { StatusCode: null })
        {
            if (IsManagementTlsCertSwitched
                || IsWithinManagementTlsSwitchWindow()
                || (_pendingAcmeJobAppliesManagementTls && IsAcmeProgressRunning))
            {
                HandleManagementTlsCertificateSwitched(ex.Message);
                return;
            }

            loadError = $"サーバーへの接続が切断されました: {ex.Message}";
            ApplyCertificateLoadErrorState(loadError);
            if (showReloadFeedback)
            {
                ShowCertReloadFeedback(loadError, isError: true);
            }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loadError = $"証明書一覧の読み込みに失敗しました: {ex.Message}";
            ApplyCertificateLoadErrorState(loadError);
            if (showReloadFeedback)
            {
                ShowCertReloadFeedback(loadError, isError: true);
            }
        }
        finally
        {
            IsCertificatesLoading = false;
            if (string.Equals(FtpsActiveCertName, "読み込み中...", StringComparison.Ordinal))
            {
                FtpsActiveCertName = loadError is null ? "未設定" : "取得失敗";
            }
            if (string.Equals(MgmtActiveCertName, "読み込み中...", StringComparison.Ordinal))
            {
                MgmtActiveCertName = loadError is null ? "未設定" : "取得失敗";
            }
        }
    }

    /// <summary>
    /// [ApplyCertificateLoadErrorState] SCR-041 の初期ロードまたは再読込が失敗した際に各表示領域から「読み込み中...」を解除しエラーを提示します。
    /// </summary>
    /// <param name="errorMessage">表示するエラーメッセージ。</param>
    private void ApplyCertificateLoadErrorState(string errorMessage)
    {
        CertStatusFeedback = errorMessage;
        IsCertFeedbackError = true;
        OperationFeedback = errorMessage;
        FtpsActiveCertName = "取得失敗";
        MgmtActiveCertName = "取得失敗";
        HasNoCertificates = CertificateRows.Count == 0;
        if (HasNoCertificates)
        {
            CertificatesEmptyMessage = $"証明書一覧を取得できませんでした: {errorMessage}";
        }
    }

    /// <summary>
    /// [SelectCertTab] SCR-041 下段タブ（acme / manual）を切り替えます。
    /// </summary>
    /// <param name="tabKey">タブ識別子（"acme" または "manual"）。</param>
    [RelayCommand]
    public void SelectCertTab(string? tabKey)
    {
        IsCertTabAcme = !string.Equals(tabKey, "manual", StringComparison.OrdinalIgnoreCase);
        ClearManualCertError();
    }

    /// <summary>
    /// [LoadCertPemFromFileAsync] ローカルの .pem / .crt ファイルから公開証明書を読み込みプレビューを更新します。
    /// </summary>
    [RelayCommand]
    public async Task LoadCertPemFromFileAsync()
    {
        if (PickTextFileAsync is null) return;
        string? text = await PickTextFileAsync("PEM 証明書ファイルを選択 (.pem / .crt)");
        if (!string.IsNullOrWhiteSpace(text))
        {
            CertPem = text;
            PreviewManualCertificate();
        }
    }

    /// <summary>
    /// [LoadPrivateKeyPemFromFileAsync] ローカルの .key / .pem ファイルから秘密鍵を読み込みプレビューを更新します。
    /// </summary>
    [RelayCommand]
    public async Task LoadPrivateKeyPemFromFileAsync()
    {
        if (PickTextFileAsync is null) return;
        string? text = await PickTextFileAsync("PEM 秘密鍵ファイルを選択 (.key / .pem)");
        if (!string.IsNullOrWhiteSpace(text))
        {
            CertPrivateKeyPem = text;
            PreviewManualCertificate();
        }
    }

    /// <summary>
    /// [PreviewManualCertificate] 入力中の PEM 証明書および秘密鍵をローカル解析し、ドメイン・有効期限・鍵整合性プレビューを更新します。
    /// </summary>
    [RelayCommand]
    public void PreviewManualCertificate()
    {
        if (string.IsNullOrWhiteSpace(CertPem))
        {
            ManualCertPreviewSummary = "PEM 証明書を読み込むか貼り付けるとドメイン・有効期限・鍵整合性を表示します。";
            ManualCertPreviewColor = "#94A3B8";
            return;
        }

        CertificateMetadataPreview? meta = TlsCertificateHelper.ParseCertificatePem(CertPem);
        if (meta is null)
        {
            ManualCertPreviewSummary = "有効な PEM 証明書として解析できませんでした。形式をご確認ください。";
            ManualCertPreviewColor = "#FECACA";
            return;
        }

        string keyStatus = "秘密鍵未入力";
        bool keyError = false;
        if (!string.IsNullOrWhiteSpace(CertPrivateKeyPem))
        {
            (bool matched, string? errMsg, _) = TlsCertificateHelper.VerifyCertificateAndKeyMatch(CertPem, CertPrivateKeyPem);
            keyStatus = matched ? "一致 (OK)" : $"不一致 ({errMsg})";
            keyError = !matched;
        }

        int rem = TlsCertificateHelper.CalculateRemainingDays(meta.NotAfterUtc, DateTimeOffset.UtcNow);
        string expStr = FormatUiDateTime(meta.NotAfterUtc, "yyyy/MM/dd HH:mm:ss");
        ManualCertPreviewSummary =
            $"ドメイン: {string.Join(", ", meta.Domains)}\n" +
            $"発行者: {meta.Issuer}\n" +
            $"有効期限: {expStr}(残り {rem} 日)\n" +
            $"秘密鍵チェック: {keyStatus}";
        ManualCertPreviewColor = keyError || rem <= 0 ? "#FECACA" : (rem < 30 ? "#FDE68A" : "#86EFAC");
    }

    /// <summary>
    /// [ClearManualCertError] 手動インポートタブ内インライン検証エラー表示を消去します。
    /// </summary>
    private void ClearManualCertError() => ManualCertErrorMessage = string.Empty;

    /// <summary>
    /// [SetManualCertErrors] 複数のエラーメッセージを箇条書き（・...）形式で手動インポートタブ上部へ表示します。
    /// </summary>
    /// <param name="errors">表示するエラーメッセージ一覧。</param>
    private void SetManualCertErrors(IEnumerable<string> errors)
    {
        string[] lines = errors
            .Select(e => (e ?? string.Empty).Trim().TrimStart('・', '•').Trim())
            .Where(e => !string.IsNullOrEmpty(e))
            .Distinct(StringComparer.Ordinal)
            .Select(e => $"・{e}")
            .ToArray();
        ManualCertErrorMessage = lines.Length == 0 ? string.Empty : string.Join("\n", lines);
    }

    /// <summary>
    /// [ValidateManualCertInputs] 手動インポート入力欄の必須項目および PEM ヘッダー形式を事前検証します。
    /// </summary>
    /// <returns>日本語エラーメッセージ一覧（正常時は空）。</returns>
    private IReadOnlyList<string> ValidateManualCertInputs()
    {
        var errors = new List<string>();
        string name = (CertName ?? string.Empty).Trim();
        string certPem = (CertPem ?? string.Empty).Trim();
        string keyPem = (CertPrivateKeyPem ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(name))
        {
            errors.Add("証明書表示名を入力してください。");
        }
        else if (name.Length > 256)
        {
            errors.Add("証明書表示名は 256 文字以内で入力してください。");
        }

        if (string.IsNullOrEmpty(certPem))
        {
            errors.Add("PEM 証明書を入力してください。");
        }
        else if (!certPem.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
        {
            errors.Add("PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。");
        }

        if (string.IsNullOrEmpty(keyPem))
        {
            errors.Add("PEM 秘密鍵を入力してください。");
        }
        else if (!keyPem.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
        {
            errors.Add("PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。");
        }

        return errors;
    }

    /// <summary>
    /// [UploadCertificateAsync] PEM 形式の手動インポート証明書および秘密鍵を管理 API へ登録します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    [RelayCommand]
    public Task UploadCertificateAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        ClearManualCertError();
        ClearManualCertDuplicateConfirm();
        var validationErrors = new List<string>(ValidateManualCertInputs());
        validationErrors.AddRange(ValidateAutoReloadPathsInput(ManualCertAutoReloadEnabled, ManualCertSourceCertPath, ManualCertSourceKeyPath));
        if (validationErrors.Count > 0)
        {
            SetManualCertErrors(validationErrors);
            return;
        }

        bool affectsMgmt = ManualCertApplyImmediately && IsManagementUsage(ManualCertUsage);
        if (affectsMgmt)
        {
            MarkManagementTlsSwitchPending();
        }

        string? srcCert = string.IsNullOrWhiteSpace(ManualCertSourceCertPath) ? null : ManualCertSourceCertPath.Trim();
        string? srcKey = string.IsNullOrWhiteSpace(ManualCertSourceKeyPath) ? null : ManualCertSourceKeyPath.Trim();
        DesktopCertificateUploadResult res = await _apiClient.UploadCertificateWithResultAsync(
            CertName,
            ManualCertUsage,
            CertPem,
            CertPrivateKeyPem,
            ct,
            isActive: ManualCertApplyImmediately,
            autoReloadEnabled: ManualCertAutoReloadEnabled,
            sourceCertFilePath: srcCert,
            sourceKeyFilePath: srcKey);
        if (!res.Succeeded)
        {
            if (affectsMgmt && !IsManagementTlsCertSwitched)
            {
                _isManagementTlsSwitchPending = false;
                _managementTlsSwitchStartedUtc = null;
            }

            if (res.IsDuplicateConflict && res.DuplicateConflict is not null)
            {
                ShowManualCertDuplicateConfirm(new PendingManualCertUploadRequest(
                    CertName,
                    ManualCertUsage,
                    CertPem,
                    CertPrivateKeyPem,
                    ManualCertApplyImmediately,
                    ManualCertAutoReloadEnabled,
                    srcCert,
                    srcKey,
                    res.DuplicateConflict));
                return;
            }

            IReadOnlyList<string> apiErrors = _apiClient.LastErrorMessages.Count > 0
                ? _apiClient.LastErrorMessages
                : [res.Message ?? _apiClient.LastErrorMessage ?? "証明書のインポートに失敗しました。"];
            SetManualCertErrors(apiErrors);
            return;
        }

        ClearManualCertError();
        ManualCertAutoReloadEnabled = false;
        ManualCertSourceCertPath = string.Empty;
        ManualCertSourceKeyPath = string.Empty;
        CertStatusFeedback = res.Message ?? $"証明書 '{CertName}' をインポートしました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
        if (res.ManagementCertSwitched)
        {
            HandleManagementTlsCertificateSwitched("管理画面の TLS 証明書が切り替わりました。新しい証明書で再接続してください。");
        }

        await LoadCertificatesCoreAsync(loadDraft: false, ct, preserveManagementSwitchBanner: res.ManagementCertSwitched);
    });


    /// <summary>
    /// [ApplyCertificateToFtpsRowAsync] 指定行の証明書を FTPS サーバー用として即時適用します。
    /// </summary>
    [RelayCommand]
    public Task ApplyCertificateToFtpsRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null || !row.CanApplyToFtps ? Task.CompletedTask : ApplyCertificateInternalAsync(row.Id, "Ftps", ct);

    /// <summary>
    /// [ApplyCertificateToMgmtRowAsync] 指定行の証明書を管理画面 HTTPS 用として即時適用します。
    /// </summary>
    [RelayCommand]
    public Task ApplyCertificateToMgmtRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null || !row.CanApplyToManagement ? Task.CompletedTask : ApplyCertificateInternalAsync(row.Id, "ManagementHttps", ct);

    /// <summary>
    /// [ReissueCertificateRowAsync] 指定行の ACME 証明書を新しい秘密鍵で今すぐ更新／再取得します。
    /// </summary>
    [RelayCommand]
    public Task ReissueCertificateRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null
            ? Task.CompletedTask
            : RunSafeAsync(async () =>
            {
                ClearCertErrorDetails();
                IsAcmeVerifying = true;
                AcmeBusyMessage = "ACME 証明書の更新・再取得ジョブを開始しています...";
                CertStatusFeedback = AcmeBusyMessage;
                IsCertFeedbackError = false;
                bool affectsMgmt = row.Raw.IsActiveForManagement || IsManagementUsage(row.Raw.Usage);
                _pendingAcmeJobAppliesManagementTls = affectsMgmt;
                if (affectsMgmt)
                {
                    MarkManagementTlsSwitchPending();
                }
                SelectedProgressCertificateId = row.Id;
                SyncCertificateRowProgressSelection();
                bool startedBackground = false;
                try
                {
                    DesktopAcmeOrderResult? res = await _apiClient.ReissueCertificateAsync(row.Id, applyAfterReissue: true, ct);
                    if (res is null)
                    {
                        if (_apiClient.LastStartedAcmeProgress is { HasProgress: true } started)
                        {
                            startedBackground = string.Equals(started.Status, "Running", StringComparison.OrdinalIgnoreCase);
                            SelectedProgressCertificateId = started.CertificateId ?? row.Id;
                            SyncCertificateRowProgressSelection();
                            ApplyAcmeVerificationProgress(started, allowCompletionReload: false);
                            if (startedBackground)
                            {
                                StartAcmeProgressPolling();
                            }
                            CertStatusFeedback = started.SummaryMessage ?? "バックグラウンドで証明書を更新中です...";
                            IsCertFeedbackError = false;
                            OperationFeedback = CertStatusFeedback;
                            return;
                        }

                        _pendingAcmeJobAppliesManagementTls = false;
                        ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "証明書の再取得に失敗しました。", _apiClient.LastAcmeError);
                        return;
                    }

                    _pendingAcmeJobAppliesManagementTls = false;
                    ClearCertErrorDetails();
                    UpdatePendingDnsChallenges(res.Certificate.Id, res.PendingDnsChallenges);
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
            });

    /// <summary>
    /// [OpenRevokeCertModal] 指定行の ACME 証明書を失効させる確認モーダルを開きます。
    /// </summary>
    [RelayCommand]
    public void OpenRevokeCertModal(CertificateRowItem? row)
    {
        if (row is null) return;
        RevokeTargetCertificateId = row.Id;
        RevokeTargetCertificateName = $"{row.Name} ({row.DomainsDisplay})";
        RevokeSelectedReason = "Unspecified";
        RevokeReissueAfter = false;
        IsCertRevokeModalOpen = true;
    }

    /// <summary>
    /// [CancelRevokeCertModal] 証明書失効確認モーダルを閉じます。
    /// </summary>
    [RelayCommand]
    public void CancelRevokeCertModal()
    {
        IsCertRevokeModalOpen = false;
        RevokeTargetCertificateId = null;
    }

    /// <summary>
    /// [ConfirmRevokeCertModalAsync] 失効理由・再取得設定で CA への証明書失効 (Revoke) を実行し、管理画面証明書フォールバック時は専用切替通知を表示します。
    /// </summary>
    [RelayCommand]
    public Task ConfirmRevokeCertModalAsync(CancellationToken ct = default)
    {
        if (RevokeTargetCertificateId is not { } targetId)
        {
            return Task.CompletedTask;
        }

        string reason = RevokeSelectedReason;
        bool reissueAfter = RevokeReissueAfter;
        CertificateRowItem? targetRow = CertificateRows.FirstOrDefault(r => r.Id == targetId);
        bool affectsMgmt = targetRow is not null
            && (targetRow.Raw.IsActiveForManagement || (reissueAfter && IsManagementUsage(targetRow.Raw.Usage)));
        IsCertRevokeModalOpen = false;
        RevokeTargetCertificateId = null;

        return RunSafeAsync(async () =>
        {
            ClearCertErrorDetails();
            if (affectsMgmt)
            {
                MarkManagementTlsSwitchPending();
            }

            DesktopCertificateRevokeResult? res = await _apiClient.RevokeCertificateAsync(
                targetId,
                reason,
                reissueAfter,
                applyAfterReissue: true,
                ct);
            if (res is null)
            {
                if (IsManagementTlsCertSwitched)
                {
                    return;
                }
                if (affectsMgmt)
                {
                    _isManagementTlsSwitchPending = false;
                    _managementTlsSwitchStartedUtc = null;
                }
                ApplyAcmeFailureFeedback(_apiClient.LastErrorMessage ?? "証明書の失効 (Revoke) に失敗しました。", _apiClient.LastAcmeError);
                return;
            }

            ClearCertErrorDetails();
            if (res.ReissuedCertificate is not null && res.PendingDnsChallenges.Count > 0)
            {
                UpdatePendingDnsChallenges(res.ReissuedCertificate.Id, res.PendingDnsChallenges);
            }

            if (res.ManagementCertSwitched)
            {
                string switchDetail = string.IsNullOrWhiteSpace(res.FallbackManagementCertificateName)
                    ? "管理画面の TLS 証明書がフォールバック証明書へ切り替わりました。"
                    : $"管理画面の TLS 証明書がフォールバック証明書 '{res.FallbackManagementCertificateName}' へ切り替わりました。";
                HandleManagementTlsCertificateSwitched(switchDetail);
                CertStatusFeedback = res.Message;
                IsCertFeedbackError = false;
                OperationFeedback = res.Message;
                return;
            }

            if (affectsMgmt && !IsManagementTlsCertSwitched)
            {
                _isManagementTlsSwitchPending = false;
                _managementTlsSwitchStartedUtc = null;
            }

            string feedback = res.Message;
            if (res.FallbackApplied &&
                !string.IsNullOrWhiteSpace(res.FallbackFtpsCertificateName) &&
                !feedback.Contains(res.FallbackFtpsCertificateName, StringComparison.Ordinal))
            {
                feedback += $"(FTPS フォールバック先: {res.FallbackFtpsCertificateName})";
            }

            CertStatusFeedback = feedback;
            IsCertFeedbackError = false;
            OperationFeedback = feedback;
            await LoadCertificatesCoreAsync(loadDraft: false, ct);
        });
    }

    /// <summary>
    /// [DeleteCertificateRowAsync] 指定行の非アクティブまたは失効済み証明書を削除します。
    /// </summary>
    [RelayCommand]
    public Task DeleteCertificateRowAsync(CertificateRowItem? row, CancellationToken ct = default)
        => row is null
            ? Task.CompletedTask
            : RunSafeAsync(async () =>
            {
                bool ok = await _apiClient.DeleteCertificateAsync(row.Id, ct);
                if (!ok)
                {
                    CertStatusFeedback = _apiClient.LastErrorMessage ?? "証明書の削除に失敗しました。";
                    IsCertFeedbackError = true;
                    OperationFeedback = CertStatusFeedback;
                    return;
                }

                CertStatusFeedback = $"証明書 '{row.Name}' を削除しました。";
                IsCertFeedbackError = false;
                OperationFeedback = CertStatusFeedback;
                await LoadCertificatesCoreAsync(loadDraft: false, ct);
            });

    /// <summary>
    /// [CopyDnsTextAsync] DNS-01 待機パネルのレコード名または TXT 値をクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyDnsTextAsync(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(value);
        }

        CertStatusFeedback = $"コピーしました: {value}";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
    }

    /// <summary>
    /// [CopyPendingDnsBind9Async] DNS-01 待機中 TXT レコードの BIND9 ゾーンファイル形式文字列をクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyPendingDnsBind9Async()
    {
        if (string.IsNullOrWhiteSpace(PendingDnsBind9ZoneText)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(PendingDnsBind9ZoneText);
        }

        CertStatusFeedback = "BIND9 ゾーンファイル形式の TXT レコードをコピーしました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
    }

    /// <summary>
    /// [CopyPendingDnsDigAsync] 反映確認用の dig コマンド例をクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyPendingDnsDigAsync()
    {
        if (string.IsNullOrWhiteSpace(PendingDnsDigVerifyCommand)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(PendingDnsDigVerifyCommand);
        }

        CertStatusFeedback = "反映確認用 dig コマンドをコピーしました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
    }

    /// <summary>
    /// [CopyCertErrorDetailsAsync] 表示中の ACME 検証エラー詳細ログをクリップボードへコピーします。
    /// </summary>
    [RelayCommand]
    public async Task CopyCertErrorDetailsAsync()
    {
        if (string.IsNullOrWhiteSpace(CertErrorDetailsText)) return;
        if (CopyToClipboardAsync is not null)
        {
            await CopyToClipboardAsync(CertErrorDetailsText);
        }

        OperationFeedback = "検証エラー詳細ログをクリップボードへコピーしました。";
    }

    /// <summary>
    /// [ClearCertErrorDetails] ACME 詳細エラーログ表示をリセットして非表示にします。
    /// </summary>
    private void ClearCertErrorDetails()
    {
        HasCertErrorDetails = false;
        CertErrorDetailsText = string.Empty;
        IsCertErrorDetailsExpanded = false;
    }

    /// <summary>
    /// [ApplyAcmeFailureFeedback] ACME 操作失敗時の要約赤バナーおよび詳細診断ログ表示を更新します。
    /// </summary>
    /// <param name="fallbackMessage">フォールバック用エラーメッセージ。</param>
    /// <param name="err">サーバーまたはクライアントが保持する構造化エラー情報。</param>
    private void ApplyAcmeFailureFeedback(string fallbackMessage, DesktopAcmeOperationError? err)
    {
        string summary = !string.IsNullOrWhiteSpace(err?.Message) ? err.Message : fallbackMessage;
        CertStatusFeedback = summary;
        IsCertFeedbackError = true;
        OperationFeedback = summary;

        if (err is null)
        {
            ClearCertErrorDetails();
            return;
        }

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(err.TargetDomain))
            sb.AppendLine($"対象ドメイン      : {err.TargetDomain}");
        if (!string.IsNullOrWhiteSpace(err.ExpectedTxtRecordName))
            sb.AppendLine($"期待 TXT レコード : {err.ExpectedTxtRecordName}");
        if (!string.IsNullOrWhiteSpace(err.ExpectedTxtValue))
            sb.AppendLine($"期待 TXT 値       : {err.ExpectedTxtValue}");
        if (!string.IsNullOrWhiteSpace(err.AcmeStatus))
            sb.AppendLine($"ACME ステータス   : {err.AcmeStatus}");
        if (!string.IsNullOrWhiteSpace(err.AcmeErrorType))
            sb.AppendLine($"CA エラー種別     : {err.AcmeErrorType}");
        if (!string.IsNullOrWhiteSpace(err.AcmeErrorDetail))
            sb.AppendLine($"CA エラー詳細     : {err.AcmeErrorDetail}");
        if (err.DiagnosticLogs is { Count: > 0 })
        {
            if (sb.Length > 0) sb.AppendLine();
            sb.AppendLine("--- 時系列診断ログ ---");
            foreach (string line in err.DiagnosticLogs)
            {
                sb.AppendLine(line);
            }
        }

        string formatted = sb.ToString().TrimEnd();
        CertErrorDetailsText = formatted;
        HasCertErrorDetails = !string.IsNullOrWhiteSpace(formatted);
    }


    private Task ApplyCertificateInternalAsync(Guid certId, string usage, CancellationToken ct) => RunSafeAsync(async () =>
    {
        bool affectsMgmt = IsManagementUsage(usage);
        if (affectsMgmt)
        {
            MarkManagementTlsSwitchPending();
        }

        bool ok = await _apiClient.ApplyCertificateAsync(certId, usage, ct);
        if (!ok)
        {
            if (affectsMgmt && !IsManagementTlsCertSwitched)
            {
                _isManagementTlsSwitchPending = false;
                _managementTlsSwitchStartedUtc = null;
            }
            CertStatusFeedback = _apiClient.LastErrorMessage ?? "証明書の適用に失敗しました。";
            IsCertFeedbackError = true;
            OperationFeedback = CertStatusFeedback;
            return;
        }

        CertStatusFeedback = $"証明書を {usage} へ適用しました。";
        IsCertFeedbackError = false;
        OperationFeedback = CertStatusFeedback;
        await LoadCertificatesCoreAsync(loadDraft: false, ct, preserveManagementSwitchBanner: affectsMgmt);
    });


    /// <summary>
    /// [SyncCertificateRowProgressSelection] 証明書一覧テーブル各行の進捗ラジオ選択状態（IsProgressSelected）を同期します。
    /// </summary>
    private void SyncCertificateRowProgressSelection()
    {
        for (int i = 0; i < CertificateRows.Count; i++)
        {
            CertificateRowItem row = CertificateRows[i];
            bool selected = SelectedProgressCertificateId is { } sid && row.Id == sid;
            if (row.IsProgressSelected != selected)
            {
                CertificateRows[i] = row with { IsProgressSelected = selected };
            }
        }
    }

    /// <summary>
    /// [RebuildCertificateDisplays] 保持中の証明書概要データへ現在の displayTimeZone を適用し上段カードと一覧を再構築します。
    /// </summary>
    private void RebuildCertificateDisplays()
    {
        if (_lastCertOverview is null) return;

        ApplyActiveCard(_lastCertOverview.ActiveFtps, isFtps: true);
        ApplyActiveCard(_lastCertOverview.ActiveManagement, isFtps: false);

        Guid? activeFtpsId = _lastCertOverview.ActiveFtps?.CertificateId;
        Guid? activeMgmtId = _lastCertOverview.ActiveManagement?.CertificateId;

        CertificateRows.Clear();
        foreach (DesktopCertificateDetail c in _lastCertOverview.Items)
        {
            bool isAppliedFtps = activeFtpsId.HasValue ? c.Id == activeFtpsId.Value : c.IsActiveForFtps;
            bool isAppliedMgmt = activeMgmtId.HasValue ? c.Id == activeMgmtId.Value : c.IsActiveForManagement;
            var usageTags = new List<string>();
            if (c.IsActiveForFtps) usageTags.Add("FTPS適用中");
            if (c.IsActiveForManagement) usageTags.Add("管理画面適用中");
            string usageDisplay = usageTags.Count > 0 ? string.Join(" / ", usageTags) : c.Usage;
            string domains = c.Domains.Count > 0 ? string.Join(", ", c.Domains) : (string.IsNullOrWhiteSpace(c.Subject) ? "-" : c.Subject);
            string method = string.Equals(c.SourceType, "Acme", StringComparison.OrdinalIgnoreCase)
                ? $"ACME ({c.AcmeProvider ?? "-"} / {c.ChallengeType ?? "-"})"
                : "手動インポート";
            string exp = FormatUiDateTime(c.NotAfterUtc, "yyyy/MM/dd HH:mm:ss");
            (string remText, string remFg, string remBg) = FormatRemainingDaysBadge(c.RemainingDays, c.Status);
            (string stLabel, string stFg, string stBg) = FormatCertStatusBadge(c.Status);
            bool canApply = c.Status is not ("Revoked" or "PendingChallenge");
            bool isAcme = string.Equals(c.SourceType, "Acme", StringComparison.OrdinalIgnoreCase);
            bool isManual = !isAcme;
            bool canSelectProg = isAcme || c.HasVerificationProgress;
            bool isProgSelected = SelectedProgressCertificateId is { } sid && sid == c.Id;
            string autoBadge = isManual
                ? (c.AutoReloadEnabled ? "ファイル監視: 有効 (6時間 / 期限24時間以内10分)" : "ファイル監視: 無効")
                : string.Empty;
            string autoPaths = isManual && (!string.IsNullOrWhiteSpace(c.SourceCertFilePath) || !string.IsNullOrWhiteSpace(c.SourceKeyFilePath))
                ? $"証明書: {c.SourceCertFilePath ?? "-"} / 秘密鍵: {c.SourceKeyFilePath ?? "-"}"
                : string.Empty;
            string autoLastCheck = isManual && c.LastAutoReloadCheckAtUtc is { } lastChk
                ? $"最終確認: {FormatUiDateTime(lastChk, "yyyy/MM/dd HH:mm:ss")}"
                : string.Empty;
            string autoLastErr = isManual && !string.IsNullOrWhiteSpace(c.LastAutoReloadError)
                ? $"直近エラー: {c.LastAutoReloadError}"
                : string.Empty;
            bool canEditAuto = isManual && c.Status != "Revoked";
            bool canCheckAuto = canEditAuto && !string.IsNullOrWhiteSpace(c.SourceCertFilePath) && !string.IsNullOrWhiteSpace(c.SourceKeyFilePath);

            CertificateRows.Add(new CertificateRowItem(
                Id: c.Id,
                Name: c.Name,
                UsageDisplay: usageDisplay,
                DomainsDisplay: domains,
                IssuerDisplay: string.IsNullOrWhiteSpace(c.Issuer) ? "-" : c.Issuer,
                MethodDisplay: method,
                ExpirationDisplay: exp,
                RemainingBadgeText: remText,
                RemainingBadgeColor: remFg,
                RemainingBadgeBackground: remBg,
                StatusLabel: stLabel,
                StatusBadgeColor: stFg,
                StatusBadgeBackground: stBg,
                CanApply: canApply,
                CanCompleteDns01: isAcme && c.Status == "PendingChallenge",
                CanReissue: isAcme && c.Status != "PendingChallenge",
                CanRevoke: isAcme && c.Status != "Revoked",
                CanDelete: (!(c.IsActiveForFtps || c.IsActiveForManagement)) || c.Status == "Revoked",
                Raw: c,
                HasVerificationProgress: c.HasVerificationProgress,
                VerificationStatus: c.VerificationStatus,
                CanSelectProgress: canSelectProg,
                IsProgressSelected: isProgSelected,
                IsActiveForFtps: isAppliedFtps,
                IsActiveForManagement: isAppliedMgmt,
                IsManualCert: isManual,
                AutoReloadEnabled: c.AutoReloadEnabled,
                AutoReloadBadgeText: autoBadge,
                AutoReloadPathsText: autoPaths,
                AutoReloadLastCheckText: autoLastCheck,
                AutoReloadLastErrorText: autoLastErr,
                CanEditAutoReload: canEditAuto,
                CanCheckAutoReloadNow: canCheckAuto));
        }

        DesktopCertificateDetail? pending = _lastCertOverview.Items.FirstOrDefault(i => i.Status == "PendingChallenge" && i.PendingDnsChallenges.Count > 0);
        if (pending is not null)
        {
            UpdatePendingDnsChallenges(pending.Id, pending.PendingDnsChallenges);
        }

        HasNoCertificates = CertificateRows.Count == 0;
        CertificatesEmptyMessage = HasNoCertificates
            ? "登録済み証明書はありません(上段の既定自己署名証明書で稼働中)"
            : string.Empty;
    }

    private void ApplyActiveCard(DesktopActiveCertificateCard? card, bool isFtps)
    {
        string name = card?.Name ?? "未設定";
        string domains = card is not null
            ? (card.Domains.Count > 0 ? string.Join(", ", card.Domains) : (string.IsNullOrWhiteSpace(card.Subject) ? "-" : card.Subject))
            : "-";
        string issuer = card?.Issuer ?? "-";
        string expiry = card?.NotAfterUtc is { } dt ? FormatUiDateTime(dt, "yyyy/MM/dd HH:mm:ss") : "-";
        (string remText, string remColor, _) = card is not null
            ? FormatRemainingDaysBadge(card.RemainingDays, card.Status)
            : ("-", "#94A3B8", "#1E293B");
        string sourceLabel = card is null
            ? "-"
            : card.IsFallbackSelfSigned
                ? "自己署名 (既定)"
                : card.SourceType == "Acme" ? "ACME" : "手動";

        if (isFtps)
        {
            FtpsActiveCertName = name;
            FtpsActiveCertDomains = domains;
            FtpsActiveCertIssuer = issuer;
            FtpsActiveCertExpiry = expiry;
            FtpsActiveCertRemainingText = remText;
            FtpsActiveCertRemainingColor = remColor;
            FtpsActiveCertSourceLabel = sourceLabel;
            CanFallbackFtpsToDefaultSelfSigned = card is not null && !card.IsFallbackSelfSigned;
            if (!CanFallbackFtpsToDefaultSelfSigned) IsFtpsFallbackConfirmOpen = false;
        }
        else
        {
            MgmtActiveCertName = name;
            MgmtActiveCertDomains = domains;
            MgmtActiveCertIssuer = issuer;
            MgmtActiveCertExpiry = expiry;
            MgmtActiveCertRemainingText = remText;
            MgmtActiveCertRemainingColor = remColor;
            MgmtActiveCertSourceLabel = sourceLabel;
            CanFallbackMgmtToDefaultSelfSigned = card is not null && !card.IsFallbackSelfSigned;
            if (!CanFallbackMgmtToDefaultSelfSigned) IsMgmtFallbackConfirmOpen = false;
        }
    }

    private static (string Text, string Foreground, string Background) FormatRemainingDaysBadge(int days, string status)
    {
        if (status == "Revoked") return ("失効済", "#FECACA", "#7F1D1D");
        if (status == "PendingChallenge") return ("認証待機中", "#FDE68A", "#78350F");
        if (days <= 0 || status == "Expired") return ($"期限切れ ({days}日)", "#FECACA", "#7F1D1D");
        if (days < 30) return ($"残り {days} 日 (更新推奨)", "#FDE68A", "#78350F");
        return ($"残り {days} 日", "#86EFAC", "#064E3B");
    }

    private static (string Label, string Foreground, string Background) FormatCertStatusBadge(string status) => status switch
    {
        "Active" => ("適用中", "#86EFAC", "#064E3B"),
        "PendingChallenge" => ("待機中", "#FDE68A", "#78350F"),
        "Revoked" => ("失効済", "#FECACA", "#7F1D1D"),
        "Expired" => ("期限切れ", "#FECACA", "#7F1D1D"),
        _ => ("待機 / 非適用", "#CBD5E1", "#1E293B"),
    };

}
