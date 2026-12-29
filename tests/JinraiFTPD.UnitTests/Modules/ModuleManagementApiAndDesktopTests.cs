// ============================================================================
// ファイル名 : ModuleManagementApiAndDesktopTests.cs
// 機能概要   : GET /api/v1/modules 管理 API・機密マスキング・Desktop クライアント/ViewModel の検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-22
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [ModuleManagementApiAndDesktopTests] <c>GET /api/v1/modules</c> の認証・状態返却・マスキングおよび Desktop UI 連携を検証します。
/// </summary>
public sealed class ModuleManagementApiAndDesktopTests
{
    /// <summary>
    /// [UT_MOD_API_001_GetModules_RejectsUnauthenticated_AndReturnsManifestAndStatesForAuthenticated]
    /// <c>GET /api/v1/modules</c> が未認証アクセスを 401 で拒否し、認証済み全ロールへ全モジュールのマニフェスト・状態・依存関係・エラー詳細を返却することを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_API_001_GetModules_RejectsUnauthenticated_AndReturnsManifestAndStatesForAuthenticated()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        var registry = new JinraiModuleRegistry();
        registry.Upsert(new JinraiModuleStatus(
            new JinraiModuleManifest(
                Id: "jinrai.notifications.webhook",
                Name: "カスタム Webhook 通知",
                Version: "1.0.0",
                Category: "Notification",
                Description: "Webhook 送信モジュール",
                DefaultEnabled: false,
                Dependencies: ["jinrai.core.events"]),
            ModuleState.Enabled));
        registry.Upsert(new JinraiModuleStatus(
            new JinraiModuleManifest(
                Id: "jinrai.storage.s3",
                Name: "S3 互換ストレージ",
                Version: "1.1.0",
                Category: "Storage",
                Description: "S3 拡張",
                DefaultEnabled: false),
            ModuleState.Disabled));
        registry.Upsert(new JinraiModuleStatus(
            new JinraiModuleManifest(
                Id: "jinrai.auth.ldap",
                Name: "LDAP 認証",
                Version: "0.9.5",
                Category: "Auth",
                Description: "LDAP 連携",
                DefaultEnabled: true,
                Dependencies: ["jinrai.core.tls"]),
            ModuleState.Error,
            "ConfigureServices failed: Missing BaseDn setting."));

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddSingleton<IJinraiModuleRegistry>(registry);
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

            // 1) 未認証アクセスは 401 Unauthorized
            HttpResponseMessage unauthResp = await http.GetAsync("/api/v1/modules");
            unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // 2) Auditor / Operator / SuperAdmin で 200 OK
            foreach (string token in new[] { auditorToken, operatorToken, superToken })
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/modules");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);

                List<ModuleStatusItemResponse>? list = await resp.Content.ReadFromJsonAsync<List<ModuleStatusItemResponse>>();
                list.Should().NotBeNull();
                list!.Should().HaveCount(3);

                list[0].Id.Should().Be("jinrai.notifications.webhook");
                list[0].Name.Should().Be("カスタム Webhook 通知");
                list[0].Version.Should().Be("1.0.0");
                list[0].Category.Should().Be("Notification");
                list[0].DefaultEnabled.Should().BeFalse();
                list[0].Dependencies.Should().Equal("jinrai.core.events");
                list[0].State.Should().Be("Enabled");
                list[0].ErrorMessage.Should().BeNull();

                list[1].Id.Should().Be("jinrai.storage.s3");
                list[1].State.Should().Be("Disabled");
                list[1].ErrorMessage.Should().BeNull();
                list[1].Dependencies.Should().BeEmpty();

