// ============================================================================
// ファイル名 : S3UiAndSecretPreservationTests.cs
// 機能概要   : Phase 2 Step 4-3（S3 マウントシークレット保持・Web UI・Desktop UI・モジュール管理 S3 フォーム）の単体・結合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Module.Storage.S3;
using JinraiFTPD.Storage.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [S3UiAndSecretPreservationTests]
/// Step 4-3 で実装したマウント設定シークレット保持、Web UI / Desktop の S3 マウント管理、および <c>jinrai.storage.s3</c> モジュール設定フォームを検証します。
/// </summary>
public sealed class S3UiAndSecretPreservationTests
{
    /// <summary>
    /// [UT_S3_UI_001_MountUpdateAndTestConnection_PreservesClearsAndUpdatesSecretWithoutLeaking]
    /// <c>PUT /api/v1/mounts/{id}</c> および <c>POST /api/v1/mounts/test-connection</c> において、
    /// マスク値（<c>"********"</c>）送信時に既存シークレットを保持し、空文字送信時にクリアし、新規値送信時に更新しつつ、応答および監査ログへ平文シークレットが漏洩しないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_S3_UI_001_MountUpdateAndTestConnection_PreservesClearsAndUpdatesSecretWithoutLeaking()
    {
        var capturedAuthHeaders = new List<string>();
        var s3Handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.Headers.TryGetValues("Authorization", out IEnumerable<string>? authValues))
            {
                capturedAuthHeaders.Add(string.Join(",", authValues));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var s3Http = new HttpClient(s3Handler);
        using var s3Factory = new S3StorageProviderFactory(new S3ModuleOptions(), s3Http);
        await using TestManagementHost host = await TestManagementHost.CreateAsync(s3Factory);

        const string initialSecret = "s3-initial-secret-xyz987";
        const string rotatedSecret = "s3-rotated-secret-abc123";

        string createConfig = JsonSerializer.Serialize(new
        {
            bucket = "corp-archive",
            prefix = "team-a",
            endpoint = "https://s3.stub.local:9000",
            region = "ap-northeast-1",
            accessKeyId = "AKIA-TEST-01",
            secretAccessKey = initialSecret,
            forcePathStyle = true,
        });

        // 1) POST /api/v1/mounts: 作成時レスポンスの secretAccessKey はマスクされ、DB には平文設定が保存される
        HttpResponseMessage createResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts",
            host.SuperToken,
            new MountUpsertRequest("/s3", "S3", createConfig, false, true));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        string createRaw = await createResp.Content.ReadAsStringAsync();
        createRaw.Should().NotContain(initialSecret);

        MountDto? created = JsonSerializer.Deserialize<MountDto>(createRaw, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        created.Should().NotBeNull();
        created!.ProviderType.Should().Be("S3");
        created.RootPathOrConfig.Should().Contain("\"********\"");

        // 2) PUT /api/v1/mounts/{id}: "********" 送信で既存シークレットを保持し、prefix だけ変更できること
        string preserveUpdateConfig = JsonSerializer.Serialize(new
        {
            bucket = "corp-archive",
            prefix = "team-b",
            endpoint = "https://s3.stub.local:9000",
            region = "ap-northeast-1",
            accessKeyId = "AKIA-TEST-01",
            secretAccessKey = "********",
            forcePathStyle = true,
        });

        HttpResponseMessage preserveResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Put,
            $"/api/v1/mounts/{created.Id}",
            host.SuperToken,
            new MountUpsertRequest("/s3", "S3", preserveUpdateConfig, false, true));
        preserveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string preserveRaw = await preserveResp.Content.ReadAsStringAsync();
        preserveRaw.Should().NotContain(initialSecret);
        MountDto? preservedDto = JsonSerializer.Deserialize<MountDto>(preserveRaw, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        preservedDto!.RootPathOrConfig.Should().Contain("team-b").And.Contain("\"********\"");

        using (IServiceScope scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            MountEntity dbMount = await db.Mounts.AsNoTracking().SingleAsync(m => m.Id == created.Id);
            dbMount.ProviderConfigEnc.Should().Contain(initialSecret);
            dbMount.ProviderConfigEnc.Should().Contain("team-b");
        }

        // 3) POST /api/v1/mounts/test-connection (MountId 指定あり + "********") は DB の既存シークレットを用いて署名すること
        HttpResponseMessage testWithMountId = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts/test-connection",
            host.SuperToken,
            new MountTestRequest("S3", preserveUpdateConfig, created.Id));
        testWithMountId.StatusCode.Should().Be(HttpStatusCode.OK);
        MountTestResponse? testResultWithId = await testWithMountId.Content.ReadFromJsonAsync<MountTestResponse>();
        testResultWithId!.Success.Should().BeTrue();

