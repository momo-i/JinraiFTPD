// ============================================================================
// ファイル名 : AcmeVerificationProgressTests.cs
// 機能概要   : ACME バックグラウンド検証進捗サービス（180 秒上限・状態遷移・重複防止・クリア/キャンセル）と Desktop 遷移復帰・クリアを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-15
// ============================================================================

using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Desktop.Models;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [AcmeVerificationProgressTests] ACME 検証進捗ストアおよび Desktop ViewModel のリアルタイム進捗・遷移耐性・クリア動作を検証します。
/// </summary>
public sealed class AcmeVerificationProgressTests
{
    /// <summary>
    /// [UT_ACME_PROG_001_ProgressStore_RunningToSucceeded_PreventsDuplicatesAndClears]
    /// 規定タイムアウト 180 秒設定、Running → Succeeded 状態遷移、重複開始抑止（AlreadyRunning=true）、およびクリア動作を検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_001_ProgressStore_RunningToSucceeded_PreventsDuplicatesAndClears()
    {
        AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds.Should().Be(180);

        var svc = new AcmeVerificationProgressService();
        svc.GetProgress().HasProgress.Should().BeFalse();

        var releaseWork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int executionCount = 0;

        (bool started1, AcmeVerificationProgressResponse prog1) = svc.StartOrAttachJob(
            "Dns01Complete",
            Guid.CreateVersion7(),
            "ftp.example.com",
            "_acme-challenge.ftp.example.com",
            "txt-val-1",
            AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
            async (reporter, ct) =>
            {
                Interlocked.Increment(ref executionCount);
                reporter.AppendLog("[12:00:01Z] CA へチャレンジ検証通知を送信");
                reporter.ReportAttempt(1, "ftp.example.com", "pending");
                await releaseWork.Task.WaitAsync(ct);
                reporter.ReportAttempt(2, "ftp.example.com", "valid");
                return new AcmeBackgroundJobResult(true, "DNS-01 検証に成功し、証明書を発行しました。");
            });

        started1.Should().BeTrue();
        prog1.HasProgress.Should().BeTrue();
        prog1.Status.Should().Be("Running");
        prog1.TimeoutSeconds.Should().Be(180);
        prog1.AlreadyRunning.Should().BeFalse();

        // 少し待って試行回数とログの反映および重複開始抑止を確認
        await WaitUntilAsync(() => svc.GetProgress().CurrentAttempt >= 1);

        (bool started2, AcmeVerificationProgressResponse prog2) = svc.StartOrAttachJob(
            "Dns01Complete",
            Guid.CreateVersion7(),
            "other.example.com",
            null,
            null,
            180,
            (_, _) =>
            {
                Interlocked.Increment(ref executionCount);
                return Task.FromResult(new AcmeBackgroundJobResult(true, "duplicate"));
            });

        started2.Should().BeFalse();
        prog2.AlreadyRunning.Should().BeTrue();
        prog2.JobId.Should().Be(prog1.JobId);
        executionCount.Should().Be(1);

        releaseWork.SetResult();
        await WaitUntilAsync(() => svc.GetProgress().Status == "Succeeded");

        AcmeVerificationProgressResponse completed = svc.GetProgress();
        completed.Status.Should().Be("Succeeded");
        completed.CurrentAttempt.Should().Be(2);
        completed.LastAcmeStatus.Should().Be("valid");
        completed.SummaryMessage.Should().Contain("発行しました");
        completed.DiagnosticLogs.Should().Contain(l => l.Contains("CA へチャレンジ検証通知を送信"));

        svc.ClearAndCancelIfRunning().Should().BeTrue();
        svc.GetProgress().HasProgress.Should().BeFalse();
        svc.ClearAndCancelIfRunning().Should().BeFalse();
    }

    /// <summary>
    /// [UT_ACME_PROG_002_ProgressStore_FailureDetailsAndCancelWhileRunning]
    /// 失敗時のエラー詳細保持、および Running 中のクリア呼び出しで CancellationToken が発火し旧ジョブの遅延書込を無効化することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_002_ProgressStore_FailureDetailsAndCancelWhileRunning()
    {
        var svc = new AcmeVerificationProgressService();

        (bool startedFail, _) = svc.StartOrAttachJob(
            "Dns01Complete",
            Guid.CreateVersion7(),
            "fail.example.com",
            "_acme-challenge.fail.example.com",
            "txt-fail",
            180,
            (reporter, _) =>
            {
                reporter.ReportAttempt(3, "fail.example.com", "invalid");
                return Task.FromResult(new AcmeBackgroundJobResult(
                    false,
                    "ACME サーバーによる DNS-01 検証に失敗しました。",
                    new AcmeOperationErrorResponse(
                        Message: "ACME サーバーによる DNS-01 検証に失敗しました。",
                        Error: "ACME サーバーによる DNS-01 検証に失敗しました。",
                        AcmeErrorType: "urn:ietf:params:acme:error:dns",
                        AcmeErrorDetail: "No TXT record found",
                        AcmeStatus: "invalid",
                        TargetDomain: "fail.example.com",
                        ExpectedTxtRecordName: "_acme-challenge.fail.example.com",
                        ExpectedTxtValue: "txt-fail",
                        DiagnosticLogs: ["[12:00:05Z] Authorization ポーリング試行 #3: status=invalid"])));
            });

        startedFail.Should().BeTrue();
        await WaitUntilAsync(() => svc.GetProgress().Status == "Failed");

        AcmeVerificationProgressResponse failed = svc.GetProgress();
        failed.Status.Should().Be("Failed");
        failed.ErrorSummary.Should().Contain("DNS-01 検証に失敗しました");
        failed.AcmeErrorType.Should().Be("urn:ietf:params:acme:error:dns");
        failed.AcmeErrorDetail.Should().Be("No TXT record found");
        failed.DiagnosticLogs.Should().Contain(l => l.Contains("ポーリング試行 #3"));

        svc.ClearAndCancelIfRunning().Should().BeTrue();

        // 2) Running 中キャンセル検証
        var cancelledObserved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        (bool startedCancelJob, _) = svc.StartOrAttachJob(
            "AcmeOrder",
            null,
            "cancel.example.com",
            null,
            null,
            180,
            async (reporter, ct) =>
            {
                startedSignal.SetResult();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), ct);
                }
                catch (OperationCanceledException)
                {
                    // キャンセル後に遅延書込してもストアへ反映されないこと
                    reporter.AppendLog("stale-log-after-cancel");
                    cancelledObserved.SetResult(true);
                    throw;
                }