                list[2].Id.Should().Be("jinrai.auth.ldap");
                list[2].State.Should().Be("Error");
                list[2].ErrorMessage.Should().Be("ConfigureServices failed: Missing BaseDn setting.");
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_MOD_API_002_GetModules_MasksSensitiveSettingsKeysAndUrlUserInfo]
    /// <c>GET /api/v1/modules</c> がシークレット系キー・ネストキー・URL 認証情報・クエリ内機密パラメータをすべて <c>********</c> へマスクし、平文を返さないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_API_002_GetModules_MasksSensitiveSettingsKeysAndUrlUserInfo()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        const string rawSigningSecret = "hmac-super-secret-value-999";
        const string rawUserPassword = "url-embedded-password-xyz";
        const string rawBindPassword = "ldap-bind-password-123";
        const string rawQueryApiKey = "query-apikey-secret-456";
        const string rawClientSecret = "oauth-client-secret-789";

        var registry = new JinraiModuleRegistry();
        registry.Upsert(new JinraiModuleStatus(
            new JinraiModuleManifest(
                Id: "jinrai.test.webhook",
                Name: "Webhook 通知テスト",
                Version: "1.0.0",
                Category: "Notification",
                Description: "マスキング検証用モジュール",
                DefaultEnabled: false),
            ModuleState.Enabled));

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Modules:jinrai.test.webhook:Enabled"] = "true",
            ["Modules:jinrai.test.webhook:Settings:WebhookUrl"] = $"https://botuser:{rawUserPassword}@hooks.example.com:8443/services/T1?api_key={rawQueryApiKey}&mode=json",
            ["Modules:jinrai.test.webhook:Settings:Events:0"] = "PostLogin",
            ["Modules:jinrai.test.webhook:Settings:Events:1"] = "PostUpload",
            ["Modules:jinrai.test.webhook:Settings:TimeoutSeconds"] = "12",
            ["Modules:jinrai.test.webhook:Settings:AllowInsecureHttp"] = "false",
            ["Modules:jinrai.test.webhook:Settings:SigningSecret"] = rawSigningSecret,
            ["Modules:jinrai.test.webhook:Settings:Password"] = rawUserPassword,
            ["Modules:jinrai.test.webhook:Settings:AccessToken"] = "tok-abc-123",
            ["Modules:jinrai.test.webhook:Settings:ApiKey"] = "key-def-456",
            ["Modules:jinrai.test.webhook:Settings:PrivateKey"] = "pem-private-key-data",
            ["Modules:jinrai.test.webhook:Settings:Credentials:ClientSecret"] = rawClientSecret,
            ["Modules:jinrai.test.webhook:Settings:Credentials:BindPassword"] = rawBindPassword,
        });
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddSingleton<IJinraiModuleRegistry>(registry);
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
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/modules");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
            HttpResponseMessage resp = await http.SendAsync(req);

            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            string rawJson = await resp.Content.ReadAsStringAsync();

            rawJson.Should().NotContain(rawSigningSecret);
            rawJson.Should().NotContain(rawUserPassword);
            rawJson.Should().NotContain(rawBindPassword);
            rawJson.Should().NotContain(rawQueryApiKey);
            rawJson.Should().NotContain(rawClientSecret);
            rawJson.Should().NotContain("botuser");
            rawJson.Should().NotContain("tok-abc-123");
            rawJson.Should().NotContain("key-def-456");
            rawJson.Should().NotContain("pem-private-key-data");

            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement item = doc.RootElement[0];
            JsonElement settings = item.GetProperty("settings");

            settings.GetProperty("SigningSecret").GetString().Should().Be(ModuleStatusQueryService.MaskedValue);
            settings.GetProperty("Password").GetString().Should().Be(ModuleStatusQueryService.MaskedValue);
            settings.GetProperty("AccessToken").GetString().Should().Be(ModuleStatusQueryService.MaskedValue);
            settings.GetProperty("ApiKey").GetString().Should().Be(ModuleStatusQueryService.MaskedValue);
            settings.GetProperty("PrivateKey").GetString().Should().Be(ModuleStatusQueryService.MaskedValue);
            settings.GetProperty("Credentials").GetProperty("ClientSecret").GetString().Should().Be(ModuleStatusQueryService.MaskedValue);
            settings.GetProperty("Credentials").GetProperty("BindPassword").GetString().Should().Be(ModuleStatusQueryService.MaskedValue);

            string maskedUrl = settings.GetProperty("WebhookUrl").GetString()!;
            maskedUrl.Should().StartWith("https://********@hooks.example.com:8443/services/T1");
            maskedUrl.Should().Contain("api_key=********");
            maskedUrl.Should().Contain("mode=json");

            settings.GetProperty("TimeoutSeconds").GetInt64().Should().Be(12);
            settings.GetProperty("AllowInsecureHttp").GetBoolean().Should().BeFalse();
            settings.GetProperty("Events").EnumerateArray().Select(e => e.GetString()).Should().Equal("PostLogin", "PostUpload");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_MOD_API_003_GetModules_WhenRegistryUnregistered_ReturnsEmptyArraySafely]
    /// <see cref="IJinraiModuleRegistry"/> が DI に未登録の環境でも <c>GET /api/v1/modules</c> が 200 OK の空配列を返すことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_API_003_GetModules_WhenRegistryUnregistered_ReturnsEmptyArraySafely()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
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
            string token = sessions.CreateSession(Guid.CreateVersion7(), "aud1", "Auditor").Token;

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/modules");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage resp = await http.SendAsync(req);

            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            List<ModuleStatusItemResponse>? list = await resp.Content.ReadFromJsonAsync<List<ModuleStatusItemResponse>>();
            list.Should().NotBeNull();
            list!.Should().BeEmpty();
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_MOD_DESKTOP_001_ManagementApiClient_GetModulesAsync_DeserializesItemsAndHandlesError]
    /// <see cref="ManagementApiClient.GetModulesAsync"/> が JSON 応答をデシリアライズし、エラー応答時に <see langword="null"/> とエラーメッセージを返すことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_DESKTOP_001_ManagementApiClient_GetModulesAsync_DeserializesItemsAndHandlesError()
    {
        const string payloadJson = """
            [
              {
                "id": "jinrai.notifications.webhook",
                "name": "カスタム Webhook 通知",
                "version": "1.0.0",
                "category": "Notification",
                "description": "FTP イベント Webhook",
                "defaultEnabled": false,
                "dependencies": ["jinrai.core.events"],
                "state": "Enabled",
                "errorMessage": null,
                "settings": {
                  "webhookUrl": "https://hooks.example.com/services/T1",
                  "signingSecret": "********",
                  "timeoutSeconds": 5
                }
              },
              {
                "id": "jinrai.auth.ldap",
                "name": "LDAP 認証",
                "version": "0.1.0",
                "category": "Auth",
                "description": "LDAP 認証",
                "defaultEnabled": false,
                "dependencies": [],
                "state": "Error",
                "errorMessage": "Connection refused",
                "settings": null
              }
            ]
            """;

        var okHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json"),
        });

        using var okHttp = new HttpClient(okHandler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var okClient = new ManagementApiClient(okHttp);
        IReadOnlyList<DesktopModuleStatusItem>? items = await okClient.GetModulesAsync();

        items.Should().NotBeNull();
        items!.Should().HaveCount(2);
        items[0].Id.Should().Be("jinrai.notifications.webhook");
        items[0].State.Should().Be("Enabled");
        items[0].Dependencies.Should().Equal("jinrai.core.events");
        items[0].Settings.Should().NotBeNull();
        items[0].Settings!.Value.GetProperty("signingSecret").GetString().Should().Be("********");
        items[1].State.Should().Be("Error");
        items[1].ErrorMessage.Should().Be("Connection refused");
        items[1].Settings.Should().BeNull();

        var errHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("{\"error\":\"モジュール状態取得に失敗しました。\"}", Encoding.UTF8, "application/json"),
        });

        using var errHttp = new HttpClient(errHandler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var errClient = new ManagementApiClient(errHttp);
        IReadOnlyList<DesktopModuleStatusItem>? errResult = await errClient.GetModulesAsync();

        errResult.Should().BeNull();
        errClient.LastErrorMessage.Should().Be("モジュール状態取得に失敗しました。");
    }

    /// <summary>
    /// [UT_MOD_DESKTOP_002_MainWindowViewModel_StandaloneModuleScreenNavigationLoadEmptyAndError]
    /// <see cref="MainWindowViewModel"/> の左ナビゲーション独立項目（<c>SCR-045</c>）表示権限・画面遷移・読込成功・0 件時・エラー時の状態遷移を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_DESKTOP_002_MainWindowViewModel_StandaloneModuleScreenNavigationLoadEmptyAndError()
    {
        int scenario = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            if (scenario == 0)
            {
                const string json = """
                    [
                      {
                        "id": "jinrai.notifications.webhook",
                        "name": "カスタム Webhook 通知",
                        "version": "1.0.0",
                        "category": "Notification",
                        "description": "Webhook 送信",
                        "defaultEnabled": false,
                        "dependencies": [],
                        "state": "Enabled",
                        "errorMessage": null,
                        "settings": { "signingSecret": "********", "timeoutSeconds": 5 }
                      },
                      {
                        "id": "jinrai.security.clamav",
                        "name": "ClamAV 連携",
                        "version": "1.0.0",
                        "category": "Security",
                        "description": "ウイルススキャン",
                        "defaultEnabled": false,
                        "dependencies": ["jinrai.storage.local"],
                        "state": "Error",
                        "errorMessage": "ClamAV daemon unreachable",
                        "settings": null
                      }
                    ]
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            if (scenario == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[]", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("{\"error\":\"API 障害が発生しました。\"}", Encoding.UTF8, "application/json"),
            };
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var vm = new MainWindowViewModel(new ManagementApiClient(http))
        {
            EnableBackgroundHealthPolling = false,
        };

        // 1) Auditor / Operator / SuperAdmin すべてで SCR-045「モジュール管理」が独立項目として表示され、SuperAdmin では SCR-044 と SCR-050 の間に配置されること
        foreach (string role in new[] { "Auditor", "Operator", "SuperAdmin" })
        {
            vm.ApplyAuthenticatedSession("testuser", role);
            vm.NavigationItems.Select(n => n.ScreenId).Should().Contain("SCR-045");
            vm.NavigationItems.Single(n => n.ScreenId == "SCR-045").Title.Should().Be("モジュール管理");
        }

        List<string> superNavIds = vm.NavigationItems.Select(n => n.ScreenId).ToList();
        superNavIds.IndexOf("SCR-044").Should().BeLessThan(superNavIds.IndexOf("SCR-045"));
        superNavIds.IndexOf("SCR-045").Should().BeLessThan(superNavIds.IndexOf("SCR-050"));

        // 2) 「モジュール管理」(SCR-045) へ遷移 -> 自動読み込み成功
        ScreenNavigationItem scr045 = vm.NavigationItems.Single(n => n.ScreenId == "SCR-045");
        vm.IsScr045.Should().BeFalse();
        vm.NavigateTo(scr045);
        await Task.Yield();

        vm.IsScr045.Should().BeTrue();
        vm.ActiveScreenTitle.Should().Be("モジュール管理");
        vm.IsModulesLoading.Should().BeFalse();
        vm.HasModulesError.Should().BeFalse();
        vm.HasNoModules.Should().BeFalse();
        vm.ModuleItems.Should().HaveCount(2);
        vm.ModulesSummaryText.Should().Be("合計 2 件 (有効: 1 / 無効: 0 / 異常: 1)");

        vm.ModuleItems[0].StateDisplay.Should().Be("有効 (Enabled)");
        vm.ModuleItems[0].HasSettings.Should().BeTrue();
        vm.ModuleItems[0].SettingsJson.Should().Contain("********");
        vm.ModuleItems[1].StateDisplay.Should().Be("異常 (Error)");
        vm.ModuleItems[1].HasErrorMessage.Should().BeTrue();
        vm.ModuleItems[1].ErrorMessage.Should().Be("ClamAV daemon unreachable");
        vm.ModuleItems[1].HasDependencies.Should().BeTrue();
        vm.ModuleItems[1].DependenciesText.Should().Be("jinrai.storage.local");
        vm.ModuleItems[1].HasNoSettings.Should().BeTrue();

        // 3) 0 件応答時 -> HasNoModules が true
        scenario = 1;
        await vm.ReloadModulesCommand.ExecuteAsync(null);
        vm.ModuleItems.Should().BeEmpty();
        vm.HasNoModules.Should().BeTrue();
        vm.HasModulesFeedback.Should().BeTrue();
        vm.ModulesFeedbackMessage.Should().Contain("0 件");

        // 4) エラー応答時 -> HasModulesError が true
        scenario = 2;
        await vm.ReloadModulesCommand.ExecuteAsync(null);
        vm.ModuleItems.Should().BeEmpty();
        vm.HasModulesError.Should().BeTrue();
        vm.ModulesErrorMessage.Should().Be("API 障害が発生しました。");
        vm.HasNoModules.Should().BeFalse();

        // 5) サーバー設定(SCR-040)へ遷移すると IsScr045 が false に戻ること
        ScreenNavigationItem scr040 = vm.NavigationItems.Single(n => n.ScreenId == "SCR-040");
        vm.NavigateTo(scr040);
        vm.IsScr045.Should().BeFalse();
        vm.IsScr040.Should().BeTrue();
    }

    /// <summary>
    /// [UT_MOD_DESKTOP_003_ClamAvHealthClientAndViewModel_HandlesReachableUnreachableAndHttpError]
    /// <see cref="ManagementApiClient.GetClamAvHealthAsync"/> のデシリアライズおよび <see cref="MainWindowViewModel.TestClamAvHealthAsync"/> の成功・失敗・無効状態遷移を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_DESKTOP_003_ClamAvHealthClientAndViewModel_HandlesReachableUnreachableAndHttpError()
    {
        int healthScenario = 0;
        string moduleState = "Disabled";

        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri?.AbsolutePath == "/api/v1/modules")
            {
                string json = $$"""
                    [
                      {
                        "id": "jinrai.security.clamav",
                        "name": "ClamAV ウイルススキャン",
                        "version": "1.1.0",
                        "category": "Security",
                        "description": "ClamAV scan",
                        "defaultEnabled": false,
                        "dependencies": [],
                        "state": "{{moduleState}}",
                        "errorMessage": null,
                        "settings": { "host": "127.0.0.1", "port": 3310 }
                      }
                    ]
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            if (req.RequestUri?.AbsolutePath == "/api/v1/modules/clamav/health")
            {
                if (healthScenario == 0)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"reachable":true,"version":"ClamAV 1.4.1/27500","endpointType":"Tcp","failurePolicy":"FailClose","maxScanSizeBytes":26214400}""",
                            Encoding.UTF8,
                            "application/json"),
                    };
                }

                if (healthScenario == 1)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            """{"reachable":false,"version":null,"endpointType":"Tcp","failurePolicy":"FailClose","maxScanSizeBytes":26214400}""",
                            Encoding.UTF8,
                            "application/json"),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("{\"error\":\"ClamAV 疎通確認エラー\"}", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);

        // 1) ManagementApiClient.GetClamAvHealthAsync のデシリアライズ検証
        DesktopClamAvHealthResult? dto = await client.GetClamAvHealthAsync();
        dto.Should().NotBeNull();
        dto!.Reachable.Should().BeTrue();
        dto.Version.Should().Be("ClamAV 1.4.1/27500");
        dto.EndpointType.Should().Be("Tcp");
        dto.FailurePolicy.Should().Be("FailClose");
        dto.MaxScanSizeBytes.Should().Be(26_214_400L);

        // 2) ViewModel: Disabled 状態では CanTestClamAvHealth=false / ShowClamAvHealthHint=true
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        await vm.LoadModulesAsync();
        DesktopModuleRowItem disabledRow = vm.ModuleItems.Single();
        disabledRow.IsClamAvModule.Should().BeTrue();
        disabledRow.CanTestClamAvHealth.Should().BeFalse();
        disabledRow.ShowClamAvHealthHint.Should().BeTrue();

        // 3) Enabled 状態: 疎通成功
        moduleState = "Enabled";
        await vm.LoadModulesAsync();
        DesktopModuleRowItem enabledRow = vm.ModuleItems.Single();
        enabledRow.CanTestClamAvHealth.Should().BeTrue();
        enabledRow.ShowClamAvHealthHint.Should().BeFalse();

        await enabledRow.TestClamAvHealthCommand!.ExecuteAsync(null);
        enabledRow.IsTestingClamAvHealth.Should().BeFalse();
        enabledRow.HasClamAvHealthResult.Should().BeTrue();
        enabledRow.IsClamAvHealthSuccess.Should().BeTrue();
        enabledRow.ClamAvHealthResultMessage.Should().Contain("接続正常");
        enabledRow.ClamAvHealthResultMessage.Should().Contain("ClamAV 1.4.1/27500");

        // 4) Enabled 状態: reachable=false -> 失敗表示
        healthScenario = 1;
        await enabledRow.TestClamAvHealthCommand!.ExecuteAsync(null);
        enabledRow.IsClamAvHealthSuccess.Should().BeFalse();
        enabledRow.ClamAvHealthResultMessage.Should().Contain("接続失敗");

        // 5) HTTP エラー -> 失敗表示
        healthScenario = 2;
        await enabledRow.TestClamAvHealthCommand!.ExecuteAsync(null);
        enabledRow.IsClamAvHealthSuccess.Should().BeFalse();
        enabledRow.ClamAvHealthResultMessage.Should().Contain("ClamAV 疎通確認エラー");
    }

    /// <summary>
    /// [UT_MOD_DESKTOP_004_UpdateModuleClientAndViewModel_HandlesSaveSecretPreserveClearErrorAndRbac]
    /// <see cref="ManagementApiClient.UpdateModuleAsync"/> および <see cref="MainWindowViewModel.SaveModuleConfigurationAsync"/> の保存・シークレット保持/クリア・再起動バナー・エラー保持・RBAC を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_DESKTOP_004_UpdateModuleClientAndViewModel_HandlesSaveSecretPreserveClearErrorAndRbac()
    {
        bool savedEnabled = false;
        bool savedRestartRequired = false;
        string savedWebhookUrl = "https://hooks.example.com/initial";
        string savedSecretDisplay = "********";
        int savedTimeout = 5;
        bool forceBadRequest = false;
        var capturedPutBodies = new List<string>();

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            if (req.RequestUri?.AbsolutePath == "/api/v1/modules" && req.Method == HttpMethod.Get)
            {
                string json = $$"""
                    [
                      {
                        "id": "jinrai.notifications.webhook",
                        "name": "カスタム Webhook 通知",
                        "version": "1.1.0",
                        "category": "Notification",
                        "description": "Webhook",
                        "defaultEnabled": false,
                        "dependencies": [],
                        "state": "Disabled",
                        "errorMessage": null,
                        "configuredEnabled": {{(savedEnabled ? "true" : "false")}},
                        "restartRequired": {{(savedRestartRequired ? "true" : "false")}},
                        "settings": {
                          "WebhookUrl": "{{savedWebhookUrl}}",
                          "SigningSecret": "{{savedSecretDisplay}}",
                          "Events": ["PostLogin", "PostUpload", "MalwareDetected"],
                          "TimeoutSeconds": {{savedTimeout}},
                          "AllowInsecureHttp": false
                        },
                        "configuredSettings": {
                          "WebhookUrl": "{{savedWebhookUrl}}",
                          "SigningSecret": "{{savedSecretDisplay}}",
                          "Events": ["PostLogin", "PostUpload", "MalwareDetected"],
                          "TimeoutSeconds": {{savedTimeout}},
                          "AllowInsecureHttp": false
                        }
                      }
                    ]
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            if (req.RequestUri?.AbsolutePath == "/api/v1/modules/jinrai.notifications.webhook" && req.Method == HttpMethod.Put)
            {
                string body = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : string.Empty;
                capturedPutBodies.Add(body);

                if (forceBadRequest)
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent(
                            """{"error":"TimeoutSeconds は 1〜60 の整数で指定してください。","errors":["TimeoutSeconds は 1〜60 の整数で指定してください。"]}""",
                            Encoding.UTF8,
                            "application/json"),
                    };
                }

                using JsonDocument putDoc = JsonDocument.Parse(body);
                savedEnabled = putDoc.RootElement.GetProperty("enabled").GetBoolean();
                JsonElement settingsEl = putDoc.RootElement.GetProperty("settings");
                savedWebhookUrl = settingsEl.GetProperty("WebhookUrl").GetString() ?? savedWebhookUrl;
                savedTimeout = settingsEl.GetProperty("TimeoutSeconds").GetInt32();
                string sentSecret = settingsEl.GetProperty("SigningSecret").GetString() ?? string.Empty;
                savedSecretDisplay = string.IsNullOrEmpty(sentSecret) ? string.Empty : "********";
                savedRestartRequired = true;

                string respJson = $$"""
                    {
                      "id": "jinrai.notifications.webhook",
                      "name": "カスタム Webhook 通知",
                      "version": "1.1.0",
                      "category": "Notification",
                      "description": "Webhook",
                      "defaultEnabled": false,
                      "dependencies": [],
                      "state": "Disabled",
                      "errorMessage": null,
                      "configuredEnabled": {{(savedEnabled ? "true" : "false")}},
                      "restartRequired": true,
                      "settings": {
                        "WebhookUrl": "{{savedWebhookUrl}}",
                        "SigningSecret": "{{savedSecretDisplay}}",
                        "Events": ["PostLogin", "PostUpload", "MalwareDetected"],
                        "TimeoutSeconds": {{savedTimeout}},
                        "AllowInsecureHttp": false
                      },
                      "configuredSettings": {
                        "WebhookUrl": "{{savedWebhookUrl}}",
                        "SigningSecret": "{{savedSecretDisplay}}",
                        "Events": ["PostLogin", "PostUpload", "MalwareDetected"],
                        "TimeoutSeconds": {{savedTimeout}},
                        "AllowInsecureHttp": false
                      },
                      "message": "モジュール設定を保存しました。変更を反映するにはサーバーを再起動してください。"
                    }
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(respJson, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };

        // 1) Operator / Auditor では編集不可・読み取り専用案内表示
        foreach (string role in new[] { "Auditor", "Operator" })
        {
            vm.ApplyAuthenticatedSession("user1", role);
            await vm.LoadModulesAsync();
            vm.CanEditModules.Should().BeFalse();
            vm.ShowModulesReadOnlyNotice.Should().BeTrue();
            vm.ModuleItems.Single().CanEdit.Should().BeFalse();
        }

        // 2) SuperAdmin で編集可能になり、シークレット未入力時は "********" を維持して PUT 保存・再起動バナー反映
        vm.ApplyAuthenticatedSession("super1", "SuperAdmin");
        await vm.LoadModulesAsync();
        vm.CanEditModules.Should().BeTrue();
        vm.ShowModulesReadOnlyNotice.Should().BeFalse();
        vm.HasModulesRestartRequired.Should().BeFalse();

        DesktopModuleRowItem row = vm.ModuleItems.Single();
        row.CanEdit.Should().BeTrue();
        row.ToggleEditCommand.Execute(null);
        row.IsEditing.Should().BeTrue();
        row.HasExistingSigningSecret.Should().BeTrue();
        row.EditEnabled = true;
        row.EditWebhookTimeoutSeconds = "15";

        await row.SaveEditCommand.ExecuteAsync(null);
        capturedPutBodies.Should().HaveCount(1);
        using (JsonDocument put1 = JsonDocument.Parse(capturedPutBodies[0]))
        {
            put1.RootElement.GetProperty("enabled").GetBoolean().Should().BeTrue();
            put1.RootElement.GetProperty("settings").GetProperty("SigningSecret").GetString().Should().Be("********");
            put1.RootElement.GetProperty("settings").GetProperty("TimeoutSeconds").GetInt32().Should().Be(15);
        }

        vm.HasModulesRestartRequired.Should().BeTrue();
        vm.ModulesFeedbackMessage.Should().Be("モジュール設定を保存しました。");
        DesktopModuleRowItem refreshedRow = vm.ModuleItems.Single();
        refreshedRow.ConfiguredEnabled.Should().BeTrue();
        refreshedRow.ShowRestartRequiredBadge.Should().BeTrue();
        refreshedRow.RestartRequiredBadgeText.Should().Contain("次回起動時: 有効");

        // 3) エラー時: エラーメッセージ表示・入力内容が維持されること
        forceBadRequest = true;
        refreshedRow.ToggleEditCommand.Execute(null);
        refreshedRow.EditWebhookTimeoutSeconds = "999";
        await refreshedRow.SaveEditCommand.ExecuteAsync(null);
        refreshedRow.HasEditError.Should().BeTrue();
        refreshedRow.EditErrorMessage.Should().Contain("TimeoutSeconds");
        refreshedRow.IsEditing.Should().BeTrue();
        refreshedRow.EditWebhookTimeoutSeconds.Should().Be("999");

        // 4) クリアチェック時は空文字 "" が送信されること
        forceBadRequest = false;
        refreshedRow.EditWebhookTimeoutSeconds = "20";
        refreshedRow.ClearSigningSecret = true;
        await refreshedRow.SaveEditCommand.ExecuteAsync(null);
        using (JsonDocument putClear = JsonDocument.Parse(capturedPutBodies[^1]))
        {
            putClear.RootElement.GetProperty("settings").GetProperty("SigningSecret").GetString().Should().BeEmpty();
            putClear.RootElement.GetProperty("settings").GetProperty("TimeoutSeconds").GetInt32().Should().Be(20);
        }

        // 5) ManagementApiClient.UpdateModuleAsync の HTTP 400 ハンドリング直接検証
        forceBadRequest = true;
        DesktopModuleUpdateResult? errRes = await client.UpdateModuleAsync(
            "jinrai.notifications.webhook",
            new DesktopModuleUpdateRequest(true, new Dictionary<string, object?> { ["TimeoutSeconds"] = 999 }));
        errRes.Should().BeNull();
        client.LastErrorMessages.Should().ContainSingle(m => m.Contains("TimeoutSeconds"));
    }

    /// <summary>
    /// [UT_MOD_DESKTOP_005_PolicyDisplayOptionsColorPaletteAndReadOnlyView]
    /// <see cref="DesktopModuleRowItem"/> の ClamAV/Webhook/LDAP 日本語選択肢・拒否(赤)/許可(緑)リアルタイム配色切替・
    /// API 値維持(<c>FailClose</c>/<c>FailOpen</c>)・閲覧専用ロールでの詳細表示トグル動作を検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_DESKTOP_005_PolicyDisplayOptionsColorPaletteAndReadOnlyView()
    {
        using JsonDocument clamDoc = JsonDocument.Parse("""
            {
              "Host": "127.0.0.1",
              "Port": 3310,
              "TimeoutSeconds": 30,
              "FailurePolicy": "FailClose",
              "MaxScanSizeBytes": 26214400,
              "MaxScanSizePolicy": "FailOpen",
              "ChunkSizeBytes": 65536
            }
            """);

        var clamStatus = new DesktopModuleStatusItem(
            Id: DesktopModuleRowItem.ClamAvModuleId,
            Name: "ClamAV ウイルススキャン",
            Version: "1.2.0",
            Category: "Security",
            Description: "ClamAV",
            DefaultEnabled: false,
            Dependencies: [],
            State: "Disabled",
            ErrorMessage: null,
            Settings: clamDoc.RootElement.Clone(),
            ConfiguredEnabled: false,
            RestartRequired: false,
            ConfiguredSettings: clamDoc.RootElement.Clone());

        // 閲覧専用ロール: 詳細は開閉できるが保存不可
        var roRow = new DesktopModuleRowItem(clamStatus, canEdit: false);
        roRow.IsReadOnlyMode.Should().BeTrue();
        roRow.CanSaveEdit.Should().BeFalse();
        roRow.EditToggleButtonText.Should().Be("設定詳細を表示");
        roRow.ToggleEditCommand.Execute(null);
        roRow.IsEditing.Should().BeTrue();
        roRow.EditToggleButtonText.Should().Be("設定詳細を閉じる");

        // 初期配色: FailClose=赤(#EF4444)、FailOpen=緑(#22C55E)
        roRow.SelectedClamAvFailurePolicyOption!.Label.Should().Be("アップロードを拒否(安全側)");
        roRow.IsClamAvFailurePolicyDeny.Should().BeTrue();
        roRow.ClamAvFailurePolicyBadgeText.Should().Be("拒否");
        roRow.ClamAvFailurePolicyBadgeBorder.Should().Be("#EF4444");
        roRow.ClamAvFailurePolicyAccentBorder.Should().Be("#EF4444");

        roRow.SelectedClamAvMaxScanSizePolicyOption!.Label.Should().Be("スキャンをスキップして許可");
        roRow.IsClamAvMaxScanSizePolicyDeny.Should().BeFalse();
        roRow.ClamAvMaxScanSizePolicyBadgeText.Should().Be("許可");
        roRow.ClamAvMaxScanSizePolicyBadgeBorder.Should().Be("#22C55E");
        roRow.ClamAvMaxScanSizePolicyAccentBorder.Should().Be("#22C55E");

        // 最高管理者: 選択肢変更で配色と内部 API 値が連動する
        var rwRow = new DesktopModuleRowItem(clamStatus, canEdit: true);
        rwRow.EditToggleButtonText.Should().Be("設定を編集");
        rwRow.SelectedClamAvFailurePolicyOption = rwRow.ClamAvFailurePolicyDisplayOptions.Single(o => o.Value == "FailOpen");
        rwRow.SelectedClamAvMaxScanSizePolicyOption = rwRow.ClamAvMaxScanSizePolicyDisplayOptions.Single(o => o.Value == "FailClose");

        rwRow.ClamAvFailurePolicyBadgeText.Should().Be("許可");
        rwRow.ClamAvFailurePolicyBadgeBorder.Should().Be("#22C55E");
        rwRow.ClamAvMaxScanSizePolicyBadgeText.Should().Be("拒否");
        rwRow.ClamAvMaxScanSizePolicyBadgeBorder.Should().Be("#EF4444");
        rwRow.SelectedClamAvMaxScanSizePolicyOption.Label.Should().Be("上限超過ファイルを拒否");

        rwRow.TryBuildUpdateRequest(out DesktopModuleUpdateRequest? req, out string? err).Should().BeTrue();
        err.Should().BeNull();
        req!.Settings!["FailurePolicy"].Should().Be("FailOpen");
        req.Settings["MaxScanSizePolicy"].Should().Be("FailClose");

        // Webhook / LDAP チェックボックスの拒否(赤)/許可(緑)バッジ
        rwRow.WebhookAllowInsecureHttpBadgeText.Should().Be("平文拒否");
        rwRow.WebhookAllowInsecureHttpBadgeBorder.Should().Be("#EF4444");
        rwRow.EditAllowInsecureHttp = true;
        rwRow.WebhookAllowInsecureHttpBadgeText.Should().Be("平文許可");
        rwRow.WebhookAllowInsecureHttpBadgeBorder.Should().Be("#22C55E");

        rwRow.LdapAllowUntrustedCertBadgeText.Should().Be("未検証拒否");
        rwRow.LdapAllowUntrustedCertBadgeBorder.Should().Be("#EF4444");
        rwRow.EditLdapAllowUntrustedCertificate = true;
        rwRow.LdapAllowUntrustedCertBadgeText.Should().Be("未検証許可");
        rwRow.LdapAllowUntrustedCertBadgeBorder.Should().Be("#22C55E");
    }

    /// <summary>
    /// [UT_MOD_DESKTOP_006_WebhookBidirectionalNavigationAndHighlight]
    /// サーバー設定「8. イベント通知(Webhook / メール)」とモジュール管理「カスタム Webhook 通知」間の双方向ナビゲーションおよび
    /// 対象モジュールカードの強調表示を検証します。
    /// </summary>
    [Fact]
    public async Task UT_MOD_DESKTOP_006_WebhookBidirectionalNavigationAndHighlight()
    {
        const string json = """
            [
              {
                "id": "jinrai.notifications.webhook",
                "name": "カスタム Webhook 通知",
                "version": "1.4.0",
                "category": "Notification",
                "description": "カスタム JSON Webhook",
                "defaultEnabled": false,
                "dependencies": [],
                "state": "Disabled",
                "errorMessage": null,
                "settings": {}
              },
              {
                "id": "jinrai.security.clamav",
                "name": "ClamAV 連携",
                "version": "1.4.0",
                "category": "Security",
                "description": "ウイルススキャン",
                "defaultEnabled": false,
                "dependencies": [],
                "state": "Disabled",
                "errorMessage": null,
                "settings": {}
              }
            ]
            """;

        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri?.AbsolutePath == "/api/v1/modules")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("super1", "SuperAdmin");

        string? scrolledSection = null;
        vm.ScrollToSettingsSection = sec => scrolledSection = sec;

        // サーバー設定 -> モジュール管理（カスタム Webhook 通知を強調）
        vm.OpenCustomWebhookModuleCommand.Execute(null);
        vm.ActiveScreenId.Should().Be("SCR-045");
        vm.HighlightedModuleId.Should().Be("jinrai.notifications.webhook");
        await vm.LoadModulesAsync();

        DesktopModuleRowItem webhookRow = vm.ModuleItems.Single(m => m.Id == "jinrai.notifications.webhook");
        DesktopModuleRowItem clamAvRow = vm.ModuleItems.Single(m => m.Id == "jinrai.security.clamav");
        webhookRow.Name.Should().Be("カスタム Webhook 通知");
        webhookRow.IsHighlighted.Should().BeTrue();
        webhookRow.CardBorderBrush.Should().Be("#38BDF8");
        clamAvRow.IsHighlighted.Should().BeFalse();

        // モジュール管理（カスタム Webhook 通知）-> サーバー設定セクション8
        webhookRow.OpenEventNotificationSettingsCommand.Execute(null);
        vm.ActiveScreenId.Should().Be("SCR-040");
        vm.IsSettingsSubmenuExpanded.Should().BeTrue();
        vm.ActiveSettingsSectionId.Should().Be("scr040-sec-8");
        scrolledSection.Should().Be("scr040-sec-8");
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = (req, _) => Task.FromResult(responder(req));
        }

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _responder(request, cancellationToken);
    }
}

