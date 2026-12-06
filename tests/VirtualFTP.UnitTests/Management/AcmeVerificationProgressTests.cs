// ============================================================================
// ファイル名 : AcmeVerificationProgressTests.cs
// 機能概要   : ACME バックグラウンド検証進捗サービス（180 秒上限・状態遷移・重複防止・クリア/キャンセル）と Desktop 遷移復帰・クリアを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using VirtualFTP.Desktop.Models;
using VirtualFTP.Desktop.Services;
using VirtualFTP.Desktop.ViewModels;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Services;

namespace VirtualFTP.UnitTests.Management;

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

        // 3) サーバー側完了後に SCR-041 へ戻ると Succeeded を復元し、クリアボタンが有効化されること
        jobSucceeded = true;
        vm.NavigateTo(new ScreenNavigationItem("SCR-041", "SCR-041 TLS証明書管理"));
        await WaitUntilAsync(() => vm.AcmeProgressStatus == "Succeeded");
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

