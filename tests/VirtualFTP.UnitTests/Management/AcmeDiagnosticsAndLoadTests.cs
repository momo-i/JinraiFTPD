// ============================================================================
// ファイル名 : AcmeDiagnosticsAndLoadTests.cs
// 機能概要   : SCR-041 初期ロード安全化・DNS-01 検証失敗時の構造化エラー詳細・診断ログ返却および誤切断抑止を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Core;
using VirtualFTP.Desktop.Services;
using VirtualFTP.Desktop.ViewModels;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Services;

namespace VirtualFTP.UnitTests.Management;

/// <summary>
/// [AcmeDiagnosticsAndLoadTests] SCR-041 初期ロード安全性、ACME DNS-01 検証失敗時の構造化エラー・診断ログ、および Desktop 非切断ハンドリングを検証します。
/// </summary>
public sealed class AcmeDiagnosticsAndLoadTests
{
    /// <summary>
    /// [UT_CERT_DIAG_001_Dns01ValidationInvalid_ReturnsStructuredProblemAndDiagnosticLogs_AndPreservesPendingState]
    /// CA が Authorization を invalid（RFC 8555 Problem Details）として返却した場合に例外送出せず構造化エラーと診断ログを返し、PendingChallenge 待機状態を維持することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_DIAG_001_Dns01ValidationInvalid_ReturnsStructuredProblemAndDiagnosticLogs_AndPreservesPendingState()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-diag1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "virtualftp.db");

        try
        {
            DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            var draftService = new AcmeWizardDraftService(protector, TimeProvider.System);
            var challengeStore = new AcmeChallengeStore();
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo);

            using var caHandler = new StubHttpMessageHandler((req, _) =>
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
                else if (url.EndsWith("/chall/1", StringComparison.Ordinal))
                {
                    resp = JsonResponse(HttpStatusCode.OK, new { status = "processing" });
                }
                else if (url.EndsWith("/authz/1", StringComparison.Ordinal))
                {
                    resp = JsonResponse(HttpStatusCode.OK, new
                    {
                        status = "invalid",
                        identifier = new { type = "dns", value = "example.com" },
                        challenges = new[]
                        {
                            new
                            {
                                type = "dns-01",
                                url = "https://ca.test/chall/1",
                                status = "invalid",
                                token = "tok-123",
                                error = new
                                {
                                    type = "urn:ietf:params:acme:error:dns",
                                    detail = "DNS problem: NXDOMAIN looking up TXT for _acme-challenge.example.com",
                                    status = 400,
                                },
                            },
                        },
                    });
                }
                else
                {
                    resp = new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                resp.Headers.TryAddWithoutValidation("Replay-Nonce", "nonce-value-01");
                return Task.FromResult(resp);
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
                pollInterval: TimeSpan.FromMilliseconds(10));

            await using var db = new VirtualFtpDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            string accountKeyPem = AcmeV2Client.GenerateAccountKeyPem();
            Guid certId = Guid.CreateVersion7();
            var pendingCert = new CertificateEntity
            {
                Id = certId,
                Name = "DNS Invalid Test Cert",
                Usage = "Ftps",
                SourceType = "Acme",
                AcmeProvider = "LetsEncryptStaging",
                AcmeDirectoryUrl = "https://ca.test/directory",
                AcmeAccountEmail = "admin@example.com",
                AcmeAccountKeyPem = protector.Protect(accountKeyPem),
                AcmeAccountUrl = "https://ca.test/acct/1",
                DomainsJson = JsonSerializer.Serialize(new[] { "example.com" }),
                ChallengeType = "Dns01Manual",
                PendingOrderJson = JsonSerializer.Serialize(new
                {
                    OrderUrl = "https://ca.test/order/1",
                    FinalizeUrl = "https://ca.test/finalize/1",
                    Challenges = new[]
                    {
                        new
                        {
                            Domain = "example.com",
                            RecordName = "_acme-challenge.example.com",
                            TxtValue = "expected-txt-value-123",
                            AuthorizationUrl = "https://ca.test/authz/1",
                            ChallengeUrl = "https://ca.test/chall/1",
                        },
                    },
                }),
                Status = "PendingChallenge",
            };
            db.Certificates.Add(pendingCert);
            await db.SaveChangesAsync();

            AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.CompleteDns01Async(
                certId,
                applyImmediately: true,
                db,
                audit,
                "superadmin",
                "127.0.0.1");

            outcome.IsSuccess.Should().BeFalse();
            outcome.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
            outcome.ErrorDetails.Should().NotBeNull();
            AcmeOperationErrorResponse details = outcome.ErrorDetails!;
            details.Message.Should().Contain("DNS-01 検証に失敗しました");
            details.AcmeErrorType.Should().Be("urn:ietf:params:acme:error:dns");
            details.AcmeErrorDetail.Should().Contain("NXDOMAIN");
            details.AcmeStatus.Should().Be("invalid");
            details.TargetDomain.Should().Be("example.com");
            details.ExpectedTxtRecordName.Should().Be("_acme-challenge.example.com");
            details.ExpectedTxtValue.Should().Be("expected-txt-value-123");
            details.DiagnosticLogs.Should().NotBeNullOrEmpty();

            string joinedLogs = string.Join("\n", details.DiagnosticLogs!);
            joinedLogs.Should().Contain("Authorization ポーリング");
            joinedLogs.Should().Contain("invalid");
            joinedLogs.Should().NotContain("PRIVATE KEY").And.NotContain("enc:v1:");

            // 再試行できるよう PendingChallenge 状態が維持されていること
            CertificateEntity savedCert = await db.Certificates.AsNoTracking().FirstAsync(c => c.Id == certId);
            savedCert.Status.Should().Be("PendingChallenge");
            savedCert.PendingOrderJson.Should().NotBeNullOrWhiteSpace();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_CERT_DIAG_002_Dns01Exceptions_NetworkAndDecryptError_DoNotCrashAndReturnStructuredError]
    /// ACME 通信例外（HttpRequestException）および保存済み秘密鍵の暗号復号失敗（CryptographicException）発生時にクラッシュせず構造化エラー＋診断ログを返し待機状態を保持することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_DIAG_002_Dns01Exceptions_NetworkAndDecryptError_DoNotCrashAndReturnStructuredError()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-diag2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "virtualftp.db");

