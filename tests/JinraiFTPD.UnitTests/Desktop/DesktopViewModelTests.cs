// ============================================================================
// ファイル名 : DesktopViewModelTests.cs
// 機能概要   : デスクトップ管理 UI の各 ViewModel の状態遷移・検証ロジックを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-30
// ============================================================================

using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Models;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;

namespace JinraiFTPD.UnitTests.Desktop;

/// <summary>
/// デスクトップ管理アプリの各種 ViewModel の挙動を検証するテストクラスです。
/// </summary>
public sealed class DesktopViewModelTests
{
    /// <summary>
    /// [MainWindowViewModel_EnforcesRbacButtonStates] ロール（Auditor / Operator / SuperAdmin）に応じて操作・管理権限フラグが正しく切り替わることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void MainWindowViewModel_EnforcesRbacButtonStates()
    {
        var vm = new MainWindowViewModel();
        vm.CanOperate.Should().BeFalse();
        vm.CanAdminister.Should().BeFalse();

        vm.ApplyAuthenticatedSession("auditor1", "Auditor");
        vm.CanOperate.Should().BeFalse();
        vm.CanAdminister.Should().BeFalse();

        vm.ApplyAuthenticatedSession("operator1", "Operator");
        vm.CanOperate.Should().BeTrue();
        vm.CanAdminister.Should().BeFalse();

        vm.ApplyAuthenticatedSession("super1", "SuperAdmin");
        vm.CanOperate.Should().BeTrue();
        vm.CanAdminister.Should().BeTrue();
    }

    /// <summary>
    /// [MainWindowViewModel_ValidatesHttpsProfileUrlsOnly] サーバー接続プロファイル URL 検証で HTTPS 以外が拒否され、HTTPS URL のみ許可されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public async Task MainWindowViewModel_ValidatesHttpsProfileUrlsOnly()
    {
        var vm = new MainWindowViewModel { NewProfileUrl = "http://insecure.local:8080" };
        await vm.ValidateProfileUrlCommand.ExecuteAsync(null);
        vm.ProfileValidationMessage.Should().Contain("https://");
        ServerProfile.IsValidHttpsUrl("https://ftp.example.com:8443").Should().BeTrue();
    }

    /// <summary>
    /// [AclMatrixViewModel_BuildsAndLoadsSixPermissionMask] 6種類の VFS 権限フラグとビットマスク間の相互変換が正確に行われることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void AclMatrixViewModel_BuildsAndLoadsSixPermissionMask()
    {
        var vm = new AclMatrixViewModel
        {
            AllowRead = true,
            AllowList = true,
            AllowWrite = true,
            AllowDelete = false,
            AllowRename = false,
            AllowCreateDir = true,
        };

        int mask = vm.BuildPermissionsMask();
        mask.Should().Be((int)(VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.CreateDir));

        var loaded = new AclMatrixViewModel();
        loaded.LoadFromMask(mask);
        loaded.AllowRead.Should().BeTrue();
        loaded.AllowList.Should().BeTrue();
        loaded.AllowWrite.Should().BeTrue();
        loaded.AllowDelete.Should().BeFalse();
        loaded.AllowRename.Should().BeFalse();
        loaded.AllowCreateDir.Should().BeTrue();
    }

    /// <summary>
    /// [LoginViewModel_HandlesMfaChallengeFlow] ログイン応答で MFA 要求が返却された際に MFA 状態およびトークンが適切に設定されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：HTTP 通信は <see cref="StubHttpHandler"/> を用いてモック応答を返却します。
    /// </remarks>
    [Fact]
    public async Task LoginViewModel_HandlesMfaChallengeFlow()
    {
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new
            {
                requiresMfa = true,
                mfaToken = "mfa-xyz",
                accessToken = (string?)null,
                username = "admin",
                role = "SuperAdmin",
            }),
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var client = new ManagementApiClient(http);
        var vm = new LoginViewModel(client)
        {
            Username = "admin",
            Password = "Password123!",
        };

