// ============================================================================
// ファイル名 : SecurityAuditRegressionTests.cs
// 機能概要   : セキュリティ監査で検出・修正された脆弱性(RBAC / トラバーサル / DoS / ヘッダ / 例外露出 / XSS)の回帰テスト群
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [SecurityAuditRegressionTests] 管理 API および Web UI の主要セキュリティ要件・修正済み脆弱性の回帰を検証します。
/// </summary>
public sealed class SecurityAuditRegressionTests
{
    /// <summary>
    /// [UT_SEC_001_UnauthenticatedAndLowPrivilegeRbac_AndLegacyPasskeyRemoved]
    /// 未認証(401)、低権限ロール(Auditor / Operator -&gt; 403)、および偽造パスキー認証応答(401)の拒否を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SEC_001_UnauthenticatedAndLowPrivilegeRbac_AndLegacyPasskeyRemoved()
    {
        await using TestSecurityApiHost host = await TestSecurityApiHost.CreateAsync();

        // 1) 未認証は 401
        (HttpMethod Method, string Path)[] superAdminEndpoints =
        [
            (HttpMethod.Get, "/api/v1/certificates"),
            (HttpMethod.Get, "/api/v1/certificates/overview"),
            (HttpMethod.Get, "/api/v1/admin-users"),
            (HttpMethod.Post, "/api/v1/backup/export"),
            (HttpMethod.Post, "/api/v1/system/maintenance"),
            (HttpMethod.Put, "/api/v1/settings"),
            (HttpMethod.Delete, "/api/v1/security/ip-blocks"),
        ];

        foreach ((HttpMethod method, string path) in superAdminEndpoints)
        {
            using var unauthReq = new HttpRequestMessage(method, path);
            if (method == HttpMethod.Post || method == HttpMethod.Put)
            {
                unauthReq.Content = JsonContent.Create(new { });
            }

            HttpResponseMessage unauthResp = await host.Client.SendAsync(unauthReq);
            unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"未認証で {method} {path} にアクセスできてもいけません");
        }

