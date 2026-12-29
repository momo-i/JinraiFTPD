// ============================================================================
// ファイル名 : S3StorageModuleTests.cs
// 機能概要   : AWS SigV4 署名・S3 構成検証/マスク・モック S3 サーバー結合（全操作/マルチパート/VFS・IPC モジュール着脱）テスト
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-20
// ============================================================================

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Engine.Ipc.Hooks;
using JinraiFTPD.Host;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Module.Storage.S3;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Vfs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using CoreErrorCode = JinraiFTPD.Core.ErrorCode;
using ProtoErrorCode = JinraiFTPD.Contracts.Ipc.V1.ErrorCode;
using ProtoWriteMode = JinraiFTPD.Contracts.Ipc.V1.WriteMode;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [S3StorageModuleTests] <see cref="AwsSigV4Signer"/>、<see cref="S3StorageProvider"/>、
/// <see cref="S3StorageProviderFactory"/>、および <see cref="S3StorageModule"/> の総合単体・結合テストです。
/// </summary>
public sealed class S3StorageModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_s3_test_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_S3_001_AwsSigV4Signer_DeterministicVectorAndSpecialChars]
    /// 固定日時・シークレット・日本語/空白/記号を含むパス・複数クエリパラメータに対して RFC 3986 エンコードと
    /// AWS SigV4 署名が決定的に計算され、ストリーム SHA-256 計算とも一致することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_S3_001_AwsSigV4Signer_DeterministicVectorAndSpecialChars()
    {
        string rawKey = "folder name/日本語+テスト #1~_-.txt";
        string encodedPath = AwsSigV4Signer.BuildCanonicalUri("/my-bucket/" + rawKey);
        encodedPath.Should().Be("/my-bucket/folder%20name/%E6%97%A5%E6%9C%AC%E8%AA%9E%2B%E3%83%86%E3%82%B9%E3%83%88%20%231~_-.txt");

        string canonicalQuery = AwsSigV4Signer.BuildCanonicalQueryString(
        [
            new("prefix", "a b/"),
            new("list-type", "2"),
            new("delimiter", "/"),
            new("uploads", string.Empty),
        ]);
        canonicalQuery.Should().Be("delimiter=%2F&list-type=2&prefix=a%20b%2F&uploads=");

        var fixedUtc = new DateTimeOffset(2026, 12, 18, 1, 2, 3, TimeSpan.Zero);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["x-amz-date"] = "20261218T010203Z",
            ["Host"] = "127.0.0.1:9000",
            ["x-amz-content-sha256"] = AwsSigV4Signer.EmptyPayloadHash,
        };

        SigV4SignatureResult sig1 = AwsSigV4Signer.Sign(
            "GET",
            encodedPath,
            canonicalQuery,
            headers,
            AwsSigV4Signer.EmptyPayloadHash,
            "TESTKEY123",
            "SECRETKEY456",
            "ap-northeast-1",
            fixedUtc);

        SigV4SignatureResult sig2 = AwsSigV4Signer.Sign(
            "GET",
            encodedPath,
            canonicalQuery,
            headers,
            AwsSigV4Signer.EmptyPayloadHash,
            "TESTKEY123",
            "SECRETKEY456",
            "ap-northeast-1",
            fixedUtc);

        sig1.Should().Be(sig2);
        sig1.SignedHeaders.Should().Be("host;x-amz-content-sha256;x-amz-date");
        sig1.CredentialScope.Should().Be("20261218/ap-northeast-1/s3/aws4_request");

        // 独立計算によるクロスチェック
        string expectedCanonical = string.Join(
            "\n",
            "GET",
            encodedPath,
            canonicalQuery,
            $"host:127.0.0.1:9000\nx-amz-content-sha256:{AwsSigV4Signer.EmptyPayloadHash}\nx-amz-date:20261218T010203Z\n",
            "host;x-amz-content-sha256;x-amz-date",
            AwsSigV4Signer.EmptyPayloadHash);
        sig1.CanonicalRequest.Should().Be(expectedCanonical);

        byte[] kDate = HMACSHA256.HashData("AWS4SECRETKEY456"u8.ToArray(), "20261218"u8.ToArray());
        byte[] kRegion = HMACSHA256.HashData(kDate, "ap-northeast-1"u8.ToArray());
        byte[] kService = HMACSHA256.HashData(kRegion, "s3"u8.ToArray());
        byte[] kSigning = HMACSHA256.HashData(kService, "aws4_request"u8.ToArray());
        string expectedSigHex = Convert.ToHexStringLower(HMACSHA256.HashData(kSigning, Encoding.UTF8.GetBytes(sig1.StringToSign)));

        sig1.Signature.Should().Be(expectedSigHex);
        sig1.AuthorizationHeader.Should().Be(
            $"AWS4-HMAC-SHA256 Credential=TESTKEY123/20261218/ap-northeast-1/s3/aws4_request, SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature={expectedSigHex}");

        // 大容量マルチチャンクストリームの SHA-256 計算一致
        byte[] streamBytes = new byte[300_000];
        Random.Shared.NextBytes(streamBytes);
        await using var ms = new MemoryStream(streamBytes);
        string streamHash = await AwsSigV4Signer.ComputeSha256HexAsync(ms);
        streamHash.Should().Be(AwsSigV4Signer.ComputeSha256Hex(streamBytes));
    }

    /// <summary>
    /// [UT_S3_002_ConfigValidationMaskingAndDefaultsInheritance]
    /// <see cref="S3StorageProviderFactory.ValidateConfig"/> / <see cref="S3StorageProviderFactory.MaskConfigForDisplay"/> /
    /// <see cref="S3StorageModule.ValidateSettings"/> およびモジュール既定値の継承・上書きを検証します。
    /// </summary>
    [Fact]
    public void UT_S3_002_ConfigValidationMaskingAndDefaultsInheritance()
    {
        var defaults = new S3ModuleOptions
        {
            DefaultEndpoint = "https://s3.ap-northeast-1.amazonaws.com",
            DefaultRegion = "ap-northeast-1",
            DefaultAccessKeyId = "DEFKEY",
            DefaultSecretAccessKey = "DEFSECRET",
            DefaultForcePathStyle = true,
        };
        using var factory = new S3StorageProviderFactory(defaults);

        // 正常 JSON（既定値を継承）
        factory.ValidateConfig("""{"bucket":"my-corp-bucket","prefix":"/tenant-a/"}""").IsValid.Should().BeTrue();

        // バケット未指定 / 不正スキーム / userinfo / パストラバーサル / 片側キーは拒否
        factory.ValidateConfig("""{"bucket":""}""").IsValid.Should().BeFalse();
        factory.ValidateConfig("""{"bucket":"my-bucket","endpoint":"ftp://s3.example.com"}""").IsValid.Should().BeFalse();
        factory.ValidateConfig("""{"bucket":"my-bucket","endpoint":"https://user:pass@s3.example.com"}""").IsValid.Should().BeFalse();
        factory.ValidateConfig("""{"bucket":"my-bucket","prefix":"a/../escape"}""").IsValid.Should().BeFalse();

        var noCredDefaults = new S3ModuleOptions { DefaultEndpoint = "http://127.0.0.1:9000" };
        using var noCredFactory = new S3StorageProviderFactory(noCredDefaults);
        noCredFactory.ValidateConfig("""{"bucket":"my-bucket","accessKeyId":"only-key"}""").IsValid.Should().BeFalse();

        // MaskConfigForDisplay: SecretAccessKey / SessionToken を隠し、不正 JSON でもシークレット漏洩しない
        string masked = factory.MaskConfigForDisplay(
            """{"bucket":"b1","accessKeyId":"AKIA123","secretAccessKey":"TOPSECRET999","sessionToken":"TOK777"}""");
        masked.Should().NotContain("TOPSECRET999");
        masked.Should().NotContain("TOK777");
        masked.Should().Contain("********");
        masked.Should().Contain("AKIA123");

        string maskedMalformed = factory.MaskConfigForDisplay("{\"bucket\":\"b1\",\"secretAccessKey\":\"LEAKME\"");
        maskedMalformed.Should().NotContain("LEAKME");

        // ValidateSettings 検証
        var module = new S3StorageModule();
        IConfiguration validModuleCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DefaultEndpoint"] = "http://127.0.0.1:9000",
                ["DefaultRegion"] = "us-east-1",
                ["TimeoutSeconds"] = "30",
                ["MultipartThresholdBytes"] = "16777216",
                ["MultipartPartSizeBytes"] = "5242880",
                ["MaxRenameObjects"] = "1000",
            })
            .Build();
        module.ValidateSettings(validModuleCfg, enabled: true).Should().BeEmpty();

        IConfiguration invalidModuleCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DefaultEndpoint"] = "ftp://invalid",
                ["TimeoutSeconds"] = "2",
                ["MultipartPartSizeBytes"] = "1024",
            })
            .Build();
        IReadOnlyList<string> moduleErrors = module.ValidateSettings(invalidModuleCfg, enabled: true);
        moduleErrors.Should().Contain(e => e.Contains("http"));
        moduleErrors.Should().Contain(e => e.Contains("TimeoutSeconds"));
        moduleErrors.Should().Contain(e => e.Contains("MultipartPartSizeBytes"));
    }

    /// <summary>
    /// [UT_S3_003_MockS3_FullCrudPaginationAndImplicitDirectories]
    /// インプロセス Kestrel モック S3 サーバーに対して毎リクエストの SigV4 認証検証を行い、
    /// Path-Style・Prefix 付きマウントでの全操作（TestConnection / MKD / PUT / LIST ページ分割 /
    /// STAT 明示＆暗黙ディレクトリ / GET / RNFR-RNTO ファイル＆ディレクトリ＆上限拒否 / DELE / RMD）を検証します。
    /// </summary>
    [Fact]
    public async Task UT_S3_003_MockS3_FullCrudPaginationAndImplicitDirectories()
    {
        Directory.CreateDirectory(_tempRoot);
        await using MockS3Server mockS3 = await MockS3Server.StartAsync("S3KEY01", "S3SECRET01", "us-east-1");
        mockS3.ForcedMaxKeys = 2; // ListObjectsV2 ページ分割を強制発生させる

        var moduleOpts = new S3ModuleOptions
        {
            DefaultEndpoint = mockS3.BaseUrl,
            DefaultRegion = "us-east-1",
            DefaultAccessKeyId = "S3KEY01",
            DefaultSecretAccessKey = "S3SECRET01",
            DefaultForcePathStyle = true,
            MaxRenameObjects = 2,
        };
        using var factory = new S3StorageProviderFactory(moduleOpts);
        string stagingDir = Path.Combine(_tempRoot, "s3-crud-staging");
        IStorageProvider provider = factory.Create(new StorageMountContext(
            Guid.NewGuid(),
            "/s3",
            "S3",
            """{"bucket":"corp-bucket","prefix":"tenant/root"}""",
            false,
            true,
            stagingDir));

        // 1) TestConnection 成功 ＆ 誤秘密鍵での失敗（秘密鍵非露出）
        StorageConnectionTestResult connOk = await provider.TestConnectionAsync();
        connOk.Success.Should().BeTrue();
        connOk.Message.Should().Contain("corp-bucket");

        IStorageProvider badSecretProvider = factory.Create(new StorageMountContext(
            Guid.NewGuid(),
            "/s3bad",
            "S3",
            """{"bucket":"corp-bucket","secretAccessKey":"WRONG-SECRET-KEY"}""",
            false,
            true,
            stagingDir));
        StorageConnectionTestResult connFail = await badSecretProvider.TestConnectionAsync();
        connFail.Success.Should().BeFalse();
        connFail.Message.Should().NotContain("WRONG-SECRET-KEY");
        connFail.Message.Should().Contain("SignatureDoesNotMatch");

        // 2) CreateDirectory & UploadFromFile（日本語/スペース/記号付き + ページ分割確認用 3 ファイル）
        (await provider.CreateDirectoryAsync("empty-dir")).IsSuccess.Should().BeTrue();

        string localSrc = Path.Combine(_tempRoot, "upload-src.txt");
        byte[] payload = Encoding.UTF8.GetBytes("S3 CRUD payload 日本語コンテンツ!");
        await File.WriteAllBytesAsync(localSrc, payload);

        (await provider.UploadFromFileAsync("docs/レポート #1.txt", localSrc)).IsSuccess.Should().BeTrue();
        (await provider.UploadFromFileAsync("docs/item-2.txt", localSrc)).IsSuccess.Should().BeTrue();
        (await provider.UploadFromFileAsync("docs/item-3.txt", localSrc)).IsSuccess.Should().BeTrue();

        // 3) ListDirectory（delimiter=/ + continuation-token 全ページ回収）
        var rootItems = new List<StorageEntryInfo>();
        await foreach (StorageEntryInfo item in provider.ListDirectoryAsync(string.Empty))
        {
            rootItems.Add(item);
        }

        rootItems.Select(x => (x.Name, x.IsDirectory)).Should().BeEquivalentTo(
        [
            ("empty-dir", true),
            ("docs", true),
        ]);

        var docItems = new List<StorageEntryInfo>();
        await foreach (StorageEntryInfo item in provider.ListDirectoryAsync("docs"))
        {
            docItems.Add(item);
        }

        docItems.Select(x => x.Name).Should().BeEquivalentTo(["レポート #1.txt", "item-2.txt", "item-3.txt"]);

        // 4) GetMetadataAsync（ルート / ファイル / 明示マーカーディレクトリ / 暗黙プレフィックス）
        (await provider.GetMetadataAsync(string.Empty))!.IsDirectory.Should().BeTrue();
        StorageEntryInfo? fileMeta = await provider.GetMetadataAsync("docs/レポート #1.txt");
        fileMeta.Should().NotBeNull();
        fileMeta!.IsDirectory.Should().BeFalse();
        fileMeta.SizeBytes.Should().Be(payload.Length);
        (await provider.GetMetadataAsync("empty-dir"))!.IsDirectory.Should().BeTrue();

        mockS3.PutObjectDirect("corp-bucket", "tenant/root/implicit/nested/data.bin", "abc"u8.ToArray());
        (await provider.GetMetadataAsync("implicit"))!.IsDirectory.Should().BeTrue();
        (await provider.GetMetadataAsync("implicit/nested"))!.IsDirectory.Should().BeTrue();
        (await provider.GetMetadataAsync("not-exists")).Should().BeNull();

        // 5) DownloadToFileAsync
        string localDst = Path.Combine(_tempRoot, "downloaded.txt");
        (await provider.DownloadToFileAsync("docs/レポート #1.txt", localDst)).IsSuccess.Should().BeTrue();
        (await File.ReadAllBytesAsync(localDst)).Should().BeEquivalentTo(payload);

        // 6) RenameAsync（ファイル）
        VfsResult<StorageEntryInfo> fileRename = await provider.RenameAsync("docs/レポート #1.txt", "docs/renamed.txt");
        fileRename.IsSuccess.Should().BeTrue();
        (await provider.GetMetadataAsync("docs/レポート #1.txt")).Should().BeNull();
        (await provider.GetMetadataAsync("docs/renamed.txt"))!.SizeBytes.Should().Be(payload.Length);

        // 7) RenameAsync（ディレクトリ：上限超過拒否 -> 上限内コピー後に元削除）
        VfsResult<StorageEntryInfo> overLimitRename = await provider.RenameAsync("docs", "docs-moved");
        overLimitRename.IsSuccess.Should().BeFalse();
        overLimitRename.ErrorCode.Should().Be(CoreErrorCode.AccessDenied);
        (await provider.GetMetadataAsync("docs/renamed.txt")).Should().NotBeNull();

        moduleOpts.MaxRenameObjects = 10;
        VfsResult<StorageEntryInfo> dirRename = await provider.RenameAsync("docs", "docs-moved");
        dirRename.IsSuccess.Should().BeTrue();
        (await provider.GetMetadataAsync("docs/renamed.txt")).Should().BeNull();
        (await provider.GetMetadataAsync("docs-moved/renamed.txt"))!.SizeBytes.Should().Be(payload.Length);

        // 8) DeleteDirectoryAsync（非空拒否 -> 子削除後に空削除成功）
        VfsResult nonEmptyDel = await provider.DeleteDirectoryAsync("docs-moved");
        nonEmptyDel.IsSuccess.Should().BeFalse();
        nonEmptyDel.ErrorCode.Should().Be(CoreErrorCode.PathConflict);

        (await provider.DeleteDirectoryAsync("empty-dir")).IsSuccess.Should().BeTrue();
        (await provider.GetMetadataAsync("empty-dir")).Should().BeNull();
        (await provider.DeleteFileAsync("docs-moved/renamed.txt")).IsSuccess.Should().BeTrue();
        (await provider.GetMetadataAsync("docs-moved/renamed.txt")).Should().BeNull();

        mockS3.ReceivedRequestCount.Should().BeGreaterThan(10);
    }

    /// <summary>
    /// [UT_S3_004_MockS3_MultipartUploadSuccessAndAbortOnFailure]
    /// 閾値以上のファイルに対して Initiate → UploadPart × N → CompleteMultipartUpload が実行され結合結果が一致すること、
    /// および UploadPart 失敗時に AbortMultipartUpload が呼ばれ孤立パートが残らないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_S3_004_MockS3_MultipartUploadSuccessAndAbortOnFailure()
    {
        Directory.CreateDirectory(_tempRoot);
        await using MockS3Server mockS3 = await MockS3Server.StartAsync("MPKEY", "MPSECRET", "us-east-1");

        var moduleOpts = new S3ModuleOptions
        {
            DefaultEndpoint = mockS3.BaseUrl,
            DefaultRegion = "us-east-1",
            DefaultAccessKeyId = "MPKEY",
            DefaultSecretAccessKey = "MPSECRET",
            DefaultForcePathStyle = true,
            MultipartThresholdBytes = 10 * 1024,
            MultipartPartSizeBytes = 4 * 1024,
            AllowSmallPartSizeForTesting = true,
        };
        using var factory = new S3StorageProviderFactory(moduleOpts);
        IStorageProvider provider = factory.Create(new StorageMountContext(
            Guid.NewGuid(),
            "/mp",
            "S3",
            """{"bucket":"mp-bucket"}""",
            false,
            true,
            Path.Combine(_tempRoot, "mp-staging")));

        byte[] largePayload = new byte[15 * 1024];
        Random.Shared.NextBytes(largePayload);
        string srcFile = Path.Combine(_tempRoot, "large.bin");
        await File.WriteAllBytesAsync(srcFile, largePayload);

        // 1) 正常マルチパート（4 パート：4KB + 4KB + 4KB + 3KB）
        VfsResult<StorageEntryInfo> upRes = await provider.UploadFromFileAsync("archive/large.bin", srcFile);
        upRes.IsSuccess.Should().BeTrue();
        upRes.Value!.SizeBytes.Should().Be(largePayload.Length);
        mockS3.CompletedPartCounts["mp-bucket/archive/large.bin"].Should().Be(4);
        mockS3.GetObjectBytes("mp-bucket", "archive/large.bin").Should().BeEquivalentTo(largePayload);

        // 2) Part 3 失敗時に AbortMultipartUpload が呼ばれ、不完全オブジェクトが作成されない
        mockS3.FailOnPartNumber = 3;
        VfsResult<StorageEntryInfo> failRes = await provider.UploadFromFileAsync("archive/aborted.bin", srcFile);
        failRes.IsSuccess.Should().BeFalse();
        mockS3.AbortedUploadIds.Should().NotBeEmpty();
        mockS3.ObjectExists("mp-bucket", "archive/aborted.bin").Should().BeFalse();
    }

    /// <summary>
    /// [UT_S3_005_ModuleToggle_DisabledRejectsS3Mount_EnabledRunsFullVfsIpcWithUploadVerify]
    /// <c>jinrai.storage.s3</c> が無効時は S3 マウントが 400 で拒否され、有効時は管理 API でマウント登録でき、
    /// VFS / IPC 経由でアップロード（<c>OnUploadVerifyAsync</c> 拒否/許可）・ダウンロード・一覧・削除が完走することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_S3_005_ModuleToggle_DisabledRejectsS3Mount_EnabledRunsFullVfsIpcWithUploadVerify()
    {
        Directory.CreateDirectory(_tempRoot);
        await using MockS3Server mockS3 = await MockS3Server.StartAsync("VFSKEY", "MOUNT-SECRET-999", "us-east-1");

        // 1) モジュール無効時：Registry に "S3" が登録されず、POST /api/v1/mounts が 400 Bad Request
        await using (TestS3ManagementHost disabledHost = await TestS3ManagementHost.CreateAsync(enabled: false, mockS3))
        {
            var registry = disabledHost.Services.GetRequiredService<IStorageProviderRegistry>();
            registry.TryGetFactory("S3", out _).Should().BeFalse();

            HttpResponseMessage resp = await SendAuthedJsonAsync(
                disabledHost.Client,
                HttpMethod.Post,
                "/api/v1/mounts",
                disabledHost.SuperToken,
                new MountUpsertRequest("/s3", "S3", """{"bucket":"vfs-bucket"}""", false, true));
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 2) モジュール有効時：Registry 登録・GET /api/v1/storage/providers・マウント作成・VFS/IPC 連携
        await using TestS3ManagementHost enabledHost = await TestS3ManagementHost.CreateAsync(enabled: true, mockS3, _tempRoot);
        var enabledRegistry = enabledHost.Services.GetRequiredService<IStorageProviderRegistry>();
        enabledRegistry.TryGetFactory("S3", out _).Should().BeTrue();

        using (var provReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/storage/providers"))
        {
            provReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", enabledHost.SuperToken);
            HttpResponseMessage provResp = await enabledHost.Client.SendAsync(provReq);
            provResp.StatusCode.Should().Be(HttpStatusCode.OK);
            List<StorageProviderDescriptor>? providers = await provResp.Content.ReadFromJsonAsync<List<StorageProviderDescriptor>>();
            providers.Should().Contain(p => p.ProviderType == "S3" && !p.SupportsMultiplePaths);
        }

        Guid ownerUserId = Guid.CreateVersion7();
        HttpResponseMessage createResp = await SendAuthedJsonAsync(
            enabledHost.Client,
            HttpMethod.Post,
            "/api/v1/mounts",
            enabledHost.SuperToken,
            new MountUpsertRequest(
                "/s3mount",
                "S3",
                """{"bucket":"vfs-bucket","prefix":"ftp-root","secretAccessKey":"MOUNT-SECRET-999"}""",
                false,
                true,
                OwnerUserId: ownerUserId,
                OwnerPermissionsMask: 63));
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        string createBody = await createResp.Content.ReadAsStringAsync();
        createBody.Should().NotContain("MOUNT-SECRET-999");
        createBody.Should().Contain("********");
        MountDto mountDto = (await createResp.Content.ReadFromJsonAsync<MountDto>())!;

        var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "1.2.0", _tempRoot, DateTimeOffset.UtcNow, DefaultLogDirectory: _tempRoot);
        var dbVfsProvider = new DbVfsContextProvider(
            enabledHost.Services.GetRequiredService<IServiceScopeFactory>(),
            enabledRegistry,
            runtimeInfo,
            NullLogger<DbVfsContextProvider>.Instance);

        var verifyHook = new ConfigurableUploadVerifyHook();
        var ipc = new EngineIpcService(
            new InMemorySessionManager(new StubAuthenticator(ownerUserId)),
            dbVfsProvider,
            new VfsPathNormalizer(),
            new AclEvaluator(),
            new VfsService(),
            new QuotaCalculator(),
            new HandleTable(),
            new EngineEventHub(),
            NullLogger<EngineIpcService>.Instance,
            hookDispatcher: new FtpEventHookDispatcher([verifyHook], NullLogger<FtpEventHookDispatcher>.Instance));

        AuthenticateResponse authResp = await ipc.Authenticate(new AuthenticateRequest
        {
            EngineId = "eng-s3",
            Username = "alice",
            Password = "secret",
            ClientIp = "127.0.0.1",
            ClientPort = 52000,
            IsTls = true,
            Protocol = "ExplicitFTPS",
        }, new TestServerCallContext());
        string session = authResp.SessionToken;

        string mountStagingDir = Path.Combine(_tempRoot, "staging", mountDto.Id.ToString("N"));

        // A) OnUploadVerifyAsync 拒否時は Mock S3 に一切保存されず一時ファイルも削除される
        verifyHook.VerifyFunc = (_, _) => Task.FromResult(HookResult.Deny(550, "Blocked by ClamAV"));
        CommitWriteResponse deniedUpload = await UploadTextViaIpcAsync(ipc, session, "/s3mount/virus.bin", "tx-s3-deny", "EICAR");
        deniedUpload.Status.Code.Should().Be(ProtoErrorCode.AccessDenied);
        mockS3.ObjectExists("vfs-bucket", "ftp-root/virus.bin").Should().BeFalse();
        GetAllFiles(mountStagingDir).Should().BeEmpty();

        // B) OnUploadVerifyAsync 許可時は Mock S3 へ保存され一時ファイルが削除される
        verifyHook.VerifyFunc = (_, _) => Task.FromResult(HookResult.Ok());
        CommitWriteResponse okUpload = await UploadTextViaIpcAsync(ipc, session, "/s3mount/hello.txt", "tx-s3-ok", "hello-from-ftp");
        okUpload.Status.Code.Should().Be(ProtoErrorCode.Ok);
        mockS3.ObjectExists("vfs-bucket", "ftp-root/hello.txt").Should().BeTrue();
        GetAllFiles(mountStagingDir).Should().BeEmpty();

        // C) LIST
        var listWriter = new TestServerStreamWriter<ListDirectoryResponse>();
        await ipc.ListDirectory(new ListDirectoryRequest
        {
            EngineId = "eng-s3",
            SessionToken = session,
            CurrentVirtualCwd = "/",
            TargetPath = "/s3mount",
        }, listWriter, new TestServerCallContext());
        listWriter.Items.SelectMany(i => i.Entries).Select(e => e.Name).Should().Contain("hello.txt");

        // D) RETR（ダウンロード＆ステージング一時ファイル完全削除）
        OpenReadResponse openRead = await ipc.OpenRead(new OpenReadRequest
        {
            EngineId = "eng-s3",
            SessionToken = session,
            TransferId = "tx-s3-dl",
            CurrentVirtualCwd = "/",
            TargetPath = "/s3mount/hello.txt",
        }, new TestServerCallContext());
        openRead.Status.Code.Should().Be(ProtoErrorCode.Ok);

        var readWriter = new TestServerStreamWriter<ReadFileResponse>();
        await ipc.ReadFile(new ReadFileRequest
        {
            EngineId = "eng-s3",
            SessionToken = session,
            ReadHandle = openRead.ReadHandle,
            ChunkSizeBytes = 65_536,
        }, readWriter, new TestServerCallContext());

        string downloadedText = Encoding.UTF8.GetString(readWriter.Items.Where(i => !i.IsEof).SelectMany(i => i.Data.ToByteArray()).ToArray());
        downloadedText.Should().Be("hello-from-ftp");

        await ipc.CloseRead(new CloseReadRequest
        {
            EngineId = "eng-s3",
            SessionToken = session,
            ReadHandle = openRead.ReadHandle,
            Completed = true,
            BytesSent = Encoding.UTF8.GetByteCount(downloadedText),
        }, new TestServerCallContext());
        GetAllFiles(mountStagingDir).Should().BeEmpty();

        // E) DELE
        DeleteEntryResponse delResp = await ipc.DeleteEntry(new DeleteEntryRequest
        {
            EngineId = "eng-s3",
            SessionToken = session,
            CurrentVirtualCwd = "/",
            TargetPath = "/s3mount/hello.txt",
        }, new TestServerCallContext());
        delResp.Status.Code.Should().Be(ProtoErrorCode.Ok);
        mockS3.ObjectExists("vfs-bucket", "ftp-root/hello.txt").Should().BeFalse();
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
            // Best-effort cleanup
        }
    }

    private static string[] GetAllFiles(string dir) =>
        Directory.Exists(dir) ? Directory.GetFiles(dir, "*", SearchOption.AllDirectories) : Array.Empty<string>();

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

    private static async Task<CommitWriteResponse> UploadTextViaIpcAsync(
        EngineIpcService ipc,
        string sessionToken,
        string targetPath,
        string transferId,
        string content)
    {
        OpenWriteResponse openRes = await ipc.OpenWrite(new OpenWriteRequest
        {
            EngineId = "eng-s3",
            SessionToken = sessionToken,
            TransferId = transferId,
            CurrentVirtualCwd = "/",
            TargetPath = targetPath,
            Mode = ProtoWriteMode.Overwrite,
        }, new TestServerCallContext());
        openRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        WriteFileResponse writeRes = await ipc.WriteFile(
            new SingleChunkStreamReader(new WriteFileRequest
            {
                EngineId = "eng-s3",
                SessionToken = sessionToken,
                WriteHandle = openRes.WriteHandle,
                Offset = 0,
                Data = ByteString.CopyFromUtf8(content),
            }),
            new TestServerCallContext());
        writeRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        return await ipc.CommitWrite(new CommitWriteRequest
        {
            EngineId = "eng-s3",
            SessionToken = sessionToken,
            WriteHandle = openRes.WriteHandle,
            IdempotencyKey = $"idem-{transferId}",
        }, new TestServerCallContext());
    }

    private sealed class TestS3ManagementHost : IAsyncDisposable
    {
        private readonly SqliteConnection _sqlite;
        private readonly WebApplication _app;

        private TestS3ManagementHost(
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

        public static async Task<TestS3ManagementHost> CreateAsync(bool enabled, MockS3Server mockS3, string? dataDir = null)
        {
            var sqlite = new SqliteConnection("Data Source=:memory:");
            await sqlite.OpenAsync();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-tests");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"Modules:{S3StorageModule.ModuleId}:Enabled"] = enabled ? "true" : "false",
                [$"Modules:{S3StorageModule.ModuleId}:Settings:DefaultEndpoint"] = mockS3.BaseUrl,
                [$"Modules:{S3StorageModule.ModuleId}:Settings:DefaultRegion"] = "us-east-1",
                [$"Modules:{S3StorageModule.ModuleId}:Settings:DefaultAccessKeyId"] = mockS3.ExpectedAccessKeyId,
                [$"Modules:{S3StorageModule.ModuleId}:Settings:DefaultSecretAccessKey"] = mockS3.ExpectedSecretAccessKey,
                [$"Modules:{S3StorageModule.ModuleId}:Settings:DefaultForcePathStyle"] = "true",
            });

            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            builder.Services.AddJinraiFtpdManagementApi();

            JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
                [new S3StorageModule(NullLogger<S3StorageModule>.Instance)],
                builder.Services,
                builder.Configuration);
            builder.Services.AddSingleton(loadResult);
            builder.Services.AddSingleton<IJinraiModuleRegistry>(loadResult.Registry);
            builder.Services.AddSingleton<IVfsContextProvider>(sp => new DbVfsContextProvider(
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<IStorageProviderRegistry>(),
                string.IsNullOrEmpty(dataDir) ? null : new ManagementHostRuntimeInfo("JinraiFTPD", "1.2.0", dataDir, DateTimeOffset.UtcNow, DefaultLogDirectory: dataDir)));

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
            return new TestS3ManagementHost(sqlite, app, client, superToken);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.DisposeAsync();
            await _sqlite.DisposeAsync();
        }
    }

    /// <summary>
    /// [MockS3Server] <c>127.0.0.1:0</c> で待機し、全リクエストで AWS SigV4 署名とペイロードハッシュを検証するインプロセス S3 モックサーバー。
    /// </summary>
    private sealed class MockS3Server : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, StoredS3Object>> _buckets = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, MultipartSession> _multiparts = new(StringComparer.Ordinal);
        private int _requestCount;

        private MockS3Server(WebApplication app, string accessKeyId, string secretAccessKey, string region)
        {
            _app = app;
            ExpectedAccessKeyId = accessKeyId;
            ExpectedSecretAccessKey = secretAccessKey;
            ExpectedRegion = region;
            BaseUrl = app.Urls.First();
        }

        public string ExpectedAccessKeyId { get; }
        public string ExpectedSecretAccessKey { get; }
        public string ExpectedRegion { get; }
        public string BaseUrl { get; }
        public int? ForcedMaxKeys { get; set; }
        public int? FailOnPartNumber { get; set; }
        public int ReceivedRequestCount => Volatile.Read(ref _requestCount);
        public ConcurrentDictionary<string, int> CompletedPartCounts { get; } = new(StringComparer.Ordinal);
        public ConcurrentBag<string> AbortedUploadIds { get; } = [];

        public static async Task<MockS3Server> StartAsync(string accessKeyId, string secretAccessKey, string region)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-tests");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            WebApplication app = builder.Build();

            MockS3Server? holder = null;
            app.Run(async ctx => await holder!.HandleRequestAsync(ctx));
            await app.StartAsync();

            holder = new MockS3Server(app, accessKeyId, secretAccessKey, region);
            return holder;
        }

        public void PutObjectDirect(string bucket, string key, byte[] data)
        {
            ConcurrentDictionary<string, StoredS3Object> store = _buckets.GetOrAdd(bucket, _ => new ConcurrentDictionary<string, StoredS3Object>(StringComparer.Ordinal));
            store[key] = new StoredS3Object(data, DateTimeOffset.UtcNow, $"\"{AwsSigV4Signer.ComputeSha256Hex(data)[..16]}\"");
        }

        public bool ObjectExists(string bucket, string key) =>
            _buckets.TryGetValue(bucket, out var store) && store.ContainsKey(key);

        public byte[] GetObjectBytes(string bucket, string key) =>
            _buckets[bucket][key].Data;

        private async Task HandleRequestAsync(HttpContext ctx)
        {
            Interlocked.Increment(ref _requestCount);

            byte[] bodyBytes;
            await using (var ms = new MemoryStream())
            {
                await ctx.Request.Body.CopyToAsync(ms);
                bodyBytes = ms.ToArray();
            }

            if (!VerifySigV4(ctx, bodyBytes, out string errorXml))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                ctx.Response.ContentType = "application/xml";
                await ctx.Response.WriteAsync(errorXml);
                return;
            }

            string rawTarget = ctx.Features.Get<IHttpRequestFeature>()?.RawTarget ?? ctx.Request.Path.Value ?? "/";
            int qIdx = rawTarget.IndexOf('?');
            string rawPath = (qIdx >= 0 ? rawTarget[..qIdx] : rawTarget).TrimStart('/');
            int slashIdx = rawPath.IndexOf('/');
            string bucket = Uri.UnescapeDataString(slashIdx >= 0 ? rawPath[..slashIdx] : rawPath);
            string encodedKey = slashIdx >= 0 ? rawPath[(slashIdx + 1)..] : string.Empty;
            string objectKey = Uri.UnescapeDataString(encodedKey);

            ConcurrentDictionary<string, StoredS3Object> store = _buckets.GetOrAdd(bucket, _ => new ConcurrentDictionary<string, StoredS3Object>(StringComparer.Ordinal));
            string method = ctx.Request.Method.ToUpperInvariant();

            if (method == "GET" && ctx.Request.Query.ContainsKey("list-type"))
            {
                await HandleListObjectsV2Async(ctx, store);
                return;
            }

            if (method == "POST" && ctx.Request.Query.ContainsKey("uploads"))
            {
                string uploadId = $"up-{Guid.NewGuid():N}";
                _multiparts[uploadId] = new MultipartSession(bucket, objectKey);
                string initXml = $"<InitiateMultipartUploadResult><Bucket>{bucket}</Bucket><Key>{objectKey}</Key><UploadId>{uploadId}</UploadId></InitiateMultipartUploadResult>";
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/xml";
                await ctx.Response.WriteAsync(initXml);
                return;
            }

            if (method == "POST" && ctx.Request.Query.TryGetValue("uploadId", out var completeUploadIdVals))
            {
                string uploadId = completeUploadIdVals.ToString();
                if (!_multiparts.TryRemove(uploadId, out MultipartSession? session))
                {
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                XDocument completeDoc = XDocument.Parse(Encoding.UTF8.GetString(bodyBytes));
                var parts = completeDoc.Descendants().Where(e => e.Name.LocalName == "Part")
                    .Select(p => (
                        Number: int.Parse(p.Elements().First(x => x.Name.LocalName == "PartNumber").Value, CultureInfo.InvariantCulture),
                        ETag: p.Elements().First(x => x.Name.LocalName == "ETag").Value))
                    .OrderBy(p => p.Number)
                    .ToList();

                await using var assembled = new MemoryStream();
                foreach ((int partNo, string etag) in parts)
                {
                    if (!session.Parts.TryGetValue(partNo, out var partInfo) || partInfo.ETag != etag)
                    {
                        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                        return;
                    }

                    await assembled.WriteAsync(partInfo.Data);
                }

                byte[] finalBytes = assembled.ToArray();
                string finalEtag = $"\"{AwsSigV4Signer.ComputeSha256Hex(finalBytes)[..16]}\"";
                store[session.Key] = new StoredS3Object(finalBytes, DateTimeOffset.UtcNow, finalEtag);
                CompletedPartCounts[$"{bucket}/{session.Key}"] = parts.Count;

                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/xml";
                await ctx.Response.WriteAsync($"<CompleteMultipartUploadResult><Bucket>{bucket}</Bucket><Key>{session.Key}</Key><ETag>{finalEtag}</ETag></CompleteMultipartUploadResult>");
                return;
            }

            if (method == "PUT" &&
                ctx.Request.Query.TryGetValue("partNumber", out var partNumVals) &&
                ctx.Request.Query.TryGetValue("uploadId", out var partUploadIdVals))
            {
                int partNumber = int.Parse(partNumVals.ToString(), CultureInfo.InvariantCulture);
                if (FailOnPartNumber.HasValue && partNumber == FailOnPartNumber.Value)
                {
                    ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    ctx.Response.ContentType = "application/xml";
                    await ctx.Response.WriteAsync("<Error><Code>InternalError</Code><Message>Simulated part upload failure.</Message></Error>");
                    return;
                }

                string uploadId = partUploadIdVals.ToString();
                if (!_multiparts.TryGetValue(uploadId, out MultipartSession? session))
                {
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                string etag = $"\"{AwsSigV4Signer.ComputeSha256Hex(bodyBytes)[..16]}\"";
                session.Parts[partNumber] = (bodyBytes, etag);
                ctx.Response.Headers.ETag = etag;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                return;
            }

            if (method == "DELETE" && ctx.Request.Query.TryGetValue("uploadId", out var abortUploadIdVals))
            {
                string uploadId = abortUploadIdVals.ToString();
                _multiparts.TryRemove(uploadId, out _);
                AbortedUploadIds.Add(uploadId);
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            if (method == "PUT" && ctx.Request.Headers.TryGetValue("x-amz-copy-source", out var copySourceVals))
            {
                string rawCopySource = copySourceVals.ToString().TrimStart('/');
                int cpSlash = rawCopySource.IndexOf('/');
                string srcBucket = Uri.UnescapeDataString(cpSlash >= 0 ? rawCopySource[..cpSlash] : rawCopySource);
                string srcKey = Uri.UnescapeDataString(cpSlash >= 0 ? rawCopySource[(cpSlash + 1)..] : string.Empty);

                if (!_buckets.TryGetValue(srcBucket, out var srcStore) || !srcStore.TryGetValue(srcKey, out StoredS3Object? srcObj))
                {
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    await ctx.Response.WriteAsync("<Error><Code>NoSuchKey</Code><Message>The specified key does not exist.</Message></Error>");
                    return;
                }

                store[objectKey] = srcObj with { ModifiedAtUtc = DateTimeOffset.UtcNow };
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentType = "application/xml";
                await ctx.Response.WriteAsync($"<CopyObjectResult><LastModified>{DateTimeOffset.UtcNow:O}</LastModified><ETag>{srcObj.ETag}</ETag></CopyObjectResult>");
                return;
            }

            if (method == "PUT")
            {
                string etag = $"\"{AwsSigV4Signer.ComputeSha256Hex(bodyBytes)[..16]}\"";
                store[objectKey] = new StoredS3Object(bodyBytes, DateTimeOffset.UtcNow, etag);
                ctx.Response.Headers.ETag = etag;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                return;
            }

            if (method == "HEAD")
            {
                if (!store.TryGetValue(objectKey, out StoredS3Object? obj))
                {
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentLength = obj.Data.Length;
                ctx.Response.Headers.LastModified = obj.ModifiedAtUtc.ToString("R", CultureInfo.InvariantCulture);
                ctx.Response.Headers.ETag = obj.ETag;
                return;
            }

            if (method == "GET")
            {
                if (!store.TryGetValue(objectKey, out StoredS3Object? obj))
                {
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    ctx.Response.ContentType = "application/xml";
                    await ctx.Response.WriteAsync("<Error><Code>NoSuchKey</Code><Message>Object not found.</Message></Error>");
                    return;
                }

                ctx.Response.StatusCode = StatusCodes.Status200OK;
                ctx.Response.ContentLength = obj.Data.Length;
                await ctx.Response.Body.WriteAsync(obj.Data);
                return;
            }

            if (method == "DELETE")
            {
                store.TryRemove(objectKey, out _);
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        }

        private async Task HandleListObjectsV2Async(HttpContext ctx, ConcurrentDictionary<string, StoredS3Object> store)
        {
            string prefix = ctx.Request.Query["prefix"].ToString();
            string delimiter = ctx.Request.Query["delimiter"].ToString();
            string contToken = ctx.Request.Query["continuation-token"].ToString();
            int requestedMax = int.TryParse(ctx.Request.Query["max-keys"].ToString(), out int parsedMax) && parsedMax > 0
                ? parsedMax
                : 1000;
            int maxKeys = ForcedMaxKeys.HasValue ? Math.Min(requestedMax, ForcedMaxKeys.Value) : requestedMax;

            List<string> matchingKeys = store.Keys
                .Where(k => string.IsNullOrEmpty(prefix) || k.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToList();

            var items = new List<(bool IsCommonPrefix, string KeyOrPrefix, StoredS3Object? Obj)>();
            var seenCommon = new HashSet<string>(StringComparer.Ordinal);

            foreach (string key in matchingKeys)
            {
                if (!string.IsNullOrEmpty(delimiter) && delimiter == "/")
                {
                    string rest = key[prefix.Length..];
                    int slash = rest.IndexOf('/');
                    if (slash >= 0)
                    {
                        string cp = prefix + rest[..(slash + 1)];
                        if (seenCommon.Add(cp))
                        {
                            items.Add((true, cp, null));
                        }

                        continue;
                    }
                }

                items.Add((false, key, store[key]));
            }

            int startIdx = int.TryParse(contToken, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedStart) ? parsedStart : 0;
            List<(bool IsCommonPrefix, string KeyOrPrefix, StoredS3Object? Obj)> pageItems = items.Skip(startIdx).Take(maxKeys).ToList();
            bool isTruncated = startIdx + pageItems.Count < items.Count;
            string nextToken = isTruncated ? (startIdx + pageItems.Count).ToString(CultureInfo.InvariantCulture) : string.Empty;

            var rootEl = new XElement("ListBucketResult",
                new XElement("Prefix", prefix),
                new XElement("KeyCount", pageItems.Count),
                new XElement("MaxKeys", maxKeys),
                new XElement("IsTruncated", isTruncated ? "true" : "false"));

            if (isTruncated)
            {
                rootEl.Add(new XElement("NextContinuationToken", nextToken));
            }

            foreach (var entry in pageItems.Where(i => !i.IsCommonPrefix))
            {
                rootEl.Add(new XElement("Contents",
                    new XElement("Key", entry.KeyOrPrefix),
                    new XElement("LastModified", entry.Obj!.ModifiedAtUtc.ToString("O", CultureInfo.InvariantCulture)),
                    new XElement("Size", entry.Obj!.Data.Length)));
            }

            foreach (var entry in pageItems.Where(i => i.IsCommonPrefix))
            {
                rootEl.Add(new XElement("CommonPrefixes",
                    new XElement("Prefix", entry.KeyOrPrefix)));
            }

            ctx.Response.StatusCode = StatusCodes.Status200OK;
            ctx.Response.ContentType = "application/xml";
            await ctx.Response.WriteAsync(new XDocument(rootEl).ToString(SaveOptions.DisableFormatting));
        }

        private bool VerifySigV4(HttpContext ctx, byte[] bodyBytes, out string errorXml)
        {
            string actualPayloadHash = AwsSigV4Signer.ComputeSha256Hex(bodyBytes);
            string headerPayloadHash = ctx.Request.Headers["x-amz-content-sha256"].ToString();
            string amzDate = ctx.Request.Headers["x-amz-date"].ToString();
            string auth = ctx.Request.Headers.Authorization.ToString();

            if (!string.Equals(actualPayloadHash, headerPayloadHash, StringComparison.OrdinalIgnoreCase))
            {
                errorXml = "<Error><Code>XAmzContentSHA256Mismatch</Code><Message>Payload hash mismatch.</Message></Error>";
                return false;
            }

            Match m = Regex.Match(
                auth,
                @"^AWS4-HMAC-SHA256\s+Credential=(?<ak>[^/]+)/(?<date>\d{8})/(?<region>[^/]+)/s3/aws4_request,\s*SignedHeaders=(?<sh>[^,]+),\s*Signature=(?<sig>[0-9a-f]{64})$");
            if (!m.Success)
            {
                errorXml = "<Error><Code>AccessDenied</Code><Message>Missing or malformed Authorization header.</Message></Error>";
                return false;
            }

            if (!string.Equals(m.Groups["ak"].Value, ExpectedAccessKeyId, StringComparison.Ordinal) ||
                !string.Equals(m.Groups["region"].Value, ExpectedRegion, StringComparison.Ordinal))
            {
                errorXml = "<Error><Code>InvalidAccessKeyId</Code><Message>Access key or region invalid.</Message></Error>";
                return false;
            }

            if (!DateTimeOffset.TryParseExact(amzDate, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset reqTime))
            {
                errorXml = "<Error><Code>AccessDenied</Code><Message>Invalid x-amz-date.</Message></Error>";
                return false;
            }

            string rawTarget = ctx.Features.Get<IHttpRequestFeature>()?.RawTarget ?? ctx.Request.Path.Value ?? "/";
            int qIdx = rawTarget.IndexOf('?');
            string canonicalUri = qIdx >= 0 ? rawTarget[..qIdx] : rawTarget;
            string rawQuery = qIdx >= 0 ? rawTarget[(qIdx + 1)..] : string.Empty;

            var queryPairs = new List<KeyValuePair<string, string>>();
            if (!string.IsNullOrEmpty(rawQuery))
            {
                foreach (string part in rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = part.IndexOf('=');
                    string k = Uri.UnescapeDataString(eq >= 0 ? part[..eq] : part);
                    string v = Uri.UnescapeDataString(eq >= 0 ? part[(eq + 1)..] : string.Empty);
                    queryPairs.Add(new(k, v));
                }
            }

            string canonicalQuery = AwsSigV4Signer.BuildCanonicalQueryString(queryPairs);
            var signedHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string hName in m.Groups["sh"].Value.Split(';'))
            {
                signedHeaders[hName] = ctx.Request.Headers[hName].ToString();
            }

            SigV4SignatureResult expected = AwsSigV4Signer.Sign(
                ctx.Request.Method,
                canonicalUri,
                canonicalQuery,
                signedHeaders,
                headerPayloadHash,
                ExpectedAccessKeyId,
                ExpectedSecretAccessKey,
                ExpectedRegion,
                reqTime);

            if (!string.Equals(expected.Signature, m.Groups["sig"].Value, StringComparison.Ordinal))
            {
                errorXml = "<Error><Code>SignatureDoesNotMatch</Code><Message>The request signature we calculated does not match the signature you provided.</Message></Error>";
                return false;
            }

            errorXml = string.Empty;
            return true;
        }

        public async ValueTask DisposeAsync() => await _app.DisposeAsync();

        private sealed record StoredS3Object(byte[] Data, DateTimeOffset ModifiedAtUtc, string ETag);

        private sealed class MultipartSession(string bucket, string key)
        {
            public string Bucket { get; } = bucket;
            public string Key { get; } = key;
            public ConcurrentDictionary<int, (byte[] Data, string ETag)> Parts { get; } = new();
        }
    }

    private sealed class ConfigurableUploadVerifyHook : IFtpEventHook
    {
        public string HookId => "test.s3.uploadverify";
        public HookFailurePolicy FailurePolicy => HookFailurePolicy.FailClose;
        public Func<FtpUploadVerifyContext, CancellationToken, Task<HookResult>>? VerifyFunc { get; set; }

        public Task<HookResult> OnUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct) =>
            VerifyFunc is not null ? VerifyFunc(ctx, ct) : Task.FromResult(HookResult.Ok());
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