        try
        {
            DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector = new CertificateSecretProtector(runtimeInfo);
            var runtimeService = new TlsCertificateRuntimeService(runtimeInfo);

            using var throwingHandler = new StubHttpMessageHandler((_, _) =>
                throw new HttpRequestException("Simulated upstream ACME outage"));
            var orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(new HttpClient(throwingHandler)),
                new AcmeChallengeStore(),
                protector,
                runtimeService,
                TimeProvider.System,
                pollTimeout: TimeSpan.FromSeconds(5),
                pollInterval: TimeSpan.FromMilliseconds(10));

            await using var db = new VirtualFtpDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            // ケース A: 通信例外 -> HTTP 502 + 診断ログ
            Guid netFailId = Guid.CreateVersion7();
            db.Certificates.Add(new CertificateEntity
            {
                Id = netFailId,
                Name = "Net Fail Cert",
                Usage = "Ftps",
                SourceType = "Acme",
                AcmeProvider = "ZeroSSL",
                AcmeDirectoryUrl = "https://ca.test/directory",
                AcmeAccountEmail = "ops@example.com",
                AcmeAccountKeyPem = protector.Protect(AcmeV2Client.GenerateAccountKeyPem()),
                AcmeAccountUrl = "https://ca.test/acct/1",
                DomainsJson = JsonSerializer.Serialize(new[] { "ftp.example.com" }),
                ChallengeType = "Dns01Manual",
                PendingOrderJson = JsonSerializer.Serialize(new
                {
                    OrderUrl = "https://ca.test/order/1",
                    FinalizeUrl = "https://ca.test/finalize/1",
                    Challenges = new[]
                    {
                        new
                        {
                            Domain = "ftp.example.com",
                            RecordName = "_acme-challenge.ftp.example.com",
                            TxtValue = "txt-net-fail",
                            AuthorizationUrl = "https://ca.test/authz/1",
                            ChallengeUrl = "https://ca.test/chall/1",
                        },
                    },
                }),
                Status = "PendingChallenge",
            });