        HttpResponseMessage testWithoutMountId = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts/test-connection",
            host.SuperToken,
            new MountTestRequest("S3", preserveUpdateConfig, null));
        testWithoutMountId.StatusCode.Should().Be(HttpStatusCode.OK);

        capturedAuthHeaders.Should().HaveCount(2);
        capturedAuthHeaders[0].Should().Contain("AWS4-HMAC-SHA256");
        capturedAuthHeaders[0].Should().NotBe(capturedAuthHeaders[1], "MountId 指定時は DB の実シークレットで署名されるため、リテラル ******** の署名とは異なるはずです");

        // 4) PUT /api/v1/mounts/{id}: 空文字 "" 送信でマウント固有シークレットがクリアされること
        string clearConfig = JsonSerializer.Serialize(new
        {
            bucket = "corp-archive",
            prefix = "team-b",
            endpoint = "https://s3.stub.local:9000",
            region = "ap-northeast-1",
            accessKeyId = "",
            secretAccessKey = "",
            forcePathStyle = true,
        });

        HttpResponseMessage clearResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Put,
            $"/api/v1/mounts/{created.Id}",
            host.SuperToken,
            new MountUpsertRequest("/s3", "S3", clearConfig, false, true));
        clearResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string clearRaw = await clearResp.Content.ReadAsStringAsync();
        clearRaw.Should().NotContain(initialSecret);
        MountDto? clearedDto = JsonSerializer.Deserialize<MountDto>(clearRaw, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        clearedDto!.RootPathOrConfig.Should().NotContain("\"********\"");

        using (IServiceScope scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            MountEntity dbMount = await db.Mounts.AsNoTracking().SingleAsync(m => m.Id == created.Id);
            dbMount.ProviderConfigEnc.Should().NotContain(initialSecret);
        }

        // 5) PUT /api/v1/mounts/{id}: 新規シークレット送信で更新され、応答および監査ログに平文が残らないこと
        string rotateConfig = JsonSerializer.Serialize(new
        {
            bucket = "corp-archive",
            prefix = "team-b",
            endpoint = "https://s3.stub.local:9000",
            region = "ap-northeast-1",
            accessKeyId = "AKIA-TEST-01",
            secretAccessKey = rotatedSecret,
            forcePathStyle = true,
        });

        HttpResponseMessage rotateResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Put,
            $"/api/v1/mounts/{created.Id}",
            host.SuperToken,
            new MountUpsertRequest("/s3", "S3", rotateConfig, false, true));
        rotateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string rotateRaw = await rotateResp.Content.ReadAsStringAsync();
        rotateRaw.Should().NotContain(rotatedSecret);
        rotateRaw.Should().Contain("********");

        using (IServiceScope scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            MountEntity dbMount = await db.Mounts.AsNoTracking().SingleAsync(m => m.Id == created.Id);
            dbMount.ProviderConfigEnc.Should().Contain(rotatedSecret);

            List<AuditLogEntity> logs = await db.AuditLogs.AsNoTracking().ToListAsync();
            logs.Should().NotBeEmpty();
            foreach (AuditLogEntity log in logs)
            {
                (log.DetailJson ?? string.Empty).Should().NotContain(initialSecret);
                (log.DetailJson ?? string.Empty).Should().NotContain(rotatedSecret);
            }
        }
    }

    /// <summary>
    /// [UT_S3_UI_002_WebUiIndexHtml_HasS3MountAndModuleFormsWithoutRegression]
    /// Web 管理 UI（<c>wwwroot/index.html</c>）に S3 マウント管理パネル・ウィザード切替・<c>jinrai.storage.s3</c> モジュール専用設定フォームおよびヘルプ解説が追加され、
    /// 既存の文言統一・<c>SCR-***</c> 非表示規約が維持されていることを検証します。
    /// </summary>
    [Fact]
    public void UT_S3_UI_002_WebUiIndexHtml_HasS3MountAndModuleFormsWithoutRegression()
    {
        string indexPath = FindRepoFile("src", "JinraiFTPD.Management.Api", "wwwroot", "index.html");
        File.Exists(indexPath).Should().BeTrue($"index.html must exist at {indexPath}");
        string html = File.ReadAllText(indexPath, Encoding.UTF8);

        // VFS & マウント管理: S3 プロバイダ選択・詳細設定フォーム・ウィザード切替
        html.Should().Contain("id=\"vfs-provider-type\"");
        html.Should().Contain("id=\"vfs-s3-disabled-warn\"");
        html.Should().Contain("id=\"vfs-local-config-panel\"");
        html.Should().Contain("id=\"vfs-s3-config-panel\"");
        html.Should().Contain("id=\"vfs-s3-bucket\"");
        html.Should().Contain("id=\"vfs-s3-secret-key\"");
        html.Should().Contain("id=\"vfs-s3-secret-badge\"");
        html.Should().Contain("id=\"vfs-s3-secret-clear\"");
        html.Should().Contain("設定済み(変更時のみ入力)");
        html.Should().Contain("id=\"mwiz-provider-type\"");
        html.Should().Contain("id=\"mwiz-s3-panel\"");
        html.Should().Contain("id=\"mwiz-s3-bucket\"");
        html.Should().Contain("function collectVfsDetailProviderPayload(");
        html.Should().Contain("function parseS3MountConfigJson(");
        html.Should().Contain("function buildS3MountConfigJson(");
        html.Should().Contain("/api/v1/storage/providers");

        // モジュール管理: jinrai.storage.s3 専用設定フォーム
        html.Should().Contain("normalizedId === 'jinrai.storage.s3'");
        html.Should().Contain("DefaultEndpoint");
        html.Should().Contain("DefaultSecretAccessKey");
        html.Should().Contain("MultipartThresholdBytes");
        html.Should().Contain("MultipartPartSizeBytes");
        html.Should().Contain("MaxRenameObjects");

        // ヘルプ画面: S3 互換ストレージとモジュール管理の案内、および SCR-*** 表記の非表示維持
        html.Should().Contain("S3 互換ストレージ");
        html.Should().NotContain("SCR-030 VFS");
        html.Should().NotContain("SCR-045 モジュール");
        html.Should().NotContain("SCR-050 ヘルプ");
    }

    /// <summary>
    /// [UT_S3_UI_003_DesktopApiClient_GetStorageProvidersAndS3MountPayload]
    /// <see cref="ManagementApiClient"/> が <c>GET /api/v1/storage/providers</c> の取得および S3 プロバイダ種別のマウント作成・更新・<c>mountId</c> 付き接続テスト送信を行えることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_S3_UI_003_DesktopApiClient_GetStorageProvidersAndS3MountPayload()
    {
        var capturedBodies = new Dictionary<string, string>(StringComparer.Ordinal);
        Guid targetMountId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            string body = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : string.Empty;
            capturedBodies[$"{req.Method.Method} {path}"] = body;

            if (path == "/api/v1/storage/providers" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new { providerType = "Local", displayName = "ローカルストレージ", description = "Local", supportsMultiplePaths = true },
                    new { providerType = "S3", displayName = "S3 互換ストレージ", description = "S3", supportsMultiplePaths = false },
                });
            }

            if (path == "/api/v1/mounts" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.Created, new
                {
                    id = targetMountId,
                    virtualPath = "/s3",
                    providerType = "S3",
                    isReadOnly = false,
                    isEnabled = true,
                    rootPathOrConfig = """{"bucket":"corp-bkt","secretAccessKey":"********"}""",
                    physicalPaths = Array.Empty<string>(),
                });
            }

            if (path == $"/api/v1/mounts/{targetMountId}" && req.Method == HttpMethod.Put)
            {
                return JsonResponse(HttpStatusCode.OK, new
                {
                    id = targetMountId,
                    virtualPath = "/s3",
                    providerType = "S3",
                    isReadOnly = true,
                    isEnabled = true,
                    rootPathOrConfig = """{"bucket":"corp-bkt","secretAccessKey":"********"}""",
                    physicalPaths = Array.Empty<string>(),
                });
            }

            if (path == "/api/v1/mounts/test-connection" && req.Method == HttpMethod.Post)
            {
                return JsonResponse(HttpStatusCode.OK, new { success = true, message = "S3 接続テストに成功しました。" });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);

        IReadOnlyList<DesktopStorageProvider> providers = await client.GetStorageProvidersAsync();
        providers.Select(p => p.ProviderType).Should().Equal("Local", "S3");

        const string s3Config = """{"bucket":"corp-bkt","secretAccessKey":"raw-secret"}""";
        DesktopMount? created = await client.CreateMountDetailedAsync(
            new DesktopMountUpsert("/s3", s3Config, false, true, null, null, 63, 0, 0, 0L, 0, 0, false, false, "S3"));
        created.Should().NotBeNull();
        created!.Id.Should().Be(targetMountId);
        using (JsonDocument postDoc = JsonDocument.Parse(capturedBodies["POST /api/v1/mounts"]))
        {
            postDoc.RootElement.GetProperty("providerType").GetString().Should().Be("S3");
            postDoc.RootElement.GetProperty("rootPathOrConfig").GetString().Should().Be(s3Config);
            postDoc.RootElement.GetProperty("physicalPaths").GetArrayLength().Should().Be(0);
        }

        bool updated = await client.UpdateMountDetailedAsync(
            targetMountId,
            new DesktopMountUpsert("/s3", """{"bucket":"corp-bkt","secretAccessKey":"********"}""", true, true, null, null, 63, 0, 0, 0L, 0, 0, false, false, "S3"));
        updated.Should().BeTrue();
        using (JsonDocument putDoc = JsonDocument.Parse(capturedBodies[$"PUT /api/v1/mounts/{targetMountId}"]))
        {
            putDoc.RootElement.GetProperty("providerType").GetString().Should().Be("S3");
            putDoc.RootElement.GetProperty("rootPathOrConfig").GetString().Should().Contain("********");
        }

        DesktopMountTestResult testRes = await client.TestMountConnectionDetailedAsync(
            """{"bucket":"corp-bkt","secretAccessKey":"********"}""",
            providerType: "S3",
            mountId: targetMountId);
        testRes.Success.Should().BeTrue();
        using (JsonDocument testDoc = JsonDocument.Parse(capturedBodies["POST /api/v1/mounts/test-connection"]))
        {
            testDoc.RootElement.GetProperty("providerType").GetString().Should().Be("S3");
            testDoc.RootElement.GetProperty("mountId").GetGuid().Should().Be(targetMountId);
        }
    }

    /// <summary>
    /// [UT_S3_UI_004_DesktopViewModel_S3MountEditingSecretPreservationAndTestConnection]
    /// <see cref="MainWindowViewModel"/> が S3 マウント読込時に既存シークレットマスクを UI 状態へ変換し、
    /// 未変更時は <c>"********"</c>＋<c>mountId</c> 保持、クリア時は <c>""</c> 送信、新規入力時は新規シークレット送信、ウィザード経由作成を正しく実行することを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_S3_UI_004_DesktopViewModel_S3MountEditingSecretPreservationAndTestConnection()
    {
        Guid s3MountId = Guid.Parse("11111111-2222-4333-8444-555555555555");
        var putBodies = new List<string>();
        var postBodies = new List<string>();
        var testBodies = new List<string>();

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            string body = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : string.Empty;

            if (path == "/api/v1/storage/providers" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new { providerType = "Local", displayName = "ローカル", description = "Local", supportsMultiplePaths = true },
                    new { providerType = "S3", displayName = "S3 互換ストレージ", description = "S3", supportsMultiplePaths = false },
                });
            }

            if (path == "/api/v1/mounts" && req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, new[]
                {
                    new
                    {
                        id = s3MountId,
                        virtualPath = "/cloud",
                        providerType = "S3",
                        isReadOnly = false,
                        isEnabled = true,
                        rootPathOrConfig = """{"bucket":"archive-bkt","prefix":"logs","endpoint":"https://s3.local:9000","region":"ap-northeast-1","accessKeyId":"AKIA01","secretAccessKey":"********","forcePathStyle":true}""",
                        physicalPaths = Array.Empty<string>(),
                    },
                });
            }

            if (path == "/api/v1/mounts" && req.Method == HttpMethod.Post)
            {
                postBodies.Add(body);
                return JsonResponse(HttpStatusCode.Created, new
                {
                    id = Guid.CreateVersion7(),
                    virtualPath = "/s3new",
                    providerType = "S3",
                    isReadOnly = false,
                    isEnabled = true,
                    rootPathOrConfig = """{"bucket":"wiz-bkt","secretAccessKey":"********"}""",
                    physicalPaths = Array.Empty<string>(),
                });
            }

            if (path == $"/api/v1/mounts/{s3MountId}" && req.Method == HttpMethod.Put)
            {
                putBodies.Add(body);
                return JsonResponse(HttpStatusCode.OK, new
                {
                    id = s3MountId,
                    virtualPath = "/cloud",
                    providerType = "S3",
                    isReadOnly = false,
                    isEnabled = true,
                    rootPathOrConfig = """{"bucket":"archive-bkt","secretAccessKey":"********"}""",
                    physicalPaths = Array.Empty<string>(),
                });
            }

            if (path == "/api/v1/mounts/test-connection" && req.Method == HttpMethod.Post)
            {
                testBodies.Add(body);
                return JsonResponse(HttpStatusCode.OK, new { success = true, message = "S3 接続確認 OK" });
            }

            return JsonResponse(HttpStatusCode.OK, Array.Empty<object>());
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(client)
        {
            EnableBackgroundHealthPolling = false,
        };
        vm.ApplyAuthenticatedSession("super1", "SuperAdmin");

        await vm.LoadMountsCommand.ExecuteAsync(null);
        vm.AvailableStorageProviders.Select(p => p.ProviderType).Should().Equal("Local", "S3");
        vm.SelectedMount.Should().NotBeNull();
        vm.VfsProviderType.Should().Be("S3");
        vm.IsVfsProviderS3.Should().BeTrue();
        vm.VfsS3Bucket.Should().Be("archive-bkt");
        vm.VfsS3Prefix.Should().Be("logs");
        vm.HasVfsS3ExistingSecret.Should().BeTrue();
        vm.VfsS3SecretAccessKey.Should().BeEmpty();
        vm.ClearVfsS3SecretAccessKey.Should().BeFalse();

        // 1) 未入力で接続テスト + 保存 -> "********" 維持かつ mountId 送信
        await vm.TestVfsMountCommand.ExecuteAsync(null);
        testBodies.Should().HaveCount(1);
        using (JsonDocument td = JsonDocument.Parse(testBodies[0]))
        {
            td.RootElement.GetProperty("providerType").GetString().Should().Be("S3");
            td.RootElement.GetProperty("mountId").GetGuid().Should().Be(s3MountId);
            using JsonDocument cfg = JsonDocument.Parse(td.RootElement.GetProperty("rootPathOrConfig").GetString()!);
            cfg.RootElement.GetProperty("SecretAccessKey").GetString().Should().Be("********");
        }

        await vm.SaveSelectedMountCommand.ExecuteAsync(null);
        putBodies.Should().HaveCount(1);
        using (JsonDocument pd1 = JsonDocument.Parse(putBodies[0]))
        {
            pd1.RootElement.GetProperty("providerType").GetString().Should().Be("S3");
            using JsonDocument cfg = JsonDocument.Parse(pd1.RootElement.GetProperty("rootPathOrConfig").GetString()!);
            cfg.RootElement.GetProperty("SecretAccessKey").GetString().Should().Be("********");
        }

        // 2) クリアチェックボックス ON -> "" 送信
        vm.ClearVfsS3SecretAccessKey = true;
        await vm.SaveSelectedMountCommand.ExecuteAsync(null);
        putBodies.Should().HaveCount(2);
        using (JsonDocument pd2 = JsonDocument.Parse(putBodies[1]))
        {
            using JsonDocument cfg = JsonDocument.Parse(pd2.RootElement.GetProperty("rootPathOrConfig").GetString()!);
            cfg.RootElement.GetProperty("SecretAccessKey").GetString().Should().BeEmpty();
        }

        // 3) 新規シークレット入力 -> 新規値送信
        vm.ClearVfsS3SecretAccessKey = false;
        vm.VfsS3SecretAccessKey = "brand-new-secret";
        await vm.SaveSelectedMountCommand.ExecuteAsync(null);
        putBodies.Should().HaveCount(3);
        using (JsonDocument pd3 = JsonDocument.Parse(putBodies[2]))
        {
            using JsonDocument cfg = JsonDocument.Parse(pd3.RootElement.GetProperty("rootPathOrConfig").GetString()!);
            cfg.RootElement.GetProperty("SecretAccessKey").GetString().Should().Be("brand-new-secret");
        }

        // 4) ウィザードからの S3 マウント作成
        vm.OpenMountWizardCommand.Execute(null);
        vm.MountWizardVirtualPath = "/s3new";
        vm.MountWizardProviderType = "S3";
        vm.MountWizardS3Bucket = "wiz-bkt";
        vm.MountWizardS3SecretAccessKey = "wiz-secret";
        vm.MountWizardNextCommand.Execute(null);
        vm.MountWizardStep.Should().Be(2);
        await vm.MountWizardFinishCommand.ExecuteAsync(null);
        postBodies.Should().HaveCount(1);
        using (JsonDocument wizDoc = JsonDocument.Parse(postBodies[0]))
        {
            wizDoc.RootElement.GetProperty("providerType").GetString().Should().Be("S3");
            using JsonDocument cfg = JsonDocument.Parse(wizDoc.RootElement.GetProperty("rootPathOrConfig").GetString()!);
            cfg.RootElement.GetProperty("Bucket").GetString().Should().Be("wiz-bkt");
            cfg.RootElement.GetProperty("SecretAccessKey").GetString().Should().Be("wiz-secret");
        }
    }

    /// <summary>
    /// [UT_S3_UI_005_DesktopModuleRowItem_S3ModuleFormAndSecretMaskHandling]
    /// <see cref="DesktopModuleRowItem"/> が <c>jinrai.storage.s3</c> モジュール専用フォーム・既存既定シークレットのマスク維持/クリア・および数値境界バリデーションを正しく処理することを検証します。
    /// </summary>
    [Fact]
    public void UT_S3_UI_005_DesktopModuleRowItem_S3ModuleFormAndSecretMaskHandling()
    {
        using JsonDocument settingsDoc = JsonDocument.Parse("""
            {
              "DefaultEndpoint": "https://minio.local:9000",
              "DefaultRegion": "ap-northeast-1",
              "DefaultAccessKeyId": "MINIO-KEY",
              "DefaultSecretAccessKey": "********",
              "DefaultForcePathStyle": true,
              "TimeoutSeconds": 30,
              "MultipartThresholdBytes": 16777216,
              "MultipartPartSizeBytes": 8388608,
              "MaxRenameObjects": 2000
            }
            """);

        var status = new DesktopModuleStatusItem(
            Id: "jinrai.storage.s3",
            Name: "S3 互換ストレージ",
            Version: "1.2.0",
            Category: "Storage",
            Description: "S3 storage provider",
            DefaultEnabled: false,
            Dependencies: [],
            State: "Enabled",
            ErrorMessage: null,
            Settings: settingsDoc.RootElement.Clone(),
            ConfiguredEnabled: true,
            RestartRequired: false,
            ConfiguredSettings: settingsDoc.RootElement.Clone());

        var row = new DesktopModuleRowItem(status, canEdit: true);
        row.IsS3StorageModule.Should().BeTrue();
        row.HasExistingS3DefaultSecret.Should().BeTrue();
        row.CanTypeS3DefaultSecret.Should().BeTrue();
        row.EditS3DefaultEndpoint.Should().Be("https://minio.local:9000");
        row.EditS3DefaultRegion.Should().Be("ap-northeast-1");
        row.EditS3DefaultAccessKeyId.Should().Be("MINIO-KEY");
        row.EditS3DefaultSecretAccessKey.Should().BeEmpty();
        row.EditS3DefaultForcePathStyle.Should().BeTrue();
        row.EditS3TimeoutSeconds.Should().Be("30");
        row.EditS3MultipartThresholdBytes.Should().Be("16777216");
        row.EditS3MultipartPartSizeBytes.Should().Be("8388608");
        row.EditS3MaxRenameObjects.Should().Be("2000");

        // 1) シークレット未入力 + クリアOFF -> "********" を維持してペイロード生成
        row.TryBuildUpdateRequest(out DesktopModuleUpdateRequest? req1, out string? err1).Should().BeTrue();
        err1.Should().BeNull();
        req1!.Settings!["DefaultSecretAccessKey"].Should().Be("********");

        // 2) クリアON -> 入力不可になり、"" を送信
        row.ClearS3DefaultSecret = true;
        row.CanTypeS3DefaultSecret.Should().BeFalse();
        row.TryBuildUpdateRequest(out DesktopModuleUpdateRequest? req2, out string? err2).Should().BeTrue();
        err2.Should().BeNull();
        req2!.Settings!["DefaultSecretAccessKey"].Should().Be(string.Empty);

        // 3) 新規シークレット入力 -> 入力値を送信
        row.ClearS3DefaultSecret = false;
        row.EditS3DefaultSecretAccessKey = "new-default-secret";
        row.TryBuildUpdateRequest(out DesktopModuleUpdateRequest? req3, out string? err3).Should().BeTrue();
        err3.Should().BeNull();
        req3!.Settings!["DefaultSecretAccessKey"].Should().Be("new-default-secret");

        // 4) 境界バリデーション（パートサイズ 5 MiB 未満はエラー）
        row.EditS3MultipartPartSizeBytes = "1024";
        row.TryBuildUpdateRequest(out _, out string? badPartErr).Should().BeFalse();
        badPartErr.Should().Contain("5 MiB");
    }

    private static string FindRepoFile(params string[] relativeParts)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(new[] { dir.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return Path.Combine(new[] { Directory.GetCurrentDirectory() }.Concat(relativeParts).ToArray());
    }

    private static async Task<HttpResponseMessage> SendAuthedJsonAsync<T>(
        HttpClient client,
        HttpMethod method,
        string url,
        string token,
        T payload)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(payload);
        return await client.SendAsync(req);
    }

    private static HttpResponseMessage JsonResponse<T>(HttpStatusCode statusCode, T payload) =>
        new(statusCode)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json"),
        };

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class TestManagementHost : IAsyncDisposable
    {
        private readonly SqliteConnection _sqlite;
        private readonly WebApplication _app;

        private TestManagementHost(
            SqliteConnection sqlite,
            WebApplication app,
            HttpClient client,
            string superToken)
        {
            _sqlite = sqlite;
            _app = app;
            Client = client;
            SuperToken = superToken;
        }

        public HttpClient Client { get; }
        public string SuperToken { get; }
        public IServiceProvider Services => _app.Services;

        public static async Task<TestManagementHost> CreateAsync(params IStorageProviderFactory[] extraFactories)
        {
            var sqlite = new SqliteConnection("Data Source=:memory:");
            await sqlite.OpenAsync();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            foreach (IStorageProviderFactory factory in extraFactories)
            {
                builder.Services.AddSingleton<IStorageProviderFactory>(factory);
            }

            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;

            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            return new TestManagementHost(sqlite, app, client, superToken);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync();
            await _sqlite.DisposeAsync();
        }
    }
}