                return new AcmeBackgroundJobResult(true, "should not reach");
            });

        startedCancelJob.Should().BeTrue();
        await startedSignal.Task.WaitAsync(TimeSpan.FromSeconds(3));

        svc.ClearAndCancelIfRunning().Should().BeTrue();
        (await cancelledObserved.Task.WaitAsync(TimeSpan.FromSeconds(3))).Should().BeTrue();
        svc.GetProgress().HasProgress.Should().BeFalse();
    }

    /// <summary>
    /// [UT_ACME_PROG_003_DesktopViewModel_ScreenTransitionResumesProgressAndClearOrAbortResets]
    /// Desktop ViewModel にて HTTP 202 開始後の進捗表示、他画面遷移時の一時停止と再遷移復元・完了再読込、「進捗をクリア」、および「ウィザードを中止」の一括リセットを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_003_DesktopViewModel_ScreenTransitionResumesProgressAndClearOrAbortResets()
    {
        Guid certId = Guid.CreateVersion7();
        int getProgressCalls = 0;
        int deleteProgressCalls = 0;
        int deleteDraftCalls = 0;
        bool jobSucceeded = false;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Post && path == $"/api/v1/certificates/{certId}/acme/complete")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.Accepted, new DesktopAcmeVerificationProgress(
                    HasProgress: true,
                    JobId: "job-001",
                    Status: "Running",
                    OperationType: "Dns01Complete",
                    CertificateId: certId,
                    ElapsedSeconds: 1,
                    TimeoutSeconds: 180,
                    CurrentAttempt: 1,
                    LastAcmeStatus: "pending",
                    TargetDomain: "ftp.example.com",
                    SummaryMessage: "DNS 反映と ACME 検証を実行中...",
                    DiagnosticLogs: ["[12:00:01Z] ポーリング試行 #1: status=pending"])));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/verification-progress")
            {
                getProgressCalls++;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, jobSucceeded
                    ? new DesktopAcmeVerificationProgress(
                        HasProgress: true,
                        JobId: "job-001",
                        Status: "Succeeded",
                        OperationType: "Dns01Complete",
                        CertificateId: certId,
                        ElapsedSeconds: 18,
                        TimeoutSeconds: 180,
                        CurrentAttempt: 4,
                        LastAcmeStatus: "valid",
                        TargetDomain: "ftp.example.com",
                        SummaryMessage: "DNS-01 検証に成功し、証明書を発行しました。",
                        DiagnosticLogs:
                        [
                            "[12:00:01Z] ポーリング試行 #1: status=pending",
                            "[12:00:18Z] ポーリング試行 #4: status=valid",
                        ])
                    : new DesktopAcmeVerificationProgress(
                        HasProgress: true,
                        JobId: "job-001",
                        Status: "Running",
                        OperationType: "Dns01Complete",
                        CertificateId: certId,
                        ElapsedSeconds: 5,
                        TimeoutSeconds: 180,
                        CurrentAttempt: 2,
                        LastAcmeStatus: "pending",
                        TargetDomain: "ftp.example.com",
                        SummaryMessage: "DNS 反映と ACME 検証を実行中...",
                        DiagnosticLogs: ["[12:00:01Z] ポーリング試行 #1: status=pending", "[12:00:05Z] ポーリング試行 #2: status=pending"])));
            }

            if (req.Method == HttpMethod.Delete && path == "/api/v1/certificates/acme/verification-progress")
            {
                deleteProgressCalls++;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { cleared = true }));
            }

            if (req.Method == HttpMethod.Delete && path == "/api/v1/certificates/acme/wizard-draft")
            {
                deleteDraftCalls++;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { aborted = true, cleared = true, progressCleared = true }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/wizard-draft")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    hasDraft = false,
                    currentStep = 1,
                    payload = (object?)null,
                    pendingDnsChallenges = Array.Empty<object>(),
                }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    activeFtps = (object?)null,
                    activeManagement = (object?)null,
                    items = Array.Empty<object>(),
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var api = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(api)
        {
            CurrentRole = "SuperAdmin",
            IsAuthenticated = true,
            ActiveScreenId = "SCR-041",
            AcmeProgressPollInterval = TimeSpan.FromMilliseconds(20),
        };
        vm.UpdatePendingDnsChallenges(
            certId,
            [new DesktopPendingDnsChallenge("ftp.example.com", "_acme-challenge.ftp.example.com", "txt-val")]);

        // 1) HTTP 202 でバックグラウンド検証開始 -> Running 中はクリア不可
        await vm.CompleteActivePendingDnsAsync();
        vm.HasAcmeProgress.Should().BeTrue();
        vm.IsAcmeProgressRunning.Should().BeTrue();
        vm.CanClearAcmeProgress.Should().BeFalse();
        vm.AcmeProgressElapsedDisplay.Should().Contain("/ 180 秒");

        // 2) 他画面へ遷移 -> パネル表示を保持したままポーリングのみ停止すること
        vm.NavigateTo(new ScreenNavigationItem("SCR-010", "SCR-010 ダッシュボード"));
        int callsAtPause = getProgressCalls;
        await Task.Delay(80);
        vm.HasAcmeProgress.Should().BeTrue();
        getProgressCalls.Should().Be(callsAtPause);

        // 3) サーバー側完了後に SCR-041 へ戻ると既定で非表示＆未選択へリセットされ、対象証明書のラジオ選択で Succeeded を復元しクリア可能となること
        jobSucceeded = true;
        vm.NavigateTo(new ScreenNavigationItem("SCR-041", "SCR-041 TLS証明書管理"));
        vm.HasAcmeProgress.Should().BeFalse();
        vm.SelectedProgressCertificateId.Should().BeNull();

        await vm.SelectCertificateProgressAsync(certId);
        vm.HasAcmeProgress.Should().BeTrue();
        vm.AcmeProgressStatus.Should().Be("Succeeded");
        vm.CanClearAcmeProgress.Should().BeTrue();
        vm.AcmeProgressAttemptDisplay.Should().Be("#4");
        vm.AcmeProgressLastAcmeStatus.Should().Be("valid");

        // 4) 「進捗をクリア」押下で DELETE 呼び出し＋進捗パネル消去
        await vm.ClearAcmeVerificationProgressCommand.ExecuteAsync(null);
        deleteProgressCalls.Should().Be(1);
        vm.HasAcmeProgress.Should().BeFalse();

        // 5) 「ウィザードを中止」で進捗・エラー詳細・待機パネルが一括リセットされること
        jobSucceeded = false;
        vm.UpdatePendingDnsChallenges(
            certId,
            [new DesktopPendingDnsChallenge("ftp.example.com", "_acme-challenge.ftp.example.com", "txt-val")]);
        await vm.CompleteActivePendingDnsAsync();
        vm.HasAcmeProgress.Should().BeTrue();

        await vm.ConfirmAbortAcmeWizardCommand.ExecuteAsync(null);
        deleteDraftCalls.Should().Be(1);
        vm.HasAcmeProgress.Should().BeFalse();
        vm.HasPendingDnsChallenges.Should().BeFalse();
        vm.HasCertErrorDetails.Should().BeFalse();
    }

    /// <summary>
    /// [UT_ACME_PROG_004_DesktopViewModel_ManagementCertSwitchTlsException_ShowsReconnectNoticeInsteadOfDisconnect]
    /// 管理画面証明書切替直後の TLS 例外で「サーバー切断」にならず再接続案内へ遷移し、トークン引継ぎ再接続および Step 4 事前注記が動作することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_004_DesktopViewModel_ManagementCertSwitchTlsException_ShowsReconnectNoticeInsteadOfDisconnect()
    {
        Guid certId = Guid.CreateVersion7();
        bool certSwitched = false;
        bool allowUntrustedInServer = true;
        int overviewCalls = 0;
        string? observedReconnectBearer = null;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Post && path == $"/api/v1/certificates/{certId}/apply")
            {
                certSwitched = true;
                allowUntrustedInServer = false;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { applied = true }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                if (certSwitched && !allowUntrustedInServer)
                {
                    throw new HttpRequestException(
                        "The SSL connection could not be established, see inner exception.",
                        new AuthenticationException("The remote certificate is invalid according to the validation procedure."));
                }

                overviewCalls++;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    activeFtps = (object?)null,
                    activeManagement = (object?)null,
                    items = Array.Empty<object>(),
                }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/system/health")
            {
                if (certSwitched && !allowUntrustedInServer)
                {
                    throw new HttpRequestException(
                        "The SSL connection could not be established.",
                        new AuthenticationException("RemoteCertificateNameMismatch"));
                }

                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    hostStatus = "Running",
                    engineStatus = "Connected",
                    isEngineConnected = true,
                    isInitialized = true,
                }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/auth/session")
            {
                observedReconnectBearer = req.Headers.Authorization?.Parameter;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    authenticated = true,
                    username = "admin",
                    role = "SuperAdmin",
                    authMethod = "Password",
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var initialHttp = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var initialApi = new ManagementApiClient(initialHttp);
        initialApi.SetBearerToken("test-jwt-token");

        var vm = new MainWindowViewModel(initialApi)
        {
            EnableBackgroundHealthPolling = false,
            ConnectedServerUrl = "https://127.0.0.1:8443",
            CurrentRole = "SuperAdmin",
            IsAuthenticated = true,
            IsServerConnected = true,
            ActiveScreenId = "SCR-041",
            AllowSelfSignedSsl = false,
            ApiClientFactory = (url, allowSelfSigned) =>
            {
                allowUntrustedInServer = allowSelfSigned;
                return new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri(url) });
            },
        };

        // 1) Step 4 事前注記の条件検証
        vm.AcmeUsage = "Ftps";
        vm.AcmeApplyImmediately = true;
        vm.ShowAcmeStep4ManagementSwitchNote.Should().BeFalse();

        vm.AcmeUsage = "ManagementHttps";
        vm.AcmeProvider = "LetsEncryptStaging";
        vm.ShowAcmeStep4ManagementSwitchNote.Should().BeTrue();
        vm.AcmeStep4ManagementSwitchNote.Should().Contain("ステージング");

        vm.AcmeApplyImmediately = false;
        vm.ShowAcmeStep4ManagementSwitchNote.Should().BeFalse();

        // 2) 管理画面用証明書適用後の TLS 検証エラーで誤切断にならず専用案内が出ること
        var detail = new DesktopCertificateDetail(
            certId,
            "Staging Mgmt",
            "ManagementHttps",
            "Acme",
            "LetsEncryptStaging",
            null,
            "admin@example.com",
            ["ftp.example.com"],
            "Dns01Manual",
            null,
            true,
            30,
            "Active",
            "Let's Encrypt Staging",
            "CN=ftp.example.com",
            "AABBCC",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddDays(90),
            90,
            true,
            false,
            true,
            null,
            null,
            false,
            [],
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
        var row = new MainWindowViewModel.CertificateRowItem(
            certId,
            "Staging Mgmt",
            "管理画面",
            "ftp.example.com",
            "Let's Encrypt Staging",
            "ACME",
            "2027/03/01 00:00:00",
            "残り 90 日",
            "#86EFAC",
            "#064E3B",
            "適用中",
            "#86EFAC",
            "#064E3B",
            true,
            false,
            true,
            true,
            false,
            detail);

        await vm.ApplyCertificateToMgmtRowAsync(row);

        vm.IsManagementTlsCertSwitched.Should().BeTrue();
        vm.IsConnectionLost.Should().BeFalse();
        vm.ManagementTlsSwitchMessage.Should().Contain("管理画面の TLS 証明書が切り替わりました");
        vm.ManagementTlsSwitchMessage.Should().Contain("自己署名 TLS 証明書を許可");

        // 3) 自己署名許可 ON にして「再接続」を実行するとトークンを引き継いで再接続・一覧再読込されること
        int overviewBeforeReconnect = overviewCalls;
        vm.AllowSelfSignedSsl = true;
        await vm.ReconnectAfterTlsSwitchCommand.ExecuteAsync(null);

        vm.IsManagementTlsCertSwitched.Should().BeFalse();
        vm.IsConnectionLost.Should().BeFalse();
        observedReconnectBearer.Should().Be("test-jwt-token");
        overviewCalls.Should().BeGreaterThan(overviewBeforeReconnect);
    }

    /// <summary>
    /// [UT_ACME_PROG_005_DesktopViewModel_ReloadFeedbackAndTerminalProgressClearReloadsList]
    /// SCR-041 の右上「再読込」ボタンの「読込中...」制御と更新完了/失敗フィードバック、および終了状態 ACME 進捗パネルのクリア導線・クリア後再読込を検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_005_DesktopViewModel_ReloadFeedbackAndTerminalProgressClearReloadsList()
    {
        Guid certId = Guid.CreateVersion7();
        var overviewStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOverview = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool holdNextOverview = true;
        bool failNextOverview = false;
        string progressStatusToReturn = "Succeeded";
        int deleteProgressCalls = 0;
        int overviewCalls = 0;
        int overviewAtDelete = 0;

        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/wizard-draft")
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    hasDraft = false,
                    currentStep = 1,
                    payload = (object?)null,
                    pendingDnsChallenges = Array.Empty<object>(),
                });
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/verification-progress")
            {
                return JsonResponse(HttpStatusCode.OK, new DesktopAcmeVerificationProgress(
                    HasProgress: true,
                    JobId: "job-terminal",
                    Status: progressStatusToReturn,
                    OperationType: "Dns01Complete",
                    CertificateId: certId,
                    ElapsedSeconds: 22,
                    TimeoutSeconds: 180,
                    CurrentAttempt: 5,
                    LastAcmeStatus: progressStatusToReturn == "Succeeded" ? "valid" : "invalid",
                    TargetDomain: "ftp.example.com",
                    SummaryMessage: progressStatusToReturn == "Succeeded" ? "発行完了" : "検証失敗",
                    ErrorSummary: progressStatusToReturn == "Failed" ? "TXT mismatch" : null,
                    DiagnosticLogs: ["[22:10:00Z] done"]));
            }

            if (req.Method == HttpMethod.Delete && path == "/api/v1/certificates/acme/verification-progress")
            {
                deleteProgressCalls++;
                overviewAtDelete = overviewCalls;
                return JsonResponse(HttpStatusCode.OK, new { cleared = true });
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                overviewCalls++;
                if (holdNextOverview)
                {
                    holdNextOverview = false;
                    overviewStarted.TrySetResult();
                    await releaseOverview.Task.WaitAsync(ct);
                }

                if (failNextOverview)
                {
                    return JsonResponse(HttpStatusCode.InternalServerError, new { message = "DB一時障害" });
                }

                return JsonResponse(HttpStatusCode.OK, new
                {
                    activeFtps = (object?)null,
                    activeManagement = (object?)null,
                    items = Array.Empty<object>(),
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var api = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(api)
        {
            EnableBackgroundHealthPolling = false,
            CurrentRole = "SuperAdmin",
            IsAuthenticated = true,
            ActiveScreenId = "SCR-041",
            CertReloadFeedbackDuration = TimeSpan.Zero,
            UtcNowProvider = () => new DateTimeOffset(2026, 12, 6, 13, 30, 15, TimeSpan.Zero),
        };
        vm.ActiveDisplayTimeZone = "UTC";

        // 1) 再読込実行中は「読込中...」へ変化し無効化、完了後に復帰＋時刻付きフィードバック表示＋パネルは既定非表示
        Task loadTask = vm.LoadCertificatesCommand.ExecuteAsync(null);
        await overviewStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        vm.IsCertificatesLoading.Should().BeTrue();
        vm.CanReloadCertificates.Should().BeFalse();
        vm.ReloadCertificatesButtonText.Should().Be("読込中...");

        releaseOverview.SetResult();
        await loadTask;

        vm.IsCertificatesLoading.Should().BeFalse();
        vm.CanReloadCertificates.Should().BeTrue();
        vm.ReloadCertificatesButtonText.Should().Be("再読込");
        vm.HasAcmeProgress.Should().BeFalse();
        vm.HasCertReloadFeedback.Should().BeTrue();
        vm.IsCertReloadFeedbackError.Should().BeFalse();
        vm.CertReloadFeedback.Should().Be("証明書一覧を更新しました(13:30:15)");

        // 2) 証明書選択で完了済み進捗パネルを復元、ボタン文言と案内表示・クリア後の非表示＋一覧再読込
        await vm.SelectCertificateProgressAsync(certId);
        vm.HasAcmeProgress.Should().BeTrue();
        vm.IsAcmeProgressSucceeded.Should().BeTrue();
        vm.ShowAcmeProgressClearButton.Should().BeTrue();
        vm.AcmeProgressClearButtonText.Should().Be("完了ログを閉じる(クリア)");
        vm.AcmeProgressSuccessNotice.Should().Contain("完了ログを閉じる(クリア)");

        await vm.ClearAcmeVerificationProgressCommand.ExecuteAsync(null);
        deleteProgressCalls.Should().Be(1);
        vm.HasAcmeProgress.Should().BeFalse();
        overviewCalls.Should().BeGreaterThan(overviewAtDelete);

        // 3) 失敗状態のボタン文言と、一覧取得エラー時もボタンが復帰すること
        progressStatusToReturn = "Failed";
        await vm.SelectCertificateProgressAsync(certId);
        vm.IsAcmeProgressSucceeded.Should().BeFalse();
        vm.ShowAcmeProgressClearButton.Should().BeTrue();
        vm.AcmeProgressClearButtonText.Should().Be("ログをクリア");

        failNextOverview = true;
        await vm.LoadCertificatesCommand.ExecuteAsync(null);
        vm.IsCertificatesLoading.Should().BeFalse();
        vm.ReloadCertificatesButtonText.Should().Be("再読込");
        vm.HasCertReloadFeedback.Should().BeTrue();
        vm.IsCertReloadFeedbackError.Should().BeTrue();
        vm.CertReloadFeedback.Should().Contain("DB一時障害");
    }

    /// <summary>
    /// [UT_ACME_PROG_006_ProgressStore_PerCertificateIsolationAndSelectiveClear]
    /// 進捗サービスが証明書 ID ごとに検証進捗・ログを分離保持し、証明書単位の取得・サマリー集計・選択クリアを行えることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_006_ProgressStore_PerCertificateIsolationAndSelectiveClear()
    {
        var svc = new AcmeVerificationProgressService();
        Guid certA = Guid.CreateVersion7();
        Guid certB = Guid.CreateVersion7();

        svc.StartOrAttachJob(
            "Dns01Complete",
            certA,
            "a.example.com",
            "_acme-challenge.a.example.com",
            "val-a",
            180,
            (rep, _) =>
            {
                rep.AppendLog("[certA] complete");
                return Task.FromResult(new AcmeBackgroundJobResult(true, "certA 発行完了", CertificateId: certA));
            });

        await WaitUntilAsync(() => svc.GetProgress(certA).Status == "Succeeded");

        svc.StartOrAttachJob(
            "AcmeRecheck",
            certB,
            "b.example.com",
            "_acme-challenge.b.example.com",
            "val-b",
            180,
            (rep, _) =>
            {
                rep.AppendLog("[certB] failed");
                return Task.FromResult(new AcmeBackgroundJobResult(
                    false,
                    "certB 検証失敗",
                    new AcmeOperationErrorResponse("certB 検証失敗", "certB 検証失敗", DiagnosticLogs: ["[certB] timeout"]),
                    CertificateId: certB));
            });

        await WaitUntilAsync(() => svc.GetProgress(certB).Status == "Failed");

        AcmeVerificationProgressResponse snapA = svc.GetProgress(certA);
        AcmeVerificationProgressResponse snapB = svc.GetProgress(certB);
        snapA.HasProgress.Should().BeTrue();
        snapA.TargetDomain.Should().Be("a.example.com");
        snapA.DiagnosticLogs.Should().Contain(l => l.Contains("[certA] complete"));

        snapB.HasProgress.Should().BeTrue();
        snapB.TargetDomain.Should().Be("b.example.com");
        snapB.DiagnosticLogs.Should().Contain(l => l.Contains("[certB] timeout"));

        IReadOnlyDictionary<Guid, string> summaries = svc.GetAllCertificateProgressSummaries();
        summaries.Should().ContainKey(certA).WhoseValue.Should().Be("Succeeded");
        summaries.Should().ContainKey(certB).WhoseValue.Should().Be("Failed");

        // certA のみクリアしても certB は保持されること
        svc.ClearAndCancelIfRunning(certA).Should().BeTrue();
        svc.GetProgress(certA).HasProgress.Should().BeFalse();
        svc.GetProgress(certB).HasProgress.Should().BeTrue();
    }

    /// <summary>
    /// [UT_ACME_PROG_007_Orchestrator_RecheckPending_WhenCaAlreadyValid_IssuesCertificateImmediately]
    /// 待機中（PendingChallenge）証明書の再確認 API（RecheckPendingAsync）にて CA 側 Authorization が既に valid の場合にチャレンジ再送信せず即座に証明書発行・DB 保存まで完了することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_007_Orchestrator_RecheckPending_WhenCaAlreadyValid_IssuesCertificateImmediately()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-recheck-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

        try
        {
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            var draftService = new AcmeWizardDraftService(protector, TimeProvider.System);
            var challengeStore = new AcmeChallengeStore();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo);
            var progressService = new AcmeVerificationProgressService();

            using var caKey = RSA.Create(2048);
            var caReq = new CertificateRequest("CN=Test CA", caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));
            caReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.DigitalSignature, critical: true));
            using X509Certificate2 testCaCert = caReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(365));
            string issuedPem = string.Empty;

            bool triggerChallengeCalled = false;
            bool finalizeCalled = false;

            using var caHandler = new StubHttpMessageHandler(async (req, ct) =>
            {
                string url = req.RequestUri!.AbsoluteUri;
                HttpResponseMessage resp;
                if (url.EndsWith("/directory", StringComparison.Ordinal))
                {
                    resp = JsonResponse(HttpStatusCode.OK, new
                    {
                        newNonce = "https://ca.test/nonce",
                        newAccount = "https://ca.test/acct",
                        newOrder = "https://ca.test/order",
                        revokeCert = "https://ca.test/revoke",
                    });
                }
                else if (url.EndsWith("/nonce", StringComparison.Ordinal))
                {
                    resp = new HttpResponseMessage(HttpStatusCode.OK);
                }
                else if (url.EndsWith("/order/1", StringComparison.Ordinal))
                {
                    resp = JsonResponse(HttpStatusCode.OK, new
                    {
                        status = finalizeCalled ? "valid" : "pending",
                        finalize = "https://ca.test/finalize/1",
                        certificate = finalizeCalled ? "https://ca.test/cert/1" : null,
                    });
                }
                else if (url.EndsWith("/authz/1", StringComparison.Ordinal))
                {
                    resp = JsonResponse(HttpStatusCode.OK, new
                    {
                        status = "valid",
                        identifier = new { type = "dns", value = "recheck.example.com" },
                        challenges = new[]
                        {
                            new
                            {
                                type = "dns-01",
                                url = "https://ca.test/chall/1",
                                status = "valid",
                                token = "tok-recheck",
                            },
                        },
                    });
                }
                else if (url.EndsWith("/chall/1", StringComparison.Ordinal))
                {
                    triggerChallengeCalled = true;
                    resp = JsonResponse(HttpStatusCode.OK, new { status = "valid" });
                }
                else if (url.EndsWith("/finalize/1", StringComparison.Ordinal))
                {
                    finalizeCalled = true;
                    string jwsRaw = await req.Content!.ReadAsStringAsync(ct);
                    using JsonDocument jwsDoc = JsonDocument.Parse(jwsRaw);
                    string payloadB64 = jwsDoc.RootElement.GetProperty("payload").GetString()!;
                    string payloadJson = Encoding.UTF8.GetString(DecodeBase64Url(payloadB64));
                    using JsonDocument payloadDoc = JsonDocument.Parse(payloadJson);
                    byte[] csrDer = DecodeBase64Url(payloadDoc.RootElement.GetProperty("csr").GetString()!);
                    CertificateRequest loadedCsr = CertificateRequest.LoadSigningRequest(
                        csrDer,
                        HashAlgorithmName.SHA256,
                        CertificateRequestLoadOptions.UnsafeLoadCertificateExtensions);
                    using X509Certificate2 signedLeaf = loadedCsr.Create(
                        testCaCert.SubjectName,
                        X509SignatureGenerator.CreateForRSA(caKey, RSASignaturePadding.Pkcs1),
                        DateTimeOffset.UtcNow.AddDays(-1),
                        DateTimeOffset.UtcNow.AddDays(90),
                        [1, 2, 3, 4]);
                    issuedPem = signedLeaf.ExportCertificatePem();
                    resp = JsonResponse(HttpStatusCode.OK, new
                    {
                        status = "valid",
                        certificate = "https://ca.test/cert/1",
                    });
                }
                else if (url.EndsWith("/cert/1", StringComparison.Ordinal))
                {
                    resp = new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(issuedPem, Encoding.UTF8, "application/pem-certificate-chain"),
                    };
                }
                else
                {
                    resp = new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                resp.Headers.TryAddWithoutValidation("Replay-Nonce", "nonce-recheck-1");
                return resp;
            });

            var acmeClient = new AcmeV2Client(new HttpClient(caHandler));
            var orchestrator = new AcmeCertificateOrchestrator(
                acmeClient,
                challengeStore,
                protector,
                runtimeService,
                TimeProvider.System,
                draftService: draftService,
                pollTimeout: TimeSpan.FromSeconds(5),
                pollInterval: TimeSpan.FromMilliseconds(10),
                progressService: progressService);

            await using var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            string accountKeyPem = AcmeV2Client.GenerateAccountKeyPem();
            Guid certId = Guid.CreateVersion7();
            var pendingCert = new CertificateEntity
            {
                Id = certId,
                Name = "Recheck Valid Cert",
                Usage = "Ftps",
                SourceType = "Acme",
                AcmeProvider = "ZeroSSL",
                AcmeDirectoryUrl = "https://ca.test/directory",
                AcmeAccountEmail = "admin@example.com",
                AcmeAccountKeyPem = protector.Protect(accountKeyPem),
                AcmeAccountUrl = "https://ca.test/acct/1",
                DomainsJson = JsonSerializer.Serialize(new[] { "recheck.example.com" }),
                ChallengeType = "Dns01Manual",
                PendingOrderJson = JsonSerializer.Serialize(new
                {
                    OrderUrl = "https://ca.test/order/1",
                    FinalizeUrl = "https://ca.test/finalize/1",
                    Challenges = new[]
                    {
                        new
                        {
                            Domain = "recheck.example.com",
                            RecordName = "_acme-challenge.recheck.example.com",
                            TxtValue = "txt-recheck-val",
                            AuthorizationUrl = "https://ca.test/authz/1",
                            ChallengeUrl = "https://ca.test/chall/1",
                        },
                    },
                }),
                Status = "PendingChallenge",
            };
            db.Certificates.Add(pendingCert);
            await db.SaveChangesAsync();

            AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.RecheckPendingAsync(
                certId,
                applyImmediately: true,
                db,
                audit,
                "superadmin",
                "127.0.0.1");

            outcome.IsSuccess.Should().BeTrue(outcome.ErrorMessage);
            outcome.Data.Should().NotBeNull();
            outcome.Data!.Message.Should().Contain("認証状況を再確認し");
            triggerChallengeCalled.Should().BeFalse("CA側が既に valid の場合はチャレンジ再通知を行わず即座に Finalize します");
            finalizeCalled.Should().BeTrue();

            CertificateEntity reloaded = await db.Certificates.AsNoTracking().SingleAsync(c => c.Id == certId);
            reloaded.Status.Should().Be("Active");
            reloaded.PendingOrderJson.Should().BeNull();
            reloaded.CertPem.Should().Contain("BEGIN CERTIFICATE");

            AuditLogEntity? auditEntry = await db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(a => a.Action == "CERT_ACME_RECHECK");
            auditEntry.Should().NotBeNull();
            auditEntry!.Result.Should().Be("Success");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore temp cleanup */ }
            }
        }
    }

    /// <summary>
    /// [UT_ACME_PROG_008_DesktopViewModel_ReloadHidesPanelAndRadioSelectRestoresAndRecheckStartsJob]
    /// Desktop ViewModel にて初期表示／再読込時はパネルが非表示へリセットされ、対象証明書のラジオ選択で進捗再表示・閉じる(非削除)・未保持案内・「認証状況を再確認」実行が動作することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_008_DesktopViewModel_ReloadHidesPanelAndRadioSelectRestoresAndRecheckStartsJob()
    {
        Guid pendingCertId = Guid.CreateVersion7();
        Guid noLogCertId = Guid.CreateVersion7();
        int deleteCalls = 0;
        int recheckPostCalls = 0;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            string query = req.RequestUri.Query;

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/wizard-draft")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    hasDraft = false,
                    currentStep = 1,
                    payload = (object?)null,
                    pendingDnsChallenges = Array.Empty<object>(),
                }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    activeFtps = (object?)null,
                    activeManagement = (object?)null,
                    items = new object[]
                    {
                        new
                        {
                            id = pendingCertId,
                            name = "Pending Cert",
                            usage = "Ftps",
                            sourceType = "Acme",
                            acmeProvider = "ZeroSSL",
                            acmeDirectoryUrl = (string?)null,
                            acmeAccountEmail = "admin@example.com",
                            domains = new[] { "pending.example.com" },
                            challengeType = "Dns01Manual",
                            challengeConfigJson = (string?)null,
                            autoRenewEnabled = false,
                            renewBeforeDays = 30,
                            status = "PendingChallenge",
                            issuer = "ZeroSSL",
                            subject = "CN=pending.example.com",
                            thumbprint = string.Empty,
                            notBeforeUtc = (DateTimeOffset?)null,
                            notAfterUtc = DateTimeOffset.UtcNow.AddDays(90),
                            remainingDays = 90,
                            isActive = false,
                            isActiveForFtps = false,
                            isActiveForManagement = false,
                            revokedAtUtc = (DateTimeOffset?)null,
                            revokeReason = (string?)null,
                            hasEabCredentials = false,
                            pendingDnsChallenges = Array.Empty<object>(),
                            createdAtUtc = DateTimeOffset.UtcNow,
                            updatedAtUtc = DateTimeOffset.UtcNow,
                            hasVerificationProgress = true,
                            verificationStatus = "Failed",
                        },
                        new
                        {
                            id = noLogCertId,
                            name = "No Log Cert",
                            usage = "Ftps",
                            sourceType = "Acme",
                            acmeProvider = "LetsEncrypt",
                            acmeDirectoryUrl = (string?)null,
                            acmeAccountEmail = "admin@example.com",
                            domains = new[] { "nolog.example.com" },
                            challengeType = "Http01BuiltIn",
                            challengeConfigJson = (string?)null,
                            autoRenewEnabled = true,
                            renewBeforeDays = 30,
                            status = "Inactive",
                            issuer = "Let's Encrypt",
                            subject = "CN=nolog.example.com",
                            thumbprint = "ABC",
                            notBeforeUtc = DateTimeOffset.UtcNow,
                            notAfterUtc = DateTimeOffset.UtcNow.AddDays(90),
                            remainingDays = 90,
                            isActive = false,
                            isActiveForFtps = false,
                            isActiveForManagement = false,
                            revokedAtUtc = (DateTimeOffset?)null,
                            revokeReason = (string?)null,
                            hasEabCredentials = false,
                            pendingDnsChallenges = Array.Empty<object>(),
                            createdAtUtc = DateTimeOffset.UtcNow,
                            updatedAtUtc = DateTimeOffset.UtcNow,
                            hasVerificationProgress = false,
                            verificationStatus = (string?)null,
                        },
                    },
                }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/verification-progress")
            {
                if (query.Contains(pendingCertId.ToString("D"), StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(JsonResponse(HttpStatusCode.OK, new DesktopAcmeVerificationProgress(
                        HasProgress: true,
                        JobId: "job-timeout",
                        Status: "Failed",
                        OperationType: "Dns01Complete",
                        CertificateId: pendingCertId,
                        ElapsedSeconds: 180,
                        TimeoutSeconds: 180,
                        CurrentAttempt: 38,
                        LastAcmeStatus: "pending",
                        TargetDomain: "pending.example.com",
                        ErrorSummary: "180 秒でタイムアウトしました。",
                        DiagnosticLogs: ["[22:00:00Z] 180秒タイムアウト"])));
                }

                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new DesktopAcmeVerificationProgress(
                    HasProgress: false,
                    CertificateId: noLogCertId)));
            }

            if (req.Method == HttpMethod.Post && path == $"/api/v1/certificates/{pendingCertId}/acme/recheck")
            {
                recheckPostCalls++;
                return Task.FromResult(JsonResponse(HttpStatusCode.Accepted, new DesktopAcmeVerificationProgress(
                    HasProgress: true,
                    JobId: "job-recheck-1",
                    Status: "Running",
                    OperationType: "AcmeRecheck",
                    CertificateId: pendingCertId,
                    ElapsedSeconds: 0,
                    TimeoutSeconds: 180,
                    CurrentAttempt: 1,
                    LastAcmeStatus: "valid",
                    TargetDomain: "pending.example.com",
                    SummaryMessage: "CA 側の認証状況を再確認しています...",
                    DiagnosticLogs: ["[22:05:00Z] CA 側の認証・オーダー状況を再確認します (1 回目即時確認)"])));
            }

            if (req.Method == HttpMethod.Delete && path == "/api/v1/certificates/acme/verification-progress")
            {
                deleteCalls++;
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { cleared = true }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var api = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(api)
        {
            EnableBackgroundHealthPolling = false,
            CurrentRole = "SuperAdmin",
            IsAuthenticated = true,
            ActiveScreenId = "SCR-041",
            AcmeProgressPollInterval = TimeSpan.FromSeconds(5),
        };

        // 1) 再読込時は進捗ログが存在してもデフォルト非表示・ラジオ未選択であること
        await vm.LoadCertificatesCommand.ExecuteAsync(null);
        vm.HasAcmeProgress.Should().BeFalse();
        vm.SelectedProgressCertificateId.Should().BeNull();
        vm.CertificateRows.Should().HaveCount(2);
        vm.CertificateRows.Should().OnlyContain(r => !r.IsProgressSelected);
        vm.CertificateRows[0].VerificationStatusMini.Should().Be("失敗");

        // 2) ラジオ選択で対象証明書の進捗パネルが再表示されること
        await vm.SelectCertificateProgressRowCommand.ExecuteAsync(vm.CertificateRows[0]);
        vm.HasAcmeProgress.Should().BeTrue();
        vm.HasAcmeProgressEmptyMessage.Should().BeFalse();
        vm.SelectedProgressCertificateId.Should().Be(pendingCertId);
        vm.CertificateRows[0].IsProgressSelected.Should().BeTrue();
        vm.AcmeProgressLogsText.Should().Contain("180秒タイムアウト");

        // 3) 「パネルを閉じる（非表示）」はサーバー側 DELETE を呼ばずにパネルを閉じること
        vm.CloseAcmeProgressPanelCommand.Execute(null);
        vm.HasAcmeProgress.Should().BeFalse();
        vm.SelectedProgressCertificateId.Should().BeNull();
        vm.CertificateRows[0].IsProgressSelected.Should().BeFalse();
        deleteCalls.Should().Be(0);

        // 4) 進捗ログ未保持の ACME 証明書を選択すると空メッセージが表示されること
        await vm.SelectCertificateProgressRowCommand.ExecuteAsync(vm.CertificateRows[1]);
        vm.HasAcmeProgress.Should().BeTrue();
        vm.HasAcmeProgressEmptyMessage.Should().BeTrue();
        vm.AcmeProgressEmptyMessage.Should().Be("この証明書の検証進捗ログはありません");
        vm.ShowAcmeProgressClearButton.Should().BeFalse();

        // 5) 待機中証明書の「認証状況を再確認」押下で再確認 API が呼ばれ、対象ラジオ自動選択＋進捗表示されること
        await vm.RecheckAcmeCertificateRowCommand.ExecuteAsync(vm.CertificateRows[0]);
        vm.PauseAcmeProgressPolling();
        recheckPostCalls.Should().Be(1);
        vm.SelectedProgressCertificateId.Should().Be(pendingCertId);
        vm.CertificateRows[0].IsProgressSelected.Should().BeTrue();
        vm.HasAcmeProgress.Should().BeTrue();
        vm.AcmeProgressStatus.Should().Be("Running");
    }

    /// <summary>
    /// [UT_ACME_PROG_009_ConcurrentPauseAndScreenTransitions_NeverThrowNullReference]
    /// ACME 進捗ポーリング稼働中に <see cref="MainWindowViewModel.PauseAcmeProgressPolling"/> や画面遷移が高頻度で競合呼び出しされても
    /// <see cref="NullReferenceException"/> や <see cref="ObjectDisposedException"/> が発生しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ACME_PROG_009_ConcurrentPauseAndScreenTransitions_NeverThrowNullReference()
    {
        Guid certId = Guid.CreateVersion7();
        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/verification-progress")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new DesktopAcmeVerificationProgress(
                    HasProgress: true,
                    JobId: "job-race",
                    Status: "Running",
                    OperationType: "Dns01Complete",
                    CertificateId: certId,
                    ElapsedSeconds: 1,
                    TimeoutSeconds: 180,
                    CurrentAttempt: 1,
                    LastAcmeStatus: "pending",
                    TargetDomain: "ftp.example.com",
                    SummaryMessage: "Running...",
                    DiagnosticLogs: ["polling"])));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    activeFtps = (object?)null,
                    activeManagement = (object?)null,
                    items = Array.Empty<object>(),
                }));
            }

            return Task.FromResult(JsonResponse(HttpStatusCode.OK, new { }));
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
            CurrentRole = "SuperAdmin",
            IsAuthenticated = true,
            ActiveScreenId = "SCR-041",
            AcmeProgressPollInterval = TimeSpan.FromMilliseconds(1),
        };

        for (int round = 0; round < 25; round++)
        {
            await vm.RefreshAcmeVerificationProgressAsync(certId, allowEmptyPanel: false);
            Task concurrentPause = Task.Run(() =>
            {
                for (int i = 0; i < 10; i++)
                {
                    vm.PauseAcmeProgressPolling();
                }
            });

            vm.NavigateTo(new ScreenNavigationItem("SCR-010", "ダッシュボード"));
            vm.PauseAcmeProgressPolling();
            await concurrentPause;
            vm.NavigateTo(new ScreenNavigationItem("SCR-041", "TLS証明書管理"));
        }

        vm.PauseAcmeProgressPolling();
    }

    private static byte[] DecodeBase64Url(string input)
    {
        string padded = input.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }

        return Convert.FromBase64String(padded);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 3000)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new TimeoutException("Condition was not satisfied within timeout.");
            }

            await Task.Delay(15);
        }
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, object body)
        => new(statusCode)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }
}

