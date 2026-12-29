// ============================================================================
// ファイル名 : ModuleConfigurationPersistenceAndApiTests.cs
// 機能概要   : モジュール設定永続化ストア・シークレット保持・PUT /api/v1/modules/{id}・監査ログ検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Module.Notifications;
using JinraiFTPD.Module.Security.ClamAv;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [ModuleConfigurationPersistenceAndApiTests] モジュール設定の永続化・シークレット保護・再起動要否追跡および <c>PUT /api/v1/modules/{id}</c> API を検証します。
/// </summary>
public sealed class ModuleConfigurationPersistenceAndApiTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_modcfg_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_MOD_CFG_001_Store_AtomicWriteReloadAndAppSettingsOverridePriority]
    /// <c>modules.json</c> のアトミック保存・再読込、一時ファイル非残留、および <c>appsettings.json</c> に対する上書き優先度を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CFG_001_Store_AtomicWriteReloadAndAppSettingsOverridePriority()
    {
        Directory.CreateDirectory(_tempRoot);
        string appSettingsPath = Path.Combine(_tempRoot, "appsettings.json");
        string modulesJsonPath = Path.Combine(_tempRoot, "data", "modules.json");

        await File.WriteAllTextAsync(appSettingsPath, """
            {
              "Modules": {
                "jinrai.security.clamav": {
                  "Enabled": false,
                  "Settings": {
                    "Host": "127.0.0.1",
                    "Port": 3310,
                    "FailurePolicy": "FailClose"
                  }
                }
              }
            }
            """);

        IConfiguration startupConfig = new ConfigurationBuilder()
            .AddJsonFile(appSettingsPath, optional: false)
            .AddJsonFile(modulesJsonPath, optional: true)
            .Build();

        var store = new FileModuleConfigurationStore(modulesJsonPath, startupConfig, NullLogger<FileModuleConfigurationStore>.Instance);
        store.GetConfiguredEnabled(ClamAvModule.ModuleId, defaultEnabled: false).Should().BeFalse();
        store.IsRestartRequired(ClamAvModule.ModuleId, defaultEnabled: false).Should().BeFalse();

        var incoming = new JsonObject
        {
            ["Host"] = "127.0.0.2",
            ["Port"] = 3311,
            ["FailurePolicy"] = "FailOpen",
        };
        JsonObject merged = store.MergeSettingsPreservingSecrets(ClamAvModule.ModuleId, incoming, out IReadOnlyList<string> changedKeys);
        changedKeys.Should().Contain(["Host", "Port", "FailurePolicy"]);

        ModuleSaveResult saveResult = await store.SaveModuleAsync(
            ClamAvModule.ModuleId,
            defaultEnabled: false,
            enabled: true,
            mergedRawSettings: merged,
            changedKeys: changedKeys);

        saveResult.PreviousEnabled.Should().BeFalse();
        saveResult.ConfiguredEnabled.Should().BeTrue();
        saveResult.RestartRequired.Should().BeTrue();
        File.Exists(modulesJsonPath).Should().BeTrue();
        Directory.GetFiles(Path.GetDirectoryName(modulesJsonPath)!, "*.tmp").Should().BeEmpty();

        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode mode = File.GetUnixFileMode(modulesJsonPath);
            mode.Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        // 次回起動を模した IConfiguration（appsettings.json より後に modules.json をロード）で永続値・有効化が上書きされること
        IConfiguration reloadedHostConfig = new ConfigurationBuilder()
            .AddJsonFile(appSettingsPath, optional: false)
            .AddJsonFile(modulesJsonPath, optional: false)
            .Build();

        reloadedHostConfig["Modules:jinrai.security.clamav:Enabled"].Should().Be("True");
        reloadedHostConfig["Modules:jinrai.security.clamav:Settings:Host"].Should().Be("127.0.0.2");
        reloadedHostConfig["Modules:jinrai.security.clamav:Settings:Port"].Should().Be("3311");
        reloadedHostConfig["Modules:jinrai.security.clamav:Settings:FailurePolicy"].Should().Be("FailOpen");

        var reloadedStore = new FileModuleConfigurationStore(modulesJsonPath, reloadedHostConfig);
        reloadedStore.GetConfiguredEnabled(ClamAvModule.ModuleId, defaultEnabled: false).Should().BeTrue();
        reloadedStore.IsRestartRequired(ClamAvModule.ModuleId, defaultEnabled: false).Should().BeFalse();
    }

    /// <summary>
    /// [UT_MOD_CFG_002_Store_SecretPreservation_UpdateAndClear_IncludingUrlCredentials]
    /// シークレットキーや URL 認証情報にマスク値 <c>********</c> を送信した際の既存値保持、新規値での上書き、および空文字でのクリアを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CFG_002_Store_SecretPreservation_UpdateAndClear_IncludingUrlCredentials()
    {
        Directory.CreateDirectory(_tempRoot);
        string modulesJsonPath = Path.Combine(_tempRoot, "modules.json");

        const string initialSecret = "hmac-initial-secret-xyz";
        const string initialClientSecret = "oauth-client-secret-999";
        const string initialUrl = "https://botuser:urlPass123@hooks.example.com:8443/services/T1?api_key=querySecret456&mode=json";

        IConfiguration startupConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.notifications.webhook:Enabled"] = "true",
                ["Modules:jinrai.notifications.webhook:Settings:WebhookUrl"] = initialUrl,
                ["Modules:jinrai.notifications.webhook:Settings:SigningSecret"] = initialSecret,
                ["Modules:jinrai.notifications.webhook:Settings:TimeoutSeconds"] = "5",
                ["Modules:jinrai.notifications.webhook:Settings:Credentials:ClientSecret"] = initialClientSecret,
            })
            .Build();

        var store = new FileModuleConfigurationStore(modulesJsonPath, startupConfig);

        // 1) マスク値をそのまま送り返した場合 -> 既存の生シークレットおよび URL 認証情報が維持される
        string maskedUrlWithModeEdit = "https://********@hooks.example.com:8443/services/T1?api_key=********&mode=text";
        var preserveIncoming = new JsonObject
        {
            ["WebhookUrl"] = maskedUrlWithModeEdit,
            ["SigningSecret"] = ModuleStatusQueryService.MaskedValue,
            ["TimeoutSeconds"] = 10,
            ["Credentials"] = new JsonObject
            {
                ["ClientSecret"] = ModuleStatusQueryService.MaskedValue,
            },
        };

        JsonObject merged1 = store.MergeSettingsPreservingSecrets(NotificationsModule.ModuleId, preserveIncoming, out IReadOnlyList<string> keys1);
        keys1.Should().Contain("TimeoutSeconds");
        keys1.Should().Contain("WebhookUrl");
        keys1.Should().NotContain("SigningSecret");
        keys1.Should().NotContain("Credentials");

        merged1["SigningSecret"]!.GetValue<string>().Should().Be(initialSecret);
        merged1["Credentials"]!["ClientSecret"]!.GetValue<string>().Should().Be(initialClientSecret);
        string restoredUrl = merged1["WebhookUrl"]!.GetValue<string>();
        restoredUrl.Should().Contain("botuser:urlPass123@hooks.example.com:8443");
        restoredUrl.Should().Contain("api_key=querySecret456");
        restoredUrl.Should().Contain("mode=text");

        await store.SaveModuleAsync(NotificationsModule.ModuleId, defaultEnabled: false, enabled: true, merged1, keys1);

        // 2) 新しいシークレット値での更新と、空文字によるクリア
        const string rotatedSecret = "hmac-rotated-secret-2026";
        var updateAndClearIncoming = new JsonObject
        {
            ["WebhookUrl"] = maskedUrlWithModeEdit,
            ["SigningSecret"] = rotatedSecret,
            ["TimeoutSeconds"] = 10,
            ["Credentials"] = new JsonObject
            {
                ["ClientSecret"] = "",
            },
        };

        JsonObject merged2 = store.MergeSettingsPreservingSecrets(NotificationsModule.ModuleId, updateAndClearIncoming, out IReadOnlyList<string> keys2);
        keys2.Should().Contain("SigningSecret");
        keys2.Should().Contain("Credentials");
        merged2["SigningSecret"]!.GetValue<string>().Should().Be(rotatedSecret);
        merged2["Credentials"]!["ClientSecret"]!.GetValue<string>().Should().BeEmpty();
    }

    /// <summary>
    /// [UT_MOD_CFG_003_PutModuleApi_EnforcesSuperAdminRbac_401_403_200_And404]
    /// <c>PUT /api/v1/modules/{id}</c> が未認証 401・Auditor/Operator 403・未登録 404・SuperAdmin 200 を返すことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CFG_003_PutModuleApi_EnforcesSuperAdminRbac_401_403_200_And404()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();
        Directory.CreateDirectory(_tempRoot);
        string modulesJsonPath = Path.Combine(_tempRoot, "modules.json");

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));

        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
            [new ClamAvModule()],
            builder.Services,
            builder.Configuration,
            NullLogger.Instance);
        builder.Services.AddSingleton<IJinraiModuleRegistry>(loadResult.Registry);
        builder.Services.AddSingleton<IModuleConfigurationStore>(sp =>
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
            string auditorToken = sessions.CreateSession(Guid.CreateVersion7(), "aud1", "Auditor").Token;
            string operatorToken = sessions.CreateSession(Guid.CreateVersion7(), "op1", "Operator").Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            const string validBody = """{"enabled":true,"settings":{"Host":"127.0.0.1","Port":3310}}""";

            // 1) 未認証 -> 401
            HttpResponseMessage unauthResp = await http.PutAsync(
                $"/api/v1/modules/{ClamAvModule.ModuleId}",
                new StringContent(validBody, Encoding.UTF8, "application/json"));
            unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // 2) Auditor / Operator -> 403
            foreach (string token in new[] { auditorToken, operatorToken })
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/modules/{ClamAvModule.ModuleId}")
                {
                    Content = new StringContent(validBody, Encoding.UTF8, "application/json"),
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            // 3) 存在しないモジュール ID -> 404
            using (var notFoundReq = new HttpRequestMessage(HttpMethod.Put, "/api/v1/modules/jinrai.unknown.module")
            {
                Content = new StringContent("""{"enabled":true}""", Encoding.UTF8, "application/json"),
            })
            {
                notFoundReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage notFoundResp = await http.SendAsync(notFoundReq);
                notFoundResp.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }

            // 4) SuperAdmin -> 200 OK
            using (var okReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/modules/{ClamAvModule.ModuleId}")
            {
                Content = new StringContent(validBody, Encoding.UTF8, "application/json"),
            })
            {
                okReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage okResp = await http.SendAsync(okReq);
                okResp.StatusCode.Should().Be(HttpStatusCode.OK);

                ModuleConfigurationUpdateResponse? dto = await okResp.Content.ReadFromJsonAsync<ModuleConfigurationUpdateResponse>();
                dto.Should().NotBeNull();
                dto!.Id.Should().Be(ClamAvModule.ModuleId);
                dto.ConfiguredEnabled.Should().BeTrue();
                dto.RestartRequired.Should().BeTrue();
            }

            using IServiceScope verifyScope = app.Services.CreateScope();
            var dbVerify = verifyScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<AuditLogEntity> audits = await dbVerify.AuditLogs
                .Where(a => a.Action == "MODULE_CONFIG_UPDATE")
                .ToListAsync();
            audits.Should().Contain(a => a.Result == "Denied");
            audits.Should().Contain(a => a.Result == "NotFound");
            audits.Should().Contain(a => a.Result == "Success");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_MOD_CFG_004_PutModuleApi_ValidatesDependenciesAndModuleSettings]
    /// 依存モジュールの有効/無効整合性・ClamAV 不正ポート/ポリシー・Webhook 不正 URL・過大 JSON の 400 拒否を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CFG_004_PutModuleApi_ValidatesDependenciesAndModuleSettings()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();
        Directory.CreateDirectory(_tempRoot);
        string modulesJsonPath = Path.Combine(_tempRoot, "modules.json");

        var baseModule = new StubModule(new JinraiModuleManifest("jinrai.test.base", "基盤", "1.0.0", "Core", "Base", DefaultEnabled: false));
        var dependentModule = new StubModule(new JinraiModuleManifest("jinrai.test.dependent", "依存モジュール", "1.0.0", "Core", "Dependent", DefaultEnabled: false, Dependencies: ["jinrai.test.base"]));
        var missingDepModule = new StubModule(new JinraiModuleManifest("jinrai.test.orphan", "欠落依存", "1.0.0", "Core", "Orphan", DefaultEnabled: false, Dependencies: ["jinrai.test.missing"]));

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));

        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
            [baseModule, dependentModule, missingDepModule, new NotificationsModule(), new ClamAvModule()],
            builder.Services,
            builder.Configuration,
            NullLogger.Instance);
        builder.Services.AddSingleton<IJinraiModuleRegistry>(loadResult.Registry);
        builder.Services.AddSingleton<IModuleConfigurationStore>(sp =>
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

            async Task<HttpResponseMessage> PutJsonAsync(string id, string json)
            {
                using var req = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/modules/{id}")
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                return await http.SendAsync(req);
            }

            // 1) 未登録依存または無効依存のまま有効化 -> 400
            (await PutJsonAsync("jinrai.test.orphan", """{"enabled":true}""")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            HttpResponseMessage depDisabledResp = await PutJsonAsync("jinrai.test.dependent", """{"enabled":true}""");
            depDisabledResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await depDisabledResp.Content.ReadAsStringAsync()).Should().Contain("jinrai.test.base");

            // 2) 依存先を有効化 -> 依存元を有効化可能 -> 依存元有効のまま依存先無効化は 400 -> 依存元無効化後に依存先無効化可能
            (await PutJsonAsync("jinrai.test.base", """{"enabled":true}""")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await PutJsonAsync("jinrai.test.dependent", """{"enabled":true}""")).StatusCode.Should().Be(HttpStatusCode.OK);

            HttpResponseMessage disableBaseResp = await PutJsonAsync("jinrai.test.base", """{"enabled":false}""");
            disableBaseResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await disableBaseResp.Content.ReadAsStringAsync()).Should().Contain("jinrai.test.dependent");

            (await PutJsonAsync("jinrai.test.dependent", """{"enabled":false}""")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await PutJsonAsync("jinrai.test.base", """{"enabled":false}""")).StatusCode.Should().Be(HttpStatusCode.OK);

            // 3) ClamAV 不正ポート(99999)・不正ポリシー -> 400
            HttpResponseMessage badPortResp = await PutJsonAsync(
                ClamAvModule.ModuleId,
                """{"enabled":true,"settings":{"Host":"127.0.0.1","Port":99999,"FailurePolicy":"InvalidPolicy"}}""");
            badPortResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            string badPortBody = await badPortResp.Content.ReadAsStringAsync();
            badPortBody.Should().Contain("Port");
            badPortBody.Should().Contain("FailurePolicy");

            // 4) Webhook 不正 URL(http:// かつ AllowInsecureHttp=false) -> 400
            HttpResponseMessage badWebhookResp = await PutJsonAsync(
                NotificationsModule.ModuleId,
                """{"enabled":true,"settings":{"WebhookUrl":"http://hooks.example.com/insecure","AllowInsecureHttp":false}}""");
            badWebhookResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await badWebhookResp.Content.ReadAsStringAsync()).Should().Contain("WebhookUrl");

            // 5) 不正キー名（':' を含む） -> 400
            HttpResponseMessage badKeyResp = await PutJsonAsync(
                "jinrai.test.base",
                """{"enabled":false,"settings":{"bad:key":"value"}}""");
            badKeyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            File.Exists(modulesJsonPath).Should().BeTrue();
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_MOD_CFG_005_PutAndGetModules_TracksRestartRequiredAndNeverLeaksSecretsInResponseOrAuditLog]
    /// 更新後の <c>GET /api/v1/modules</c> での <c>configuredEnabled</c> / <c>restartRequired</c> 反映と、レスポンス・監査ログ双方へのシークレット非漏洩を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CFG_005_PutAndGetModules_TracksRestartRequiredAndNeverLeaksSecretsInResponseOrAuditLog()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();
        Directory.CreateDirectory(_tempRoot);
        string modulesJsonPath = Path.Combine(_tempRoot, "modules.json");

        const string startupUrl = "https://initUser:initPass@hooks.example.com/services/START?token=initTok";
        const string startupSecret = "startup-signing-secret-001";
        const string newSecret = "updated-super-secret-xyz-999";

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Modules:jinrai.notifications.webhook:Enabled"] = "false",
            ["Modules:jinrai.notifications.webhook:Settings:WebhookUrl"] = startupUrl,
            ["Modules:jinrai.notifications.webhook:Settings:SigningSecret"] = startupSecret,
            ["Modules:jinrai.notifications.webhook:Settings:TimeoutSeconds"] = "5",
        });
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));

        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
            [new NotificationsModule()],
            builder.Services,
            builder.Configuration,
            NullLogger.Instance);
        builder.Services.AddSingleton<IJinraiModuleRegistry>(loadResult.Registry);
        builder.Services.AddSingleton<IModuleConfigurationStore>(sp =>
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

            // 1) GET /api/v1/modules から取得したマスク済み設定をそのまま再保存 -> RestartRequired=false かつ既存シークレット保持
            JsonElement initialSettingsElem;
            using (var initGetReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/modules"))
            {
                initGetReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage initGetResp = await http.SendAsync(initGetReq);
                initGetResp.StatusCode.Should().Be(HttpStatusCode.OK);
                using JsonDocument initDoc = JsonDocument.Parse(await initGetResp.Content.ReadAsStringAsync());
                initialSettingsElem = initDoc.RootElement[0].GetProperty("settings").Clone();
            }

            string noopBodyJson = JsonSerializer.Serialize(new { enabled = false, settings = initialSettingsElem });
            using (var noopReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/modules/{NotificationsModule.ModuleId}")
            {
                Content = new StringContent(noopBodyJson, Encoding.UTF8, "application/json"),
            })
            {
                noopReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage noopResp = await http.SendAsync(noopReq);
                noopResp.StatusCode.Should().Be(HttpStatusCode.OK);
                ModuleConfigurationUpdateResponse? noopDto = await noopResp.Content.ReadFromJsonAsync<ModuleConfigurationUpdateResponse>();
                noopDto!.RestartRequired.Should().BeFalse();
                noopDto.ConfiguredEnabled.Should().BeFalse();
            }

            // 2) 有効化 + シークレット更新 + タイムアウト更新 -> RestartRequired=true
            string updateJson = $$"""
                {
                  "enabled": true,
                  "settings": {
                    "WebhookUrl": "https://********@hooks.example.com/services/START?token=********",
                    "SigningSecret": "{{newSecret}}",
                    "TimeoutSeconds": 15
                  }
                }
                """;
            using (var putReq = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/modules/{NotificationsModule.ModuleId}")
            {
                Content = new StringContent(updateJson, Encoding.UTF8, "application/json"),
            })
            {
                putReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage putResp = await http.SendAsync(putReq);
                putResp.StatusCode.Should().Be(HttpStatusCode.OK);

                string putRaw = await putResp.Content.ReadAsStringAsync();
                putRaw.Should().NotContain(newSecret);
                putRaw.Should().NotContain(startupSecret);
                putRaw.Should().NotContain("initPass");
                putRaw.Should().NotContain("initTok");

                ModuleConfigurationUpdateResponse? putDto = JsonSerializer.Deserialize<ModuleConfigurationUpdateResponse>(
                    putRaw,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                putDto.Should().NotBeNull();
                putDto!.State.Should().Be("Disabled");
                putDto.ConfiguredEnabled.Should().BeTrue();
                putDto.RestartRequired.Should().BeTrue();
            }

            // 3) GET /api/v1/modules で ConfiguredEnabled=true, RestartRequired=true, マスク済み最新設定が返ること
            using (var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/modules"))
            {
                getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage getResp = await http.SendAsync(getReq);
                getResp.StatusCode.Should().Be(HttpStatusCode.OK);
                string getRaw = await getResp.Content.ReadAsStringAsync();
                getRaw.Should().NotContain(newSecret);
                getRaw.Should().NotContain("initPass");
                getRaw.Should().NotContain("initTok");

                using JsonDocument doc = JsonDocument.Parse(getRaw);
                JsonElement item = doc.RootElement[0];
                item.GetProperty("state").GetString().Should().Be("Disabled");
                item.GetProperty("configuredEnabled").GetBoolean().Should().BeTrue();
                item.GetProperty("restartRequired").GetBoolean().Should().BeTrue();
                item.GetProperty("configuredSettings").GetProperty("SigningSecret").GetString().Should().Be(ModuleStatusQueryService.MaskedValue);
                item.GetProperty("configuredSettings").GetProperty("TimeoutSeconds").GetInt64().Should().Be(15);
            }

            // 4) 永続化ファイル modules.json には最新の生シークレットと復元済み URL が保存されていること
            string persistedJson = await File.ReadAllTextAsync(modulesJsonPath);
            persistedJson.Should().Contain(newSecret);
            persistedJson.Should().Contain("initUser:initPass@hooks.example.com");
            persistedJson.Should().Contain("token=initTok");

            // 5) 監査ログにキー名と変更有無が記録され、シークレットや URL 認証情報が一切漏洩しないこと
            using IServiceScope auditScope = app.Services.CreateScope();
            var db = auditScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<AuditLogEntity> auditRows = await db.AuditLogs
                .Where(a => a.Action == "MODULE_CONFIG_UPDATE" && a.Result == "Success")
                .ToListAsync();
            auditRows.Should().HaveCount(2);

            string latestAuditDetail = auditRows.Last().DetailJson;
            latestAuditDetail.Should().Contain("\"enabledChanged\":true");
            latestAuditDetail.Should().Contain("SigningSecret");
            latestAuditDetail.Should().Contain("TimeoutSeconds");
            latestAuditDetail.Should().NotContain(newSecret);
            latestAuditDetail.Should().NotContain(startupSecret);
            latestAuditDetail.Should().NotContain("initPass");
            latestAuditDetail.Should().NotContain("initTok");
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

    private sealed class StubModule(JinraiModuleManifest manifest) : IJinraiModule
    {
        public JinraiModuleManifest Manifest => manifest;

        public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
        {
        }
    }
}

