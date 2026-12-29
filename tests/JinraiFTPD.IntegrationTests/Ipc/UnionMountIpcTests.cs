// ============================================================================
// ファイル名 : UnionMountIpcTests.cs
// 機能概要   : Union マウントおよび未マウントルートの合成挙動に関する IPC 統合テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-20
// ============================================================================

using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Principal;
using FluentAssertions;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Storage;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Storage.Local;
using JinraiFTPD.Vfs;
using ProtoErrorCode = JinraiFTPD.Contracts.Ipc.V1.ErrorCode;

namespace JinraiFTPD.IntegrationTests.Ipc;

/// <summary>
/// 複数ストレージプロバイダーを統合する Union マウントと仮想ルート合成を IPC 経由で検証する統合テストクラスです。
/// </summary>
public sealed class UnionMountIpcTests : IAsyncLifetime
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"vftp_union_it_{Guid.NewGuid():N}");
    private readonly string _pipeName = $"JinraiFTPD.Union.Test.{Guid.NewGuid():N}";
    private readonly string _unixSocketPath = Path.Combine(Path.GetTempPath(), $"vftp_union_it_{Guid.NewGuid():N}.sock");

    private WebApplication? _app;
    private GrpcChannel? _channel;
    private EngineControlService.EngineControlServiceClient? _client;

    /// <summary>
    /// [InitializeAsync] 2 つのローカルディレクトリ、Kestrel gRPC ホスト、およびテスト用エンジン登録を初期化します。
    /// </summary>
    /// <returns>初期化完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：doc1 と doc2 に重複ファイル alpha.txt および片側のみの beta.txt を生成します。
    /// </remarks>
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
        builder.Logging.ConfigureTestLogging("integration-tests");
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

    /// <summary>
    /// [DisposeAsync] gRPC チャネル、WebApplication および一時テストディレクトリを破棄・削除します。
    /// </summary>
    /// <returns>解放処理の完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [IT_UnionMount_SynthesizesUnmountedRootAndMergesDirectories] 未マウントの "/" 合成、"/document" 内の重複排除マージ、および後続プロバイダーからの読み取りを検証します。
    /// </summary>
    /// <returns>非同期テストの完了を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [CreateIpcChannel] Named Pipe または Unix Domain Socket 経由でホストに接続する gRPC チャネルを生成します。
    /// </summary>
    /// <returns>構成済みの GrpcChannel インスタンス。</returns>
    /// <remarks>
    /// 注意点：呼び出し側または DisposeAsync で破棄する必要があります。
    /// </remarks>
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

    /// <summary>
    /// 任意のユーザー名・パスワードで認証成功を返す Union マウントテスト用認証クラスです。
    /// </summary>
    /// <param name="userId">認証結果に設定するユーザー ID。</param>
    private sealed class UnionTestAuthenticator(Guid userId) : IUserAuthenticator
    {
        /// <summary>
        /// [AuthenticateAsync] 指定されたユーザー名と固定ルートホームを持つ認証成功結果を返します。
        /// </summary>
        /// <param name="username">ユーザー名。</param>
        /// <param name="password">パスワード（検証せず受け入れます）。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>常に成功となる AuthenticatedUser 結果。</returns>
        /// <remarks>
        /// 注意点：テスト用モックのため資格情報チェックを行いません。
        /// </remarks>
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
            Task.FromResult(VfsResult<AuthenticatedUser>.Success(
                new AuthenticatedUser(userId, username, new VirtualPath("/"), 0, [])));
    }

    /// <summary>
    /// "/document" パスに p1 と p2 の 2 つのプロバイダーを割り当てた Union マウント用コンテキストプロバイダーです。
    /// </summary>
    /// <param name="mountId">マウント ID。</param>
    /// <param name="ownerUserId">所有者ユーザー ID。</param>
    /// <param name="p1">優先順位 1 のローカルストレージプロバイダー。</param>
    /// <param name="p2">追加のローカルストレージプロバイダー。</param>
    private sealed class UnionTestVfsContextProvider(
        Guid mountId,
        Guid ownerUserId,
        LocalStorageProvider p1,
        LocalStorageProvider p2) : IVfsContextProvider
    {
        /// <summary>
        /// [GetMountsAsync] "/document" 向けの Union マウント定義一覧を返します。
        /// </summary>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>MountContext の読み取り専用リスト。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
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

        /// <summary>
        /// [GetAclEntriesAsync] 空の ACL エントリ一覧を返します。
        /// </summary>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>空の ACL エントリリスト。</returns>
        /// <remarks>
        /// 注意点：所有者権限マスクのみで認可を検証するため、ACL リストは空です。
        /// </remarks>
        public Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AclEntryRule>>([]);

        /// <summary>
        /// [GetEffectiveQuotaAsync] テスト用の有効クォータ設定（常に null）を返します。
        /// </summary>
        /// <param name="userId">対象ユーザー ID。</param>
        /// <param name="groupIds">所属グループ ID 一覧。</param>
        /// <param name="mId">対象マウント ID。</param>
        /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
        /// <returns>常に null を返すタスク。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        public Task<QuotaDefinition?> GetEffectiveQuotaAsync(Guid userId, IReadOnlyList<Guid> groupIds, Guid mId, CancellationToken ct = default) =>
            Task.FromResult<QuotaDefinition?>(null);
    }
}
