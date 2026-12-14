// ============================================================================
// ファイル名 : AcmeWizardDraftTests.cs
// 機能概要   : SCR-041 ウィザードドラフトの SQLite 暗号化永続化・再起動後復元・完了/中止クリア・Desktop ViewModel 自動保存を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Core;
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
/// [AcmeWizardDraftTests] ACME ウィザードドラフト永続化サービス、SQLite 暗号化保護、および Desktop ViewModel 連携を検証します。
/// </summary>
public sealed class AcmeWizardDraftTests
{
    /// <summary>
    /// [UT_DRAFT_001_SqliteUpsertEncryptsSecretsAndSurvivesRestart] SQLite への保存・上書き・再起動相当後の復元・平文非保存・完了時クリア＆EAB再利用を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DRAFT_001_SqliteUpsertEncryptsSecretsAndSurvivesRestart()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-draft-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
        string connStr = $"Data Source={dbPath}";

        try
        {
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite(connStr)
                .Options;

            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow);
            var protector1 = new CertificateSecretProtector(runtimeInfo);
            var svc1 = new AcmeWizardDraftService(protector1, TimeProvider.System);

            await using (var db1 = new JinraiFtpdDbContext(options))
            {
                await db1.Database.EnsureCreatedAsync();
                await db1.EnsureSqliteSchemaColumnsAsync();

                AcmeWizardDraftResponse empty = await svc1.GetDraftAsync(db1);
                empty.HasDraft.Should().BeFalse();

                // Step 2 入力＋ZeroSSL EAB 保存
                var payload = new AcmeWizardPayloadDto(
                    AcmeProvider: "ZeroSSL",
                    Usage: "Both",
                    CertName: "ZeroSSL Draft Cert",
                    Email: "admin@example.com",
                    DomainsText: "*.example.com, example.com",
                    ChallengeType: "Dns01Manual",
                    HookSelectedTemplate: "TeraTermDns01",
                    HookTeraTermHost: "10.0.0.5",
                    HookTeraTermPasswordFilePath: @"C:\JinraiFTPD\scripts\passwd.dat");

                AcmeWizardDraftSaveResponse saveRes = await svc1.UpsertDraftAsync(
                    db1,
                    new AcmeWizardDraftUpsertRequest(2, payload, "eab-kid-secret-1", "eab-hmac-super-secret-value"));
                saveRes.UpdatedAtUtc.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

                // Step 3 へ上書き更新
                await svc1.UpsertDraftAsync(
                    db1,
                    new AcmeWizardDraftUpsertRequest(3, payload with { CertName = "Updated Cert Name" }, "eab-kid-secret-1", "eab-hmac-super-secret-value"));

                // DNS-01 手動待機状態を DB へ保存
                var pendingCert = new CertificateEntity
                {
                    Id = Guid.CreateVersion7(),
                    Name = "Updated Cert Name",
                    Usage = "Both",
                    SourceType = "Acme",
                    AcmeProvider = "ZeroSSL",
                    AcmeDirectoryUrl = TlsCertificateHelper.ZeroSslDirectoryUrl,
                    AcmeAccountEmail = "admin@example.com",
                    AcmeAccountKeyPem = protector1.Protect("FAKE-TEMP-ACCOUNT-PEM"),
                    AcmeAccountUrl = "https://acme.zerossl.com/v2/DV90/acct/1",
                    AcmeEabKid = "eab-kid-secret-1",
                    AcmeEabHmacKey = protector1.Protect("eab-hmac-super-secret-value"),
                    DomainsJson = JsonSerializer.Serialize(new[] { "*.example.com", "example.com" }),
                    ChallengeType = "Dns01Manual",
                    PendingOrderJson = JsonSerializer.Serialize(new
                    {
                        OrderUrl = "https://acme.zerossl.com/order/1",
                        FinalizeUrl = "https://acme.zerossl.com/finalize/1",
                        Challenges = new[]
                        {
                            new
                            {
                                Domain = "*.example.com",
                                RecordName = "_acme-challenge.example.com",
                                TxtValue = "txt-val-wildcard",
                                AuthorizationUrl = "https://acme.zerossl.com/authz/1",
                                ChallengeUrl = "https://acme.zerossl.com/chall/1",
                            },
                        },
                    }),
                    Status = "PendingChallenge",
                };
                db1.Certificates.Add(pendingCert);
                await db1.SaveChangesAsync();
                await svc1.SavePendingDnsToDraftAsync(db1, pendingCert, pendingCert.PendingOrderJson);

                // DB 生データが平文ではなく AES-256-GCM ("enc:v1:") で保護されていること
                AcmeWizardDraftEntity rawRow = await db1.AcmeWizardDrafts.AsNoTracking().FirstAsync();
                rawRow.ProtectedEabKid.Should().StartWith("enc:v1:").And.NotContain("eab-kid-secret-1");
                rawRow.ProtectedEabHmacKey.Should().StartWith("enc:v1:").And.NotContain("eab-hmac-super-secret-value");
                rawRow.PendingChallengeJson.Should().StartWith("enc:v1:").And.NotContain("FAKE-TEMP-ACCOUNT-PEM");
                rawRow.WizardPayloadJson.Should().NotContain("eab-hmac-super-secret-value");
            }

