// ============================================================================
// ファイル名 : CertificateLifecycleHardeningTests.cs
// 機能概要   : TLS 証明書の適用状態整合・フルチェーン自動移行・同一証明書上書き・既定自己署名切替の回帰テスト
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [CertificateLifecycleHardeningTests] 同一サムプリント重複適用整合・FTPS チェーン自動移行・上書き確認・既定自己署名切替を検証します。
/// </summary>
public sealed class CertificateLifecycleHardeningTests
{
    /// <summary>
    /// [UT_CERT_HARDEN_001_DuplicateThumbprintAndLegacyActive_ApplyFtpsPreservesOrderAndMgmtSlot]
    /// 同一 SHA-256 サムプリントの重複レコードやレガシー IsActive フラグが存在する状態でも、
    /// 指定 ID への FTPS 適用で他方用途（管理画面）や表示順序が壊れず、再適用・整合性チェック後も解除されないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_HARDEN_001_DuplicateThumbprintAndLegacyActive_ApplyFtpsPreservesOrderAndMgmtSlot()
    {
        using var env = await TestEnv.CreateAsync();
        await using var db = new JinraiFtpdDbContext(env.DbOptions);
        var audit = new AuditLogService(db);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        (X509Certificate2 leaf, _, string keyPem) = CreateLeafAndIntermediateChain("dup.example.com");
        using (leaf)
        {
            string certPem = leaf.ExportCertificatePem();
            string thumb = leaf.GetCertHashString(HashAlgorithmName.SHA256);

            Guid certAId = Guid.CreateVersion7();
            Guid certBId = Guid.CreateVersion7();

            // Cert A: レガシー IsActive=true（個別フラグ未設定）かつ Usage=Both の旧データ相当
            db.Certificates.AddRange(
                new CertificateEntity
                {
                    Id = certAId,
                    Name = "Cert A (Original)",
                    Usage = "Both",
                    SourceType = "Manual",
                    Subject = leaf.Subject,
                    Issuer = leaf.Issuer,
                    DomainsJson = "[\"dup.example.com\"]",
                    CertPem = certPem,
                    PrivateKeyEnc = env.Protector.Protect(keyPem),
                    NotBeforeUtc = now.AddDays(-2),
                    NotAfter = now.AddDays(90),
                    Thumbprint = thumb,
                    IsActive = true,
                    IsActiveForFtps = false,
                    IsActiveForManagement = false,
                    Status = "Active",
                    CreatedAtUtc = now.AddMinutes(-10),
                    UpdatedAtUtc = now.AddMinutes(-10),
                },
                new CertificateEntity
                {
                    Id = certBId,
                    Name = "Cert B (Duplicate)",
                    Usage = "Ftps",
                    SourceType = "Manual",
                    Subject = leaf.Subject,
                    Issuer = leaf.Issuer,
                    DomainsJson = "[\"dup.example.com\"]",
                    CertPem = certPem,
                    PrivateKeyEnc = env.Protector.Protect(keyPem),
                    NotBeforeUtc = now.AddDays(-2),
                    NotAfter = now.AddDays(90),
                    Thumbprint = thumb,
                    IsActive = false,
                    IsActiveForFtps = false,
                    IsActiveForManagement = false,
                    Status = "Inactive",
                    CreatedAtUtc = now.AddMinutes(-5),
                    UpdatedAtUtc = now.AddMinutes(-5),
                });
            await db.SaveChangesAsync();

            CertificatesOverviewResponse before = await env.Orchestrator.BuildOverviewAsync(db);
            Guid[] orderBefore = before.Items.Select(i => i.Id).ToArray();

            // Cert B に対して FTPS 適用を実行
            AcmeOperationOutcome<CertificateDetailDto> apply1 =
                await env.Orchestrator.ApplyCertificateAsync(certBId, "Ftps", db, audit, "superadmin", "127.0.0.1");
            apply1.IsSuccess.Should().BeTrue();

            CertificatesOverviewResponse after1 = await env.Orchestrator.BuildOverviewWithReconcileAsync(
                db, audit, "superadmin", "127.0.0.1", "overview");

            // 1) 行順序が入れ替わらないこと（適用ボタンのグレーアウト誤認防止）
            after1.Items.Select(i => i.Id).ToArray().Should().Equal(orderBefore);

            // 2) Cert B が FTPS 適用中、Cert A が管理画面適用中のまま維持されること
            CertificateDetailDto dtoA1 = after1.Items.Single(i => i.Id == certAId);
            CertificateDetailDto dtoB1 = after1.Items.Single(i => i.Id == certBId);
            dtoB1.IsActiveForFtps.Should().BeTrue();
            dtoB1.IsActiveForManagement.Should().BeFalse();
            dtoB1.Status.Should().Be("Active");
            dtoA1.IsActiveForFtps.Should().BeFalse();
            dtoA1.IsActiveForManagement.Should().BeTrue();
            dtoA1.Status.Should().Be("Active");

            // 3) Cert B へ再度 FTPS 適用＋整合性チェックしても解除されないこと
            AcmeOperationOutcome<CertificateDetailDto> apply2 =
                await env.Orchestrator.ApplyCertificateAsync(certBId, "Ftps", db, audit, "superadmin", "127.0.0.1");
            apply2.IsSuccess.Should().BeTrue();

            CertificatesOverviewResponse after2 = await env.Orchestrator.BuildOverviewWithReconcileAsync(
                db, audit, "superadmin", "127.0.0.1", "overview");
            after2.FallbackTriggered.Should().BeFalse();
            CertificateDetailDto dtoB2 = after2.Items.Single(i => i.Id == certBId);
            dtoB2.IsActiveForFtps.Should().BeTrue();
            dtoB2.Status.Should().Be("Active");
            CertificateDetailDto dtoA2 = after2.Items.Single(i => i.Id == certAId);
            dtoA2.IsActiveForManagement.Should().BeTrue();
            dtoA2.Status.Should().Be("Active");
        }
    }

