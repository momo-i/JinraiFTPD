// ============================================================================
// ファイル名 : SharedContractsSecurityAndValidationTests.cs
// 機能概要   : SecretMaskingHelper・ModuleEndpointAuthorization・無効モジュール設定検証統一経路の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using FluentAssertions;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Security;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Module.Auth.Ldap;
using JinraiFTPD.Module.Notifications;
using JinraiFTPD.Module.Security.ClamAv;
using JinraiFTPD.Module.Storage.S3;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [SharedContractsSecurityAndValidationTests] Step 6-2 で <c>JinraiFTPD.Contracts</c> へ集約した共通ヘルパーおよびモジュール検証単一経路を検証します。
/// </summary>
public sealed class SharedContractsSecurityAndValidationTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_step62_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_SEC_HELPER_001_IsSensitiveKey_DetectsAllKeywordsCaseInsensitively]
    /// 機密キーワード 17 種すべてが大文字・小文字非区別で検出され、通常キーや空白は <see langword="false"/> となることを検証します。
    /// </summary>
    [Fact]
    public void UT_SEC_HELPER_001_IsSensitiveKey_DetectsAllKeywordsCaseInsensitively()
    {
        SecretMaskingHelper.SensitiveKeywords.Should().HaveCount(17);

        foreach (string keyword in SecretMaskingHelper.SensitiveKeywords)
        {
            SecretMaskingHelper.IsSensitiveKey(keyword).Should().BeTrue();
            SecretMaskingHelper.IsSensitiveKey(keyword.ToUpperInvariant()).Should().BeTrue();
            SecretMaskingHelper.IsSensitiveKey($"prefix_{keyword}_Suffix").Should().BeTrue();
        }

        SecretMaskingHelper.IsSensitiveKey(null).Should().BeFalse();
        SecretMaskingHelper.IsSensitiveKey(string.Empty).Should().BeFalse();
        SecretMaskingHelper.IsSensitiveKey("   ").Should().BeFalse();
        SecretMaskingHelper.IsSensitiveKey("Host").Should().BeFalse();
        SecretMaskingHelper.IsSensitiveKey("Port").Should().BeFalse();
        SecretMaskingHelper.IsSensitiveKey("DefaultEndpoint").Should().BeFalse();
        SecretMaskingHelper.IsSensitiveKey("TimeoutSeconds").Should().BeFalse();
    }

    /// <summary>
    /// [UT_SEC_HELPER_002_PlaceholderAndResolveUpdatedSecret_PreserveClearAndRotate]
    /// <see cref="SecretMaskingHelper.IsMaskedPlaceholder"/> および <see cref="SecretMaskingHelper.ResolveUpdatedSecret"/> の境界動作を検証します。
    /// </summary>
    [Fact]
    public void UT_SEC_HELPER_002_PlaceholderAndResolveUpdatedSecret_PreserveClearAndRotate()
    {
        SecretMaskingHelper.MaskedSecretPlaceholder.Should().Be("********");
        SecretMaskingHelper.IsMaskedPlaceholder("********").Should().BeTrue();
        SecretMaskingHelper.IsMaskedPlaceholder("*******").Should().BeFalse();
        SecretMaskingHelper.IsMaskedPlaceholder(" ******** ").Should().BeFalse();
        SecretMaskingHelper.IsMaskedPlaceholder(null).Should().BeFalse();
        SecretMaskingHelper.IsMaskedPlaceholder(string.Empty).Should().BeFalse();

        // マスク値 -> 既存値維持（未保存時は空文字）
        SecretMaskingHelper.ResolveUpdatedSecret("********", "saved-secret").Should().Be("saved-secret");
        SecretMaskingHelper.ResolveUpdatedSecret("********", null).Should().BeEmpty();

        // 空文字・null -> クリア
        SecretMaskingHelper.ResolveUpdatedSecret(string.Empty, "saved-secret").Should().BeEmpty();
        SecretMaskingHelper.ResolveUpdatedSecret(null, "saved-secret").Should().BeEmpty();

        // 非空の新しい値 -> 更新
        SecretMaskingHelper.ResolveUpdatedSecret("new-secret-value", "saved-secret").Should().Be("new-secret-value");
        SecretMaskingHelper.ResolveUpdatedSecret("new-secret-value", null).Should().Be("new-secret-value");
    }

    /// <summary>
    /// [UT_SEC_HELPER_003_MaskAndRestoreUrlCredentials_HandlesUserInfoQueriesHostMismatchAndRawText]
    /// URL 内 userinfo・機密クエリパラメータのマスクと復元、別ホスト変更時の非復元、および非標準文字列のマスクを検証します。
    /// </summary>
    [Fact]
    public void UT_SEC_HELPER_003_MaskAndRestoreUrlCredentials_HandlesUserInfoQueriesHostMismatchAndRawText()
    {
        const string rawUrl = "https://alice:s3cr3t@hooks.example.com:8443/hook?api_key=key999&mode=json";

        string masked = SecretMaskingHelper.MaskUrlCredentials(rawUrl);
        masked.Should().NotContain("alice");
        masked.Should().NotContain("s3cr3t");
        masked.Should().NotContain("key999");
        masked.Should().Contain("https://********@hooks.example.com:8443/hook");
        masked.Should().Contain("api_key=********");
        masked.Should().Contain("mode=json");

        // 完全一致マスク URL -> 既存生 URL へ復元
        SecretMaskingHelper.RestoreUrlCredentials(masked, rawUrl).Should().Be(rawUrl);

        // 非機密クエリのみ変更しつつマスク値を維持 -> userinfo と機密クエリを復元し変更クエリは保持
        const string editedQueryUrl = "https://********@hooks.example.com:8443/hook?api_key=********&mode=text";
        string restored = SecretMaskingHelper.RestoreUrlCredentials(editedQueryUrl, rawUrl);
        restored.Should().Contain("alice:s3cr3t@hooks.example.com:8443/hook");
        restored.Should().Contain("api_key=key999");
        restored.Should().Contain("mode=text");

        // 別ホストへの変更時 -> 資格情報の漏洩を防ぐため既存値を復元しない
        const string differentHostUrl = "https://********@evil.example.org:8443/hook?api_key=********&mode=json";
        string notRestored = SecretMaskingHelper.RestoreUrlCredentials(differentHostUrl, rawUrl);
        notRestored.Should().Be(differentHostUrl);
        notRestored.Should().NotContain("alice");
        notRestored.Should().NotContain("s3cr3t");
        notRestored.Should().NotContain("key999");

        // URI として解析できない任意テキスト中の userinfo マスク
        string maskedText = SecretMaskingHelper.MaskUrlCredentials("failed connecting to ftp://bob:pwd123@192.0.2.10/upload now");
        maskedText.Should().Be("failed connecting to ftp://********@192.0.2.10/upload now");
    }

    /// <summary>
    /// [UT_MOD_AUTH_001_ModuleEndpointAuthorization_Evaluates401_403_AndAllowedRoles]
    /// <see cref="ModuleEndpointAuthorization"/> が未認証（401）・ロール不足（403）・許可ロール（200）およびカスタムロール指定を正確に判定することを検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_AUTH_001_ModuleEndpointAuthorization_Evaluates401_403_AndAllowedRoles()
    {
        ModuleEndpointAuthorization.ReadOnlyAdminRoles.Should().Equal(["Auditor", "Operator", "SuperAdmin"]);

        // null / 未認証 -> Unauthenticated (401)
        ModuleEndpointAuthorization.EvaluateReadOnlyAdminAccess(null)
            .Should().Be(ModuleEndpointAccessOutcome.Unauthenticated);

        var unauthPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "SuperAdmin")]));
        ModuleEndpointAuthorization.EvaluateReadOnlyAdminAccess(unauthPrincipal)
            .Should().Be(ModuleEndpointAccessOutcome.Unauthenticated);

        // 認証済みだがロール未付与 / 許可外ロール / 大文字小文字不一致 -> Forbidden (403)
        var noRolePrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "user")], "TestAuth"));
        ModuleEndpointAuthorization.EvaluateReadOnlyAdminAccess(noRolePrincipal)
            .Should().Be(ModuleEndpointAccessOutcome.Forbidden);

        foreach (string deniedRole in new[] { "Viewer", "Guest", "superadmin", "auditor" })
        {
            var deniedPrincipal = CreateAuthenticatedPrincipal(deniedRole);
            ModuleEndpointAuthorization.EvaluateReadOnlyAdminAccess(deniedPrincipal)
                .Should().Be(ModuleEndpointAccessOutcome.Forbidden);
        }

        // 許可ロール -> Authorized (200)
        foreach (string allowedRole in new[] { "Auditor", "Operator", "SuperAdmin" })
        {
            var allowedPrincipal = CreateAuthenticatedPrincipal(allowedRole);
            ModuleEndpointAuthorization.EvaluateReadOnlyAdminAccess(allowedPrincipal)
                .Should().Be(ModuleEndpointAccessOutcome.Authorized);
        }

        // カスタム許可ロール指定
        ModuleEndpointAuthorization.EvaluateAccess(CreateAuthenticatedPrincipal("Operator"), ["SuperAdmin"])
            .Should().Be(ModuleEndpointAccessOutcome.Forbidden);
        ModuleEndpointAuthorization.EvaluateAccess(CreateAuthenticatedPrincipal("SuperAdmin"), ["SuperAdmin"])
            .Should().Be(ModuleEndpointAccessOutcome.Authorized);
    }

    /// <summary>
    /// [UT_MOD_CFG_006_DisabledBuiltInModules_ValidateThroughModuleValidateSettings_AndReturn400]
    /// 無効状態（<c>Enabled: false</c>）で登録された全 4 公式モジュールに対する不正設定保存が、
    /// 各モジュール自身の <see cref="IJinraiModule.ValidateSettings"/> を経由して <c>400 Bad Request</c> で拒否されることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CFG_006_DisabledBuiltInModules_ValidateThroughModuleValidateSettings_AndReturn400()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();
        Directory.CreateDirectory(_tempRoot);
        string modulesJsonPath = Path.Combine(_tempRoot, "modules.json");

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"Modules:{NotificationsModule.ModuleId}:Enabled"] = "false",
            [$"Modules:{ClamAvModule.ModuleId}:Enabled"] = "false",
            [$"Modules:{S3StorageModule.ModuleId}:Enabled"] = "false",
            [$"Modules:{LdapModule.ModuleId}:Enabled"] = "false",
        });
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));

        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
            [
                new NotificationsModule(),
                new ClamAvModule(),
                new S3StorageModule(),
                new LdapModule(),
            ],
            builder.Services,
            builder.Configuration,
            NullLogger.Instance);

        loadResult.Registry.GetModules().Should().HaveCount(4);
        loadResult.Registry.GetModules().Should().OnlyContain(m => m.State == ModuleState.Disabled);

        builder.Services.AddSingleton<IJinraiModuleRegistry>(loadResult.Registry);
        builder.Services.AddSingleton<IModuleConfigurationStore>(
            new FileModuleConfigurationStore(modulesJsonPath, builder.Configuration));
        builder.Services.AddJinraiFtpdManagementApi();

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        app.UseJinraiFtpdManagementApi();
        await app.StartAsync();

        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            (string ModuleId, string InvalidJson, string ExpectedKeyword)[] cases =
            [
                (
                    NotificationsModule.ModuleId,
                    """{"enabled":false,"settings":{"WebhookUrl":"http://hooks.example.com/no-tls","AllowInsecureHttp":false,"TimeoutSeconds":999}}""",
                    "TimeoutSeconds"
                ),
                (
                    ClamAvModule.ModuleId,
                    """{"enabled":false,"settings":{"Host":"127.0.0.1","Port":70000,"FailurePolicy":"Invalid"}}""",
                    "Port"
                ),
                (
                    S3StorageModule.ModuleId,
                    """{"enabled":false,"settings":{"DefaultEndpoint":"ftp://invalid-endpoint","MultipartPartSizeBytes":1024}}""",
                    "MultipartPartSizeBytes"
                ),
                (
                    LdapModule.ModuleId,
                    """{"enabled":false,"settings":{"Port":0,"SecurityMode":"InvalidMode","DefaultHomeVirtualPath":"relative/path"}}""",
                    "SecurityMode"
                ),
            ];

            foreach ((string moduleId, string invalidJson, string expectedKeyword) in cases)
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/modules/{moduleId}")
                {
                    Content = new StringContent(invalidJson, Encoding.UTF8, "application/json"),
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);

                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.BadRequest, because: $"無効状態の {moduleId} でもモジュール固有 ValidateSettings で拒否される必要があります");
                string body = await resp.Content.ReadAsStringAsync();
                body.Should().Contain(expectedKeyword);
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_MOD_AUTH_002_HealthEndpoints_Enforce401_403_And200ViaSharedHelper]
    /// <see cref="ClamAvModule"/> と <see cref="LdapModule"/> のヘルスチェック API が
    /// 共通認可ヘルパー経由で未認証 401・許可外ロール 403・許可ロール 200 を返すことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_AUTH_002_HealthEndpoints_Enforce401_403_And200ViaSharedHelper()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"Modules:{ClamAvModule.ModuleId}:Enabled"] = "true",
            [$"Modules:{ClamAvModule.ModuleId}:Settings:Host"] = "127.0.0.1",
            [$"Modules:{ClamAvModule.ModuleId}:Settings:Port"] = "1",
            [$"Modules:{ClamAvModule.ModuleId}:Settings:TimeoutSeconds"] = "1",
            [$"Modules:{LdapModule.ModuleId}:Enabled"] = "true",
            [$"Modules:{LdapModule.ModuleId}:Settings:Host"] = "127.0.0.1",
            [$"Modules:{LdapModule.ModuleId}:Settings:Port"] = "1",
            [$"Modules:{LdapModule.ModuleId}:Settings:BaseDn"] = "dc=example,dc=com",
            [$"Modules:{LdapModule.ModuleId}:Settings:TimeoutSeconds"] = "1",
        });

        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
            [new ClamAvModule(), new LdapModule()],
            builder.Services,
            builder.Configuration,
            NullLogger.Instance);

        await using WebApplication app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-Test-Role", out Microsoft.Extensions.Primitives.StringValues roleVal))
            {
                ctx.User = CreateAuthenticatedPrincipal(roleVal.ToString());
            }

            await next();
        });
        loadResult.MapAllEndpoints(app);
        await app.StartAsync();

        try
        {
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            foreach (string path in new[] { ClamAvModule.HealthEndpointPath, LdapModule.HealthEndpointPath })
            {
                // 未認証 -> 401
                (await http.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

                // 許可外ロール -> 403
                using (var deniedReq = new HttpRequestMessage(HttpMethod.Get, path))
                {
                    deniedReq.Headers.Add("X-Test-Role", "Viewer");
                    (await http.SendAsync(deniedReq)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
                }

                // Auditor -> 200 OK
                using (var okReq = new HttpRequestMessage(HttpMethod.Get, path))
                {
                    okReq.Headers.Add("X-Test-Role", "Auditor");
                    (await http.SendAsync(okReq)).StatusCode.Should().Be(HttpStatusCode.OK);
                }
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private static ClaimsPrincipal CreateAuthenticatedPrincipal(string role)
        => new(new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "TestAuth"));
}
