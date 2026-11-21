using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using FluentAssertions;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Quota;
using VirtualFTP.Application.Storage;
using VirtualFTP.Application.Vfs;
using VirtualFTP.Contracts.Ipc.V1;
using VirtualFTP.Core;
using VirtualFTP.Engine.Ipc;
using VirtualFTP.Storage.Local;
using VirtualFTP.Vfs;
using ProtoErrorCode = VirtualFTP.Contracts.Ipc.V1.ErrorCode;

namespace VirtualFTP.IntegrationTests.Ipc;

public sealed class UnionMountIpcTests : IAsyncLifetime
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"vftp_union_it_{Guid.NewGuid():N}");
    private readonly string _pipeName = $"VirtualFTP.Union.Test.{Guid.NewGuid():N}";
    private readonly string _unixSocketPath = Path.Combine(Path.GetTempPath(), $"vftp_union_it_{Guid.NewGuid():N}.sock");

    private WebApplication? _app;
    private GrpcChannel? _channel;
    private EngineControlService.EngineControlServiceClient? _client;

    public async Task InitializeAsync()
    {
        string dir1 = Path.Combine(_tempRoot, "doc1");
        string dir2 = Path.Combine(_tempRoot, "doc2");
        Directory.CreateDirectory(dir1);
        Directory.CreateDirectory(dir2);
        await File.WriteAllTextAsync(Path.Combine(dir1, "alpha.txt"), "from-doc1");
        await File.WriteAllTextAsync(Path.Combine(dir2, "alpha.txt"), "from-doc2-shadowed");
        await File.WriteAllTextAsync(Path.Combine(dir2, "beta.txt"), "only-in-doc2");

        LocalStorageProvider p1 = LocalStorageProvider.Create(dir1).Value!;
        LocalStorageProvider p2 = LocalStorageProvider.Create(dir2).Value!;

        Guid userId = Guid.NewGuid();
        Guid mountId = Guid.NewGuid();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(serverOptions =>
        {
            if (OperatingSystem.IsWindows())
            {
                serverOptions.ListenNamedPipe(_pipeName, o => o.Protocols = HttpProtocols.Http2);
            }
            else
            {
                if (File.Exists(_unixSocketPath)) File.Delete(_unixSocketPath);
                serverOptions.ListenUnixSocket(_unixSocketPath, o => o.Protocols = HttpProtocols.Http2);
            }
        });

        builder.Services.AddGrpc();
        builder.Services.AddSingleton<VfsPathNormalizer>();
        builder.Services.AddSingleton<AclEvaluator>();
        builder.Services.AddSingleton<VfsService>();
        builder.Services.AddSingleton<QuotaCalculator>();
        builder.Services.AddSingleton<HandleTable>();
        builder.Services.AddSingleton<IActiveHandleRegistry>(sp => sp.GetRequiredService<HandleTable>());
        builder.Services.AddSingleton<EngineEventHub>();
        builder.Services.AddSingleton<IUserAuthenticator>(new UnionTestAuthenticator(userId));
        builder.Services.AddSingleton<ISessionManager, InMemorySessionManager>();
        builder.Services.AddSingleton<IVfsContextProvider>(new UnionTestVfsContextProvider(mountId, userId, p1, p2));

        _app = builder.Build();
        _app.MapGrpcService<EngineIpcService>();
        await _app.StartAsync();

        _channel = CreateIpcChannel();
        _client = new EngineControlService.EngineControlServiceClient(_channel);
        await _client.RegisterEngineAsync(new RegisterEngineRequest
        {
            EngineId = "union-test-engine",
            EngineVersion = "1.0",
            ProtocolMajorVersion = 1,
        });
    }

    public async Task DisposeAsync()
    {
        _channel?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task IT_UnionMount_SynthesizesUnmountedRootAndMergesDirectories()
    {
        AuthenticateResponse auth = await _client!.AuthenticateAsync(new AuthenticateRequest
        {
            EngineId = "union-test-engine",
            Username = "alice",
            Password = "pw",
            ClientIp = "127.0.0.1",
            ClientPort = 50000,
            IsTls = false,
            Protocol = "FTP",
        });
        auth.Status.Code.Should().Be(ProtoErrorCode.Ok);

        // 1. Unmounted "/" synthesizes "document" directory
        var rootEntries = new List<VfsEntry>();
        using AsyncServerStreamingCall<ListDirectoryResponse> rootStream = _client.ListDirectory(new ListDirectoryRequest
        {
            EngineId = "union-test-engine",
            SessionToken = auth.SessionToken,
            CurrentVirtualCwd = "/",
            TargetPath = "/",
        });
        await foreach (ListDirectoryResponse chunk in rootStream.ResponseStream.ReadAllAsync())
        {
            chunk.Status.Code.Should().Be(ProtoErrorCode.Ok);
            rootEntries.AddRange(chunk.Entries);
        }
        rootEntries.Select(e => e.Name).Should().Contain("document");
        rootEntries.Single(e => e.Name == "document").IsDirectory.Should().BeTrue();

        // 2. Listing "/document" merges doc1 + doc2 and deduplicates alpha.txt preferring doc1
        var docEntries = new List<VfsEntry>();
        using AsyncServerStreamingCall<ListDirectoryResponse> docStream = _client.ListDirectory(new ListDirectoryRequest
        {
            EngineId = "union-test-engine",
            SessionToken = auth.SessionToken,
            CurrentVirtualCwd = "/",
            TargetPath = "/document",
        });
        await foreach (ListDirectoryResponse chunk in docStream.ResponseStream.ReadAllAsync())
        {
            chunk.Status.Code.Should().Be(ProtoErrorCode.Ok);
            docEntries.AddRange(chunk.Entries);
        }
        docEntries.Select(e => e.Name).Should().BeEquivalentTo(["alpha.txt", "beta.txt"]);
        docEntries.Single(e => e.Name == "alpha.txt").SizeBytes.Should().Be("from-doc1".Length);

        // 3. OpenRead "/document/beta.txt" resolves to doc2
        OpenReadResponse readResp = await _client.OpenReadAsync(new OpenReadRequest
        {
            EngineId = "union-test-engine",
            SessionToken = auth.SessionToken,
            CurrentVirtualCwd = "/",
            TargetPath = "/document/beta.txt",
            TransferId = "tx-union-1",
        });
        readResp.Status.Code.Should().Be(ProtoErrorCode.Ok);
        readResp.TotalSizeBytes.Should().Be("only-in-doc2".Length);

        await _client.CloseReadAsync(new CloseReadRequest
        {
            EngineId = "union-test-engine",
            SessionToken = auth.SessionToken,
            ReadHandle = readResp.ReadHandle,
            Completed = true,
            BytesSent = readResp.TotalSizeBytes,
        });
    }

    private GrpcChannel CreateIpcChannel()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                if (OperatingSystem.IsWindows())
                {
                    var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.None);
                    await pipe.ConnectAsync(ct);
                    return pipe;
                }
                var sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await sock.ConnectAsync(new UnixDomainSocketEndPoint(_unixSocketPath), ct);
                return new NetworkStream(sock, ownsSocket: true);
            },
        };
        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = handler });
    }

    private sealed class UnionTestAuthenticator(Guid userId) : IUserAuthenticator
    {
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
            Task.FromResult(VfsResult<AuthenticatedUser>.Success(
                new AuthenticatedUser(userId, username, new VirtualPath("/"), 0, [])));
    }

    private sealed class UnionTestVfsContextProvider(
        Guid mountId,
        Guid ownerUserId,
        LocalStorageProvider p1,
        LocalStorageProvider p2) : IVfsContextProvider
    {
        public Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MountContext>>(
            [
                new MountContext(
                    mountId,
                    new VirtualPath("/document"),
                    IsReadOnly: false,
                    IsEnabled: true,
                    StorageProvider: p1,
                    AdditionalProviders: [p2],
                    OwnerUserId: ownerUserId,
                    OwnerPermissionsMask: 63),
            ]);

        public Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AclEntryRule>>([]);

        public Task<QuotaDefinition?> GetEffectiveQuotaAsync(Guid userId, IReadOnlyList<Guid> groupIds, Guid mId, CancellationToken ct = default) =>
            Task.FromResult<QuotaDefinition?>(null);
    }
}