            // サーバー再起動相当: 新しい DbContext / Protector / DraftService インスタンスで復元検証
            var protector2 = new CertificateSecretProtector(runtimeInfo);
            var svc2 = new AcmeWizardDraftService(protector2, TimeProvider.System);
            await using (var db2 = new JinraiFtpdDbContext(options))
            {
                AcmeWizardDraftResponse restored = await svc2.GetDraftAsync(db2);
                restored.HasDraft.Should().BeTrue();
                restored.CurrentStep.Should().Be(4);
                restored.Payload.Should().NotBeNull();
                restored.Payload!.CertName.Should().Be("Updated Cert Name");
                restored.Payload.AcmeProvider.Should().Be("ZeroSSL");
                restored.Payload.HookTeraTermHost.Should().Be("10.0.0.5");
                restored.Payload.HookTeraTermPasswordFilePath.Should().Be(@"C:\JinraiFTPD\scripts\passwd.dat");
                restored.EabKid.Should().Be("eab-kid-secret-1");
                restored.EabHmacKey.Should().Be("eab-hmac-super-secret-value");
                restored.PendingCertificateId.Should().NotBeNull();
                restored.PendingDnsChallenges.Should().ContainSingle(c => c.TxtValue == "txt-val-wildcard");

                // 証明書取得完了時はアクティブドラフトがクリアされつつ再利用 ZeroSSL EAB は保持されること
                await svc2.ClearActiveDraftOnCompletionAsync(db2, "eab-kid-secret-1", "eab-hmac-super-secret-value");

                AcmeWizardDraftResponse afterComplete = await svc2.GetDraftAsync(db2);
                afterComplete.HasDraft.Should().BeFalse();
                afterComplete.HasSavedZeroSslEab.Should().BeTrue();
                afterComplete.SavedZeroSslEabKid.Should().Be("eab-kid-secret-1");
                afterComplete.SavedZeroSslEabHmacKey.Should().Be("eab-hmac-super-secret-value");
            }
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
    /// [UT_DRAFT_002_AbortDraftAsync_ClearsDraftPendingCertAndLogsAuditSafely] 「ウィザードを中止」時にドラフトと未完了 DNS-01 証明書が削除され、秘密値なしで監査ログ記録されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DRAFT_002_AbortDraftAsync_ClearsDraftPendingCertAndLogsAuditSafely()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-abort-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
        string connStr = $"Data Source={dbPath}";