        await vm.LoginCommand.ExecuteAsync(null);
        vm.RequiresMfa.Should().BeTrue();
        vm.MfaToken.Should().Be("mfa-xyz");
    }

    /// <summary>
    /// [UI007_MainWindowViewModel_EnforcesFourNavigationStates] 未接続・未初期化・未ログイン・認証済みの 4 状態およびログアウト・切断時の画面遷移を検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：HTTP 通信は <see cref="StubHttpHandler"/> により各状態の応答を模擬します。
    /// </remarks>
    [Fact]
    public async Task UI007_MainWindowViewModel_EnforcesFourNavigationStates()
    {
        // 状態1: 未接続（起動直後・接続エラー時）は SCR-001 のみ表示
        var failHandler = new StubHttpHandler(_ => throw new HttpRequestException("Connection refused"));
        using var failHttp = new HttpClient(failHandler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(failHttp));

        vm.IsServerConnected.Should().BeFalse();
        vm.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001");
        vm.ActiveScreenId.Should().Be("SCR-001");

        await vm.CheckBootstrapAndNavigateAsync();
        vm.IsServerConnected.Should().BeFalse();
        vm.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001");
        vm.ActiveScreenId.Should().Be("SCR-001");

        // 状態2: 接続完了 & 未初期化 -> SCR-001, SCR-002 表示 & SCR-002 へ自動遷移
        bool initialized = false;
        var okHandler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { isInitialized = initialized }),
        });
        using var okHttp = new HttpClient(okHandler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm2 = new MainWindowViewModel(new ManagementApiClient(okHttp));

        await vm2.CheckBootstrapAndNavigateAsync();
        vm2.IsServerConnected.Should().BeTrue();
        vm2.IsInitialized.Should().BeFalse();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001", "SCR-002");
        vm2.NavigationItems.Single(n => n.ScreenId == "SCR-002").Title.Should().Be("初回セットアップ");
        vm2.ActiveScreenId.Should().Be("SCR-002");

        // 状態3: 接続完了 & 設定済み・未ログイン -> SCR-001, SCR-003 表示 & SCR-003 へ自動遷移
        initialized = true;
        await vm2.CheckBootstrapAndNavigateAsync();
        vm2.IsServerConnected.Should().BeTrue();
        vm2.IsInitialized.Should().BeTrue();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001", "SCR-003");
        vm2.ActiveScreenId.Should().Be("SCR-003");

        // 状態4: ログイン完了 -> SCR-001/002/003 非表示 & 管理メニュー表示 & SCR-010 遷移
        vm2.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm2.IsAuthenticated.Should().BeTrue();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().NotContain(new[] { "SCR-001", "SCR-002", "SCR-003" });
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Contain("SCR-010");
        vm2.ActiveScreenId.Should().Be("SCR-010");

        // ログアウト -> 状態3へ復帰
        await vm2.LogoutAsync();
        vm2.IsAuthenticated.Should().BeFalse();
        vm2.IsServerConnected.Should().BeTrue();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001", "SCR-003");
        vm2.ActiveScreenId.Should().Be("SCR-003");

        // サーバー切断 -> 状態1へ復帰
        vm2.ApplyAuthenticatedSession("admin", "SuperAdmin");
        await vm2.DisconnectServerAsync();
        vm2.IsServerConnected.Should().BeFalse();
        vm2.IsAuthenticated.Should().BeFalse();
        vm2.NavigationItems.Select(n => n.ScreenId).Should().Equal("SCR-001");
        vm2.ActiveScreenId.Should().Be("SCR-001");
    }

    /// <summary>
    /// [UI008_MainWindowViewModel_SessionTimeoutPresetsAndExpiredSessionParity] セッションタイムアウト既定選択肢、カスタム選択状態、ログ保持選択肢、および期限切れ時の画面復帰を検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void UI008_MainWindowViewModel_SessionTimeoutPresetsAndExpiredSessionParity()
    {
        var vm = new MainWindowViewModel();
        vm.Title.Should().Be("JinraiFTPD");
        vm.SettingServerName.Should().Be("JinraiFTPD");
        vm.SessionTimeoutOptions.Select(o => o.Seconds).Should().Equal(0, 30, 60, 300, 600, 1800, 3600, null);
        vm.SelectedSessionTimeoutOption!.Seconds.Should().Be(0);
        vm.IsCustomSessionTimeoutSelected.Should().BeFalse();

        vm.SelectedSessionTimeoutOption = vm.SessionTimeoutOptions[^1];
        vm.IsCustomSessionTimeoutSelected.Should().BeTrue();

        vm.LogRetentionOptions.Select(o => o.Days).Should().Equal(0, 7, 30, 365);

        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");
        vm.IsAuthenticated.Should().BeTrue();
        vm.HandleSessionExpired();
        vm.IsAuthenticated.Should().BeFalse();
        vm.ActiveScreenId.Should().Be("SCR-003");
        vm.LoginNoticeMessage.Should().Contain("タイムアウト");
    }

    /// <summary>
    /// [UI009_Scr002Step1_PostTotpAdvancesToStep2AndPreservesBackNavigationIdempotency] SCR-002 Step 1 において TOTP 検証完了後にパスキー登録を挟まず直接 Step 2 へ遷移し、戻る操作時の冪等性が維持されることを検証します。
    /// </summary>
    [Fact]
    public async Task UI009_Scr002Step1_PostTotpAdvancesToStep2AndPreservesBackNavigationIdempotency()
    {
        int loginCalls = 0;
        int passkeyCalls = 0;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/auth/bootstrap")
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    totpSecretBase32 = "JBSWY3DPEHPK3PXP",
                    otpauthUri = "otpauth://totp/JinraiFTPD:superadmin?secret=JBSWY3DPEHPK3PXP",
                    qrCodeDataUrl = (string?)null,
                    recoveryCodes = new[] { "CODE-1111" },
                });
            }

            if (path == "/api/v1/auth/login")
            {
                loginCalls++;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    requiresMfa = true,
                    mfaToken = "mfa-step1",
                    accessToken = (string?)null,
                    username = (string?)null,
                    role = (string?)null,
                    hasPasskeys = false,
                });
            }

            if (path == "/api/v1/auth/totp")
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    accessToken = "bearer-step1",
                    username = "superadmin",
                    role = "SuperAdmin",
                });
            }

            if (path == "/api/v1/auth/passkeys")
            {
                passkeyCalls++;
                return JsonResponse(HttpStatusCode.OK, Array.Empty<DesktopPasskeyCredential>());
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);

        vm.BootstrapTokenInput = "boot-token";
        vm.BootstrapUsername = "superadmin";
        vm.BootstrapPassword = "StrongPassword!123";
        await vm.BootstrapCommand.ExecuteAsync(null);

        vm.IsBootstrapCompleted.Should().BeTrue();
        vm.IsStep1TotpPending.Should().BeTrue();
        vm.IsStep1Authenticated.Should().BeFalse();

        vm.BootstrapVerifyTotpCode = "123456";
        await vm.VerifyBootstrapMfaAndLoginCommand.ExecuteAsync(null);

        // TOTP verification completes Step 1 and advances directly to Step 2 without passkey registration
        vm.SetupStep.Should().Be(2);
        vm.IsStep1Authenticated.Should().BeTrue();
        vm.IsStep1TotpPending.Should().BeFalse();
        loginCalls.Should().Be(1);
        passkeyCalls.Should().Be(0);

        // Calling VerifyBootstrapMfaAndLogin again is idempotent (no duplicate /auth/login)
        await vm.VerifyBootstrapMfaAndLoginCommand.ExecuteAsync(null);
        loginCalls.Should().Be(1);
        vm.SetupStep.Should().Be(2);

        // Going back to Step 1 preserves TOTP verified state and allows advancing back to Step 2
        vm.SetupGoBack();
        vm.SetupStep.Should().Be(1);
        vm.IsStep1Authenticated.Should().BeTrue();
        vm.SetupStep1NextButtonText.Should().Be("次へ(Step 2: FTP 初期グループ作成) >");
        passkeyCalls.Should().Be(0);

        vm.SetupGoForwardFromStep1();
        vm.SetupStep.Should().Be(2);
    }

    /// <summary>
    /// [UI010_Scr003AutoFocusAndScr040MgmtBindRestartNotice] SCR-003 ログイン一次通過後のパスキー/TOTP 自動フォーカス分岐と、SCR-040 管理待受アドレス設定プリセット・再起動通知表示を検証します。
    /// </summary>
    [Fact]
    public async Task UI010_Scr003AutoFocusAndScr040MgmtBindRestartNotice()
    {
        bool nextLoginHasPasskeys = false;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/auth/login")
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    requiresMfa = true,
                    mfaToken = "mfa-focus-test",
                    accessToken = (string?)null,
                    username = (string?)null,
                    role = (string?)null,
                    hasPasskeys = nextLoginHasPasskeys,
                });
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 1,
                    ManagementBindAddresses: ["127.0.0.1", "::1"],
                    ManagementPort: 8443,
                    RequiresRestart: false));
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Put)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 9443, 50000, 50100, false, true, 100, 10, 2,
                    ManagementBindAddresses: ["0.0.0.0"],
                    ManagementPort: 9443,
                    RequiresRestart: true));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") });
        var vm = new MainWindowViewModel(client)
        {
            ConnectedServerUrl = "https://localhost:8443",
        };

        int totpFocusCount = 0;
        int passkeyFocusCount = 0;
        vm.FocusLoginTotpInput = () => totpFocusCount++;
        vm.FocusPasskeyMfaButton = () => passkeyFocusCount++;

        // Case 1: hasPasskeys == false -> TOTP input receives focus immediately
        nextLoginHasPasskeys = false;
        vm.LoginUsername = "admin";
        vm.LoginPassword = "Password!123";
        await vm.LoginCommand.ExecuteAsync(null);
        totpFocusCount.Should().Be(1);
        passkeyFocusCount.Should().Be(0);

        // Case 2: hasPasskeys == true -> Passkey button receives focus on Windows localhost (TOTP fallback otherwise)
        nextLoginHasPasskeys = true;
        await vm.LoginCommand.ExecuteAsync(null);
        if (WindowsWebAuthnService.IsSupported)
        {
            passkeyFocusCount.Should().Be(1);
            vm.FocusTotpFallbackCommand.Execute(null);
            totpFocusCount.Should().Be(2);
        }
        else
        {
            totpFocusCount.Should().Be(2);
        }

        // Case 3: SCR-040 loads default localhost preset, switches to all, saves -> displays restart notice
        vm.CurrentRole = "SuperAdmin";
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.IsMgmtBindLocalhost.Should().BeTrue();
        vm.SettingHttpsPort.Should().Be(8443);
        vm.SettingRestartNoticeMessage.Should().BeEmpty();

        vm.IsMgmtBindAll = true;
        vm.SettingHttpsPort = 9443;
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        vm.IsMgmtBindAll.Should().BeTrue();
        vm.SettingHttpsPort.Should().Be(9443);
        vm.SettingRestartNoticeMessage.Should().Contain("再起動");

        // Case 4: SCR-040 Management ACL wildcard warning triggers for 0.0.0.0/0 and ::/0
        vm.HasWildcardManagementAcl.Should().BeFalse();
        vm.SettingManagementAllowedClientsText = "192.168.1.0/24\n0.0.0.0/0";
        vm.HasWildcardManagementAcl.Should().BeTrue();
        vm.SettingManagementAllowedClientsText = "::/0";
        vm.HasWildcardManagementAcl.Should().BeTrue();
        vm.SettingManagementAllowedClientsText = "192.168.1.50\nadmin-pc.local";
        vm.HasWildcardManagementAcl.Should().BeFalse();
    }

    /// <summary>
    /// [UI009_MainWindowViewModel_ServerDisconnectBlocksNavigationAndReconnectReturnsToLogin] 通信断検知時のステータス更新、メニュー遷移ブロック、および再接続後の 401 検知によるログイン画面（SCR-003）復帰を検証します。
    /// </summary>
    [Fact]
    public async Task UI009_MainWindowViewModel_ServerDisconnectBlocksNavigationAndReconnectReturnsToLogin()
    {
        bool failNetwork = false;
        HttpStatusCode healthCode = HttpStatusCode.OK;
        bool engineConnected = true;
        bool initialized = true;
        HttpStatusCode sessionCode = HttpStatusCode.OK;

        var handler = new StubHttpHandler(req =>
        {
            if (failNetwork)
            {
                throw new HttpRequestException("Connection refused");
            }

            string path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/v1/system/health")
            {
                if (healthCode != HttpStatusCode.OK)
                {
                    return new HttpResponseMessage(healthCode);
                }

                return JsonResponse(HttpStatusCode.OK, new
                {
                    hostStatus = "Running",
                    engineStatus = engineConnected ? "Connected" : "Disconnected",
                    isEngineConnected = engineConnected,
                    isInitialized = initialized,
                });
            }

            if (path == "/api/v1/auth/session")
            {
                if (sessionCode != HttpStatusCode.OK)
                {
                    return new HttpResponseMessage(sessionCode);
                }

                return JsonResponse(HttpStatusCode.OK, new
                {
                    authenticated = true,
                    adminUserId = Guid.Empty,
                    username = "admin",
                    role = "SuperAdmin",
                    sessionTimeoutSeconds = 0,
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        client.SetBearerToken("tok-1");
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm.ActiveScreenId.Should().Be("SCR-010");
        vm.IsInteractionEnabled.Should().BeTrue();

        // 1) Network drop during health check -> Host: Disconnected / Engine: Disconnected, blocks navigation
        failNetwork = true;
        await vm.CheckServerHealthOnceAsync();
        await Task.Delay(30);

        vm.IsServerConnected.Should().BeFalse();
        vm.IsConnectionLost.Should().BeTrue();
        vm.IsInteractionEnabled.Should().BeFalse();
        vm.HostEngineStatus.Should().Be("Host: Disconnected / Engine: Disconnected");
        vm.HostEngineStatusColor.Should().Be("#FECACA");

        ScreenNavigationItem scr020 = vm.NavigationItems.First(n => n.ScreenId == "SCR-020");
        vm.NavigateTo(scr020);
        vm.ActiveScreenId.Should().Be("SCR-010");

        // 2) Brief outage recovers while session is still valid (200 OK), with Engine still stopped -> stays on SCR-010
        failNetwork = false;
        engineConnected = false;
        sessionCode = HttpStatusCode.OK;
        await vm.CheckServerHealthOnceAsync();

        vm.IsServerConnected.Should().BeTrue();
        vm.IsConnectionLost.Should().BeFalse();
        vm.IsInteractionEnabled.Should().BeTrue();
        vm.IsAuthenticated.Should().BeTrue();
        vm.ActiveScreenId.Should().Be("SCR-010");
        vm.HostEngineStatus.Should().Be("Host: Running / Engine: Disconnected");

        // 3) Gateway 503 disconnect then full server restart (session 401) -> transitions to SCR-003 with notice
        healthCode = HttpStatusCode.ServiceUnavailable;
        await vm.CheckServerHealthOnceAsync();
        vm.IsConnectionLost.Should().BeTrue();
        vm.HostEngineStatus.Should().Be("Host: Disconnected / Engine: Disconnected");

        healthCode = HttpStatusCode.OK;
        engineConnected = true;
        sessionCode = HttpStatusCode.Unauthorized;
        await vm.CheckServerHealthOnceAsync();

        vm.IsConnectionLost.Should().BeFalse();
        vm.IsServerConnected.Should().BeTrue();
        vm.IsAuthenticated.Should().BeFalse();
        vm.ActiveScreenId.Should().Be("SCR-003");
        vm.LoginNoticeMessage.Should().Contain("サーバーへ再接続しました。再度ログインしてください。");
        vm.HostEngineStatus.Should().Be("Host: Running / Engine: Connected");

        // 4) Return to SCR-001 during disconnect clears overlay cleanly
        failNetwork = true;
        await vm.CheckServerHealthOnceAsync();
        vm.IsConnectionLost.Should().BeTrue();
        await vm.ReturnToServerSelectionCommand.ExecuteAsync(null);
        vm.IsConnectionLost.Should().BeFalse();
        vm.IsServerConnected.Should().BeFalse();
        vm.ActiveScreenId.Should().Be("SCR-001");
    }

    /// <summary>
    /// [UI012_HeaderUserStatusText_DisplaysUnauthenticatedAndFormattedUserId]
    /// 画面右上の認証ステータス表示が未ログイン時は「未ログイン」、ログイン後は「ID: ユーザーID」となり、ログアウト・セッション失効・切断時に「未ログイン」へ戻ることを検証します。
    /// </summary>
    [Fact]
    public async Task UI012_HeaderUserStatusText_DisplaysUnauthenticatedAndFormattedUserId()
    {
        var handler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, new { ok = true }));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };

        vm.IsAuthenticated.Should().BeFalse();
        vm.HeaderUserStatusText.Should().Be("未ログイン");

        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm.IsAuthenticated.Should().BeTrue();
        vm.HeaderUserStatusText.Should().Be("ID: admin");

        vm.HandleSessionExpired();
        vm.IsAuthenticated.Should().BeFalse();
        vm.HeaderUserStatusText.Should().Be("未ログイン");

        vm.ApplyAuthenticatedSession("operator1", "Operator");
        vm.HeaderUserStatusText.Should().Be("ID: operator1");

        await vm.LogoutCommand.ExecuteAsync(null);
        vm.IsAuthenticated.Should().BeFalse();
        vm.HeaderUserStatusText.Should().Be("未ログイン");

        vm.ApplyAuthenticatedSession("auditor1", "Auditor");
        vm.HeaderUserStatusText.Should().Be("ID: auditor1");

        await vm.DisconnectServerCommand.ExecuteAsync(null);
        vm.IsAuthenticated.Should().BeFalse();
        vm.HeaderUserStatusText.Should().Be("未ログイン");
    }

    /// <summary>
    /// [UI013_ManualCertificateImport_ShowsInlineBulletErrorsAndClearsOnTabSwitchAndSuccess]
    /// SCR-041 の既存証明書手動インポートで、入力検証エラーおよび API 複数エラーがタブ上部の赤枠へ箇条書き表示され、画面上部ステータスにエラー表示されず、タブ切替・成功時にクリアされることを検証します。
    /// </summary>
    [Fact]
    public async Task UI013_ManualCertificateImport_ShowsInlineBulletErrorsAndClearsOnTabSwitchAndSuccess()
    {
        int uploadRequests = 0;
        bool returnApiValidationFailure = true;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            if (path == "/api/v1/certificates" && req.Method == HttpMethod.Post)
            {
                uploadRequests++;
                if (returnApiValidationFailure)
                {
                    return JsonResponse(HttpStatusCode.BadRequest, new
                    {
                        error = "PEM 証明書の形式が正しくありません。 / PEM 秘密鍵の形式が正しくありません。",
                        errors = new[]
                        {
                            "PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。",
                            "PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。",
                        },
                    });
                }

                return JsonResponse(HttpStatusCode.OK, new { id = Guid.NewGuid(), name = "uploaded-cert" });
            }

            if (path == "/api/v1/certificates/overview")
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    activeFtps = (object?)null,
                    activeManagement = (object?)null,
                    items = Array.Empty<object>(),
                    fallbackTriggered = false,
                    managementCertSwitched = false,
                });
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm.SelectCertTab("manual");

        // 1) 未入力送信時は API を呼ばずタブ内インライン箇条書きエラーを表示し、上部エラーフラグは立てない
        vm.CertName = "";
        vm.CertPem = "";
        vm.CertPrivateKeyPem = "";
        await vm.UploadCertificateCommand.ExecuteAsync(null);

        uploadRequests.Should().Be(0);
        vm.HasManualCertError.Should().BeTrue();
        vm.ManualCertErrorMessage.Should().Contain("・証明書表示名を入力してください。");
        vm.ManualCertErrorMessage.Should().Contain("・PEM 証明書を入力してください。");
        vm.ManualCertErrorMessage.Should().Contain("・PEM 秘密鍵を入力してください。");
        vm.IsCertFeedbackError.Should().BeFalse();

        // 2) タブ切替でエラー表示がクリアされること
        vm.SelectCertTab("acme");
        vm.HasManualCertError.Should().BeFalse();
        vm.ManualCertErrorMessage.Should().BeEmpty();

        // 3) API から複数エラー配列が返却された場合は箇条書きでタブ内表示し、上部には出さないこと
        vm.SelectCertTab("manual");
        vm.CertName = "corp-wildcard";
        vm.CertPem = "-----BEGIN CERTIFICATE-----\nINVALID\n-----END CERTIFICATE-----";
        vm.CertPrivateKeyPem = "-----BEGIN PRIVATE KEY-----\nINVALID\n-----END PRIVATE KEY-----";
        await vm.UploadCertificateCommand.ExecuteAsync(null);

        uploadRequests.Should().Be(1);
        vm.HasManualCertError.Should().BeTrue();
        vm.ManualCertErrorMessage.Should().Contain("・PEM 証明書の形式が正しくありません。");
        vm.ManualCertErrorMessage.Should().Contain("・PEM 秘密鍵の形式が正しくありません。");
        vm.IsCertFeedbackError.Should().BeFalse();

        // 4) 成功時はタブ内エラーがクリアされ完了メッセージが出ること
        returnApiValidationFailure = false;
        await vm.UploadCertificateCommand.ExecuteAsync(null);

        uploadRequests.Should().Be(2);
        vm.HasManualCertError.Should().BeFalse();
        vm.ManualCertErrorMessage.Should().BeEmpty();
        vm.IsCertFeedbackError.Should().BeFalse();
        vm.CertStatusFeedback.Should().Contain("corp-wildcard");
    }

    /// <summary>
    /// [UI014_AdminAccountManagement_RoleLabelsPasswordPolicyDuplicateErrorAndDeleteGuards]
    /// SCR-042 管理者アカウント管理で日本語ロール表示、脆弱パスワード拒否、同名作成 409 インラインエラー、パスワード変更一致検証・成功時クリア、自分自身・最後の最高管理者削除ガードを検証します。
    /// </summary>
    [Fact]
    public async Task UI014_AdminAccountManagement_RoleLabelsPasswordPolicyDuplicateErrorAndDeleteGuards()
    {
        Guid selfSuperId = Guid.NewGuid();
        Guid secondOpId = Guid.NewGuid();
        var admins = new List<DesktopAdminUser>
        {
            new(selfSuperId, "mainadmin", "SuperAdmin", false),
            new(secondOpId, "opuser", "Operator", false),
            new(Guid.NewGuid(), "audituser", "Auditor", false),
        };
        int createRequests = 0;
        int changePwRequests = 0;
        int deleteRequests = 0;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            if (path == "/api/v1/admin-users" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, admins);
            }

            if (path == "/api/v1/admin-users" && req.Method == HttpMethod.Post)
            {
                createRequests++;
                if (createRequests == 1)
                {
                    return JsonResponse(HttpStatusCode.Conflict, new
                    {
                        error = "ユーザー名 'opuser' はすでに登録されています。別のユーザー名を指定してください。",
                        errors = new[] { "ユーザー名 'opuser' はすでに登録されています。別のユーザー名を指定してください。" },
                    });
                }

                var created = new DesktopAdminUser(Guid.NewGuid(), "newop", "Operator", false);
                admins.Add(created);
                return JsonResponse(HttpStatusCode.Created, created);
            }

            if (path == $"/api/v1/admin-users/{secondOpId}/password" && req.Method == HttpMethod.Put)
            {
                changePwRequests++;
                return JsonResponse(HttpStatusCode.OK, new { id = secondOpId, username = "opuser", revokedSessionsCount = 1 });
            }

            if (path == $"/api/v1/admin-users/{secondOpId}" && req.Method == HttpMethod.Delete)
            {
                deleteRequests++;
                admins.RemoveAll(a => a.Id == secondOpId);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (path == "/api/v1/auth/sessions")
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("mainadmin", "SuperAdmin");

        // 1) 一覧読込後の日本語ロール表記と削除ボタン制御（自分自身 / 最後の最高管理者は無効、他行は有効）
        await vm.LoadAdminUsersCommand.ExecuteAsync(null);
        vm.AdminUserRows.Should().HaveCount(3);
        vm.AdminUserRows[0].RoleDisplay.Should().Be("最高管理者");
        vm.AdminUserRows[0].CanDelete.Should().BeFalse();
        vm.AdminUserRows[1].RoleDisplay.Should().Be("運用管理者");
        vm.AdminUserRows[1].CanDelete.Should().BeTrue();
        vm.AdminUserRows[2].RoleDisplay.Should().Be("監査閲覧者");
        vm.AdminUserRows[2].CanDelete.Should().BeTrue();

        // 2) 脆弱パスワード "test" では API を呼ばずインライン赤枠エラーを表示
        vm.NewAdminUsername = "weakuser";
        vm.NewAdminPassword = "test";
        vm.NewAdminRole = "Operator";
        await vm.CreateAdminUserCommand.ExecuteAsync(null);

        createRequests.Should().Be(0);
        vm.HasAdminUsersError.Should().BeTrue();
        vm.AdminUsersErrorMessage.Should().Contain("12 文字以上");

        // 3) 同名ユーザー登録時の 409 Conflict がセクション内赤枠へ表示されること
        vm.NewAdminUsername = "opuser";
        vm.NewAdminPassword = "StrongPassword!123";
        await vm.CreateAdminUserCommand.ExecuteAsync(null);

        createRequests.Should().Be(1);
        vm.HasAdminUsersError.Should().BeTrue();
        vm.AdminUsersErrorMessage.Should().Contain("すでに登録されています");

        // 4) 正常作成時はエラーがクリアされること
        vm.NewAdminUsername = "newop";
        vm.NewAdminPassword = "StrongPassword!456";
        await vm.CreateAdminUserCommand.ExecuteAsync(null);

        createRequests.Should().Be(2);
        vm.HasAdminUsersError.Should().BeFalse();
        vm.HasAdminUsersFeedback.Should().BeTrue();
        vm.AdminUserRows.Should().Contain(r => r.Username == "newop");

        // 5) パスワード変更ダイアログの一致チェックおよび正常送信
        DesktopAdminUserRow opRow = vm.AdminUserRows.First(r => r.Id == secondOpId);
        vm.OpenAdminPasswordDialogCommand.Execute(opRow);
        vm.IsAdminPasswordDialogOpen.Should().BeTrue();
        vm.AdminChangePasswordNew = "ValidStrong#Pass123";
        vm.AdminChangePasswordConfirm = "MismatchStrong#Pass123";
        await vm.ConfirmAdminPasswordChangeCommand.ExecuteAsync(null);

        changePwRequests.Should().Be(0);
        vm.HasAdminPasswordDialogError.Should().BeTrue();
        vm.AdminPasswordDialogError.Should().Contain("一致しません");

        vm.AdminChangePasswordConfirm = "ValidStrong#Pass123";
        await vm.ConfirmAdminPasswordChangeCommand.ExecuteAsync(null);

        changePwRequests.Should().Be(1);
        vm.IsAdminPasswordDialogOpen.Should().BeFalse();
        vm.HasAdminUsersError.Should().BeFalse();

        // 6) 削除確認 -> 削除実行で対象行が削除されエラーもクリアされること
        vm.RequestDeleteAdminUserCommand.Execute(opRow);
        vm.IsAdminDeleteConfirmVisible.Should().BeTrue();
        vm.AdminDeleteConfirmMessage.Should().Contain("opuser");

        await vm.ConfirmDeleteAdminUserCommand.ExecuteAsync(null);
        deleteRequests.Should().Be(1);
        vm.IsAdminDeleteConfirmVisible.Should().BeFalse();
        vm.HasAdminUsersError.Should().BeFalse();
        vm.AdminUserRows.Should().NotContain(r => r.Id == secondOpId);
    }

    /// <summary>
    /// [UI015_Scr020_FtpUserManagement_JapaneseDisplayReloadFeedbackAndInlineMessages]
    /// SCR-020（FTPユーザー管理）の日本語列値表示（有効/無効/無期限/-）、再読込フィードバック、行選択時の無通知、
    /// および有効/無効切替メッセージ・未選択/APIエラー時のインライン赤枠表示を検証します。
    /// </summary>
    [Fact]
    public async Task UI015_Scr020_FtpUserManagement_JapaneseDisplayReloadFeedbackAndInlineMessages()
    {
        Guid user1Id = Guid.NewGuid();
        Guid user2Id = Guid.NewGuid();
        bool aliceEnabled = true;
        bool failNextStatusUpdate = false;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            if (path == "/api/v1/groups" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new { id = Guid.Empty, name = "ftp-users", description = "", isEnabled = true },
                });
            }

            if (path == "/api/v1/users" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpUser(user1Id, "alice", aliceEnabled, "/", 0, [], "Normal", null, null, 1024, 2048),
                    new DesktopFtpUser(user2Id, "bob", false, "/", 0, [], "Super", DateTimeOffset.Parse("2027-01-15T00:00:00Z"), DateTimeOffset.Parse("2026-12-08T01:00:00Z"), 0, 0),
                });
            }

            if (path == $"/api/v1/users/{user1Id}/status" && req.Method == HttpMethod.Patch)
            {
                if (failNextStatusUpdate)
                {
                    return JsonResponse(HttpStatusCode.BadRequest, new
                    {
                        error = "状態変更に失敗しました。",
                        errors = new[] { "状態変更に失敗しました。" },
                    });
                }

                aliceEnabled = !aliceEnabled;
                return JsonResponse(HttpStatusCode.OK, new { ok = true });
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
            UtcNowProvider = () => DateTimeOffset.Parse("2026-12-08T02:15:30Z"),
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) 未選択で「禁止」押下 -> テーブル直上エラー領域へ表示（OperationFeedback には「選択しました」が出ない）
        await vm.DisableSelectedUserCommand.ExecuteAsync(null);
        vm.HasUsersError.Should().BeTrue();
        vm.UsersErrorMessage.Should().Contain("・操作対象のユーザーを選択してください。");
        vm.HasUsersFeedback.Should().BeFalse();

        // 2) 「再読込」押下で一覧が日本語表記（有効/無効/無期限/-）となり完了フィードバックが表示されること
        await vm.LoadUsersCommand.ExecuteAsync(null);
        vm.IsUsersLoading.Should().BeFalse();
        vm.CanReloadUsers.Should().BeTrue();
        vm.UsersReloadButtonText.Should().Be("再読み込み");
        vm.HasUsersError.Should().BeFalse();
        vm.HasUsersFeedback.Should().BeTrue();
        vm.UsersFeedbackMessage.Should().StartWith("FTPユーザー一覧を更新しました(");

        vm.UserGridRows.Should().HaveCount(2);
        vm.UserGridRows[0].EnableText.Should().Be("有効");
        vm.UserGridRows[0].ExpirationText.Should().Be("無期限");
        vm.UserGridRows[0].LastOnlineText.Should().Be("-");
        vm.UserGridRows[1].EnableText.Should().Be("無効");
        vm.UserGridRows[1].ExpirationText.Should().NotBe("never");
        vm.UserGridRows[1].LastOnlineText.Should().NotBe("never");

        // 3) ユーザー行を選択しても「選択しました」等のメッセージが出ないこと
        string feedbackBeforeSelect = vm.UsersFeedbackMessage;
        vm.OperationFeedback = string.Empty;
        vm.SelectedUserRow = vm.UserGridRows[0];
        vm.UsersFeedbackMessage.Should().Be(feedbackBeforeSelect);
        vm.OperationFeedback.Should().BeEmpty();

        // 4) 禁止・許可の切替で分かりやすい日本語メッセージが表示され、(yes)/(no) が含まれないこと
        await vm.DisableSelectedUserCommand.ExecuteAsync(null);
        vm.HasUsersError.Should().BeFalse();
        vm.HasUsersFeedback.Should().BeTrue();
        vm.UsersFeedbackMessage.Should().Be("ユーザー 'alice' を無効にしました。");
        vm.UsersFeedbackMessage.Should().NotContain("(no)");

        await vm.EnableSelectedUserCommand.ExecuteAsync(null);
        vm.HasUsersError.Should().BeFalse();
        vm.HasUsersFeedback.Should().BeTrue();
        vm.UsersFeedbackMessage.Should().Be("ユーザー 'alice' を有効にしました。");
        vm.UsersFeedbackMessage.Should().NotContain("(yes)");

        // 5) API エラー時は赤枠エラー表示へ切り替わり成功バナーは消えること
        failNextStatusUpdate = true;
        await vm.DisableSelectedUserCommand.ExecuteAsync(null);
        vm.HasUsersError.Should().BeTrue();
        vm.UsersErrorMessage.Should().Contain("・状態変更に失敗しました。");
        vm.HasUsersFeedback.Should().BeFalse();
    }

    /// <summary>
    /// [UI016_Scr020_DetailAutoPasswordAndGroupManagementModal]
    /// SCR-020 詳細編集のパスワード自動生成およびグループ管理モーダルの説明列表示・グループ作成/削除/所属変更メッセージ・重複エラー表示を検証します。
    /// </summary>
    [Fact]
    public async Task UI016_Scr020_DetailAutoPasswordAndGroupManagementModal()
    {
        Guid aliceId = Guid.NewGuid();
        Guid salesId = Guid.NewGuid();
        var groups = new List<DesktopFtpGroup>
        {
            new(salesId, "sales", "営業部グループ", true),
        };
        var users = new List<DesktopFtpUser>
        {
            new(aliceId, "alice", true, "/", 0, [], "Normal"),
        };

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            if (path == "/api/v1/groups" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, groups);
            }

            if (path == "/api/v1/users" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, users);
            }

            if (path == "/api/v1/groups" && req.Method == HttpMethod.Post)
            {
                string? reqJson = req.Content?.ReadAsStringAsync().Result;
                if (reqJson is not null && reqJson.Contains("\"sales\"", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse(HttpStatusCode.Conflict, new
                    {
                        error = "グループ名 'sales' はすでに登録されています。別のグループ名を指定してください。",
                        errors = new[] { "グループ名 'sales' はすでに登録されています。別のグループ名を指定してください。" },
                    });
                }

                var created = new DesktopFtpGroup(Guid.NewGuid(), "dev-ops", "開発運用チーム", true);
                groups.Add(created);
                return JsonResponse(HttpStatusCode.Created, created);
            }

            if (path == $"/api/v1/users/{aliceId}/groups" && req.Method == HttpMethod.Put)
            {
                users[0] = users[0] with { GroupIds = [salesId] };
                return JsonResponse(HttpStatusCode.OK, new { ok = true });
            }

            if (path.StartsWith("/api/v1/groups/", StringComparison.Ordinal) && req.Method == HttpMethod.Delete)
            {
                if (Guid.TryParse(path["/api/v1/groups/".Length..], out Guid gid))
                {
                    groups.RemoveAll(g => g.Id == gid);
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) 詳細編集パネルの「自動」ボタンで14文字のランダムパスワードが生成されること
        vm.DetailPassword = string.Empty;
        vm.DetailAutoPasswordCommand.Execute(null);
        vm.DetailPassword.Should().HaveLength(14);

        // 2) グループ一覧に説明が表示されること
        await vm.LoadUsersCommand.ExecuteAsync(null);
        vm.GroupDisplays.Should().ContainSingle();
        vm.GroupDisplays[0].DescriptionDisplay.Should().Be("営業部グループ");

        // 3) グループ変更・管理パネルを開く -> 空欄・重複エラー -> 正常作成 -> 所属変更 -> 削除
        vm.SelectedUserRow = vm.UserGridRows[0];
        vm.OpenGroupModalCommand.Execute(null);
        vm.IsGroupModalOpen.Should().BeTrue();

        vm.NewGroupName = "";
        await vm.CreateGroupCommand.ExecuteAsync(null);
        vm.HasGroupModalError.Should().BeTrue();
        vm.GroupModalErrorMessage.Should().Contain("グループ名を入力してください。");

        vm.NewGroupName = "sales";
        await vm.CreateGroupCommand.ExecuteAsync(null);
        vm.HasGroupModalError.Should().BeTrue();
        vm.GroupModalErrorMessage.Should().Contain("すでに登録されています");

        vm.NewGroupName = "dev-ops";
        vm.NewGroupDescription = "開発運用チーム";
        await vm.CreateGroupCommand.ExecuteAsync(null);
        vm.HasGroupModalError.Should().BeFalse();
        vm.HasGroupModalFeedback.Should().BeTrue();
        vm.GroupModalFeedbackMessage.Should().Be("グループ 'dev-ops' を作成しました。");
        DesktopFtpGroupDisplay devDisplay = vm.GroupDisplays.First(g => g.Name == "dev-ops");
        devDisplay.DescriptionDisplay.Should().Be("開発運用チーム");

        vm.GroupModalSelectedGroup = vm.Groups.First(g => g.Id == salesId);
        await vm.ApplyUserGroupChangeCommand.ExecuteAsync(null);
        vm.HasGroupModalError.Should().BeFalse();
        vm.HasGroupModalFeedback.Should().BeTrue();
        vm.GroupModalFeedbackMessage.Should().Be("ユーザー 'alice' の所属グループを 'sales' に変更しました。");
        vm.UsersFeedbackMessage.Should().Be("ユーザー 'alice' の所属グループを 'sales' に変更しました。");

        await vm.DeleteGroupCommand.ExecuteAsync(devDisplay.Id);
        vm.HasGroupModalError.Should().BeFalse();
        vm.HasGroupModalFeedback.Should().BeTrue();
        vm.GroupModalFeedbackMessage.Should().Be("グループ 'dev-ops' を削除しました。");
        vm.GroupDisplays.Should().NotContain(g => g.Name == "dev-ops");
    }

    /// <summary>
    /// [UI017_Scr030_AclJapanesePrincipalLabelsAndFolderBrowserEmptyHint]
    /// SCR-030 ACL 選択肢・一覧が GUID なしの日本語種別表記（[ユーザー]/[グループ]）となり、
    /// 選択から種別・ID が自動連動して保存でき、フォルダー参照の案内文言が「追加」へ統一されることを検証します。
    /// </summary>
    [Fact]
    public async Task UI017_Scr030_AclJapanesePrincipalLabelsAndFolderBrowserEmptyHint()
    {
        Guid aliceId = Guid.NewGuid();
        Guid adminsId = Guid.NewGuid();
        string? postedPrincipalType = null;
        string? postedPrincipalId = null;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            if (path == "/api/v1/users" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpUser(aliceId, "alice", true, "/", 0, [adminsId], "Normal"),
                });
            }

            if (path == "/api/v1/groups" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpGroup(adminsId, "ftp-admins", "管理グループ", true),
                });
            }

            if (path == "/api/v1/mounts" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }

            if (path == "/api/v1/acls" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopAclEntry(Guid.NewGuid(), "/", "User", aliceId, "Allow", 3),
                    new DesktopAclEntry(Guid.NewGuid(), "/docs", "Group", adminsId, "Allow", 63),
                });
            }

            if (path == "/api/v1/acls" && (req.Method == HttpMethod.Post || req.Method == HttpMethod.Put))
            {
                string body = req.Content?.ReadAsStringAsync().Result ?? "{}";
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                postedPrincipalType = doc.RootElement.GetProperty("principalType").GetString();
                postedPrincipalId = doc.RootElement.GetProperty("principalId").GetString();
                return JsonResponse(HttpStatusCode.Created, new { ok = true });
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) ACL ドロップダウンおよび一覧が GUID を含まない日本語種別表記となること
        await vm.LoadAclsCommand.ExecuteAsync(null);
        vm.AclPrincipals.Should().HaveCount(2);
        vm.AclPrincipals[0].DisplayLabel.Should().Be("[ユーザー] alice");
        vm.AclPrincipals[0].DisplayLabel.Should().NotContain(aliceId.ToString("D"));
        vm.AclPrincipals[1].DisplayLabel.Should().Be("[グループ] ftp-admins");
        vm.AclPrincipals[1].DisplayLabel.Should().NotContain(adminsId.ToString("D"));

        vm.AclDisplayEntries.Should().HaveCount(2);
        vm.AclDisplayEntries[0].PrincipalLabel.Should().Be("[ユーザー] alice");
        vm.AclDisplayEntries[1].PrincipalLabel.Should().Be("[グループ] ftp-admins");

        // 2) ドロップダウン選択から内部の種別・GUID が自動連動して保存送信されること
        vm.SelectedAclPrincipal = vm.AclPrincipals[1];
        await vm.SaveAclCommand.ExecuteAsync(null);
        postedPrincipalType.Should().Be("Group");
        postedPrincipalId.Should().Be(adminsId.ToString("D"));

        // 3) フォルダー参照モーダルの空フォルダ案内文が「追加」になっていること
        vm.FolderBrowserCurrentPath = @"C:\EmptyFolder";
        vm.FolderBrowserEmptyHint.Should().Be("サブフォルダがありません(現在のフォルダを追加する場合は「追加」を押してください)");
        vm.FolderBrowserEmptyHint.Should().NotContain("OK(追加)");
    }

    /// <summary>
    /// [UI018_Scr030_MountTestAndAclCrudEditDelete]
    /// SCR-030 の接続テスト結果のカード上部通知、ACL 追加・重複 409 インラインエラー、一覧からの編集・更新・キャンセル・削除を検証します。
    /// </summary>
    [Fact]
    public async Task UI018_Scr030_MountTestAndAclCrudEditDelete()
    {
        Guid aliceId = Guid.NewGuid();
        Guid adminsId = Guid.NewGuid();
        var acls = new List<DesktopAclEntry>
        {
            new(Guid.NewGuid(), "/docs", "User", aliceId, "Allow", 3),
        };
        string? lastAclCall = null;
        Guid? deletedAclId = null;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            if (path == "/api/v1/mounts/test-connection" && req.Method == HttpMethod.Post)
            {
                string body = req.Content?.ReadAsStringAsync().Result ?? "{}";
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                string rootPath = doc.RootElement.GetProperty("rootPathOrConfig").GetString() ?? "";
                bool isFail = rootPath.Contains(@"Z:\missing", StringComparison.OrdinalIgnoreCase);
                return JsonResponse(HttpStatusCode.OK, isFail
                    ? new DesktopMountTestResult(false, @"接続テストに失敗しました。到達できないパスがあります(1 件): Z:\missing: ディレクトリが存在しないか到達できません")
                    : new DesktopMountTestResult(true, "接続テストに成功しました。1 件のパスに到達可能です。"));
            }

            if (path == "/api/v1/users" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpUser(aliceId, "alice", true, "/", 0, [adminsId], "Normal"),
                });
            }

            if (path == "/api/v1/groups" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpGroup(adminsId, "ftp-admins", "管理グループ", true),
                });
            }

            if (path == "/api/v1/mounts" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }

            if (path == "/api/v1/acls" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, acls);
            }

            if (path == "/api/v1/acls" && req.Method == HttpMethod.Post)
            {
                lastAclCall = "POST";
                string body = req.Content?.ReadAsStringAsync().Result ?? "{}";
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                string vp = doc.RootElement.GetProperty("virtualPathPrefix").GetString() ?? "/";
                string ptype = doc.RootElement.GetProperty("principalType").GetString() ?? "User";
                Guid pid = doc.RootElement.GetProperty("principalId").GetGuid();
                string effect = doc.RootElement.GetProperty("effect").GetString() ?? "Allow";
                int mask = doc.RootElement.GetProperty("permissionsMask").GetInt32();

                if (acls.Any(a => a.VirtualPathPrefix == vp && a.PrincipalType == ptype && a.PrincipalId == pid))
                {
                    return JsonResponse(HttpStatusCode.Conflict, new
                    {
                        error = "同じ仮想パスと対象ユーザー・グループの ACL はすでに登録されています。変更する場合は一覧から「編集」を行ってください。",
                        errors = new[] { "同じ仮想パスと対象ユーザー・グループの ACL はすでに登録されています。変更する場合は一覧から「編集」を行ってください。" },
                    });
                }

                var created = new DesktopAclEntry(Guid.NewGuid(), vp, ptype, pid, effect, mask);
                acls.Add(created);
                return JsonResponse(HttpStatusCode.Created, created);
            }

            if (path.StartsWith("/api/v1/acls/", StringComparison.Ordinal) && req.Method == HttpMethod.Put)
            {
                lastAclCall = "PUT";
                Guid id = Guid.Parse(path["/api/v1/acls/".Length..]);
                string body = req.Content?.ReadAsStringAsync().Result ?? "{}";
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                string vp = doc.RootElement.GetProperty("virtualPathPrefix").GetString() ?? "/";
                string ptype = doc.RootElement.GetProperty("principalType").GetString() ?? "User";
                Guid pid = doc.RootElement.GetProperty("principalId").GetGuid();
                string effect = doc.RootElement.GetProperty("effect").GetString() ?? "Allow";
                int mask = doc.RootElement.GetProperty("permissionsMask").GetInt32();

                int idx = acls.FindIndex(a => a.Id == id);
                acls[idx] = new DesktopAclEntry(id, vp, ptype, pid, effect, mask);
                return JsonResponse(HttpStatusCode.OK, acls[idx]);
            }

            if (path.StartsWith("/api/v1/acls/", StringComparison.Ordinal) && req.Method == HttpMethod.Delete)
            {
                lastAclCall = "DELETE";
                deletedAclId = Guid.Parse(path["/api/v1/acls/".Length..]);
                acls.RemoveAll(a => a.Id == deletedAclId.Value);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) 接続テスト成功・失敗が選択中詳細設定カード上部バナーへ表示されること
        vm.VfsPhysicalPathsText = @"C:\data";
        await vm.TestVfsMountCommand.ExecuteAsync(null);
        vm.HasVfsDetailFeedback.Should().BeTrue();
        vm.HasVfsDetailError.Should().BeFalse();
        vm.VfsDetailFeedbackMessage.Should().Contain("接続テストに成功しました");

        vm.VfsPhysicalPathsText = @"Z:\missing";
        await vm.TestVfsMountCommand.ExecuteAsync(null);
        vm.HasVfsDetailFeedback.Should().BeFalse();
        vm.HasVfsDetailError.Should().BeTrue();
        vm.VfsDetailErrorMessage.Should().Contain("接続テストに失敗しました");

        // 2) ACL 初期読込後、既定状態は「ACL 追加」であること
        await vm.LoadAclsCommand.ExecuteAsync(null);
        vm.AclFormTitle.Should().Be("ACL 追加");
        vm.AclSubmitButtonText.Should().Be("ACL 追加");
        vm.IsEditingAcl.Should().BeFalse();

        // 3) 重複登録時は 409 エラーがインライン赤枠へ表示されること
        vm.AclMatrix.SelectedVirtualPath = "/docs";
        vm.SelectedAclPrincipal = vm.AclPrincipals.First(p => p.PrincipalId == aliceId);
        await vm.SaveAclCommand.ExecuteAsync(null);
        lastAclCall.Should().Be("POST");
        vm.HasAclError.Should().BeTrue();
        vm.AclErrorMessage.Should().Contain("すでに登録されています");

        // 4) 一覧から「編集」すると「ACL 編集」「ACL 更新」へ切り替わり、更新・キャンセルできること
        AclDisplayEntry firstEntry = vm.AclDisplayEntries.Single();
        vm.StartEditAclCommand.Execute(firstEntry);
        vm.IsEditingAcl.Should().BeTrue();
        vm.AclFormTitle.Should().Be("ACL 編集");
        vm.AclSubmitButtonText.Should().Be("ACL 更新");
        vm.AclEffect = "Deny";
        vm.AclMatrix.AllowWrite = true;
        await vm.SaveAclCommand.ExecuteAsync(null);
        lastAclCall.Should().Be("PUT");
        vm.IsEditingAcl.Should().BeFalse();
        vm.AclSubmitButtonText.Should().Be("ACL 追加");
        vm.HasAclFeedback.Should().BeTrue();
        vm.AclFeedbackMessage.Should().Contain("更新しました");
        vm.AclDisplayEntries.Single().Effect.Should().Be("Deny");
        vm.AclDisplayEntries.Single().PermissionsMask.Should().Be(7);

        vm.StartEditAclCommand.Execute(vm.AclDisplayEntries.Single());
        vm.CancelEditAclCommand.Execute(null);
        vm.IsEditingAcl.Should().BeFalse();

        // 5) 削除確認パネル経由で ACL を削除できること
        AclDisplayEntry toDelete = vm.AclDisplayEntries.Single();
        vm.RequestDeleteAclCommand.Execute(toDelete);
        vm.HasPendingDeleteAcl.Should().BeTrue();
        vm.PendingDeleteAclPrompt.Should().Contain("[ユーザー] alice");
        await vm.ConfirmDeleteAclCommand.ExecuteAsync(null);
        lastAclCall.Should().Be("DELETE");
        deletedAclId.Should().Be(toDelete.Id);
        vm.AclDisplayEntries.Should().BeEmpty();
        vm.HasAclFeedback.Should().BeTrue();
        vm.AclFeedbackMessage.Should().Contain("削除しました");
    }

    /// <summary>
    /// [UI019_Scr010_TrafficHistoryGraphScalingAndLifecycle]
    /// SCR-010 トラフィックグラフの履歴 API 読込、サマリ数値・Y 軸自動スケーリング・displayTimeZone 時刻変換・レンジ切替・画面遷移/ログアウト時タイマー停止を検証します。
    /// </summary>
    [Fact]
    public async Task UI019_Scr010_TrafficHistoryGraphScalingAndLifecycle()
    {
        var requestedSeconds = new List<string>();
        bool returnZero = false;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? "";
            if (path == "/api/v1/dashboard/traffic-history" && req.Method == HttpMethod.Get)
            {
                requestedSeconds.Add(req.RequestUri?.Query ?? "");
                if (returnZero)
                {
                    return JsonResponse(HttpStatusCode.OK, new DesktopTrafficHistory(
                        0,
                        0,
                        0,
                        0,
                        [
                            new DesktopTrafficPoint(new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.Zero), 0, 0),
                            new DesktopTrafficPoint(new DateTimeOffset(2026, 12, 8, 1, 5, 0, TimeSpan.Zero), 0, 0),
                        ]));
                }

                return JsonResponse(HttpStatusCode.OK, new DesktopTrafficHistory(
                    2_097_152,
                    524_288,
                    10_485_760,
                    2_097_152,
                    [
                        new DesktopTrafficPoint(new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.Zero), 1_048_576, 262_144),
                        new DesktopTrafficPoint(new DateTimeOffset(2026, 12, 8, 1, 2, 30, TimeSpan.Zero), 1_572_864, 524_288),
                        new DesktopTrafficPoint(new DateTimeOffset(2026, 12, 8, 1, 5, 0, TimeSpan.Zero), 2_097_152, 524_288),
                    ]));
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new { displayTimeZone = "Asia/Tokyo" });
            }

            return JsonResponse(HttpStatusCode.OK, new { ok = true });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm.ActiveDisplayTimeZone = "Asia/Tokyo";

        // 1) デフォルト（5分 = 300秒）取得時に MB/s スケールおよび JST X 軸目盛りが構築されること
        await vm.RefreshTrafficHistoryCommand.ExecuteAsync(null);
        requestedSeconds.Should().Contain("?seconds=300");
        vm.TrafficOutRateText.Should().Be("2.00 MB/s");
        vm.TrafficInRateText.Should().Be("512.00 KB/s");
        vm.TrafficTotalOutText.Should().Be("10.00 MB");
        vm.TrafficTotalInText.Should().Be("2.00 MB");
        vm.OutLinePoints.Should().HaveCount(3);
        vm.OutAreaPoints.Should().HaveCount(5);
        vm.InLinePoints.Should().HaveCount(3);
        vm.TrafficYTick4.Should().Contain("MB/s");
        vm.TrafficXTick0.Should().Be("10:00:00");
        vm.TrafficXTick4.Should().Be("10:05:00");

        // 2) 全 0 データ時は見やすい既定スケール（10.0 KB/s）になること
        returnZero = true;
        await vm.RefreshTrafficHistoryCommand.ExecuteAsync(null);
        vm.TrafficOutRateText.Should().Be("0.00 KB/s");
        vm.TrafficYTick4.Should().Be("10.0 KB/s");

        // 3) レンジ選択肢切替で 60 秒 / 600 秒が選択可能であること
        vm.SelectedTrafficRange = vm.TrafficRangeOptions.First(r => r.Seconds == 60);
        await vm.RefreshTrafficHistoryCommand.ExecuteAsync(null);
        requestedSeconds.Should().Contain("?seconds=60");

        // 4) 他画面遷移およびログアウト時も例外なくタイマーを停止できること
        vm.NavigateTo(new ScreenNavigationItem("SCR-020", "FTPユーザー管理"));
        await vm.LogoutCommand.ExecuteAsync(null);
        vm.IsAuthenticated.Should().BeFalse();
    }

    /// <summary>
    /// [UI020_NavigationMenuNamesAndScreenTitles_AreUnified]
    /// サイドバーのメニュー名および各画面のタイトル表記に <c>SCR-***</c> が含まれず、統一された名称で遷移・ヘルプ表示されることを検証します。
    /// </summary>
    [Fact]
    public async Task UI020_NavigationMenuNamesAndScreenTitles_AreUnified()
    {
        var handler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, new { isInitialized = true }));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };

        // 未ログイン状態: SCR-003 が「管理者ログイン」(SCR-*** なし)であること
        await vm.CheckBootstrapAndNavigateAsync();
        ScreenNavigationItem scr003 = vm.NavigationItems.Single(n => n.ScreenId == "SCR-003");
        scr003.Title.Should().Be("管理者ログイン");
        vm.ActiveScreenTitle.Should().Be("管理者ログイン");

        // ログイン後: 全メニュー名・遷移先タイトル・ヘルプ見出しに SCR-*** が含まれないこと
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        var navMap = vm.NavigationItems.ToDictionary(n => n.ScreenId, n => n.Title, StringComparer.Ordinal);
        navMap["SCR-032"].Should().Be("ストレージ管理");
        navMap["SCR-040"].Should().Be("サーバー設定");
        navMap["SCR-042"].Should().Be("管理者 & 資格情報");
        navMap["SCR-043"].Should().Be("ログ管理 & 監査");
        navMap["SCR-045"].Should().Be("モジュール管理");
        navMap["SCR-050"].Should().Be("ヘルプ & バージョン情報");

        foreach (string screenId in new[] { "SCR-010", "SCR-020", "SCR-030", "SCR-032", "SCR-040", "SCR-041", "SCR-042", "SCR-043", "SCR-044", "SCR-045", "SCR-050" })
        {
            navMap[screenId].Should().NotMatchRegex(@"SCR-\d{3}");
            ScreenNavigationItem target = vm.NavigationItems.Single(n => n.ScreenId == screenId);
            vm.NavigateTo(target);
            vm.ActiveScreenTitle.Should().Be(navMap[screenId]);
            vm.ActiveScreenTitle.Should().NotMatchRegex(@"SCR-\d{3}");
        }

        foreach (var tip in vm.HelpTipItems)
        {
            tip.Title.Should().NotMatchRegex(@"SCR-\d{3}");
            tip.Details.Should().NotMatchRegex(@"SCR-\d{3}");
        }
    }

    /// <summary>
    /// [UT_DESK_HELP_DOCS_001_HelpDocsUiHasReleaseLinkFolderButtonsAndNoHardcodedSlashDocs]
    /// Desktop SCR-050 ドキュメントカードにリリースリンク・データフォルダ操作ボタンが結線され、ハードコード /docs 結合がないことを検証します。
    /// </summary>
    [Fact]
    public void UT_DESK_HELP_DOCS_001_HelpDocsUiHasReleaseLinkFolderButtonsAndNoHardcodedSlashDocs()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
        {
            dir = dir.Parent;
        }

        string repoRoot = dir?.FullName ?? Directory.GetCurrentDirectory();
        string axaml = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        string helpVm = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Desktop", "ViewModels", "MainWindowViewModel.Help.cs"));

        axaml.Should().Contain("ShowLocalDocsMissingActions");
        axaml.Should().Contain("OpenDocsReleasePageCommand");
        axaml.Should().Contain("OpenDataDirectoryCommand");
        axaml.Should().Contain("ShowOpenLocalDataFolderButton");
        axaml.Should().Contain("CopyDataDirectoryPathCommand");
        axaml.Should().Contain("DocsActionFeedbackMessage");

        helpVm.Should().NotContain("{info.DataDirectory}/docs");
        helpVm.Should().NotContain("閉域環境では GitHub Releases の jinraiftpd-docs-vX.Y.Z.zip");
        helpVm.Should().Contain("psi.ArgumentList.Add(safePath)");
    }

    /// <summary>
    /// [UT_DESK_DASH_MULTISELECT_001_ServerBrowserSupportsMultiSelectPersistenceAndBulkKick]
    /// Desktop SERVER BROWSER の複数選択・件数ラベル・インスペクタ見出し・更新時の選択維持・一括 Kick（全成功/一部失敗）および XAML バインディングを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESK_DASH_MULTISELECT_001_ServerBrowserSupportsMultiSelectPersistenceAndBulkKick()
    {
        var disconnectedTokens = new List<string>();
        bool failSecond = false;
        var clients = new List<DesktopDashboardSessionDetail>
        {
            CreateDashSession("tok-1", "alice", "192.0.2.1"),
            CreateDashSession("tok-2", "bob", "192.0.2.2"),
            CreateDashSession("tok-3", "carol", "192.0.2.3"),
        };

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/dashboard/snapshot")
            {
                var snap = new DesktopDashboardSnapshot(
                    Server: new DesktopDashboardServerInfo(
                        ServerName: "JinraiFTPD",
                        Address: "0.0.0.0",
                        LanIps: "127.0.0.1",
                        PortsDisplay: "21 (Explicit FTPS)",
                        MaxUsers: 100,
                        TimeoutSeconds: 300,
                        StartupTimeUtc: DateTimeOffset.UtcNow,
                        ServerState: "running",
                        OutputBytesTotal: 0,
                        InputBytesTotal: 0,
                        OutSpeedKbps: 0,
                        InSpeedKbps: 0,
                        ConfigGeneration: 1,
                        ActiveConnections: clients.Count,
                        ActiveTransfers: 0),
                    Clients: clients.ToList(),
                    Logs: []);
                return JsonResponse(HttpStatusCode.OK, snap);
            }

            if (path == "/api/v1/system/status")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopSystemStatus(
                    HostStatus: "Running",
                    EngineStatus: "Connected",
                    ActiveConnections: clients.Count,
                    ActiveTransfers: 0,
                    MemoryBytes: 0,
                    ConfigGeneration: 1));
            }

            if (path.StartsWith("/api/v1/sessions/", StringComparison.Ordinal) && path.EndsWith("/disconnect", StringComparison.Ordinal))
            {
                string tok = path["/api/v1/sessions/".Length..^"/disconnect".Length];
                disconnectedTokens.Add(tok);
                if (failSecond && tok == "tok-2")
                {
                    return JsonResponse(HttpStatusCode.InternalServerError, new { error = "boom" });
                }

                clients.RemoveAll(c => c.SessionToken == tok);
                return JsonResponse(HttpStatusCode.OK, new { disconnected = true });
            }

            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm.DashboardAutoRefresh = false;

        await vm.RefreshDashboardAsync();
        vm.DashboardKickButtonText.Should().Be("セッション強制切断 (Kick)");
        vm.CanKickSelectedSessions.Should().BeFalse();

        // 2 件選択
        var n1 = vm.DashboardTreeNodes.Single(n => n.SessionToken == "tok-1");
        var n2 = vm.DashboardTreeNodes.Single(n => n.SessionToken == "tok-2");
        vm.SelectedDashboardTreeNodes.Add(n1);
        vm.SelectedDashboardTreeNodes.Add(n2);
        vm.SelectedClientCount.Should().Be(2);
        vm.CanKickSelectedSessions.Should().BeTrue();
        vm.DashboardKickButtonText.Should().Be("セッション強制切断 (Kick / 2 件)");
        vm.DashboardInspectorTitle.Should().Contain("選択中 2 件");

        // 自動更新で tok-2 が消えても tok-1 の選択は維持され、tok-2 は除外される
        clients.RemoveAll(c => c.SessionToken == "tok-2");
        await vm.RefreshDashboardAsync();
        vm.SelectedClientCount.Should().Be(1);
        vm.SelectedClientSessionTokens.Should().BeEquivalentTo(["tok-1"]);
        vm.DashboardKickButtonText.Should().Be("セッション強制切断 (Kick)");

        // tok-2 を復活させ、一部失敗を含む一括 Kick を検証
        clients.Add(CreateDashSession("tok-2", "bob", "192.0.2.2"));
        await vm.RefreshDashboardAsync();
        vm.SelectedDashboardTreeNodes.Add(vm.DashboardTreeNodes.Single(n => n.SessionToken == "tok-2"));
        failSecond = true;
        disconnectedTokens.Clear();
        await vm.KickSelectedSessionCommand.ExecuteAsync(null);
        disconnectedTokens.Should().BeEquivalentTo(["tok-1", "tok-2"]);
        vm.SelectedClientCount.Should().Be(0);
        vm.OperationFeedback.Should().Be("1 件を強制切断 (Kick) し、1 件に失敗しました。");

        // 残り 2 件の全成功一括 Kick を検証
        failSecond = false;
        disconnectedTokens.Clear();
        vm.SelectedDashboardTreeNodes.Add(vm.DashboardTreeNodes.Single(n => n.SessionToken == "tok-2"));
        vm.SelectedDashboardTreeNodes.Add(vm.DashboardTreeNodes.Single(n => n.SessionToken == "tok-3"));
        await vm.KickSelectedSessionCommand.ExecuteAsync(null);
        disconnectedTokens.Should().BeEquivalentTo(["tok-2", "tok-3"]);
        vm.OperationFeedback.Should().Be("2 件のセッションを強制切断 (Kick) しました。");

        // XAML バインディング検証
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
        {
            dir = dir.Parent;
        }

        string repoRoot = dir?.FullName ?? Directory.GetCurrentDirectory();
        string axaml = File.ReadAllText(Path.Combine(repoRoot, "src", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml"));
        axaml.Should().Contain("SelectionMode=\"Multiple\"");
        axaml.Should().Contain("SelectedItems=\"{Binding SelectedDashboardTreeNodes}\"");
        axaml.Should().Contain("DashboardKickButtonText");
        axaml.Should().Contain("CanKickSelectedSessions");
    }

    private static DesktopDashboardSessionDetail CreateDashSession(string token, string user, string ip) =>
        new(
            SessionToken: token,
            Username: user,
            ClientIp: ip,
            DomainName: "N/A",
            Memo: string.Empty,
            CurrentVirtualDirectory: "/",
            LastCommand: "IDLE",
            LastDownloadSpeedKbps: 0,
            LastUploadSpeedKbps: 0,
            SessionDownloadBytes: 0,
            SessionUploadBytes: 0,
            TransferDisplay: "0/0 bytes",
            ClientType: "FileZilla",
            RealtimeSpeedKbps: 0,
            EstimatedRemainingDisplay: "-",
            ConnectedDurationDisplay: "10sec",
            IdleDurationDisplay: "2sec",
            RateLimitDisplay: "unlimited",
            UserDownloadedBytes: 0,
            UserUploadedBytes: 0,
            UserLevel: "Normal",
            GroupNames: "-");

    /// <summary>
    /// [UI021_Scr044_SuperAdminVisibilityBackupExportPreviewAndRestoreFlow]
    /// SCR-044(バックアップ &amp; リストア)の SuperAdmin 限定表示制御、エクスポート検証・保存、プレビュー取得、確認パネル経由のリストア実行を検証します。
    /// </summary>
    [Fact]
    public async Task UI021_Scr044_SuperAdminVisibilityBackupExportPreviewAndRestoreFlow()
    {
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/backup/export" && req.Method == HttpMethod.Post)
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"formatVersion\":1,\"ciphertextBase64\":\"TEST\"}", System.Text.Encoding.UTF8, "application/json"),
                };
                resp.Content.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("attachment")
                {
                    FileName = "jinraiftpd-backup-20261208-120000.jfbak",
                };
                return resp;
            }

            if (path == "/api/v1/backup/preview" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopBackupPreview(
                    FormatVersion: 1,
                    AppVersion: "0.1.0-test",
                    CreatedAtUtc: new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero),
                    Categories:
                    [
                        new DesktopBackupCategorySummary("serverSettings", "サーバー設定", "設定項目: 1 件", 1),
                        new DesktopBackupCategorySummary("ftpUsersAndGroups", "FTPユーザー & グループ", "FTPユーザー: 3 件 / グループ: 1 件", 3),
                        new DesktopBackupCategorySummary("adminAccounts", "管理者アカウント", "管理者: 1 件 / 資格情報: 1 件 / パスキー: 0 件", 1),
                    ]));
            }

            if (path == "/api/v1/backup/restore" && req.Method == HttpMethod.Post)
            {
                string body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                body.Should().Contain("\"ftpUsersAndGroups\"");
                return JsonResponse(HttpStatusCode.OK, new DesktopBackupRestoreResult(
                    RestoredCategories: ["ftpUsersAndGroups"],
                    PreRestoreBackupFileName: "pre-restore-20261208-120500.jfbak",
                    RequiresRestart: false,
                    RequiresReload: false,
                    ManagementCertSwitched: false,
                    SessionMayInvalidate: false,
                    Message: "選択した設定のリストアが完了しました。",
                    Notices: ["実行前の設定をサーバー側へ自動退避しました(pre-restore-20261208-120500.jfbak)"]));
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
        };

        // 1) ロール別メニュー表示: Operator / Auditor では非表示、SuperAdmin のみ表示されること
        vm.ApplyAuthenticatedSession("op", "Operator");
        vm.NavigationItems.Any(n => n.ScreenId == "SCR-044").Should().BeFalse();

        vm.ApplyAuthenticatedSession("auditor", "Auditor");
        vm.NavigationItems.Any(n => n.ScreenId == "SCR-044").Should().BeFalse();

        vm.ApplyAuthenticatedSession("super", "SuperAdmin");
        ScreenNavigationItem scr044 = vm.NavigationItems.Single(n => n.ScreenId == "SCR-044");
        scr044.Title.Should().Be("バックアップ & リストア");
        vm.NavigateTo(scr044);
        vm.IsScr044.Should().BeTrue();

        // 2) エクスポート: 短いパスフレーズは API 送信前に赤枠エラー表示
        vm.BackupExportPassphrase = "short";
        vm.BackupExportPassphraseConfirm = "short";
        await vm.ExportBackupCommand.ExecuteAsync(null);
        vm.HasBackupExportError.Should().BeTrue();
        vm.BackupExportErrorMessage.Should().Contain("12 文字以上");

        // 正しいパスフレーズ入力時は API 経由生成＆保存デリゲート経由で成功通知が表示されること
        string? savedFileName = null;
        string? savedContent = null;
        vm.SaveBackupFileAsync = (fileName, content) =>
        {
            savedFileName = fileName;
            savedContent = content;
            return Task.FromResult(true);
        };
        vm.BackupExportPassphrase = "ValidBackupPass!2026";
        vm.BackupExportPassphraseConfirm = "ValidBackupPass!2026";
        await vm.ExportBackupCommand.ExecuteAsync(null);
        vm.HasBackupExportError.Should().BeFalse();
        vm.HasBackupExportFeedback.Should().BeTrue();
        savedFileName.Should().Be("jinraiftpd-backup-20261208-120000.jfbak");
        savedContent.Should().Contain("\"formatVersion\":1");

        // 3) プレビュー・リストア範囲選択・確認パネル・実行フロー
        vm.PickBackupFileAsync = () => Task.FromResult<(string FileName, string Content)?>(("sample.jfbak", savedContent!));
        await vm.PickBackupFileAsyncCommandCommand.ExecuteAsync(null);
        vm.BackupRestoreFileName.Should().Be("sample.jfbak");

        vm.BackupRestorePassphrase = "ValidBackupPass!2026";
        await vm.PreviewBackupCommand.ExecuteAsync(null);
        vm.HasBackupPreview.Should().BeTrue();
        vm.BackupPreviewAppVersion.Should().Be("0.1.0-test");
        vm.BackupPreviewSummaries.Should().HaveCount(3);
        vm.CanSelectBackupRestoreFtpUsersAndGroups.Should().BeFalse(); // 一括モード時は個別チェック無効

        // 個別選択へ切替し、管理者アカウント選択時は確認警告が表示されること
        vm.IsBackupRestoreAllMode = false;
        vm.IsBackupRestoreCustomMode = true;
        vm.CanSelectBackupRestoreAdminAccounts.Should().BeTrue();
        vm.BackupRestoreAdminAccounts = true;
        vm.RequestRestoreBackupCommand.Execute(null);
        vm.IsBackupRestoreConfirmVisible.Should().BeTrue();
        vm.BackupRestoreConfirmMessage.Should().Contain("管理者アカウント");
        vm.CancelRestoreBackupCommand.Execute(null);
        vm.IsBackupRestoreConfirmVisible.Should().BeFalse();

        // FTPユーザー & グループのみを選択して確定リストア実行
        vm.BackupRestoreAdminAccounts = false;
        vm.BackupRestoreServerSettings = false;
        vm.BackupRestoreFtpUsersAndGroups = true;
        vm.RequestRestoreBackupCommand.Execute(null);
        vm.IsBackupRestoreConfirmVisible.Should().BeTrue();
        await vm.ConfirmRestoreBackupCommand.ExecuteAsync(null);

        vm.IsBackupRestoreConfirmVisible.Should().BeFalse();
        vm.HasBackupRestoreError.Should().BeFalse();
        vm.HasBackupRestoreFeedback.Should().BeTrue();
        vm.BackupRestoreFeedbackMessage.Should().Contain("pre-restore-20261208-120500.jfbak");
    }

    /// <summary>
    /// [UI022_Scr040_NotificationsAndSidebarSubmenuNavigation]
    /// SCR-040 サーバー設定サイドバーのサブメニュー展開・セクションジャンプ・ハイライト制御、およびイベント通知設定の読込・保存・テスト送信フローを検証します。
    /// </summary>
    [Fact]
    public async Task UI022_Scr040_NotificationsAndSidebarSubmenuNavigation()
    {
        string? lastSavedJson = null;
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/network/local-addresses")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopLocalNetworkAddresses(["127.0.0.1"], ["::1"]));
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 3,
                    NotifyOnTlsAutoRenewFailure: true,
                    NotifyOnTlsCertExpiring: true,
                    NotifyOnLoginBruteForce: true,
                    NotifyOnServerLifecycle: true,
                    NotifyOnStorageWarning: false,
                    NotificationCooldownSeconds: 300,
                    NotificationWebhookEnabled: true,
                    NotificationWebhookType: "Discord",
                    NotificationWebhookUrl: "https://discord.com/api/webhooks/1/abc",
                    NotificationEmailEnabled: true,
                    NotificationSmtpHost: "smtp.example.com",
                    NotificationSmtpPort: 587,
                    NotificationSmtpSecurity: "StartTls",
                    NotificationSmtpUsername: "notify-user",
                    NotificationSmtpPasswordConfigured: true,
                    NotificationEmailFrom: "ftp@example.com",
                    NotificationEmailTo: "ops@example.com"));
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Put)
            {
                lastSavedJson = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 4,
                    NotifyOnTlsAutoRenewFailure: true,
                    NotifyOnTlsCertExpiring: true,
                    NotifyOnLoginBruteForce: true,
                    NotifyOnServerLifecycle: true,
                    NotifyOnStorageWarning: true,
                    NotificationCooldownSeconds: 180,
                    NotificationWebhookEnabled: true,
                    NotificationWebhookType: "Slack",
                    NotificationWebhookUrl: "https://hooks.slack.com/services/1/2",
                    NotificationEmailEnabled: true,
                    NotificationSmtpHost: "smtp.example.com",
                    NotificationSmtpPort: 587,
                    NotificationSmtpSecurity: "StartTls",
                    NotificationSmtpUsername: "notify-user",
                    NotificationSmtpPasswordConfigured: true,
                    NotificationEmailFrom: "ftp@example.com",
                    NotificationEmailTo: "ops@example.com"));
            }

            if (path == "/api/v1/settings/notifications/test-webhook" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopNotificationTestResult(true, "Webhook テスト通知を送信しました(HTTP 204)"));
            }

            if (path == "/api/v1/settings/notifications/test-email" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.BadRequest, new { error = "SMTP 認証に失敗しました(535)" });
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
        };

        var scrolledSections = new List<string>();
        vm.ScrollToSettingsSection = id => scrolledSections.Add(id);

        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) SCR-040 外の画面からサブメニューセクションへジャンプすると自動で SCR-040 へ遷移＋展開＋ハイライト＋スクロールすること
        vm.NavigateTo(vm.NavigationItems.Single(n => n.ScreenId == "SCR-010"));
        vm.IsSettingsSubmenuExpanded.Should().BeFalse();

        vm.JumpToSettingsSectionCommand.Execute("scr040-sec-8");
        vm.IsScr040.Should().BeTrue();
        vm.IsSettingsSubmenuExpanded.Should().BeTrue();
        vm.ActiveSettingsSectionId.Should().Be("scr040-sec-8");
        vm.SettingsSectionItems.Single(s => s.SectionId == "scr040-sec-8").IsActive.Should().BeTrue();
        scrolledSections.Should().Contain("scr040-sec-8");

        // 別画面へ移動するとサブメニューが折りたたまれること
        vm.NavigateTo(vm.NavigationItems.Single(n => n.ScreenId == "SCR-020"));
        vm.IsSettingsSubmenuExpanded.Should().BeFalse();

        // 2) SCR-040 設定読み込み時に通知項目・設定済み SMTP パスワード状態が反映され、平文パスワード入力欄は空であること
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingWebhookEnabled.Should().BeTrue();
        vm.SettingWebhookUrl.Should().Be("https://discord.com/api/webhooks/1/abc");
        vm.SettingEmailEnabled.Should().BeTrue();
        vm.SettingSmtpPort.Should().Be(587);
        vm.IsSmtpPasswordConfigured.Should().BeTrue();
        vm.SettingSmtpPasswordInput.Should().BeEmpty();

        // 3) Webhook / メールテスト送信結果がそれぞれの結果バナーへ反映されること
        await vm.TestWebhookNotificationCommand.ExecuteAsync(null);
        vm.HasWebhookTestFeedback.Should().BeTrue();
        vm.IsWebhookTestError.Should().BeFalse();
        vm.WebhookTestFeedback.Should().Contain("204");

        await vm.TestEmailNotificationCommand.ExecuteAsync(null);
        vm.HasEmailTestFeedback.Should().BeTrue();
        vm.IsEmailTestError.Should().BeTrue();
        vm.EmailTestFeedback.Should().Contain("535");

        // 4) 設定変更保存時に通知パラメータが PUT API へ送信されること
        vm.SettingNotifyStorageWarning = true;
        vm.SettingNotificationCooldownSeconds = 180;
        vm.SelectedWebhookTypeOption = vm.WebhookTypeOptions.Single(o => o.Value == "Slack");
        vm.SettingWebhookUrl = "https://hooks.slack.com/services/1/2";
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        lastSavedJson.Should().Contain("\"notificationCooldownSeconds\":180");
        lastSavedJson.Should().Contain("\"notificationWebhookType\":\"Slack\"");
        vm.SettingSmtpPasswordInput.Should().BeEmpty();
    }

    /// <summary>
    /// [UI023_Scr040_AutoIpBlockSettingsListManualAddUnblockAndClearAll]
    /// SCR-040 セクション 9 自動 IP ブロック設定の読込・保存・一覧表示(無期限表記)・手動追加・個別解除・すべて解除確認フローを検証します。
    /// </summary>
    [Fact]
    public async Task UI023_Scr040_AutoIpBlockSettingsListManualAddUnblockAndClearAll()
    {
        string? lastSavedSettingsJson = null;
        var blocks = new List<DesktopIpBlockItem>
        {
            new(
                Guid.NewGuid(),
                "198.51.100.10",
                "Auto",
                "Ftp",
                "FTPS ログイン連続失敗(5 回 / 10 分内)",
                5,
                new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero),
                null),
        };

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/network/local-addresses")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopLocalNetworkAddresses(["127.0.0.1"], ["::1"]));
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 5,
                    AutoIpBlockEnabled: true,
                    AutoIpBlockMaxFailures: 5,
                    AutoIpBlockWindowMinutes: 10,
                    AutoIpBlockDurationMinutes: 30,
                    AutoIpBlockMonitorFtp: true,
                    AutoIpBlockMonitorManagement: true,
                    AutoIpBlockWhitelist: ["127.0.0.1", "::1", "192.168.1.0/24"]));
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Put)
            {
                lastSavedSettingsJson = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 6,
                    AutoIpBlockEnabled: true,
                    AutoIpBlockMaxFailures: 8,
                    AutoIpBlockWindowMinutes: 15,
                    AutoIpBlockDurationMinutes: 60,
                    AutoIpBlockMonitorFtp: true,
                    AutoIpBlockMonitorManagement: false,
                    AutoIpBlockWhitelist: ["127.0.0.1", "::1", "10.0.0.0/8"]));
            }

            if (path == "/api/v1/security/ip-blocks" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, blocks.ToArray());
            }

            if (path == "/api/v1/security/ip-blocks" && req.Method == HttpMethod.Post)
            {
                blocks.Add(new DesktopIpBlockItem(
                    Guid.NewGuid(),
                    "203.0.113.25",
                    "Manual",
                    "Manual",
                    "不審アクセス",
                    0,
                    new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero),
                    new DateTimeOffset(2026, 12, 14, 2, 30, 0, TimeSpan.Zero)));
                return JsonResponse(HttpStatusCode.Created, new { message = "IP '203.0.113.25' をブロックしました。" });
            }

            if (path == "/api/v1/security/ip-blocks/198.51.100.10" && req.Method == HttpMethod.Delete)
            {
                blocks.RemoveAll(b => b.IpAddress == "198.51.100.10");
                return JsonResponse(HttpStatusCode.OK, new { message = "IP '198.51.100.10' のブロックを解除しました。" });
            }

            if (path == "/api/v1/security/ip-blocks" && req.Method == HttpMethod.Delete)
            {
                int cnt = blocks.Count;
                blocks.Clear();
                return JsonResponse(HttpStatusCode.OK, new DesktopIpBlockClearResult(cnt, $"{cnt} 件の IP ブロックをすべて解除しました。"));
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
        };

        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) 設定およびブロック一覧の読み込み検証(無期限時は「無期限」表示)
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        await vm.LoadIpBlocksCommand.ExecuteAsync(null);
        vm.SettingAutoIpBlockEnabled.Should().BeTrue();
        vm.SettingAutoIpBlockWhitelistText.Should().Contain("192.168.1.0/24");
        vm.IpBlockRows.Should().ContainSingle(r => r.IpAddress == "198.51.100.10" && r.BlockTypeDisplay == "自動" && r.ExpiresAtDisplay == "無期限");
        vm.HasEmptyIpBlockList.Should().BeFalse();

        // 2) 手動ブロック追加 -> 個別解除 -> 全解除確認パネルフロー
        vm.ManualBlockIpInput = "203.0.113.25";
        vm.ManualBlockReasonInput = "不審アクセス";
        vm.ManualBlockDurationMinutes = 30;
        await vm.AddManualIpBlockCommand.ExecuteAsync(null);
        vm.HasIpBlockError.Should().BeFalse();
        vm.IpBlockFeedbackMessage.Should().Contain("203.0.113.25");
        vm.IpBlockRows.Should().HaveCount(2);

        await vm.UnblockIpCommand.ExecuteAsync("198.51.100.10");
        vm.IpBlockRows.Should().ContainSingle(r => r.IpAddress == "203.0.113.25");

        vm.RequestClearAllIpBlocksCommand.Execute(null);
        vm.IsIpBlockClearConfirmVisible.Should().BeTrue();
        await vm.ConfirmClearAllIpBlocksCommand.ExecuteAsync(null);
        vm.IsIpBlockClearConfirmVisible.Should().BeFalse();
        vm.IpBlockRows.Should().BeEmpty();
        vm.HasEmptyIpBlockList.Should().BeTrue();

        // 3) セクション 9 の設定項目が PUT /api/v1/settings に送信されること
        vm.SettingAutoIpBlockMaxFailures = 8;
        vm.SettingAutoIpBlockWindowMinutes = 15;
        vm.SettingAutoIpBlockDurationMinutes = 60;
        vm.SettingAutoIpBlockMonitorManagement = false;
        vm.SettingAutoIpBlockWhitelistText = "127.0.0.1\n::1\n10.0.0.0/8";
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        lastSavedSettingsJson.Should().Contain("\"autoIpBlockMaxFailures\":8");
        lastSavedSettingsJson.Should().Contain("\"10.0.0.0/8\"");
    }

    /// <summary>
    /// [UI024_Scr044_AutoBackupSettingsServerFileListPruneAndSelectRestore]
    /// SCR-044 の定期自動バックアップ設定・80%容量警告・ページ分割一覧・手動削除・選択リストア引き継ぎを検証します。
    /// </summary>
    [Fact]
    public async Task UI024_Scr044_AutoBackupSettingsServerFileListPruneAndSelectRestore()
    {
        string? savedAutoPayload = null;
        string? restoreReqPayload = null;
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            string query = req.RequestUri.Query;

            if (path == "/api/v1/backup/auto/settings" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopAutoBackupSettings(
                    Enabled: true,
                    ScheduleFrequency: "Daily",
                    DayOfWeek: 0,
                    TimeOfDay: "03:00",
                    BackupDirectory: "D:\\data\\backups\\auto",
                    DefaultBackupDirectory: "D:\\data\\backups\\auto",
                    Mode: "all",
                    Categories: ["serverSettings", "ftpUsersAndGroups", "vfsAndAcl", "tlsCertificates", "adminAccounts"],
                    PassphraseConfigured: true,
                    RetentionDays: 30,
                    KeepAtLeastOne: true,
                    LastRunAtUtc: new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero),
                    LastRunStatus: "Success",
                    LastRunMessage: "定期自動バックアップを作成しました",
                    LastRunFileName: "jinraiftpd-auto-20261214-010000.jfbak",
                    DriveName: "D:\\",
                    DriveUsagePercent: 45.2,
                    DriveAvailableBytes: 548_000_000_000L,
                    DriveTotalBytes: 1_000_000_000_000L,
                    DriveCapacityWarning: false));
            }

            if (path == "/api/v1/backup/auto/settings" && req.Method == HttpMethod.Put)
            {
                savedAutoPayload = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopAutoBackupSettings(
                    Enabled: true,
                    ScheduleFrequency: "Weekly",
                    DayOfWeek: 1,
                    TimeOfDay: "04:15",
                    BackupDirectory: "D:\\data\\backups\\auto",
                    DefaultBackupDirectory: "D:\\data\\backups\\auto",
                    Mode: "all",
                    Categories: ["serverSettings", "ftpUsersAndGroups", "vfsAndAcl", "tlsCertificates", "adminAccounts"],
                    PassphraseConfigured: true,
                    RetentionDays: 90,
                    KeepAtLeastOne: true,
                    LastRunAtUtc: null,
                    LastRunStatus: null,
                    LastRunMessage: null,
                    LastRunFileName: null,
                    DriveName: "D:\\",
                    DriveUsagePercent: 45.2,
                    DriveAvailableBytes: 548_000_000_000L,
                    DriveTotalBytes: 1_000_000_000_000L,
                    DriveCapacityWarning: false));
            }

            if (path == "/api/v1/backup/files" && req.Method == HttpMethod.Get)
            {
                int page = query.Contains("page=2", StringComparison.Ordinal) ? 2 : 1;
                var items = page == 1
                    ? new[]
                    {
                        new DesktopBackupFileItem("jinraiftpd-auto-20261214-010000.jfbak", new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero), 4096, "Auto", "自動"),
                    }
                    : new[]
                    {
                        new DesktopBackupFileItem("pre-restore-20261201-010000.jfbak", new DateTimeOffset(2026, 12, 1, 1, 0, 0, TimeSpan.Zero), 2048, "PreRestore", "手動退避"),
                    };
                return JsonResponse(HttpStatusCode.OK, new DesktopBackupFileList(
                    Items: items,
                    TotalCount: 21,
                    Page: page,
                    PageSize: 20,
                    TotalPages: 2,
                    HasPreviousPage: page > 1,
                    HasNextPage: page < 2,
                    BackupDirectory: "D:\\data\\backups\\auto",
                    DriveName: "D:\\",
                    DriveUsagePercent: 45.2,
                    DriveAvailableBytes: 548_000_000_000L,
                    DriveTotalBytes: 1_000_000_000_000L,
                    DriveCapacityWarning: false,
                    PassphraseConfigured: true));
            }

            if (path == "/api/v1/backup/files/prune" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopBackupFilesPruneResult(1, 2048, ["pre-restore-20261201-010000.jfbak"], "30 日より前のバックアップを 1 件削除しました(解放容量: 2.0 KB)"));
            }

            if (path.EndsWith("/preview", StringComparison.Ordinal) && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopBackupPreview(
                    1, "0.1.0", new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero),
                    [new DesktopBackupCategorySummary("ftpUsersAndGroups", "FTPユーザー & グループ", "FTPユーザー: 1 件 / グループ: 1 件", 2)]));
            }

            if (path.EndsWith("/restore", StringComparison.Ordinal) && req.Method == HttpMethod.Post)
            {
                restoreReqPayload = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopBackupRestoreResult(
                    ["ftpUsersAndGroups"], "pre-restore-now.jfbak", false, false, false, false, "リストアが完了しました", []));
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) 自動バックアップ設定と一覧の読込
        await vm.LoadAutoBackupSettingsCommand.ExecuteAsync(null);
        await vm.LoadBackupFilesCommand.ExecuteAsync(1);
        vm.AutoBackupEnabled.Should().BeTrue();
        vm.IsAutoBackupPassphraseConfigured.Should().BeTrue();
        vm.ServerBackupFileRows.Should().ContainSingle(r => r.FileName == "jinraiftpd-auto-20261214-010000.jfbak");
        vm.CanBackupFilesNextPage.Should().BeTrue();

        // 2) 任意日数プリセット選択と保存
        vm.SelectedAutoBackupFrequency = vm.AutoBackupFrequencyOptions.Single(o => o.Value == "Weekly");
        vm.SelectedAutoBackupDayOfWeek = vm.AutoBackupDayOfWeekOptions.Single(o => o.Value == "1");
        vm.AutoBackupTimeOfDay = "04:15";
        vm.SelectedAutoBackupRetentionPreset = vm.AutoBackupRetentionPresetOptions.Single(o => o.Key == "custom");
        vm.AutoBackupCustomRetentionDays = 90;
        await vm.SaveAutoBackupSettingsCommand.ExecuteAsync(null);
        savedAutoPayload.Should().Contain("\"retentionDays\":90");

        // 3) ページ移動・手動クリーンアップ確認フロー
        await vm.BackupFilesNextPageCommand.ExecuteAsync(null);
        vm.BackupFilesCurrentPage.Should().Be(2);
        vm.RequestPruneBackupFilesCommand.Execute(null);
        vm.IsBackupPruneConfirmVisible.Should().BeTrue();
        await vm.ConfirmPruneBackupFilesCommand.ExecuteAsync(null);
        vm.IsBackupPruneConfirmVisible.Should().BeFalse();
        vm.BackupFilesFeedbackMessage.Should().Contain("削除しました");

        // 4) 一覧から行を選択して保存済みパスフレーズでプレビュー・リストアへ引き継ぐこと
        vm.SelectServerBackupFileCommand.Execute(vm.ServerBackupFileRows[0]);
        vm.ProceedSelectedServerBackupToRestoreCommand.Execute(null);
        vm.IsBackupRestoreTab.Should().BeTrue();
        vm.IsBackupRestoreFromServerFile.Should().BeTrue();
        vm.CanUseStoredPassphraseForRestore.Should().BeTrue();

        vm.BackupRestoreUseStoredPassphrase = true;
        await vm.PreviewBackupCommand.ExecuteAsync(null);
        vm.HasBackupPreview.Should().BeTrue();

        vm.RequestRestoreBackupCommand.Execute(null);
        vm.IsBackupRestoreConfirmVisible.Should().BeTrue();
        await vm.ConfirmRestoreBackupCommand.ExecuteAsync(null);
        restoreReqPayload.Should().Contain("\"useStoredPassphrase\":true");
    }

    /// <summary>
    /// [UI025_Scr010_MaintenanceModeToggleGlobalBannerAndGracefulShutdown]
    /// SCR-010 のメンテナンスモード切替・グローバル警告バナー・安全停止判定・グレースフル停止確認フローを検証します。
    /// </summary>
    [Fact]
    public async Task UI025_Scr010_MaintenanceModeToggleGlobalBannerAndGracefulShutdown()
    {
        bool maintMode = false;
        string? maintReason = null;
        bool shuttingDown = false;
        int activeTransfers = 1;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/system/maintenance" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopMaintenanceStatus(
                    IsMaintenanceMode: maintMode,
                    Reason: maintReason,
                    EnteredAtUtc: maintMode ? new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero) : null,
                    IsShuttingDown: shuttingDown,
                    ActiveSessionCount: 2,
                    ActiveTransferCount: activeTransfers,
                    CanShutdownSafely: maintMode && activeTransfers == 0));
            }

            if (path == "/api/v1/system/maintenance" && req.Method == HttpMethod.Post)
            {
                string raw = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                maintMode = raw.Contains("\"enabled\":true", StringComparison.OrdinalIgnoreCase);
                maintReason = maintMode ? "アップグレード準備" : null;
                return JsonResponse(HttpStatusCode.OK, new DesktopMaintenanceStatus(
                    IsMaintenanceMode: maintMode,
                    Reason: maintReason,
                    EnteredAtUtc: maintMode ? new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero) : null,
                    IsShuttingDown: false,
                    ActiveSessionCount: 2,
                    ActiveTransferCount: activeTransfers,
                    CanShutdownSafely: maintMode && activeTransfers == 0,
                    Message: maintMode ? "メンテナンスモードを有効にしました。" : "メンテナンスモードを解除しました。"));
            }

            if (path == "/api/v1/system/shutdown" && req.Method == HttpMethod.Post)
            {
                shuttingDown = true;
                maintMode = true;
                var st = new DesktopMaintenanceStatus(
                    IsMaintenanceMode: true,
                    Reason: "停止作業",
                    EnteredAtUtc: new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero),
                    IsShuttingDown: true,
                    ActiveSessionCount: 2,
                    ActiveTransferCount: 0,
                    CanShutdownSafely: true,
                    ShutdownTimeoutSeconds: 45,
                    ShutdownRequestedAtUtc: new DateTimeOffset(2026, 12, 14, 1, 1, 0, TimeSpan.Zero));
                return JsonResponse(HttpStatusCode.Accepted, new DesktopSystemShutdownResult(
                    true, 45, "グレースフル停止を開始しました。進行中の転送完了後、サーバーを安全に終了します。", st));
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.IsGlobalMaintenanceBannerVisible.Should().BeFalse();
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) 通常稼働状態
        await vm.LoadMaintenanceStatusCommand.ExecuteAsync(null);
        vm.IsGlobalMaintenanceBannerVisible.Should().BeFalse();
        vm.MaintenanceStateBadgeText.Should().Be("通常稼働");
        vm.CanEnableMaintenanceButton.Should().BeTrue();

        // 2) メンテナンスモード有効化(転送中なので転送完了待ち表示)
        vm.MaintenanceReasonInput = "アップグレード準備";
        vm.RequestEnableMaintenanceModeCommand.Execute(null);
        vm.IsMaintenanceEnableConfirmVisible.Should().BeTrue();
        await vm.ConfirmEnableMaintenanceModeCommand.ExecuteAsync(null);
        vm.IsMaintenanceEnableConfirmVisible.Should().BeFalse();
        vm.IsMaintenanceModeActive.Should().BeTrue();
        vm.IsGlobalMaintenanceBannerVisible.Should().BeTrue();
        vm.GlobalMaintenanceBannerText.Should().Contain("アップグレード準備");
        vm.MaintenanceSafeShutdownText.Should().Be("転送完了待ち");

        // 3) 転送完了(0件)で安全停止可能判定になり、解除も可能 -> OFF 時は通常稼働中＆バナー非表示へ戻る
        activeTransfers = 0;
        await vm.LoadMaintenanceStatusCommand.ExecuteAsync(null);
        vm.MaintenanceSafeShutdownText.Should().Be("安全に停止可能");
        await vm.DisableMaintenanceModeCommand.ExecuteAsync(null);
        vm.IsMaintenanceModeActive.Should().BeFalse();
        vm.IsGlobalMaintenanceBannerVisible.Should().BeFalse();
        vm.GlobalMaintenanceBannerText.Should().BeEmpty();
        vm.MaintenanceStateBadgeText.Should().Be("通常稼働");
        vm.MaintenanceSafeShutdownText.Should().Be("通常稼働中");

        // 4) 安全なサーバー停止確認 -> 実行 -> 切断案内バナー表示
        vm.MaintenanceShutdownTimeoutSeconds = 45;
        vm.RequestGracefulShutdownCommand.Execute(null);
        vm.IsMaintenanceShutdownConfirmVisible.Should().BeTrue();
        await vm.ConfirmGracefulShutdownCommand.ExecuteAsync(null);
        vm.IsMaintenanceShutdownConfirmVisible.Should().BeFalse();
        vm.IsMaintenanceShuttingDown.Should().BeTrue();
        vm.IsServerShutdownNoticeVisible.Should().BeTrue();
        vm.CanExecuteGracefulShutdown.Should().BeFalse();
        vm.MaintenanceSafeShutdownText.Should().Be("サーバー停止処理中");
        vm.MaintenanceFeedbackMessage.Should().Contain("安全なサーバー停止を開始しました");
        vm.GlobalMaintenanceBannerText.Should().Contain("サーバー停止処理中");
    }

    /// <summary>
    /// [UI026_Scr040LogRotationAndScr043LogExport_Parity]
    /// Desktop ViewModel で SCR-040 セクション 10(ログローテーション設定)の読込・保存・サブメニュー遷移と、SCR-043 ログエクスポート・ログファイルダウンロードが動作することを検証します。
    /// </summary>
    [Fact]
    public async Task UI026_Scr040LogRotationAndScr043LogExport_Parity()
    {
        string? capturedSavePayload = null;
        string? downloadedLogName = null;
        string? exportedAuditName = null;
        byte[]? exportedAuditBytes = null;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/settings" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    FtpPort: 21,
                    ImplicitFtpsPort: 990,
                    ManagementHttpsPort: 8443,
                    PasvPortMin: 50000,
                    PasvPortMax: 50100,
                    AllowPlaintextFtp: false,
                    RequireProtP: true,
                    MaxConnections: 100,
                    MaxConnectionsPerIp: 10,
                    Generation: 4,
                    MaxLogFileSizeMb: 64,
                    LogRetentionDays: 45,
                    LogCompressArchive: true));
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Put)
            {
                capturedSavePayload = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    FtpPort: 21,
                    ImplicitFtpsPort: 990,
                    ManagementHttpsPort: 8443,
                    PasvPortMin: 50000,
                    PasvPortMax: 50100,
                    AllowPlaintextFtp: false,
                    RequireProtP: true,
                    MaxConnections: 100,
                    MaxConnectionsPerIp: 10,
                    Generation: 5,
                    MaxLogFileSizeMb: 128,
                    LogRetentionDays: 0,
                    LogCompressArchive: false));
            }

            if (path == "/api/v1/logs/files")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopLogFileList(
                    LogDirectory: "logs",
                    Files:
                    [
                        new DesktopLogFileItem("jinraiftpd-access-20261213.log.gz", "Access", "アクセス", DateTimeOffset.UtcNow.AddDays(-1), 2048, true),
                        new DesktopLogFileItem("jinraiftpd-20261214.log", "System", "システム", DateTimeOffset.UtcNow, 4096, false),
                    ]));
            }

            if (path == "/api/v1/logs/files/jinraiftpd-access-20261213.log.gz/download")
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([0x1F, 0x8B, 0x08, 0x00]),
                };
                resp.Content.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("attachment")
                {
                    FileName = "jinraiftpd-access-20261213.log.gz",
                };
                return resp;
            }

            if (path == "/api/v1/audit-logs/export")
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent([0xEF, 0xBB, 0xBF, (byte)'a', (byte)',', (byte)'b']),
                };
                resp.Content.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("attachment")
                {
                    FileName = "jinraiftpd-audit-logs-20261214-090000.csv",
                };
                return resp;
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);
        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");
        vm.SaveBinaryFileAsync = (name, bytes) =>
        {
            if (name.StartsWith("jinraiftpd-audit-logs-", StringComparison.Ordinal))
            {
                exportedAuditName = name;
                exportedAuditBytes = bytes;
            }
            else
            {
                downloadedLogName = name;
            }
            return Task.FromResult(true);
        };

        vm.SettingsSectionItems.Should().Contain(s => s.SectionId == "scr040-sec-10");
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingLogRetentionDays.Should().Be(45);
        vm.SettingLogCompressArchive.Should().BeTrue();
        vm.SettingMaxLogFileSizeMb.Should().Be(64);

        vm.SettingLogRetentionDays = 0;
        vm.SettingLogCompressArchive = false;
        vm.SettingMaxLogFileSizeMb = 128;
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        capturedSavePayload.Should().Contain("\"logRetentionDays\":0");
        capturedSavePayload.Should().Contain("\"logCompressArchive\":false");
        capturedSavePayload.Should().Contain("\"maxLogFileSizeMb\":128");

        // 開始日 > 終了日のバリデーション拒否
        vm.AuditExportStartDate = new DateTime(2026, 12, 15);
        vm.AuditExportEndDate = new DateTime(2026, 12, 10);
        await vm.ExportAuditLogsCommand.ExecuteAsync(null);
        vm.HasLogExportError.Should().BeTrue();

        // 正常エクスポート ＆ ログファイル一覧・ダウンロード
        vm.ClearAuditExportRangeCommand.Execute(null);
        await vm.ExportAuditLogsCommand.ExecuteAsync(null);
        vm.HasLogExportError.Should().BeFalse();
        exportedAuditName.Should().Be("jinraiftpd-audit-logs-20261214-090000.csv");
        exportedAuditBytes.Should().NotBeNull();
        exportedAuditBytes!.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);

        await vm.LoadLogFilesCommand.ExecuteAsync(null);
        vm.LogFileRows.Should().HaveCount(2);
        await vm.DownloadLogFileCommand.ExecuteAsync(vm.LogFileRows[0]);
        downloadedLogName.Should().Be("jinraiftpd-access-20261213.log.gz");
    }

    /// <summary>
    /// [MainWindowViewModel_Scr043TwoTabsLogViewerPreviewAndDashboardShortcut]
    /// SCR-043 の 2 タブ切替、.gz 透過ログプレビュー(絞り込み・末尾行数切替・コピー・Truncated 注記)、
    /// およびダッシュボードからの直行コマンドを検証します。
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_Scr043TwoTabsLogViewerPreviewAndDashboardShortcut()
    {
        string? lastContentQuery = null;
        string? copiedText = null;
        bool returnTruncated = false;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (path == "/api/v1/logs/files")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopLogFileList(
                    LogDirectory: "logs",
                    Files:
                    [
                        new DesktopLogFileItem("jinraiftpd-access-20261213.log.gz", "Access", "アクセス", DateTimeOffset.UtcNow.AddDays(-1), 2048, true),
                        new DesktopLogFileItem("jinraiftpd-20261214.log", "System", "システム", DateTimeOffset.UtcNow, 4096, false),
                    ]));
            }

            if (path == "/api/v1/logs/files/jinraiftpd-access-20261213.log.gz/content")
            {
                lastContentQuery = req.RequestUri?.Query ?? string.Empty;
                return JsonResponse(HttpStatusCode.OK, new DesktopLogFileContentResponse(
                    FileName: "jinraiftpd-access-20261213.log.gz",
                    IsCompressed: true,
                    FileSizeBytes: 2048,
                    LastModifiedAtUtc: DateTimeOffset.UtcNow.AddDays(-1),
                    ReturnedLineCount: 2,
                    TotalMatchedLineCount: returnTruncated ? 2 : 12,
                    Truncated: returnTruncated,
                    Lines: ["2026-12-13 INFO login ok", "2026-12-13 WARN retry limit"]));
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
            CopyToClipboardAsync = text => { copiedText = text; return Task.CompletedTask; },
        };
        vm.ApplyAuthenticatedSession("auditor", "Auditor");

        // 既定は監査ログ & 検証タブ
        vm.IsScr043AuditTab.Should().BeTrue();
        vm.IsScr043FilesTab.Should().BeFalse();

        // ダッシュボード導線で SCR-043 タブ 2 へ直行＆自動読込
        await vm.OpenSystemAccessLogsFromDashboardCommand.ExecuteAsync(null);
        vm.IsScr043.Should().BeTrue();
        vm.ActiveScreenTitle.Should().Be("ログ管理 & 監査");
        vm.IsScr043FilesTab.Should().BeTrue();
        vm.LogFileRows.Should().HaveCount(2);

        // .gz 透過プレビューを開く
        await vm.OpenLogFileViewerCommand.ExecuteAsync(vm.LogFileRows[0]);
        vm.IsLogViewerOpen.Should().BeTrue();
        vm.LogViewerIsCompressed.Should().BeTrue();
        vm.LogViewerContentText.Should().Contain("login ok");
        vm.HasLogViewerTruncatedNote.Should().BeTrue();
        vm.LogViewerTruncatedNote.Should().Contain("一致した全 12 行のうち末尾 2 行");
        lastContentQuery.Should().Contain("tailLines=500");

        // キーワード絞り込み＋Truncated 上限到達注記
        returnTruncated = true;
        vm.LogViewerSearchQuery = "WARN";
        vm.LogViewerTailLines = 200;
        await vm.ReloadLogViewerContentCommand.ExecuteAsync(null);
        lastContentQuery.Should().Contain("tailLines=200");
        lastContentQuery.Should().Contain("query=WARN");
        vm.LogViewerTruncatedNote.Should().Contain("プレビュー上限 (32 MB)");

        // コピー・閉じる
        await vm.CopyLogViewerContentCommand.ExecuteAsync(null);
        copiedText.Should().Contain("retry limit");
        vm.CloseLogViewerCommand.Execute(null);
        vm.IsLogViewerOpen.Should().BeFalse();

        // タブ 1 へ戻す
        vm.SelectScr043TabCommand.Execute("audit");
        vm.IsScr043AuditTab.Should().BeTrue();
    }

    /// <summary>
    /// [MainWindowViewModel_SftpSettingsHostKeysAndRotationRbac]
    /// SFTP 6 フィールドの読み込み・保存、SSH ホスト鍵取得・コピー、および SuperAdmin 専用のローテーション認可制御を検証します。
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_SftpSettingsHostKeysAndRotationRbac()
    {
        var keyId1 = Guid.NewGuid();
        var keyId2 = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var hostKeys = new List<DesktopSshHostKey>
        {
            new(keyId1, "ssh-ed25519", "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAITest1", "SHA256:hostkey1", true, now, now),
        };
        string? capturedPutBody = null;
        int rotateCalls = 0;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (req.Method == HttpMethod.Get && path == "/api/v1/network/local-addresses")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopLocalNetworkAddresses(["127.0.0.1"], ["::1"]));
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 3,
                    SftpEnabled: true,
                    SftpPort: 2222,
                    SftpAllowPasswordAuth: true,
                    SftpAllowPublicKeyAuth: true,
                    SftpRequirePublicKey: false,
                    SftpBanner: "Jinrai SFTP"));
            }
            if (req.Method == HttpMethod.Put && path == "/api/v1/settings")
            {
                capturedPutBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 4,
                    SftpEnabled: true,
                    SftpPort: 22022,
                    SftpAllowPasswordAuth: false,
                    SftpAllowPublicKeyAuth: true,
                    SftpRequirePublicKey: true,
                    SftpBanner: "Updated Banner"));
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/sftp/host-keys")
            {
                return JsonResponse(HttpStatusCode.OK, hostKeys);
            }
            if (req.Method == HttpMethod.Post && path == "/api/v1/sftp/host-keys/rotate")
            {
                rotateCalls++;
                var rotated = new DesktopSshHostKey(
                    keyId2, "ssh-ed25519", "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAITest2", "SHA256:hostkey2", true, now, now);
                hostKeys = [rotated];
                return JsonResponse(HttpStatusCode.OK, rotated);
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/security/ip-blocks")
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<DesktopIpBlockItem>());
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));
        string? copied = null;
        vm.CopyToClipboardAsync = text => { copied = text; return Task.CompletedTask; };

        // Operator はローテーション不可
        vm.ApplyAuthenticatedSession("op", "Operator");
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingSftpEnabled.Should().BeTrue();
        vm.SettingSftpPort.Should().Be(2222);
        vm.SettingSftpBanner.Should().Be("Jinrai SFTP");
        vm.SshHostKeys.Should().ContainSingle(k => k.FingerprintSha256 == "SHA256:hostkey1");

        vm.RequestRotateSshHostKeyCommand.Execute(null);
        vm.IsSshHostKeyRotateConfirmOpen.Should().BeFalse();
        await vm.ConfirmRotateSshHostKeyCommand.ExecuteAsync(null);
        rotateCalls.Should().Be(0);

        // SuperAdmin で設定保存・公開鍵コピー・ローテーション
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");
        vm.SettingSftpPort = 22022;
        vm.SettingSftpAllowPasswordAuth = false;
        vm.SettingSftpRequirePublicKey = true;
        vm.SettingSftpBanner = "Updated Banner";
        await vm.SaveSettingsCommand.ExecuteAsync(null);

        capturedPutBody.Should().Contain("\"sftpEnabled\":true");
        capturedPutBody.Should().Contain("\"sftpPort\":22022");
        capturedPutBody.Should().Contain("\"sftpAllowPasswordAuth\":false");
        capturedPutBody.Should().Contain("\"sftpRequirePublicKey\":true");
        capturedPutBody.Should().Contain("\"sftpBanner\":\"Updated Banner\"");

        await vm.CopySshHostPublicKeyCommand.ExecuteAsync(vm.SshHostKeys[0].PublicKeyOpenSsh);
        copied.Should().Be("ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAITest1");

        vm.RequestRotateSshHostKeyCommand.Execute(null);
        vm.IsSshHostKeyRotateConfirmOpen.Should().BeTrue();
        await vm.ConfirmRotateSshHostKeyCommand.ExecuteAsync(null);
        rotateCalls.Should().Be(1);
        vm.SshHostKeys.Should().ContainSingle(k => k.FingerprintSha256 == "SHA256:hostkey2");
    }

    /// <summary>
    /// [MainWindowViewModel_FtpUserSshKeysCrudAndModalClear]
    /// FTP ユーザー詳細モーダルの SSH 公開鍵一覧取得・追加（409 重複エラー含む）・削除・クローズ時クリアを検証します。
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_FtpUserSshKeysCrudAndModalClear()
    {
        var userId = Guid.NewGuid();
        var keyId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var user = new DesktopFtpUser(userId, "alice", true, "/", 0);
        var keys = new List<DesktopFtpUserSshKey>
        {
            new(keyId, userId, "laptop", "ssh-ed25519", "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIUser1", "SHA256:userkey1", now, now),
        };
        bool returnConflictOnAdd = true;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (req.Method == HttpMethod.Get && path == "/api/v1/mounts")
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<DesktopMount>());
            }
            if (req.Method == HttpMethod.Get && path == $"/api/v1/ftp-users/{userId:D}/ssh-keys")
            {
                return JsonResponse(HttpStatusCode.OK, keys);
            }
            if (req.Method == HttpMethod.Post && path == $"/api/v1/ftp-users/{userId:D}/ssh-keys")
            {
                if (returnConflictOnAdd)
                {
                    return JsonResponse(HttpStatusCode.Conflict, new { error = "同じフィンガープリントの SSH 公開鍵は既に登録されています。" });
                }

                var created = new DesktopFtpUserSshKey(
                    Guid.NewGuid(), userId, "desktop", "ssh-ed25519",
                    "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIUser2", "SHA256:userkey2", now, null);
                keys.Add(created);
                return JsonResponse(HttpStatusCode.Created, created);
            }
            if (req.Method == HttpMethod.Delete && path.StartsWith($"/api/v1/ftp-users/{userId:D}/ssh-keys/", StringComparison.Ordinal))
            {
                string idStr = path.Split('/')[^1];
                if (Guid.TryParse(idStr, out Guid delId))
                {
                    keys.RemoveAll(k => k.Id == delId);
                }
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));
        vm.ApplyAuthenticatedSession("op", "Operator");
        vm.Users.Add(user);
        vm.SelectedUserRow = new DesktopUserGridRow(userId, "alice", "Normal", "-", "有効", "無期限", "-", "0.00 KB", "0.00 KB", user);

        await vm.OpenDetailModalCommand.ExecuteAsync(null);
        vm.DetailUserSshKeys.Should().ContainSingle(k => k.Label == "laptop");
        vm.DetailUserSshKeyCountText.Should().Be("1 / 32 件");

        // 409 重複エラー
        vm.DetailNewSshKeyLabel = "dup";
        vm.DetailNewSshKeyPublicKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIUser1";
        await vm.AddDetailUserSshKeyCommand.ExecuteAsync(null);
        vm.HasDetailSshKeyError.Should().BeTrue();
        vm.DetailSshKeyErrorMessage.Should().Contain("既に登録");

        // 正常追加
        returnConflictOnAdd = false;
        vm.DetailNewSshKeyLabel = "desktop";
        vm.DetailNewSshKeyPublicKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIUser2";
        await vm.AddDetailUserSshKeyCommand.ExecuteAsync(null);
        vm.DetailUserSshKeys.Should().HaveCount(2);
        vm.DetailNewSshKeyLabel.Should().BeEmpty();
        vm.DetailNewSshKeyPublicKey.Should().BeEmpty();
        vm.DetailUserSshKeyCountText.Should().Be("2 / 32 件");

        // 削除確認・実行
        vm.RequestDeleteDetailUserSshKeyCommand.Execute(vm.DetailUserSshKeys[0]);
        vm.IsDeleteSshKeyConfirmOpen.Should().BeTrue();
        await vm.ConfirmDeleteDetailUserSshKeyCommand.ExecuteAsync(null);
        vm.DetailUserSshKeys.Should().ContainSingle(k => k.Label == "desktop");

        // クローズ時クリア
        vm.DetailNewSshKeyLabel = "temp";
        vm.DetailNewSshKeyPublicKey = "ssh-ed25519 temp";
        vm.CloseDetailModalCommand.Execute(null);
        vm.DetailUserSshKeys.Should().BeEmpty();
        vm.DetailNewSshKeyLabel.Should().BeEmpty();
        vm.DetailNewSshKeyPublicKey.Should().BeEmpty();
        vm.DetailUserSshKeyCountText.Should().Be("0 / 32 件");
    }

    /// <summary>
    /// [MainWindowViewModel_DashboardDisplaysSftpProtocolAndPreservesMultiSelectKick]
    /// ダッシュボード SERVER BROWSER と詳細インスペクターに SFTP / FTPS プロトコルが表示されることを検証します。
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_DashboardDisplaysSftpProtocolAndPreservesMultiSelectKick()
    {
        var now = DateTimeOffset.UtcNow;
        var kicked = new List<string>();
        var snap = new DesktopDashboardSnapshot(
            new DesktopDashboardServerInfo("JinraiFTPD", "0.0.0.0:21", "127.0.0.1", "21 (Explicit FTPS), 2222 (SFTP)", 100, 300, now, "running", 0, 0, 0, 0, 2, 2, 0),
            [
                new DesktopDashboardSessionDetail("s-sftp", "alice", "OPEN_READ", "10.0.0.5", "N/A", "-", "/", 0, 0, 0, 0, "0/0 bytes", "SFTP", 0, "-", "1sec", "0sec", "unlimited", 0, 0, "Normal", "-", "SFTP"),
                new DesktopDashboardSessionDetail("s-ftps", "bob", "LIST", "10.0.0.6", "N/A", "-", "/", 0, 0, 0, 0, "0/0 bytes", "FileZilla", 0, "-", "1sec", "0sec", "unlimited", 0, 0, "Normal", "-", "FTPS"),
            ],
            []);

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri?.AbsolutePath ?? string.Empty;
            if (req.Method == HttpMethod.Get && path == "/api/v1/dashboard/snapshot")
            {
                return JsonResponse(HttpStatusCode.OK, snap);
            }
            if (req.Method == HttpMethod.Post && path.EndsWith("/disconnect", StringComparison.Ordinal))
            {
                kicked.Add(path.Split('/')[^2]);
                return JsonResponse(HttpStatusCode.OK, new { disconnected = true });
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));
        vm.ApplyAuthenticatedSession("op", "Operator");
        await vm.RefreshDashboardCommand.ExecuteAsync(null);

        vm.DashboardTreeNodes.Should().Contain(n => n.SessionToken == "s-sftp" && n.DisplayText.Contains("[SFTP]"));
        vm.DashboardTreeNodes.Should().Contain(n => n.SessionToken == "s-ftps" && n.DisplayText.Contains("[FTPS]"));

        // インスペクターにプロトコル行
        var sftpNode = vm.DashboardTreeNodes.Single(n => n.SessionToken == "s-sftp");
        var ftpsNode = vm.DashboardTreeNodes.Single(n => n.SessionToken == "s-ftps");
        vm.SelectedDashboardTreeNode = sftpNode;
        vm.DashboardInspectorRows.Should().Contain(r => r.SettingKey == "プロトコル" && r.SettingValue == "SFTP");

        // 複数選択・一括 Kick 互換確認
        vm.SelectedDashboardTreeNodes.Add(sftpNode);
        vm.SelectedDashboardTreeNodes.Add(ftpsNode);
        vm.SelectedClientCount.Should().Be(2);
        await vm.KickSelectedSessionCommand.ExecuteAsync(null);
        kicked.Should().BeEquivalentTo(["s-sftp", "s-ftps"]);
    }

    /// <summary>
    /// [UT_UI_SETTINGS_SECTION_001_SectionActions_ShowInlineFeedbackAndClearPrevious]
    /// サーバー設定のセクション別 OK / キャンセル操作で該当セクション直下にフィードバックが表示され、
    /// 別セクション操作時に前回表示がクリアされること、および Auditor ロール時に保存無効化されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_UI_SETTINGS_SECTION_001_SectionActions_ShowInlineFeedbackAndClearPrevious()
    {
        bool failNextSave = false;
        int generation = 5;
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/network/local-addresses")
            {
                return JsonResponse(HttpStatusCode.OK, new { ipv4Addresses = Array.Empty<string>(), ipv6Addresses = Array.Empty<string>() });
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    FtpPort: 21, ImplicitFtpsPort: 990, ManagementHttpsPort: 8443,
                    PasvPortMin: 50000, PasvPortMax: 50100, AllowPlaintextFtp: false,
                    RequireProtP: true, MaxConnections: 100, MaxConnectionsPerIp: 10,
                    Generation: generation));
            }
            if (req.Method == HttpMethod.Put && path == "/api/v1/settings")
            {
                if (failNextSave)
                {
                    return JsonResponse(HttpStatusCode.BadRequest, new { error = "設定検証エラーが発生しました。" });
                }

                generation++;
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    FtpPort: 21, ImplicitFtpsPort: 990, ManagementHttpsPort: 8443,
                    PasvPortMin: 50000, PasvPortMax: 50100, AllowPlaintextFtp: false,
                    RequireProtP: true, MaxConnections: 100, MaxConnectionsPerIp: 10,
                    Generation: generation));
            }
            if (req.Method == HttpMethod.Get && (path == "/api/v1/sftp/host-keys" || path == "/api/v1/security/ip-blocks"))
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };

        // Auditor ロールでは保存不可・再読み込み可
        vm.ApplyAuthenticatedSession("auditor", "Auditor");
        vm.CanSaveServerSettings.Should().BeFalse();
        vm.CanReloadServerSettings.Should().BeTrue();

        // SuperAdmin で sec3 から再読み込み
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm.CanSaveServerSettings.Should().BeTrue();
        await vm.ReloadServerSettingsCommand.ExecuteAsync("sec3");
        vm.HasSec3Feedback.Should().BeTrue();
        vm.HasSec2Feedback.Should().BeFalse();
        vm.HasFooterSettingsFeedback.Should().BeFalse();
        vm.SettingsFeedbackMessage.Should().Contain("Generation=5");

        // sec2 から保存成功 → sec3 がクリアされ sec2 に表示
        await vm.SaveServerSettingsCommand.ExecuteAsync("sec2");
        vm.HasSec2Feedback.Should().BeTrue();
        vm.HasSec3Feedback.Should().BeFalse();
        vm.IsSettingsFeedbackError.Should().BeFalse();
        vm.SettingsFeedbackMessage.Should().Contain("ConfigGeneration=6");

        // sec8 から保存失敗 → sec2 がクリアされ sec8 にエラー表示
        failNextSave = true;
        await vm.SaveServerSettingsCommand.ExecuteAsync("sec8");
        vm.HasSec8Feedback.Should().BeTrue();
        vm.HasSec2Feedback.Should().BeFalse();
        vm.IsSettingsFeedbackError.Should().BeTrue();
        vm.SettingsFeedbackMessage.Should().Contain("設定検証エラーが発生しました。");
    }

    /// <summary>
    /// [UT_UI_ACCESS_CONTROL_001_UserAndGroupAccessControl_RoundTrip]
    /// FTP ユーザー詳細編集およびグループ詳細編集モーダルで同時接続上限・CIDR ルール・接続許可時間帯の
    /// 読込・追加・保存リクエスト JSON 往復を検証します。
    /// </summary>
    [Fact]
    public async Task UT_UI_ACCESS_CONTROL_001_UserAndGroupAccessControl_RoundTrip()
    {
        var userId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        string? capturedUserPut = null;
        string? capturedGroupPut = null;

        var group = new DesktopFtpGroup(
            groupId,
            "ops",
            "運用グループ",
            true,
            MaxConcurrentConnections: 5,
            IpAccessRules: [new DesktopIpAccessRule("allow", "10.0.0.0/8", "社内")],
            AccessSchedule: new DesktopAccessTimeSchedule(true, "Asia/Tokyo", [new DesktopAccessTimeWindow([1, 2, 3, 4, 5], "09:00", "18:00")]));
        var user = new DesktopFtpUser(
            userId,
            "alice",
            true,
            "/",
            0,
            GroupIds: [groupId],
            MaxConcurrentConnections: 2,
            IpAccessRules: [new DesktopIpAccessRule("allow", "192.168.1.0/24", "拠点")],
            AccessSchedule: new DesktopAccessTimeSchedule(false, string.Empty, []));

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/users")
            {
                return JsonResponse(HttpStatusCode.OK, new[] { user });
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/groups")
            {
                return JsonResponse(HttpStatusCode.OK, new[] { group });
            }
            if (req.Method == HttpMethod.Get && (path == "/api/v1/mounts" || path.EndsWith("/ssh-keys", StringComparison.Ordinal)))
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }
            if (req.Method == HttpMethod.Put && path == $"/api/v1/users/{userId}")
            {
                capturedUserPut = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (req.Method == HttpMethod.Put && path == $"/api/v1/groups/{groupId}")
            {
                capturedGroupPut = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, group with { Name = "ops-v2", MaxConcurrentConnections = 8 });
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        await vm.LoadUsersCommand.ExecuteAsync(null);
        vm.SelectedUserRow = vm.UserGridRows.Single();
        vm.GroupDisplays.Single().AccessSummary.Should().Contain("同時接続上限: 5");
        vm.GroupDisplays.Single().AccessSummary.Should().Contain("IP ルール: 1 件");

        // ユーザー詳細編集
        await vm.OpenDetailModalCommand.ExecuteAsync(null);
        vm.DetailMaxConcurrentConnections.Should().Be(2);
        vm.DetailIpAccessRules.Should().ContainSingle(r => r.Cidr == "192.168.1.0/24");

        vm.DetailMaxConcurrentConnections = 4;
        vm.DetailNewIpRuleAction = vm.IpRuleActionOptions[1]; // deny
        vm.DetailNewIpRuleCidr = "2001:db8::/32";
        vm.DetailNewIpRuleDescription = "遮断";
        vm.AddDetailIpAccessRuleCommand.Execute(null);
        vm.DetailScheduleEnabled = true;
        vm.DetailScheduleTimeZoneId = "Asia/Tokyo";
        vm.DetailSchedStartTime = "08:30";
        vm.DetailSchedEndTime = "17:30";
        vm.AddDetailScheduleWindowCommand.Execute(null);

        await vm.SaveDetailModalCommand.ExecuteAsync(null);
        capturedUserPut.Should().NotBeNull();
        capturedUserPut.Should().Contain("\"maxConcurrentConnections\":4");
        capturedUserPut.Should().Contain("2001:db8::/32");
        capturedUserPut.Should().Contain("\"startTime\":\"08:30\"");

        // グループ詳細編集
        vm.OpenGroupEditModalCommand.Execute(groupId);
        vm.IsGroupEditModalOpen.Should().BeTrue();
        vm.GroupEditName = "ops-v2";
        vm.GroupEditMaxConcurrentConnections = 8;
        vm.GroupEditNewIpRuleAction = vm.IpRuleActionOptions[1];
        vm.GroupEditNewIpRuleCidr = "203.0.113.0/24";
        vm.AddGroupEditIpAccessRuleCommand.Execute(null);
        await vm.SaveGroupEditModalCommand.ExecuteAsync(null);

        vm.IsGroupEditModalOpen.Should().BeFalse();
        capturedGroupPut.Should().NotBeNull();
        capturedGroupPut.Should().Contain("\"name\":\"ops-v2\"");
        capturedGroupPut.Should().Contain("\"maxConcurrentConnections\":8");
        capturedGroupPut.Should().Contain("203.0.113.0/24");
    }

    /// <summary>
    /// [UT_UI_ACCESS_CONTROL_002_SettingsAndDashboardExpiringAlert]
    /// サーバー全体 CIDR ルール・アカウント有効期限通知設定の保存往復と、
    /// ダッシュボード期限アラートバナー・対象アカウントモーダル表示を検証します。
    /// </summary>
    [Fact]
    public async Task UT_UI_ACCESS_CONTROL_002_SettingsAndDashboardExpiringAlert()
    {
        var now = DateTimeOffset.UtcNow;
        string? capturedSettingsPut = null;
        int expiringCount = 2;
        int expiredCount = 1;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/network/local-addresses")
            {
                return JsonResponse(HttpStatusCode.OK, new { ipv4Addresses = Array.Empty<string>(), ipv6Addresses = Array.Empty<string>() });
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    FtpPort: 21, ImplicitFtpsPort: 990, ManagementHttpsPort: 8443,
                    PasvPortMin: 50000, PasvPortMax: 50100, AllowPlaintextFtp: false,
                    RequireProtP: true, MaxConnections: 100, MaxConnectionsPerIp: 10,
                    Generation: 3,
                    ServerIpAccessRules: [new DesktopIpAccessRule("allow", "10.0.0.0/8", "初期")],
                    AccountExpiryNotificationEnabled: true,
                    AccountExpiryWarningDays: [14, 7, 1],
                    AccountExpiryCheckIntervalMinutes: 30));
            }
            if (req.Method == HttpMethod.Put && path == "/api/v1/settings")
            {
                capturedSettingsPut = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    FtpPort: 21, ImplicitFtpsPort: 990, ManagementHttpsPort: 8443,
                    PasvPortMin: 50000, PasvPortMax: 50100, AllowPlaintextFtp: false,
                    RequireProtP: true, MaxConnections: 100, MaxConnectionsPerIp: 10,
                    Generation: 4,
                    ServerIpAccessRules: [new DesktopIpAccessRule("allow", "10.0.0.0/8", "初期"), new DesktopIpAccessRule("deny", "198.51.100.0/24", null)],
                    AccountExpiryNotificationEnabled: true,
                    AccountExpiryWarningDays: [10, 5, 1],
                    AccountExpiryCheckIntervalMinutes: 45));
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/dashboard/snapshot")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopDashboardSnapshot(
                    new DesktopDashboardServerInfo("JinraiFTPD", "0.0.0.0:21", "127.0.0.1", "21", 100, 300, now, "running", 0, 0, 0, 0, 4, 0, 0, expiringCount, expiredCount),
                    [],
                    []));
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/ftp-users/expiring")
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopExpiringFtpUser(Guid.NewGuid(), "old-user", now.AddDays(-2), -2, "expired"),
                    new DesktopExpiringFtpUser(Guid.NewGuid(), "soon-user", now.AddDays(3), 3, "expiring_soon"),
                });
            }
            if (req.Method == HttpMethod.Get && (path == "/api/v1/sftp/host-keys" || path == "/api/v1/security/ip-blocks"))
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // サーバー設定読込・変更・保存
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.ServerIpAccessRules.Should().ContainSingle(r => r.Cidr == "10.0.0.0/8");
        vm.SettingAccountExpiryWarningDaysText.Should().Be("14,7,1");
        vm.SettingAccountExpiryCheckIntervalMinutes.Should().Be(30);

        vm.ServerNewIpRuleAction = vm.IpRuleActionOptions[1];
        vm.ServerNewIpRuleCidr = "198.51.100.0/24";
        vm.AddServerIpAccessRuleCommand.Execute(null);
        vm.SettingAccountExpiryWarningDaysText = "10,5,1";
        vm.SettingAccountExpiryCheckIntervalMinutes = 45;
        await vm.SaveServerSettingsCommand.ExecuteAsync("sec8");

        capturedSettingsPut.Should().NotBeNull();
        capturedSettingsPut.Should().Contain("198.51.100.0/24");
        capturedSettingsPut.Should().Contain("\"accountExpiryWarningDays\":[10,5,1]");
        capturedSettingsPut.Should().Contain("\"accountExpiryCheckIntervalMinutes\":45");

        // ダッシュボード期限アラート & モーダル
        await vm.RefreshDashboardCommand.ExecuteAsync(null);
        vm.HasDashboardExpiringAlert.Should().BeTrue();
        vm.DashboardExpiringAlertText.Should().Contain("1 件");
        vm.DashboardExpiringAlertText.Should().Contain("2 件");

        await vm.OpenExpiringUsersModalCommand.ExecuteAsync(null);
        vm.IsExpiringUsersModalOpen.Should().BeTrue();
        vm.ExpiringUsers.Should().HaveCount(2);
        vm.ExpiringUsers.Should().Contain(r => r.Username == "old-user" && r.StatusDisplay == "期限切れ");
        vm.ExpiringUsers.Should().Contain(r => r.Username == "soon-user" && r.StatusDisplay == "期限間近");

        vm.CloseExpiringUsersModalCommand.Execute(null);
        vm.IsExpiringUsersModalOpen.Should().BeFalse();

        // 0 件時はバナー非表示
        expiringCount = 0;
        expiredCount = 0;
        await vm.RefreshDashboardCommand.ExecuteAsync(null);
        vm.HasDashboardExpiringAlert.Should().BeFalse();
    }

    /// <summary>
    /// [UT_DESKTOP_SHARE_LINKS_001_SettingsRoundTrip_Crud_OneTimeUrl_And_AuditorRbac]
    /// Desktop UI の共有リンク設定 5 項目保存往復・作成 (1 回限り URL 保持 &amp; コピー)・一覧フィルター・
    /// 詳細アクセス履歴・インライン確認付き失効/削除・Auditor ロール制限を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_SHARE_LINKS_001_SettingsRoundTrip_Crud_OneTimeUrl_And_AuditorRbac()
    {
        Guid ownerId = Guid.NewGuid();
        Guid linkId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string? capturedSettingsPut = null;
        string? copiedText = null;
        bool isRevoked = false;
        bool isDeleted = false;

        DesktopShareLink BuildLinkDto() => new(
            Id: linkId,
            TokenPrefix: "abcd1234",
            ShareType: "download",
            OwnerFtpUserId: ownerId,
            OwnerUsername: "share-owner",
            VirtualPath: "/reports/q4.pdf",
            DisplayName: "Q4 Report",
            HasPassword: true,
            ExpiresAtUtc: now.AddHours(24),
            MaxUses: 3,
            UsedCount: 1,
            RemainingUses: 2,
            MaxUploadSizeBytes: 100 * 1024 * 1024,
            AllowOverwrite: false,
            IsRevoked: isRevoked,
            RevokedAtUtc: isRevoked ? now : null,
            Status: isRevoked ? "revoked" : "active",
            CreatedByAdminId: Guid.NewGuid(),
            CreatedByAdminUsername: "admin",
            Note: "partner",
            CreatedAtUtc: now,
            LastAccessedAtUtc: now,
            AccessCount: 1);

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/network/local-addresses")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopLocalNetworkAddresses(["127.0.0.1"], ["::1"]));
            }
            if (req.Method == HttpMethod.Get && (path == "/api/v1/sftp/host-keys" || path == "/api/v1/security/ip-blocks"))
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 1,
                    ShareLinksEnabled: true,
                    ShareLinkPublicBaseUrl: "https://files.example.com:8443",
                    ShareLinkDefaultExpiryHours: 48,
                    ShareLinkMaxExpiryDays: 14,
                    ShareLinkDefaultMaxUploadSizeMb: 250));
            }
            if (req.Method == HttpMethod.Put && path == "/api/v1/settings")
            {
                capturedSettingsPut = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 2,
                    ShareLinksEnabled: true,
                    ShareLinkPublicBaseUrl: "https://share.example.com:8443",
                    ShareLinkDefaultExpiryHours: 24,
                    ShareLinkMaxExpiryDays: 7,
                    ShareLinkDefaultMaxUploadSizeMb: 500));
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/users")
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpUser(ownerId, "share-owner", true, "/", 0),
                });
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/share-links")
            {
                return JsonResponse(HttpStatusCode.OK, isDeleted ? Array.Empty<DesktopShareLink>() : [BuildLinkDto()]);
            }
            if (req.Method == HttpMethod.Post && path == "/api/v1/share-links")
            {
                return JsonResponse(HttpStatusCode.Created, new DesktopShareLinkCreateResponse(
                    BuildLinkDto(),
                    "raw-token-once",
                    "https://share.example.com:8443/share/raw-token-once"));
            }
            if (req.Method == HttpMethod.Get && path == $"/api/v1/share-links/{linkId:D}")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopShareLinkDetail(
                    BuildLinkDto(),
                    [new DesktopShareLinkAccessLog(Guid.NewGuid(), now, "203.0.113.5", "download", "q4.pdf", 4096, true, null)]));
            }
            if (req.Method == HttpMethod.Post && path == $"/api/v1/share-links/{linkId:D}/revoke")
            {
                isRevoked = true;
                return JsonResponse(HttpStatusCode.OK, BuildLinkDto());
            }
            if (req.Method == HttpMethod.Delete && path == $"/api/v1/share-links/{linkId:D}")
            {
                isDeleted = true;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
            CopyToClipboardAsync = text => { copiedText = text; return Task.CompletedTask; },
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 設定 5 項目の読込・変更・保存往復
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingShareLinksEnabled.Should().BeTrue();
        vm.SettingShareLinkPublicBaseUrl.Should().Be("https://files.example.com:8443");
        vm.SettingShareLinkDefaultExpiryHours.Should().Be(48);
        vm.SettingShareLinkMaxExpiryDays.Should().Be(14);
        vm.SettingShareLinkDefaultMaxUploadSizeMb.Should().Be(250);

        vm.SettingShareLinkPublicBaseUrl = "https://share.example.com:8443";
        vm.SettingShareLinkDefaultExpiryHours = 24;
        vm.SettingShareLinkMaxExpiryDays = 7;
        vm.SettingShareLinkDefaultMaxUploadSizeMb = 500;
        vm.SettingsSectionItems.Should().Contain(i => i.SectionId == "scr040-sec-11" && i.Title == "11. セキュア共有リンク設定");
        await vm.SaveServerSettingsCommand.ExecuteAsync("sec11");
        vm.HasSec11Feedback.Should().BeTrue();
        vm.HasSec8Feedback.Should().BeFalse();

        // 共有リンク画面ショートカットから SCR-040 セクション 11 へ直接遷移
        string? scrolledSection = null;
        vm.ScrollToSettingsSection = id => scrolledSection = id;
        vm.OpenShareLinkSettingsSectionCommand.Execute(null);
        vm.ActiveScreenId.Should().Be("SCR-040");
        vm.ActiveSettingsSectionId.Should().Be("scr040-sec-11");
        scrolledSection.Should().Be("scr040-sec-11");

        capturedSettingsPut.Should().NotBeNull();
        capturedSettingsPut.Should().Contain("\"shareLinksEnabled\":true");
        capturedSettingsPut.Should().Contain("\"shareLinkPublicBaseUrl\":\"https://share.example.com:8443\"");
        capturedSettingsPut.Should().Contain("\"shareLinkDefaultExpiryHours\":24");
        capturedSettingsPut.Should().Contain("\"shareLinkMaxExpiryDays\":7");
        capturedSettingsPut.Should().Contain("\"shareLinkDefaultMaxUploadSizeMb\":500");

        // 作成 & 1 回限り URL 保持・コピー
        await vm.LoadShareLinksScreenCommand.ExecuteAsync(null);
        vm.ShareLinkRows.Should().ContainSingle();
        await vm.OpenCreateShareLinkModalCommand.ExecuteAsync(null);
        vm.IsShareLinkCreateModalOpen.Should().BeTrue();
        vm.SelectedShareLinkOwnerOption.Should().NotBeNull();
        vm.ShareLinkCreateVirtualPath = "/reports/q4.pdf";
        vm.ShareLinkCreateDisplayName = "Q4 Report";
        vm.ShareLinkCreatePassword = "Password!123";
        await vm.SubmitCreateShareLinkCommand.ExecuteAsync(null);

        vm.HasCreatedShareLinkUrl.Should().BeTrue();
        vm.CreatedShareLinkUrl.Should().Be("https://share.example.com:8443/share/raw-token-once");
        await vm.CopyCreatedShareLinkUrlCommand.ExecuteAsync(null);
        copiedText.Should().Be("https://share.example.com:8443/share/raw-token-once");
        vm.CloseCreateShareLinkModalCommand.Execute(null);
        vm.CreatedShareLinkUrl.Should().BeEmpty();

        // 詳細 & アクセス履歴
        await vm.OpenShareLinkDetailCommand.ExecuteAsync(vm.ShareLinkRows.First());
        vm.IsShareLinkDetailModalOpen.Should().BeTrue();
        vm.ShareLinkDetailLogs.Should().ContainSingle(l => l.ClientIp == "203.0.113.5" && l.ActionLabel == "ダウンロード");
        vm.CloseShareLinkDetailModalCommand.Execute(null);

        // インライン確認付き失効 & フィルター
        vm.RequestRevokeShareLinkCommand.Execute(vm.ShareLinkRows.First());
        vm.IsShareLinkConfirmVisible.Should().BeTrue();
        await vm.ConfirmShareLinkActionCommand.ExecuteAsync(null);
        vm.ShareLinkRows.Single().Status.Should().Be("revoked");

        vm.SelectedShareLinkStatusFilter = vm.ShareLinkStatusFilterOptions.First(o => o.Value == "active");
        vm.ShareLinkRows.Should().BeEmpty();
        vm.SelectedShareLinkStatusFilter = vm.ShareLinkStatusFilterOptions.First(o => o.Value == "revoked");
        vm.ShareLinkRows.Should().ContainSingle();

        // インライン確認付き削除
        vm.RequestDeleteShareLinkCommand.Execute(vm.ShareLinkRows.First());
        vm.IsShareLinkConfirmVisible.Should().BeTrue();
        await vm.ConfirmShareLinkActionCommand.ExecuteAsync(null);
        vm.ShareLinkRows.Should().BeEmpty();

        // Auditor RBAC 制御
        vm.ApplyAuthenticatedSession("aud", "Auditor");
        vm.CanManageShareLinks.Should().BeFalse();
        vm.ShowShareLinksReadOnlyNotice.Should().BeTrue();
        await vm.OpenCreateShareLinkModalCommand.ExecuteAsync(null);
        vm.IsShareLinkCreateModalOpen.Should().BeFalse();
    }

    /// <summary>
    /// [UT_DESKTOP_SHARE_LINKS_002_VfsPicker_MultiFile_And_ZipOption]
    /// Desktop UI の VFS ブラウザー・複数ファイル選択/削除・ZIP まとめオプション表示制御および API 送信内容を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_SHARE_LINKS_002_VfsPicker_MultiFile_And_ZipOption()
    {
        Guid ownerId = Guid.NewGuid();
        Guid linkId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string? capturedCreateBody = null;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 1,
                    ShareLinksEnabled: true));
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/users")
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpUser(ownerId, "share-owner", true, "/", 0),
                });
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/share-links")
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<DesktopShareLink>());
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/share-links/vfs-browse")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopShareLinkVfsBrowseResponse(
                    "/",
                    null,
                    [
                        new DesktopShareLinkVfsBrowseEntry("docs", "/docs", true, 0, null, true, true),
                        new DesktopShareLinkVfsBrowseEntry("a.txt", "/a.txt", false, 128, now, true, true),
                        new DesktopShareLinkVfsBrowseEntry("b.txt", "/b.txt", false, 256, now, true, true),
                    ]));
            }
            if (req.Method == HttpMethod.Post && path == "/api/v1/share-links")
            {
                capturedCreateBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                var dto = new DesktopShareLink(
                    linkId, "abcd1234", "download", ownerId, "share-owner", "/a.txt", "Multi",
                    false, now.AddHours(24), 0, 0, null, 0, false, false, null, "active",
                    Guid.NewGuid(), "admin", string.Empty, now, null, 0,
                    ["/a.txt", "/b.txt"], 2, true);
                return JsonResponse(HttpStatusCode.Created, new DesktopShareLinkCreateResponse(dto, "tok", "https://example.com/share/tok"));
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        await vm.OpenCreateShareLinkModalCommand.ExecuteAsync(null);
        await vm.ToggleShareVfsBrowserCommand.ExecuteAsync(null);
        vm.IsShareVfsBrowserVisible.Should().BeTrue();
        vm.ShareVfsEntries.Should().HaveCount(3);

        // VFS から 2 ファイルを追加 → ZIP オプション表示
        await vm.OpenOrSelectShareVfsEntryCommand.ExecuteAsync(vm.ShareVfsEntries[1]);
        vm.ShareLinkSelectedPaths.Should().Equal("/a.txt");
        vm.ShowShareLinkBundleZipOption.Should().BeFalse();

        await vm.OpenOrSelectShareVfsEntryCommand.ExecuteAsync(vm.ShareVfsEntries[2]);
        vm.ShareLinkSelectedPaths.Should().Equal("/a.txt", "/b.txt");
        vm.ShowShareLinkBundleZipOption.Should().BeTrue();
        vm.ShareLinkCreateBundleAsZip.Should().BeTrue();

        // 作成 API へ virtualPaths と bundleAsZip が送信されること
        await vm.SubmitCreateShareLinkCommand.ExecuteAsync(null);
        capturedCreateBody.Should().NotBeNull();
        capturedCreateBody.Should().Contain("\"/a.txt\",\"/b.txt\"");
        capturedCreateBody.Should().Contain("\"bundleAsZip\":true");
    }

    /// <summary>
    /// [UT_DESKTOP_CLUSTER_001_ConfigPeersTestSyncLogsAndRbac]
    /// Desktop UI のクラスタ / 同期画面（<c>SCR-047</c>）で、設定読込・保存、ピア作成（1 回限りシークレット表示・コピー・消去）、
    /// 疎通確認、インライン確認付き削除、手動同期、同期履歴読込、ダッシュボード概要カード表示切替、
    /// <c>SettingNotifyClusterSyncFailed</c>、および <c>Operator</c> / <c>Auditor</c> 閲覧専用 RBAC を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_CLUSTER_001_ConfigPeersTestSyncLogsAndRbac()
    {
        Guid peerId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string clusterRole = "standalone";
        string nodeName = "node-a";
        bool notifyClusterSyncFailed = true;
        string? capturedSettingsPut = null;
        string? capturedConfigPut = null;
        string? copiedText = null;
        var peers = new List<DesktopClusterPeer>();
        var logs = new List<DesktopClusterSyncLog>
        {
            new(
                Id: Guid.NewGuid(),
                PeerId: peerId,
                PeerNodeId: "node-b-id",
                PeerName: "node-b",
                Direction: "push_notify",
                Trigger: "manual",
                Revision: 4,
                SnapshotHash: "hash-4",
                PayloadBytes: 2048,
                Succeeded: true,
                Message: "Push 通知を完了しました。",
                StartedAtUtc: now.AddSeconds(-1),
                CompletedAtUtc: now),
        };

        DesktopClusterStatus BuildStatus() => new(
            ClusterRole: clusterRole,
            ClusterNodeId: "node-a-id",
            ClusterNodeName: nodeName,
            ClusterSyncIntervalSeconds: 300,
            ClusterPushNotificationsEnabled: true,
            ClusterSyncScope: new DesktopClusterSyncScope(true, true, true, true, true, true),
            SyncRevision: 4,
            LastSnapshotHash: "hash-4",
            LastSyncedAtUtc: now,
            TotalPeerCount: peers.Count,
            EnabledPeerCount: peers.Count(p => p.IsEnabled),
            HealthyPeerCount: peers.Count(p => p.LastStatus == "healthy"),
            ErrorPeerCount: peers.Count(p => p.LastStatus == "error"));

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/network/local-addresses")
            {
                return JsonResponse(HttpStatusCode.OK, new { ipv4Addresses = Array.Empty<string>(), ipv6Addresses = Array.Empty<string>() });
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 1,
                    NotifyOnClusterSyncFailed: notifyClusterSyncFailed));
            }
            if (req.Method == HttpMethod.Put && path == "/api/v1/settings")
            {
                capturedSettingsPut = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                notifyClusterSyncFailed = false;
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    21, 990, 8443, 50000, 50100, false, true, 100, 10, 2,
                    NotifyOnClusterSyncFailed: notifyClusterSyncFailed));
            }
            if (req.Method == HttpMethod.Get && (path == "/api/v1/sftp/host-keys" || path == "/api/v1/security/ip-blocks"))
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/cluster/status")
            {
                return JsonResponse(HttpStatusCode.OK, BuildStatus());
            }
            if (req.Method == HttpMethod.Put && path == "/api/v1/cluster/config")
            {
                capturedConfigPut = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                clusterRole = "primary";
                nodeName = "ftp-tokyo-01";
                return JsonResponse(HttpStatusCode.OK, BuildStatus());
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/cluster/peers")
            {
                return JsonResponse(HttpStatusCode.OK, peers);
            }
            if (req.Method == HttpMethod.Post && path == "/api/v1/cluster/peers")
            {
                var created = new DesktopClusterPeer(
                    Id: peerId,
                    PeerNodeId: "node-b-id",
                    Name: "ftp-osaka-01",
                    Role: "replica",
                    EndpointBaseUrl: "https://osaka.example.com:8443",
                    PinnedCertSha256: null,
                    SecretPrefix: "abcdef01",
                    IsEnabled: true,
                    LastSyncRevision: 0,
                    LastSnapshotHash: null,
                    LastSyncedAtUtc: null,
                    LastHeartbeatAtUtc: null,
                    LastStatus: "unknown",
                    LastErrorMessage: null,
                    CreatedAtUtc: now,
                    UpdatedAtUtc: now);
                peers.Add(created);
                return JsonResponse(HttpStatusCode.Created, new DesktopClusterPeerCreateResponse(created, "raw-cluster-secret-once"));
            }
            if (req.Method == HttpMethod.Post && path == $"/api/v1/cluster/peers/{peerId:D}/test")
            {
                DesktopClusterPeer current = peers.Single(p => p.Id == peerId);
                peers[0] = current with { LastStatus = "healthy", LastSyncRevision = 4, LastSyncedAtUtc = now };
                return JsonResponse(HttpStatusCode.OK, new DesktopClusterPeerTestResponse(
                    Succeeded: true,
                    Message: "OK",
                    RemoteNodeId: "node-b-id",
                    RemoteNodeName: "ftp-osaka-01",
                    RemoteRole: "replica",
                    RemoteVersion: "1.5.4",
                    RemoteRevision: 4,
                    LatencyMs: 12));
            }
            if (req.Method == HttpMethod.Delete && path == $"/api/v1/cluster/peers/{peerId:D}")
            {
                peers.RemoveAll(p => p.Id == peerId);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            if (req.Method == HttpMethod.Post && path == "/api/v1/cluster/sync")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopClusterSyncTriggerResponse(
                    Succeeded: true,
                    Action: "push_notify",
                    Status: "completed",
                    Message: "全レプリカへ Push 通知を完了しました。",
                    Revision: 4,
                    SnapshotHash: "hash-4",
                    TargetPeerCount: 1,
                    SucceededPeerCount: 1,
                    FailedPeerCount: 0));
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/cluster/logs")
            {
                return JsonResponse(HttpStatusCode.OK, logs);
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
            CopyToClipboardAsync = text => { copiedText = text; return Task.CompletedTask; },
        };

        // SuperAdmin で読込・standalone 時はダッシュボード概要カード非表示
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        vm.CanManageCluster.Should().BeTrue();
        await vm.LoadClusterScreenCommand.ExecuteAsync(null);
        vm.ClusterSelfRole.Should().Be("standalone");
        vm.ShowDashboardClusterCard.Should().BeFalse();
        vm.CanExecuteClusterManualSync.Should().BeFalse();
        vm.ClusterSyncLogRows.Should().ContainSingle(r => r.DirectionLabel == "Push 通知" && r.ResultLabel == "成功");

        // 設定保存 (primary 化) → ダッシュボード概要カード表示 & 手動同期活性
        vm.SelectedClusterRoleOption = vm.ClusterRoleOptions.First(o => o.Value == "primary");
        vm.ClusterNodeNameInput = "ftp-tokyo-01";
        await vm.SaveClusterConfigCommand.ExecuteAsync(null);
        capturedConfigPut.Should().NotBeNull();
        capturedConfigPut.Should().Contain("\"clusterRole\":\"primary\"");
        vm.ClusterSelfRole.Should().Be("primary");
        vm.ShowDashboardClusterCard.Should().BeTrue();
        vm.CanExecuteClusterManualSync.Should().BeTrue();

        // SCR-040 NotifyOnClusterSyncFailed 往復
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingNotifyClusterSyncFailed.Should().BeTrue();
        vm.SettingNotifyClusterSyncFailed = false;
        await vm.SaveServerSettingsCommand.ExecuteAsync("sec8");
        capturedSettingsPut.Should().Contain("\"notifyOnClusterSyncFailed\":false");

        // ピア追加 → 1 回限りシークレット表示・コピー・消去
        vm.OpenAddClusterPeerModalCommand.Execute(null);
        vm.IsClusterPeerModalOpen.Should().BeTrue();
        vm.ClusterPeerNameInput = "ftp-osaka-01";
        vm.ClusterPeerNodeIdInput = "node-b-id";
        vm.ClusterPeerUrlInput = "https://osaka.example.com:8443";
        await vm.SaveClusterPeerCommand.ExecuteAsync(null);
        vm.IsClusterPeerModalOpen.Should().BeFalse();
        vm.HasOneTimeClusterSecret.Should().BeTrue();
        vm.OneTimeClusterSecret.Should().Be("raw-cluster-secret-once");
        await vm.CopyOneTimeClusterSecretCommand.ExecuteAsync(null);
        copiedText.Should().Be("raw-cluster-secret-once");
        vm.CloseOneTimeClusterSecretCommand.Execute(null);
        vm.HasOneTimeClusterSecret.Should().BeFalse();
        vm.OneTimeClusterSecret.Should().BeEmpty();

        // 接続テスト & 手動同期
        await vm.TestClusterPeerCommand.ExecuteAsync(vm.ClusterPeerRows.Single());
        vm.ClusterFeedbackMessage.Should().Contain("疎通確認に成功");
        vm.ClusterPeerRows.Single().StatusLabel.Should().Be("正常");

        await vm.TriggerClusterManualSyncCommand.ExecuteAsync(null);
        vm.ClusterFeedbackMessage.Should().Contain("Push 通知を完了");

        // インライン確認付き削除
        vm.RequestDeleteClusterPeerCommand.Execute(vm.ClusterPeerRows.Single());
        vm.HasPendingDeleteClusterPeer.Should().BeTrue();
        await vm.ConfirmDeleteClusterPeerCommand.ExecuteAsync(null);
        vm.ClusterPeerRows.Should().BeEmpty();

        // Operator / Auditor は閲覧専用 (変更コマンド無効)
        vm.ApplyAuthenticatedSession("op", "Operator");
        vm.CanManageCluster.Should().BeFalse();
        vm.ShowClusterReadOnlyNotice.Should().BeTrue();
        vm.OpenAddClusterPeerModalCommand.Execute(null);
        vm.IsClusterPeerModalOpen.Should().BeFalse();

        vm.ApplyAuthenticatedSession("aud", "Auditor");
        vm.CanManageCluster.Should().BeFalse();
        vm.ShowClusterReadOnlyNotice.Should().BeTrue();
    }

    /// <summary>
    /// [UT_DESKTOP_CLUSTER_002_ReplicaScopeReadOnly_PathMappings_MissingWarning_And_SelfCertCopy]
    /// レプリカ時の同期カテゴリ編集不可化、物理パス置換マップ追加/削除/保存、欠損警告表示、自ノード証明書 SHA-256 コピーおよび RBAC を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_CLUSTER_002_ReplicaScopeReadOnly_PathMappings_MissingWarning_And_SelfCertCopy()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string certSha = new('A', 64);
        string? copied = null;
        string? capturedConfigPut = null;
        string role = "replica";
        var savedMappings = new List<DesktopClusterLocalPathMapping> { new(@"D:\ftp", @"C:\Replica\ftp", "初期") };
        bool autoCreate = false;

        DesktopClusterStatus BuildStatus() => new(
            ClusterRole: role,
            ClusterNodeId: "rep-01",
            ClusterNodeName: "replica-node",
            ClusterSyncIntervalSeconds: 300,
            ClusterPushNotificationsEnabled: true,
            ClusterSyncScope: new DesktopClusterSyncScope(true, true, false, true, true, false),
            SyncRevision: 3,
            LastSnapshotHash: "h3",
            LastSyncedAtUtc: now,
            TotalPeerCount: 1,
            EnabledPeerCount: 1,
            HealthyPeerCount: 1,
            ErrorPeerCount: 0,
            LocalPathMappings: savedMappings,
            AutoCreateMissingVfsSubdirectories: autoCreate,
            MissingLocalVfsPaths: [new DesktopClusterMissingVfsPathInfo("/team", @"E:\team", @"E:\team", "ドライブまたはベースフォルダが存在しません。")],
            MissingLocalVfsPathCount: 1,
            ManagementCertSha256: certSha,
            ManagementCertSubject: "CN=JinraiFTPD Management",
            ManagementCertNotAfterUtc: now.AddYears(1),
            ManagementCertIsSelfSigned: true);

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/cluster/status")
            {
                return JsonResponse(HttpStatusCode.OK, BuildStatus());
            }
            if (req.Method == HttpMethod.Put && path == "/api/v1/cluster/config")
            {
                capturedConfigPut = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                DesktopClusterConfigUpdateRequest? parsed = System.Text.Json.JsonSerializer.Deserialize<DesktopClusterConfigUpdateRequest>(
                    capturedConfigPut,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (parsed?.LocalPathMappings is not null)
                {
                    savedMappings = parsed.LocalPathMappings.ToList();
                }
                autoCreate = parsed?.AutoCreateMissingVfsSubdirectories ?? autoCreate;
                return JsonResponse(HttpStatusCode.OK, BuildStatus());
            }
            if (req.Method == HttpMethod.Get && (path == "/api/v1/cluster/peers" || path == "/api/v1/cluster/logs"))
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
            CopyToClipboardAsync = text => { copied = text; return Task.CompletedTask; },
        };

        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");
        await vm.LoadClusterScreenCommand.ExecuteAsync(null);

        // 自ノード証明書 SHA-256 表示 & コピー
        vm.ClusterSelfCertSha256.Should().Be(certSha);
        vm.HasClusterSelfCertSha256.Should().BeTrue();
        await vm.CopyClusterSelfCertSha256Command.ExecuteAsync(null);
        copied.Should().Be(certSha);

        // レプリカ時は同期カテゴリ編集不可 & パス置換セクション表示
        vm.IsClusterRoleReplicaSelected.Should().BeTrue();
        vm.CanEditClusterSyncScope.Should().BeFalse();
        vm.ShowClusterPathMappingsSection.Should().BeTrue();

        // 欠損警告が SCR-047 およびダッシュボードに反映
        vm.HasClusterMissingVfsPaths.Should().BeTrue();
        vm.ClusterMissingVfsPathRows.Should().ContainSingle();
        vm.ShowDashboardClusterMissingVfsWarning.Should().BeTrue();
        vm.DashboardClusterMissingVfsText.Should().Contain("1 件");

        // パス置換マップ追加・保存
        vm.ClusterPathMappingRows.Should().ContainSingle();
        vm.ClusterMapSourceInput = @"E:\team";
        vm.ClusterMapTargetInput = @"C:\Replica\team";
        vm.ClusterMapNoteInput = "チーム用";
        vm.AddClusterPathMappingCommand.Execute(null);
        vm.ClusterPathMappingRows.Should().HaveCount(2);
        vm.ClusterAutoCreateMissingVfsSubdirectoriesInput = true;
        await vm.SaveClusterConfigCommand.ExecuteAsync(null);

        capturedConfigPut.Should().NotBeNull();
        capturedConfigPut.Should().Contain("localPathMappings");
        capturedConfigPut.Should().Contain("autoCreateMissingVfsSubdirectories");

        // Operator は追加・削除不可
        vm.ApplyAuthenticatedSession("op", "Operator");
        vm.AddClusterPathMappingCommand.Execute(null);
        vm.RemoveClusterPathMappingCommand.Execute(vm.ClusterPathMappingRows[0]);
        vm.ClusterPathMappingRows.Should().HaveCount(2);
    }

    /// <summary>
    /// [UT_DESKTOP_PQC_001_SettingsToggleAndDashboardKexAndPqcBadges]
    /// Desktop の耐量子ハイブリッド鍵交換設定トグルの読込・保存往復と、
    /// ダッシュボード接続一覧・詳細インスペクターでの KEX アルゴリズムおよび「PQC ハイブリッド」バッジ表示を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_PQC_001_SettingsToggleAndDashboardKexAndPqcBadges()
    {
        bool storedPreferPqc = true;
        string? capturedSettingsPut = null;
        DateTimeOffset now = DateTimeOffset.UtcNow;

        DesktopServerSettings BuildSettings(bool preferPqc) => new(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10,
            Generation: 5,
            PreferPostQuantumKeyExchange: preferPqc);

        DesktopDashboardSnapshot BuildDashboard() => new(
            Server: new DesktopDashboardServerInfo(
                ServerName: "JinraiFTPD",
                Address: "0.0.0.0",
                LanIps: "127.0.0.1",
                PortsDisplay: "21 (Explicit FTPS)",
                MaxUsers: 100,
                TimeoutSeconds: 300,
                StartupTimeUtc: now,
                ServerState: "running",
                OutputBytesTotal: 1024,
                InputBytesTotal: 2048,
                OutSpeedKbps: 1.0,
                InSpeedKbps: 2.0,
                ConfigGeneration: 5,
                ActiveConnections: 3,
                ActiveTransfers: 0,
                PreferPostQuantumKeyExchange: true,
                PostQuantumSessionCount: 1),
            Clients:
            [
                new DesktopDashboardSessionDetail(
                    "tok-ftps-pqc", "alice", "IDLE", "192.0.2.10", "N/A", "NOT SET", "/",
                    0, 0, 0, 0, "0/0 bytes", "FileZilla", 0, "-", "10sec", "0sec", "unlimited", 0, 0,
                    "Normal", "-", Protocol: "FTPS", KeyExchangeAlgorithm: "X25519MLKEM768", IsPostQuantumKeyExchange: true),
                new DesktopDashboardSessionDetail(
                    "tok-sftp-classic", "bob", "LIST", "192.0.2.11", "N/A", "NOT SET", "/",
                    0, 0, 0, 0, "0/0 bytes", "OpenSSH", 0, "-", "20sec", "1sec", "unlimited", 0, 0,
                    "Normal", "-", Protocol: "SFTP", KeyExchangeAlgorithm: "curve25519-sha256", IsPostQuantumKeyExchange: false),
                new DesktopDashboardSessionDetail(
                    "tok-ftp-plain", "carol", "PWD", "192.0.2.12", "N/A", "NOT SET", "/",
                    0, 0, 0, 0, "0/0 bytes", "ftp", 0, "-", "5sec", "0sec", "unlimited", 0, 0,
                    "Normal", "-", Protocol: "FTP", KeyExchangeAlgorithm: "", IsPostQuantumKeyExchange: false),
            ],
            Logs: []);

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, BuildSettings(storedPreferPqc));
            }
            if (req.Method == HttpMethod.Put && path == "/api/v1/settings")
            {
                capturedSettingsPut = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var doc = System.Text.Json.JsonDocument.Parse(capturedSettingsPut);
                storedPreferPqc = doc.RootElement.GetProperty("preferPostQuantumKeyExchange").GetBoolean();
                return JsonResponse(HttpStatusCode.OK, BuildSettings(storedPreferPqc));
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/dashboard/snapshot")
            {
                return JsonResponse(HttpStatusCode.OK, BuildDashboard());
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/network/local-ips")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopLocalNetworkAddresses(["127.0.0.1"], ["::1"]));
            }
            if (req.Method == HttpMethod.Get && path is "/api/v1/sftp/host-keys" or "/api/v1/security/ip-blocks")
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }
            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        // 1) 設定読込 (true / false 両方)
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingPreferPostQuantumKeyExchange.Should().BeTrue();

        storedPreferPqc = false;
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingPreferPostQuantumKeyExchange.Should().BeFalse();

        // 2) 設定保存 (false 往復)
        storedPreferPqc = true;
        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingPreferPostQuantumKeyExchange.Should().BeTrue();
        vm.SettingPreferPostQuantumKeyExchange = false;
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        capturedSettingsPut.Should().NotBeNull();
        capturedSettingsPut.Should().Contain("\"preferPostQuantumKeyExchange\":false");
        vm.SettingPreferPostQuantumKeyExchange.Should().BeFalse();

        // 3) ダッシュボード読込・サーバー詳細・クライアントツリー PQC バッジ・セッション詳細
        await vm.RefreshDashboardCommand.ExecuteAsync(null);
        vm.DashboardInspectorRows.Should().Contain(r => r.SettingKey == "耐量子ハイブリッド鍵交換" && r.SettingValue == "有効");
        vm.DashboardInspectorRows.Should().Contain(r => r.SettingKey == "耐量子保護セッション数" && r.SettingValue == "1 / 3 セッション");

        var clientNodes = vm.DashboardTreeNodes.Where(n => n.NodeType == "client").ToList();
        clientNodes.Should().HaveCount(3);
        clientNodes.Single(n => n.SessionToken == "tok-ftps-pqc").IsPostQuantumKeyExchange.Should().BeTrue();
        clientNodes.Single(n => n.SessionToken == "tok-sftp-classic").IsPostQuantumKeyExchange.Should().BeFalse();
        clientNodes.Single(n => n.SessionToken == "tok-ftp-plain").IsPostQuantumKeyExchange.Should().BeFalse();

        vm.SelectedDashboardTreeNode = clientNodes.Single(n => n.SessionToken == "tok-ftps-pqc");
        vm.DashboardInspectorRows.Should().Contain(r => r.SettingKey == "鍵交換アルゴリズム" && r.SettingValue == "X25519MLKEM768" && r.IsPostQuantumBadge);

        vm.SelectedDashboardTreeNode = clientNodes.Single(n => n.SessionToken == "tok-sftp-classic");
        vm.DashboardInspectorRows.Should().Contain(r => r.SettingKey == "鍵交換アルゴリズム" && r.SettingValue == "curve25519-sha256" && !r.IsPostQuantumBadge);

        vm.SelectedDashboardTreeNode = clientNodes.Single(n => n.SessionToken == "tok-ftp-plain");
        vm.DashboardInspectorRows.Should().Contain(r => r.SettingKey == "鍵交換アルゴリズム" && r.SettingValue == "-" && !r.IsPostQuantumBadge);
    }

    /// <summary>
    /// [UT_DESKTOP_LOGS_001_AuditActorDisplayNameAndActiveSessionUsername]
    /// Desktop の監査ログ一覧・詳細パネルで操作者表示名（解決済みユーザー名・詳細時の ID 補足・未解決フォールバック）と、
    /// アクティブセッション一覧の <c>AdminUsername</c> 表示を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_LOGS_001_AuditActorDisplayNameAndActiveSessionUsername()
    {
        Guid adminId = Guid.CreateVersion7();
        Guid deletedAdminId = Guid.CreateVersion7();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/audit-logs")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopAuditLogPage(
                    Items:
                    [
                        new DesktopAuditLog(
                            Guid.CreateVersion7(), now, "Admin", "SETTINGS_UPDATE", "ftp.settings", "Success",
                            ActorId: adminId.ToString("D"), SourceIp: "127.0.0.1", DetailJson: "{}",
                            PrevHash: "0", EntryHash: "abcdef1234567890", ActorDisplayName: "superadmin"),
                        new DesktopAuditLog(
                            Guid.CreateVersion7(), now.AddSeconds(-1), "Admin", "OLD_ACTION", "sys", "Success",
                            ActorId: deletedAdminId.ToString("D"), SourceIp: "127.0.0.1", DetailJson: "{}",
                            PrevHash: "1", EntryHash: "1234567890abcdef", ActorDisplayName: deletedAdminId.ToString("D")),
                        new DesktopAuditLog(
                            Guid.CreateVersion7(), now.AddSeconds(-2), "System", "BOOT", "sys", "Success",
                            ActorId: "system", SourceIp: "127.0.0.1", DetailJson: "{}",
                            PrevHash: "2", EntryHash: "2234567890abcdef", ActorDisplayName: null),
                    ],
                    TotalCount: 3,
                    Page: 1,
                    PageSize: 50,
                    TotalPages: 1,
                    HasPreviousPage: false,
                    HasNextPage: false));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/auth/sessions")
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopActiveAdminSession(
                        "sess-abcd1234", adminId, "fallback-name", "SuperAdmin", "WebUI",
                        "127.0.0.1", now.AddMinutes(-5), now, true, AdminUsername: "superadmin"),
                });
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");

        await vm.LoadAuditLogsCommand.ExecuteAsync(null);
        vm.AuditLogRows.Should().HaveCount(3);
        vm.AuditLogRows[0].ActorDisplay.Should().Be("Admin: superadmin");
        vm.AuditLogRows[0].ActorDetailDisplay.Should().Be($"Admin: superadmin (ID: {adminId:D})");
        vm.AuditLogRows[1].ActorDisplay.Should().Be($"Admin: {deletedAdminId:D}");
        vm.AuditLogRows[1].ActorDetailDisplay.Should().Be($"Admin: {deletedAdminId:D}");
        vm.AuditLogRows[2].ActorDisplay.Should().Be("System: system");
        vm.AuditLogRows[2].ActorDetailDisplay.Should().Be("System: system");

        await vm.LoadActiveSessionsCommand.ExecuteAsync(null);
        vm.ActiveSessionRows.Should().ContainSingle();
        vm.ActiveSessionRows[0].Username.Should().Be("superadmin");
    }

    /// <summary>
    /// [UT_DESKTOP_WIZARD_001_Step1ValidatesUsernamePasswordAndNewGroupName]
    /// Desktop 新規 FTP ユーザー追加ウィザード Step 1 で、ユーザー名（必須・制御文字・長さ・文字種・匿名予約名）・
    /// パスワード（8〜128 文字）・新規グループ名（任意・制御文字・128 文字以内）が検証され、入力変更でエラーがクリアされることを検証します。
    /// </summary>
    [Fact]
    public void UT_DESKTOP_WIZARD_001_Step1ValidatesUsernamePasswordAndNewGroupName()
    {
        var handler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, new { }));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");
        vm.OpenAddWizardCommand.Execute(null);

        // 1) 空欄
        vm.WizardPassword = "Password123!";
        vm.WizardNextCommand.Execute(null);
        vm.WizardStep.Should().Be(1);
        vm.HasWizardError.Should().BeTrue();
        vm.WizardErrorMessage.Should().Be("ユーザー名は必須です。");

        // 2) 入力変更で自動クリア
        vm.WizardUsername = "山田太郎";
        vm.HasWizardError.Should().BeFalse();

        // 3) 日本語ユーザー名
        vm.WizardNextCommand.Execute(null);
        vm.WizardStep.Should().Be(1);
        vm.WizardErrorMessage.Should().Be("ユーザー名は半角英数字および記号 (._-) のみ使用できます。");

        // 4) 制御文字
        vm.WizardUsername = "alice\nbob";
        vm.WizardNextCommand.Execute(null);
        vm.WizardStep.Should().Be(1);
        vm.WizardErrorMessage.Should().Be("ユーザー名に制御文字は使用できません。");

        // 5) 129 文字
        vm.WizardUsername = new string('a', 129);
        vm.WizardNextCommand.Execute(null);
        vm.WizardStep.Should().Be(1);
        vm.WizardErrorMessage.Should().Be("ユーザー名は 1〜128 文字で入力してください。");

        // 6) 匿名予約名
        foreach (string reserved in new[] { "anonymous", "ftp" })
        {
            vm.WizardUsername = reserved;
            vm.WizardNextCommand.Execute(null);
            vm.WizardStep.Should().Be(1);
            vm.WizardErrorMessage.Should().Contain("匿名ログイン禁止");
        }

        // 7) パスワード長違反 (7 / 129 文字)
        vm.WizardUsername = "alice_01";
        vm.WizardPassword = "short";
        vm.WizardNextCommand.Execute(null);
        vm.WizardStep.Should().Be(1);
        vm.WizardErrorMessage.Should().Be("パスワードは 8 文字以上で入力してください。");

        vm.WizardPassword = new string('p', 129);
        vm.WizardNextCommand.Execute(null);
        vm.WizardStep.Should().Be(1);
        vm.WizardErrorMessage.Should().Be("パスワードは 128 文字以下で入力してください。");

        // 8) 新規グループ名長違反 (129 文字)
        vm.WizardPassword = "StrongPassword!1";
        vm.WizardNewGroupName = new string('g', 129);
        vm.WizardNextCommand.Execute(null);
        vm.WizardStep.Should().Be(1);
        vm.WizardErrorMessage.Should().Be("グループ名は 128 文字以内で入力してください。");

        // 9) 正常値で Step 2 へ遷移
        vm.WizardNewGroupName = "team-ops";
        vm.WizardNextCommand.Execute(null);
        vm.WizardStep.Should().Be(2);
        vm.HasWizardError.Should().BeFalse();
    }

    /// <summary>
    /// [MainWindowViewModel_AuditDetailStructuredItemsAndAutoBackupFolderBrowser]
    /// 監査ログ詳細の日本語キー/値整形（空 {} / 未知キー / ネストオブジェクト含む）および、
    /// 定期自動バックアップ保存先フォルダ参照の excludeSystemDirs=true 送信・システム領域拒否・単一置換を検証します。
    /// </summary>
    [Fact]
    public async Task MainWindowViewModel_AuditDetailStructuredItemsAndAutoBackupFolderBrowser()
    {
        // 1) ParseAuditDetailItems 検証 + DetailJsonPretty プロパティ削除検証
        typeof(MainWindowViewModel.DesktopAuditLogRow).GetProperty("DetailJsonPretty").Should().BeNull();
        IReadOnlyList<MainWindowViewModel.DesktopAuditDetailItem> emptyItems =
            MainWindowViewModel.ParseAuditDetailItems("{}");
        emptyItems.Should().BeEmpty();
        MainWindowViewModel.ParseAuditDetailItems("   ").Should().BeEmpty();
        MainWindowViewModel.ParseAuditDetailItems("null").Should().BeEmpty();

        IReadOnlyList<MainWindowViewModel.DesktopAuditDetailItem> parsed =
            MainWindowViewModel.ParseAuditDetailItems("""{"mode":"Passkey","deviceName":"YubiKey","kex":"X25519MLKEM768","customKey":"val","nested":{"a":1}}""");
        parsed.Should().Contain(i => i.Label == "認証方式" && i.Value == "Passkey");
        parsed.Should().Contain(i => i.Label == "デバイス名" && i.Value == "YubiKey");
        parsed.Should().Contain(i => i.Label == "鍵交換アルゴリズム" && i.Value == "X25519MLKEM768");
        parsed.Should().Contain(i => i.Label == "customKey" && i.Value == "val");
        parsed.Should().Contain(i => i.Label == "nested" && i.IsMultiline);

        // 2) AutoBackupDir フォルダ参照モード検証
        string? capturedBrowseUrl = null;
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/system/filesystem/browse")
            {
                capturedBrowseUrl = req.RequestUri.PathAndQuery;
                return JsonResponse(HttpStatusCode.OK, new DesktopFilesystemBrowseResponse(
                    CurrentPath: null,
                    ParentPath: null,
                    Entries: [new DesktopFilesystemEntry("D:\\", "D:\\", "Drive", "Data (D:\\)")]));
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
            AutoBackupDirectory = @"D:\old\backups",
        };
        vm.ApplyAuthenticatedSession("admin", "SuperAdmin");

        await vm.OpenFolderBrowserCommand.ExecuteAsync("AutoBackupDir");
        vm.IsAutoBackupFolderBrowserTarget.Should().BeTrue();
        capturedBrowseUrl.Should().Contain("excludeSystemDirs=true");

        // ドライブルート直下は確定不可
        vm.FolderBrowserSelectedPath = @"D:\";
        vm.CanConfirmFolderBrowser.Should().BeFalse();
        vm.ConfirmFolderBrowserCommand.Execute(null);
        vm.AutoBackupDirectory.Should().Be(@"D:\old\backups");

        // 通常のサブフォルダは単一置換で確定可能
        vm.FolderBrowserSelectedPath = @"D:\backups\auto";
        vm.CanConfirmFolderBrowser.Should().BeTrue();
        vm.ConfirmFolderBrowserCommand.Execute(null);
        vm.AutoBackupDirectory.Should().Be(@"D:\backups\auto");
        vm.IsFolderBrowserOpen.Should().BeFalse();
    }

    /// <summary>
    /// [UT_DESKTOP_HOLIDAY_001_HolidayCalendarCrudPreviewRbacAndScheduleHolidayPolicy]
    /// Desktop 祝日カレンダー設定画面 (SCR-040 セクション 12) の読込・プレビュー・CSV 操作・カスタム休日/除外日保存・
    /// RBAC 制御、およびユーザー/グループ詳細編集における接続許可時間帯 HolidayPolicy 双方向バインディングを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_HOLIDAY_001_HolidayCalendarCrudPreviewRbacAndScheduleHolidayPolicy()
    {
        bool hasCsv = true;
        var customHolidays = new List<DesktopCustomHolidayEntry> { new("2026-12-30", "年末休業") };
        var excludedDates = new List<DesktopExcludedHolidayEntry> { new("2026-01-01", "稼働日") };
        string? lastGroupUpdateJson = null;

        DesktopHolidayCalendarSummary BuildSummary() => new(
            HasOfficialCsv: hasCsv,
            OfficialCsvCount: hasCsv ? 1050 : 0,
            OfficialCsvMinYear: hasCsv ? 1955 : null,
            OfficialCsvMaxYear: hasCsv ? 2027 : null,
            OfficialCsvImportedAtUtc: hasCsv ? new DateTimeOffset(2026, 12, 29, 3, 0, 0, TimeSpan.Zero) : null,
            OfficialCsvSource: hasCsv ? "cao" : null,
            CustomHolidays: customHolidays.ToArray(),
            ExcludedDates: excludedDates.ToArray(),
            UpdatedAtUtc: new DateTimeOffset(2026, 12, 29, 3, 5, 0, TimeSpan.Zero),
            CabinetOfficeCsvUrl: "https://www8.cao.go.jp/chosei/shukujitsu/syukujitsu.csv");

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/settings/holiday-calendar" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, BuildSummary());
            }

            if (path == "/api/v1/settings/holiday-calendar" && req.Method == HttpMethod.Put)
            {
                var body = req.Content!.ReadFromJsonAsync<DesktopHolidayCalendarUpdateRequest>().GetAwaiter().GetResult()!;
                customHolidays = body.CustomHolidays.ToList();
                excludedDates = body.ExcludedDates.ToList();
                return JsonResponse(HttpStatusCode.OK, BuildSummary());
            }

            if (path == "/api/v1/settings/holiday-calendar/import-csv" && req.Method == HttpMethod.Post)
            {
                hasCsv = true;
                return JsonResponse(HttpStatusCode.OK, new DesktopHolidayCalendarCsvImportResponse(
                    BuildSummary(), "UTF-8", 1050, "CSV を取り込みました。"));
            }

            if (path == "/api/v1/settings/holiday-calendar/fetch-cao" && req.Method == HttpMethod.Post)
            {
                hasCsv = true;
                return JsonResponse(HttpStatusCode.OK, new DesktopHolidayCalendarCsvImportResponse(
                    BuildSummary(), "Shift_JIS", 1050, "内閣府 CSV を取得しました。"));
            }

            if (path == "/api/v1/settings/holiday-calendar/csv" && req.Method == HttpMethod.Delete)
            {
                hasCsv = false;
                return JsonResponse(HttpStatusCode.OK, BuildSummary());
            }

            if (path == "/api/v1/settings/holiday-calendar/preview" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopHolidayCalendarPreviewResponse(
                    2026,
                    [
                        new DesktopHolidayCalendarPreviewItem("2026-01-01", "元日", "Excluded", false),
                        new DesktopHolidayCalendarPreviewItem("2026-01-12", "成人の日", "OfficialCsv", true),
                        new DesktopHolidayCalendarPreviewItem("2026-02-11", "建国記念の日", "Auto", true),
                        new DesktopHolidayCalendarPreviewItem("2026-12-30", "年末休業", "Custom", true),
                    ]));
            }

            if (path == "/api/v1/users" && req.Method == HttpMethod.Get)
            {
                var groupId = Guid.Parse("11111111-1111-1111-1111-111111111111");
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpUser(
                        Guid.Parse("22222222-2222-2222-2222-222222222222"),
                        "alice",
                        true,
                        "/",
                        0,
                        [groupId],
                        AccessSchedule: new DesktopAccessTimeSchedule(
                            true,
                            "Asia/Tokyo",
                            [new DesktopAccessTimeWindow([1, 2, 3, 4, 5], "09:00", "18:00")],
                            "DenyAllDay")),
                });
            }

            if ((path == "/api/v1/mounts" || path.EndsWith("/ssh-keys", StringComparison.Ordinal)) && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
            }

            if (path == "/api/v1/groups" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new DesktopFtpGroup(
                        Guid.Parse("11111111-1111-1111-1111-111111111111"),
                        "staff",
                        "Staff group",
                        true,
                        AccessSchedule: new DesktopAccessTimeSchedule(
                            true,
                            "Asia/Tokyo",
                            [new DesktopAccessTimeWindow([0], "10:00", "16:00")],
                            "TreatAsSunday")),
                });
            }

            if (path == "/api/v1/groups/11111111-1111-1111-1111-111111111111" && req.Method == HttpMethod.Put)
            {
                lastGroupUpdateJson = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopFtpGroup(
                    Guid.Parse("11111111-1111-1111-1111-111111111111"),
                    "staff",
                    "Staff group",
                    true,
                    AccessSchedule: new DesktopAccessTimeSchedule(
                        true,
                        "Asia/Tokyo",
                        [new DesktopAccessTimeWindow([0], "10:00", "16:00")],
                        "AllowAllDay")));
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };

        // セクション 12 ナビ項目
        vm.SettingsSectionItems.Should().Contain(s => s.SectionId == "scr040-sec-12" && s.Title == "12. 祝日カレンダー設定");

        // RBAC: Operator / Auditor は閲覧専用
        vm.ApplyAuthenticatedSession("op", "Operator");
        vm.IsHolidayCalendarReadOnly.Should().BeTrue();
        vm.CanEditHolidayCalendar.Should().BeFalse();

        vm.ApplyAuthenticatedSession("auditor", "Auditor");
        vm.IsHolidayCalendarReadOnly.Should().BeTrue();
        vm.CanEditHolidayCalendar.Should().BeFalse();

        // SuperAdmin で読込 & プレビュー確認
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");
        vm.IsHolidayCalendarReadOnly.Should().BeFalse();
        vm.CanEditHolidayCalendar.Should().BeTrue();

        vm.HolidayPreviewYear = 2026;
        await vm.LoadHolidayCalendarCommand.ExecuteAsync(null);
        vm.HasHolidayOfficialCsv.Should().BeTrue();
        vm.HolidayCalendarCsvStatusText.Should().Be("取り込み済み");
        vm.HolidayCalendarCsvRangeText.Should().Contain("1955").And.Contain("2027").And.Contain("1050");
        vm.HolidayCustomEntries.Should().ContainSingle(x => x.Date == "2026-12-30" && x.Name == "年末休業");
        vm.HolidayExcludedEntries.Should().ContainSingle(x => x.Date == "2026-01-01" && x.Note == "稼働日");
        vm.HolidayPreviewRows.Should().HaveCount(4);
        vm.HolidayPreviewRows.Select(r => r.SourceLabel).Should().Equal("除外", "内閣府CSV", "自動計算", "カスタム");

        // カスタム休日追加・保存 (当日以降の未来日を使用)
        string futureCustomDate = DateOnly.FromDateTime(DateTime.Today).AddDays(10).ToString("yyyy-MM-dd");
        vm.HolidayCustomDateText = futureCustomDate;
        vm.HolidayCustomNameText = "創立記念日";
        vm.AddCustomHolidayCommand.Execute(null);
        vm.HolidayCustomEntries.Should().HaveCount(2);
        await vm.SaveHolidayCalendarCommand.ExecuteAsync(null);
        vm.HasHolidayCalendarFeedback.Should().BeTrue();
        customHolidays.Should().Contain(x => x.Date == futureCustomDate && x.Name == "創立記念日");

        // CSV インライン確認クリア
        vm.RequestClearHolidayCsvCommand.Execute(null);
        vm.IsClearHolidayCsvConfirmOpen.Should().BeTrue();
        await vm.ConfirmClearHolidayCsvCommand.ExecuteAsync(null);
        vm.IsClearHolidayCsvConfirmOpen.Should().BeFalse();
        vm.HasHolidayOfficialCsv.Should().BeFalse();

        // 内閣府 CSV 手動取得・ファイルアップロード
        await vm.FetchCabinetOfficeHolidayCsvCommand.ExecuteAsync(null);
        vm.HasHolidayOfficialCsv.Should().BeTrue();

        vm.PickHolidayCsvFileAsync = () => Task.FromResult<(string, byte[])?>(("syukujitsu.csv", "dummy"u8.ToArray()));
        await vm.UploadHolidayCsvCommand.ExecuteAsync(null);
        vm.HasHolidayOfficialCsv.Should().BeTrue();

        // ユーザー詳細 & グループ編集の HolidayPolicy バインディング確認
        await vm.LoadUsersCommand.ExecuteAsync(null);
        vm.SelectedUserRow = vm.UserGridRows.Single();
        await vm.OpenDetailModalCommand.ExecuteAsync(null);
        vm.DetailScheduleHolidayPolicy.Should().NotBeNull();
        vm.DetailScheduleHolidayPolicy!.Value.Should().Be("DenyAllDay");

        vm.OpenGroupEditModalCommand.Execute(Guid.Parse("11111111-1111-1111-1111-111111111111"));
        vm.GroupEditScheduleHolidayPolicy.Should().NotBeNull();
        vm.GroupEditScheduleHolidayPolicy!.Value.Should().Be("TreatAsSunday");
        vm.GroupEditScheduleHolidayPolicy = vm.HolidayPolicyOptions.Single(o => o.Value == "AllowAllDay");
        await vm.SaveGroupEditModalCommand.ExecuteAsync(null);
        lastGroupUpdateJson.Should().NotBeNull();
        lastGroupUpdateJson.Should().Contain("\"holidayPolicy\":\"AllowAllDay\"");
    }

    /// <summary>
    /// [UT_DESKTOP_SPRAY_001_PasswordSpraySettingsLoadAndSaveRoundTrip]
    /// Desktop SCR-040 セクション 9 のパスワードスプレー対策 4 設定項目の読込・変更・保存リクエスト往復を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_SPRAY_001_PasswordSpraySettingsLoadAndSaveRoundTrip()
    {
        string? savedJson = null;
        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/settings" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    FtpPort: 21,
                    ImplicitFtpsPort: 990,
                    ManagementHttpsPort: 8443,
                    PasvPortMin: 50000,
                    PasvPortMax: 50100,
                    AllowPlaintextFtp: false,
                    RequireProtP: true,
                    MaxConnections: 100,
                    MaxConnectionsPerIp: 10,
                    Generation: 1,
                    PasswordSprayProtectionEnabled: true,
                    PasswordSprayUniqueUsersThreshold: 6,
                    PasswordSprayWindowMinutes: 12,
                    PasswordSprayDistributedThreshold: 25));
            }

            if (path == "/api/v1/settings" && req.Method == HttpMethod.Put)
            {
                savedJson = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopServerSettings(
                    FtpPort: 21,
                    ImplicitFtpsPort: 990,
                    ManagementHttpsPort: 8443,
                    PasvPortMin: 50000,
                    PasvPortMax: 50100,
                    AllowPlaintextFtp: false,
                    RequireProtP: true,
                    MaxConnections: 100,
                    MaxConnectionsPerIp: 10,
                    Generation: 2,
                    PasswordSprayProtectionEnabled: false,
                    PasswordSprayUniqueUsersThreshold: 8,
                    PasswordSprayWindowMinutes: 20,
                    PasswordSprayDistributedThreshold: 40));
            }

            if (path == "/api/v1/network/local-addresses")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopLocalNetworkAddresses(["127.0.0.1"], ["::1"]));
            }

            if (path == "/api/v1/settings/holiday-calendar")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopHolidayCalendarSummary(
                    false, 0, null, null, null, null, [], [], null, "https://www8.cao.go.jp/chosei/shukujitsu/syukujitsu.csv"));
            }

            if (path == "/api/v1/settings/holiday-calendar/preview")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopHolidayCalendarPreviewResponse(DateTime.Now.Year, []));
            }

            return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");

        await vm.LoadSettingsCommand.ExecuteAsync(null);
        vm.SettingPasswordSprayProtectionEnabled.Should().BeTrue();
        vm.SettingPasswordSprayUniqueUsersThreshold.Should().Be(6);
        vm.SettingPasswordSprayWindowMinutes.Should().Be(12);
        vm.SettingPasswordSprayDistributedThreshold.Should().Be(25);

        vm.SettingPasswordSprayProtectionEnabled = false;
        vm.SettingPasswordSprayUniqueUsersThreshold = 8;
        vm.SettingPasswordSprayWindowMinutes = 20;
        vm.SettingPasswordSprayDistributedThreshold = 40;
        await vm.SaveSettingsCommand.ExecuteAsync(null);

        savedJson.Should().NotBeNull();
        savedJson.Should().Contain("\"passwordSprayProtectionEnabled\":false");
        savedJson.Should().Contain("\"passwordSprayUniqueUsersThreshold\":8");
        savedJson.Should().Contain("\"passwordSprayWindowMinutes\":20");
        savedJson.Should().Contain("\"passwordSprayDistributedThreshold\":40");
    }

    /// <summary>
    /// [UT_DESKTOP_HOLIDAY_002_CustomAndExcludedDateRangeExpansionAndValidation]
    /// カスタム休日・祝日除外日の単日追加、開始日〜終了日の連休展開 (重複スキップ含む)、全件重複・終了日のみ・逆転・
    /// 過去日付・90日上限超過の各バリデーション、および既存過去エントリを保持したまま保存・個別削除できることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_HOLIDAY_002_CustomAndExcludedDateRangeExpansionAndValidation()
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.Today);
        string d0 = today.ToString("yyyy-MM-dd");
        string d1 = today.AddDays(1).ToString("yyyy-MM-dd");
        string d2 = today.AddDays(2).ToString("yyyy-MM-dd");
        string d3 = today.AddDays(3).ToString("yyyy-MM-dd");
        string d5 = today.AddDays(5).ToString("yyyy-MM-dd");
        string pastDate = today.AddDays(-1).ToString("yyyy-MM-dd");
        string overLimitEnd = today.AddDays(90).ToString("yyyy-MM-dd"); // 91 日間
        const string existingPast = "2025-01-02";

        var savedCustom = new List<DesktopCustomHolidayEntry> { new(existingPast, "過去の休日") };
        var savedExcluded = new List<DesktopExcludedHolidayEntry> { new(existingPast, "過去の除外") };

        DesktopHolidayCalendarSummary BuildSummary() => new(
            HasOfficialCsv: false,
            OfficialCsvCount: 0,
            OfficialCsvMinYear: null,
            OfficialCsvMaxYear: null,
            OfficialCsvImportedAtUtc: null,
            OfficialCsvSource: null,
            CustomHolidays: savedCustom.ToArray(),
            ExcludedDates: savedExcluded.ToArray(),
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            CabinetOfficeCsvUrl: "https://www8.cao.go.jp/chosei/shukujitsu/syukujitsu.csv");

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/settings/holiday-calendar" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, BuildSummary());
            }

            if (path == "/api/v1/settings/holiday-calendar" && req.Method == HttpMethod.Put)
            {
                var body = req.Content!.ReadFromJsonAsync<DesktopHolidayCalendarUpdateRequest>().GetAwaiter().GetResult()!;
                savedCustom = body.CustomHolidays.ToList();
                savedExcluded = body.ExcludedDates.ToList();
                return JsonResponse(HttpStatusCode.OK, BuildSummary());
            }

            if (path == "/api/v1/settings/holiday-calendar/preview" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopHolidayCalendarPreviewResponse(today.Year, []));
            }

            return JsonResponse(HttpStatusCode.OK, new { });
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");
        await vm.LoadHolidayCalendarCommand.ExecuteAsync(null);
        vm.HolidayCustomEntries.Should().ContainSingle(x => x.Date == existingPast);
        vm.HolidayExcludedEntries.Should().ContainSingle(x => x.Date == existingPast);

        // 1) 単日追加 (開始日のみ)
        vm.HolidayCustomDateText = d1;
        vm.HolidayCustomEndDateText = string.Empty;
        vm.HolidayCustomNameText = "特別休業";
        vm.AddCustomHolidayCommand.Execute(null);
        vm.HolidayCustomEntries.Select(x => x.Date).Should().Equal(existingPast, d1);

        // 2) 連休範囲展開 + 一部重複スキップ (d0〜d3 の 4 日間のうち d1 は重複)
        vm.HolidayCustomDateText = d0;
        vm.HolidayCustomEndDateText = d3;
        vm.HolidayCustomNameText = "年末年始休業";
        vm.AddCustomHolidayCommand.Execute(null);
        vm.HolidayCustomEntries.Select(x => x.Date).Should().Equal(existingPast, d0, d1, d2, d3);
        vm.HolidayCalendarFeedbackMessage.Should().Contain("3 件を追加").And.Contain("重複する 1 件はスキップ");

        // 3) 全件重複はエラー
        vm.HolidayCustomDateText = d0;
        vm.HolidayCustomEndDateText = d1;
        vm.HolidayCustomNameText = "重複テスト";
        vm.AddCustomHolidayCommand.Execute(null);
        vm.HasHolidayCalendarError.Should().BeTrue();
        vm.HolidayCalendarErrorMessage.Should().Contain("すべて既に");
        vm.HolidayCustomEntries.Should().HaveCount(5);

        // 4) 終了日のみ (開始日未入力)
        vm.HolidayCustomDateText = string.Empty;
        vm.HolidayCustomEndDateText = d5;
        vm.HolidayCustomNameText = "不正";
        vm.AddCustomHolidayCommand.Execute(null);
        vm.HolidayCalendarErrorMessage.Should().Be("開始日を指定してください。");

        // 5) 終了日 < 開始日
        vm.HolidayCustomDateText = d3;
        vm.HolidayCustomEndDateText = d1;
        vm.HolidayCustomNameText = "逆転";
        vm.AddCustomHolidayCommand.Execute(null);
        vm.HolidayCalendarErrorMessage.Should().Be("終了日は開始日以降の日付を指定してください。");

        // 6) 過去日付
        vm.HolidayCustomDateText = pastDate;
        vm.HolidayCustomEndDateText = d1;
        vm.HolidayCustomNameText = "過去";
        vm.AddCustomHolidayCommand.Execute(null);
        vm.HolidayCalendarErrorMessage.Should().Be("過去の日付は新規追加できません。当日以降の日付を指定してください。");

        // 7) 90 日上限超過 (91 日間)
        vm.HolidayCustomDateText = d0;
        vm.HolidayCustomEndDateText = overLimitEnd;
        vm.HolidayCustomNameText = "超過";
        vm.AddCustomHolidayCommand.Execute(null);
        vm.HolidayCalendarErrorMessage.Should().Be("1 回の範囲指定は最大 90 日間までです。");

        // 8) 祝日除外日の範囲展開
        vm.HolidayExcludedDateText = d0;
        vm.HolidayExcludedEndDateText = d2;
        vm.HolidayExcludedNoteText = "稼働日";
        vm.AddExcludedHolidayCommand.Execute(null);
        vm.HolidayExcludedEntries.Select(x => x.Date).Should().Equal(existingPast, d0, d1, d2);

        // 9) 既存の過去エントリを保持したまま保存でき、個別削除も可能
        await vm.SaveHolidayCalendarCommand.ExecuteAsync(null);
        savedCustom.Should().Contain(x => x.Date == existingPast);
        savedCustom.Should().HaveCount(5);
        savedExcluded.Should().Contain(x => x.Date == existingPast);
        savedExcluded.Should().HaveCount(4);

        var pastRow = vm.HolidayCustomEntries.Single(x => x.Date == existingPast);
        vm.RemoveCustomHolidayCommand.Execute(pastRow);
        vm.HolidayCustomEntries.Should().NotContain(x => x.Date == existingPast);
    }

    /// <summary>
    /// [UT_DESKTOP_SCHED_001_AllDayCommandAndDuplicateScheduleWindowPrevention]
    /// Desktop のユーザー詳細編集・グループ詳細編集における接続許可時間帯「終日」コマンド (00:00 〜 24:00) および
    /// 同一曜日・同一時間帯 (完全重複・部分曜日重複) の追加拒否・非重複許可を検証します。
    /// </summary>
    [Fact]
    public void UT_DESKTOP_SCHED_001_AllDayCommandAndDuplicateScheduleWindowPrevention()
    {
        var handler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.OK, new { }));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
        };
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");

        // 1) ユーザー詳細: 終日コマンド & エラークリア
        vm.DetailScheduleErrorMessage = "stale";
        vm.SetDetailScheduleAllDayCommand.Execute(null);
        vm.DetailSchedStartTime.Should().Be("00:00");
        vm.DetailSchedEndTime.Should().Be("24:00");
        vm.DetailScheduleErrorMessage.Should().BeEmpty();

        // 2) ユーザー詳細: 火・水 09:00〜18:00 の完全重複および部分曜日重複を拒否
        vm.DetailSchedSun = false;
        vm.DetailSchedMon = false;
        vm.DetailSchedTue = true;
        vm.DetailSchedWed = true;
        vm.DetailSchedThu = false;
        vm.DetailSchedFri = false;
        vm.DetailSchedSat = false;
        vm.DetailSchedStartTime = "09:00";
        vm.DetailSchedEndTime = "18:00";
        vm.AddDetailScheduleWindowCommand.Execute(null);
        vm.DetailScheduleWindows.Should().HaveCount(1);
        vm.HasDetailScheduleError.Should().BeFalse();

        // 完全重複
        vm.AddDetailScheduleWindowCommand.Execute(null);
        vm.DetailScheduleWindows.Should().HaveCount(1);
        vm.HasDetailScheduleError.Should().BeTrue();
        vm.DetailScheduleErrorMessage.Should().Contain("火・水").And.Contain("09:00 〜 18:00");

        // 入力変更でエラークリア
        vm.DetailSchedStartTime = "10:00";
        vm.HasDetailScheduleError.Should().BeFalse();
        vm.DetailSchedStartTime = "09:00";

        // 部分曜日重複 (水・木 09:00〜18:00 -> 水が重複)
        vm.DetailSchedTue = false;
        vm.DetailSchedWed = true;
        vm.DetailSchedThu = true;
        vm.AddDetailScheduleWindowCommand.Execute(null);
        vm.DetailScheduleWindows.Should().HaveCount(1);
        vm.DetailScheduleErrorMessage.Should().Contain("水").And.Contain("09:00 〜 18:00");

        // 異なる曜日なら同一時間帯でも許可 (木 09:00〜18:00)
        vm.DetailSchedWed = false;
        vm.AddDetailScheduleWindowCommand.Execute(null);
        vm.DetailScheduleWindows.Should().HaveCount(2);
        vm.HasDetailScheduleError.Should().BeFalse();

        // 同一曜日でも異なる時間帯なら許可 (木 20:00〜23:00)
        vm.DetailSchedStartTime = "20:00";
        vm.DetailSchedEndTime = "23:00";
        vm.AddDetailScheduleWindowCommand.Execute(null);
        vm.DetailScheduleWindows.Should().HaveCount(3);
        vm.HasDetailScheduleError.Should().BeFalse();

        // 3) グループ詳細: 終日コマンド & 重複拒否
        vm.GroupEditScheduleErrorMessage = "stale";
        vm.SetGroupEditScheduleAllDayCommand.Execute(null);
        vm.GroupEditSchedStartTime.Should().Be("00:00");
        vm.GroupEditSchedEndTime.Should().Be("24:00");
        vm.GroupEditScheduleErrorMessage.Should().BeEmpty();

        vm.GroupEditSchedSun = false;
        vm.GroupEditSchedMon = false;
        vm.GroupEditSchedTue = true;
        vm.GroupEditSchedWed = false;
        vm.GroupEditSchedThu = false;
        vm.GroupEditSchedFri = false;
        vm.GroupEditSchedSat = false;
        vm.GroupEditSchedStartTime = "09:00";
        vm.GroupEditSchedEndTime = "18:00";
        vm.AddGroupEditScheduleWindowCommand.Execute(null);
        vm.GroupEditScheduleWindows.Should().HaveCount(1);

        // 部分曜日重複 (火・水 09:00〜18:00 -> 火が重複)
        vm.GroupEditSchedWed = true;
        vm.AddGroupEditScheduleWindowCommand.Execute(null);
        vm.GroupEditScheduleWindows.Should().HaveCount(1);
        vm.HasGroupEditScheduleError.Should().BeTrue();
        vm.GroupEditScheduleErrorMessage.Should().Contain("火").And.Contain("09:00 〜 18:00");
    }

    /// <summary>
    /// [UT_DESKTOP_WIN_001_WindowPlacement_SaveRestoreClampAndCorruptJsonFallback] ウィンドウ配置の永続化・履歴保持・異常値/最小サイズ補正・マルチモニター画面外クランプ・破損 JSON 耐性を検証します。
    /// </summary>
    [Fact]
    public void UT_DESKTOP_WIN_001_WindowPlacement_SaveRestoreClampAndCorruptJsonFallback()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-win-placement-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "desktop-settings.json");

        try
        {
            var store = new DesktopSettingsStore(cfgPath);

            // 1) 未存在・破損 JSON は null にフォールバックし、既定サイズ 1280x820 を返すこと
            store.LoadWindowPlacement().Should().BeNull();
            File.WriteAllText(cfgPath, "{ broken json ::: ");
            store.LoadWindowPlacement().Should().BeNull();

            var primary1080p = new ScreenWorkingArea(0, 0, 1920, 1040, Scaling: 1.0, IsPrimary: true);
            ResolvedWindowPlacement fallbackDefault = DesktopWindowPlacementHelper.ResolveRestoredPlacement(null, [primary1080p]);
            fallbackDefault.Width.Should().Be(DesktopWindowPlacementHelper.DefaultWidth);
            fallbackDefault.Height.Should().Be(DesktopWindowPlacementHelper.DefaultHeight);
            fallbackDefault.X.Should().BeNull();
            fallbackDefault.Y.Should().BeNull();
            fallbackDefault.IsMaximized.Should().BeFalse();

            // 2) URL 履歴とウィンドウ配置の相互保持ラウンドトリップ + Minimized の Normal 正規化
            store.Save(["https://alpha.example.com:8443"]);
            store.SaveWindowPlacement(new DesktopWindowPlacement(1400, 900, 120, 80, "Maximized")).Should().BeTrue();
            store.Load().Should().Equal("https://alpha.example.com:8443");

            DesktopWindowPlacement? loadedMax = store.LoadWindowPlacement();
            loadedMax.Should().NotBeNull();
            loadedMax!.Width.Should().Be(1400);
            loadedMax.Height.Should().Be(900);
            loadedMax.X.Should().Be(120);
            loadedMax.Y.Should().Be(80);
            loadedMax.WindowState.Should().Be("Maximized");

            // 履歴保存後もウィンドウ配置が維持されること
            store.Save(["https://beta.example.com:8443", "https://alpha.example.com:8443"]).Should().BeTrue();
            store.LoadWindowPlacement().Should().Be(loadedMax);

            // Minimized は保存時・復元時ともに Normal 扱いになること
            DesktopWindowPlacementHelper.NormalizeWindowStateForSave("Minimized").Should().Be("Normal");
            store.SaveWindowPlacement(new DesktopWindowPlacement(1300, 860, 100, 60, "Minimized")).Should().BeTrue();
            DesktopWindowPlacement? loadedMin = store.LoadWindowPlacement();
            loadedMin!.WindowState.Should().Be("Normal");
            DesktopWindowPlacementHelper.ResolveRestoredPlacement(
                new DesktopWindowPlacement(1300, 860, 100, 60, "Minimized"),
                [primary1080p]).IsMaximized.Should().BeFalse();

            // 3) 最小サイズ未満・異常値 (NaN / Infinity / 負数 / 極大) は既定値へフォールバックすること
            store.SaveWindowPlacement(new DesktopWindowPlacement(double.NaN, 800, 0, 0, "Normal")).Should().BeFalse();
            ResolvedWindowPlacement abnormal = DesktopWindowPlacementHelper.ResolveRestoredPlacement(
                new DesktopWindowPlacement(400, 300, 50, 50, "Normal"),
                [primary1080p]);
            abnormal.Width.Should().Be(DesktopWindowPlacementHelper.DefaultWidth);
            abnormal.Height.Should().Be(DesktopWindowPlacementHelper.DefaultHeight);

            ResolvedWindowPlacement extreme = DesktopWindowPlacementHelper.ResolveRestoredPlacement(
                new DesktopWindowPlacement(double.PositiveInfinity, 99999, 10, 10, "Normal"),
                [primary1080p]);
            extreme.Width.Should().Be(DesktopWindowPlacementHelper.DefaultWidth);
            extreme.Height.Should().Be(DesktopWindowPlacementHelper.DefaultHeight);

            // 4) マルチモニター切断時（画面外座標）および負方向画面外はプライマリ内へクランプされること
            ResolvedWindowPlacement disconnectedRight = DesktopWindowPlacementHelper.ResolveRestoredPlacement(
                new DesktopWindowPlacement(1280, 820, 2800, 400, "Normal"),
                [primary1080p]);
            disconnectedRight.X.Should().BeInRange(0, 1920 - 1280);
            disconnectedRight.Y.Should().BeInRange(0, 1040 - 820);

            ResolvedWindowPlacement disconnectedLeft = DesktopWindowPlacementHelper.ResolveRestoredPlacement(
                new DesktopWindowPlacement(1280, 820, -3000, -500, "Normal"),
                [primary1080p]);
            disconnectedLeft.X.Should().Be(0);
            disconnectedLeft.Y.Should().Be(0);

            // 5) 小解像度・高 DPI スケーリングモニターでは作業領域内へサイズ・位置とも安全に収まること
            var smallHidpi = new ScreenWorkingArea(0, 0, 1620, 990, Scaling: 1.5, IsPrimary: true); // 1080 x 660 DIP
            ResolvedWindowPlacement scaled = DesktopWindowPlacementHelper.ResolveRestoredPlacement(
                new DesktopWindowPlacement(1500, 900, 500, 400, "Normal"),
                [smallHidpi]);
            scaled.Width.Should().BeLessThanOrEqualTo(1080);
            scaled.Height.Should().BeLessThanOrEqualTo(660);
            scaled.X.Should().BeInRange(0, Math.Max(0, 1620 - (int)Math.Round(scaled.Width * 1.5)));
            scaled.Y.Should().BeInRange(0, Math.Max(0, 990 - (int)Math.Round(scaled.Height * 1.5)));

            // 6) 最大化状態は通常サイズ・位置を保ったまま IsMaximized = true で復元されること
            ResolvedWindowPlacement maxRestored = DesktopWindowPlacementHelper.ResolveRestoredPlacement(loadedMax, [primary1080p]);
            maxRestored.IsMaximized.Should().BeTrue();
            maxRestored.Width.Should().Be(1400);
            maxRestored.Height.Should().Be(900);
            maxRestored.X.Should().Be(120);
            maxRestored.Y.Should().Be(80);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_DESKTOP_PASSKEY_001_InitialLoginScreen_ShowsPasskeyOnRegisteredServer_ResetsOnSwitchAndLogout] 接続直後のログイン初期画面でパスキー登録済みサーバーのみパスキーログイン UI を表示し、認証・ログアウト・サーバー切替・IP 接続・非対応環境を正しく制御することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_PASSKEY_001_InitialLoginScreen_ShowsPasskeyOnRegisteredServer_ResetsOnSwitchAndLogout()
    {
        bool serverAHasPasskeys = true;
        int serverABootstrapCalls = 0;
        int passkeyOptionsCalls = 0;
        int passkeyVerifyCalls = 0;

        HttpMessageHandler BuildHandler(bool isServerA) => new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/system/bootstrap-status")
            {
                if (isServerA)
                {
                    serverABootstrapCalls++;
                }

                return JsonResponse(HttpStatusCode.OK, new
                {
                    isInitialized = true,
                    hasPasskeys = isServerA && serverAHasPasskeys,
                });
            }

            if (path == "/api/v1/auth/passkey/options" && req.Method == HttpMethod.Post)
            {
                passkeyOptionsCalls++;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    challengeId = "pwdless-chg-1",
                    options = new
                    {
                        challenge = "AQID",
                        rpId = "localhost",
                        userVerification = "preferred",
                    },
                });
            }

            if (path == "/api/v1/auth/passkey/verify" && req.Method == HttpMethod.Post)
            {
                passkeyVerifyCalls++;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    accessToken = "pwdless-jwt-token",
                    username = "passkey-admin",
                    role = "SuperAdmin",
                });
            }

            if (path == "/api/v1/auth/logout")
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        bool webAuthnSupported = true;
        ManagementApiClient CreateClientForUrl(string url, bool _)
        {
            bool isServerA = url.Contains("localhost", StringComparison.OrdinalIgnoreCase)
                || url.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase);
            return new ManagementApiClient(new HttpClient(BuildHandler(isServerA)) { BaseAddress = new Uri(url) });
        }

        var vm = new MainWindowViewModel(CreateClientForUrl("https://localhost:8443", true))
        {
            ConnectedServerUrl = "https://localhost:8443",
            NewProfileUrl = "https://localhost:8443",
            EnableBackgroundHealthPolling = false,
            ApiClientFactory = CreateClientForUrl,
            IsDesktopWebAuthnSupportedProvider = () => webAuthnSupported,
            WebAuthnGetAssertionOverride = (_, _, _, _) =>
            {
                System.Text.Json.JsonElement payload = System.Text.Json.JsonSerializer.SerializeToElement(new
                {
                    id = "cred-1",
                    rawId = "cred-1",
                    type = "public-key",
                    response = new
                    {
                        authenticatorData = "AA",
                        clientDataJSON = "AA",
                        signature = "AA",
                        userHandle = "AA",
                    },
                });
                return Task.FromResult(new WindowsWebAuthnResult(true, payload, null));
            },
        };

        // 1) パスキー登録済みサーバー接続直後（ID/PASS 未入力）で初期画面からパスキー UI が表示・実行可能
        await vm.CheckBootstrapAndNavigateAsync();
        vm.ActiveScreenId.Should().Be("SCR-003");
        vm.ServerHasPasskeys.Should().BeTrue();
        vm.ShowPasswordlessPasskeySection.Should().BeTrue();
        vm.CanUsePasswordlessPasskey.Should().BeTrue();
        vm.CanStartPasswordlessPasskeyLogin.Should().BeTrue();
        vm.PasswordlessPasskeyButtonText.Should().Be("パスキーでログイン");
        vm.PasswordlessPasskeyNoticeMessage.Should().BeEmpty();

        // 2) ID/パスワードを入力せずにパスキーログイン完了
        vm.LoginUsername.Should().BeEmpty();
        vm.LoginPassword.Should().BeEmpty();
        await vm.LoginWithPasskeyCommand.ExecuteAsync(null);
        passkeyOptionsCalls.Should().Be(1);
        passkeyVerifyCalls.Should().Be(1);
        vm.IsAuthenticated.Should().BeTrue();
        vm.CurrentUsername.Should().Be("passkey-admin");
        vm.ActiveScreenId.Should().Be("SCR-010");
        vm.IsPasswordlessPasskeyBusy.Should().BeFalse();

        // 3) ログアウト時に bootstrap-status を再取得してパスキー UI 表示を維持
        int callsBeforeLogout = serverABootstrapCalls;
        await vm.LogoutAsync();
        vm.ActiveScreenId.Should().Be("SCR-003");
        serverABootstrapCalls.Should().BeGreaterThan(callsBeforeLogout);
        vm.ShowPasswordlessPasskeySection.Should().BeTrue();
        vm.CanUsePasswordlessPasskey.Should().BeTrue();

        // 4) サーバー側パスキーが 0 件へ変化後のログアウトでは非表示になること
        vm.ApplyAuthenticatedSession("passkey-admin", "SuperAdmin");
        serverAHasPasskeys = false;
        await vm.LogoutAsync();
        vm.ServerHasPasskeys.Should().BeFalse();
        vm.ShowPasswordlessPasskeySection.Should().BeFalse();

        // 5) IP アドレス直接接続（hasPasskeys = true）では領域表示・ボタン無効・案内メッセージ表示
        serverAHasPasskeys = true;
        vm.NewProfileUrl = "https://127.0.0.1:8443";
        await vm.ValidateProfileUrlCommand.ExecuteAsync(null);
        vm.ServerHasPasskeys.Should().BeTrue();
        vm.ShowPasswordlessPasskeySection.Should().BeTrue();
        vm.CanUsePasswordlessPasskey.Should().BeFalse();
        vm.CanStartPasswordlessPasskeyLogin.Should().BeFalse();
        vm.PasswordlessPasskeyNoticeMessage.Should().Contain("IP アドレス");

        // 6) パスキー未登録の別サーバーへ切り替えると確実にリセット・非表示になること
        vm.NewProfileUrl = "https://nopasskey.example.com:8443";
        await vm.ValidateProfileUrlCommand.ExecuteAsync(null);
        vm.ActiveScreenId.Should().Be("SCR-003");
        vm.ServerHasPasskeys.Should().BeFalse();
        vm.ShowPasswordlessPasskeySection.Should().BeFalse();
        vm.CanUsePasswordlessPasskey.Should().BeFalse();
        vm.PasswordlessPasskeyNoticeMessage.Should().BeEmpty();

        // 7) 非対応 OS では hasPasskeys = true でも非表示
        webAuthnSupported = false;
        vm.NewProfileUrl = "https://localhost:8443";
        await vm.ValidateProfileUrlCommand.ExecuteAsync(null);
        vm.ServerHasPasskeys.Should().BeTrue();
        vm.ShowPasswordlessPasskeySection.Should().BeFalse();
        vm.CanUsePasswordlessPasskey.Should().BeFalse();
    }

    /// <summary>
    /// [UT_DESKTOP_AXAML_001_MainWindowAxaml_ValidXmlCompactLogDefaultSizeAndPasskeyBindings] MainWindow.axaml の XML 整形式・CRLF・既定/最小ウィンドウサイズ・コンパクトログ行スタイル・初期パスキーログインバインディングを検証します。
    /// </summary>
    [Fact]
    public void UT_DESKTOP_AXAML_001_MainWindowAxaml_ValidXmlCompactLogDefaultSizeAndPasskeyBindings()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
        {
            dir = dir.Parent;
        }

        string repoRoot = dir?.FullName ?? Directory.GetCurrentDirectory();
        string axamlPath = Path.Combine(repoRoot, "src", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml");
        byte[] raw = File.ReadAllBytes(axamlPath);

        raw.Should().NotBeEmpty();
        raw.Take(3).ToArray().Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF });
        string withoutCrlf = System.Text.Encoding.UTF8.GetString(raw).Replace("\r\n", string.Empty, StringComparison.Ordinal);
        withoutCrlf.Should().NotContain("\n").And.NotContain("\r");

        string axaml = System.Text.Encoding.UTF8.GetString(raw);
        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);

        axaml.Should().Contain("Width=\"1280\"");
        axaml.Should().Contain("Height=\"820\"");
        axaml.Should().Contain("MinWidth=\"960\"");
        axaml.Should().Contain("MinHeight=\"640\"");

        axaml.Should().Contain("ListBox.compact-log-list ListBoxItem");
        axaml.Should().Contain("x:Name=\"DashboardSystemLogListBox\"");
        axaml.Should().Contain("Classes=\"compact-log-list\"");
        axaml.Should().Contain("DockPanel.Dock=\"Right\" Content=\"過去ログ・全ログを確認 →\"");

        axaml.Should().Contain("x:Name=\"PasswordlessPasskeyLoginButton\"");
        axaml.Should().Contain("ShowPasswordlessPasskeySection");
        axaml.Should().Contain("LoginWithPasskeyCommand");
        axaml.Should().Contain("CanStartPasswordlessPasskeyLogin");
        axaml.Should().Contain("PasswordlessPasskeyButtonText");
        axaml.Should().Contain("PasswordlessPasskeyNoticeMessage");
    }

    /// <summary>
    /// [UT_DESKTOP_CERT_AUTORELOAD_001_DesktopManualImportModalAndCheckNow_AndAxamlBindings]
    /// Desktop UI でのファイル監視自動更新設定付き手動インポート・設定モーダル編集・即時チェック（管理画面切替通知含む）および AXAML バインディングを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_CERT_AUTORELOAD_001_DesktopManualImportModalAndCheckNow_AndAxamlBindings()
    {
        Guid certId = Guid.CreateVersion7();
        string? capturedPostBody = null;
        string? capturedPutBody = null;
        bool checkCalled = false;

        var detail = new DesktopCertificateDetail(
            Id: certId,
            Name: "Watched Manual",
            Usage: "ManagementHttps",
            SourceType: "Manual",
            AcmeProvider: null,
            AcmeDirectoryUrl: null,
            AcmeAccountEmail: null,
            Domains: ["ftp.example.com"],
            ChallengeType: null,
            ChallengeConfigJson: null,
            AutoRenewEnabled: false,
            RenewBeforeDays: 30,
            Status: "Active",
            Issuer: "CN=Example",
            Subject: "CN=ftp.example.com",
            Thumbprint: "AABBCC",
            NotBeforeUtc: DateTimeOffset.UtcNow.AddDays(-1),
            NotAfterUtc: DateTimeOffset.UtcNow.AddDays(60),
            RemainingDays: 60,
            IsActive: true,
            IsActiveForFtps: false,
            IsActiveForManagement: true,
            RevokedAtUtc: null,
            RevokeReason: null,
            HasEabCredentials: false,
            PendingDnsChallenges: [],
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            AutoReloadEnabled: true,
            SourceCertFilePath: @"\\srv\share\fullchain.pem",
            SourceKeyFilePath: @"\\srv\share\privkey.pem",
            LastAutoReloadCheckAtUtc: DateTimeOffset.UtcNow,
            LastAutoReloadError: null);

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/certificates/overview" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopCertificatesOverview(null, null, [detail]));
            }

            if (path == "/api/v1/certificates" && req.Method == HttpMethod.Post)
            {
                capturedPostBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.Created, detail);
            }

            if (path == $"/api/v1/certificates/{certId}/auto-reload" && req.Method == HttpMethod.Put)
            {
                capturedPutBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, detail);
            }

            if (path == $"/api/v1/certificates/{certId}/auto-reload/check" && req.Method == HttpMethod.Post)
            {
                checkCalled = true;
                return JsonResponse(HttpStatusCode.OK, new DesktopCertificateAutoReloadCheckResult(
                    Reloaded: true,
                    Skipped: false,
                    ManagementCertSwitched: true,
                    Message: "更新しました。",
                    Certificate: detail));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");

        // 1) ファイル監視有効で手動インポート
        vm.CertName = "Watched Manual";
        vm.ManualCertUsage = "Ftps";
        vm.ManualCertApplyImmediately = false;
        vm.CertPem = "-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----";
        vm.CertPrivateKeyPem = "-----BEGIN PRIVATE KEY-----\nMIIB\n-----END PRIVATE KEY-----";
        vm.ManualCertAutoReloadEnabled = true;
        vm.ManualCertSourceCertPath = @"\\srv\share\fullchain.pem";
        vm.ManualCertSourceKeyPath = @"\\srv\share\privkey.pem";

        await vm.UploadCertificateCommand.ExecuteAsync(null);
        capturedPostBody.Should().Contain("\"autoReloadEnabled\":true").And.Contain("fullchain.pem");
        vm.CertificateRows.Should().ContainSingle();
        MainWindowViewModel.CertificateRowItem row = vm.CertificateRows[0];
        row.IsManualCert.Should().BeTrue();
        row.AutoReloadEnabled.Should().BeTrue();
        row.CanEditAutoReload.Should().BeTrue();
        row.CanCheckAutoReloadNow.Should().BeTrue();

        // 2) 自動更新設定モーダル編集
        vm.OpenAutoReloadModalCommand.Execute(row);
        vm.IsCertAutoReloadModalOpen.Should().BeTrue();
        vm.AutoReloadEditCertPath = @"\\srv\share\new-fullchain.pem";
        await vm.SaveAutoReloadModalCommand.ExecuteAsync(null);
        vm.IsCertAutoReloadModalOpen.Should().BeFalse();
        capturedPutBody.Should().Contain("new-fullchain.pem");

        // 3) 今すぐファイルを確認（管理画面証明書切替バナー反応含む）
        await vm.CheckCertificateAutoReloadNowRowCommand.ExecuteAsync(row);
        checkCalled.Should().BeTrue();
        vm.IsManagementTlsCertSwitched.Should().BeTrue();

        // 4) AXAML 整合確認
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
        {
            dir = dir.Parent;
        }
        string axamlPath = Path.Combine(dir?.FullName ?? Directory.GetCurrentDirectory(), "src", "JinraiFTPD.Desktop", "Views", "MainWindow.axaml");
        string axaml = File.ReadAllText(axamlPath);
        axaml.TrimEnd().Should().EndWith("</Window>");
        _ = System.Xml.Linq.XDocument.Parse(axaml);
        axaml.Should().Contain("ManualCertAutoReloadEnabled");
        axaml.Should().Contain("IsCertAutoReloadModalOpen");
        axaml.Should().Contain("OpenAutoReloadModalCommand");
        axaml.Should().Contain("CheckCertificateAutoReloadNowRowCommand");
        axaml.Should().Contain("SaveAutoReloadModalCommand");
    }

    /// <summary>
    /// [UT_DESKTOP_SMB_001_SmbSharesCrud_BlankPasswordPreserve_TestConnectDisconnect_InlineDelete_And_Rbac]
    /// Desktop ViewModel の SMB/UNC ネットワーク共有一覧読込・新規登録・編集時パスワード空欄維持・
    /// 接続テスト・接続／切断・インライン確認削除・RBAC 閲覧専用制御を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_SMB_001_SmbSharesCrud_BlankPasswordPreserve_TestConnectDisconnect_InlineDelete_And_Rbac()
    {
        var shareId = Guid.NewGuid();
        string? capturedPostBody = null;
        string? capturedPutBody = null;
        string? capturedTestBody = null;
        bool connectCalled = false;
        bool disconnectCalled = false;
        bool deleteCalled = false;
        var currentShare = new DesktopSmbShare(
            Id: shareId,
            DisplayName: "NAS Share",
            UncPath: @"\\192.168.1.10\share",
            Username: @"DOMAIN\ftpuser",
            HasPassword: true,
            Enabled: true,
            AutoConnectOnStartup: true,
            IsConnected: false,
            LastConnectedAt: null,
            LastError: null,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            IsPlatformSupported: true);

        using var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/storage/smb-shares" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[] { currentShare });
            }

            if (path == "/api/v1/storage/smb-shares/test" && req.Method == HttpMethod.Post)
            {
                capturedTestBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopSmbShareActionResponse(true, "接続テストに成功しました。", null, null));
            }

            if (path == "/api/v1/storage/smb-shares" && req.Method == HttpMethod.Post)
            {
                capturedPostBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.Created, currentShare);
            }

            if (path == $"/api/v1/storage/smb-shares/{shareId:D}" && req.Method == HttpMethod.Put)
            {
                capturedPutBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, currentShare);
            }

            if (path == $"/api/v1/storage/smb-shares/{shareId:D}/connect" && req.Method == HttpMethod.Post)
            {
                connectCalled = true;
                currentShare = currentShare with { IsConnected = true, LastConnectedAt = DateTimeOffset.UtcNow, LastError = null };
                return JsonResponse(HttpStatusCode.OK, new DesktopSmbShareActionResponse(true, "接続しました。", null, currentShare));
            }

            if (path == $"/api/v1/storage/smb-shares/{shareId:D}/disconnect" && req.Method == HttpMethod.Post)
            {
                disconnectCalled = true;
                currentShare = currentShare with { IsConnected = false };
                return JsonResponse(HttpStatusCode.OK, new DesktopSmbShareActionResponse(true, "切断しました。", null, currentShare));
            }

            if (path == $"/api/v1/storage/smb-shares/{shareId:D}" && req.Method == HttpMethod.Delete)
            {
                deleteCalled = true;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));

        // 1) 非 SuperAdmin は閲覧専用
        vm.ApplyAuthenticatedSession("op", "Operator");
        vm.CanEditSmbShares.Should().BeFalse();
        vm.ShowSmbSharesReadOnlyNotice.Should().BeTrue();

        // 2) SuperAdmin 切替 & 一覧読込
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");
        vm.CanEditSmbShares.Should().BeTrue();
        vm.ShowSmbSharesReadOnlyNotice.Should().BeFalse();
        await vm.LoadSmbSharesCommand.ExecuteAsync(null);
        vm.SmbShareRows.Should().ContainSingle();
        vm.SmbShareRows[0].StatusBadgeText.Should().Be("未接続");
        vm.SmbShareRows[0].CredentialBadgeText.Should().Be("パスワード登録済み");

        // 3) 接続テスト
        vm.SmbUncPathInput = @"\\192.168.1.10\share";
        vm.SmbUsernameInput = @"DOMAIN\ftpuser";
        vm.SmbPasswordInput = "secret123";
        await vm.TestSmbShareConnectionCommand.ExecuteAsync(null);
        capturedTestBody.Should().Contain(@"\\\\192.168.1.10\\share");
        vm.HasSmbTestResult.Should().BeTrue();
        vm.SmbTestResultMessage.Should().Contain("接続テストに成功しました");

        // 4) 新規登録
        vm.SmbDisplayNameInput = "NAS Share";
        await vm.SaveSmbShareCommand.ExecuteAsync(null);
        capturedPostBody.Should().Contain("NAS Share").And.Contain("secret123");

        // 5) 編集時にパスワード空欄で既存維持 (password: null, clearPassword: false)
        vm.EditSmbShareRowCommand.Execute(vm.SmbShareRows[0]);
        vm.IsSmbEditingMode.Should().BeTrue();
        vm.SmbPasswordHint.Should().Contain("空欄のまま保存すると既存パスワードを維持します");
        vm.SmbPasswordInput.Should().BeEmpty();
        vm.SmbDisplayNameInput = "NAS Share Updated";
        await vm.SaveSmbShareCommand.ExecuteAsync(null);
        capturedPutBody.Should().Contain("\"password\":null").And.Contain("\"clearPassword\":false");

        // 6) 接続 / 切断
        await vm.ConnectSmbShareRowCommand.ExecuteAsync(vm.SmbShareRows[0]);
        connectCalled.Should().BeTrue();
        vm.SmbShareRows[0].IsConnected.Should().BeTrue();
        vm.SmbShareRows[0].StatusBadgeText.Should().Be("接続済み");
        vm.SmbShareRows[0].ConnectButtonText.Should().Be("再接続");

        await vm.DisconnectSmbShareRowCommand.ExecuteAsync(vm.SmbShareRows[0]);
        disconnectCalled.Should().BeTrue();
        vm.SmbShareRows[0].IsConnected.Should().BeFalse();

        // 7) インライン確認付き削除
        vm.RequestDeleteSmbShareRowCommand.Execute(vm.SmbShareRows[0]);
        vm.HasPendingDeleteSmbShare.Should().BeTrue();
        vm.CancelDeleteSmbShareRowCommand.Execute(null);
        vm.HasPendingDeleteSmbShare.Should().BeFalse();

        vm.RequestDeleteSmbShareRowCommand.Execute(vm.SmbShareRows[0]);
        await vm.ConfirmDeleteSmbShareRowCommand.ExecuteAsync(null);
        deleteCalled.Should().BeTrue();
        vm.HasPendingDeleteSmbShare.Should().BeFalse();
    }

    /// <summary>
    /// [UT_DESKTOP_SMB_002_FolderBrowser_NetworkDrive_SmbShareRoot_And_DirectUncNavigation]
    /// VFS フォルダブラウザーでのネットワークドライブ（UNC ラベル付き）・登録済み SMB 共有ルート表示と
    /// UNC パスの先頭 <c>\\</c> を保持した直接遷移を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_SMB_002_FolderBrowser_NetworkDrive_SmbShareRoot_And_DirectUncNavigation()
    {
        string? lastRequestedPath = null;
        using var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/system/filesystem/browse" && req.Method == HttpMethod.Get)
            {
                var query = System.Web.HttpUtility.ParseQueryString(req.RequestUri.Query);
                lastRequestedPath = query["path"];
                if (string.IsNullOrEmpty(lastRequestedPath))
                {
                    return JsonResponse(HttpStatusCode.OK, new DesktopFilesystemBrowseResponse(
                        CurrentPath: null,
                        ParentPath: null,
                        Entries:
                        [
                            new DesktopFilesystemEntry("C:\\", @"C:\", "Drive", "C:\\ (System)"),
                            new DesktopFilesystemEntry("Z:\\", @"Z:\", "Drive", @"Z:\ (\\nas01\data)"),
                            new DesktopFilesystemEntry("NAS Share", @"\\192.168.1.10\share", "NetworkShare", @"NAS Share (\\192.168.1.10\share) [接続済み]"),
                        ]));
                }

                return JsonResponse(HttpStatusCode.OK, new DesktopFilesystemBrowseResponse(
                    CurrentPath: lastRequestedPath,
                    ParentPath: @"\\192.168.1.10\share",
                    Entries:
                    [
                        new DesktopFilesystemEntry("ftp-root", lastRequestedPath + @"\ftp-root", "Directory", "ftp-root"),
                    ]));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));

        await vm.OpenFolderBrowserCommand.ExecuteAsync("VfsEditor");
        vm.FolderBrowserEntries.Should().HaveCount(3);
        vm.FolderBrowserEntries[0].IconText.Should().Be("[Drive]");
        vm.FolderBrowserEntries[1].IconText.Should().Be("[Net]");
        vm.FolderBrowserEntries[2].IconText.Should().Be("[SMB]");
        vm.FolderBrowserEntries[2].SecondaryPathText.Should().Be(@"\\192.168.1.10\share");

        // 直接 UNC パス移動（先頭の \\ が維持されること）
        vm.FolderBrowserDirectPathInput = @"\\192.168.1.10\share\sub";
        await vm.NavigateFolderBrowserDirectPathCommand.ExecuteAsync(null);
        lastRequestedPath.Should().Be(@"\\192.168.1.10\share\sub");
        vm.FolderBrowserCurrentPath.Should().Be(@"\\192.168.1.10\share\sub");
        vm.FolderBrowserSelectedPath.Should().Be(@"\\192.168.1.10\share\sub");

        // 確定すると先頭 \\ を保ったまま物理パスへ追加されること
        vm.ConfirmFolderBrowserCommand.Execute(null);
        vm.VfsPhysicalPathsText.Should().Be(@"\\192.168.1.10\share\sub");
    }

    /// <summary>
    /// [UT_DESKTOP_SMB_CRED_001_CredentialProfileCrudBlankPasswordReferencedDeleteAndRbac]
    /// Desktop ViewModel の SMB 資格情報プロファイル CRUD、編集時パスワード空欄維持、
    /// インライン確認削除、409 参照中削除拒否メッセージ表示、および非最高管理者の閲覧専用制御を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_SMB_CRED_001_CredentialProfileCrudBlankPasswordReferencedDeleteAndRbac()
    {
        var profileId = Guid.NewGuid();
        string? capturedPostBody = null;
        string? capturedPutBody = null;
        bool rejectDeleteWith409 = true;
        bool deleteSucceeded = false;

        var profile = new DesktopSmbCredentialProfile(
            Id: profileId,
            Name: "B-SAMBA",
            Username: @"WORKGROUP\smbuser",
            HasPassword: true,
            Memo: "本社ファイルサーバー",
            ReferencedShareCount: 1,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow);

        using var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/storage/smb-credentials" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[] { profile });
            }

            if (path == "/api/v1/storage/smb-shares" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, Array.Empty<DesktopSmbShare>());
            }

            if (path == "/api/v1/storage/smb-credentials" && req.Method == HttpMethod.Post)
            {
                capturedPostBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.Created, profile);
            }

            if (path == $"/api/v1/storage/smb-credentials/{profileId:D}" && req.Method == HttpMethod.Put)
            {
                capturedPutBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, profile);
            }

            if (path == $"/api/v1/storage/smb-credentials/{profileId:D}" && req.Method == HttpMethod.Delete)
            {
                if (rejectDeleteWith409)
                {
                    return JsonResponse(HttpStatusCode.Conflict, new { error = "ネットワーク共有「DATA共有」から参照されているため削除できません。" });
                }

                deleteSucceeded = true;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));

        // 1) Operator は閲覧専用
        vm.ApplyAuthenticatedSession("op", "Operator");
        vm.CanEditSmbCredentials.Should().BeFalse();
        vm.ShowSmbCredentialsReadOnlyNotice.Should().BeTrue();

        // 2) SuperAdmin 切替 & 一覧読込
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");
        vm.CanEditSmbCredentials.Should().BeTrue();
        vm.ShowSmbCredentialsReadOnlyNotice.Should().BeFalse();
        await vm.LoadSmbCredentialProfilesCommand.ExecuteAsync(null);
        vm.SmbCredentialProfileRows.Should().ContainSingle();
        vm.SmbCredentialProfileRows[0].PasswordBadgeText.Should().Be("登録済み");
        vm.SmbCredentialProfileRows[0].ReferencedCountDisplay.Should().Be("1 件");
        vm.SmbCredentialProfileOptions.Should().HaveCount(2);

        // 3) 新規登録
        vm.SmbCredNameInput = "B-SAMBA";
        vm.SmbCredUsernameInput = @"WORKGROUP\smbuser";
        vm.SmbCredPasswordInput = "p@ssword!";
        vm.SmbCredMemoInput = "本社ファイルサーバー";
        await vm.SaveSmbCredentialProfileCommand.ExecuteAsync(null);
        capturedPostBody.Should().Contain("B-SAMBA").And.Contain("p@ssword!");

        // 4) 編集時パスワード空欄維持
        vm.EditSmbCredentialProfileRowCommand.Execute(vm.SmbCredentialProfileRows[0]);
        vm.IsSmbCredEditingMode.Should().BeTrue();
        vm.SmbCredPasswordInput.Should().BeEmpty();
        vm.SmbCredMemoInput = "更新後メモ";
        await vm.SaveSmbCredentialProfileCommand.ExecuteAsync(null);
        capturedPutBody.Should().Contain("\"password\":null").And.Contain("\"clearPassword\":false");

        // 5) 参照中 409 エラー表示
        vm.RequestDeleteSmbCredentialProfileRowCommand.Execute(vm.SmbCredentialProfileRows[0]);
        vm.HasPendingDeleteSmbCred.Should().BeTrue();
        await vm.ConfirmDeleteSmbCredentialProfileRowCommand.ExecuteAsync(null);
        vm.HasSmbCredError.Should().BeTrue();
        vm.SmbCredErrorMessage.Should().Contain("DATA共有");

        // 6) 参照解除後に削除成功
        rejectDeleteWith409 = false;
        vm.RequestDeleteSmbCredentialProfileRowCommand.Execute(vm.SmbCredentialProfileRows[0]);
        await vm.ConfirmDeleteSmbCredentialProfileRowCommand.ExecuteAsync(null);
        deleteSucceeded.Should().BeTrue();
        vm.HasPendingDeleteSmbCred.Should().BeFalse();
    }

    /// <summary>
    /// [UT_DESKTOP_SMB_SHARE_002_ThreeModeAuthVirtualDriveLetterAndProfileConnectionTest]
    /// ネットワーク共有の 3 モード認証切替、仮想ドライブレター（E:）保存・編集復元、
    /// および資格情報プロファイル指定での接続テストを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_SMB_SHARE_002_ThreeModeAuthVirtualDriveLetterAndProfileConnectionTest()
    {
        var profileId = Guid.NewGuid();
        var shareId = Guid.NewGuid();
        string? capturedTestBody = null;
        string? capturedPostBody = null;

        var profile = new DesktopSmbCredentialProfile(
            profileId, "B-SAMBA", @"WORKGROUP\smbuser", true, null, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        var share = new DesktopSmbShare(
            Id: shareId,
            DisplayName: "DATA共有",
            UncPath: @"\\b-samba\data",
            Username: null,
            HasPassword: false,
            Enabled: true,
            AutoConnectOnStartup: true,
            IsConnected: true,
            LastConnectedAt: DateTimeOffset.UtcNow,
            LastError: null,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UpdatedAtUtc: DateTimeOffset.UtcNow,
            IsPlatformSupported: true,
            CredentialProfileId: profileId,
            CredentialProfileName: "B-SAMBA",
            VirtualDriveLetter: "E:");

        using var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (path == "/api/v1/storage/smb-credentials" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[] { profile });
            }

            if (path == "/api/v1/storage/smb-shares" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[] { share });
            }

            if (path == "/api/v1/storage/smb-shares/test" && req.Method == HttpMethod.Post)
            {
                capturedTestBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.OK, new DesktopSmbShareActionResponse(true, "接続テストに成功しました。", null, null));
            }

            if (path == "/api/v1/storage/smb-shares" && req.Method == HttpMethod.Post)
            {
                capturedPostBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                return JsonResponse(HttpStatusCode.Created, share);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");

        await vm.LoadSmbCredentialProfilesCommand.ExecuteAsync(null);
        await vm.LoadSmbSharesCommand.ExecuteAsync(null);
        vm.SmbShareRows.Should().ContainSingle();
        vm.SmbShareRows[0].VirtualDriveDisplay.Should().Be("E:");
        vm.SmbShareRows[0].AuthSummaryDisplay.Should().Contain("B-SAMBA");

        // プロファイル選択 & 仮想ドライブ E: で接続テスト & 登録
        vm.IsSmbAuthModeProfile = true;
        vm.SelectedSmbCredentialProfileOption = vm.SmbCredentialProfileOptions.First(x => x.Id == profileId);
        vm.SelectedSmbVirtualDriveLetter = "E:";
        vm.SmbDisplayNameInput = "DATA共有";
        vm.SmbUncPathInput = @"\\b-samba\data";

        await vm.TestSmbShareConnectionCommand.ExecuteAsync(null);
        capturedTestBody.Should().Contain(profileId.ToString("D"));

        await vm.SaveSmbShareCommand.ExecuteAsync(null);
        capturedPostBody.Should().Contain(profileId.ToString("D")).And.Contain("\"virtualDriveLetter\":\"E:\"");

        // 既存プロファイル共有の編集復元
        vm.EditSmbShareRowCommand.Execute(vm.SmbShareRows[0]);
        vm.IsSmbAuthModeProfile.Should().BeTrue();
        vm.SelectedSmbVirtualDriveLetter.Should().Be("E:");
        vm.SelectedSmbCredentialProfileOption!.Id.Should().Be(profileId);
    }

    /// <summary>
    /// [UT_DESKTOP_CERT_FILE_BROWSER_001_BrowseCertAndKeyPreserveVirtualDriveCancelAndError]
    /// TLS 証明書用サーバーファイル選択モーダルが <c>kind=cert</c>/<c>kind=key</c> を正しく送り、
    /// 仮想ドライブ表記（<c>E:\certs\fullchain.pem</c>）を保持反映すること、キャンセル時に既存値を維持すること、
    /// および 403 等のエラー時にモーダル内エラー表示を行うことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_CERT_FILE_BROWSER_001_BrowseCertAndKeyPreserveVirtualDriveCancelAndError()
    {
        var requestedUrls = new List<string>();
        bool returnForbidden = false;

        using var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/certificates/browse-files" && req.Method == HttpMethod.Get)
            {
                requestedUrls.Add(req.RequestUri.Query);
                if (returnForbidden)
                {
                    return JsonResponse(HttpStatusCode.Forbidden, new { error = "最高管理者権限が必要です。" });
                }

                var query = System.Web.HttpUtility.ParseQueryString(req.RequestUri.Query);
                string? p = query["path"];
                string kind = query["kind"] ?? "cert";
                if (string.IsNullOrEmpty(p))
                {
                    return JsonResponse(HttpStatusCode.OK, new DesktopCertificateFileBrowseResponse(
                        CurrentPath: null,
                        ParentPath: null,
                        FilterKind: kind,
                        AllowedExtensions: kind == "key" ? [".key", ".pem"] : [".pem", ".crt", ".cer"],
                        Entries:
                        [
                            new DesktopCertificateFileBrowseEntry("E:\\", @"E:\", "NetworkShare", @"E:\ (\\b-samba\certs) [接続済み]", null, null),
                        ]));
                }

                if (string.Equals(p, @"E:\", StringComparison.OrdinalIgnoreCase))
                {
                    return JsonResponse(HttpStatusCode.OK, new DesktopCertificateFileBrowseResponse(
                        CurrentPath: @"E:\",
                        ParentPath: null,
                        FilterKind: kind,
                        AllowedExtensions: kind == "key" ? [".key", ".pem"] : [".pem", ".crt", ".cer"],
                        Entries:
                        [
                            new DesktopCertificateFileBrowseEntry("certs", @"E:\certs", "Directory", "certs", null, null),
                        ]));
                }

                string fileName = kind == "key" ? "privkey.pem" : "fullchain.pem";
                return JsonResponse(HttpStatusCode.OK, new DesktopCertificateFileBrowseResponse(
                    CurrentPath: p,
                    ParentPath: @"E:\",
                    FilterKind: kind,
                    AllowedExtensions: kind == "key" ? [".key", ".pem"] : [".pem", ".crt", ".cer"],
                    Entries:
                    [
                        new DesktopCertificateFileBrowseEntry(fileName, $@"{p}\{fileName}", "File", fileName, 2048, DateTimeOffset.UtcNow),
                    ]));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http));
        vm.ApplyAuthenticatedSession("super", "SuperAdmin");

        // 1) ManualCert: kind=cert で仮想ドライブ -> certs -> fullchain.pem 選択
        await vm.OpenCertFileBrowserCommand.ExecuteAsync("ManualCert");
        vm.IsCertFileBrowserOpen.Should().BeTrue();
        vm.CertFileBrowserKind.Should().Be("cert");
        vm.CertFileBrowserEntries.Should().ContainSingle();
        vm.CertFileBrowserEntries[0].IconText.Should().Be("[仮想]");

        await vm.OpenCertFileBrowserEntryCommand.ExecuteAsync(vm.CertFileBrowserEntries[0]);
        vm.CertFileBrowserCurrentPath.Should().Be(@"E:\");

        await vm.OpenCertFileBrowserEntryCommand.ExecuteAsync(vm.CertFileBrowserEntries[0]);
        vm.CertFileBrowserCurrentPath.Should().Be(@"E:\certs");
        vm.CertFileBrowserEntries.Should().ContainSingle();
        vm.CertFileBrowserEntries[0].IsFile.Should().BeTrue();

        vm.CertFileBrowserSelectedEntry = vm.CertFileBrowserEntries[0];
        vm.CanConfirmCertFileBrowser.Should().BeTrue();
        vm.ConfirmCertFileBrowserCommand.Execute(null);
        vm.IsCertFileBrowserOpen.Should().BeFalse();
        vm.ManualCertSourceCertPath.Should().Be(@"E:\certs\fullchain.pem");

        // 2) AutoReloadKey: kind=key 要求＆キャンセル時に既存値維持
        vm.AutoReloadEditKeyPath = @"E:\existing\privkey.pem";
        await vm.OpenCertFileBrowserCommand.ExecuteAsync("AutoReloadKey");
        vm.CertFileBrowserKind.Should().Be("key");
        requestedUrls.Should().Contain(q => q.Contains("kind=key", StringComparison.Ordinal));
        vm.CancelCertFileBrowserCommand.Execute(null);
        vm.IsCertFileBrowserOpen.Should().BeFalse();
        vm.AutoReloadEditKeyPath.Should().Be(@"E:\existing\privkey.pem");

        // 3) 403 エラー時にモーダル内エラー表示
        returnForbidden = true;
        await vm.OpenCertFileBrowserCommand.ExecuteAsync("ManualKey");
        vm.HasCertFileBrowserError.Should().BeTrue();
        vm.CertFileBrowserErrorMessage.Should().Contain("最高管理者権限");
    }

    /// <summary>
    /// [UT_DESKTOP_CERT_ACTIONS_001_DuplicateOverwriteAndFallbackSelfSigned_InlineConfirmFlow]
    /// 手動インポート 409 重複検知時のインライン確認→キャンセル／上書き更新（管理画面切替バナー含む）および
    /// FTPS / 管理画面カードそれぞれの「既定の自己署名証明書に戻す」インライン確認→実行・ボタン表示切替を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_CERT_ACTIONS_001_DuplicateOverwriteAndFallbackSelfSigned_InlineConfirmFlow()
    {
        Guid existingId = Guid.NewGuid();
        bool ftpsIsFallback = false;
        bool mgmtIsFallback = false;
        bool overwriteSeen = false;
        var fallbackTargets = new List<string>();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        DesktopCertificatesOverview BuildOverview() => new(
            ActiveFtps: new DesktopActiveCertificateCard(
                ftpsIsFallback ? null : existingId,
                ftpsIsFallback ? "システム既定自己署名証明書" : "Custom FTPS",
                "Ftps",
                ftpsIsFallback ? "SelfSignedDefault" : "Manual",
                "CN=ftps.example.com",
                "CN=Test CA",
                ["ftps.example.com"],
                now.AddDays(-1),
                now.AddDays(90),
                90,
                "Active",
                "AA",
                ftpsIsFallback),
            ActiveManagement: new DesktopActiveCertificateCard(
                mgmtIsFallback ? null : existingId,
                mgmtIsFallback ? "システム既定自己署名証明書" : "Custom Mgmt",
                "ManagementHttps",
                mgmtIsFallback ? "SelfSignedDefault" : "Manual",
                "CN=mgmt.example.com",
                "CN=Test CA",
                ["mgmt.example.com"],
                now.AddDays(-1),
                now.AddDays(90),
                90,
                "Active",
                "BB",
                mgmtIsFallback),
            Items: []);

        var handler = new StubHttpHandler(req =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                return JsonResponse(HttpStatusCode.OK, BuildOverview());
            }
            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/wizard-draft")
            {
                return JsonResponse(HttpStatusCode.OK, new { hasDraft = false, currentStep = 1 });
            }
            if (req.Method == HttpMethod.Post && path == "/api/v1/certificates")
            {
                string body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                if (!body.Contains("\"overwriteExisting\":true", StringComparison.Ordinal))
                {
                    return JsonResponse(HttpStatusCode.Conflict, new DesktopCertificateDuplicateConflict(
                        Code: "DUPLICATE_CERTIFICATE",
                        Message: "同じ証明書 (サムプリント一致) がすでに登録されています。既存の証明書を上書き更新しますか？",
                        Error: "同じ証明書 (サムプリント一致) がすでに登録されています。既存の証明書を上書き更新しますか？",
                        ExistingCertificateId: existingId,
                        ExistingCertificateName: "Existing Both Cert",
                        ExistingUsage: "Both",
                        IsActiveForFtps: true,
                        IsActiveForManagement: true,
                        ExistingChainCount: 1,
                        IncomingChainCount: 3));
                }

                overwriteSeen = true;
                return JsonResponse(HttpStatusCode.OK, new
                {
                    id = existingId,
                    name = "Expanded Cert",
                    overwritten = true,
                    reappliedFtps = true,
                    reappliedManagement = true,
                    managementCertSwitched = true,
                    message = "既存の証明書 'Expanded Cert' を上書き更新し、適用先へ即時再反映しました。",
                });
            }
            if (req.Method == HttpMethod.Post && path == "/api/v1/certificates/fallback-self-signed")
            {
                string body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                string target = doc.RootElement.GetProperty("target").GetString()!;
                fallbackTargets.Add(target);
                if (target == "Ftps") ftpsIsFallback = true;
                if (target == "ManagementHttps") mgmtIsFallback = true;
                return JsonResponse(HttpStatusCode.OK, new DesktopCertificateFallbackResult(
                    Target: target,
                    AppliedFtps: target == "Ftps",
                    AppliedManagement: target == "ManagementHttps",
                    ManagementCertSwitched: target == "ManagementHttps",
                    Message: $"{target} をシステム既定自己署名証明書へ戻しました。"));
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://localhost:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            DashboardAutoRefresh = false,
            CurrentRole = "SuperAdmin",
            IsAuthenticated = true,
            IsServerConnected = true,
            CertReloadFeedbackDuration = TimeSpan.Zero,
        };

        await vm.LoadCertificatesAsync();
        vm.CanFallbackFtpsToDefaultSelfSigned.Should().BeTrue();
        vm.CanFallbackMgmtToDefaultSelfSigned.Should().BeTrue();

        // 1) 重複 409 -> インライン確認パネル表示 -> キャンセル
        vm.CertName = "Expanded Cert";
        vm.ManualCertUsage = "Both";
        vm.CertPem = "-----BEGIN CERTIFICATE-----\nDUMMY\n-----END CERTIFICATE-----";
        vm.CertPrivateKeyPem = "-----BEGIN PRIVATE KEY-----\nDUMMY\n-----END PRIVATE KEY-----";
        await vm.UploadCertificateCommand.ExecuteAsync(null);
        vm.IsManualCertDuplicateConfirmOpen.Should().BeTrue();
        vm.ManualCertDuplicateDetails.Should().Contain("1 枚 → 3 枚");
        vm.ManualCertDuplicateDetails.Should().Contain("Existing Both Cert");
        vm.CancelOverwriteDuplicateCertificateCommand.Execute(null);
        vm.IsManualCertDuplicateConfirmOpen.Should().BeFalse();
        overwriteSeen.Should().BeFalse();

        // 2) 重複 409 -> 上書き更新実行 -> 管理画面切替バナー表示
        await vm.UploadCertificateCommand.ExecuteAsync(null);
        vm.IsManualCertDuplicateConfirmOpen.Should().BeTrue();
        await vm.ConfirmOverwriteDuplicateCertificateCommand.ExecuteAsync(null);
        overwriteSeen.Should().BeTrue();
        vm.IsManualCertDuplicateConfirmOpen.Should().BeFalse();
        vm.IsManagementTlsCertSwitched.Should().BeTrue();

        // 3) FTPS 既定自己署名証明書に戻す -> 確認 -> 実行 -> FTPS ボタンのみ非表示化
        vm.OpenFtpsFallbackConfirmCommand.Execute(null);
        vm.IsFtpsFallbackConfirmOpen.Should().BeTrue();
        vm.CancelFtpsFallbackConfirmCommand.Execute(null);
        vm.IsFtpsFallbackConfirmOpen.Should().BeFalse();
        fallbackTargets.Should().BeEmpty();

        vm.OpenFtpsFallbackConfirmCommand.Execute(null);
        await vm.ConfirmFtpsFallbackToSelfSignedCommand.ExecuteAsync(null);
        fallbackTargets.Should().Equal("Ftps");
        vm.CanFallbackFtpsToDefaultSelfSigned.Should().BeFalse();
        vm.CanFallbackMgmtToDefaultSelfSigned.Should().BeTrue();

        // 4) 管理画面既定自己署名証明書に戻す -> 確認 -> 実行 -> 管理画面ボタンも非表示化＆切替通知
        vm.OpenMgmtFallbackConfirmCommand.Execute(null);
        vm.IsMgmtFallbackConfirmOpen.Should().BeTrue();
        await vm.ConfirmMgmtFallbackToSelfSignedCommand.ExecuteAsync(null);
        fallbackTargets.Should().Equal("Ftps", "ManagementHttps");
        vm.CanFallbackMgmtToDefaultSelfSigned.Should().BeFalse();
        vm.IsManagementTlsCertSwitched.Should().BeTrue();
    }

    private static HttpResponseMessage JsonResponse<T>(HttpStatusCode code, T payload) =>
        new(code) { Content = JsonContent.Create(payload) };

    /// <summary>
    /// HTTP リクエストに対して固定の応答デリゲートを実行するテスト用ハンドラです。
    /// </summary>
    /// <param name="responder">リクエストからレスポンスを生成するデリゲート。</param>
    /// <remarks>
    /// 注意点：ネットワーク接続を行わず同期的に <see cref="HttpResponseMessage"/> を返却します。
    /// </remarks>
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        /// <summary>
        /// [SendAsync] リクエストを受け取り、登録された応答デリゲートを実行して結果を返却します。
        /// </summary>
        /// <param name="request">送信対象の HTTP リクエストメッセージ。</param>
        /// <param name="cancellationToken">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>デリゲートが生成した HTTP レスポンスメッセージを含むタスク。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}