            // ケース B: 破損した暗号化アカウント鍵 -> 復号失敗でもクラッシュせず HTTP 422 + 安全なメッセージ
            Guid decryptFailId = Guid.CreateVersion7();
            db.Certificates.Add(new CertificateEntity
            {
                Id = decryptFailId,
                Name = "Corrupted Key Cert",
                Usage = "Ftps",
                SourceType = "Acme",
                AcmeProvider = "ZeroSSL",
                AcmeDirectoryUrl = "https://ca.test/directory",
                AcmeAccountEmail = "ops@example.com",
                AcmeAccountKeyPem = "enc:v1:AAAA",
                AcmeAccountUrl = "https://ca.test/acct/2",
                DomainsJson = JsonSerializer.Serialize(new[] { "badkey.example.com" }),
                ChallengeType = "Dns01Manual",
                PendingOrderJson = JsonSerializer.Serialize(new
                {
                    OrderUrl = "https://ca.test/order/2",
                    FinalizeUrl = "https://ca.test/finalize/2",
                    Challenges = new[]
                    {
                        new
                        {
                            Domain = "badkey.example.com",
                            RecordName = "_acme-challenge.badkey.example.com",
                            TxtValue = "txt-decrypt-fail",
                            AuthorizationUrl = "https://ca.test/authz/2",
                            ChallengeUrl = "https://ca.test/chall/2",
                        },
                    },
                }),
                Status = "PendingChallenge",
            });
            await db.SaveChangesAsync();

            AcmeOperationOutcome<AcmeOrderResponse> netOutcome = await orchestrator.CompleteDns01Async(
                netFailId,
                applyImmediately: true,
                db,
                audit,
                "superadmin",
                "127.0.0.1");

            netOutcome.IsSuccess.Should().BeFalse();
            netOutcome.StatusCode.Should().Be(StatusCodes.Status502BadGateway);
            netOutcome.ErrorDetails.Should().NotBeNull();
            netOutcome.ErrorDetails!.DiagnosticLogs.Should().NotBeNullOrEmpty();
            netOutcome.ErrorDetails.ExpectedTxtRecordName.Should().Be("_acme-challenge.ftp.example.com");
            (await db.Certificates.AsNoTracking().FirstAsync(c => c.Id == netFailId)).Status.Should().Be("PendingChallenge");

            AcmeOperationOutcome<AcmeOrderResponse> cryptoOutcome = await orchestrator.CompleteDns01Async(
                decryptFailId,
                applyImmediately: true,
                db,
                audit,
                "superadmin",
                "127.0.0.1");