        try
        {
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite(connStr)
                .Options;
            var protector = new CertificateSecretProtector(new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", tempDir, DateTimeOffset.UtcNow));
            var svc = new AcmeWizardDraftService(protector, TimeProvider.System);

            await using var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            var audit = new AuditLogService(db);

            await svc.UpsertDraftAsync(
                db,
                new AcmeWizardDraftUpsertRequest(3, new AcmeWizardPayloadDto(CertName: "Abort Me"), "kid-secret", "hmac-secret-never-logged"));

            var pendingCert = new CertificateEntity
            {
                Id = Guid.CreateVersion7(),
                Name = "Pending Abort Cert",
                Usage = "Ftps",
                SourceType = "Acme",
                Status = "PendingChallenge",
                PendingOrderJson = """{"OrderUrl":"https://ca/o","FinalizeUrl":"https://ca/f","Challenges":[]}""",
            };
            db.Certificates.Add(pendingCert);
            await db.SaveChangesAsync();
            await svc.SavePendingDnsToDraftAsync(db, pendingCert, pendingCert.PendingOrderJson);

            bool aborted = await svc.AbortDraftAsync(db, audit, "superadmin", "127.0.0.1");
            aborted.Should().BeTrue();

            (await db.AcmeWizardDrafts.CountAsync()).Should().Be(0);
            (await db.Certificates.Where(c => c.Status == "PendingChallenge").CountAsync()).Should().Be(0);

            AuditLogEntity log = await db.AuditLogs.OrderByDescending(l => l.OccurredAt).FirstAsync();
            log.Action.Should().Be("CERT_ACME_WIZARD_ABORT");
            log.Result.Should().Be("Success");
            log.DetailJson.Should().NotContain("hmac-secret-never-logged").And.NotContain("kid-secret");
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
    /// [UT_DRAFT_003_DesktopViewModel_RestoresAutoSavesAndAbortsCleanly] Desktop ViewModel におけるドラフト復元（BIND9 含む）・デバウンス自動保存（API キー非送信）・中止リセットを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DRAFT_003_DesktopViewModel_RestoresAutoSavesAndAbortsCleanly()
    {
        Guid pendingCertId = Guid.CreateVersion7();
        string? lastPutBody = null;
        int putCount = 0;
        int deleteCount = 0;

        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/acme/wizard-draft")
            {
                var dto = new DesktopAcmeWizardDraftResponse(
                    HasDraft: true,
                    CurrentStep: 3,
                    Payload: new DesktopAcmeWizardPayload(
                        AcmeProvider: "ZeroSSL",
                        Usage: "Both",
                        CertName: "Restored Wizard",
                        Email: "ops@example.com",
                        DomainsText: "*.example.com",
                        ChallengeType: "Dns01Manual",
                        IsHookBuilderMode: true,
                        HookTeraTermHost: "192.168.50.10",
                        HookTeraTermPasswordFilePath: @"D:\JinraiFTPD\passwd.dat"),
                    EabKid: "restored-kid",
                    EabHmacKey: "restored-hmac",
                    PendingCertificateId: pendingCertId,
                    PendingDnsChallenges:
                    [
                        new DesktopPendingDnsChallenge("*.example.com", "_acme-challenge.example.com", "txt-pending-123"),
                    ],
                    UpdatedAtUtc: new DateTimeOffset(2026, 12, 6, 10, 30, 0, TimeSpan.Zero),
                    HasSavedZeroSslEab: true,
                    SavedZeroSslEabKid: "restored-kid",
                    SavedZeroSslEabHmacKey: "restored-hmac");

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(dto), Encoding.UTF8, "application/json"),
                };
            }

            if (req.Method == HttpMethod.Put && path == "/api/v1/certificates/acme/wizard-draft")
            {
                putCount++;
                lastPutBody = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : null;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        JsonSerializer.Serialize(new { updatedAtUtc = DateTimeOffset.UtcNow }),
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            if (req.Method == HttpMethod.Delete && path == "/api/v1/certificates/acme/wizard-draft")
            {
                deleteCount++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"aborted":true,"cleared":true}""", Encoding.UTF8, "application/json"),
                };
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/certificates/overview")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"activeFtps":null,"activeManagement":null,"items":[]}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var api = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(api)
        {
            AcmeDraftAutoSaveDebounceDelay = TimeSpan.FromMilliseconds(25),
        };

        // 1) ドラフト復元（ステップ・フォーム・EAB・DNS-01 待機パネル・BIND9 形式・再開バナー）
        await vm.LoadAcmeWizardDraftAsync();
        vm.AcmeWizardStep.Should().Be(3);
        vm.AcmeProvider.Should().Be("ZeroSSL");
        vm.AcmeCertName.Should().Be("Restored Wizard");
        vm.AcmeEmail.Should().Be("ops@example.com");
        vm.AcmeEabKid.Should().Be("restored-kid");
        vm.AcmeEabHmacKey.Should().Be("restored-hmac");
        vm.HookTeraTermHost.Should().Be("192.168.50.10");
        vm.HookTeraTermPasswordFilePath.Should().Be(@"D:\JinraiFTPD\passwd.dat");
        vm.HasPendingDnsChallenges.Should().BeTrue();
        vm.PendingDnsBind9ZoneText.Should().Be("_acme-challenge.example.com. 60 IN TXT \"txt-pending-123\"");
        vm.HasAcmeWizardResumeBanner.Should().BeTrue();
        vm.AcmeWizardResumeBannerText.Should().Contain("前回の作業途中から再開しています");
        vm.HasSavedZeroSslEab.Should().BeTrue();

        // 復元直後は不要な自動 PUT が走っていないこと
        putCount.Should().Be(0);

        // 2) ZeroSSL API キー入力だけでは自動保存へ送信されず、他入力変更でデバウンス自動保存されること
        vm.ZeroSslApiKey = "NEVER-PERSIST-THIS-API-KEY";
        await Task.Delay(70);
        putCount.Should().Be(0);

        vm.AcmeCertName = "Modified After Resume";
        await Task.Delay(150);
        putCount.Should().Be(1);
        lastPutBody.Should().Contain("Modified After Resume").And.NotContain("NEVER-PERSIST-THIS-API-KEY");

        // 3) ウィザードを中止確認 -> DELETE 送信＆Step 1 初期状態へリセットされること
        vm.RequestAbortAcmeWizardCommand.Execute(null);
        vm.IsAcmeWizardAbortConfirmOpen.Should().BeTrue();
        await vm.ConfirmAbortAcmeWizardCommand.ExecuteAsync(null);

        deleteCount.Should().Be(1);
        vm.IsAcmeWizardAbortConfirmOpen.Should().BeFalse();
        vm.AcmeWizardStep.Should().Be(1);
        vm.AcmeProvider.Should().Be("LetsEncrypt");
        vm.AcmeCertName.Should().BeEmpty();
        vm.AcmeEmail.Should().BeEmpty();
        vm.AcmeEabKid.Should().BeEmpty();
        vm.AcmeEabHmacKey.Should().BeEmpty();
        vm.HasPendingDnsChallenges.Should().BeFalse();
        vm.HasAcmeWizardResumeBanner.Should().BeFalse();
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }
}

