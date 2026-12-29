// ============================================================================
// ファイル名 : ClamAvModuleTests.cs
// 機能概要   : JinraiFTPD.Module.Security.ClamAv のプロトコル・フック・疎結合・IPC 結合・ヘルスチェック API 検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Notifications;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Engine.Ipc.Hooks;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Module.Notifications;
using JinraiFTPD.Module.Security.ClamAv;
using ContractsNotificationEvent = JinraiFTPD.Contracts.Notifications.NotificationEvent;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;
using JinraiFTPD.Vfs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using CoreErrorCode = JinraiFTPD.Core.ErrorCode;
using ProtoErrorCode = JinraiFTPD.Contracts.Ipc.V1.ErrorCode;
using ProtoWriteMode = JinraiFTPD.Contracts.Ipc.V1.WriteMode;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [ClamAvModuleTests] ClamAV 連携モジュール（<see cref="ClamAvClient"/>・<see cref="ClamAvFtpEventHook"/>・<see cref="ClamAvModule"/>）の包括テストです。
/// </summary>
public sealed class ClamAvModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_clamav_test_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_MOD_CLAMAV_001_ManifestAndLooseCoupling_ReferencesOnlyContractsWithoutExternalPackages]
    /// モジュールマニフェスト・動的バージョン・疎結合参照（<c>JinraiFTPD.Contracts</c> のみ、外部 NuGet なし）を検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_CLAMAV_001_ManifestAndLooseCoupling_ReferencesOnlyContractsWithoutExternalPackages()
    {
        string repoRoot = FindRepositoryRoot();
        string expectedVersion = File.ReadAllText(Path.Combine(repoRoot, "VERSION")).Trim();

        var module = new ClamAvModule();
        module.Manifest.Id.Should().Be("jinrai.security.clamav");
        module.Manifest.Name.Should().Be("ClamAV ウイルススキャン");
        module.Manifest.Category.Should().Be("Security");
        module.Manifest.DefaultEnabled.Should().BeFalse();
        module.Manifest.Version.Should().Be(expectedVersion);

        string csprojPath = Path.Combine(
            repoRoot,
            "src",
            "Modules",
            "JinraiFTPD.Module.Security.ClamAv",
            "JinraiFTPD.Module.Security.ClamAv.csproj");

        XDocument doc = XDocument.Load(csprojPath);
        List<string> projectRefs = doc.Descendants("ProjectReference")
            .Select(static e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();
        projectRefs.Should().ContainSingle();
        projectRefs[0].Replace('\\', '/').Should().EndWith("/JinraiFTPD.Contracts.csproj");

        doc.Descendants("PackageReference").Should().BeEmpty();
        doc.Descendants("Version").Should().BeEmpty();
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_002_OptionsValidation_DetectsInvalidPortHostAndSizeAndClampsBounds]
    /// <see cref="ClamAvOptions"/> のポート・ホスト・サイズ上限・クランプ制御および Unix Socket 優先判定を検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_CLAMAV_002_OptionsValidation_DetectsInvalidPortHostAndSizeAndClampsBounds()
    {
        var defaults = new ClamAvOptions();
        defaults.TryValidate(out string? defaultErr).Should().BeTrue();
        defaultErr.Should().BeNull();
        defaults.UseUnixSocket.Should().BeFalse();
        defaults.GetEndpointType().Should().Be("Tcp");

        var invalidPortLow = new ClamAvOptions { Port = 0 };
        invalidPortLow.TryValidate(out _).Should().BeFalse();

        var invalidPortHigh = new ClamAvOptions { Port = 70_000 };
        invalidPortHigh.TryValidate(out _).Should().BeFalse();

        var emptyHost = new ClamAvOptions { Host = "   " };
        emptyHost.TryValidate(out _).Should().BeFalse();

        var invalidSize = new ClamAvOptions { MaxScanSizeBytes = 0 };
        invalidSize.TryValidate(out _).Should().BeFalse();

        var unixPreferred = new ClamAvOptions
        {
            Host = string.Empty,
            Port = 0,
            UnixSocketPath = "/run/clamav/clamd.ctl",
        };
        unixPreferred.UseUnixSocket.Should().BeTrue();
        unixPreferred.GetEndpointType().Should().Be("UnixSocket");
        unixPreferred.TryValidate(out _).Should().BeTrue();

        var clampedLow = new ClamAvOptions { TimeoutSeconds = -5, ChunkSizeBytes = 512 };
        clampedLow.GetEffectiveTimeoutSeconds().Should().Be(ClamAvOptions.DefaultTimeoutSeconds);
        clampedLow.GetEffectiveChunkSizeBytes().Should().Be(ClamAvOptions.MinChunkSizeBytes);

        var clampedHigh = new ClamAvOptions { TimeoutSeconds = 9999, ChunkSizeBytes = 10 * 1024 * 1024 };
        clampedHigh.GetEffectiveTimeoutSeconds().Should().Be(ClamAvOptions.MaxTimeoutSeconds);
        clampedHigh.GetEffectiveChunkSizeBytes().Should().Be(ClamAvOptions.MaxChunkSizeBytes);
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_003_ClamdProtocol_PingVersionAndChunkedInstreamRoundTrip]
    /// <c>zPING</c>・<c>zVERSION</c>・複数チャンク分割の Big-Endian <c>zINSTREAM</c> 送信および <c>OK</c>/<c>FOUND</c>/<c>ERROR</c> 解析を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CLAMAV_003_ClamdProtocol_PingVersionAndChunkedInstreamRoundTrip()
    {
        await using var clamd = new MockClamdServer
        {
            VersionResponse = "ClamAV 1.4.0/27480/Mock",
        };

        var client = new ClamAvClient(new ClamAvOptions
        {
            Host = "127.0.0.1",
            Port = clamd.Port,
            ChunkSizeBytes = 4096,
            TimeoutSeconds = 5,
        });

        bool pong = await client.PingAsync();
        pong.Should().BeTrue();
        clamd.PingCount.Should().Be(1);

        string version = await client.GetVersionAsync();
        version.Should().Be("ClamAV 1.4.0/27480/Mock");
        clamd.VersionCount.Should().Be(1);

        // 複数チャンク（4096 + 4096 + 1808 = 10000 bytes）送信で元のバイト列が完全復元されること
        byte[] multiChunkPayload = new byte[10_000];
        Random.Shared.NextBytes(multiChunkPayload);

        await using (var cleanStream = new MemoryStream(multiChunkPayload, writable: false))
        {
            ClamAvScanResult cleanRes = await client.ScanStreamAsync(cleanStream);
            cleanRes.Status.Should().Be(ClamAvScanStatus.Clean);
            cleanRes.ThreatName.Should().BeNull();
            cleanRes.RawResponse.Should().Be("stream: OK");
        }

        clamd.LastReceivedChunkSizes.Should().Equal(4096, 4096, 1808);
        clamd.LastReceivedPayload.Should().Equal(multiChunkPayload);

        // メモリ上の EICAR テストパターンで FOUND / ThreatName 抽出
        byte[] eicarBytes = MockClamdServer.CreateEicarTestBytes();
        await using (var infectedStream = new MemoryStream(eicarBytes, writable: false))
        {
            ClamAvScanResult infectedRes = await client.ScanStreamAsync(infectedStream);
            infectedRes.Status.Should().Be(ClamAvScanStatus.Infected);
            infectedRes.ThreatName.Should().Be("Eicar-Test-Signature");
            infectedRes.RawResponse.Should().Be("stream: Eicar-Test-Signature FOUND");
        }

        // ERROR 応答の解析
        clamd.ForcedInstreamResponse = "stream: INSTREAM size limit exceeded. ERROR";
        await using (var errStream = new MemoryStream("abc"u8.ToArray(), writable: false))
        {
            ClamAvScanResult errorRes = await client.ScanStreamAsync(errStream);
            errorRes.Status.Should().Be(ClamAvScanStatus.Error);
            errorRes.ThreatName.Should().BeNull();
            errorRes.RawResponse.Should().Contain("ERROR");
        }
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_004_HookBehavior_CleanInfectedFailuresAndMaxScanSizePolicies]
    /// クリーン・マルウェア検出・接続失敗/タイムアウト/ERROR 時の <c>FailClose</c>/<c>FailOpen</c>・サイズ上限超過ポリシーを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CLAMAV_004_HookBehavior_CleanInfectedFailuresAndMaxScanSizePolicies()
    {
        await using var clamd = new MockClamdServer();

        var failCloseOpts = new ClamAvOptions
        {
            Host = "127.0.0.1",
            Port = clamd.Port,
            TimeoutSeconds = 1,
            FailurePolicy = HookFailurePolicy.FailClose,
            MaxScanSizeBytes = 1024,
            MaxScanSizePolicy = HookFailurePolicy.FailClose,
        };
        var failCloseHook = new ClamAvFtpEventHook(failCloseOpts, new ClamAvClient(failCloseOpts), NullLogger<ClamAvFtpEventHook>.Instance);

        // 1) Clean ファイル -> Ok
        HookResult cleanRes = await failCloseHook.OnUploadVerifyAsync(
            CreateInMemoryVerifyContext("/clean.txt", "Hello JinraiFTPD"u8.ToArray()),
            CancellationToken.None);
        cleanRes.Allow.Should().BeTrue();

        // 2) EICAR（メモリ上のみ）-> Deny(550) かつ内部ホスト/ポート非露出
        HookResult infectedRes = await failCloseHook.OnUploadVerifyAsync(
            CreateInMemoryVerifyContext("/eicar.bin", MockClamdServer.CreateEicarTestBytes()),
            CancellationToken.None);
        infectedRes.Allow.Should().BeFalse();
        infectedRes.FtpStatusCode.Should().Be(550);
        infectedRes.Message.Should().Contain("Eicar-Test-Signature");
        infectedRes.Message.Should().NotContain(clamd.Port.ToString());
        infectedRes.Message.Should().NotContain("127.0.0.1");

        // 3) MaxScanSizeBytes 超過時 -> FailClose は 552 でスキャンせず拒否、FailOpen はスキャンせず許可
        int countBeforeOversize = clamd.InstreamCount;
        HookResult oversizeDenied = await failCloseHook.OnUploadVerifyAsync(
            new FtpUploadVerifyContext("s1", "alice", "198.51.100.10", "/huge.bin", 2048, "tx-big"),
            CancellationToken.None);
        oversizeDenied.Allow.Should().BeFalse();
        oversizeDenied.FtpStatusCode.Should().Be(552);
        clamd.InstreamCount.Should().Be(countBeforeOversize);

        var maxSizeFailOpenOpts = new ClamAvOptions
        {
            Host = "127.0.0.1",
            Port = clamd.Port,
            MaxScanSizeBytes = 1024,
            MaxScanSizePolicy = HookFailurePolicy.FailOpen,
        };
        var maxSizeFailOpenHook = new ClamAvFtpEventHook(maxSizeFailOpenOpts, new ClamAvClient(maxSizeFailOpenOpts), NullLogger<ClamAvFtpEventHook>.Instance);
        HookResult oversizeAllowed = await maxSizeFailOpenHook.OnUploadVerifyAsync(
            new FtpUploadVerifyContext("s1", "alice", "198.51.100.10", "/huge.bin", 2048, "tx-big-open"),
            CancellationToken.None);
        oversizeAllowed.Allow.Should().BeTrue();
        clamd.InstreamCount.Should().Be(countBeforeOversize);

        // 4) clamd ERROR 応答 -> FailClose は 451 拒否、FailOpen は許可
        clamd.ForcedInstreamResponse = "stream: Internal scanner failure. ERROR";
        HookResult errorFailClose = await failCloseHook.OnUploadVerifyAsync(
            CreateInMemoryVerifyContext("/err.txt", "sample"u8.ToArray()),
            CancellationToken.None);
        errorFailClose.Allow.Should().BeFalse();
        errorFailClose.FtpStatusCode.Should().Be(451);

        var failOpenOpts = new ClamAvOptions
        {
            Host = "127.0.0.1",
            Port = clamd.Port,
            TimeoutSeconds = 1,
            FailurePolicy = HookFailurePolicy.FailOpen,
        };
        var failOpenHook = new ClamAvFtpEventHook(failOpenOpts, new ClamAvClient(failOpenOpts), NullLogger<ClamAvFtpEventHook>.Instance);
        HookResult errorFailOpen = await failOpenHook.OnUploadVerifyAsync(
            CreateInMemoryVerifyContext("/err.txt", "sample"u8.ToArray()),
            CancellationToken.None);
        errorFailOpen.Allow.Should().BeTrue();

        // 5) 応答タイムアウト -> FailClose は 451 拒否、FailOpen は許可
        clamd.ForcedInstreamResponse = null;
        clamd.ResponseDelay = TimeSpan.FromMilliseconds(1500);
        HookResult timeoutFailClose = await failCloseHook.OnUploadVerifyAsync(
            CreateInMemoryVerifyContext("/slow.txt", "sample"u8.ToArray()),
            CancellationToken.None);
        timeoutFailClose.Allow.Should().BeFalse();
        timeoutFailClose.FtpStatusCode.Should().Be(451);

        HookResult timeoutFailOpen = await failOpenHook.OnUploadVerifyAsync(
            CreateInMemoryVerifyContext("/slow.txt", "sample"u8.ToArray()),
            CancellationToken.None);
        timeoutFailOpen.Allow.Should().BeTrue();

        // 6) clamd 停止中（接続失敗）-> FailClose は 451 拒否、FailOpen は許可
        clamd.ResponseDelay = TimeSpan.Zero;
        await clamd.StopAsync();

        HookResult downFailClose = await failCloseHook.OnUploadVerifyAsync(
            CreateInMemoryVerifyContext("/down.txt", "sample"u8.ToArray()),
            CancellationToken.None);
        downFailClose.Allow.Should().BeFalse();
        downFailClose.FtpStatusCode.Should().Be(451);

        HookResult downFailOpen = await failOpenHook.OnUploadVerifyAsync(
            CreateInMemoryVerifyContext("/down.txt", "sample"u8.ToArray()),
            CancellationToken.None);
        downFailOpen.Allow.Should().BeTrue();
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_005_LoaderDisabledOrUnconfigured_RegistersNoHookAndMakesNoConnection]
    /// <c>Enabled: false</c> または設定未指定時にフックが登録されず <c>clamd</c> へ一切接続しないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CLAMAV_005_LoaderDisabledOrUnconfigured_RegistersNoHookAndMakesNoConnection()
    {
        await using var clamd = new MockClamdServer();

        foreach (IConfiguration config in new IConfiguration[]
                 {
                     new ConfigurationBuilder().Build(),
                     new ConfigurationBuilder()
                         .AddInMemoryCollection(new Dictionary<string, string?>
                         {
                             ["Modules:jinrai.security.clamav:Enabled"] = "false",
                             ["Modules:jinrai.security.clamav:Settings:Host"] = "127.0.0.1",
                             ["Modules:jinrai.security.clamav:Settings:Port"] = clamd.Port.ToString(),
                         })
                         .Build(),
                 })
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IFtpEventHookDispatcher, FtpEventHookDispatcher>();

            JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
                [new ClamAvModule()],
                services,
                config,
                NullLogger.Instance);

            loadResult.Registry.GetModule(ClamAvModule.ModuleId)?.State.Should().Be(ModuleState.Disabled);
            loadResult.EnabledModules.Should().BeEmpty();

            using ServiceProvider sp = services.BuildServiceProvider();
            sp.GetServices<IFtpEventHook>().Should().BeEmpty();
            sp.GetService<IClamAvClient>().Should().BeNull();

            var dispatcher = sp.GetRequiredService<IFtpEventHookDispatcher>();
            HookResult verifyRes = await dispatcher.DispatchUploadVerifyAsync(
                CreateInMemoryVerifyContext("/safe.bin", "payload"u8.ToArray()));
            verifyRes.Allow.Should().BeTrue();
        }

        clamd.ConnectionCount.Should().Be(0);
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_006_IpcCommitIntegration_CleanCommits_InfectedAndDownFailCloseDeleteTempFile]
    /// <see cref="JinraiModuleLoader"/> で有効化した ClamAV モジュールを <see cref="EngineIpcService"/> に接続し、Clean 配置・検知拒否時一時ファイル削除・<c>clamd</c> 停止時 <c>FailClose</c> 拒否を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CLAMAV_006_IpcCommitIntegration_CleanCommits_InfectedAndDownFailCloseDeleteTempFile()
    {
        await using var clamd = new MockClamdServer();
        var audit = new RecordingAuditLogService();

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.security.clamav:Enabled"] = "true",
                ["Modules:jinrai.security.clamav:Settings:Host"] = "127.0.0.1",
                ["Modules:jinrai.security.clamav:Settings:Port"] = clamd.Port.ToString(),
                ["Modules:jinrai.security.clamav:Settings:FailurePolicy"] = "FailClose",
                ["Modules:jinrai.security.clamav:Settings:TimeoutSeconds"] = "5",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IAuditLogService>(audit);
        services.AddSingleton<IFtpEventHookDispatcher, FtpEventHookDispatcher>();

        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
            [new ClamAvModule()],
            services,
            config,
            NullLogger.Instance);

        loadResult.Registry.GetModule(ClamAvModule.ModuleId)?.State.Should().Be(ModuleState.Enabled);
        loadResult.EnabledModules.Should().ContainSingle(m => m.Manifest.Id == ClamAvModule.ModuleId);

        using ServiceProvider sp = services.BuildServiceProvider();
        var dispatcher = sp.GetRequiredService<IFtpEventHookDispatcher>();

        Guid userId = Guid.NewGuid();
        Directory.CreateDirectory(_tempRoot);
        LocalStorageProvider provider = LocalStorageProvider.Create(_tempRoot).Value!;
        var vfsContext = new SingleMountVfsContextProvider(Guid.NewGuid(), userId, provider);
        var sessionManager = new InMemorySessionManager(new StubAuthenticator(userId));

        var ipc = new EngineIpcService(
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

        AuthenticateResponse login = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-clam",
                Username = "alice",
                Password = "secret",
                ClientIp = "198.51.100.30",
                ClientPort = 52000,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());
        login.Status.Code.Should().Be(ProtoErrorCode.Ok);
        string sessionToken = login.SessionToken;

        // 1) Clean ファイル -> 本番 VFS パスへ確定配置
        byte[] cleanBytes = Encoding.UTF8.GetBytes("Clean upload body");
        CommitWriteResponse cleanCommit = await ExecuteUploadAsync(ipc, sessionToken, "tx-clean", "/clean.txt", cleanBytes);
        cleanCommit.Status.Code.Should().Be(ProtoErrorCode.Ok);
        File.Exists(Path.Combine(_tempRoot, "clean.txt")).Should().BeTrue();
        File.ReadAllBytes(Path.Combine(_tempRoot, "clean.txt")).Should().Equal(cleanBytes);

        // 2) マルウェア検知パターン（ホスト AV 非反応マーカー）-> 拒否・本番未配置・一時ファイル削除・監査ログ記録
        CommitWriteResponse infectedCommit = await ExecuteUploadAsync(
            ipc,
            sessionToken,
            "tx-infected",
            "/infected.bin",
            MockClamdServer.SyntheticMalwareBytes);
        infectedCommit.Status.Code.Should().Be(ProtoErrorCode.AccessDenied);
        infectedCommit.Status.DebugMessage.Should().Contain("Jinrai.Synthetic.Malware");
        File.Exists(Path.Combine(_tempRoot, "infected.bin")).Should().BeFalse();
        Directory.EnumerateFiles(_tempRoot, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Should().Equal("clean.txt");
        audit.Entries.Should().Contain(e => e.Action == "UploadVerifyDenied" && e.TargetResource == "/infected.bin" && e.Result == "Denied");

        // 3) clamd 停止中 + FailClose -> InternalError (451)・本番未配置・一時ファイル削除
        await clamd.StopAsync();
        CommitWriteResponse downCommit = await ExecuteUploadAsync(
            ipc,
            sessionToken,
            "tx-down",
            "/down.txt",
            "should not commit while clamd is down"u8.ToArray());
        downCommit.Status.Code.Should().Be(ProtoErrorCode.InternalError);
        downCommit.Status.DebugMessage.Should().Contain("virus scan service unavailable");
        File.Exists(Path.Combine(_tempRoot, "down.txt")).Should().BeFalse();
        Directory.EnumerateFiles(_tempRoot, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Should().Equal("clean.txt");
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_007_HealthEndpoint_RejectsUnauthenticated_AndReturnsReachableVersionForAuthenticated]
    /// <c>GET /api/v1/modules/clamav/health</c> が未認証アクセスを 401 で拒否し、認証済み管理者へ <c>reachable</c> およびバージョン情報を返すことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CLAMAV_007_HealthEndpoint_RejectsUnauthenticated_AndReturnsReachableVersionForAuthenticated()
    {
        await using var clamd = new MockClamdServer
        {
            VersionResponse = "ClamAV 1.4.1/27500/MockHealth",
        };
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Modules:jinrai.security.clamav:Enabled"] = "true",
            ["Modules:jinrai.security.clamav:Settings:Host"] = "127.0.0.1",
            ["Modules:jinrai.security.clamav:Settings:Port"] = clamd.Port.ToString(),
            ["Modules:jinrai.security.clamav:Settings:FailurePolicy"] = "FailClose",
            ["Modules:jinrai.security.clamav:Settings:TimeoutSeconds"] = "5",
        });

        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
            [new ClamAvModule()],
            builder.Services,
            builder.Configuration,
            NullLogger.Instance);
        builder.Services.AddSingleton<IJinraiModuleRegistry>(loadResult.Registry);
        builder.Services.AddJinraiFtpdManagementApi();

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        app.UseJinraiFtpdManagementApi();
        loadResult.MapAllEndpoints(app, NullLogger.Instance);
        await app.StartAsync();

        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string token = sessions.CreateSession(Guid.CreateVersion7(), "admin1", "SuperAdmin").Token;

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            // 1) 未認証アクセス -> 401
            HttpResponseMessage unauthResp = await http.GetAsync(ClamAvModule.HealthEndpointPath);
            unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // 2) 認証済みかつ clamd 稼働中 -> reachable: true & Version 取得（IP/ポート非露出）
            using (var req = new HttpRequestMessage(HttpMethod.Get, ClamAvModule.HealthEndpointPath))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                HttpResponseMessage okResp = await http.SendAsync(req);
                okResp.StatusCode.Should().Be(HttpStatusCode.OK);

                string rawJson = await okResp.Content.ReadAsStringAsync();
                rawJson.Should().NotContain(clamd.Port.ToString());
                rawJson.Should().NotContain("127.0.0.1");

                ClamAvHealthResponse? payload = await okResp.Content.ReadFromJsonAsync<ClamAvHealthResponse>();
                payload.Should().NotBeNull();
                payload!.Reachable.Should().BeTrue();
                payload.Version.Should().Be("ClamAV 1.4.1/27500/MockHealth");
                payload.EndpointType.Should().Be("Tcp");
                payload.FailurePolicy.Should().Be("FailClose");
            }

            // 3) clamd 停止後 -> 200 OK かつ reachable: false
            await clamd.StopAsync();
            using (var req2 = new HttpRequestMessage(HttpMethod.Get, ClamAvModule.HealthEndpointPath))
            {
                req2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                HttpResponseMessage downResp = await http.SendAsync(req2);
                downResp.StatusCode.Should().Be(HttpStatusCode.OK);

                ClamAvHealthResponse? payload2 = await downResp.Content.ReadFromJsonAsync<ClamAvHealthResponse>();
                payload2.Should().NotBeNull();
                payload2!.Reachable.Should().BeFalse();
                payload2.Version.Should().BeNull();
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_008_StartupLifecycle_UnreachableClamdDoesNotBlockStart]
    /// 起動時に <c>clamd</c> が停止中でも <see cref="ClamAvModule.StartAsync"/> が例外を送出せず設定サマリと警告ログを出力して完了することを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CLAMAV_008_StartupLifecycle_UnreachableClamdDoesNotBlockStart()
    {
        int unusedPort = AllocateUnusedLoopbackPort();
        var logger = new ListLogger<ClamAvModule>();
        var module = new ClamAvModule(logger);

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.security.clamav:Enabled"] = "true",
                ["Modules:jinrai.security.clamav:Settings:Host"] = "127.0.0.1",
                ["Modules:jinrai.security.clamav:Settings:Port"] = unusedPort.ToString(),
                ["Modules:jinrai.security.clamav:Settings:FailurePolicy"] = "FailClose",
                ["Modules:jinrai.security.clamav:Settings:TimeoutSeconds"] = "2",
            })
            .Build();

        var services = new ServiceCollection();
        JinraiModuleLoader.LoadAndConfigure([module], services, config, NullLogger.Instance);

        Func<Task> startAct = () => module.StartAsync(CancellationToken.None);
        await startAct.Should().NotThrowAsync();

        logger.Entries.Should().Contain(e => e.Level == LogLevel.Information && e.Message.Contains("ClamAvModule started"));
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("unreachable"));
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_009_MalwareNotification_DispatchesToChannelsAndCoreBridge_AndIsolatesChannelFailure]
    /// マルウェア検知時に <see cref="INotificationChannel"/>・<see cref="CoreNotificationChannelBridge"/>・<see cref="WebhookNotificationChannel"/> へ <c>MalwareDetected</c> が送信され、Clean 時未送信・例外隔離・クールダウンが機能することを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CLAMAV_009_MalwareNotification_DispatchesToChannelsAndCoreBridge_AndIsolatesChannelFailure()
    {
        await using var clamd = new MockClamdServer();

        var recordingChannel = new RecordingNotificationChannel();
        var throwingChannel = new ThrowingNotificationChannel();

        var webhookStub = new StubNotificationWebhookTransport();
        var emailStub = new StubNotificationEmailTransport();
        var coreNotifyService = new EventNotificationService(
            webhookStub,
            emailStub,
            TimeProvider.System,
            NullLogger<EventNotificationService>.Instance);
        coreNotifyService.UpdateConfiguration(new NotificationRuntimeConfiguration(
            ServerName: "JinraiFTPD-Test",
            CooldownSeconds: 300,
            WebhookEnabled: true,
            WebhookType: NotificationWebhookTypes.GenericJson,
            WebhookUrl: "https://hooks.example.test/clamav"));

        using var cts = new CancellationTokenSource();
        await coreNotifyService.StartAsync(cts.Token);

        try
        {
            var bridge = new CoreNotificationChannelBridge(coreNotifyService);
            var options = new ClamAvOptions
            {
                Host = "127.0.0.1",
                Port = clamd.Port,
                FailurePolicy = HookFailurePolicy.FailClose,
                TimeoutSeconds = 5,
            };

            var hook = new ClamAvFtpEventHook(
                options,
                new ClamAvClient(options),
                NullLogger<ClamAvFtpEventHook>.Instance,
                [throwingChannel, recordingChannel, bridge]);

            // 1) Clean ファイル時はマルウェア通知を発行しないこと
            HookResult cleanRes = await hook.OnUploadVerifyAsync(
                CreateInMemoryVerifyContext("/clean.txt", "safe content"u8.ToArray()),
                CancellationToken.None);
            cleanRes.Allow.Should().BeTrue();
            recordingChannel.Events.Should().BeEmpty();
            webhookStub.Payloads.Should().BeEmpty();

            // 2) EICAR（メモリ上のみ）検知時は通知例外を隔離しつつ 550 拒否を返し、各チャネルへメタデータ付きで通知すること
            byte[] eicarBytes = MockClamdServer.CreateEicarTestBytes();
            HookResult infectedRes = await hook.OnUploadVerifyAsync(
                CreateInMemoryVerifyContext("/quarantine/eicar.bin", eicarBytes),
                CancellationToken.None);
            infectedRes.Allow.Should().BeFalse();
            infectedRes.FtpStatusCode.Should().Be(550);

            recordingChannel.Events.Should().ContainSingle();
            ContractsNotificationEvent evt = recordingChannel.Events[0];
            evt.EventType.Should().Be(ClamAvFtpEventHook.MalwareDetectedEventType);
            evt.Level.Should().Be(NotificationLevel.Critical);
            evt.Metadata.Should().NotBeNull();
            evt.Metadata!["username"].Should().Be("alice");
            evt.Metadata["remoteIp"].Should().Be("198.51.100.1");
            evt.Metadata["virtualPath"].Should().Be("/quarantine/eicar.bin");
            evt.Metadata["threatName"].Should().Be("Eicar-Test-Signature");
            evt.Metadata.Should().ContainKey("timestampUtc");
            evt.Message.Should().NotContain(clamd.Port.ToString());
            evt.Message.Should().NotContain("127.0.0.1");

            // 同一 remoteIp + threatName で再検知しても CoreNotificationChannelBridge のクールダウンにより Webhook 再送は抑止されること
            await hook.OnUploadVerifyAsync(
                CreateInMemoryVerifyContext("/quarantine/eicar2.bin", eicarBytes),
                CancellationToken.None);

            DateTime deadline = DateTime.UtcNow.AddSeconds(3);
            while (webhookStub.Payloads.IsEmpty && DateTime.UtcNow < deadline)
            {
                await Task.Delay(20);
            }

            await Task.Delay(60);
            webhookStub.Payloads.Should().ContainSingle();
            using (JsonDocument doc = JsonDocument.Parse(webhookStub.Payloads.First()))
            {
                doc.RootElement.GetProperty("eventType").GetString().Should().Be("MalwareDetected");
                doc.RootElement.GetProperty("severity").GetString().Should().Be("Critical");
                doc.RootElement.GetProperty("message").GetString().Should().Contain("Eicar-Test-Signature");
            }

            // 3) WebhookNotificationChannel 側も既定 Events で MalwareDetected を配送し、明示フィルタ時は抑止すること
            var sentRequests = new List<string>();
            var httpHandler = new StubHttpMessageHandler(req =>
            {
                sentRequests.Add(req.RequestUri!.ToString());
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            var defaultWebhookChannel = new WebhookNotificationChannel(
                new WebhookNotificationOptions { WebhookUrl = "https://hooks.example.test/default" },
                new StubHttpClientFactory(httpHandler),
                NullLogger<WebhookNotificationChannel>.Instance);
            (await defaultWebhookChannel.SendAsync(evt)).Succeeded.Should().BeTrue();
            sentRequests.Should().ContainSingle();

            var filteredOutWebhookChannel = new WebhookNotificationChannel(
                new WebhookNotificationOptions { WebhookUrl = "https://hooks.example.test/filtered", Events = ["PostLogin"] },
                new StubHttpClientFactory(httpHandler),
                NullLogger<WebhookNotificationChannel>.Instance);
            (await filteredOutWebhookChannel.SendAsync(evt)).Succeeded.Should().BeTrue();
            sentRequests.Should().ContainSingle();
        }
        finally
        {
            await coreNotifyService.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// [UT_MOD_CLAMAV_010_IpcCommitIntegration_NotificationFailureDoesNotPreventDenyCleanupOrAudit]
    /// 通知チャネルが例外を送出しても、IPC コミット経路での <c>550</c> 拒否・一時ファイル削除・監査ログ記録が妨げられないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_CLAMAV_010_IpcCommitIntegration_NotificationFailureDoesNotPreventDenyCleanupOrAudit()
    {
        await using var clamd = new MockClamdServer();
        var audit = new RecordingAuditLogService();
        var recordingChannel = new RecordingNotificationChannel();
        var throwingChannel = new ThrowingNotificationChannel();

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.security.clamav:Enabled"] = "true",
                ["Modules:jinrai.security.clamav:Settings:Host"] = "127.0.0.1",
                ["Modules:jinrai.security.clamav:Settings:Port"] = clamd.Port.ToString(),
                ["Modules:jinrai.security.clamav:Settings:FailurePolicy"] = "FailClose",
                ["Modules:jinrai.security.clamav:Settings:TimeoutSeconds"] = "5",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IAuditLogService>(audit);
        services.AddSingleton<INotificationChannel>(throwingChannel);
        services.AddSingleton<INotificationChannel>(recordingChannel);
        services.AddSingleton<IFtpEventHookDispatcher, FtpEventHookDispatcher>();

        JinraiModuleLoader.LoadAndConfigure([new ClamAvModule()], services, config, NullLogger.Instance);
        using ServiceProvider sp = services.BuildServiceProvider();
        var dispatcher = sp.GetRequiredService<IFtpEventHookDispatcher>();

        Guid userId = Guid.NewGuid();
        Directory.CreateDirectory(_tempRoot);
        LocalStorageProvider provider = LocalStorageProvider.Create(_tempRoot).Value!;
        var ipc = new EngineIpcService(
            new InMemorySessionManager(new StubAuthenticator(userId)),
            new SingleMountVfsContextProvider(Guid.NewGuid(), userId, provider),
            new VfsPathNormalizer(),
            new AclEvaluator(),
            new VfsService(),
            new QuotaCalculator(),
            new HandleTable(),
            new EngineEventHub(),
            NullLogger<EngineIpcService>.Instance,
            hookDispatcher: dispatcher);

        AuthenticateResponse login = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-clam",
                Username = "alice",
                Password = "secret",
                ClientIp = "198.51.100.40",
                ClientPort = 52400,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());

        CommitWriteResponse commitRes = await ExecuteUploadAsync(
            ipc,
            login.SessionToken,
            "tx-notify-fail",
            "/malware-notify.bin",
            MockClamdServer.SyntheticMalwareBytes);

        commitRes.Status.Code.Should().Be(ProtoErrorCode.AccessDenied);
        commitRes.Status.DebugMessage.Should().Contain("Jinrai.Synthetic.Malware");
        File.Exists(Path.Combine(_tempRoot, "malware-notify.bin")).Should().BeFalse();
        Directory.EnumerateFiles(_tempRoot, "*", SearchOption.AllDirectories).Should().BeEmpty();
        audit.Entries.Should().Contain(e => e.Action == "UploadVerifyDenied" && e.TargetResource == "/malware-notify.bin" && e.Result == "Denied");
        recordingChannel.Events.Should().ContainSingle(e => e.EventType == ClamAvFtpEventHook.MalwareDetectedEventType);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private static FtpUploadVerifyContext CreateInMemoryVerifyContext(string virtualPath, byte[] data) =>
        new(
            SessionId: "sess-1",
            Username: "alice",
            RemoteIp: "198.51.100.1",
            VirtualPath: virtualPath,
            FileSizeBytes: data.Length,
            TransferId: "tx-mem",
            StagingFilePath: null,
            ReadStreamFactory: () => new MemoryStream(data, writable: false));

    private static async Task<CommitWriteResponse> ExecuteUploadAsync(
        EngineIpcService ipc,
        string sessionToken,
        string transferId,
        string targetPath,
        byte[] payload)
    {
        OpenWriteResponse openRes = await ipc.OpenWrite(
            new OpenWriteRequest
            {
                EngineId = "eng-clam",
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
                EngineId = "eng-clam",
                SessionToken = sessionToken,
                WriteHandle = openRes.WriteHandle,
                Offset = 0,
                Data = ByteString.CopyFrom(payload),
            }),
            new TestServerCallContext());
        writeRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        return await ipc.CommitWrite(
            new CommitWriteRequest
            {
                EngineId = "eng-clam",
                SessionToken = sessionToken,
                WriteHandle = openRes.WriteHandle,
                IdempotencyKey = $"idem-{transferId}",
            },
            new TestServerCallContext());
    }

    private static int AllocateUnusedLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate JinraiFTPD repository root.");
    }

    private sealed class RecordingAuditLogService : IAuditLogService
    {
        public List<AuditLogEntryInput> Entries { get; } = [];

        public Task RecordAsync(AuditLogEntryInput entry, CancellationToken ct = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }

        public Task<VfsResult<bool>> VerifyIntegrityAsync(CancellationToken ct = default)
            => Task.FromResult(VfsResult<bool>.Success(true));
    }

    private sealed class StubAuthenticator(Guid userId) : IUserAuthenticator
    {
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default)
        {
            if (password != "secret")
            {
                return Task.FromResult(VfsResult<AuthenticatedUser>.Failure(CoreErrorCode.AuthInvalidCredentials, "Invalid credentials."));
            }

            return Task.FromResult(VfsResult<AuthenticatedUser>.Success(
                new AuthenticatedUser(userId, username, new VirtualPath("/"), 0, [])));
        }
    }

    private sealed class SingleMountVfsContextProvider(Guid mountId, Guid ownerUserId, IStorageProvider provider) : IVfsContextProvider
    {
        private readonly MountContext _mount = new(
            MountId: mountId,
            VirtualPath: new VirtualPath("/"),
            IsReadOnly: false,
            IsEnabled: true,
            StorageProvider: provider,
            OwnerUserId: ownerUserId);

        public Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<MountContext>>([_mount]);

        public Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AclEntryRule>>([]);

        public Task<QuotaDefinition?> GetEffectiveQuotaAsync(Guid userId, IReadOnlyList<Guid> groupIds, Guid targetMountId, CancellationToken ct = default)
            => Task.FromResult<QuotaDefinition?>(null);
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

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, formatter(state, exception)));
        }
    }

    private sealed class RecordingNotificationChannel : INotificationChannel
    {
        public string ChannelId => "test.recording.channel";
        public string DisplayName => "Test Recording Channel";
        public List<ContractsNotificationEvent> Events { get; } = [];

        public Task<NotificationSendResult> SendAsync(ContractsNotificationEvent notification, CancellationToken cancellationToken = default)
        {
            Events.Add(notification);
            return Task.FromResult(NotificationSendResult.Ok());
        }
    }

    private sealed class ThrowingNotificationChannel : INotificationChannel
    {
        public string ChannelId => "test.throwing.channel";
        public string DisplayName => "Test Throwing Channel";

        public Task<NotificationSendResult> SendAsync(ContractsNotificationEvent notification, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Simulated notification delivery error");
    }

    private sealed class StubNotificationWebhookTransport : INotificationWebhookTransport
    {
        public ConcurrentQueue<string> Payloads { get; } = new();

        public Task<NotificationDispatchResult> PostJsonAsync(string url, string payloadJson, CancellationToken ct = default)
        {
            Payloads.Enqueue(payloadJson);
            return Task.FromResult(new NotificationDispatchResult(true, "OK"));
        }
    }

    private sealed class StubNotificationEmailTransport : INotificationEmailTransport
    {
        public Task<NotificationDispatchResult> SendAsync(SmtpEmailMessage message, CancellationToken ct = default)
            => Task.FromResult(new NotificationDispatchResult(true, "OK"));
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