            cryptoOutcome.IsSuccess.Should().BeFalse();
            cryptoOutcome.StatusCode.Should().Be(StatusCodes.Status422UnprocessableEntity);
            cryptoOutcome.ErrorDetails.Should().NotBeNull();
            cryptoOutcome.ErrorDetails!.Message.Should().Contain("復号に失敗しました");
            cryptoOutcome.ErrorDetails.AcmeErrorType.Should().Be("local:cryptographic-error");
            cryptoOutcome.ErrorDetails.DiagnosticLogs.Should().NotBeNullOrEmpty();
            (await db.Certificates.AsNoTracking().FirstAsync(c => c.Id == decryptFailId)).Status.Should().Be("PendingChallenge");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_CERT_DIAG_003_DesktopScr041InitialLoad_EmptyDraftAndZeroCerts_ClearsLoadingCleanly]
    /// ドラフト未保存かつ登録証明書 0 件の状態で Desktop SCR-041 初期ロードを実行した場合、「読み込み中...」が確実に解除され「未設定」と 0 件メッセージが表示されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_DIAG_003_DesktopScr041InitialLoad_EmptyDraftAndZeroCerts_ClearsLoadingCleanly()
    {
        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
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
        };

        await vm.LoadCertificatesAsync();

        vm.IsConnectionLost.Should().BeFalse();
        vm.IsCertificatesLoading.Should().BeFalse();
        vm.FtpsActiveCertName.Should().Be("未設定");
        vm.MgmtActiveCertName.Should().Be("未設定");
        vm.HasNoCertificates.Should().BeTrue();
        vm.CertificatesEmptyMessage.Should().Contain("登録済み証明書はありません");
    }

    /// <summary>
    /// [UT_CERT_DIAG_004_DesktopHttp502AndDns01Failure_DoesNotTriggerDisconnectAndPopulatesDiagnosticLogs]
    /// 概要取得での HTTP 500 応答および DNS-01 検証完了での HTTP 422/502 応答時にサーバー切断ダイアログを発火せず、詳細エラーログを組み立てて待機状態を維持することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_DIAG_004_DesktopHttp502AndDns01Failure_DoesNotTriggerDisconnectAndPopulatesDiagnosticLogs()
    {
        Guid certId = Guid.CreateVersion7();
        bool completeCalled = false;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/wizard-draft")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.InternalServerError, new { message = "draft unavailable" }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.ServiceUnavailable, new { message = "一時的な取得エラー" }));
            }

            if (req.Method == HttpMethod.Post && path == $"/api/v1/certificates/{certId}/acme/complete")
            {
                completeCalled = true;
                return Task.FromResult(JsonResponse(HttpStatusCode.UnprocessableEntity, new
                {
                    message = "ACME サーバーによる DNS-01 検証に失敗しました。",
                    error = "ACME サーバーによる DNS-01 検証に失敗しました。",
                    acmeErrorType = "urn:ietf:params:acme:error:unauthorized",
                    acmeErrorDetail = "Incorrect TXT record found at _acme-challenge.example.com",
                    acmeStatus = "invalid",
                    targetDomain = "example.com",
                    expectedTxtRecordName = "_acme-challenge.example.com",
                    expectedTxtValue = "expected-txt-value",
                    diagnosticLogs = new[]
                    {
                        "[11:00:01Z] 待機オーダーを復元しました",
                        "[11:00:02Z] Authorization ポーリング試行 #1: status=invalid",
                    },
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
        };

        // 1) HTTP 503 概要取得失敗でもサーバー切断扱いにならず「読み込み中...」が解除されること
        await vm.LoadCertificatesAsync();
        vm.IsConnectionLost.Should().BeFalse();
        vm.IsCertificatesLoading.Should().BeFalse();
        vm.FtpsActiveCertName.Should().Be("取得失敗");
        vm.MgmtActiveCertName.Should().Be("取得失敗");
        vm.IsCertFeedbackError.Should().BeTrue();
        vm.CertStatusFeedback.Should().Contain("一時的な取得エラー");

        // 2) DNS-01 検証完了失敗（HTTP 422）でも切断扱いにならず詳細エラーログが表示され、待機状態が維持されること
        vm.UpdatePendingDnsChallenges(
            certId,
            [new DesktopPendingDnsChallenge("example.com", "_acme-challenge.example.com", "expected-txt-value")]);

        await vm.CompleteActivePendingDnsAsync();

        completeCalled.Should().BeTrue();
        vm.IsConnectionLost.Should().BeFalse();
        vm.IsAcmeVerifying.Should().BeFalse();
        vm.IsCertFeedbackError.Should().BeTrue();
        vm.CertStatusFeedback.Should().Contain("DNS-01 検証に失敗しました");
        vm.HasCertErrorDetails.Should().BeTrue();
        vm.CertErrorDetailsText.Should().Contain("urn:ietf:params:acme:error:unauthorized");
        vm.CertErrorDetailsText.Should().Contain("Incorrect TXT record");
        vm.CertErrorDetailsText.Should().Contain("Authorization ポーリング試行 #1");
        vm.HasPendingDnsChallenges.Should().BeTrue();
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