    /// <summary>
    /// [UT_CERT_HARDEN_002_UpgradeSingleLeafFtpsFile_AutoMigratesToFullChainOnReconcile]
    /// DB のアクティブ FTPS 証明書にフルチェーン（リーフ＋中間証明書）があるにもかかわらず、
    /// ディスク上には旧バージョンの単一リーフ証明書ファイルのみが存在する場合に、
    /// 整合性チェックで自動的に ftps-cert-chain.pem がフルチェーンへ移行されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_HARDEN_002_UpgradeSingleLeafFtpsFile_AutoMigratesToFullChainOnReconcile()
    {
        using var env = await TestEnv.CreateAsync();
        await using var db = new JinraiFtpdDbContext(env.DbOptions);
        var audit = new AuditLogService(db);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        (X509Certificate2 leaf, X509Certificate2 intermediate, string keyPem) = CreateLeafAndIntermediateChain("chain.example.com");
        using (leaf)
        using (intermediate)
        {
            string fullChainPem = $"{leaf.ExportCertificatePem().TrimEnd()}\n{intermediate.ExportCertificatePem().TrimEnd()}\n";
            string thumb = leaf.GetCertHashString(HashAlgorithmName.SHA256);

            Guid certId = Guid.CreateVersion7();
            var entity = new CertificateEntity
            {
                Id = certId,
                Name = "Fullchain FTPS Cert",
                Usage = "Ftps",
                SourceType = "Manual",
                Subject = leaf.Subject,
                Issuer = leaf.Issuer,
                DomainsJson = "[\"chain.example.com\"]",
                CertPem = fullChainPem,
                PrivateKeyEnc = env.Protector.Protect(keyPem),
                NotBeforeUtc = now.AddDays(-2),
                NotAfter = now.AddDays(90),
                Thumbprint = thumb,
                IsActive = true,
                IsActiveForFtps = true,
                IsActiveForManagement = false,
                Status = "Active",
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };
            db.Certificates.Add(entity);
            await db.SaveChangesAsync();

            // v1.9.0 以前の出力を再現（ftps-cert.der と ftps-key.der のみ存在し、ftps-cert-chain.pem は無し）
            using var rsa = RSA.Create();
            rsa.ImportFromPem(keyPem);
            await File.WriteAllBytesAsync(Path.Combine(env.TempDir, "ftps-cert.der"), leaf.Export(X509ContentType.Cert));
            await File.WriteAllBytesAsync(Path.Combine(env.TempDir, "ftps-key.der"), rsa.ExportPkcs8PrivateKey());
            string chainPath = Path.Combine(env.TempDir, "ftps-cert-chain.pem");
            File.Exists(chainPath).Should().BeFalse();

            long genBefore = env.Notifier.LatestSnapshot.Generation;
            CertificateReconcileResult result = await env.Orchestrator.ReconcileActiveCertificatesAsync(
                db, audit, "system:startup", "127.0.0.1", "startup");

            result.FallbackTriggered.Should().BeFalse();
            File.Exists(chainPath).Should().BeTrue("Reconcile によりフルチェーン PEM が自動生成されること");
            string migratedPem = await File.ReadAllTextAsync(chainPath, Encoding.UTF8);
            var migratedCollection = new X509Certificate2Collection();
            migratedCollection.ImportFromPem(migratedPem);
            migratedCollection.Count.Should().Be(2);
            foreach (X509Certificate2 c in migratedCollection) c.Dispose();
            env.Notifier.LatestSnapshot.Generation.Should().BeGreaterThan(genBefore);
        }
    }

