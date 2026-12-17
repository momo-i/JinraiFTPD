// ============================================================================
// ファイル名 : EngineIpcHookIntegrationTests.cs
// 機能概要   : EngineIpcService と FtpEventHookDispatcher の接続（認証・アップロード・削除フック）を検証するテスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

using System.Text;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Engine.Ipc.Hooks;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;
using JinraiFTPD.Vfs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ProtoErrorCode = JinraiFTPD.Contracts.Ipc.V1.ErrorCode;
using ProtoWriteMode = JinraiFTPD.Contracts.Ipc.V1.WriteMode;
using CoreErrorCode = JinraiFTPD.Core.ErrorCode;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [EngineIpcHookIntegrationTests] <see cref="EngineIpcService"/> におけるログイン・アップロード・削除の各 Pre/Post フック連携を検証します。
/// </summary>
public sealed class EngineIpcHookIntegrationTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_hook_ipc_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_HOOK_IPC_001_PreLoginDenyBlocksAuth_AllowInvokesPostLogin]
    /// PreLogin 拒否時に認証処理を実行せず拒否を返し、許可時は認証成否にかかわらず PostLogin が呼ばれることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_IPC_001_PreLoginDenyBlocksAuth_AllowInvokesPostLogin()
    {
        var hook = new RecordingFtpEventHook();
        Guid userId = Guid.NewGuid();
        var auth = new StubAuthenticator(userId);
        EngineIpcService ipc = CreateIpcService(hook, auth, userId, out _);

        hook.PreLoginOverride = ctx =>
            ctx.Username == "blocked"
                ? HookResult.Deny(530, "Login blocked by hook.")
                : HookResult.Ok();

        // 1) PreLogin 拒否
        AuthenticateResponse denied = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = "blocked",
                Password = "secret",
                ClientIp = "198.51.100.1",
                ClientPort = 51000,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());

        denied.Status.Code.Should().Be(ProtoErrorCode.AuthInvalidCredentials);
        denied.Status.DebugMessage.Should().Contain("Login blocked by hook.");
        auth.CallCount.Should().Be(0);
        hook.PostLogins.Should().BeEmpty();

        // 2) PreLogin 許可・認証失敗 -> PostLogin(Succeeded = false)
        AuthenticateResponse badPass = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = "alice",
                Password = "wrong",
                ClientIp = "198.51.100.2",
                ClientPort = 51001,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());

        badPass.Status.Code.Should().Be(ProtoErrorCode.AuthInvalidCredentials);
        auth.CallCount.Should().Be(1);
        hook.PostLogins.Should().ContainSingle(x => x.Username == "alice" && !x.Succeeded && x.SessionId == null);

        // 3) PreLogin 許可・認証成功 -> PostLogin(Succeeded = true, SessionId != null)
        AuthenticateResponse ok = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = "alice",
                Password = "secret",
                ClientIp = "198.51.100.2",
                ClientPort = 51002,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());

        ok.Status.Code.Should().Be(ProtoErrorCode.Ok);
        ok.SessionToken.Should().NotBeNullOrWhiteSpace();
        hook.PostLogins.Should().HaveCount(2);
        hook.PostLogins[1].Succeeded.Should().BeTrue();
        hook.PostLogins[1].SessionId.Should().Be(ok.SessionToken);
    }

    /// <summary>
    /// [UT_HOOK_IPC_002_UploadAndDeleteHooks_BlockWhenDeniedAndInvokePostWhenAllowed]
    /// PreUpload / PreDelete 拒否時に実ファイル作成・削除が行われず、許可時は PostUpload / PostDelete が呼ばれることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_IPC_002_UploadAndDeleteHooks_BlockWhenDeniedAndInvokePostWhenAllowed()
    {
        var hook = new RecordingFtpEventHook();
        Guid userId = Guid.NewGuid();
        var auth = new StubAuthenticator(userId);
        EngineIpcService ipc = CreateIpcService(hook, auth, userId, out string storageRoot);

        AuthenticateResponse login = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = "alice",
                Password = "secret",
                ClientIp = "198.51.100.5",
                ClientPort = 52000,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());
        string sessionToken = login.SessionToken;

        // 1) PreUpload 拒否 -> WriteHandle 発行されない
        hook.PreUploadOverride = ctx =>
            ctx.VirtualPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? HookResult.Deny(553, "Executable upload prohibited.")
                : HookResult.Ok();

        OpenWriteResponse deniedWrite = await ipc.OpenWrite(
            new OpenWriteRequest
            {
                EngineId = "eng-1",
                SessionToken = sessionToken,
                TransferId = "tx-deny",
                CurrentVirtualCwd = "/",
                TargetPath = "/malware.exe",
                Mode = ProtoWriteMode.Overwrite,
                ResumeOffset = 0,
            },
            new TestServerCallContext());

        deniedWrite.Status.Code.Should().Be(ProtoErrorCode.PathInvalid);
        deniedWrite.Status.DebugMessage.Should().Contain("Executable upload prohibited.");
        File.Exists(Path.Combine(storageRoot, "malware.exe")).Should().BeFalse();

        // 2) PreUpload 許可 -> OpenWrite -> WriteFile -> CommitWrite -> PostUpload
        OpenWriteResponse openWrite = await ipc.OpenWrite(
            new OpenWriteRequest
            {
                EngineId = "eng-1",
                SessionToken = sessionToken,
                TransferId = "tx-allow",
                CurrentVirtualCwd = "/",
                TargetPath = "/report.txt",
                Mode = ProtoWriteMode.Overwrite,
                ResumeOffset = 0,
            },
            new TestServerCallContext());
        openWrite.Status.Code.Should().Be(ProtoErrorCode.Ok);

        byte[] payload = Encoding.UTF8.GetBytes("JinraiFTPD Hook Payload");
        var chunkReader = new SingleChunkStreamReader(new WriteFileRequest
        {
            EngineId = "eng-1",
            SessionToken = sessionToken,
            WriteHandle = openWrite.WriteHandle,
            Offset = 0,
            Data = ByteString.CopyFrom(payload),
        });
        WriteFileResponse writeResp = await ipc.WriteFile(chunkReader, new TestServerCallContext());
        writeResp.Status.Code.Should().Be(ProtoErrorCode.Ok);

        CommitWriteResponse commitResp = await ipc.CommitWrite(
            new CommitWriteRequest
            {
                EngineId = "eng-1",
                SessionToken = sessionToken,
                WriteHandle = openWrite.WriteHandle,
                IdempotencyKey = "idem-1",
            },
            new TestServerCallContext());
        commitResp.Status.Code.Should().Be(ProtoErrorCode.Ok);

        hook.PostUploads.Should().ContainSingle();
        FtpTransferContext postUp = hook.PostUploads[0];
        postUp.VirtualPath.Should().Be("/report.txt");
        postUp.Username.Should().Be("alice");
        postUp.RemoteIp.Should().Be("198.51.100.5");
        postUp.FileSizeBytes.Should().Be(payload.Length);
        postUp.TransferId.Should().Be("tx-allow");
        postUp.Succeeded.Should().BeTrue();

        // 3) PreDelete 拒否 -> ファイルが削除されないこと
        hook.PreDeleteOverride = _ => HookResult.Deny(550, "Deletion locked by policy.");
        DeleteEntryResponse deniedDel = await ipc.DeleteEntry(
            new DeleteEntryRequest
            {
                EngineId = "eng-1",
                SessionToken = sessionToken,
                CurrentVirtualCwd = "/",
                TargetPath = "/report.txt",
                DirectoryOnly = false,
            },
            new TestServerCallContext());

        deniedDel.Status.Code.Should().Be(ProtoErrorCode.AccessDenied);
        deniedDel.Status.DebugMessage.Should().Contain("Deletion locked by policy.");
        File.Exists(Path.Combine(storageRoot, "report.txt")).Should().BeTrue();
        hook.PostDeletes.Should().BeEmpty();

        // 4) PreDelete 許可 -> 削除され PostDelete(Succeeded = true) が呼ばれること
        hook.PreDeleteOverride = null;
        DeleteEntryResponse allowedDel = await ipc.DeleteEntry(
            new DeleteEntryRequest
            {
                EngineId = "eng-1",
                SessionToken = sessionToken,
                CurrentVirtualCwd = "/",
                TargetPath = "/report.txt",
                DirectoryOnly = false,
            },
            new TestServerCallContext());

        allowedDel.Status.Code.Should().Be(ProtoErrorCode.Ok);
        File.Exists(Path.Combine(storageRoot, "report.txt")).Should().BeFalse();
        hook.PostDeletes.Should().ContainSingle(d => d.VirtualPath == "/report.txt" && d.Succeeded);
    }

    /// <summary>
    /// [UT_HOOK_IPC_003_UploadVerifyDeny_BlocksCommitDeletesTempFileAndRecordsAudit]
    /// <c>OnUploadVerifyAsync</c> が <see cref="HookResult.Deny"/> を返した際、最終 VFS パスへ配置されず一時ファイルも完全削除され、監査ログと失敗結果が返ることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_IPC_003_UploadVerifyDeny_BlocksCommitDeletesTempFileAndRecordsAudit()
    {
        var hook = new RecordingFtpEventHook();
        var auditStub = new RecordingAuditLogService();
        var services = new ServiceCollection();
        services.AddSingleton<IAuditLogService>(auditStub);
        using ServiceProvider sp = services.BuildServiceProvider();

        Guid userId = Guid.NewGuid();
        var auth = new StubAuthenticator(userId);
        EngineIpcService ipc = CreateIpcService(hook, auth, userId, out string storageRoot, sp.GetRequiredService<IServiceScopeFactory>());

        AuthenticateResponse login = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = "alice",
                Password = "secret",
                ClientIp = "198.51.100.10",
                ClientPort = 52100,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());

        string inspectedContent = string.Empty;
        hook.UploadVerifyOverride = (ctx, _) =>
        {
            using Stream s = ctx.OpenReadStream();
            using var reader = new StreamReader(s, Encoding.UTF8);
            inspectedContent = reader.ReadToEnd();
            return Task.FromResult(HookResult.Deny(550, "Malware detected"));
        };

        OpenWriteResponse openRes = await ipc.OpenWrite(
            new OpenWriteRequest
            {
                EngineId = "eng-1",
                SessionToken = login.SessionToken,
                TransferId = "tx-infected-1",
                CurrentVirtualCwd = "/",
                TargetPath = "/infected.bin",
                Mode = ProtoWriteMode.Overwrite,
                ResumeOffset = 0,
            },
            new TestServerCallContext());
        openRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        byte[] eicarLikePayload = "MALICIOUS-SAMPLE-PAYLOAD"u8.ToArray();
        WriteFileResponse writeRes = await ipc.WriteFile(
            new SingleChunkStreamReader(new WriteFileRequest
            {
                EngineId = "eng-1",
                SessionToken = login.SessionToken,
                WriteHandle = openRes.WriteHandle,
                Offset = 0,
                Data = ByteString.CopyFrom(eicarLikePayload),
            }),
            new TestServerCallContext());
        writeRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        CommitWriteResponse commitRes = await ipc.CommitWrite(
            new CommitWriteRequest
            {
                EngineId = "eng-1",
                SessionToken = login.SessionToken,
                WriteHandle = openRes.WriteHandle,
                IdempotencyKey = "idem-infected-1",
            },
            new TestServerCallContext());

        inspectedContent.Should().Be("MALICIOUS-SAMPLE-PAYLOAD");
        hook.UploadVerifyContexts.Should().ContainSingle(v =>
            v.VirtualPath == "/infected.bin"
            && v.FileSizeBytes == eicarLikePayload.Length
            && v.Username == "alice"
            && v.RemoteIp == "198.51.100.10");

        commitRes.Status.Code.Should().Be(ProtoErrorCode.AccessDenied);
        commitRes.Status.DebugMessage.Should().Contain("Malware detected");
        File.Exists(Path.Combine(storageRoot, "infected.bin")).Should().BeFalse();
        Directory.GetFiles(storageRoot, "*", SearchOption.AllDirectories).Should().BeEmpty();

        hook.PostUploads.Should().ContainSingle(p => p.VirtualPath == "/infected.bin" && !p.Succeeded);
        auditStub.Entries.Should().ContainSingle(e =>
            e.Action == "UploadVerifyDenied"
            && e.ActorId == "alice"
            && e.SourceIp == "198.51.100.10"
            && e.TargetResource == "/infected.bin"
            && e.Result == "Denied");
    }

    /// <summary>
    /// [UT_HOOK_IPC_004_UploadVerifyFailCloseExceptionAndTimeout_BlocksCommitAndDeletesTempFile]
    /// <c>OnUploadVerifyAsync</c> が <see cref="HookFailurePolicy.FailClose"/> で例外またはタイムアウトを起こした際も、本番配置されず一時ファイルが完全削除されることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_IPC_004_UploadVerifyFailCloseExceptionAndTimeout_BlocksCommitAndDeletesTempFile()
    {
        var hook = new RecordingFtpEventHook
        {
            FailurePolicyOverride = HookFailurePolicy.FailClose,
            TimeoutOverride = TimeSpan.FromMilliseconds(40),
        };
        Guid userId = Guid.NewGuid();
        var auth = new StubAuthenticator(userId);
        EngineIpcService ipc = CreateIpcService(hook, auth, userId, out string storageRoot);

        AuthenticateResponse login = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = "alice",
                Password = "secret",
                ClientIp = "198.51.100.11",
                ClientPort = 52101,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());

        // 1) 例外発生 (FailClose -> 451 / InternalError, 一時ファイル削除)
        hook.UploadVerifyOverride = (_, _) => throw new InvalidOperationException("ClamAV socket error");
        CommitWriteResponse exCommit = await ExecuteUploadAsync(ipc, login.SessionToken, "tx-ex", "/fail-ex.bin", "PAYLOAD-EX"u8.ToArray());
        exCommit.Status.Code.Should().Be(ProtoErrorCode.InternalError);
        File.Exists(Path.Combine(storageRoot, "fail-ex.bin")).Should().BeFalse();
        Directory.GetFiles(storageRoot, "*", SearchOption.AllDirectories).Should().BeEmpty();

        // 2) タイムアウト超過 (FailClose -> 451 / InternalError, 一時ファイル削除)
        hook.UploadVerifyOverride = async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return HookResult.Ok();
        };
        CommitWriteResponse toCommit = await ExecuteUploadAsync(ipc, login.SessionToken, "tx-to", "/fail-to.bin", "PAYLOAD-TO"u8.ToArray());
        toCommit.Status.Code.Should().Be(ProtoErrorCode.InternalError);
        File.Exists(Path.Combine(storageRoot, "fail-to.bin")).Should().BeFalse();
        Directory.GetFiles(storageRoot, "*", SearchOption.AllDirectories).Should().BeEmpty();
    }

    /// <summary>
    /// [UT_HOOK_IPC_005_UploadVerifyAllow_CommitsFileAndInvokesPostUpload]
    /// <c>OnUploadVerifyAsync</c> が <see cref="HookResult.Ok"/> を返した際は従来通り最終 VFS パスへ確定配置され、<c>OnPostUploadAsync</c> が呼ばれることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_IPC_005_UploadVerifyAllow_CommitsFileAndInvokesPostUpload()
    {
        var hook = new RecordingFtpEventHook();
        Guid userId = Guid.NewGuid();
        var auth = new StubAuthenticator(userId);
        EngineIpcService ipc = CreateIpcService(hook, auth, userId, out string storageRoot);

        AuthenticateResponse login = await ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = "alice",
                Password = "secret",
                ClientIp = "198.51.100.12",
                ClientPort = 52102,
                IsTls = true,
                Protocol = "ExplicitFTPS",
            },
            new TestServerCallContext());

        byte[] cleanData = "CLEAN-DOCUMENT-CONTENT"u8.ToArray();
        hook.UploadVerifyOverride = async (ctx, ct) =>
        {
            await using Stream s = ctx.OpenReadStream();
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms, ct);
            ms.ToArray().Should().Equal(cleanData);
            return HookResult.Ok();
        };

        CommitWriteResponse okCommit = await ExecuteUploadAsync(ipc, login.SessionToken, "tx-clean", "/clean.txt", cleanData);
        okCommit.Status.Code.Should().Be(ProtoErrorCode.Ok);
        okCommit.Entry.Should().NotBeNull();
        File.Exists(Path.Combine(storageRoot, "clean.txt")).Should().BeTrue();
        (await File.ReadAllBytesAsync(Path.Combine(storageRoot, "clean.txt"))).Should().Equal(cleanData);
        hook.PostUploads.Should().ContainSingle(p => p.VirtualPath == "/clean.txt" && p.Succeeded && p.FileSizeBytes == cleanData.Length);
    }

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
                Data = ByteString.CopyFrom(payload),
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

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private EngineIpcService CreateIpcService(
        IFtpEventHook hook,
        IUserAuthenticator authenticator,
        Guid ownerUserId,
        out string storageRoot,
        IServiceScopeFactory? scopeFactory = null)
    {
        storageRoot = _tempRoot;
        Directory.CreateDirectory(storageRoot);
        LocalStorageProvider provider = LocalStorageProvider.Create(storageRoot).Value!;
        var vfsContext = new SingleMountVfsContextProvider(Guid.NewGuid(), ownerUserId, provider);
        var sessionManager = new InMemorySessionManager(authenticator);
        var dispatcher = new FtpEventHookDispatcher([hook], NullLogger<FtpEventHookDispatcher>.Instance, scopeFactory);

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

    private sealed class RecordingFtpEventHook : IFtpEventHook
    {
        public string HookId => "test.recording.hook";
        public HookFailurePolicy FailurePolicy => FailurePolicyOverride;
        public TimeSpan Timeout => TimeoutOverride;
        public HookFailurePolicy FailurePolicyOverride { get; set; } = HookFailurePolicy.FailOpen;
        public TimeSpan TimeoutOverride { get; set; } = TimeSpan.FromSeconds(5);
        public Func<FtpLoginContext, HookResult>? PreLoginOverride { get; set; }
        public Func<FtpTransferContext, HookResult>? PreUploadOverride { get; set; }
        public Func<FtpUploadVerifyContext, CancellationToken, Task<HookResult>>? UploadVerifyOverride { get; set; }
        public Func<FtpPathContext, HookResult>? PreDeleteOverride { get; set; }

        public List<FtpLoginContext> PostLogins { get; } = [];
        public List<FtpUploadVerifyContext> UploadVerifyContexts { get; } = [];
        public List<FtpTransferContext> PostUploads { get; } = [];
        public List<FtpPathContext> PostDeletes { get; } = [];

        public Task<HookResult> OnPreLoginAsync(FtpLoginContext ctx, CancellationToken ct)
            => Task.FromResult(PreLoginOverride?.Invoke(ctx) ?? HookResult.Ok());

        public Task OnPostLoginAsync(FtpLoginContext ctx, CancellationToken ct)
        {
            PostLogins.Add(ctx);
            return Task.CompletedTask;
        }

        public Task<HookResult> OnPreUploadAsync(FtpTransferContext ctx, CancellationToken ct)
            => Task.FromResult(PreUploadOverride?.Invoke(ctx) ?? HookResult.Ok());

        public Task<HookResult> OnUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct)
        {
            UploadVerifyContexts.Add(ctx);
            return UploadVerifyOverride is not null
                ? UploadVerifyOverride(ctx, ct)
                : Task.FromResult(HookResult.Ok());
        }

        public Task OnPostUploadAsync(FtpTransferContext ctx, CancellationToken ct)
        {
            PostUploads.Add(ctx);
            return Task.CompletedTask;
        }

        public Task<HookResult> OnPreDeleteAsync(FtpPathContext ctx, CancellationToken ct)
            => Task.FromResult(PreDeleteOverride?.Invoke(ctx) ?? HookResult.Ok());

        public Task OnPostDeleteAsync(FtpPathContext ctx, CancellationToken ct)
        {
            PostDeletes.Add(ctx);
            return Task.CompletedTask;
        }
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
        public int CallCount { get; private set; }

        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default)
        {
            CallCount++;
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
}

