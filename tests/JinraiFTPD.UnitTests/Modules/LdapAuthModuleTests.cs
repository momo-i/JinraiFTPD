// ============================================================================
// ファイル名 : LdapAuthModuleTests.cs
// 機能概要   : Phase 2 Step 5-2（純粋 .NET 10 LDAP v3 / BER クライアント・LdapFtpAuthProvider・LdapModule・MockLdapServer 結合）のテスト
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Collections.Concurrent;
using System.Formats.Asn1;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Auth;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Host;
using JinraiFTPD.Host.Auth;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Module.Auth.Ldap;
using JinraiFTPD.Vfs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ProtoErrorCode = JinraiFTPD.Contracts.Ipc.V1.ErrorCode;
using ProtoWriteMode = JinraiFTPD.Contracts.Ipc.V1.WriteMode;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [LdapAuthModuleTests] インプロセス・モック LDAP v3 サーバーを用いて、フィルタエスケープ、BER コーデック、
/// Search+Bind / Direct Bind、グループ解決、RequiredGroups、LDAPS/StartTLS、障害隔離、疎通 API、Host IPC 連携を検証します。
/// </summary>
public sealed class LdapAuthModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai_ldap_test_{Guid.NewGuid():N}");

    /// <summary>
    /// [UT_LDAP_001_FilterEscapeDnHelperAndBerEncoding_PreventInjectionAndExtractCn]
    /// RFC 4515 フィルタ値エスケープ、BER エンコード、RFC 4514 DN 値エスケープ・CN 抽出、および不正構文検知を検証します。
    /// </summary>
    [Fact]
    public void UT_LDAP_001_FilterEscapeDnHelperAndBerEncoding_PreventInjectionAndExtractCn()
    {
        string escaped = LdapFilterEncoder.EscapeFilterValue("admin)(|(uid=*))\0\\*");
        escaped.Should().Be(@"admin\29\28|\28uid=\2a\29\29\00\5c\2a");
        escaped.Should().NotContain("(").And.NotContain(")").And.NotContain("*");

        // 複合フィルタが正しくパース・BER エンコードされること（エスケープ済み攻撃文字は Equality 値として閉じ込められる）
        string safeFilter = $"(&(objectClass=person)(|(uid={escaped})(sAMAccountName={escaped})))";
        LdapFilterNode node = LdapFilterParser.Parse(safeFilter);
        node.Should().BeOfType<AndFilterNode>();

        var writer = new AsnWriter(AsnEncodingRules.BER);
        node.WriteBer(writer);
        writer.Encode().Should().NotBeEmpty();

        // 部分一致・存在・否定・比較フィルタのパース検証
        LdapFilterParser.Parse("(!(disabled=true))").Should().BeOfType<NotFilterNode>();
        LdapFilterParser.Parse("(objectClass=*)").Should().BeOfType<PresentFilterNode>();
        LdapFilterParser.Parse("(uid=ali*ce*)").Should().BeOfType<SubstringsFilterNode>();
        LdapFilterParser.Parse("(uidNumber>=1000)").Should().BeOfType<GreaterOrEqualFilterNode>();
        LdapFilterParser.Parse("(uidNumber<=2000)").Should().BeOfType<LessOrEqualFilterNode>();

        // 不正構文は FormatException
        ((Action)(() => LdapFilterParser.Parse("(&(uid=alice"))).Should().Throw<FormatException>();
        ((Action)(() => LdapFilterParser.Parse("(uid=alice))"))).Should().Throw<FormatException>();
        ((Action)(() => LdapFilterParser.Parse("(&)"))).Should().Throw<FormatException>();
        ((Action)(() => LdapFilterParser.Parse("(uid=\\zz)"))).Should().Throw<FormatException>();

        // RFC 4514 DN エスケープおよび CN 抽出（エスケープ済みカンマ対応）
        LdapDnHelper.EscapeDnValue("Alice, Smith+Dev").Should().Be(@"Alice\, Smith\+Dev");
        LdapDnHelper.EscapeDnValue("#leading ").Should().Be(@"\#leading\ ");
        LdapDnHelper.ExpandUserDnTemplate("uid={username},ou=users,dc=example,dc=com", "alice,cn=admin")
            .Should().Be(@"uid=alice\,cn\=admin,ou=users,dc=example,dc=com");
        LdapDnHelper.ExpandUserDnTemplate("{username}@example.com", "alice")
            .Should().Be("alice@example.com");
        ((Action)(() => LdapDnHelper.ExpandUserDnTemplate("{username}@example.com", "alice\r\n")))
            .Should().Throw<ArgumentException>();

        LdapDnHelper.ExtractFirstRdnValue("CN=FTP Admins,OU=Groups,DC=example,DC=com").Should().Be("FTP Admins");
        LdapDnHelper.ExtractFirstRdnValue(@"CN=Ops\, Team A,OU=Groups,DC=example,DC=com").Should().Be("Ops, Team A");
        LdapDnHelper.ExtractFirstRdnValue("plain-group").Should().Be("plain-group");
    }

    /// <summary>
    /// [UT_LDAP_002_SearchAndBind_Success_GroupMappingAndCnMatch]
    /// Search+Bind モード（サービスアカウント Bind → ユーザー検索 → 実ユーザー Bind）で認証成功し、
    /// <c>memberOf</c> が <c>GroupMapping</c>（完全 DN 優先 / CN 一致）・CN フォールバック・<c>DefaultGroup</c> でマッピングされることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_002_SearchAndBind_Success_GroupMappingAndCnMatch()
    {
        await using var server = new MockLdapServer(LdapSecurityMode.Plain);
        server.AddServiceAccount("cn=svc,dc=example,dc=com", "SvcPass!1");
        server.AddUser(
            dn: "uid=alice,ou=users,dc=example,dc=com",
            password: "AliceLdapPassword!1",
            attributes: new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["objectClass"] = ["person", "inetOrgPerson"],
                ["uid"] = ["alice"],
                ["cn"] = ["Alice Example"],
                ["displayName"] = ["Alice Display"],
                ["entryUUID"] = ["uuid-alice-001"],
                ["memberOf"] =
                [
                    "CN=FTP Admins,OU=Groups,DC=example,DC=com",
                    "CN=DevTeam,OU=Groups,DC=example,DC=com",
                    "CN=UnmappedGroup,OU=Groups,DC=example,DC=com",
                ],
            });
        await server.StartAsync();

        var options = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = server.Port,
            SecurityMode = "Plain",
            BaseDn = "dc=example,dc=com",
            BindDn = "cn=svc,dc=example,dc=com",
            BindPassword = "SvcPass!1",
            GroupMapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["CN=FTP Admins,OU=Groups,DC=example,DC=com"] = "admins",
                ["devteam"] = "developers",
            },
            DefaultGroup = "ftp-users",
        };
        options.Validate();

        var provider = new LdapFtpAuthProvider(options, new LdapClient(options));
        FtpAuthResult res = await provider.AuthenticateAsync(new FtpAuthRequest("alice", "AliceLdapPassword!1", "127.0.0.1", true), CancellationToken.None);

        res.Status.Should().Be(FtpAuthStatus.Succeeded);
        res.Identity.Should().NotBeNull();
        res.Identity!.ProviderId.Should().Be("ldap");
        res.Identity.ExternalSubjectId.Should().Be("uuid-alice-001");
        res.Identity.DisplayName.Should().Be("Alice Display");
        res.Identity.MappedLocalGroupNames.Should().Contain(["admins", "developers", "UnmappedGroup", "ftp-users"]);
    }

    /// <summary>
    /// [UT_LDAP_003_InvalidPassword_UserNotFound_AmbiguousMatch_EmptyPassword_AndInjectionDefense]
    /// パスワード誤り・未存在・複数件一致・空パスワード（通信 0 回）・および LDAP インジェクション（<c>*)(|(uid=*))</c>）防御を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_003_InvalidPassword_UserNotFound_AmbiguousMatch_EmptyPassword_AndInjectionDefense()
    {
        await using var server = new MockLdapServer(LdapSecurityMode.Plain);
        server.AddUser("uid=bob,ou=users,dc=example,dc=com", "CorrectBob!1", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["bob"],
            ["cn"] = ["Bob"],
        });
        server.AddUser("uid=dup1,ou=users,dc=example,dc=com", "Pwd1", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["dup"],
        });
        server.AddUser("uid=dup2,ou=users,dc=example,dc=com", "Pwd2", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["dup"],
        });
        await server.StartAsync();

        var options = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = server.Port,
            SecurityMode = "Plain",
            BaseDn = "dc=example,dc=com",
        };
        var provider = new LdapFtpAuthProvider(options, new LdapClient(options));

        // 1) 空パスワードはサーバー通信 0 回で拒否
        FtpAuthResult emptyRes = await provider.AuthenticateAsync(new FtpAuthRequest("bob", "", "127.0.0.1", true), CancellationToken.None);
        emptyRes.Status.Should().Be(FtpAuthStatus.InvalidCredentials);
        server.ConnectionCount.Should().Be(0);

        // 2) パスワード誤り
        (await provider.AuthenticateAsync(new FtpAuthRequest("bob", "WrongPass!", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.InvalidCredentials);

        // 3) 未存在ユーザー
        (await provider.AuthenticateAsync(new FtpAuthRequest("nobody", "AnyPass!", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.UserNotFound);

        // 4) 複数件一致（曖昧衝突）
        (await provider.AuthenticateAsync(new FtpAuthRequest("dup", "Pwd1", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.InvalidCredentials);

        // 5) LDAP インジェクション試行（バイパスされず UserNotFound）
        (await provider.AuthenticateAsync(new FtpAuthRequest("*)(|(uid=*))", "CorrectBob!1", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.UserNotFound);
    }

    /// <summary>
    /// [UT_LDAP_004_DirectBindMode_AndUpnTemplate_SuccessAndFailure]
    /// <c>UserDnTemplate</c> による Direct Bind（DN 形式および UPN 形式）の成功・失敗を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_004_DirectBindMode_AndUpnTemplate_SuccessAndFailure()
    {
        await using var server = new MockLdapServer(LdapSecurityMode.Plain);
        server.AddUser("uid=carol,ou=users,dc=example,dc=com", "CarolPwd!1", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["carol"],
            ["memberOf"] = ["CN=Ops,OU=Groups,DC=example,DC=com"],
        });
        server.AddServiceAccount("dave@example.com", "DaveUpnPwd!1");
        await server.StartAsync();

        var dnOpts = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = server.Port,
            SecurityMode = "Plain",
            BaseDn = "dc=example,dc=com",
            UserDnTemplate = "uid={username},ou=users,dc=example,dc=com",
        };
        var dnProvider = new LdapFtpAuthProvider(dnOpts, new LdapClient(dnOpts));
        FtpAuthResult dnOk = await dnProvider.AuthenticateAsync(new FtpAuthRequest("carol", "CarolPwd!1", "127.0.0.1", true), CancellationToken.None);
        dnOk.Status.Should().Be(FtpAuthStatus.Succeeded);
        dnOk.Identity!.MappedLocalGroupNames.Should().Contain("Ops");

        (await dnProvider.AuthenticateAsync(new FtpAuthRequest("carol", "Wrong!", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.InvalidCredentials);

        var upnOpts = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = server.Port,
            SecurityMode = "Plain",
            UserDnTemplate = "{username}@example.com",
        };
        var upnProvider = new LdapFtpAuthProvider(upnOpts, new LdapClient(upnOpts));
        (await upnProvider.AuthenticateAsync(new FtpAuthRequest("dave", "DaveUpnPwd!1", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.Succeeded);
        (await upnProvider.AuthenticateAsync(new FtpAuthRequest("dave", "Wrong!", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.InvalidCredentials);
    }

    /// <summary>
    /// [UT_LDAP_005_GroupSearchFilter_AndRequiredGroups_Enforcement]
    /// <c>GroupSearchFilter</c> による追加グループ取得および <c>RequiredGroups</c> 未所属ユーザーの拒否を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_005_GroupSearchFilter_AndRequiredGroups_Enforcement()
    {
        await using var server = new MockLdapServer(LdapSecurityMode.Plain);
        server.AddServiceAccount("cn=svc,dc=example,dc=com", "SvcPass!1");
        server.AddUser("uid=allowed_u,ou=users,dc=example,dc=com", "Pass!1", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["allowed_u"],
        });
        server.AddUser("uid=denied_u,ou=users,dc=example,dc=com", "Pass!1", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["denied_u"],
        });
        server.AddGroup("cn=sftp-users,ou=groups,dc=example,dc=com", "sftp-users", ["uid=allowed_u,ou=users,dc=example,dc=com"]);
        await server.StartAsync();

        var options = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = server.Port,
            SecurityMode = "Plain",
            BaseDn = "dc=example,dc=com",
            BindDn = "cn=svc,dc=example,dc=com",
            BindPassword = "SvcPass!1",
            GroupSearchFilter = "(&(objectClass=groupOfNames)(member={userDn}))",
            GroupMapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["sftp-users"] = "eng-ftp" },
            RequiredGroups = ["eng-ftp"],
        };
        var provider = new LdapFtpAuthProvider(options, new LdapClient(options));

        FtpAuthResult ok = await provider.AuthenticateAsync(new FtpAuthRequest("allowed_u", "Pass!1", "127.0.0.1", true), CancellationToken.None);
        ok.Status.Should().Be(FtpAuthStatus.Succeeded);
        ok.Identity!.MappedLocalGroupNames.Should().Contain("eng-ftp");

        FtpAuthResult denied = await provider.AuthenticateAsync(new FtpAuthRequest("denied_u", "Pass!1", "127.0.0.1", true), CancellationToken.None);
        denied.Status.Should().Be(FtpAuthStatus.InvalidCredentials);
    }

    /// <summary>
    /// [UT_LDAP_006_TlsModes_LdapsAndStartTls_AllowUntrustedVsStrictValidation]
    /// <c>Ldaps</c> および <c>StartTls</c> の両モードで、自己署名テスト証明書が
    /// <c>AllowUntrustedCertificate = true</c> で成功し、既定 <c>false</c> で拒否（<c>Unavailable</c>）されることを検証します。
    /// </summary>
    /// <param name="mode">検証対象の TLS セキュリティモード。</param>
    /// <returns>非同期検証タスク。</returns>
    [Theory]
    [InlineData(LdapSecurityMode.Ldaps)]
    [InlineData(LdapSecurityMode.StartTls)]
    public async Task UT_LDAP_006_TlsModes_LdapsAndStartTls_AllowUntrustedVsStrictValidation(LdapSecurityMode mode)
    {
        using X509Certificate2 cert = CreateSelfSignedServerCertificate();
        await using var server = new MockLdapServer(mode, cert);
        server.AddUser("uid=tls_user,ou=users,dc=example,dc=com", "TlsPass!1", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["tls_user"],
        });
        await server.StartAsync();

        var trustedOpts = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = server.Port,
            SecurityMode = mode.ToString(),
            BaseDn = "dc=example,dc=com",
            AllowUntrustedCertificate = true,
        };
        var trustedProvider = new LdapFtpAuthProvider(trustedOpts, new LdapClient(trustedOpts));
        (await trustedProvider.AuthenticateAsync(new FtpAuthRequest("tls_user", "TlsPass!1", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.Succeeded);

        var strictOpts = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = server.Port,
            SecurityMode = mode.ToString(),
            BaseDn = "dc=example,dc=com",
            AllowUntrustedCertificate = false,
        };
        var strictProvider = new LdapFtpAuthProvider(strictOpts, new LdapClient(strictOpts));
        (await strictProvider.AuthenticateAsync(new FtpAuthRequest("tls_user", "TlsPass!1", "127.0.0.1", true), CancellationToken.None))
            .Status.Should().Be(FtpAuthStatus.Unavailable);
    }

    /// <summary>
    /// [UT_LDAP_007_UnreachableAndTimeout_ReturnUnavailableSafelyWithoutLeakingSecrets]
    /// サーバー停止中および応答タイムアウト時に例外で落ちず <c>Unavailable</c> を返し、パスワードを含まないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_007_UnreachableAndTimeout_ReturnUnavailableSafelyWithoutLeakingSecrets()
    {
        const string secretPass = "DoNotLeakThisPass!99";

        // 1) 停止済みポートへの接続
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int unusedPort = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var downOpts = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = unusedPort,
            SecurityMode = "Plain",
            BaseDn = "dc=example,dc=com",
            TimeoutSeconds = 2,
        };
        var downProvider = new LdapFtpAuthProvider(downOpts, new LdapClient(downOpts));
        FtpAuthResult downRes = await downProvider.AuthenticateAsync(new FtpAuthRequest("ghost", secretPass, "127.0.0.1", true), CancellationToken.None);
        downRes.Status.Should().Be(FtpAuthStatus.Unavailable);
        (downRes.FailureReason ?? string.Empty).Should().NotContain(secretPass);

        // 2) 応答遅延によるタイムアウト
        await using var slowServer = new MockLdapServer(LdapSecurityMode.Plain)
        {
            ResponseDelay = TimeSpan.FromSeconds(5),
        };
        await slowServer.StartAsync();

        var slowOpts = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = slowServer.Port,
            SecurityMode = "Plain",
            BaseDn = "dc=example,dc=com",
            TimeoutSeconds = 1,
        };
        var slowProvider = new LdapFtpAuthProvider(slowOpts, new LdapClient(slowOpts));
        FtpAuthResult slowRes = await slowProvider.AuthenticateAsync(new FtpAuthRequest("slow_u", secretPass, "127.0.0.1", true), CancellationToken.None);
        slowRes.Status.Should().Be(FtpAuthStatus.Unavailable);
        (slowRes.FailureReason ?? string.Empty).Should().NotContain(secretPass);
    }

    /// <summary>
    /// [UT_LDAP_008_ModuleLifecycle_DisabledVsEnabled_ValidateSettings_AndHealthApi]
    /// <c>Enabled: false</c> 時の未登録、設定バリデーション、および <c>GET /api/v1/modules/ldap/health</c> の 401/200 応答と機密非漏洩を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_008_ModuleLifecycle_DisabledVsEnabled_ValidateSettings_AndHealthApi()
    {
        // 1) Enabled: false -> IFtpAuthProviderRegistry に ldap が登録されない
        IConfiguration disabledCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.auth.ldap:Enabled"] = "false",
            })
            .Build();
        var disabledServices = new ServiceCollection();
        disabledServices.AddLogging();
        JinraiModuleLoadResult disabledLoad = JinraiModuleLoader.LoadAndConfigure([new LdapModule()], disabledServices, disabledCfg);
        disabledServices.AddSingleton<IFtpAuthProviderRegistry, FtpAuthProviderRegistry>();
        using (ServiceProvider disabledSp = disabledServices.BuildServiceProvider())
        {
            disabledSp.GetRequiredService<IFtpAuthProviderRegistry>().GetProviders().Should().BeEmpty();
            disabledLoad.Registry.GetModules().Single().State.Should().Be(ModuleState.Disabled);
        }

        // 2) ValidateSettings
        var module = new LdapModule();
        IConfiguration invalidCfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Host"] = "",
                ["Port"] = "99999",
                ["SecurityMode"] = "InvalidMode",
                ["BaseDn"] = "",
                ["UserSearchFilter"] = "(uid=fixed)",
                ["DefaultUserLevel"] = "GodMode",
            })
            .Build();
        IReadOnlyList<string> validationErrors = module.ValidateSettings(invalidCfg, enabled: true);
        validationErrors.Should().HaveCountGreaterThanOrEqualTo(5);

        // 3) Enabled: true -> GET /api/v1/modules/ldap/health (401 -> 200 reachable=true -> server stop -> reachable=false)
        const string bindSecret = "ServiceBindSecret!777";
        await using var server = new MockLdapServer(LdapSecurityMode.Plain);
        server.AddServiceAccount("cn=svc,dc=example,dc=com", bindSecret);
        await server.StartAsync();

        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Modules:jinrai.auth.ldap:Enabled"] = "true",
            ["Modules:jinrai.auth.ldap:Settings:Host"] = "127.0.0.1",
            ["Modules:jinrai.auth.ldap:Settings:Port"] = server.Port.ToString(),
            ["Modules:jinrai.auth.ldap:Settings:SecurityMode"] = "Plain",
            ["Modules:jinrai.auth.ldap:Settings:BaseDn"] = "dc=example,dc=com",
            ["Modules:jinrai.auth.ldap:Settings:BindDn"] = "cn=svc,dc=example,dc=com",
            ["Modules:jinrai.auth.ldap:Settings:BindPassword"] = bindSecret,
        });
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddJinraiFtpdManagementApi();

        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure([new LdapModule()], builder.Services, builder.Configuration);
        builder.Services.AddSingleton(loadResult);
        builder.Services.AddSingleton<IJinraiModuleRegistry>(loadResult.Registry);
        builder.Services.AddSingleton<IFtpAuthProviderRegistry, FtpAuthProviderRegistry>();

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        app.UseJinraiFtpdManagementApi();
        foreach (IJinraiModule m in loadResult.EnabledModules)
        {
            m.MapEndpoints(app);
        }

        await app.StartAsync();
        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string token = sessions.CreateSession(Guid.CreateVersion7(), "aud1", "Auditor").Token;

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            (await client.GetAsync(LdapModule.HealthEndpointPath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            using var reqUp = new HttpRequestMessage(HttpMethod.Get, LdapModule.HealthEndpointPath);
            reqUp.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage respUp = await client.SendAsync(reqUp);
            respUp.StatusCode.Should().Be(HttpStatusCode.OK);
            string rawUp = await respUp.Content.ReadAsStringAsync();
            rawUp.Should().NotContain(bindSecret);
            LdapHealthResponse? upDto = await respUp.Content.ReadFromJsonAsync<LdapHealthResponse>();
            upDto!.Reachable.Should().BeTrue();
            upDto.BindSucceeded.Should().BeTrue();
            upDto.BaseDnChecked.Should().BeTrue();

            await server.StopAsync();

            using var reqDown = new HttpRequestMessage(HttpMethod.Get, LdapModule.HealthEndpointPath);
            reqDown.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            HttpResponseMessage respDown = await client.SendAsync(reqDown);
            respDown.StatusCode.Should().Be(HttpStatusCode.OK);
            LdapHealthResponse? downDto = await respDown.Content.ReadFromJsonAsync<LdapHealthResponse>();
            downDto!.Reachable.Should().BeFalse();
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_LDAP_009_HostIpcEndToEnd_LdapUserGroupAclAndLocalCollisionPrevention]
    /// Host の IPC 認証経路を通じて、LDAP ユーザーが認証 → マッピング先グループの VFS ACL でファイル操作完走し、
    /// 同名ローカルユーザーの認証が LDAP によってバイパスされないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_LDAP_009_HostIpcEndToEnd_LdapUserGroupAclAndLocalCollisionPrevention()
    {
        Directory.CreateDirectory(_tempRoot);
        string vfsRoot = Path.Combine(_tempRoot, "vfs");
        Directory.CreateDirectory(Path.Combine(vfsRoot, "eng"));
        Directory.CreateDirectory(Path.Combine(vfsRoot, "secret"));
        await File.WriteAllTextAsync(Path.Combine(vfsRoot, "secret", "key.txt"), "restricted");

        await using var ldapServer = new MockLdapServer(LdapSecurityMode.Plain);
        ldapServer.AddServiceAccount("cn=svc,dc=example,dc=com", "SvcPass!1");
        ldapServer.AddUser("uid=ldap_eng,ou=users,dc=example,dc=com", "LdapEng!1", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["ldap_eng"],
            ["entryUUID"] = ["uuid-eng-100"],
            ["memberOf"] = ["CN=FTP Engineers,OU=Groups,DC=example,DC=com"],
        });
        ldapServer.AddUser("uid=local_admin,ou=users,dc=example,dc=com", "LdapAttempt!1", new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["objectClass"] = ["person"],
            ["uid"] = ["local_admin"],
        });
        await ldapServer.StartAsync();

        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        services.AddSingleton<PasswordHasher>();
        services.AddSingleton<AccountLockoutPolicyService>();
        services.AddSingleton<DashboardTelemetryService>();
        services.AddSingleton<IDashboardTelemetryService>(sp => sp.GetRequiredService<DashboardTelemetryService>());
        services.AddScoped<IAuditLogService, AuditLogService>();

        await using ServiceProvider sp = services.BuildServiceProvider();
        using (IServiceScope scope = sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();

            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            db.FtpUsers.Add(new FtpUserEntity
            {
                Username = "local_admin",
                PasswordHash = hasher.HashPassword("RealLocalPass!1"),
                IsEnabled = true,
                HomeVirtualPath = "/",
                UserLevel = "Normal",
            });

            var engGroup = new FtpGroupEntity { Name = "engineers", IsEnabled = true };
            db.FtpGroups.Add(engGroup);
            db.Mounts.Add(new MountEntity
            {
                VirtualPath = "/",
                ProviderType = "Local",
                ProviderConfigEnc = vfsRoot,
                IsReadOnly = false,
                IsEnabled = true,
            });
            await db.SaveChangesAsync();

            db.AclEntries.AddRange(
                new AclEntryEntity
                {
                    VirtualPathPrefix = "/eng",
                    PrincipalType = "Group",
                    PrincipalId = engGroup.Id,
                    Effect = "Allow",
                    PermissionsMask = (int)(VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.CreateDir),
                    InheritToChildren = true,
                },
                new AclEntryEntity
                {
                    VirtualPathPrefix = "/secret",
                    PrincipalType = "Group",
                    PrincipalId = engGroup.Id,
                    Effect = "Deny",
                    PermissionsMask = (int)(VfsPermission.Read | VfsPermission.List | VfsPermission.Write | VfsPermission.Delete | VfsPermission.Rename | VfsPermission.CreateDir),
                    InheritToChildren = true,
                });
            await db.SaveChangesAsync();
        }

        var ldapOptions = new LdapOptions
        {
            Host = "127.0.0.1",
            Port = ldapServer.Port,
            SecurityMode = "Plain",
            BaseDn = "dc=example,dc=com",
            BindDn = "cn=svc,dc=example,dc=com",
            BindPassword = "SvcPass!1",
            GroupMapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["FTP Engineers"] = "engineers",
            },
        };
        var registry = new FtpAuthProviderRegistry([new LdapFtpAuthProvider(ldapOptions, new LdapClient(ldapOptions))]);
        var auth = new DbUserAuthenticator(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<PasswordHasher>(),
            sp.GetRequiredService<AccountLockoutPolicyService>(),
            sp.GetRequiredService<IDashboardTelemetryService>(),
            TimeProvider.System,
            NullLogger<DbUserAuthenticator>.Instance,
            authProviderRegistry: registry,
            pathNormalizer: new VfsPathNormalizer());

        var sessionManager = new InMemorySessionManager(auth);
        var ipc = new EngineIpcService(
            sessionManager,
            new DbVfsContextProvider(sp.GetRequiredService<IServiceScopeFactory>()),
            new VfsPathNormalizer(),
            new AclEvaluator(),
            new VfsService(),
            new QuotaCalculator(),
            new HandleTable(),
            new EngineEventHub(),
            NullLogger<EngineIpcService>.Instance,
            statsRecorder: new DbUserTransferStatsRecorder(sp.GetRequiredService<IServiceScopeFactory>()),
            telemetry: sp.GetRequiredService<IDashboardTelemetryService>());

        // 1) 同名ローカルユーザーは LDAP パスワードでログインできない
        AuthenticateResponse hijackResp = await ipc.Authenticate(new AuthenticateRequest
        {
            EngineId = "eng-1",
            Username = "local_admin",
            Password = "LdapAttempt!1",
            ClientIp = "127.0.0.1",
            ClientPort = 50001,
            IsTls = true,
            Protocol = "ExplicitFTPS",
        }, new TestServerCallContext());
        hijackResp.Status.Code.Should().Be(ProtoErrorCode.AuthInvalidCredentials);

        // 2) LDAP ユーザーが認証成功し、/eng へのアップロードが許可され /secret は拒否される
        AuthenticateResponse okResp = await ipc.Authenticate(new AuthenticateRequest
        {
            EngineId = "eng-1",
            Username = "ldap_eng",
            Password = "LdapEng!1",
            ClientIp = "127.0.0.1",
            ClientPort = 50002,
            IsTls = true,
            Protocol = "ExplicitFTPS",
        }, new TestServerCallContext());
        okResp.Status.Code.Should().Be(ProtoErrorCode.Ok);

        OpenWriteResponse ow = await ipc.OpenWrite(new OpenWriteRequest
        {
            EngineId = "eng-1",
            SessionToken = okResp.SessionToken,
            TransferId = "tx-ldap-1",
            CurrentVirtualCwd = "/",
            TargetPath = "/eng/report.txt",
            Mode = ProtoWriteMode.Overwrite,
        }, new TestServerCallContext());
        ow.Status.Code.Should().Be(ProtoErrorCode.Ok);

        await ipc.WriteFile(new SingleChunkStreamReader(new WriteFileRequest
        {
            EngineId = "eng-1",
            SessionToken = okResp.SessionToken,
            WriteHandle = ow.WriteHandle,
            Offset = 0,
            Data = ByteString.CopyFromUtf8("ldap upload ok"),
        }), new TestServerCallContext());

        (await ipc.CommitWrite(new CommitWriteRequest
        {
            EngineId = "eng-1",
            SessionToken = okResp.SessionToken,
            WriteHandle = ow.WriteHandle,
            IdempotencyKey = "idem-ldap-1",
        }, new TestServerCallContext())).Status.Code.Should().Be(ProtoErrorCode.Ok);

        (await ipc.OpenRead(new OpenReadRequest
        {
            EngineId = "eng-1",
            SessionToken = okResp.SessionToken,
            TransferId = "tx-ldap-deny",
            CurrentVirtualCwd = "/",
            TargetPath = "/secret/key.txt",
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

    /// <summary>
    /// [CreateSelfSignedServerCertificate] Windows Schannel でも秘密鍵にアクセス可能な自己署名テスト証明書を生成します。
    /// </summary>
    private static X509Certificate2 CreateSelfSignedServerCertificate()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=127.0.0.1", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        req.CertificateExtensions.Add(san.Build());
        using X509Certificate2 ephemeral = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        byte[] pfx = ephemeral.Export(X509ContentType.Pfx);
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>
    /// [MockLdapServer] Plain / StartTLS / LDAPS および Bind / Search / Extended(StartTLS) / Unbind に対応するテスト専用 LDAP v3 サーバーです。
    /// </summary>
    private sealed class MockLdapServer(LdapSecurityMode mode, X509Certificate2? serverCert = null) : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly ConcurrentDictionary<string, string> _credentials = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<MockEntry> _entries = [];
        private CancellationTokenSource? _cts;
        private Task? _acceptLoop;
        private int _connectionCount;

        public int Port { get; private set; }
        public int ConnectionCount => Volatile.Read(ref _connectionCount);
        public TimeSpan ResponseDelay { get; set; } = TimeSpan.Zero;

        public void AddServiceAccount(string dn, string password) => _credentials[dn] = password;

        public void AddUser(string dn, string password, Dictionary<string, IReadOnlyList<string>> attributes)
        {
            _credentials[dn] = password;
            _entries.Add(new MockEntry(dn, attributes));
        }

        public void AddGroup(string dn, string cn, IReadOnlyList<string> members)
        {
            _entries.Add(new MockEntry(dn, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["objectClass"] = ["groupOfNames"],
                ["cn"] = [cn],
                ["member"] = members,
            }));
        }

        public Task StartAsync()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _cts = new CancellationTokenSource();
            _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
            return Task.CompletedTask;
        }

        public async Task StopAsync()
        {
            if (_cts is null)
            {
                return;
            }

            await _cts.CancelAsync();
            _listener.Stop();
            if (_acceptLoop is not null)
            {
                try { await _acceptLoop; } catch { /* ignore */ }
            }

            _cts.Dispose();
            _cts = null;
        }

        public async ValueTask DisposeAsync() => await StopAsync();

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient tcp;
                try
                {
                    tcp = await _listener.AcceptTcpClientAsync(ct);
                }
                catch
                {
                    break;
                }

                Interlocked.Increment(ref _connectionCount);
                _ = Task.Run(() => HandleClientAsync(tcp, ct), ct);
            }
        }

        private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
        {
            Stream stream = tcp.GetStream();
            try
            {
                if (mode == LdapSecurityMode.Ldaps)
                {
                    var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
                    await ssl.AuthenticateAsServerAsync(serverCert!, clientCertificateRequired: false, checkCertificateRevocation: false);
                    stream = ssl;
                }

                while (!ct.IsCancellationRequested)
                {
                    byte[] raw;
                    try
                    {
                        raw = await LdapBerCodec.ReadMessageAsync(stream, ct);
                    }
                    catch
                    {
                        break;
                    }

                    if (ResponseDelay > TimeSpan.Zero)
                    {
                        await Task.Delay(ResponseDelay, ct);
                    }

                    var reader = new AsnReader(raw, AsnEncodingRules.BER);
                    AsnReader seq = reader.ReadSequence();
                    int msgId = (int)seq.ReadInteger();
                    Asn1Tag opTag = seq.PeekTag();

                    if (opTag == LdapBerCodec.UnbindRequestTag)
                    {
                        break;
                    }

                    if (opTag == LdapBerCodec.ExtendedRequestTag)
                    {
                        AsnReader ext = seq.ReadSequence(opTag);
                        string oid = Encoding.ASCII.GetString(ext.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: false)));
                        if (mode == LdapSecurityMode.StartTls && oid == LdapBerCodec.StartTlsOid && serverCert is not null)
                        {
                            byte[] okResp = EncodeSimpleResult(msgId, LdapBerCodec.ExtendedResponseTag, 0, LdapBerCodec.StartTlsOid);
                            await stream.WriteAsync(okResp, ct);
                            await stream.FlushAsync(ct);

                            var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
                            await ssl.AuthenticateAsServerAsync(serverCert, clientCertificateRequired: false, checkCertificateRevocation: false);
                            stream = ssl;
                        }
                        else
                        {
                            byte[] errResp = EncodeSimpleResult(msgId, LdapBerCodec.ExtendedResponseTag, 2);
                            await stream.WriteAsync(errResp, ct);
                            await stream.FlushAsync(ct);
                        }

                        continue;
                    }

                    if (opTag == LdapBerCodec.BindRequestTag)
                    {
                        AsnReader bind = seq.ReadSequence(opTag);
                        _ = bind.ReadInteger(); // version
                        string dn = Encoding.UTF8.GetString(bind.ReadOctetString());
                        string password = Encoding.UTF8.GetString(bind.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: false)));

                        int resultCode = !string.IsNullOrEmpty(password)
                            && _credentials.TryGetValue(dn, out string? expected)
                            && string.Equals(expected, password, StringComparison.Ordinal)
                            ? 0
                            : 49;

                        byte[] resp = EncodeSimpleResult(msgId, LdapBerCodec.BindResponseTag, resultCode);
                        await stream.WriteAsync(resp, ct);
                        await stream.FlushAsync(ct);
                        continue;
                    }

                    if (opTag == LdapBerCodec.SearchRequestTag)
                    {
                        AsnReader search = seq.ReadSequence(opTag);
                        string baseDn = Encoding.UTF8.GetString(search.ReadOctetString());
                        _ = LdapBerCodec.ReadEnumeratedAsInt32(search); // scope
                        _ = LdapBerCodec.ReadEnumeratedAsInt32(search); // deref
                        int sizeLimit = (int)search.ReadInteger();
                        _ = search.ReadInteger(); // timeLimit
                        _ = search.ReadBoolean(); // typesOnly
                        ReadOnlyMemory<byte> filterBytes = search.ReadEncodedValue();
                        _ = search.ReadSequence(); // attributes

                        int sent = 0;
                        foreach (MockEntry entry in _entries)
                        {
                            if (!string.IsNullOrEmpty(baseDn) && !entry.Dn.EndsWith(baseDn, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            if (MatchesFilter(entry, filterBytes))
                            {
                                byte[] entryMsg = EncodeSearchEntry(msgId, entry);
                                await stream.WriteAsync(entryMsg, ct);
                                sent++;
                                if (sizeLimit > 0 && sent >= sizeLimit)
                                {
                                    break;
                                }
                            }
                        }

                        byte[] doneMsg = EncodeSimpleResult(msgId, LdapBerCodec.SearchResultDoneTag, 0);
                        await stream.WriteAsync(doneMsg, ct);
                        await stream.FlushAsync(ct);
                    }
                }
            }
            catch
            {
                // Ignore client disconnect / TLS handshake rejections during tests
            }
            finally
            {
                await stream.DisposeAsync();
                tcp.Dispose();
            }
        }

        private static bool MatchesFilter(MockEntry entry, ReadOnlyMemory<byte> encodedFilter)
        {
            var reader = new AsnReader(encodedFilter, AsnEncodingRules.BER);
            Asn1Tag tag = reader.PeekTag();
            if (tag.TagClass != TagClass.ContextSpecific)
            {
                return false;
            }

            switch (tag.TagValue)
            {
                case 0: // AND
                    AsnReader andSet = reader.ReadSetOf(skipSortOrderValidation: true, expectedTag: tag);
                    while (andSet.HasData)
                    {
                        if (!MatchesFilter(entry, andSet.ReadEncodedValue())) return false;
                    }

                    return true;
                case 1: // OR
                    AsnReader orSet = reader.ReadSetOf(skipSortOrderValidation: true, expectedTag: tag);
                    while (orSet.HasData)
                    {
                        if (MatchesFilter(entry, orSet.ReadEncodedValue())) return true;
                    }

                    return false;
                case 2: // NOT
                    AsnReader notSeq = reader.ReadSequence(tag);
                    return !MatchesFilter(entry, notSeq.ReadEncodedValue());
                case 3: // Equality
                    AsnReader eqSeq = reader.ReadSequence(tag);
                    string eqAttr = Encoding.UTF8.GetString(eqSeq.ReadOctetString());
                    string eqVal = Encoding.UTF8.GetString(eqSeq.ReadOctetString());
                    return entry.Attributes.TryGetValue(eqAttr, out IReadOnlyList<string>? vals)
                        && vals.Any(v => string.Equals(v, eqVal, StringComparison.OrdinalIgnoreCase));
                case 7: // Present
                    string presentAttr = Encoding.UTF8.GetString(reader.ReadOctetString(tag));
                    return string.Equals(presentAttr, "objectClass", StringComparison.OrdinalIgnoreCase)
                        || entry.Attributes.ContainsKey(presentAttr);
                default:
                    return false;
            }
        }

        private static byte[] EncodeSimpleResult(int messageId, Asn1Tag opTag, int resultCode, string? responseOid = null)
        {
            var writer = new AsnWriter(AsnEncodingRules.BER);
            using (writer.PushSequence())
            {
                writer.WriteInteger(messageId);
                using (writer.PushSequence(opTag))
                {
                    writer.WriteEnumeratedValue((MockResultCode)resultCode);
                    writer.WriteOctetString(Array.Empty<byte>());
                    writer.WriteOctetString(Array.Empty<byte>());
                    if (!string.IsNullOrEmpty(responseOid))
                    {
                        writer.WriteOctetString(Encoding.ASCII.GetBytes(responseOid), new Asn1Tag(TagClass.ContextSpecific, 10, isConstructed: false));
                    }
                }
            }

            return writer.Encode();
        }

        private static byte[] EncodeSearchEntry(int messageId, MockEntry entry)
        {
            var writer = new AsnWriter(AsnEncodingRules.BER);
            using (writer.PushSequence())
            {
                writer.WriteInteger(messageId);
                using (writer.PushSequence(LdapBerCodec.SearchResultEntryTag))
                {
                    writer.WriteOctetString(Encoding.UTF8.GetBytes(entry.Dn));
                    using (writer.PushSequence())
                    {
                        foreach (KeyValuePair<string, IReadOnlyList<string>> kv in entry.Attributes)
                        {
                            using (writer.PushSequence())
                            {
                                writer.WriteOctetString(Encoding.UTF8.GetBytes(kv.Key));
                                using (writer.PushSetOf())
                                {
                                    foreach (string v in kv.Value)
                                    {
                                        writer.WriteOctetString(Encoding.UTF8.GetBytes(v));
                                    }
                                }
                            }
                        }
                    }
                }
            }

            return writer.Encode();
        }

        private sealed record MockEntry(string Dn, Dictionary<string, IReadOnlyList<string>> Attributes);

        private enum MockResultCode
        {
            Success = 0,
            ProtocolError = 2,
            InvalidCredentials = 49,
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