    /// <summary>
    /// [UT_CERT_HARDEN_003_DuplicateImportApi_Returns409AndOverwriteReappliesRuntimeAndAudit]
    /// 同一サムプリントの手動インポートが overwriteExisting=false で HTTP 409（DUPLICATE_CERTIFICATE）を返し、
    /// overwriteExisting=true で既存レコードを上書き更新・適用中ランタイムへ即時再反映・監査ログ記録することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_HARDEN_003_DuplicateImportApi_Returns409AndOverwriteReappliesRuntimeAndAudit()
    {
        await using var api = await ApiHostEnv.StartAsync();
        (X509Certificate2 leaf, X509Certificate2 inter, string keyPem) = CreateLeafAndIntermediateChain("overwrite.example.com");
        using (leaf)
        using (inter)
        {
            string singlePem = leaf.ExportCertificatePem();
            string fullChainPem = $"{singlePem.TrimEnd()}\n{inter.ExportCertificatePem().TrimEnd()}\n";

            // 1) 初回インポート（単一リーフ、FTPS/管理画面両方へ適用）
            using HttpResponseMessage createResp = await api.Client.PostAsync(
                "/api/v1/certificates",
                JsonContent(new
                {
                    name = "Initial Leaf Cert",
                    usage = "Both",
                    certPem = singlePem,
                    privateKeyPem = keyPem,
                    isActive = true,
                }));
            createResp.StatusCode.Should().Be(HttpStatusCode.Created);
            Guid createdId = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

            // 2) 同一証明書（フルチェーン補完版）を overwriteExisting=false で送信 -> 409 Conflict
            using HttpResponseMessage conflictResp = await api.Client.PostAsync(
                "/api/v1/certificates",
                JsonContent(new
                {
                    name = "Expanded Fullchain Cert",
                    usage = "Both",
                    certPem = fullChainPem,
                    privateKeyPem = keyPem,
                    isActive = true,
                    overwriteExisting = false,
                }));
            conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            using JsonDocument conflictDoc = JsonDocument.Parse(await conflictResp.Content.ReadAsStringAsync());
            conflictDoc.RootElement.GetProperty("code").GetString().Should().Be("DUPLICATE_CERTIFICATE");
            conflictDoc.RootElement.GetProperty("existingCertificateId").GetGuid().Should().Be(createdId);
            conflictDoc.RootElement.GetProperty("existingCertificateName").GetString().Should().Be("Initial Leaf Cert");
            conflictDoc.RootElement.GetProperty("isActiveForFtps").GetBoolean().Should().BeTrue();
            conflictDoc.RootElement.GetProperty("isActiveForManagement").GetBoolean().Should().BeTrue();
            conflictDoc.RootElement.GetProperty("existingChainCount").GetInt32().Should().Be(1);
            conflictDoc.RootElement.GetProperty("incomingChainCount").GetInt32().Should().Be(2);

            using (IServiceScope scope = api.App.Services.CreateScope())
            {
                JinraiFtpdDbContext db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                (await db.Certificates.CountAsync()).Should().Be(1, "409 時は重複レコードを作成しないこと");
            }

            // 3) overwriteExisting=true で上書き更新 -> 200 OK & ランタイム再適用 & 監査ログ記録
            using HttpResponseMessage overwriteResp = await api.Client.PostAsync(
                "/api/v1/certificates",
                JsonContent(new
                {
                    name = "Expanded Fullchain Cert",
                    usage = "Both",
                    certPem = fullChainPem,
                    privateKeyPem = keyPem,
                    isActive = true,
                    overwriteExisting = true,
                    overwriteCertificateId = createdId,
                }));
            overwriteResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using JsonDocument owDoc = JsonDocument.Parse(await overwriteResp.Content.ReadAsStringAsync());
            owDoc.RootElement.GetProperty("overwritten").GetBoolean().Should().BeTrue();
            owDoc.RootElement.GetProperty("reappliedFtps").GetBoolean().Should().BeTrue();
            owDoc.RootElement.GetProperty("reappliedManagement").GetBoolean().Should().BeTrue();
            owDoc.RootElement.GetProperty("managementCertSwitched").GetBoolean().Should().BeTrue();

            string chainPath = Path.Combine(api.TempDir, "ftps-cert-chain.pem");
            TlsCertificateHelper.CountUniquePemCertificates(await File.ReadAllTextAsync(chainPath, Encoding.UTF8))
                .Should().Be(2);

            using (IServiceScope scope = api.App.Services.CreateScope())
            {
                JinraiFtpdDbContext db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                (await db.Certificates.CountAsync()).Should().Be(1);
                AuditLogEntity auditLog = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "CERT_MANUAL_OVERWRITE");
                auditLog.Result.Should().Be("Success");
                auditLog.DetailJson.Should().NotContain("PRIVATE KEY");
            }
        }
    }

    /// <summary>
    /// [UT_CERT_HARDEN_004_FallbackSelfSignedApi_EnforcesRbacClearsFlagsAndAllowsDelete]
    /// POST /api/v1/certificates/fallback-self-signed が SuperAdmin 専用 RBAC を強制し、
    /// Ftps / ManagementHttps / Both 切替・冪等性・元証明書の削除可能化・監査ログ記録を満たすことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_HARDEN_004_FallbackSelfSignedApi_EnforcesRbacClearsFlagsAndAllowsDelete()
    {
        await using var api = await ApiHostEnv.StartAsync();

        // Operator / Auditor は 403 Forbidden
        foreach (string role in new[] { ManagementRbac.RoleOperator, ManagementRbac.RoleAuditor })
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/certificates/fallback-self-signed")
            {
                Content = JsonContent(new { target = "Ftps" }),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", api.IssueToken(role));
            using HttpResponseMessage forb = await api.Client.SendAsync(req);
            forb.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (X509Certificate2 leaf, _, string keyPem) = CreateLeafAndIntermediateChain("fallback.example.com");
        using (leaf)
        {
            using HttpResponseMessage createResp = await api.Client.PostAsync(
                "/api/v1/certificates",
                JsonContent(new
                {
                    name = "Single Active Cert",
                    usage = "Both",
                    certPem = leaf.ExportCertificatePem(),
                    privateKeyPem = keyPem,
                    isActive = true,
                }));
            createResp.StatusCode.Should().Be(HttpStatusCode.Created);
            Guid certId = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

            // FTPS のみ自己署名へ戻す
            using HttpResponseMessage ftpsResp = await api.Client.PostAsync(
                "/api/v1/certificates/fallback-self-signed",
                JsonContent(new { target = "Ftps" }));
            ftpsResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using (JsonDocument d = JsonDocument.Parse(await ftpsResp.Content.ReadAsStringAsync()))
            {
                d.RootElement.GetProperty("appliedFtps").GetBoolean().Should().BeTrue();
                d.RootElement.GetProperty("appliedManagement").GetBoolean().Should().BeFalse();
                d.RootElement.GetProperty("managementCertSwitched").GetBoolean().Should().BeFalse();
            }

            // 管理画面側も自己署名へ戻す（冪等性チェックを兼ねて Both を再実行）
            using HttpResponseMessage mgmtResp = await api.Client.PostAsync(
                "/api/v1/certificates/fallback-self-signed",
                JsonContent(new { target = "ManagementHttps" }));
            mgmtResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using (JsonDocument d = JsonDocument.Parse(await mgmtResp.Content.ReadAsStringAsync()))
            {
                d.RootElement.GetProperty("appliedManagement").GetBoolean().Should().BeTrue();
                d.RootElement.GetProperty("managementCertSwitched").GetBoolean().Should().BeTrue();
            }

            using HttpResponseMessage idempResp = await api.Client.PostAsync(
                "/api/v1/certificates/fallback-self-signed",
                JsonContent(new { target = "Both" }));
            idempResp.StatusCode.Should().Be(HttpStatusCode.OK);

            // 元証明書のフラグが解除され、削除可能になっていること
            using HttpResponseMessage delResp = await api.Client.DeleteAsync($"/api/v1/certificates/{certId}");
            delResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

            using (IServiceScope scope = api.App.Services.CreateScope())
            {
                JinraiFtpdDbContext db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                (await db.AuditLogs.CountAsync(a => a.Action == "CERT_FALLBACK_SELF_SIGNED")).Should().Be(3);
                (await db.Certificates.CountAsync()).Should().Be(0);
            }
        }
    }

    private static StringContent JsonContent(object body)
        => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static (X509Certificate2 Leaf, X509Certificate2 Intermediate, string LeafKeyPem) CreateLeafAndIntermediateChain(string dnsName)
    {
        using var rootKey = RSA.Create(2048);
        var rootReq = new CertificateRequest("CN=Test Root CA", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using X509Certificate2 rootCert = rootReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-60), DateTimeOffset.UtcNow.AddYears(10));

        using var interKey = RSA.Create(2048);
        var interReq = new CertificateRequest("CN=Test Intermediate CA", interKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        interReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        byte[] interRaw = interReq.Create(rootCert, DateTimeOffset.UtcNow.AddDays(-30), DateTimeOffset.UtcNow.AddYears(5), [1, 2, 3, 4]).RawData;
        X509Certificate2 interCertWithKey = X509CertificateLoader.LoadCertificate(interRaw).CopyWithPrivateKey(interKey);
        X509Certificate2 interCertPublic = X509CertificateLoader.LoadCertificate(interRaw);

        using var leafKey = RSA.Create(2048);
        var leafReq = new CertificateRequest($"CN={dnsName}", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(dnsName);
        leafReq.CertificateExtensions.Add(san.Build());
        using X509Certificate2 leafOnly = leafReq.Create(interCertWithKey, DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(90), [5, 6, 7, 8]);
        interCertWithKey.Dispose();
        return (X509CertificateLoader.LoadCertificate(leafOnly.RawData), interCertPublic, leafKey.ExportPkcs8PrivateKeyPem());
    }

    private sealed class RecordingSettingsNotifier : IServerSettingsRuntimeNotifier
    {
        public ServerSettingsRuntimeSnapshot LatestSnapshot { get; private set; } = ServerSettingsRuntimeSnapshot.CreateDefault(1);
        public ServerSettingsRuntimeSnapshot? GetCurrentSnapshot() => LatestSnapshot;
        public Task NotifySettingsUpdatedAsync(ServerSettingsRuntimeSnapshot snapshot, CancellationToken ct = default)
        {
            LatestSnapshot = snapshot;
            return Task.CompletedTask;
        }
    }

    private sealed class TestEnv : IDisposable
    {
        public string TempDir { get; }
        public DbContextOptions<JinraiFtpdDbContext> DbOptions { get; }
        public CertificateSecretProtector Protector { get; }
        public ManagementCertificateHolder MgmtHolder { get; }
        public RecordingSettingsNotifier Notifier { get; }
        public TlsCertificateRuntimeService RuntimeService { get; }
        public AcmeCertificateOrchestrator Orchestrator { get; }

        private TestEnv(string tempDir, DbContextOptions<JinraiFtpdDbContext> dbOptions)
        {
            TempDir = tempDir;
            DbOptions = dbOptions;
            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "1.9.1", tempDir, DateTimeOffset.UtcNow);
            Protector = new CertificateSecretProtector(runtimeInfo);
            MgmtHolder = new ManagementCertificateHolder();
            Notifier = new RecordingSettingsNotifier();
            RuntimeService = new TlsCertificateRuntimeService(runtimeInfo, MgmtHolder, Notifier);
            Orchestrator = new AcmeCertificateOrchestrator(
                new AcmeV2Client(),
                new AcmeChallengeStore(),
                Protector,
                RuntimeService,
                TimeProvider.System);
        }

        public static async Task<TestEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-cert-harden-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            await using var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
            return new TestEnv(tempDir, options);
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(TempDir))
            {
                try { Directory.Delete(TempDir, recursive: true); } catch { }
            }
        }
    }

    private sealed class ApiHostEnv : IAsyncDisposable
    {
        public string TempDir { get; }
        public WebApplication App { get; }
        public HttpClient Client { get; }
        private readonly ManagementSessionService _sessions;

        private ApiHostEnv(string tempDir, WebApplication app, HttpClient client, ManagementSessionService sessions)
        {
            TempDir = tempDir;
            App = app;
            Client = client;
            _sessions = sessions;
        }

        public static async Task<ApiHostEnv> StartAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-cert-api-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Production",
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.9.1", tempDir, DateTimeOffset.UtcNow));
            builder.Services.AddSingleton<IServerSettingsRuntimeNotifier, RecordingSettingsNotifier>();
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite($"Data Source={dbPath}"));
            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
            {
                JinraiFtpdDbContext db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            string baseUrl = app.Urls.First();
            ManagementSessionService sessions = app.Services.GetRequiredService<ManagementSessionService>();
            AdminSessionInfo superSession = sessions.CreateSession(Guid.CreateVersion7(), "superadmin", ManagementRbac.RoleSuperAdmin);
            var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", superSession.Token);

            return new ApiHostEnv(tempDir, app, client, sessions);
        }

        public string IssueToken(string role)
            => _sessions.CreateSession(Guid.CreateVersion7(), role.ToLowerInvariant(), role).Token;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(TempDir))
            {
                try { Directory.Delete(TempDir, recursive: true); } catch { }
            }
        }
    }
}
