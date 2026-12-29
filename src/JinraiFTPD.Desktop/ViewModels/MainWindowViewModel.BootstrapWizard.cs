// ============================================================================
// ファイル名 : MainWindowViewModel.BootstrapWizard.cs
// 機能概要   : 初回ブートストラップ・6 ステップ初期セットアップウィザードロジック
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Security.Cryptography;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// 初回ブートストラップ・6 ステップ初期セットアップウィザードロジック
/// </summary>
public sealed partial class MainWindowViewModel
{
    // SCR-002 Bootstrap
    [ObservableProperty]
    private string _bootstrapTokenInput = string.Empty;

    [ObservableProperty]
    private string _bootstrapUsername = "superadmin";

    [ObservableProperty]
    private string _bootstrapPassword = string.Empty;

    [ObservableProperty]
    private string _bootstrapTotpSecret = string.Empty;

    [ObservableProperty]
    private string _bootstrapOtpauthUri = string.Empty;

    [ObservableProperty]
    private string _bootstrapRecoveryCodesText = string.Empty;

    [ObservableProperty]
    private Bitmap? _bootstrapQrCodeBitmap;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBootstrapStep1))]
    [NotifyPropertyChangedFor(nameof(IsStep1TotpPending))]
    private bool _isBootstrapCompleted;

    [ObservableProperty]
    private string _bootstrapVerifyTotpCode = string.Empty;

    public bool IsBootstrapStep1 => !IsBootstrapCompleted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetupStep1))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep2))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep3))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep4))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep5))]
    [NotifyPropertyChangedFor(nameof(IsSetupStep6))]
    [NotifyPropertyChangedFor(nameof(SetupStepIndicatorText))]
    private int _setupStep = 1;

    public bool IsSetupStep1 => SetupStep == 1;
    public bool IsSetupStep2 => SetupStep == 2;
    public bool IsSetupStep3 => SetupStep == 3;
    public bool IsSetupStep4 => SetupStep == 4;
    public bool IsSetupStep5 => SetupStep == 5;
    public bool IsSetupStep6 => SetupStep == 6;
    public string SetupStepIndicatorText => $"Step {SetupStep}/6";

    [ObservableProperty] private string _setupAdminGroupName = "ftp-admins";
    [ObservableProperty] private string _setupUserGroupName = "ftp-users";

    [ObservableProperty] private string _setupFtpUsername = "ftpadmin";
    [ObservableProperty] private string _setupFtpPassword = string.Empty;
    [ObservableProperty] private string _setupFtpLevel = "Root";
    [ObservableProperty] private DesktopFtpGroup? _setupFtpSelectedGroup;

    [ObservableProperty] private string _setupMountVirtualPath = "/";
    [ObservableProperty] private string _setupMountPhysicalPaths = @"D:\ftproot";
    [ObservableProperty] private bool _setupAutoCreateDir = true;
    [ObservableProperty] private DesktopFtpUser? _setupOwnerUser;
    [ObservableProperty] private DesktopFtpGroup? _setupOwnerGroup;
    [ObservableProperty] private bool _setupOwnerRead = true;
    [ObservableProperty] private bool _setupOwnerWrite = true;
    [ObservableProperty] private bool _setupOwnerDelete = true;
    [ObservableProperty] private bool _setupOwnerList = true;
    [ObservableProperty] private bool _setupGroupRead = true;
    [ObservableProperty] private bool _setupGroupWrite = true;
    [ObservableProperty] private bool _setupGroupDelete;
    [ObservableProperty] private bool _setupGroupList = true;
    [ObservableProperty] private bool _setupOtherRead = true;
    [ObservableProperty] private bool _setupOtherWrite;
    [ObservableProperty] private bool _setupOtherDelete;
    [ObservableProperty] private bool _setupOtherList = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetupAutoCert))]
    private bool _setupUseCustomCert;
    public bool IsSetupAutoCert { get => !SetupUseCustomCert; set => SetupUseCustomCert = !value; }
    [ObservableProperty] private string _setupCertName = "Custom FTPS Cert";
    [ObservableProperty] private string _setupCertPfxBase64 = string.Empty;
    [ObservableProperty] private string _setupCertPfxPassword = string.Empty;
    [ObservableProperty] private string _setupCertPem = string.Empty;
    [ObservableProperty] private string _setupCertKeyPem = string.Empty;

    [ObservableProperty] private int _setupFtpPort = 21;
    [ObservableProperty] private int _setupPasvMin = 50000;
    [ObservableProperty] private int _setupPasvMax = 50100;
    [ObservableProperty] private string _setupPasvExternalIp = string.Empty;
    [ObservableProperty] private int _setupMaxConnections = 100;
    [ObservableProperty] private int _setupIdleTimeoutSeconds = 300;
    [ObservableProperty] private string _setupSummaryBanner = string.Empty;

    private Guid _setupAdminGroupId;
    private Guid _setupFtpUserId;
    private Guid _setupMountId;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep1TotpPending))]
    private bool _isStep1Authenticated;

    /// <summary>Step 1 において TOTP 検証が未完了であるかどうかを返します。</summary>
    public bool IsStep1TotpPending => IsBootstrapCompleted && !IsStep1Authenticated;

    /// <summary>Step 1 完了後に Step 2 へ進むボタンの表示ラベルを返します。</summary>
    public string SetupStep1NextButtonText => "次へ(Step 2: FTP 初期グループ作成) >";


    /// <summary>
    /// [CheckBootstrapAndNavigateAsync] サーバーの初期化状態を確認し、状態に応じた初期画面へ遷移します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：通信失敗時は未接続状態へ遷移し、エラーメッセージをフィードバックへ設定します。
    /// </remarks>
    public async Task CheckBootstrapAndNavigateAsync(CancellationToken ct = default)
    {
        try
        {
            DesktopBootstrapStatus? status = await _apiClient.GetBootstrapStatusInfoAsync(ct);
            if (status?.IsInitialized == false)
            {
                RecordConnectedServerHistory(ConnectedServerUrl);
                ResetServerPasskeyLoginState();
                IsServerConnected = true;
                IsConnectionLost = false;
                IsInitialized = false;
                IsAuthenticated = false;
                RefreshNavigationItems();
                TryPresetLocalBootstrapToken();
                NavigateToScreenId("SCR-002");
                ApplyHealthDisplay(true, true);
                OperationFeedback = "未初期化のため初回セットアップへ遷移しました。";
                UpdateHealthPollingLoop();
            }
            else if (status?.IsInitialized == true)
            {
                RecordConnectedServerHistory(ConnectedServerUrl);
                IsServerConnected = true;
                IsConnectionLost = false;
                IsInitialized = true;
                IsMfaRequired = false;
                HasPasskeys = false;
                PendingMfaToken = null;
                ServerHasPasskeys = status.HasPasskeys;
                UpdatePasskeyAvailability();
                RefreshNavigationItems();
                ApplyHealthDisplay(true, true);
                if (!IsAuthenticated)
                {
                    NavigateToScreenId("SCR-003");
                }
                UpdateHealthPollingLoop();
            }
            else
            {
                ResetServerPasskeyLoginState();
                IsServerConnected = false;
                IsConnectionLost = false;
                IsAuthenticated = false;
                UpdateDashboardPollingLoop();
                UpdateHealthPollingLoop();
                RefreshNavigationItems();
                NavigateToScreenId("SCR-001");
                ApplyHealthDisplay(false, false);
                OperationFeedback = "サーバー状態の取得に失敗しました。接続先を確認してください。";
            }
        }
        catch (Exception ex)
        {
            ResetServerPasskeyLoginState();
            IsServerConnected = false;
            IsConnectionLost = false;
            IsAuthenticated = false;
            UpdateDashboardPollingLoop();
            UpdateHealthPollingLoop();
            RefreshNavigationItems();
            NavigateToScreenId("SCR-001");
            ApplyHealthDisplay(false, false);
            OperationFeedback = $"サーバー未接続: {ex.Message}";
        }
    }

    /// <summary>
    /// [TryPresetLocalBootstrapToken] ローカルに配置された bootstrap.token ファイルから初回トークンの自動読み込みを試みます。
    /// </summary>
    /// <remarks>
    /// 注意点：既に入力がある場合は上書きせず、読み取り権限エラー等は無視します。
    /// </remarks>
    private void TryPresetLocalBootstrapToken()
    {
        if (!string.IsNullOrWhiteSpace(BootstrapTokenInput))
        {
            return;
        }

        string[] candidates =
        [
            Path.Combine(Directory.GetCurrentDirectory(), "data", "bootstrap.token"),
            Path.Combine(AppContext.BaseDirectory, "data", "bootstrap.token"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "JinraiFTPD", "data", "bootstrap.token"),
            "/var/lib/jinraiftpd/bootstrap.token",
        ];

        foreach (string path in candidates)
        {
            try
            {
                if (File.Exists(path))
                {
                    BootstrapTokenInput = File.ReadAllText(path).Trim();
                    return;
                }
            }
            catch
            {
                // Ignore read failure if permission restricted
            }
        }
    }

    /// <summary>

    /// <summary>
    /// [BootstrapAsync] 初回スーパー管理者登録とTOTP・リカバリーコード生成を実行します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：成功時は QR コードビットマップとシークレットをプロパティへ設定します。
    /// </remarks>
    [RelayCommand]
    public Task BootstrapAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        DesktopBootstrapResult res = await _apiClient.BootstrapAsync(BootstrapTokenInput, BootstrapUsername, BootstrapPassword, ct);
        if (res.Success)
        {
            BootstrapTotpSecret = res.TotpSecretBase32 ?? string.Empty;
            BootstrapOtpauthUri = res.OtpauthUri ?? string.Empty;
            BootstrapRecoveryCodesText = string.Join(Environment.NewLine, res.RecoveryCodes);
            BootstrapQrCodeBitmap = DecodeQrDataUrl(res.QrCodeDataUrl);
            IsStep1Authenticated = false;
            IsBootstrapCompleted = true;
            OperationFeedback = "Step 1 が完了しました。認証アプリで QR コードを登録し、6桁コードで疎通確認してください。";
        }
        else
        {
            OperationFeedback = res.ErrorMessage ?? "初回セットアップに失敗しました。";
        }
    });

    /// <summary>
    /// [DecodeQrDataUrl] PNGデータURL形式の文字列からAvalonia用Bitmapを生成します。
    /// </summary>
    /// <param name="dataUrl">Base64エンコードされたQRコードデータURL。</param>
    /// <returns>デコードされた Bitmap、または入力が空の場合は null。</returns>
    /// <remarks>
    /// 注意点：不正なBase64文字列の場合は FormatException が発生する可能性があります。
    /// </remarks>
    private static Bitmap? DecodeQrDataUrl(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl))
        {
            return null;
        }

        const string prefix = "data:image/png;base64,";
        string base64 = dataUrl.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? dataUrl[prefix.Length..]
            : dataUrl;

        byte[] pngBytes = Convert.FromBase64String(base64);
        using var ms = new MemoryStream(pngBytes);
        return new Bitmap(ms);
    }

    /// <summary>
    /// [VerifyBootstrapMfaAndLoginAsync] 初回セットアップ後の TOTP コードを検証して認証セッションを確立し、Step 2(FTP 初期グループ作成)へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：検証成功後はパスワードおよび一時入力コードをクリアし、直接 Step 2 へ遷移します。すでに検証済みの場合は再ログインせず冪等に Step 2 へ進みます。
    /// </remarks>
    [RelayCommand]
    public Task VerifyBootstrapMfaAndLoginAsync(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (IsStep1Authenticated)
        {
            SetupStep = 2;
            OperationFeedback = "TOTP 認証は完了済みです。Step 2/6 へ進みました。";
            return;
        }

        if (string.IsNullOrWhiteSpace(BootstrapVerifyTotpCode))
        {
            OperationFeedback = "認証アプリに表示された 6 桁の TOTP コードを入力してください。";
            return;
        }

        AuthSessionResult loginRes = await _apiClient.LoginAsync(BootstrapUsername, BootstrapPassword, ct);
        if (!loginRes.Success)
        {
            OperationFeedback = loginRes.ErrorMessage ?? "ログイン検証に失敗しました。";
            return;
        }

        if (loginRes.RequiresMfa)
        {
            if (string.IsNullOrEmpty(loginRes.MfaToken))
            {
                OperationFeedback = "MFA トークンが取得できませんでした。";
                return;
            }

            AuthSessionResult totpRes = await _apiClient.VerifyTotpAsync(loginRes.MfaToken, BootstrapVerifyTotpCode.Trim(), ct);
            if (!totpRes.Success)
            {
                OperationFeedback = totpRes.ErrorMessage ?? "6 桁 TOTP コードの検証に失敗しました。コードを確認して再試行してください。";
                return;
            }

            CurrentUsername = totpRes.Username ?? BootstrapUsername;
            CurrentRole = totpRes.Role ?? "SuperAdmin";
        }
        else
        {
            CurrentUsername = loginRes.Username ?? BootstrapUsername;
            CurrentRole = loginRes.Role ?? "SuperAdmin";
        }

        BootstrapPassword = string.Empty;
        BootstrapVerifyTotpCode = string.Empty;
        IsStep1Authenticated = true;
        SetupStep = 2;
        OperationFeedback = "TOTP 認証の設定が完了しました。Step 2/6(FTP 初期グループ作成)へ進みました。";
    });

    /// <summary>
    /// [SetupGoBack] 初期セットアップウィザードのステップを1つ戻します。Step 1 へ戻る場合は TOTP 検証済み状態を維持します。
    /// </summary>
    /// <remarks>
    /// 注意点：SetupStep が 1 以下の場合は変更しません。
    /// </remarks>
    [RelayCommand]
    public void SetupGoBack()
    {
        if (SetupStep > 1)
        {
            SetupStep--;
            OperationFeedback = $"Step {SetupStep}/6 に戻りました。";
        }
    }

    /// <summary>
    /// [SetupGoForwardFromStep1] Step 1 認証済みの場合に初期セットアップウィザードの Step 2 へ進みます。
    /// </summary>
    /// <remarks>
    /// 注意点：IsStep1Authenticated が false の場合は遷移しません。
    /// </remarks>
    [RelayCommand]
    public void SetupGoForwardFromStep1()
    {
        if (IsStep1Authenticated)
        {
            SetupStep = 2;
            OperationFeedback = "Step 2/6 へ進みました。";
        }
    }

    /// <summary>
    /// [SubmitSetupStep2Async] 初期セットアップStep 2としてFTP管理グループ・一般グループを作成または取得し、Step 3へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：同名グループが既存の場合は再利用し、グループ一覧を更新します。
    /// </remarks>
    [RelayCommand]
    public Task SubmitSetupStep2Async(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(SetupAdminGroupName) || string.IsNullOrWhiteSpace(SetupUserGroupName))
        {
            OperationFeedback = "FTP管理グループ名とFTP一般グループ名を入力してください。";
            return;
        }

        IReadOnlyList<DesktopFtpGroup> existingGroups = await _apiClient.GetGroupsAsync(ct);
        string adminName = SetupAdminGroupName.Trim();
        string userName = SetupUserGroupName.Trim();

        DesktopFtpGroup? adminGrp = existingGroups.FirstOrDefault(g => string.Equals(g.Name, adminName, StringComparison.OrdinalIgnoreCase))
            ?? await _apiClient.CreateGroupReturningAsync(adminName, "FTP Administrators", ct);
        if (adminGrp is null)
        {
            OperationFeedback = _apiClient.LastErrorMessage ?? "FTP管理グループの作成に失敗しました。";
            return;
        }

        DesktopFtpGroup? userGrp = existingGroups.FirstOrDefault(g => string.Equals(g.Name, userName, StringComparison.OrdinalIgnoreCase))
            ?? await _apiClient.CreateGroupReturningAsync(userName, "FTP Standard Users", ct);
        if (userGrp is null)
        {
            OperationFeedback = _apiClient.LastErrorMessage ?? "FTP一般グループの作成に失敗しました。";
            return;
        }

        _setupAdminGroupId = adminGrp.Id;
        IReadOnlyList<DesktopFtpGroup> groups = await _apiClient.GetGroupsAsync(ct);
        Groups.Clear();
        foreach (DesktopFtpGroup g in groups) Groups.Add(g);
        SetupFtpSelectedGroup = Groups.FirstOrDefault(g => g.Id == _setupAdminGroupId);
        SetupStep = 3;
        OperationFeedback = "Step 2 が完了しました。Step 3 で FTP 管理ユーザーを作成してください。";
    });

    /// <summary>
    /// [AutoGenSetupFtpPassword] 初期セットアップ用の14文字ランダムFTPパスワードを生成します。
    /// </summary>
    /// <remarks>
    /// 注意点：暗号論的乱数生成器を使用して SetupFtpPassword を上書きします。
    /// </remarks>
    [RelayCommand]
    public void AutoGenSetupFtpPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%";
        Span<char> buf = stackalloc char[14];
        for (int i = 0; i < buf.Length; i++) buf[i] = chars[RandomNumberGenerator.GetInt32(chars.Length)];
        SetupFtpPassword = new string(buf);
    }

    /// <summary>
    /// [SubmitSetupStep3Async] 初期セットアップStep 3として初期FTP管理ユーザーを作成または更新し、Step 4へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：パスワードは8文字以上が必須です。作成済みユーザーIDがある場合は更新を行います。
    /// </remarks>
    [RelayCommand]
    public Task SubmitSetupStep3Async(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(SetupFtpUsername) || SetupFtpPassword.Length < 8)
        {
            OperationFeedback = "FTPユーザー名と8文字以上のパスワードを入力してください。";
            return;
        }

        Guid? gid = SetupFtpSelectedGroup?.Id ?? (_setupAdminGroupId != Guid.Empty ? _setupAdminGroupId : null);
        DesktopFtpUserUpsert payload = new(
            SetupFtpUsername.Trim(),
            SetupFtpPassword,
            true,
            "/",
            0,
            gid is { } g ? [g] : null,
            string.IsNullOrWhiteSpace(SetupFtpLevel) ? "Root" : SetupFtpLevel.Trim(),
            null,
            0,
            0,
            false,
            false,
            [],
            "Initial FTP Admin");

        if (_setupFtpUserId != Guid.Empty)
        {
            bool updated = await _apiClient.UpdateUserDetailedAsync(_setupFtpUserId, payload, ct);
            if (!updated)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "FTP 管理ユーザーの更新に失敗しました。";
                return;
            }
        }
        else
        {
            DesktopFtpUser? created = await _apiClient.CreateUserDetailedAsync(payload, ct);
            if (created is null)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "FTP 管理ユーザーの作成に失敗しました。";
                return;
            }
            _setupFtpUserId = created.Id;
        }

        IReadOnlyList<DesktopFtpUser> users = await _apiClient.GetUsersAsync(ct);
        Users.Clear();
        foreach (DesktopFtpUser u in users) Users.Add(u);
        SetupOwnerUser = Users.FirstOrDefault(u => u.Id == _setupFtpUserId);
        SetupOwnerGroup = Groups.FirstOrDefault(g => g.Id == _setupAdminGroupId);
        SetupStep = 4;
        OperationFeedback = "Step 3 が完了しました。Step 4 で仮想ルート / の物理パスを設定してください。";
    });

    /// <summary>
    /// [SubmitSetupStep4Async] 初期セットアップStep 4として仮想ルートマウントおよび初期ACLを登録し、Step 5へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：物理パス未入力時は処理を中断し、既存マウントIDがある場合は更新します。
    /// </remarks>
    [RelayCommand]
    public Task SubmitSetupStep4Async(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(SetupMountPhysicalPaths))
        {
            OperationFeedback = "物理パスを入力してください。";
            return;
        }

        string vpath = string.IsNullOrWhiteSpace(SetupMountVirtualPath) ? "/" : SetupMountVirtualPath.Trim();
        DesktopMountUpsert mountReq = new(
            vpath,
            SetupMountPhysicalPaths.Trim(),
            false,
            true,
            SetupOwnerUser?.Id,
            SetupOwnerGroup?.Id,
            BuildMask4(SetupOwnerRead, SetupOwnerWrite, SetupOwnerDelete, SetupOwnerList),
            BuildMask4(SetupGroupRead, SetupGroupWrite, SetupGroupDelete, SetupGroupList),
            BuildMask4(SetupOtherRead, SetupOtherWrite, SetupOtherDelete, SetupOtherList),
            0,
            0,
            0,
            false,
            SetupAutoCreateDir);

        if (_setupMountId != Guid.Empty)
        {
            bool updated = await _apiClient.UpdateMountDetailedAsync(_setupMountId, mountReq, ct);
            if (!updated)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "仮想ルートマウントの更新に失敗しました。";
                return;
            }
        }
        else
        {
            DesktopMount? created = await _apiClient.CreateMountDetailedAsync(mountReq, ct);
            if (created is null)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "仮想ルートマウントの登録に失敗しました。";
                return;
            }
            _setupMountId = created.Id;
        }

        if (_setupAdminGroupId != Guid.Empty)
        {
            await _apiClient.UpsertAclAsync(vpath, "Group", _setupAdminGroupId, "Allow", 63, ct);
        }

        SetupStep = 5;
        OperationFeedback = "Step 4 が完了しました。Step 5 で FTPS 証明書を設定(またはスキップ)してください。";
    });

    /// <summary>
    /// [SkipSetupStep5] FTPS証明書設定（Step 5）をスキップして Step 6 へ進みます。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public void SkipSetupStep5()
    {
        SetupStep = 6;
        OperationFeedback = "Step 5 をスキップしました。Step 6: ネットワーク設定を確認してください。";
    }

    /// <summary>
    /// [SubmitSetupStep5Async] 初期セットアップStep 5としてカスタムFTPS証明書をアップロードし、Step 6へ進みます。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：SetupUseCustomCert が true の場合のみ証明書アップロードを実行します。
    /// </remarks>
    [RelayCommand]
    public Task SubmitSetupStep5Async(CancellationToken ct = default) => RunSafeAsync(async () =>
    {
        if (SetupUseCustomCert)
        {
            bool ok = await _apiClient.UploadCertificateAsync(
                string.IsNullOrWhiteSpace(SetupCertName) ? "Custom FTPS Cert" : SetupCertName.Trim(),
                "Ftps",
                SetupCertPem,
                SetupCertKeyPem,
                ct,
                string.IsNullOrWhiteSpace(SetupCertPfxBase64) ? null : SetupCertPfxBase64.Trim(),
                string.IsNullOrWhiteSpace(SetupCertPfxPassword) ? null : SetupCertPfxPassword);
            if (!ok)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "証明書のインポートに失敗しました。";
                return;
            }
        }

        SetupStep = 6;
        OperationFeedback = "Step 5 が完了しました。Step 6 でネットワーク設定を確認してください。";
    });

    /// <summary>
    /// [FinishSetupWizardAsync] ネットワーク設定を保存して初期セットアップウィザードを完了します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：完了後は認証済みセッションを適用しダッシュボードへ遷移します。
    /// </remarks>
    [RelayCommand]
    public Task FinishSetupWizardAsync(CancellationToken ct = default) => CompleteSetupStep6Async(skipSettings: false, ct);

    /// <summary>
    /// [SkipSetupStep6Async] ネットワーク設定の保存をスキップして初期セットアップウィザードを完了します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [RelayCommand]
    public Task SkipSetupStep6Async(CancellationToken ct = default) => CompleteSetupStep6Async(skipSettings: true, ct);

    /// <summary>
    /// [CompleteSetupStep6Async] 初期セットアップStep 6の保存またはスキップ処理を実行し、管理ダッシュボードへ移行します。
    /// </summary>
    /// <param name="skipSettings">サーバー設定の更新をスキップする場合は true。</param>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：設定保存に失敗した場合は完了遷移を行わずエラーメッセージを表示します。
    /// </remarks>
    private Task CompleteSetupStep6Async(bool skipSettings, CancellationToken ct) => RunSafeAsync(async () =>
    {
        if (!skipSettings)
        {
            DesktopServerSettings? cur = await _apiClient.GetSettingsAsync(ct);
            bool ok = await _apiClient.UpdateSettingsAsync(
                SetupFtpPort,
                cur?.ImplicitFtpsPort ?? 990,
                cur?.ManagementHttpsPort ?? 8443,
                SetupPasvMin,
                SetupPasvMax,
                false,
                true,
                SetupMaxConnections,
                cur?.MaxConnectionsPerIp ?? 50,
                ct,
                string.IsNullOrWhiteSpace(SetupPasvExternalIp) ? null : SetupPasvExternalIp.Trim(),
                SetupIdleTimeoutSeconds);
            if (!ok)
            {
                OperationFeedback = _apiClient.LastErrorMessage ?? "サーバー設定の保存に失敗しました。";
                return;
            }
        }

        SetupSummaryBanner = $"初期セットアップ完了: 接続先ポート {SetupFtpPort} / FTP管理ユーザー {SetupFtpUsername} / 仮想ルート {SetupMountVirtualPath} 物理パス {SetupMountPhysicalPaths}";
        ApplyAuthenticatedSession(CurrentUsername, CurrentRole);
        OperationFeedback = SetupSummaryBanner;
        await RefreshDashboardAsync(ct);
    });

    /// <summary>
    /// [CopyBootstrapSecretAsync] 生成されたTOTPシークレットをクリップボードへコピーします。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：CopyToClipboardAsync デリゲートが未設定またはシークレットが空の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public async Task CopyBootstrapSecretAsync()
    {
        if (string.IsNullOrWhiteSpace(BootstrapTotpSecret) || CopyToClipboardAsync is null)
        {
            return;
        }

        await CopyToClipboardAsync(BootstrapTotpSecret);
        OperationFeedback = "TOTP シークレット(Base32)をクリップボードにコピーしました。";
    }

    /// <summary>
    /// [CopyRecoveryCodesAsync] 生成されたリカバリーコードをクリップボードへコピーします。
    /// </summary>
    /// <returns>非同期処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：CopyToClipboardAsync デリゲートが未設定またはコードが空の場合は何もしません。
    /// </remarks>
    [RelayCommand]
    public async Task CopyRecoveryCodesAsync()
    {
        if (string.IsNullOrWhiteSpace(BootstrapRecoveryCodesText) || CopyToClipboardAsync is null)
        {
            return;
        }

        await CopyToClipboardAsync(BootstrapRecoveryCodesText);
        OperationFeedback = "バックアップコードをすべてクリップボードにコピーしました。";
    }

    /// <summary>
    /// [ProceedToLoginFromBootstrap] ブートストラップ完了後に管理者ログイン画面（SCR-003）へ遷移します。
    /// </summary>
    /// <remarks>
    /// 注意点：初期化済み・未認証状態に更新してナビゲーションを再構築します。
    /// </remarks>
    [RelayCommand]
    public void ProceedToLoginFromBootstrap()
    {
        IsInitialized = true;
        IsAuthenticated = false;
        RefreshNavigationItems();
        NavigateToScreenId("SCR-003");
        OperationFeedback = "管理者ログイン画面へ進みました。";
    }

}
