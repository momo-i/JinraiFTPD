using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Quota;
using VirtualFTP.Application.Vfs;
using VirtualFTP.Contracts.Ipc.V1;
using VirtualFTP.Core;
using VirtualFTP.Engine.Ipc;
using VirtualFTP.Storage.Local;
using VirtualFTP.Vfs;
using ProtoErrorCode = VirtualFTP.Contracts.Ipc.V1.ErrorCode;
using ProtoWriteMode = VirtualFTP.Contracts.Ipc.V1.WriteMode;

namespace VirtualFTP.IntegrationTests.Ipc;

public sealed class EngineIpcIntegrationTests : IAsyncLifetime
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"vftp_it_{Guid.NewGuid():N}");
    private readonly string _pipeName = $"VirtualFTP.Engine.Test.{Guid.NewGuid():N}";
    private readonly string _unixSocketPath = Path.Combine(Path.GetTempPath(), $"vftp_it_{Guid.NewGuid():N}.sock");

    private WebApplication? _app;
    private GrpcChannel? _channel;
    private EngineControlService.EngineControlServiceClient? _client;
    private LocalStorageProvider? _storageProvider;
    private EngineEventHub? _eventHub;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_tempRoot);
        _storageProvider = LocalStorageProvider.Create(_tempRoot).Value!;

        Guid userId = Guid.NewGuid();
        Guid mountId = Guid.NewGuid();

        var authenticator = new TestUserAuthenticator(userId);
        var vfsContext = new TestVfsContextProvider(mountId, userId, _storageProvider);

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(serverOptions =>
        {
            serverOptions.Limits.Http2.InitialStreamWindowSize = 1024 * 1024;
            serverOptions.Limits.Http2.InitialConnectionWindowSize = 4 * 1024 * 1024;

            if (OperatingSystem.IsWindows())
            {
                serverOptions.ListenNamedPipe(_pipeName, o => o.Protocols = HttpProtocols.Http2);
            }
            else
            {
                serverOptions.ListenUnixSocket(_unixSocketPath, o => o.Protocols = HttpProtocols.Http2);
            }
        });

        builder.Services.AddGrpc();
        builder.Services.AddSingleton<IUserAuthenticator>(authenticator);
        builder.Services.AddSingleton<ISessionManager, InMemorySessionManager>();
        builder.Services.AddSingleton<IVfsContextProvider>(vfsContext);
        builder.Services.AddSingleton<VfsPathNormalizer>();
        builder.Services.AddSingleton<AclEvaluator>();
        builder.Services.AddSingleton<VfsService>();
        builder.Services.AddSingleton<QuotaCalculator>();
        builder.Services.AddSingleton<HandleTable>();
        builder.Services.AddSingleton<EngineEventHub>();

        _app = builder.Build();
        _app.MapGrpcService<EngineIpcService>();
        await _app.StartAsync();

        _eventHub = _app.Services.GetRequiredService<EngineEventHub>();
        _channel = CreateTransportChannel();
        _client = new EngineControlService.EngineControlServiceClient(_channel);
    }

    public async Task DisposeAsync()
    {
        _channel?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        _storageProvider?.Dispose();
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }

            if (File.Exists(_unixSocketPath))
            {
                File.Delete(_unixSocketPath);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    [Fact]
    public async Task IT001_RegisterEngine_ValidatesProtocolMajorVersion()
    {
        RegisterEngineResponse ok = await _client!.RegisterEngineAsync(new RegisterEngineRequest
        {
            EngineId = "engine-it-1",
            ProtocolMajorVersion = 1,
            EngineVersion = "0.1.0",
            Pid = 1001,
        });

        ok.Status.Code.Should().Be(ProtoErrorCode.Ok);
        ok.ProtocolMajorVersion.Should().Be(1u);
        ok.Limits.ChunkSizeBytes.Should().Be(131_072u);

        RegisterEngineResponse unsupported = await _client.RegisterEngineAsync(new RegisterEngineRequest
        {
            EngineId = "engine-it-1",
            ProtocolMajorVersion = 99,
            EngineVersion = "99.0.0",
            Pid = 1001,
        });

        unsupported.Status.Code.Should().Be(ProtoErrorCode.EngineVersionUnsupported);
    }

    [Fact]
    public async Task IT002_OpenRead_ReadFile_CloseRead_StreamsExactBytes()
    {
        string engineId = "engine-it-2";
        string sessionToken = await RegisterAndAuthenticateAsync(engineId);

        byte[] expected = new byte[200_000];
        Random.Shared.NextBytes(expected);
        await File.WriteAllBytesAsync(Path.Combine(_tempRoot, "sample.bin"), expected);

        OpenReadResponse openRes = await _client!.OpenReadAsync(new OpenReadRequest
        {
            EngineId = engineId,
            SessionToken = sessionToken,
            TransferId = "tx-read-1",
            CurrentVirtualCwd = "/",
            TargetPath = "/sample.bin",
            Offset = 0,
            Length = 0,
        });

        openRes.Status.Code.Should().Be(ProtoErrorCode.Ok);
        openRes.TotalSizeBytes.Should().Be(expected.Length);

        using var ms = new MemoryStream();
        using AsyncServerStreamingCall<ReadFileResponse> call = _client.ReadFile(new ReadFileRequest
        {
            EngineId = engineId,
            ReadHandle = openRes.ReadHandle,
            ChunkSizeBytes = 65_536,
            SessionToken = sessionToken,
        });

        await foreach (ReadFileResponse chunk in call.ResponseStream.ReadAllAsync())
        {
            chunk.Status.Code.Should().Be(ProtoErrorCode.Ok);
            if (!chunk.Data.IsEmpty)
            {
                await ms.WriteAsync(chunk.Data.Memory);
            }
        }

        ms.ToArray().Should().Equal(expected);

        CloseReadResponse closeRes = await _client.CloseReadAsync(new CloseReadRequest
        {
            EngineId = engineId,
            ReadHandle = openRes.ReadHandle,
            Completed = true,
            BytesSent = expected.Length,
            SessionToken = sessionToken,
        });

        closeRes.Status.Code.Should().Be(ProtoErrorCode.Ok);
    }

    [Fact]
    public async Task IT003_IT004_OpenWrite_WriteFile_CommitWrite_IsAtomicAndIdempotent()
    {
        string engineId = "engine-it-3";
        string sessionToken = await RegisterAndAuthenticateAsync(engineId);

        OpenWriteResponse openRes = await _client!.OpenWriteAsync(new OpenWriteRequest
        {
            EngineId = engineId,
            SessionToken = sessionToken,
            TransferId = "tx-write-1",
            CurrentVirtualCwd = "/",
            TargetPath = "/uploaded.txt",
            Mode = ProtoWriteMode.CreateNew,
            ResumeOffset = 0,
        });

        openRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        byte[] payload = Encoding.UTF8.GetBytes("Atomic upload payload");
        using (AsyncClientStreamingCall<WriteFileRequest, WriteFileResponse> call = _client.WriteFile())
        {
            await call.RequestStream.WriteAsync(new WriteFileRequest
            {
                EngineId = engineId,
                WriteHandle = openRes.WriteHandle,
                Offset = 0,
                Data = ByteString.CopyFrom(payload),
                SessionToken = sessionToken,
            });
            await call.RequestStream.CompleteAsync();

            WriteFileResponse writeRes = await call;
            writeRes.Status.Code.Should().Be(ProtoErrorCode.Ok);
            writeRes.BytesWritten.Should().Be(payload.Length);
        }

        CommitWriteResponse commit1 = await _client.CommitWriteAsync(new CommitWriteRequest
        {
            EngineId = engineId,
            WriteHandle = openRes.WriteHandle,
            IdempotencyKey = "idem-001",
            ExpectedTotalBytes = payload.Length,
            SessionToken = sessionToken,
        });

        commit1.Status.Code.Should().Be(ProtoErrorCode.Ok);
        commit1.Entry.SizeBytes.Should().Be(payload.Length);
        File.ReadAllBytes(Path.Combine(_tempRoot, "uploaded.txt")).Should().Equal(payload);

        // IT-004: Retry with same idempotency_key returns OK without failing on consumed handle
        CommitWriteResponse commit2 = await _client.CommitWriteAsync(new CommitWriteRequest
        {
            EngineId = engineId,
            WriteHandle = openRes.WriteHandle,
            IdempotencyKey = "idem-001",
            ExpectedTotalBytes = payload.Length,
            SessionToken = sessionToken,
        });

        commit2.Status.Code.Should().Be(ProtoErrorCode.Ok);
        commit2.Entry.SizeBytes.Should().Be(payload.Length);
    }

    [Fact]
    public async Task IT005_AbortWrite_DeletesTemporaryFileImmediately()
    {
        string engineId = "engine-it-5";
        string sessionToken = await RegisterAndAuthenticateAsync(engineId);

        OpenWriteResponse openRes = await _client!.OpenWriteAsync(new OpenWriteRequest
        {
            EngineId = engineId,
            SessionToken = sessionToken,
            TransferId = "tx-abort-1",
            CurrentVirtualCwd = "/",
            TargetPath = "/aborted.txt",
            Mode = ProtoWriteMode.CreateNew,
        });

        openRes.Status.Code.Should().Be(ProtoErrorCode.Ok);
        string expectedTempFile = Path.Combine(_tempRoot, TempFileNaming.CreateTempFileName("tx-abort-1"));
        File.Exists(expectedTempFile).Should().BeTrue();

        AbortWriteResponse abortRes = await _client.AbortWriteAsync(new AbortWriteRequest
        {
            EngineId = engineId,
            WriteHandle = openRes.WriteHandle,
            Reason = "ABOR",
            SessionToken = sessionToken,
        });

        abortRes.Status.Code.Should().Be(ProtoErrorCode.Ok);
        File.Exists(expectedTempFile).Should().BeFalse();
    }

    [Fact]
    public async Task IT008_ReRegisterEngine_InvalidatesOldHandles()
    {
        string engineId = "engine-it-8";
        string sessionToken = await RegisterAndAuthenticateAsync(engineId);
        await File.WriteAllTextAsync(Path.Combine(_tempRoot, "data.txt"), "hello");

        OpenReadResponse openRes = await _client!.OpenReadAsync(new OpenReadRequest
        {
            EngineId = engineId,
            SessionToken = sessionToken,
            TransferId = "tx-old-1",
            CurrentVirtualCwd = "/",
            TargetPath = "/data.txt",
        });

        openRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        // Engine restarts and re-registers
        await _client.RegisterEngineAsync(new RegisterEngineRequest
        {
            EngineId = engineId,
            ProtocolMajorVersion = 1,
            EngineVersion = "0.1.0",
            Pid = 2002,
        });

        CloseReadResponse oldHandleCall = await _client.CloseReadAsync(new CloseReadRequest
        {
            EngineId = engineId,
            ReadHandle = openRes.ReadHandle,
            SessionToken = sessionToken,
        });

        oldHandleCall.Status.Code.Should().Be(ProtoErrorCode.HandleExpired);
    }

    [Fact]
    public async Task IT009_WatchEngineEvents_ReceivesRevokeSessionCommandInRealTime()
    {
        string engineId = "engine-it-9";
        string sessionToken = await RegisterAndAuthenticateAsync(engineId);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using AsyncDuplexStreamingCall<EngineEvent, HostCommandEvent> stream = _client!.WatchEngineEvents(cancellationToken: cts.Token);

        await stream.RequestStream.WriteAsync(new EngineEvent
        {
            EngineId = engineId,
            Sequence = 1,
            Heartbeat = new EngineHeartbeatEvent { ActiveConnections = 1, ActiveTransfers = 0 },
        }, cts.Token);

        // Wait briefly for subscription registration on server
        await Task.Delay(50, cts.Token);

        bool published = await _eventHub!.PublishRevokeSessionAsync(engineId, sessionToken, "Admin revoked", cts.Token);
        published.Should().BeTrue();

        bool moved = await stream.ResponseStream.MoveNext(cts.Token);
        moved.Should().BeTrue();
        stream.ResponseStream.Current.CommandCase.Should().Be(HostCommandEvent.CommandOneofCase.ForceDisconnect);
        stream.ResponseStream.Current.ForceDisconnect.SessionToken.Should().Be(sessionToken);

        await stream.RequestStream.CompleteAsync();
    }

    private async Task<string> RegisterAndAuthenticateAsync(string engineId)
    {
        RegisterEngineResponse reg = await _client!.RegisterEngineAsync(new RegisterEngineRequest
        {
            EngineId = engineId,
            ProtocolMajorVersion = 1,
            EngineVersion = "0.1.0",
            Pid = 1000,
        });
        reg.Status.Code.Should().Be(ProtoErrorCode.Ok);

        AuthenticateResponse auth = await _client.AuthenticateAsync(new AuthenticateRequest
        {
            EngineId = engineId,
            Username = "alice",
            Password = "secret",
            ClientIp = "127.0.0.1",
            ClientPort = 50000,
            IsTls = true,
            Protocol = "FTPS",
        });
        auth.Status.Code.Should().Be(ProtoErrorCode.Ok);
        return auth.SessionToken;
    }

    private GrpcChannel CreateTransportChannel()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                if (OperatingSystem.IsWindows())
                {
                    var pipeStream = new NamedPipeClientStream(
                        ".",
                        _pipeName,
                        PipeDirection.InOut,
                        PipeOptions.Asynchronous,
                        TokenImpersonationLevel.Anonymous);
                    await pipeStream.ConnectAsync(ct);
                    return pipeStream;
                }

                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(_unixSocketPath), ct);
                return new NetworkStream(socket, ownsSocket: true);
            },
        };

        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = handler });
    }

    private sealed class TestUserAuthenticator(Guid userId) : IUserAuthenticator
    {
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default)
        {
            if (username == "alice" && password == "secret")
            {
                return Task.FromResult(VfsResult<AuthenticatedUser>.Success(
                    new AuthenticatedUser(userId, "alice", VirtualPath.Root, 0, [])));
            }

            return Task.FromResult(VfsResult<AuthenticatedUser>.Failure(VirtualFTP.Core.ErrorCode.AuthInvalidCredentials));
        }
    }

    private sealed class TestVfsContextProvider(
        Guid mountId,
        Guid userId,
        LocalStorageProvider storageProvider) : IVfsContextProvider
    {
        private readonly IReadOnlyList<MountContext> _mounts =
        [
            new MountContext(mountId, VirtualPath.Root, IsReadOnly: false, IsEnabled: true, storageProvider),
        ];

        private readonly IReadOnlyList<AclEntryRule> _acls =
        [
            new AclEntryRule("/", AclPrincipalType.User, userId, AclEffect.Allow,
                VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.Delete | VfsPermission.Rename | VfsPermission.CreateDir),
        ];

        public Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default) =>
            Task.FromResult(_mounts);

        public Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default) =>
            Task.FromResult(_acls);

        public Task<QuotaDefinition?> GetEffectiveQuotaAsync(Guid uid, IReadOnlyList<Guid> groupIds, Guid mid, CancellationToken ct = default) =>
            Task.FromResult<QuotaDefinition?>(null);
    }
}
