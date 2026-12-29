// ============================================================================
// ファイル名 : StorageProviderExtensibilityTests.cs
// 機能概要   : 外部モジュール対応ストレージプロバイダ基盤（Registry・Factory・管理 API・VFS/IPC 結合・一時ステージング管理）の単体・結合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-20
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Engine.Ipc.Hooks;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Infrastructure.Storage;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;
using JinraiFTPD.Vfs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using CoreErrorCode = JinraiFTPD.Core.ErrorCode;
using ProtoErrorCode = JinraiFTPD.Contracts.Ipc.V1.ErrorCode;
using ProtoWriteMode = JinraiFTPD.Contracts.Ipc.V1.WriteMode;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [StorageProviderExtensibilityTests] <see cref="IStorageProviderFactory"/> / <see cref="IStorageProviderRegistry"/> /
/// <see cref="EngineIpcService"/> / 管理 API の外部ストレージプロバイダ拡張基盤を検証します。
/// </summary>
public sealed class StorageProviderExtensibilityTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_stor_ext_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_STOR_001_Registry_RegistersDefaultLocalAndCustomMockRemote_AndDetectsDuplicates]
    /// 既定で Local が登録され、空種別が Local へフォールバックすること、MockRemote の DI 解決、および重複登録時の例外検知を検証します。
    /// </summary>
    [Fact]
    public void UT_STOR_001_Registry_RegistersDefaultLocalAndCustomMockRemote_AndDetectsDuplicates()
    {
        var mockFactory = new InMemoryStorageProviderFactory();
        var registry = new StorageProviderRegistry([new LocalStorageProviderFactory(), mockFactory]);

        IReadOnlyList<StorageProviderDescriptor> descriptors = registry.GetRegisteredProviders();
        descriptors.Select(d => d.ProviderType).Should().ContainInOrder("Local", "MockRemote");
        descriptors.Single(d => d.ProviderType == "Local").SupportsMultiplePaths.Should().BeTrue();
        descriptors.Single(d => d.ProviderType == "MockRemote").SupportsMultiplePaths.Should().BeFalse();

        registry.TryGetFactory(null, out IStorageProviderFactory? defaultFromNull).Should().BeTrue();
        defaultFromNull!.ProviderType.Should().Be("Local");

        registry.TryGetFactory("   ", out IStorageProviderFactory? defaultFromWhitespace).Should().BeTrue();
        defaultFromWhitespace!.ProviderType.Should().Be("Local");

        registry.TryGetFactory("local", out IStorageProviderFactory? caseInsensitiveLocal).Should().BeTrue();
        caseInsensitiveLocal!.ProviderType.Should().Be("Local");

        registry.TryGetFactory("mockremote", out IStorageProviderFactory? caseInsensitiveMock).Should().BeTrue();
        caseInsensitiveMock!.ProviderType.Should().Be("MockRemote");

        registry.TryGetFactory("UnknownProvider", out _).Should().BeFalse();

        Action duplicateAct = () => _ = new StorageProviderRegistry(
        [
            new LocalStorageProviderFactory(),
            new InMemoryStorageProviderFactory(),
            new InMemoryStorageProviderFactory(),
        ]);
        duplicateAct.Should().Throw<InvalidOperationException>()
            .WithMessage("*MockRemote*");
    }

    /// <summary>
    /// [UT_STOR_002_ManagementApi_GetStorageProviders_AndMountValidationMasking]
    /// <c>GET /api/v1/storage/providers</c>、未登録・設定不正時の 400 Bad Request、非 Local 時のローカルディレクトリ非生成、および応答・監査ログでの機密値マスキングを検証します。
    /// </summary>
    [Fact]
    public async Task UT_STOR_002_ManagementApi_GetStorageProviders_AndMountValidationMasking()
    {
        Directory.CreateDirectory(_tempRoot);
        var mockFactory = new InMemoryStorageProviderFactory();

        await using TestManagementHost host = await TestManagementHost.CreateAsync(mockFactory);

        // 1) 未認証は 401
        HttpResponseMessage unauthProviders = await host.Client.GetAsync("/api/v1/storage/providers");
        unauthProviders.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2) 認証済み管理者は Local + MockRemote を取得できる
        foreach (string token in new[] { host.AuditorToken, host.OperatorToken, host.SuperToken })
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/storage/providers");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage resp = await host.Client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);

            List<StorageProviderDescriptor>? providers =
                await resp.Content.ReadFromJsonAsync<List<StorageProviderDescriptor>>();
            providers.Should().NotBeNull();
            providers!.Select(p => p.ProviderType).Should().ContainInOrder("Local", "MockRemote");
        }

        // 3) 未登録プロバイダで POST / PUT は 400 Bad Request
        HttpResponseMessage unknownPost = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts",
            host.SuperToken,
            new MountUpsertRequest("/unknown", "UnknownCloud", """{"bucket":"b1"}""", false, true));
        unknownPost.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        string unknownPostBody = await unknownPost.Content.ReadAsStringAsync();
        unknownPostBody.Should().Contain("UnknownCloud");

        // 4) ValidateConfig 失敗（不正 JSON / bucket 欠落）は 400 Bad Request
        HttpResponseMessage badConfigPost = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts",
            host.SuperToken,
            new MountUpsertRequest("/badcfg", "MockRemote", """{"bucket":""}""", false, true));
        badConfigPost.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badConfigPost.Content.ReadAsStringAsync()).Should().Contain("bucket");

        // 5) 正常な MockRemote マウント作成：CreateDirectoryIfNotExists=true でもローカルフォルダを作成せず、応答＆監査ログの secretAccessKey をマスクする
        string nonExistentFolderConfig = JsonSerializer.Serialize(new
        {
            bucket = "corp-archive",
            secretAccessKey = "s3cr3t-key-123",
            endpoint = Path.Combine(_tempRoot, "should-not-be-created-as-dir"),
        });

        HttpResponseMessage createMockResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts",
            host.SuperToken,
            new MountUpsertRequest("/cloud", "mockremote", nonExistentFolderConfig, false, true, CreateDirectoryIfNotExists: true));
        createMockResp.StatusCode.Should().Be(HttpStatusCode.Created);
        Directory.Exists(Path.Combine(_tempRoot, "should-not-be-created-as-dir")).Should().BeFalse();

        string createRawJson = await createMockResp.Content.ReadAsStringAsync();
        createRawJson.Should().NotContain("s3cr3t-key-123");
        createRawJson.Should().Contain("********");
        MountDto createdDto = (await createMockResp.Content.ReadFromJsonAsync<MountDto>())!;
        createdDto.ProviderType.Should().Be("MockRemote");
        createdDto.RootPathOrConfig.Should().Contain("********");
        createdDto.RootPathOrConfig.Should().NotContain("s3cr3t-key-123");

        // GET /api/v1/mounts でもマスク維持
        using (var getReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/mounts"))
        {
            getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AuditorToken);
            HttpResponseMessage getResp = await host.Client.SendAsync(getReq);
            getResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string listJson = await getResp.Content.ReadAsStringAsync();
            listJson.Should().NotContain("s3cr3t-key-123");
            listJson.Should().Contain("********");
        }

        // PUT /api/v1/mounts/{id} で未登録プロバイダ指定は 400、正常更新はマスク返却
        HttpResponseMessage unknownPut = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Put,
            $"/api/v1/mounts/{createdDto.Id}",
            host.SuperToken,
            new MountUpsertRequest("/cloud", "NoSuchProvider", nonExistentFolderConfig, false, true));
        unknownPut.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        string updatedConfig = JsonSerializer.Serialize(new
        {
            bucket = "corp-archive",
            secretAccessKey = "another-top-secret-456",
        });
        HttpResponseMessage updateMockResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Put,
            $"/api/v1/mounts/{createdDto.Id}",
            host.SuperToken,
            new MountUpsertRequest("/cloud", "MockRemote", updatedConfig, true, true));
        updateMockResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string updateJson = await updateMockResp.Content.ReadAsStringAsync();
        updateJson.Should().NotContain("another-top-secret-456");
        updateJson.Should().Contain("********");

        // Local マウントは従来どおり平文パスが返却されること
        string localDir = Path.Combine(_tempRoot, "local-mount");
        Directory.CreateDirectory(localDir);
        HttpResponseMessage localResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts",
            host.SuperToken,
            new MountUpsertRequest("/local", "Local", localDir, false, true));
        localResp.StatusCode.Should().Be(HttpStatusCode.Created);
        MountDto localDto = (await localResp.Content.ReadFromJsonAsync<MountDto>())!;
        localDto.RootPathOrConfig.Should().Be(localDir);

        // 監査ログに機密値が平文保存されていないこと
        using IServiceScope scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        List<AuditLogEntity> audits = await db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == "MOUNT_CREATE" || a.Action == "MOUNT_UPDATE")
            .ToListAsync();
        audits.Should().NotBeEmpty();
        foreach (AuditLogEntity entry in audits)
        {
            entry.DetailJson.Should().NotContain("s3cr3t-key-123");
            entry.DetailJson.Should().NotContain("another-top-secret-456");
        }
    }

    /// <summary>
    /// [UT_STOR_003_MountConnectionTestApi_DelegatesToRemoteAndLocalProviders]
    /// <c>POST /api/v1/mounts/test-connection</c> が Local と外部プロバイダ双方の <see cref="IStorageProvider.TestConnectionAsync"/> へ委譲し、成功・失敗を返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_STOR_003_MountConnectionTestApi_DelegatesToRemoteAndLocalProviders()
    {
        Directory.CreateDirectory(_tempRoot);
        var mockFactory = new InMemoryStorageProviderFactory();
        await using TestManagementHost host = await TestManagementHost.CreateAsync(mockFactory);

        // 1) MockRemote 成功
        HttpResponseMessage okResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts/test-connection",
            host.SuperToken,
            new MountTestRequest("MockRemote", """{"bucket":"test-ok","secretAccessKey":"k1","simulateConnectionFailure":false}"""));
        okResp.StatusCode.Should().Be(HttpStatusCode.OK);
        MountTestResponse okBody = (await okResp.Content.ReadFromJsonAsync<MountTestResponse>())!;
        okBody.Success.Should().BeTrue();
        okBody.Message.Should().Contain("test-ok");

        // 2) MockRemote 失敗
        HttpResponseMessage failResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts/test-connection",
            host.SuperToken,
            new MountTestRequest("MockRemote", """{"bucket":"test-ng","secretAccessKey":"k1","simulateConnectionFailure":true}"""));
        failResp.StatusCode.Should().Be(HttpStatusCode.OK);
        MountTestResponse failBody = (await failResp.Content.ReadFromJsonAsync<MountTestResponse>())!;
        failBody.Success.Should().BeFalse();
        failBody.Message.Should().Contain("test-ng");

        // 3) 未登録プロバイダ失敗
        HttpResponseMessage unknownResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts/test-connection",
            host.SuperToken,
            new MountTestRequest("MissingCloud", "{}"));
        unknownResp.StatusCode.Should().Be(HttpStatusCode.OK);
        MountTestResponse unknownBody = (await unknownResp.Content.ReadFromJsonAsync<MountTestResponse>())!;
        unknownBody.Success.Should().BeFalse();
        unknownBody.Message.Should().Contain("MissingCloud");

        // 4) Local 後方互換テスト
        string localDir = Path.Combine(_tempRoot, "conn-local");
        Directory.CreateDirectory(localDir);
        HttpResponseMessage localResp = await SendAuthedJsonAsync(
            host.Client,
            HttpMethod.Post,
            "/api/v1/mounts/test-connection",
            host.SuperToken,
            new MountTestRequest("Local", localDir));
        localResp.StatusCode.Should().Be(HttpStatusCode.OK);
        MountTestResponse localBody = (await localResp.Content.ReadFromJsonAsync<MountTestResponse>())!;
        localBody.Success.Should().BeTrue();
        localBody.Message.Should().Contain("1 件のパスに到達可能です");
    }

    /// <summary>
    /// [UT_STOR_004_MockRemote_VfsIpc_CrudOperations_AndDbContextResolution]
    /// <see cref="DbVfsContextProvider"/> が DB 内の Local / MockRemote 両マウントを解決し、
    /// MockRemote マウントに対する LIST / STAT / MKD / RMD / DELE / RNFR-RNTO が VFS / IPC 経由で正常動作することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_STOR_004_MockRemote_VfsIpc_CrudOperations_AndDbContextResolution()
    {
        Directory.CreateDirectory(_tempRoot);
        string localDir = Path.Combine(_tempRoot, "local-root");
        Directory.CreateDirectory(localDir);
        await File.WriteAllTextAsync(Path.Combine(localDir, "hello-local.txt"), "local-ok");

        var mockFactory = new InMemoryStorageProviderFactory();
        await using TestManagementHost host = await TestManagementHost.CreateAsync(mockFactory);

        Guid ownerUserId = Guid.CreateVersion7();
        Guid localMountId = Guid.CreateVersion7();
        Guid cloudMountId = Guid.CreateVersion7();
        using (IServiceScope scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            db.Mounts.AddRange(
                new MountEntity
                {
                    Id = localMountId,
                    VirtualPath = "/",
                    ProviderType = "Local",
                    ProviderConfigEnc = localDir,
                    IsReadOnly = false,
                    IsEnabled = true,
                    OwnerUserId = ownerUserId,
                    OwnerPermissionsMask = 63,
                },
                new MountEntity
                {
                    Id = cloudMountId,
                    VirtualPath = "/cloud",
                    ProviderType = "MockRemote",
                    ProviderConfigEnc = """{"bucket":"vfs-crud","secretAccessKey":"s3cr3t"}""",
                    IsReadOnly = false,
                    IsEnabled = true,
                    OwnerUserId = ownerUserId,
                    OwnerPermissionsMask = 63,
                });
            await db.SaveChangesAsync();
        }

        var runtimeInfo = new ManagementHostRuntimeInfo(
            "JinraiFTPD",
            "1.2.0",
            _tempRoot,
            DateTimeOffset.UtcNow,
            DefaultLogDirectory: _tempRoot);
        var dbVfsProvider = new DbVfsContextProvider(
            host.Services.GetRequiredService<IServiceScopeFactory>(),
            host.Services.GetRequiredService<IStorageProviderRegistry>(),
            runtimeInfo,
            NullLogger<DbVfsContextProvider>.Instance);

        IReadOnlyList<MountContext> resolvedMounts = await dbVfsProvider.GetMountsAsync();
        resolvedMounts.Should().HaveCount(2);
        resolvedMounts.Single(m => m.MountId == localMountId).StorageProvider.Should().BeAssignableTo<ILocalPathStorageProvider>();
        resolvedMounts.Single(m => m.MountId == cloudMountId).StorageProvider.ProviderType.Should().Be("MockRemote");

        EngineIpcService ipc = CreateIpcWithProvider(dbVfsProvider, ownerUserId, hook: null);
        string session = await AuthenticateAsync(ipc, "alice");

        // MKD (/cloud/projects)
        CreateDirectoryResponse mkd = await ipc.CreateDirectory(
            new CreateDirectoryRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                CurrentVirtualCwd = "/",
                TargetPath = "/cloud/projects",
            },
            new TestServerCallContext());
        mkd.Status.Code.Should().Be(ProtoErrorCode.Ok);

        // STOR (/cloud/projects/report.txt)
        CommitWriteResponse upload = await UploadTextAsync(ipc, session, "/cloud/projects/report.txt", "tx-crud-1", "report-body");
        upload.Status.Code.Should().Be(ProtoErrorCode.Ok);

        // STAT (/cloud/projects/report.txt)
        GetEntryResponse stat = await ipc.GetEntry(
            new GetEntryRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                CurrentVirtualCwd = "/cloud",
                TargetPath = "projects/report.txt",
            },
            new TestServerCallContext());
        stat.Status.Code.Should().Be(ProtoErrorCode.Ok);
        stat.Entry.SizeBytes.Should().Be(Encoding.UTF8.GetByteCount("report-body"));

        // LIST (/cloud/projects)
        var listWriter = new TestServerStreamWriter<ListDirectoryResponse>();
        await ipc.ListDirectory(
            new ListDirectoryRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                CurrentVirtualCwd = "/",
                TargetPath = "/cloud/projects",
            },
            listWriter,
            new TestServerCallContext());
        listWriter.Items.SelectMany(c => c.Entries).Select(e => e.Name).Should().Contain("report.txt");

        // RNFR-RNTO (/cloud/projects/report.txt -> /cloud/projects/final.txt)
        MoveEntryResponse rename = await ipc.MoveEntry(
            new MoveEntryRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                CurrentVirtualCwd = "/",
                SourcePath = "/cloud/projects/report.txt",
                DestinationPath = "/cloud/projects/final.txt",
            },
            new TestServerCallContext());
        rename.Status.Code.Should().Be(ProtoErrorCode.Ok);

        // RMD 空でないディレクトリは失敗、DELE でファイル削除後に RMD 成功
        DeleteEntryResponse nonEmptyRmd = await ipc.DeleteEntry(
            new DeleteEntryRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                CurrentVirtualCwd = "/",
                TargetPath = "/cloud/projects",
                DirectoryOnly = true,
            },
            new TestServerCallContext());
        nonEmptyRmd.Status.Code.Should().Be(ProtoErrorCode.PathConflict);

        DeleteEntryResponse dele = await ipc.DeleteEntry(
            new DeleteEntryRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                CurrentVirtualCwd = "/",
                TargetPath = "/cloud/projects/final.txt",
                DirectoryOnly = false,
            },
            new TestServerCallContext());
        dele.Status.Code.Should().Be(ProtoErrorCode.Ok);

        DeleteEntryResponse rmd = await ipc.DeleteEntry(
            new DeleteEntryRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                CurrentVirtualCwd = "/",
                TargetPath = "/cloud/projects",
                DirectoryOnly = true,
            },
            new TestServerCallContext());
        rmd.Status.Code.Should().Be(ProtoErrorCode.Ok);

        // 後方互換：Local の /hello-local.txt も引き続き STAT できること
        GetEntryResponse localStat = await ipc.GetEntry(
            new GetEntryRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                CurrentVirtualCwd = "/",
                TargetPath = "/hello-local.txt",
            },
            new TestServerCallContext());
        localStat.Status.Code.Should().Be(ProtoErrorCode.Ok);
    }

    /// <summary>
    /// [UT_STOR_005_MockRemote_UploadVerifyHookAndStagingCleanup]
    /// STOR コミット時に <see cref="IFtpEventHook.OnUploadVerifyAsync"/> がローカル一時ファイル上で動作し、
    /// 検証拒否時は MockRemote へアップロードされず一時ファイルが削除され、許可時は保存後に一時ファイルが削除され、
    /// さらにリモート転送失敗時も一時ファイルが残存しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_STOR_005_MockRemote_UploadVerifyHookAndStagingCleanup()
    {
        Directory.CreateDirectory(_tempRoot);
        string stagingDir = Path.Combine(_tempRoot, "staging-upload");
        var factory = new InMemoryStorageProviderFactory();
        InMemoryBucketStore store = factory.GetOrCreateBucket("upload-bucket");
        var provider = (InMemoryStorageProvider)factory.Create(new StorageMountContext(
            Guid.NewGuid(),
            "/cloud",
            "MockRemote",
            """{"bucket":"upload-bucket","secretAccessKey":"k"}""",
            false,
            true,
            stagingDir));

        var verifyHook = new ConfigurableUploadVerifyHook();
        Guid userId = Guid.CreateVersion7();
        var vfsCtx = new FixedMountVfsContextProvider(
        [
            new MountContext(Guid.NewGuid(), new VirtualPath("/cloud"), false, true, provider, OwnerUserId: userId),
        ]);
        EngineIpcService ipc = CreateIpcWithProvider(vfsCtx, userId, verifyHook);
        string session = await AuthenticateAsync(ipc, "alice");

        // 1) OnUploadVerifyAsync 拒否 -> リモート未保存 & 一時ファイル残存ゼロ
        verifyHook.VerifyFunc = (ctx, _) =>
        {
            File.Exists(ctx.StagingFilePath).Should().BeTrue();
            return Task.FromResult(HookResult.Deny(550, "Infected payload blocked."));
        };

        CommitWriteResponse deniedCommit = await UploadTextAsync(ipc, session, "/cloud/malware.bin", "tx-up-deny", "EICAR-TEST");
        deniedCommit.Status.Code.Should().Be(ProtoErrorCode.AccessDenied);
        deniedCommit.Status.DebugMessage.Should().Contain("Infected payload blocked.");
        store.UploadCallCount.Should().Be(0);
        store.FileExists("malware.bin").Should().BeFalse();
        GetTempFiles(stagingDir).Should().BeEmpty();

        // 2) OnUploadVerifyAsync 許可 -> MockRemote へ保存 & 一時ファイル残存ゼロ
        byte[]? verifiedBytes = null;
        verifyHook.VerifyFunc = async (ctx, ct) =>
        {
            verifiedBytes = await File.ReadAllBytesAsync(ctx.StagingFilePath!, ct);
            return HookResult.Ok();
        };

        CommitWriteResponse okCommit = await UploadTextAsync(ipc, session, "/cloud/safe.txt", "tx-up-ok", "clean-content-123");
        okCommit.Status.Code.Should().Be(ProtoErrorCode.Ok);
        Encoding.UTF8.GetString(verifiedBytes!).Should().Be("clean-content-123");
        store.UploadCallCount.Should().Be(1);
        store.GetFileBytes("safe.txt").Should().BeEquivalentTo(Encoding.UTF8.GetBytes("clean-content-123"));
        GetTempFiles(stagingDir).Should().BeEmpty();

        // 3) リモートアップロード失敗 -> 適切なエラー返却 & 一時ファイル残存ゼロ
        store.SimulateUploadFailure = true;
        CommitWriteResponse failedRemoteCommit = await UploadTextAsync(ipc, session, "/cloud/fail-remote.txt", "tx-up-fail", "will-fail");
        failedRemoteCommit.Status.Code.Should().Be(ProtoErrorCode.InternalError);
        store.FileExists("fail-remote.txt").Should().BeFalse();
        GetTempFiles(stagingDir).Should().BeEmpty();
    }

    /// <summary>
    /// [UT_STOR_006_MockRemote_Download_StreamsContentAndCleansUpStagingTempFile]
    /// RETR ダウンロード時に MockRemote のファイル内容が正しくストリーミング取得され、CloseRead 後にステージング一時ファイルが残存しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_STOR_006_MockRemote_Download_StreamsContentAndCleansUpStagingTempFile()
    {
        Directory.CreateDirectory(_tempRoot);
        string stagingDir = Path.Combine(_tempRoot, "staging-download");
        var factory = new InMemoryStorageProviderFactory();
        InMemoryBucketStore store = factory.GetOrCreateBucket("dl-bucket");
        byte[] expectedPayload = Encoding.UTF8.GetBytes("remote-download-payload-" + new string('X', 2048));
        store.PutFile("docs/manual.txt", expectedPayload);

        var provider = (InMemoryStorageProvider)factory.Create(new StorageMountContext(
            Guid.NewGuid(),
            "/cloud",
            "MockRemote",
            """{"bucket":"dl-bucket","secretAccessKey":"k"}""",
            false,
            true,
            stagingDir));

        Guid userId = Guid.CreateVersion7();
        var vfsCtx = new FixedMountVfsContextProvider(
        [
            new MountContext(Guid.NewGuid(), new VirtualPath("/cloud"), false, true, provider, OwnerUserId: userId),
        ]);
        EngineIpcService ipc = CreateIpcWithProvider(vfsCtx, userId, hook: null);
        string session = await AuthenticateAsync(ipc, "alice");

        OpenReadResponse openRead = await ipc.OpenRead(
            new OpenReadRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                TransferId = "tx-dl-1",
                CurrentVirtualCwd = "/",
                TargetPath = "/cloud/docs/manual.txt",
                Offset = 0,
            },
            new TestServerCallContext());
        openRead.Status.Code.Should().Be(ProtoErrorCode.Ok);
        openRead.TotalSizeBytes.Should().Be(expectedPayload.Length);

        var streamWriter = new TestServerStreamWriter<ReadFileResponse>();
        await ipc.ReadFile(
            new ReadFileRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                ReadHandle = openRead.ReadHandle,
                ChunkSizeBytes = 65_536,
            },
            streamWriter,
            new TestServerCallContext());

        byte[] downloaded = streamWriter.Items
            .Where(r => !r.IsEof)
            .SelectMany(r => r.Data.ToByteArray())
            .ToArray();
        downloaded.Should().BeEquivalentTo(expectedPayload);

        CloseReadResponse closeRead = await ipc.CloseRead(
            new CloseReadRequest
            {
                EngineId = "eng-1",
                SessionToken = session,
                ReadHandle = openRead.ReadHandle,
                Completed = true,
                BytesSent = downloaded.Length,
            },
            new TestServerCallContext());
        closeRead.Status.Code.Should().Be(ProtoErrorCode.Ok);
        GetTempFiles(stagingDir).Should().BeEmpty();
    }

    /// <summary>
    /// [UT_STOR_007_MockRemote_EnforcesReadOnlyAndAclDeny]
    /// <c>IsReadOnly == true</c> および Explicit ACL <c>Deny</c> がリモートマウントに対してもプロバイダ呼び出し前に厳格に適用されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_STOR_007_MockRemote_EnforcesReadOnlyAndAclDeny()
    {
        Directory.CreateDirectory(_tempRoot);
        var factory = new InMemoryStorageProviderFactory();
        InMemoryBucketStore store = factory.GetOrCreateBucket("ro-bucket");
        store.PutFile("public.txt", "hello"u8.ToArray());
        store.PutFile("secret/key.txt", "confidential"u8.ToArray());

        var provider = (InMemoryStorageProvider)factory.Create(new StorageMountContext(
            Guid.NewGuid(),
            "/cloud",
            "MockRemote",
            """{"bucket":"ro-bucket","secretAccessKey":"k"}""",
            false,
            true,
            Path.Combine(_tempRoot, "staging-ro")));

        Guid userId = Guid.CreateVersion7();

        // 1) IsReadOnly == true のマウントでは書き込み・削除・リネーム・ディレクトリ作成がすべて拒否される
        var roCtx = new FixedMountVfsContextProvider(
        [
            new MountContext(Guid.NewGuid(), new VirtualPath("/cloud"), IsReadOnly: true, IsEnabled: true, provider, OwnerUserId: userId),
        ]);
        EngineIpcService roIpc = CreateIpcWithProvider(roCtx, userId, hook: null);
        string roSession = await AuthenticateAsync(roIpc, "alice");

        (await roIpc.CreateDirectory(new CreateDirectoryRequest
        {
            EngineId = "eng-1",
            SessionToken = roSession,
            CurrentVirtualCwd = "/",
            TargetPath = "/cloud/newdir",
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.AccessDenied);

        (await roIpc.OpenWrite(new OpenWriteRequest
        {
            EngineId = "eng-1",
            SessionToken = roSession,
            TransferId = "tx-ro-up",
            CurrentVirtualCwd = "/",
            TargetPath = "/cloud/write.txt",
            Mode = ProtoWriteMode.Overwrite,
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.AccessDenied);

        (await roIpc.DeleteEntry(new DeleteEntryRequest
        {
            EngineId = "eng-1",
            SessionToken = roSession,
            CurrentVirtualCwd = "/",
            TargetPath = "/cloud/public.txt",
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.AccessDenied);

        (await roIpc.MoveEntry(new MoveEntryRequest
        {
            EngineId = "eng-1",
            SessionToken = roSession,
            CurrentVirtualCwd = "/",
            SourcePath = "/cloud/public.txt",
            DestinationPath = "/cloud/moved.txt",
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.AccessDenied);

        store.UploadCallCount.Should().Be(0);
        store.FileExists("public.txt").Should().BeTrue();

        // 読み取りは成功すること
        (await roIpc.GetEntry(new GetEntryRequest
        {
            EngineId = "eng-1",
            SessionToken = roSession,
            CurrentVirtualCwd = "/",
            TargetPath = "/cloud/public.txt",
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.Ok);

        // 2) 書き込み可能マウントでも Explicit ACL Deny (/cloud/secret) が設定されたパスでは読取・書込・削除すべて拒否される
        var aclCtx = new FixedMountVfsContextProvider(
            [
                new MountContext(Guid.NewGuid(), new VirtualPath("/cloud"), IsReadOnly: false, IsEnabled: true, provider, OwnerUserId: userId),
            ],
            [
                new AclEntryRule("/cloud/secret", AclPrincipalType.User, userId, AclEffect.Deny, VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.Delete | VfsPermission.Rename | VfsPermission.CreateDir, InheritToChildren: true),
            ]);
        EngineIpcService aclIpc = CreateIpcWithProvider(aclCtx, userId, hook: null);
        string aclSession = await AuthenticateAsync(aclIpc, "alice");

        (await aclIpc.OpenRead(new OpenReadRequest
        {
            EngineId = "eng-1",
            SessionToken = aclSession,
            TransferId = "tx-acl-read",
            CurrentVirtualCwd = "/",
            TargetPath = "/cloud/secret/key.txt",
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.AccessDenied);

        (await aclIpc.OpenWrite(new OpenWriteRequest
        {
            EngineId = "eng-1",
            SessionToken = aclSession,
            TransferId = "tx-acl-write",
            CurrentVirtualCwd = "/",
            TargetPath = "/cloud/secret/new.txt",
            Mode = ProtoWriteMode.Overwrite,
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.AccessDenied);

        (await aclIpc.DeleteEntry(new DeleteEntryRequest
        {
            EngineId = "eng-1",
            SessionToken = aclSession,
            CurrentVirtualCwd = "/",
            TargetPath = "/cloud/secret/key.txt",
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.AccessDenied);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort temp cleanup
        }
    }

    private static string[] GetTempFiles(string stagingDir) =>
        Directory.Exists(stagingDir)
            ? Directory.GetFiles(stagingDir, "*", SearchOption.AllDirectories)
            : Array.Empty<string>();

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

    private static EngineIpcService CreateIpcWithProvider(
        IVfsContextProvider vfsContext,
        Guid userId,
        IFtpEventHook? hook)
    {
        var sessionManager = new InMemorySessionManager(new StubAuthenticator(userId));
        FtpEventHookDispatcher? dispatcher = hook is not null
            ? new FtpEventHookDispatcher([hook], NullLogger<FtpEventHookDispatcher>.Instance)
            : null;

        return new EngineIpcService(
            sessionManager,
            vfsContext,
            new VfsPathNormalizer(),
            new AclEvaluator(),
            new VfsService(),
            new QuotaCalculator(),
            new HandleTable(),
            new EngineEventHub(),
            NullLogger<EngineIpcService>.Instance,
            hookDispatcher: dispatcher);
    }

    private static async Task<string> AuthenticateAsync(EngineIpcService ipc, string username)
    {
        AuthenticateResponse authResp = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = username,
                Password = "secret",
                ClientIp = "127.0.0.1",
                ClientPort = 51000,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());
        authResp.Status.Code.Should().Be(ProtoErrorCode.Ok);
        return authResp.SessionToken;
    }

    private static async Task<CommitWriteResponse> UploadTextAsync(
        EngineIpcService ipc,
        string sessionToken,
        string targetPath,
        string transferId,
        string text)
    {
        OpenWriteResponse openRes = await ipc.OpenWrite(
            new OpenWriteRequest
            {
                EngineId = "eng-1",
                SessionToken = sessionToken,
                TransferId = transferId,
                CurrentVirtualCwd = "/",
                TargetPath = targetPath,
                Mode = ProtoWriteMode.Overwrite,
                ResumeOffset = 0,
            },
            new TestServerCallContext());
        openRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        WriteFileResponse writeRes = await ipc.WriteFile(
            new SingleChunkStreamReader(new WriteFileRequest
            {
                EngineId = "eng-1",
                SessionToken = sessionToken,
                WriteHandle = openRes.WriteHandle,
                Offset = 0,
                Data = ByteString.CopyFromUtf8(text),
            }),
            new TestServerCallContext());
        writeRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        return await ipc.CommitWrite(
            new CommitWriteRequest
            {
                EngineId = "eng-1",
                SessionToken = sessionToken,
                WriteHandle = openRes.WriteHandle,
                IdempotencyKey = $"idem-{transferId}",
            },
            new TestServerCallContext());
    }

    private sealed class TestManagementHost : IAsyncDisposable
    {
        private readonly SqliteConnection _sqlite;
        private readonly WebApplication _app;

        private TestManagementHost(
            SqliteConnection sqlite,
            WebApplication app,
            HttpClient client,
            string auditorToken,
            string operatorToken,
            string superToken)
        {
            _sqlite = sqlite;
            _app = app;
            Client = client;
            AuditorToken = auditorToken;
            OperatorToken = operatorToken;
            SuperToken = superToken;
        }

        public HttpClient Client { get; }
        public string AuditorToken { get; }
        public string OperatorToken { get; }
        public string SuperToken { get; }
        public IServiceProvider Services => _app.Services;

        public static async Task<TestManagementHost> CreateAsync(params IStorageProviderFactory[] extraFactories)
        {
            var sqlite = new SqliteConnection("Data Source=:memory:");
            await sqlite.OpenAsync();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-tests");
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
            string auditorToken = sessions.CreateSession(Guid.CreateVersion7(), "aud1", "Auditor").Token;
            string operatorToken = sessions.CreateSession(Guid.CreateVersion7(), "op1", "Operator").Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;

            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            return new TestManagementHost(sqlite, app, client, auditorToken, operatorToken, superToken);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync();
            await _sqlite.DisposeAsync();
        }
    }

    /// <summary>
    /// テスト専用のインメモリ・モックリモートストレージファクトリ（<c>MockRemote</c>）。
    /// </summary>
    private sealed class InMemoryStorageProviderFactory : IStorageProviderFactory
    {
        private readonly ConcurrentDictionary<string, InMemoryBucketStore> _buckets = new(StringComparer.OrdinalIgnoreCase);

        public string ProviderType => "MockRemote";
        public string DisplayName => "モックリモートストレージ";
        public string Description => "Step 4-1 テスト専用のインメモリリモートプロバイダ";
        public bool SupportsMultiplePaths => false;

        public InMemoryBucketStore GetOrCreateBucket(string bucket) =>
            _buckets.GetOrAdd(bucket, _ => new InMemoryBucketStore());

        public StorageConfigValidationResult ValidateConfig(string rootPathOrConfig)
        {
            if (string.IsNullOrWhiteSpace(rootPathOrConfig))
            {
                return StorageConfigValidationResult.Failure("構成 JSON が空です。");
            }

            try
            {
                using JsonDocument doc = JsonDocument.Parse(rootPathOrConfig);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return StorageConfigValidationResult.Failure("構成 JSON はオブジェクト形式で指定してください。");
                }

                if (!doc.RootElement.TryGetProperty("bucket", out JsonElement bucketEl) ||
                    bucketEl.ValueKind != JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(bucketEl.GetString()))
                {
                    return StorageConfigValidationResult.Failure("bucket 名を指定してください。");
                }

                return StorageConfigValidationResult.Success();
            }
            catch (JsonException ex)
            {
                return StorageConfigValidationResult.Failure($"構成 JSON の解析に失敗しました: {ex.Message}");
            }
        }

        public IStorageProvider Create(StorageMountContext mountContext)
        {
            using JsonDocument doc = JsonDocument.Parse(mountContext.RootPathOrConfig);
            string bucket = doc.RootElement.GetProperty("bucket").GetString()!;
            bool simulateConnFailure = doc.RootElement.TryGetProperty("simulateConnectionFailure", out JsonElement failEl)
                && failEl.ValueKind == JsonValueKind.True;

            InMemoryBucketStore store = GetOrCreateBucket(bucket);
            return new InMemoryStorageProvider(
                bucket,
                store,
                mountContext.StagingDirectory,
                simulateConnFailure);
        }

        public string MaskConfigForDisplay(string rootPathOrConfig)
        {
            if (string.IsNullOrWhiteSpace(rootPathOrConfig))
            {
                return string.Empty;
            }

            try
            {
                JsonNode? node = JsonNode.Parse(rootPathOrConfig);
                if (node is JsonObject obj)
                {
                    string[] secretKeys = obj
                        .Where(kv => kv.Key.Contains("secret", StringComparison.OrdinalIgnoreCase)
                            || kv.Key.Contains("password", StringComparison.OrdinalIgnoreCase)
                            || kv.Key.Contains("token", StringComparison.OrdinalIgnoreCase))
                        .Select(kv => kv.Key)
                        .ToArray();

                    foreach (string key in secretKeys)
                    {
                        if (obj[key] is JsonValue val &&
                            val.TryGetValue<string>(out string? s) &&
                            !string.IsNullOrWhiteSpace(s))
                        {
                            obj[key] = "********";
                        }
                    }

                    return obj.ToJsonString();
                }
            }
            catch
            {
                // Keep original text if not JSON
            }

            return rootPathOrConfig;
        }
    }

    private sealed class InMemoryBucketStore
    {
        private readonly ConcurrentDictionary<string, (byte[] Data, DateTimeOffset ModifiedAtUtc)> _files = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, DateTimeOffset> _dirs = new(StringComparer.Ordinal);
        private int _uploadCallCount;

        public bool SimulateUploadFailure { get; set; }
        public int UploadCallCount => Volatile.Read(ref _uploadCallCount);

        public void IncrementUploadCalls() => Interlocked.Increment(ref _uploadCallCount);

        public void PutFile(string relativePath, byte[] data)
        {
            string normalized = relativePath.Replace('\\', '/').Trim('/');
            _files[normalized] = (data, DateTimeOffset.UtcNow);
            EnsureParentDirectories(normalized);
        }

        public bool FileExists(string relativePath) =>
            _files.ContainsKey(relativePath.Replace('\\', '/').Trim('/'));

        public byte[] GetFileBytes(string relativePath) =>
            _files[relativePath.Replace('\\', '/').Trim('/')].Data;

        public bool TryGetFile(string normalizedPath, out (byte[] Data, DateTimeOffset ModifiedAtUtc) value) =>
            _files.TryGetValue(normalizedPath, out value);

        public bool TryGetDir(string normalizedPath, out DateTimeOffset createdAt) =>
            _dirs.TryGetValue(normalizedPath, out createdAt);

        public void CreateDirectory(string normalizedPath)
        {
            _dirs.TryAdd(normalizedPath, DateTimeOffset.UtcNow);
            EnsureParentDirectories(normalizedPath);
        }

        public bool RemoveFile(string normalizedPath) => _files.TryRemove(normalizedPath, out _);

        public bool HasAnyChildren(string normalizedDir)
        {
            string prefix = string.IsNullOrEmpty(normalizedDir) ? string.Empty : normalizedDir + "/";
            return _files.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal))
                || _dirs.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal));
        }

        public bool RemoveDirectory(string normalizedDir) => _dirs.TryRemove(normalizedDir, out _);

        public IReadOnlyList<StorageEntryInfo> ListChildren(string normalizedDir)
        {
            string prefix = string.IsNullOrEmpty(normalizedDir) ? string.Empty : normalizedDir + "/";
            var seen = new Dictionary<string, StorageEntryInfo>(StringComparer.Ordinal);

            foreach ((string path, DateTimeOffset ts) in _dirs)
            {
                if (!path.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                string rest = path[prefix.Length..];
                if (string.IsNullOrEmpty(rest) || rest.Contains('/'))
                {
                    continue;
                }

                seen[rest] = new StorageEntryInfo(rest, path, true, 0, ts);
            }

            foreach ((string path, (byte[] Data, DateTimeOffset ModifiedAtUtc) info) in _files)
            {
                if (!path.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                string rest = path[prefix.Length..];
                int slash = rest.IndexOf('/');
                if (slash >= 0)
                {
                    string childDir = rest[..slash];
                    string childRel = string.IsNullOrEmpty(prefix) ? childDir : string.Concat(prefix, childDir);
                    seen.TryAdd(childDir, new StorageEntryInfo(childDir, childRel, true, 0, info.ModifiedAtUtc));
                }
                else if (!string.IsNullOrEmpty(rest))
                {
                    seen[rest] = new StorageEntryInfo(rest, path, false, info.Data.Length, info.ModifiedAtUtc);
                }
            }

            return seen.Values.OrderBy(e => e.Name, StringComparer.Ordinal).ToArray();
        }

        private void EnsureParentDirectories(string normalizedPath)
        {
            int idx = normalizedPath.IndexOf('/');
            while (idx > 0)
            {
                string dir = normalizedPath[..idx];
                _dirs.TryAdd(dir, DateTimeOffset.UtcNow);
                idx = normalizedPath.IndexOf('/', idx + 1);
            }
        }
    }

    private sealed class InMemoryStorageProvider : RemoteStorageProviderBase
    {
        private readonly string _bucket;
        private readonly InMemoryBucketStore _store;
        private readonly bool _simulateConnectionFailure;

        public InMemoryStorageProvider(
            string bucket,
            InMemoryBucketStore store,
            string? stagingDirectory,
            bool simulateConnectionFailure)
            : base(stagingDirectory)
        {
            _bucket = bucket;
            _store = store;
            _simulateConnectionFailure = simulateConnectionFailure;
        }

        public override string ProviderName => "MockRemote";

        public override StorageCapabilities Capabilities { get; } = new(
            SupportsAtomicRename: true,
            SupportsAppend: true,
            SupportsRandomWriteResume: true,
            SupportsPosixPermissions: false,
            SupportsDirectLocalPath: false,
            SupportsDirectoryCreation: true,
            SupportsRename: true,
            IsReadOnly: false);

        public override Task<VfsResult<StorageEntryInfo>> GetEntryAsync(string relativePath, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryNormalizeValidRelativePath(relativePath, allowRoot: true, out string normalized))
            {
                return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.PathInvalid, "Invalid path."));
            }

            if (string.IsNullOrEmpty(normalized))
            {
                return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                    new StorageEntryInfo(string.Empty, string.Empty, true, 0, DateTimeOffset.UtcNow)));
            }

            if (_store.TryGetFile(normalized, out var file))
            {
                string name = normalized.Contains('/') ? normalized[(normalized.LastIndexOf('/') + 1)..] : normalized;
                return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                    new StorageEntryInfo(name, normalized, false, file.Data.Length, file.ModifiedAtUtc)));
            }

            if (_store.TryGetDir(normalized, out DateTimeOffset dirTs))
            {
                string name = normalized.Contains('/') ? normalized[(normalized.LastIndexOf('/') + 1)..] : normalized;
                return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                    new StorageEntryInfo(name, normalized, true, 0, dirTs)));
            }

            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.PathNotFound, "Entry not found."));
        }

        public override async IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(
            string relativePath,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            if (!TryNormalizeValidRelativePath(relativePath, allowRoot: true, out string normalized))
            {
                yield break;
            }

            foreach (StorageEntryInfo entry in _store.ListChildren(normalized))
            {
                ct.ThrowIfCancellationRequested();
                yield return entry;
            }
        }

        public override Task<VfsResult<StorageEntryInfo>> CreateDirectoryAsync(string relativePath, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normalized))
            {
                return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.PathInvalid, "Invalid directory path."));
            }

            if (_store.TryGetFile(normalized, out _))
            {
                return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.PathConflict, "A file exists at target path."));
            }

            _store.CreateDirectory(normalized);
            string name = normalized.Contains('/') ? normalized[(normalized.LastIndexOf('/') + 1)..] : normalized;
            return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(name, normalized, true, 0, DateTimeOffset.UtcNow)));
        }

        protected override Task<VfsResult> DeleteRemoteEntryAsync(string relativePath, bool directoryOnly, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normalized))
            {
                return Task.FromResult(VfsResult.Failure(CoreErrorCode.PathInvalid, "Invalid path."));
            }

            if (!directoryOnly && _store.RemoveFile(normalized))
            {
                return Task.FromResult(VfsResult.Success());
            }

            if (_store.TryGetDir(normalized, out _))
            {
                if (_store.HasAnyChildren(normalized))
                {
                    return Task.FromResult(VfsResult.Failure(CoreErrorCode.PathConflict, "Directory is not empty."));
                }

                _store.RemoveDirectory(normalized);
                return Task.FromResult(VfsResult.Success());
            }

            if (directoryOnly && _store.TryGetFile(normalized, out _))
            {
                return Task.FromResult(VfsResult.Failure(CoreErrorCode.PathConflict, "Target is a file."));
            }

            return Task.FromResult(VfsResult.Failure(CoreErrorCode.PathNotFound, "Entry not found."));
        }

        public override Task<VfsResult<StorageEntryInfo>> MoveEntryAsync(
            string sourceRelativePath,
            string destinationRelativePath,
            CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            if (!TryNormalizeValidRelativePath(sourceRelativePath, allowRoot: false, out string src) ||
                !TryNormalizeValidRelativePath(destinationRelativePath, allowRoot: false, out string dst))
            {
                return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.PathInvalid, "Invalid path."));
            }

            if (_store.TryGetFile(dst, out _) || _store.TryGetDir(dst, out _))
            {
                return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.PathConflict, "Destination already exists."));
            }

            if (_store.TryGetFile(src, out var file))
            {
                _store.PutFile(dst, file.Data);
                _store.RemoveFile(src);
                string dstName = dst.Contains('/') ? dst[(dst.LastIndexOf('/') + 1)..] : dst;
                return Task.FromResult(VfsResult<StorageEntryInfo>.Success(
                    new StorageEntryInfo(dstName, dst, false, file.Data.Length, DateTimeOffset.UtcNow)));
            }

            return Task.FromResult(VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.PathNotFound, "Source entry not found."));
        }

        public override async Task<VfsResult> DownloadToFileAsync(
            string relativePath,
            string destinationLocalPath,
            CancellationToken ct = default)
        {
            if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normalized) ||
                !_store.TryGetFile(normalized, out var file))
            {
                return VfsResult.Failure(CoreErrorCode.PathNotFound, "Remote file not found.");
            }

            string? dir = Path.GetDirectoryName(destinationLocalPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllBytesAsync(destinationLocalPath, file.Data, ct);
            return VfsResult.Success();
        }

        public override async Task<VfsResult<StorageEntryInfo>> UploadFromFileAsync(
            string relativePath,
            string sourceLocalPath,
            CancellationToken ct = default)
        {
            if (!TryNormalizeValidRelativePath(relativePath, allowRoot: false, out string normalized))
            {
                return VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.PathInvalid, "Invalid path.");
            }

            if (_store.SimulateUploadFailure)
            {
                return VfsResult<StorageEntryInfo>.Failure(CoreErrorCode.InternalError, "Simulated remote upload failure.");
            }

            byte[] bytes = await File.ReadAllBytesAsync(sourceLocalPath, ct);
            _store.IncrementUploadCalls();
            _store.PutFile(normalized, bytes);

            string name = normalized.Contains('/') ? normalized[(normalized.LastIndexOf('/') + 1)..] : normalized;
            return VfsResult<StorageEntryInfo>.Success(
                new StorageEntryInfo(name, normalized, false, bytes.Length, DateTimeOffset.UtcNow));
        }

        public override Task<StorageConnectionTestResult> TestConnectionAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(_simulateConnectionFailure
                ? StorageConnectionTestResult.Fail($"接続テストに失敗しました(MockRemote バケット: {_bucket})。")
                : StorageConnectionTestResult.Ok($"接続テストに成功しました(MockRemote バケット: {_bucket})。"));
        }
    }

    private sealed class ConfigurableUploadVerifyHook : IFtpEventHook
    {
        public string HookId => "test.mockremote.uploadverify";
        public HookFailurePolicy FailurePolicy => HookFailurePolicy.FailClose;
        public Func<FtpUploadVerifyContext, CancellationToken, Task<HookResult>>? VerifyFunc { get; set; }

        public Task<HookResult> OnUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct) =>
            VerifyFunc is not null ? VerifyFunc(ctx, ct) : Task.FromResult(HookResult.Ok());
    }

    private sealed class FixedMountVfsContextProvider(
        IReadOnlyList<MountContext> mounts,
        IReadOnlyList<AclEntryRule>? acls = null) : IVfsContextProvider
    {
        public Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default)
            => Task.FromResult(mounts);

        public Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AclEntryRule>>(acls ?? []);

        public Task<QuotaDefinition?> GetEffectiveQuotaAsync(Guid userId, IReadOnlyList<Guid> groupIds, Guid mountId, CancellationToken ct = default)
            => Task.FromResult<QuotaDefinition?>(null);
    }

    private sealed class StubAuthenticator(Guid userId) : IUserAuthenticator
    {
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
            Task.FromResult(VfsResult<AuthenticatedUser>.Success(
                new AuthenticatedUser(userId, username, new VirtualPath("/"), 0, [])));
    }

    private sealed class SingleChunkStreamReader : IAsyncStreamReader<WriteFileRequest>
    {
        private readonly WriteFileRequest _item;
        private bool _moved;

        public SingleChunkStreamReader(WriteFileRequest item)
        {
            _item = item;
            Current = item;
        }

        public WriteFileRequest Current { get; private set; }

        public Task<bool> MoveNext(CancellationToken cancellationToken)
        {
            if (_moved)
            {
                return Task.FromResult(false);
            }

            _moved = true;
            Current = _item;
            return Task.FromResult(true);
        }
    }

    private sealed class TestServerStreamWriter<T> : IServerStreamWriter<T>
    {
        public List<T> Items { get; } = [];
        public WriteOptions? WriteOptions { get; set; }

        public Task WriteAsync(T message)
        {
            Items.Add(message);
            return Task.CompletedTask;
        }

        public Task WriteAsync(T message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Items.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class TestServerCallContext : ServerCallContext
    {
        protected override string MethodCore => "Test";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "127.0.0.1";
        protected override DateTime DeadlineCore => DateTime.UtcNow.AddMinutes(5);
        protected override Metadata RequestHeadersCore { get; } = [];
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore { get; } = [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore { get; } = new(null, []);
        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options)
            => throw new NotSupportedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}