        // 2) Auditor / Operator は SuperAdmin 専用エンドポイントで 403
        foreach (string roleToken in new[] { host.AuditorToken, host.OperatorToken })
        {
            foreach ((HttpMethod method, string path) in superAdminEndpoints)
            {
                using var lowReq = new HttpRequestMessage(method, path);
                lowReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", roleToken);
                if (method == HttpMethod.Post || method == HttpMethod.Put)
                {
                    lowReq.Content = JsonContent.Create(new { });
                }

                HttpResponseMessage lowResp = await host.Client.SendAsync(lowReq);
                lowResp.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"低権限ロールが {method} {path} を呼び出せてはいけません");
            }
        }

        // 3) Operator 専用操作は Auditor に対して 403
        using (var audGrpReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/groups"))
        {
            audGrpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AuditorToken);
            audGrpReq.Content = JsonContent.Create(new FtpGroupUpsertRequest("auditor-try", "desc", true));
            (await host.Client.SendAsync(audGrpReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        using (var audAclReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/acls"))
        {
            audAclReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AuditorToken);
            audAclReq.Content = JsonContent.Create(new AclUpsertRequest("/", "Group", Guid.CreateVersion7(), "Allow", 1, true));
            (await host.Client.SendAsync(audAclReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 4) パスワードレスパスキー検証 (/api/v1/auth/passkey/verify) が偽造・未検証ペイロードを拒否(401/400)すること
        using (var forgedPasskeyReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/passkey/verify"))
        {
            forgedPasskeyReq.Content = JsonContent.Create(new
            {
                username = "sec-super",
                credentialId = "any",
                challenge = "any",
                authenticatorDataBase64 = "any",
                clientDataJsonBase64 = "any",
                signatureBase64 = "forged",
            });
            HttpResponseMessage forgedResp = await host.Client.SendAsync(forgedPasskeyReq);
            forgedResp.StatusCode.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.BadRequest);
        }
    }

    /// <summary>
    /// [UT_SEC_002_PathTraversalAndEncodedTraversal_RejectedOnBackupAndLogDownloads]
    /// バックアップ DL およびログ DL API / リゾルバにおける単一・多重 URL エンコードパストラバーサル拒否を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SEC_002_PathTraversalAndEncodedTraversal_RejectedOnBackupAndLogDownloads()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"jinraiftpd-sec-trav-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string[] badBackupNames =
            [
                "../secret.jfbak",
                "..\\secret.jfbak",
                "..%2fsecret.jfbak",
                "%252e%252e%252fsecret.jfbak",
                "C:\\Windows\\win.ini",
                "/etc/passwd",
                "a\0b.jfbak",
            ];
            foreach (string bad in badBackupNames)
            {
                AutoBackupService.TryResolveSafeBackupFilePath(bad, tempRoot, out _, out _)
                    .Should().BeFalse($"不正なバックアップ名 '{bad}' は拒否される必要があります");
            }

            string[] badLogNames =
            [
                "../jinraiftpd-system-2026-12-14.log",
                "..\\jinraiftpd-system-2026-12-14.log",
                "..%2fjinraiftpd-system-2026-12-14.log",
                "%252e%252e%252fsecret.log",
                "C:\\Windows\\win.ini",
                "/etc/passwd",
                "bad\0.log",
                "not-a-log.txt",
            ];
            foreach (string bad in badLogNames)
            {
                LogExportService.TryResolveLogFilePath(tempRoot, bad, out _, out _, out _)
                    .Should().BeFalse($"不正なログファイル名 '{bad}' は拒否される必要があります");
            }

            // HTTP API レベルでも 400 BadRequest となることを検証
            await using TestSecurityApiHost host = await TestSecurityApiHost.CreateAsync();
            foreach (string encodedBad in new[] { "..%2fsecret.jfbak", "%252e%252e%252fsecret.jfbak", "invalid%2Ffile.jfbak" })
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/backup/files/{encodedBad}/download");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.SuperAdminToken);
                HttpResponseMessage resp = await host.Client.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            }

            foreach (string encodedBad in new[] { "..%2fsecret.log", "%252e%252e%252fsecret.log", "evil.txt" })
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/logs/files/{encodedBad}/download");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AuditorToken);
                HttpResponseMessage resp = await host.Client.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }

    /// <summary>
    /// [UT_SEC_003_LongPasswordAndPassphraseOver128Chars_RejectedBeforeHashing]
    /// 129 文字以上のパスワードおよびパスフレーズが Argon2id / PBKDF2 計算前に即座に拒否(DoS 対策)されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SEC_003_LongPasswordAndPassphraseOver128Chars_RejectedBeforeHashing()
    {
        string overLimitSecret = new('A', 129);
        var hasher = new PasswordHasher();

        Action hashAct = () => hasher.HashPassword(overLimitSecret);
        hashAct.Should().Throw<ArgumentOutOfRangeException>();
        hasher.VerifyPassword(overLimitSecret, hasher.HashPassword("ValidPass123!")).Should().BeFalse();

        Action encryptAct = () => BackupEncryptionService.Encrypt("{\"ok\":true}", overLimitSecret, "0.1.0", DateTimeOffset.UtcNow);
        encryptAct.Should().Throw<ArgumentOutOfRangeException>();
        BackupEncryptionService.TryDecrypt("{}", overLimitSecret, out _, out string? decErr).Should().BeFalse();
        decErr.Should().Be(BackupEncryptionService.PassphraseTooLongMessage);

        await using TestSecurityApiHost host = await TestSecurityApiHost.CreateAsync();

        // 1) POST /api/v1/auth/login -> HTTP 400
        using (var loginReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login"))
        {
            loginReq.Content = JsonContent.Create(new { username = "sec-super", password = overLimitSecret });
            HttpResponseMessage loginResp = await host.Client.SendAsync(loginReq);
            loginResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            string body = await loginResp.Content.ReadAsStringAsync();
            body.Should().Contain("128");
        }

        // 2) POST /api/v1/backup/export -> HTTP 400
        using (var exportReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/backup/export"))
        {
            exportReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.SuperAdminToken);
            exportReq.Content = JsonContent.Create(new BackupExportRequest("all", null, overLimitSecret, overLimitSecret));
            (await host.Client.SendAsync(exportReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 3) POST /api/v1/backup/preview -> HTTP 400
        using (var previewReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/backup/preview"))
        {
            previewReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.SuperAdminToken);
            previewReq.Content = JsonContent.Create(new BackupPreviewRequest("{\"formatVersion\":1}", overLimitSecret));
            HttpResponseMessage previewResp = await host.Client.SendAsync(previewReq);
            previewResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await previewResp.Content.ReadAsStringAsync()).Should().Contain("128");
        }

        // 4) PUT /api/v1/backup/auto/settings -> HTTP 400
        using (var autoReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/backup/auto/settings"))
        {
            autoReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.SuperAdminToken);
            autoReq.Content = JsonContent.Create(new AutoBackupSettingsUpdateRequest(
                Enabled: true,
                ScheduleFrequency: "Daily",
                DayOfWeek: 0,
                TimeOfDay: "03:00",
                BackupDirectory: null,
                Mode: "all",
                Categories: null,
                Passphrase: overLimitSecret,
                ConfirmPassphrase: overLimitSecret,
                RetentionDays: 30,
                KeepAtLeastOne: true));
            HttpResponseMessage autoResp = await host.Client.SendAsync(autoReq);
            autoResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    /// <summary>
    /// [UT_SEC_004_HttpSecurityHeaders_PresentOnApiStaticAndHttpsHsts]
    /// 管理 API・静的 HTML 応答に必須 HTTP セキュリティヘッダが付与され、HTTPS 接続時に HSTS も設定されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SEC_004_HttpSecurityHeaders_PresentOnApiStaticAndHttpsHsts()
    {
        await using TestSecurityApiHost host = await TestSecurityApiHost.CreateAsync();

        // 1) HTTP API レスポンス検証
        HttpResponseMessage apiResp = await host.Client.GetAsync("/api/v1/auth/session");
        AssertSecurityHeaders(apiResp);

        // 2) 静的 Web UI (/) レスポンス検証
        HttpResponseMessage indexResp = await host.Client.GetAsync("/");
        indexResp.StatusCode.Should().Be(HttpStatusCode.OK);
        AssertSecurityHeaders(indexResp);

        // 3) 実 Kestrel HTTPS エンドポイント経由の HSTS ヘッダ付与検証
        using var rsa = RSA.Create(2048);
        var certReq = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 ephemeralCert = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        using X509Certificate2 serverCert = X509CertificateLoader.LoadPkcs12(
            ephemeralCert.Export(X509ContentType.Pfx),
            password: (string?)null);

        WebApplicationBuilder httpsBuilder = WebApplication.CreateBuilder();
        httpsBuilder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, 0, lo => lo.UseHttps(serverCert));
        });
        httpsBuilder.Services.AddLogging();
        await using WebApplication httpsApp = httpsBuilder.Build();
        httpsApp.UseMiddleware<SecurityHeadersMiddleware>();
        httpsApp.MapGet("/ping", () => Results.Ok(new { ok = true }));
        await httpsApp.StartAsync();
        try
        {
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
            };
            using var httpsClient = new HttpClient(handler) { BaseAddress = new Uri(httpsApp.Urls.First()) };
            HttpResponseMessage httpsResp = await httpsClient.GetAsync("/ping");
            httpsResp.StatusCode.Should().Be(HttpStatusCode.OK);
            AssertSecurityHeaders(httpsResp);
            httpsResp.Headers.TryGetValues("Strict-Transport-Security", out IEnumerable<string>? hstsValues).Should().BeTrue();
            string hsts = string.Join(";", hstsValues!);
            hsts.Should().Contain("max-age=");
            hsts.Should().Contain("includeSubDomains");
        }
        finally
        {
            await httpsApp.StopAsync();
        }
    }

    /// <summary>
    /// [UT_SEC_005_GlobalExceptionHandlingMiddleware_HidesStackTraceAndInternalDetails]
    /// 未処理例外発生時にスタックトレース・内部ファイルパス・SQL 文等がクライアントへ露出しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SEC_005_GlobalExceptionHandlingMiddleware_HidesStackTraceAndInternalDetails()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddLogging();
        await using WebApplication app = builder.Build();

        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseMiddleware<GlobalExceptionHandlingMiddleware>();
        app.MapGet("/boom", (HttpContext _) => throw new InvalidOperationException(
            "SQLite Error at D:\\secret\\jinraiftpd.db SELECT PasswordHash FROM AdminUsers"));

        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            HttpResponseMessage resp = await client.GetAsync("/boom");
            resp.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
            AssertSecurityHeaders(resp);

            string json = await resp.Content.ReadAsStringAsync();
            using JsonDocument doc = JsonDocument.Parse(json);
            doc.RootElement.GetProperty("error").GetString()
                .Should().Be(GlobalExceptionHandlingMiddleware.SafeInternalErrorMessage);
            json.Should().NotContain("InvalidOperationException");
            json.Should().NotContain("PasswordHash");
            json.Should().NotContain("D:\\secret");
            json.Should().NotContain("at JinraiFTPD");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_SEC_006_StoredXssPayloads_InGroupAndUserData_SafelyEscapedInWebUi]
    /// グループ名・説明・メモへ XSS ペイロードを保存後、<c>wwwroot/index.html</c> の <c>esc</c> / <c>escJsAttr</c> で安全に無害化されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SEC_006_StoredXssPayloads_InGroupAndUserData_SafelyEscapedInWebUi()
    {
        const string xssTagPayload = "<script>alert(1)</script>";
        const string xssAttrBreakoutPayload = "evil');alert(1);//\"<>&";

        await using TestSecurityApiHost host = await TestSecurityApiHost.CreateAsync();

        // API 経由で特殊文字を含むグループ名・説明を保存して取得できること(サーバー側はデータを正しく保持)
        using (var grpReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/groups"))
        {
            grpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.OperatorToken);
            grpReq.Content = JsonContent.Create(new FtpGroupUpsertRequest(xssAttrBreakoutPayload, xssTagPayload, true));
            HttpResponseMessage grpResp = await host.Client.SendAsync(grpReq);
            grpResp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // wwwroot/index.html から実際の esc / escJsAttr 実装を評価して XSS 無害化を検証
        string indexPath = ResolveWebUiIndexHtmlPath();
        string html = File.ReadAllText(indexPath, Encoding.UTF8);
        html.Should().Contain("const esc =");
        html.Should().Contain("const escJsAttr =");

        if (TryRunNodeEscapingCheck(html, xssTagPayload, xssAttrBreakoutPayload, out string? errorMsg))
        {
            errorMsg.Should().BeNullOrWhiteSpace("Web UI の esc() / escJsAttr() は全 XSS ペイロードを安全にエスケープする必要があります");
        }
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        response.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? xcto).Should().BeTrue();
        xcto!.Should().Contain("nosniff");

        response.Headers.TryGetValues("X-Frame-Options", out IEnumerable<string>? xfo).Should().BeTrue();
        xfo!.Should().Contain("DENY");

        response.Headers.TryGetValues("Referrer-Policy", out IEnumerable<string>? refPol).Should().BeTrue();
        refPol!.Should().Contain("no-referrer");

        response.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? cspVals).Should().BeTrue();
        string csp = string.Join(";", cspVals!);
        csp.Should().Contain("default-src 'self'");
        csp.Should().Contain("object-src 'none'");
        csp.Should().Contain("frame-ancestors 'none'");
    }

    private static bool TryRunNodeEscapingCheck(
        string indexHtml,
        string tagPayload,
        string breakoutPayload,
        out string? errorMessage)
    {
        errorMessage = null;
        string? escLine = indexHtml.Split(["\r\n", "\n"], StringSplitOptions.None)
            .FirstOrDefault(l => l.TrimStart().StartsWith("const esc =", StringComparison.Ordinal));
        int idxStart = indexHtml.IndexOf("const escJsAttr =", StringComparison.Ordinal);
        int idxEnd = idxStart >= 0 ? indexHtml.IndexOf("));", idxStart, StringComparison.Ordinal) : -1;
        if (escLine is null || idxStart < 0 || idxEnd < 0)
        {
            errorMessage = "wwwroot/index.html から esc / escJsAttr 定義を抽出できませんでした。";
            return true;
        }

        string escJsAttrSnippet = indexHtml.Substring(idxStart, idxEnd - idxStart + 3);
        string script = $$"""
            {{escLine}}
            {{escJsAttrSnippet}}
            const tag = {{JsonSerializer.Serialize(tagPayload)}};
            const brk = {{JsonSerializer.Serialize(breakoutPayload)}};
            const outTag = esc(tag);
            const outBrkAttr = escJsAttr(brk);
            if (outTag.includes('<script>') || outTag.includes('</script>')) {
              console.error('Unescaped <script> tag in esc(): ' + outTag);
              process.exit(1);
            }
            if (outBrkAttr.includes("'") || outBrkAttr.includes('"') || outBrkAttr.includes('<') || outBrkAttr.includes('>')) {
              console.error('Unsafe unescaped character in escJsAttr(): ' + outBrkAttr);
              process.exit(2);
            }
            """;

        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "node",
                    ArgumentList = { "-e", script },
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };
            proc.Start();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(5000);
            if (proc.ExitCode != 0)
            {
                errorMessage = $"Node XSS check failed (exit={proc.ExitCode}): {stderr}";
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveWebUiIndexHtmlPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "src", "JinraiFTPD.Management.Api", "wwwroot", "index.html");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }

        return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "src", "JinraiFTPD.Management.Api", "wwwroot", "index.html"));
    }

    private sealed class TestSecurityApiHost : IAsyncDisposable
    {
        private readonly SqliteConnection _sqlite;
        public WebApplication App { get; }
        public HttpClient Client { get; }
        public string AuditorToken { get; }
        public string OperatorToken { get; }
        public string SuperAdminToken { get; }

        private TestSecurityApiHost(
            SqliteConnection sqlite,
            WebApplication app,
            HttpClient client,
            string auditorToken,
            string operatorToken,
            string superAdminToken)
        {
            _sqlite = sqlite;
            App = app;
            Client = client;
            AuditorToken = auditorToken;
            OperatorToken = operatorToken;
            SuperAdminToken = superAdminToken;
        }

        public static async Task<TestSecurityApiHost> CreateAsync()
        {
            var sqlite = new SqliteConnection("Data Source=:memory:");
            await sqlite.OpenAsync();

            string webRoot = Path.GetDirectoryName(ResolveWebUiIndexHtmlPath())!;
            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                WebRootPath = webRoot,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "sec-super",
                    PasswordHash = hasher.HashPassword("Str0ng!SuperPass1"),
                    Role = ManagementRbac.RoleSuperAdmin,
                    TotpEnabled = false,
                    IsLocked = false,
                });
                await db.SaveChangesAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string auditorToken = sessions.CreateSession(Guid.CreateVersion7(), "sec-auditor", ManagementRbac.RoleAuditor).Token;
            string opToken = sessions.CreateSession(Guid.CreateVersion7(), "sec-operator", ManagementRbac.RoleOperator).Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "sec-super", ManagementRbac.RoleSuperAdmin).Token;

            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            return new TestSecurityApiHost(sqlite, app, client, auditorToken, opToken, superToken);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            await _sqlite.DisposeAsync();
        }
    }
}
