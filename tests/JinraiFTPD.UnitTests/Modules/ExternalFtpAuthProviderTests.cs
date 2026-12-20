// ============================================================================
// ファイル名 : ExternalFtpAuthProviderTests.cs
// 機能概要   : Phase 2 Step 5-1（IFtpAuthProvider 認証拡張基盤・優先順制御・障害隔離・グループ/VFS/ACL/Quota 連携）の単体・結合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Auth;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Engine.Ipc.Hooks;
using JinraiFTPD.Host;
using JinraiFTPD.Host.Auth;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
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
/// [ExternalFtpAuthProviderTests] 外部 <see cref="IFtpAuthProvider"/> 登録レジストリ、ローカル優先・乗っ取り防止、
/// 障害隔離、ブルートフォース遮断、決定論的 UserId、グループ/ACL/Quota/転送統計連携を検証します。
/// </summary>
public sealed class ExternalFtpAuthProviderTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_ext_auth_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_AUTH_EXT_001_Registry_OrdersByPriorityAndProviderId_AndRejectsDuplicatesOrLocal]
    /// レジストリの優先度昇順整列・予約語 <c>local</c> / 重複 ID 拒否、および <c>GET /api/v1/auth/providers</c> の認証・非機密応答を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_AUTH_EXT_001_Registry_OrdersByPriorityAndProviderId_AndRejectsDuplicatesOrLocal()
    {
        var p300 = new MockExternalFtpAuthProvider("z-dir", "Z Directory", 300);
        var p200b = new MockExternalFtpAuthProvider("oidc", "OIDC", 200);
        var p200a = new MockExternalFtpAuthProvider("ldap", "LDAP Directory", 200);

        var registry = new FtpAuthProviderRegistry([p300, p200b, p200a]);
        registry.GetProviders().Select(p => p.ProviderId).Should().Equal("ldap", "oidc", "z-dir");
        registry.GetProviderDescriptors().Select(d => (d.ProviderId, d.Priority))
            .Should().Equal(("local", 100), ("ldap", 200), ("oidc", 200), ("z-dir", 300));

        Action duplicateAct = () => _ = new FtpAuthProviderRegistry([
            new MockExternalFtpAuthProvider("ldap", "LDAP 1", 200),
            new MockExternalFtpAuthProvider("LDAP", "LDAP 2", 250),
        ]);
        duplicateAct.Should().Throw<InvalidOperationException>().WithMessage("*ldap*");

        Action reservedLocalAct = () => _ = new FtpAuthProviderRegistry([
            new MockExternalFtpAuthProvider("LOCAL", "Shadow Local", 50),
        ]);
        reservedLocalAct.Should().Throw<InvalidOperationException>().WithMessage("*local*");

        Action emptyIdAct = () => _ = new FtpAuthProviderRegistry([
            new MockExternalFtpAuthProvider("   ", "Empty", 200),
        ]);
        emptyIdAct.Should().Throw<InvalidOperationException>();

        // Management API GET /api/v1/auth/providers
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddSingleton<IFtpAuthProvider>(p300);
        builder.Services.AddSingleton<IFtpAuthProvider>(p200a);
        builder.Services.AddSingleton<IFtpAuthProviderRegistry, FtpAuthProviderRegistry>();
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

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            (await client.GetAsync("/api/v1/auth/providers")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/providers");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auditorToken);
            HttpResponseMessage resp = await client.SendAsync(req);
            resp.StatusCode.Should().Be(HttpStatusCode.OK);

            string rawJson = await resp.Content.ReadAsStringAsync();
            rawJson.Should().NotContainEquivalentOf("password");
            rawJson.Should().NotContainEquivalentOf("secret");
            List<FtpAuthProviderDescriptor>? descriptors =
                await resp.Content.ReadFromJsonAsync<List<FtpAuthProviderDescriptor>>();
            descriptors.Should().NotBeNull();
            descriptors!.Select(d => d.ProviderId).Should().Equal("local", "ldap", "z-dir");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_AUTH_EXT_002_PreGuardsAndLocalPriority_PreventEmptyPasswordAnonymousAndLocalHijack]
    /// 空パスワード・空白ユーザー名・匿名ユーザー（<c>anonymous</c> / <c>ftp</c>）が外部プロバイダ呼び出し前に即座に拒否され、
    /// ローカル DB に存在するアカウント（誤パスワード・無効化・ロック中・大文字小文字違い）が外部プロバイダへフォールバックされないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_AUTH_EXT_002_PreGuardsAndLocalPriority_PreventEmptyPasswordAnonymousAndLocalHijack()
    {
        await using TestAuthEnvironment env = await TestAuthEnvironment.CreateAsync();
        var mockExternal = new MockExternalFtpAuthProvider("ldap", "Mock LDAP", 200)
        {
            Handler = (req, _) => Task.FromResult(FtpAuthResult.Succeeded(
                new FtpExternalIdentity("ldap", $"uid={req.Username}", req.Username))),
        };
        var registry = new FtpAuthProviderRegistry([mockExternal]);
        DbUserAuthenticator auth = env.CreateAuthenticator(registry);

        var pwHasher = env.Services.GetRequiredService<PasswordHasher>();
        await env.SeedLocalUserAsync("alice", pwHasher.HashPassword("LocalPass!1"), isEnabled: true);
        await env.SeedLocalUserAsync("disabled_user", pwHasher.HashPassword("LocalPass!1"), isEnabled: false);
        await env.SeedLocalUserAsync("locked_user", pwHasher.HashPassword("LocalPass!1"), isEnabled: true, isLocked: true, lockedUntil: DateTimeOffset.UtcNow.AddHours(1));

        // 1) 空パスワード・空ユーザー名・匿名ユーザー
        foreach ((string user, string pass) in new[] { ("ldap_user", ""), ("", "secret"), ("   ", "secret"), ("anonymous", "guest@example.com"), ("FTP", "guest@example.com") })
        {
            VfsResult<AuthenticatedUser> res = await auth.AuthenticateAsync(user, pass, "10.0.0.1", true);
            res.IsSuccess.Should().BeFalse();
            res.ErrorCode.Should().Be(CoreErrorCode.AuthInvalidCredentials);
        }

        // 2) ローカル存在ユーザーの誤パスワード / 大文字小文字違い / 無効 / ロック中
        (await auth.AuthenticateAsync("alice", "ExternalAttempt!9", "10.0.0.2", true)).IsSuccess.Should().BeFalse();
        (await auth.AuthenticateAsync("ALICE", "ExternalAttempt!9", "10.0.0.2", true)).IsSuccess.Should().BeFalse();
        (await auth.AuthenticateAsync("disabled_user", "LocalPass!1", "10.0.0.2", true)).IsSuccess.Should().BeFalse();
        (await auth.AuthenticateAsync("locked_user", "LocalPass!1", "10.0.0.2", true)).IsSuccess.Should().BeFalse();

        // 上記すべてで外部プロバイダが一度も呼ばれないこと
        mockExternal.CallCount.Should().Be(0);

        // 3) ローカル正規パスワードでは通常通り成功し AuthProviderId == "local"
        VfsResult<AuthenticatedUser> localOk = await auth.AuthenticateAsync("alice", "LocalPass!1", "10.0.0.2", true);
        localOk.IsSuccess.Should().BeTrue();
        localOk.Value!.AuthProviderId.Should().Be("local");
        mockExternal.CallCount.Should().Be(0);
    }

    /// <summary>
    /// [UT_AUTH_EXT_003_ExternalAuthSuccess_ResolvesGroupsSafeDefaultsDeterministicIdAndVfsAclTransferStats]
    /// 外部認証成功時の決定論的 UserId、グループ ID 解決、不正パス・不正権限レベルの安全フォールバック、
    /// IPC 経由のグループ ACL（Allow / Deny）・グループ Quota・ファイル一覧・アップロード/ダウンロード・転送統計 no-op・ダッシュボード反映・フック発火・監査ログ非漏洩を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_AUTH_EXT_003_ExternalAuthSuccess_ResolvesGroupsSafeDefaultsDeterministicIdAndVfsAclTransferStats()
    {
        Directory.CreateDirectory(_tempRoot);
        string mountRoot = Path.Combine(_tempRoot, "vfs-root");
        Directory.CreateDirectory(mountRoot);
        Directory.CreateDirectory(Path.Combine(mountRoot, "allowed"));
        Directory.CreateDirectory(Path.Combine(mountRoot, "denied"));
        await File.WriteAllTextAsync(Path.Combine(mountRoot, "denied", "secret.txt"), "top-secret");

        await using TestAuthEnvironment env = await TestAuthEnvironment.CreateAsync();

        Guid engGroupId;
        Guid disabledGroupId;
        Guid mountId;
        using (IServiceScope scope = env.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var engGroup = new FtpGroupEntity { Name = "Engineering", IsEnabled = true };
            var disabledGroup = new FtpGroupEntity { Name = "LegacyDisabled", IsEnabled = false };
            var mount = new MountEntity
            {
                VirtualPath = "/",
                ProviderType = "Local",
                ProviderConfigEnc = mountRoot,
                IsReadOnly = false,
                IsEnabled = true,
            };
            db.FtpGroups.AddRange(engGroup, disabledGroup);
            db.Mounts.Add(mount);
            await db.SaveChangesAsync();

            engGroupId = engGroup.Id;
            disabledGroupId = disabledGroup.Id;
            mountId = mount.Id;

            db.AclEntries.AddRange(
                new AclEntryEntity
                {
                    VirtualPathPrefix = "/allowed",
                    PrincipalType = "Group",
                    PrincipalId = engGroupId,
                    Effect = "Allow",
                    PermissionsMask = (int)(VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.CreateDir),
                    InheritToChildren = true,
                },
                new AclEntryEntity
                {
                    VirtualPathPrefix = "/denied",
                    PrincipalType = "Group",
                    PrincipalId = engGroupId,
                    Effect = "Deny",
                    PermissionsMask = (int)(VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.Delete | VfsPermission.Rename | VfsPermission.CreateDir),
                    InheritToChildren = true,
                });

            // グループクォータ（十分な上限 100 KB）
            db.Quotas.Add(new QuotaEntity
            {
                PrincipalType = "Group",
                PrincipalId = engGroupId,
                MountId = mountId,
                MaxBytes = 100_000,
                UsedBytesCached = 0,
                ReservedBytes = 0,
            });
            await db.SaveChangesAsync();
        }

        const string extPassword = "LdapSecretValue!999";
        var mockExternal = new MockExternalFtpAuthProvider("ldap", "Corporate LDAP", 200)
        {
            Handler = (req, _) =>
            {
                req.IsTlsEncrypted.Should().BeTrue();
                return req.Username == "ext_bob" && req.Password == extPassword
                    ? Task.FromResult(FtpAuthResult.Succeeded(new FtpExternalIdentity(
                        ProviderId: "ldap",
                        ExternalSubjectId: "CN=Bob,OU=Eng,DC=example,DC=com",
                        Username: "ext_bob",
                        DisplayName: "Bob External",
                        ExternalGroups: ["LegacyDisabled", "NonExistentGroup"],
                        MappedLocalGroupNames: ["engineering"],
                        UserLevel: "SuperAdmin", // 無効な権限レベル -> Normal へ安全フォールバック
                        HomeVirtualPath: "/../../etc/passwd", // 不正パス -> "/" へ安全フォールバック
                        UploadSpeedLimitKbps: 512,
                        DownloadSpeedLimitKbps: 1024)))
                    : Task.FromResult(FtpAuthResult.UserNotFound());
            },
        };

        var registry = new FtpAuthProviderRegistry([mockExternal]);
        DbUserAuthenticator auth = env.CreateAuthenticator(registry);
        var sessionManager = new InMemorySessionManager(auth);
        var vfsContext = new DbVfsContextProvider(env.Services.GetRequiredService<IServiceScopeFactory>());
        var statsRecorder = new DbUserTransferStatsRecorder(env.Services.GetRequiredService<IServiceScopeFactory>());
        var telemetry = new DashboardTelemetryService();
        var loginHook = new RecordingLoginHook();
        var hookDispatcher = new FtpEventHookDispatcher([loginHook], NullLogger<FtpEventHookDispatcher>.Instance);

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
            statsRecorder: statsRecorder,
            telemetry: telemetry,
            hookDispatcher: hookDispatcher);

        // 1) 再ログインで同一の決定論的 UserId が生成されること
        AuthenticateResponse auth1 = await AuthenticateViaIpcAsync(ipc, "ext_bob", extPassword, "192.0.2.10", true);
        AuthenticateResponse auth2 = await AuthenticateViaIpcAsync(ipc, "ext_bob", extPassword, "192.0.2.10", true);
        auth1.Status.Code.Should().Be(ProtoErrorCode.Ok);
        auth2.Status.Code.Should().Be(ProtoErrorCode.Ok);
        auth1.UserId.Should().Be(auth2.UserId);
        auth1.HomeVirtualPath.Should().Be("/");
        auth1.UserBandwidthLimitBps.Should().Be(1024UL * 1024UL);

        ActiveSession session = sessionManager.ValidateSession("eng-1", auth1.SessionToken).Value!;
        session.AuthProviderId.Should().Be("ldap");
        session.UserLevel.Should().Be("Normal");
        session.GroupIds.Should().Equal(engGroupId);
        session.GroupIds.Should().NotContain(disabledGroupId);
        session.GroupNames.Should().Equal("Engineering");

        loginHook.PostLoginContexts.Should().Contain(c => c.Username == "ext_bob" && c.Succeeded && c.SessionId == auth1.SessionToken);

        // 2) DB の FtpUsers テーブルへ偽ユーザーが作成されていないこと
        using (IServiceScope scope = env.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            (await db.FtpUsers.AsNoTracking().AnyAsync(u => u.Username == "ext_bob")).Should().BeFalse();
        }

        // 3) グループ Quota 解決確認
        QuotaDefinition? effQuota = await vfsContext.GetEffectiveQuotaAsync(session.UserId, session.GroupIds, mountId);
        effQuota.Should().NotBeNull();
        effQuota!.PrincipalType.Should().Be("Group");
        effQuota.PrincipalId.Should().Be(engGroupId);
        effQuota.MaxBytes.Should().Be(100_000);

        // 4) VFS ACL Allow（LIST / STOR / RETR）+ DB 非存在ユーザーに対する転送統計更新 no-op
        OpenWriteResponse openWrite = await ipc.OpenWrite(new OpenWriteRequest
        {
            EngineId = "eng-1",
            SessionToken = auth1.SessionToken,
            TransferId = "tx-ext-up",
            CurrentVirtualCwd = "/",
            TargetPath = "/allowed/hello.txt",
            Mode = ProtoWriteMode.Overwrite,
        }, new TestServerCallContext());
        openWrite.Status.Code.Should().Be(ProtoErrorCode.Ok);

        const string payload = "hello from external ldap user";
        WriteFileResponse writeRes = await ipc.WriteFile(
            new SingleChunkStreamReader(new WriteFileRequest
            {
                EngineId = "eng-1",
                SessionToken = auth1.SessionToken,
                WriteHandle = openWrite.WriteHandle,
                Offset = 0,
                Data = ByteString.CopyFromUtf8(payload),
            }),
            new TestServerCallContext());
        writeRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        CommitWriteResponse commitRes = await ipc.CommitWrite(new CommitWriteRequest
        {
            EngineId = "eng-1",
            SessionToken = auth1.SessionToken,
            WriteHandle = openWrite.WriteHandle,
            IdempotencyKey = "idem-ext-up",
        }, new TestServerCallContext());
        commitRes.Status.Code.Should().Be(ProtoErrorCode.Ok);

        // ListDirectory on /allowed
        var listWriter = new CollectingStreamWriter<ListDirectoryResponse>();
        await ipc.ListDirectory(new ListDirectoryRequest
        {
            EngineId = "eng-1",
            SessionToken = auth1.SessionToken,
            CurrentVirtualCwd = "/",
            TargetPath = "/allowed",
        }, listWriter, new TestServerCallContext());
        listWriter.Items.SelectMany(r => r.Entries).Select(e => e.Name).Should().Contain("hello.txt");

        // Download /allowed/hello.txt + CloseRead (BytesSent > 0)
        OpenReadResponse openRead = await ipc.OpenRead(new OpenReadRequest
        {
            EngineId = "eng-1",
            SessionToken = auth1.SessionToken,
            TransferId = "tx-ext-dl",
            CurrentVirtualCwd = "/",
            TargetPath = "/allowed/hello.txt",
        }, new TestServerCallContext());
        openRead.Status.Code.Should().Be(ProtoErrorCode.Ok);

        CloseReadResponse closeRead = await ipc.CloseRead(new CloseReadRequest
        {
            EngineId = "eng-1",
            SessionToken = auth1.SessionToken,
            ReadHandle = openRead.ReadHandle,
            BytesSent = payload.Length,
            Completed = true,
        }, new TestServerCallContext());
        closeRead.Status.Code.Should().Be(ProtoErrorCode.Ok);

        // ライブテレメトリーのセッション転送量確認
        SessionLiveTelemetrySnapshot live = telemetry.GetSessionSnapshots([session]).Single();
        live.SessionUploadBytes.Should().Be(payload.Length);
        live.SessionDownloadBytes.Should().Be(payload.Length);

        // 5) VFS ACL Deny (/denied/secret.txt は拒否)
        OpenReadResponse deniedRead = await ipc.OpenRead(new OpenReadRequest
        {
            EngineId = "eng-1",
            SessionToken = auth1.SessionToken,
            TransferId = "tx-ext-deny",
            CurrentVirtualCwd = "/",
            TargetPath = "/denied/secret.txt",
        }, new TestServerCallContext());
        deniedRead.Status.Code.Should().Be(ProtoErrorCode.AccessDenied);

        // 6) 監査ログに providerId が記録され、パスワード平文が一切含まれないこと
        using (IServiceScope scope = env.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<AuditLogEntity> logs = await db.AuditLogs.AsNoTracking().ToListAsync();
            logs.Should().Contain(l => l.Action == "FTP_LOGIN_SUCCESS" && l.DetailJson.Contains("\"ldap\""));
            foreach (AuditLogEntity log in logs)
            {
                (log.DetailJson ?? string.Empty).Should().NotContain(extPassword);
                log.TargetResource.Should().NotContain(extPassword);
            }
        }
    }

    /// <summary>
    /// [UT_AUTH_EXT_004_ExternalProviderOrdering_InvalidCredentialsStopsFallback_UserNotFoundContinues]
    /// 優先度順に評価され、<see cref="FtpAuthStatus.UserNotFound"/> 時のみ次プロバイダへ進み、
    /// <see cref="FtpAuthStatus.InvalidCredentials"/> 時は即座に失敗確定して後続プロバイダが呼ばれないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_AUTH_EXT_004_ExternalProviderOrdering_InvalidCredentialsStopsFallback_UserNotFoundContinues()
    {
        await using TestAuthEnvironment env = await TestAuthEnvironment.CreateAsync();

        var first = new MockExternalFtpAuthProvider("dir1", "Dir 1", 200)
        {
            Handler = (req, _) => req.Username switch
            {
                "in_dir1" => Task.FromResult(FtpAuthResult.InvalidCredentials("bad password")),
                "in_dir2" => Task.FromResult(FtpAuthResult.UserNotFound()),
                _ => Task.FromResult(FtpAuthResult.UserNotFound()),
            },
        };
        var second = new MockExternalFtpAuthProvider("dir2", "Dir 2", 300)
        {
            Handler = (req, _) => req.Username == "in_dir2"
                ? Task.FromResult(FtpAuthResult.Succeeded(new FtpExternalIdentity("dir2", "sub-2", "in_dir2")))
                : Task.FromResult(FtpAuthResult.Succeeded(new FtpExternalIdentity("dir2", "sub-wrong", req.Username))),
        };

        var registry = new FtpAuthProviderRegistry([second, first]);
        DbUserAuthenticator auth = env.CreateAuthenticator(registry);

        // dir1 が InvalidCredentials を返した場合は dir2 を呼ばず即座に失敗
        VfsResult<AuthenticatedUser> r1 = await auth.AuthenticateAsync("in_dir1", "wrong-pass", "10.0.1.1", true);
        r1.IsSuccess.Should().BeFalse();
        first.CallCount.Should().Be(1);
        second.CallCount.Should().Be(0);

        // dir1 が UserNotFound の場合は dir2 へ継続し成功
        VfsResult<AuthenticatedUser> r2 = await auth.AuthenticateAsync("in_dir2", "ok-pass", "10.0.1.2", true);
        r2.IsSuccess.Should().BeTrue();
        r2.Value!.AuthProviderId.Should().Be("dir2");
        first.CallCount.Should().Be(2);
        second.CallCount.Should().Be(1);
    }

    /// <summary>
    /// [UT_AUTH_EXT_005_FaultIsolation_ExceptionAndTimeoutDoNotCrashAndDoNotAffectLocalUsers]
    /// 外部プロバイダが例外送出またはタイムアウトしてもサーバーが落ちず安全に隔離・監査記録され、
    /// パスワード平文がログへ漏洩せず、既存ローカルユーザーのログインへ影響しないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_AUTH_EXT_005_FaultIsolation_ExceptionAndTimeoutDoNotCrashAndDoNotAffectLocalUsers()
    {
        await using TestAuthEnvironment env = await TestAuthEnvironment.CreateAsync();
        var pwHasher = env.Services.GetRequiredService<PasswordHasher>();
        await env.SeedLocalUserAsync("local_ok", pwHasher.HashPassword("LocalOk!123"), isEnabled: true);

        const string sensitivePass = "SuperSecretPwd!888";
        var throwingProvider = new MockExternalFtpAuthProvider("throwing", "Throwing Provider", 200)
        {
            Handler = (_, _) => throw new InvalidOperationException($"bind failed for {sensitivePass}"),
        };
        var slowProvider = new MockExternalFtpAuthProvider("slow", "Slow Provider", 210, TimeSpan.FromMilliseconds(80))
        {
            Handler = async (_, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return FtpAuthResult.UserNotFound();
            },
        };
        var unavailableWithPwd = new MockExternalFtpAuthProvider("leak", "Leak Provider", 220)
        {
            Handler = (_, _) => Task.FromResult(FtpAuthResult.Unavailable($"ldap error echo={sensitivePass}")),
        };

        var registry = new FtpAuthProviderRegistry([unavailableWithPwd, slowProvider, throwingProvider]);
        DbUserAuthenticator auth = env.CreateAuthenticator(registry);

        VfsResult<AuthenticatedUser> extFail = await auth.AuthenticateAsync("ghost", sensitivePass, "10.0.2.1", true);
        extFail.IsSuccess.Should().BeFalse();
        extFail.ErrorCode.Should().Be(CoreErrorCode.AuthInvalidCredentials);

        // 既存ローカルユーザーは問題なくログイン可能
        VfsResult<AuthenticatedUser> localOk = await auth.AuthenticateAsync("local_ok", "LocalOk!123", "10.0.2.1", true);
        localOk.IsSuccess.Should().BeTrue();
        localOk.Value!.AuthProviderId.Should().Be("local");

        using (IServiceScope scope = env.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<AuditLogEntity> logs = await db.AuditLogs.AsNoTracking().ToListAsync();
            logs.Count(l => l.Action == "FTP_AUTH_PROVIDER_UNAVAILABLE").Should().Be(3);
            foreach (AuditLogEntity log in logs)
            {
                (log.DetailJson ?? string.Empty).Should().NotContain(sensitivePass);
            }
        }
    }

    /// <summary>
    /// [UT_AUTH_EXT_006_BruteForceIpBlock_TriggersOnRepeatedExternalAuthFailures]
    /// 外部認証失敗が連続した際に自動 IP ブロックが発動し、ブロック後の試行が外部プロバイダ呼び出し前に <see cref="CoreErrorCode.RateLimited"/> で遮断されることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_AUTH_EXT_006_BruteForceIpBlock_TriggersOnRepeatedExternalAuthFailures()
    {
        await using TestAuthEnvironment env = await TestAuthEnvironment.CreateAsync();
        var ipBlockSvc = env.Services.GetRequiredService<IpBlockService>();
        ipBlockSvc.UpdatePolicy(new IpBlockPolicyConfiguration(
            Enabled: true,
            MaxFailedAttempts: 3,
            WindowMinutes: 10,
            BlockDurationMinutes: 30,
            MonitorFtpLogin: true,
            MonitorManagementLogin: true));

        var mockExternal = new MockExternalFtpAuthProvider("ldap", "LDAP", 200)
        {
            Handler = (_, _) => Task.FromResult(FtpAuthResult.InvalidCredentials("bad pwd")),
        };
        var registry = new FtpAuthProviderRegistry([mockExternal]);
        DbUserAuthenticator auth = env.CreateAuthenticator(registry, ipBlockSvc);

        const string attackerIp = "203.0.113.55";
        (await auth.AuthenticateAsync("ext_target", "bad1", attackerIp, true)).ErrorCode.Should().Be(CoreErrorCode.AuthInvalidCredentials);
        (await auth.AuthenticateAsync("ext_target", "bad2", attackerIp, true)).ErrorCode.Should().Be(CoreErrorCode.AuthInvalidCredentials);
        (await auth.AuthenticateAsync("ext_target", "bad3", attackerIp, true)).ErrorCode.Should().Be(CoreErrorCode.RateLimited);
        mockExternal.CallCount.Should().Be(3);

        // 4 回目は最前段の IP ブロックで遮断され、外部プロバイダは呼ばれないこと
        (await auth.AuthenticateAsync("ext_target", "bad4", attackerIp, true)).ErrorCode.Should().Be(CoreErrorCode.RateLimited);
        mockExternal.CallCount.Should().Be(3);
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

    private static Task<AuthenticateResponse> AuthenticateViaIpcAsync(
        EngineIpcService ipc,
        string username,
        string password,
        string clientIp,
        bool isTls) =>
        ipc.Authenticate(
            new AuthenticateRequest
            {
                EngineId = "eng-1",
                Username = username,
                Password = password,
                ClientIp = clientIp,
                ClientPort = 51234,
                IsTls = isTls,
                Protocol = isTls ? "ExplicitFTPS" : "FTP",
            },
            new TestServerCallContext());

    /// <summary>
    /// [MockExternalFtpAuthProvider] 単体・結合テスト用の外部 <see cref="IFtpAuthProvider"/> モック実装です。
    /// </summary>
    private sealed class MockExternalFtpAuthProvider(
        string providerId,
        string displayName,
        int priority = 200,
        TimeSpan? timeout = null) : IFtpAuthProvider
    {
        private int _callCount;

        public string ProviderId => providerId;
        public string DisplayName => displayName;
        public int Priority => priority;
        public TimeSpan Timeout => timeout ?? TimeSpan.FromSeconds(5);
        public int CallCount => Volatile.Read(ref _callCount);
        public Func<FtpAuthRequest, CancellationToken, Task<FtpAuthResult>>? Handler { get; set; }

        public Task<FtpAuthResult> AuthenticateAsync(FtpAuthRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref _callCount);
            return Handler is not null
                ? Handler(request, ct)
                : Task.FromResult(FtpAuthResult.UserNotFound());
        }
    }

    private sealed class RecordingLoginHook : IFtpEventHook
    {
        public string HookId => "test.recording.login";
        public List<FtpLoginContext> PostLoginContexts { get; } = [];

        public Task OnPostLoginAsync(FtpLoginContext ctx, CancellationToken ct)
        {
            PostLoginContexts.Add(ctx);
            return Task.CompletedTask;
        }
    }

    private sealed class TestAuthEnvironment : IAsyncDisposable
    {
        private readonly SqliteConnection _sqlite;
        private readonly ServiceProvider _services;

        private TestAuthEnvironment(SqliteConnection sqlite, ServiceProvider services)
        {
            _sqlite = sqlite;
            _services = services;
        }

        public IServiceProvider Services => _services;

        public static async Task<TestAuthEnvironment> CreateAsync()
        {
            var sqlite = new SqliteConnection("Data Source=:memory:");
            await sqlite.OpenAsync();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(TimeProvider.System);
            services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            services.AddSingleton<PasswordHasher>();
            services.AddSingleton<AccountLockoutPolicyService>();
            services.AddSingleton<DashboardTelemetryService>();
            services.AddSingleton<IDashboardTelemetryService>(sp => sp.GetRequiredService<DashboardTelemetryService>());
            services.AddSingleton<IpBlockService>();
            services.AddSingleton<IIpBlockService>(sp => sp.GetRequiredService<IpBlockService>());
            services.AddScoped<IAuditLogService, AuditLogService>();

            ServiceProvider provider = services.BuildServiceProvider();
            using (IServiceScope scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            return new TestAuthEnvironment(sqlite, provider);
        }

        public DbUserAuthenticator CreateAuthenticator(
            IFtpAuthProviderRegistry? registry = null,
            IIpBlockService? ipBlockService = null) =>
            new(
                _services.GetRequiredService<IServiceScopeFactory>(),
                _services.GetRequiredService<PasswordHasher>(),
                _services.GetRequiredService<AccountLockoutPolicyService>(),
                _services.GetRequiredService<IDashboardTelemetryService>(),
                TimeProvider.System,
                NullLogger<DbUserAuthenticator>.Instance,
                notificationService: null,
                ipBlockService: ipBlockService,
                maintenanceCoordinator: null,
                authProviderRegistry: registry,
                pathNormalizer: new VfsPathNormalizer());

        public async Task SeedLocalUserAsync(
            string username,
            string passwordHash,
            bool isEnabled,
            bool isLocked = false,
            DateTimeOffset? lockedUntil = null)
        {
            using IServiceScope scope = _services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            db.FtpUsers.Add(new FtpUserEntity
            {
                Username = username,
                PasswordHash = passwordHash,
                IsEnabled = isEnabled,
                IsLocked = isLocked,
                LockedUntil = lockedUntil,
                HomeVirtualPath = "/",
                UserLevel = "Normal",
            });
            await db.SaveChangesAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await _services.DisposeAsync();
            await _sqlite.DisposeAsync();
        }
    }

    private sealed class CollectingStreamWriter<T> : IServerStreamWriter<T>
    {
        public List<T> Items { get; } = [];
        public WriteOptions? WriteOptions { get; set; }

        public Task WriteAsync(T message)
        {
            Items.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class SingleChunkStreamReader(WriteFileRequest item) : IAsyncStreamReader<WriteFileRequest>
    {
        private bool _moved;

        public WriteFileRequest Current => item;

        public Task<bool> MoveNext(CancellationToken cancellationToken)
        {
            if (_moved)
            {
                return Task.FromResult(false);
            }

            _moved = true;
            return Task.FromResult(true);
        }
    }

    private sealed class TestServerCallContext : ServerCallContext
    {
        protected override string MethodCore => "test";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "127.0.0.1";
        protected override DateTime DeadlineCore => DateTime.MaxValue;
        protected override Metadata RequestHeadersCore { get; } = new();
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore { get; } = new();
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore => new(string.Empty, new Dictionary<string, List<AuthProperty>>());
        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotSupportedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}

