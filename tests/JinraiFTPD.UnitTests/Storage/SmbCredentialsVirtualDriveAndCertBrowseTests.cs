// ============================================================================
// ファイル名 : SmbCredentialsVirtualDriveAndCertBrowseTests.cs
// 機能概要   : SMB 共通資格情報プロファイル・仮想ドライブ透過変換・証明書用ファイルブラウザー API・バックアップ/同期の検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;

namespace JinraiFTPD.UnitTests.Storage;

/// <summary>
/// [SmbCredentialsVirtualDriveAndCertBrowseTests] v1.9.0 Step 1 の 3 機能（共通資格情報プロファイル・仮想ドライブ透過変換・証明書ファイルブラウザー API）を包括検証します。
/// </summary>
public sealed class SmbCredentialsVirtualDriveAndCertBrowseTests
{
    /// <summary>
    /// [UT_SMB_CRED_001_ProfileCrud_Encryption_BlankPreserve_And_DeleteGuard]
    /// 共通資格情報プロファイルの CRUD・暗号化保存・平文非露出・空欄維持・明示クリア・参照中削除 409 拒否を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SMB_CRED_001_ProfileCrud_Encryption_BlankPreserve_And_DeleteGuard()
    {
        using var env = await TestEnv.CreateAsync();
        const string secretPass = "SharedProfilePass!2026";

        AdminOperationResult<SmbCredentialProfileDto> created = await env.Service.CreateCredentialProfileAsync(
            new SmbCredentialProfileUpsertRequest("NAS Corp", @"CORP\svc_ftp", secretPass, Memo: "shared account"),
            "super",
            "127.0.0.1");

        created.StatusCode.Should().Be(StatusCodes.Status201Created);
        SmbCredentialProfileDto profile = created.Value!;
        profile.HasPassword.Should().BeTrue();
        profile.ReferencedShareCount.Should().Be(0);
        JsonSerializer.Serialize(profile).Should().NotContain(secretPass);

        // 重複名称は 409
        AdminOperationResult<SmbCredentialProfileDto> dup = await env.Service.CreateCredentialProfileAsync(
            new SmbCredentialProfileUpsertRequest("nas corp", @"CORP\other", "pw"),
            "super",
            "127.0.0.1");
        dup.StatusCode.Should().Be(StatusCodes.Status409Conflict);

        // DB 生 JSON と監査ログに平文パスワードが出力されないこと
        await using (AsyncServiceScope scope = env.Provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            SettingEntity setting = await db.Settings.SingleAsync(s => s.Key == SmbShareSettingKeys.Config);
            setting.Value.Should().NotContain(secretPass);

            List<AuditLogEntity> audits = await db.AuditLogs.ToListAsync();
            audits.Should().Contain(a => a.Action == "SMB_CREDENTIAL_CREATE");
            audits.Select(a => a.DetailJson).Should().AllSatisfy(j => j.Should().NotContain(secretPass));
        }

        // パスワード空欄で更新 → 既存パスワード維持
        AdminOperationResult<SmbCredentialProfileDto> updated = await env.Service.UpdateCredentialProfileAsync(
            profile.Id,
            new SmbCredentialProfileUpsertRequest("NAS Corp Updated", @"CORP\svc_ftp2", Password: null, ClearPassword: false, Memo: "memo2"),
            "super",
            "127.0.0.1");
        updated.StatusCode.Should().Be(StatusCodes.Status200OK);
        updated.Value!.HasPassword.Should().BeTrue();
        updated.Value.Username.Should().Be(@"CORP\svc_ftp2");

        // 共有からプロファイル参照 & 接続テスト & 接続実行でプロファイル資格情報が使われること
        AdminOperationResult<SmbShareActionResponse> testRes = await env.Service.TestConnectionAsync(
            new SmbShareTestRequest(@"\\nas01\share\data", CredentialProfileId: profile.Id));
        testRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        testRes.Value!.Succeeded.Should().BeTrue();
        env.Connector.LastUsername.Should().Be(@"CORP\svc_ftp2");
        env.Connector.LastPassword.Should().Be(secretPass);

        // 存在しないプロファイル ID は 400
        AdminOperationResult<SmbShareActionResponse> badTest = await env.Service.TestConnectionAsync(
            new SmbShareTestRequest(@"\\nas01\share\data", CredentialProfileId: "non-existent-id"));
        badTest.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        AdminOperationResult<SmbShareDto> shareRes = await env.Service.CreateAsync(
            new SmbShareUpsertRequest(
                DisplayName: "経理共有",
                UncPath: @"\\nas01\accounting",
                CredentialProfileId: profile.Id,
                ConnectNow: true),
            "super",
            "127.0.0.1");
        shareRes.StatusCode.Should().Be(StatusCodes.Status201Created);
        shareRes.Value!.CredentialProfileId.Should().Be(profile.Id);
        shareRes.Value.CredentialProfileName.Should().Be("NAS Corp Updated");
        env.Connector.LastUsername.Should().Be(@"CORP\svc_ftp2");
        env.Connector.LastPassword.Should().Be(secretPass);

        // 参照中プロファイルの削除は 409 Conflict（参照共有名を含む）
        AdminOperationResult<bool> blockedDel = await env.Service.DeleteCredentialProfileAsync(profile.Id, "super", "127.0.0.1");
        blockedDel.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        blockedDel.Errors.Should().Contain(e => e.Contains("経理共有"));

        // 共有の参照解除後に明示クリア & 削除成功
        await env.Service.UpdateAsync(
            shareRes.Value.Id,
            new SmbShareUpsertRequest("経理共有", @"\\nas01\accounting", CredentialProfileId: null, ConnectNow: false),
            "super",
            "127.0.0.1");
        AdminOperationResult<SmbCredentialProfileDto> cleared = await env.Service.UpdateCredentialProfileAsync(
            profile.Id,
            new SmbCredentialProfileUpsertRequest("NAS Corp Updated", @"CORP\svc_ftp2", ClearPassword: true),
            "super",
            "127.0.0.1");
        cleared.Value!.HasPassword.Should().BeFalse();

        AdminOperationResult<bool> deleted = await env.Service.DeleteCredentialProfileAsync(profile.Id, "super", "127.0.0.1");
        deleted.StatusCode.Should().Be(StatusCodes.Status204NoContent);
    }

    /// <summary>
    /// [UT_SMB_VDRV_001_Validation_Duplicate_PhysicalCollision_And_PathResolution]
    /// 仮想ドライブレターの正規化・重複／物理ドライブ衝突拒否・UNC 透過変換・パストラバーサル拒否・無効/削除済み安全エラーを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SMB_VDRV_001_Validation_Duplicate_PhysicalCollision_And_PathResolution()
    {
        using var env = await TestEnv.CreateAsync();
        env.Connector.LocalPhysicalDrives.Add("C:");
        env.Connector.LocalPhysicalDrives.Add("D:");

        // 物理ドライブ衝突拒否 (400)
        AdminOperationResult<SmbShareDto> collide = await env.Service.CreateAsync(
            new SmbShareUpsertRequest("Bad C", @"\\nas01\cshare", VirtualDriveLetter: "c", ConnectNow: false),
            "super",
            "127.0.0.1");
        collide.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        collide.Errors.Should().Contain(e => e.Contains("C:"));

        // 不正形式拒否 (400)
        AdminOperationResult<SmbShareDto> invalid = await env.Service.CreateAsync(
            new SmbShareUpsertRequest("BadFmt", @"\\nas01\bshare", VirtualDriveLetter: "1:", ConnectNow: false),
            "super",
            "127.0.0.1");
        invalid.StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // 正常登録 ("e" → "E:")
        AdminOperationResult<SmbShareDto> shareE = await env.Service.CreateAsync(
            new SmbShareUpsertRequest("Data Share", @"\\server\share", VirtualDriveLetter: "e", ConnectNow: false),
            "super",
            "127.0.0.1");
        shareE.StatusCode.Should().Be(StatusCodes.Status201Created);
        shareE.Value!.VirtualDriveLetter.Should().Be("E:");

        // 別共有での重複割り当て拒否 (409)
        AdminOperationResult<SmbShareDto> dupDrive = await env.Service.CreateAsync(
            new SmbShareUpsertRequest("Other Share", @"\\server\other", VirtualDriveLetter: "E:", ConnectNow: false),
            "super",
            "127.0.0.1");
        dupDrive.StatusCode.Should().Be(StatusCodes.Status409Conflict);

        // 透過パス解決 (大文字・小文字 / スラッシュ揺れ)
        SmbVirtualDriveResolutionResult r1 = env.Service.ResolvePath(@"E:\");
        r1.IsVirtualDrivePath.Should().BeTrue();
        r1.Succeeded.Should().BeTrue();
        r1.ResolvedPath.Should().Be(@"\\server\share");
        r1.DisplayPath.Should().Be(@"E:\");

        SmbVirtualDriveResolutionResult r2 = env.Service.ResolvePath(@"E:\opt\data");
        r2.Succeeded.Should().BeTrue();
        r2.ResolvedPath.Should().Be(@"\\server\share\opt\data");
        r2.DisplayPath.Should().Be(@"E:\opt\data");

        SmbVirtualDriveResolutionResult r3 = env.Service.ResolvePath("e:/certs/fullchain.pem");
        r3.Succeeded.Should().BeTrue();
        r3.ResolvedPath.Should().Be(@"\\server\share\certs\fullchain.pem");
        r3.DisplayPath.Should().Be(@"E:\certs\fullchain.pem");

        // パストラバーサル拒否
        SmbVirtualDriveResolutionResult trav = env.Service.ResolvePath(@"E:\..\secret");
        trav.IsVirtualDrivePath.Should().BeTrue();
        trav.Succeeded.Should().BeFalse();
        trav.ErrorMessage.Should().NotBeNullOrWhiteSpace();

        // 無効化時は安全に失敗扱い（ローカル相対パスへフォールバックしない）
        await env.Service.UpdateAsync(
            shareE.Value.Id,
            new SmbShareUpsertRequest("Data Share", @"\\server\share", Enabled: false, VirtualDriveLetter: "E:", ConnectNow: false),
            "super",
            "127.0.0.1");
        SmbVirtualDriveResolutionResult disabled = env.Service.ResolvePath(@"E:\opt\data");
        disabled.IsVirtualDrivePath.Should().BeTrue();
        disabled.Succeeded.Should().BeFalse();
        disabled.ErrorMessage.Should().Contain("無効化");

        // 削除後も安全に失敗扱い
        await env.Service.DeleteAsync(shareE.Value.Id, "super", "127.0.0.1");
        SmbVirtualDriveResolutionResult deleted = env.Service.ResolvePath(@"E:\opt\data");
        deleted.IsVirtualDrivePath.Should().BeTrue();
        deleted.Succeeded.Should().BeFalse();
        deleted.ErrorMessage.Should().Contain("削除");
    }

    /// <summary>
    /// [UT_SMB_VDRV_002_VfsFactory_ClusterResolver_And_CertAutoReload_UseVirtualDriveResolution]
    /// VFS マウント検証・クラスタ透過リゾルバー（共有 UNC 変更追従）・証明書ファイル監視での仮想ドライブ解決とエラー時維持を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SMB_VDRV_002_VfsFactory_ClusterResolver_And_CertAutoReload_UseVirtualDriveResolution()
    {
        using var env = await TestEnv.CreateAsync();
        string certDir = Path.Combine(env.TempDir, "certs");
        Directory.CreateDirectory(certDir);

        (string oldCertPem, string oldKeyPem) = CreateSelfSignedPem("CN=old.example.com", TimeSpan.FromDays(10));
        (string newCertPem, string newKeyPem) = CreateSelfSignedPem("CN=new.example.com", TimeSpan.FromDays(90));
        File.WriteAllText(Path.Combine(certDir, "fullchain.pem"), newCertPem, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(certDir, "privkey.pem"), newKeyPem, new UTF8Encoding(false));

        // 1) LocalStorageProviderFactory が仮想ドライブパスを受理し、解決失敗時は拒否すること
        var fakeResolver = new MapVirtualDriveResolver(new Dictionary<string, SmbVirtualDriveResolutionResult>(StringComparer.OrdinalIgnoreCase)
        {
            [@"E:\opt\data"] = new(true, true, @"\\server\share\opt\data", @"E:\opt\data", "E:", Guid.NewGuid(), @"\\server\share"),
            [@"Z:\disabled"] = new(true, false, string.Empty, @"Z:\disabled", "Z:", ErrorMessage: "仮想ドライブ 'Z:' は無効化されています。"),
            [@"E:\certs\fullchain.pem"] = new(true, true, Path.Combine(certDir, "fullchain.pem"), @"E:\certs\fullchain.pem", "E:"),
            [@"E:\certs\privkey.pem"] = new(true, true, Path.Combine(certDir, "privkey.pem"), @"E:\certs\privkey.pem", "E:"),
        });

        var factory = new LocalStorageProviderFactory(fakeResolver);
        factory.ValidateConfig(@"E:\opt\data").IsValid.Should().BeTrue();
        factory.ValidateConfig(@"Z:\disabled").IsValid.Should().BeFalse();

        // ClusterLocalVfsPathResolver も仮想ドライブ透過変換 & 共有変更の即時追従を行うこと
        var clusterCfg = new ClusterConfigService(env.Provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        var clusterResolver = new ClusterLocalVfsPathResolver(clusterCfg, fakeResolver);
        clusterResolver.TryResolvePhysicalPath(@"E:\opt\data", out string mapped1, out _).Should().BeTrue();
        mapped1.Should().Be(@"\\server\share\opt\data");
        fakeResolver.Map[@"E:\opt\data"] = new(true, true, @"\\new-server\new-share\opt\data", @"E:\opt\data", "E:", Guid.NewGuid(), @"\\new-server\new-share");
        clusterResolver.TryResolvePhysicalPath(@"E:\opt\data", out string mapped2, out _).Should().BeTrue();
        mapped2.Should().Be(@"\\new-server\new-share\opt\data");
        clusterResolver.TryResolvePhysicalPath(@"Z:\disabled", out _, out string? disErr).Should().BeFalse();
        disErr.Should().Contain("無効化");

        // 2) CertificateFileAutoReloadService が仮想ドライブパスから新証明書を読み取って無停止更新すること
        var (validPaths, pathErrs, _, _) = CertificateFileAutoReloadService.ValidateAutoReloadPaths(
            true,
            @"E:\certs\fullchain.pem",
            @"E:\certs\privkey.pem");
        validPaths.Should().BeTrue(string.Join(", ", pathErrs));

        Guid certId = Guid.CreateVersion7();
        using (var oldX509 = X509Certificate2.CreateFromPem(oldCertPem, oldKeyPem))
        {
            await using AsyncServiceScope scope = env.Provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            db.Certificates.Add(new CertificateEntity
            {
                Id = certId,
                Name = "Virtual Drive Cert",
                Usage = "Ftps",
                SourceType = "Manual",
                CertPem = oldCertPem,
                PrivateKeyEnc = env.Protector.Protect(oldKeyPem),
                NotBeforeUtc = oldX509.NotBefore.ToUniversalTime(),
                NotAfter = oldX509.NotAfter.ToUniversalTime(),
                Thumbprint = oldX509.Thumbprint,
                Issuer = oldX509.Issuer,
                Subject = oldX509.Subject,
                DomainsJson = "[\"old.example.com\"]",
                Status = "Active",
                AutoReloadEnabled = true,
                SourceCertFilePath = @"E:\certs\fullchain.pem",
                SourceKeyFilePath = @"E:\certs\privkey.pem",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var runtimeSvc = new TlsCertificateRuntimeService(new ManagementHostRuntimeInfo("JinraiFTPD", "1.9.0", env.TempDir, DateTimeOffset.UtcNow), new ManagementCertificateHolder());
        var autoReload = new CertificateFileAutoReloadService(
            env.Provider.GetRequiredService<IServiceScopeFactory>(),
            env.Protector,
            runtimeSvc,
            TimeProvider.System,
            NullLogger<CertificateFileAutoReloadService>.Instance,
            smbVirtualDriveResolver: fakeResolver);

        await using (AsyncServiceScope scope = env.Provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
            CertificateFileAutoReloadOutcome outcome = await autoReload.CheckAndReloadCertificateAsync(
                certId, db, audit, "super", "127.0.0.1", "manual");
            outcome.Reloaded.Should().BeTrue(outcome.Message);
            outcome.Certificate!.Subject.Should().Contain("new.example.com");
        }
    }

    /// <summary>
    /// [UT_CERT_BROWSE_001_ExtensionWhitelist_VirtualDriveDisplay_And_Rbac]
    /// 証明書用サーバーファイルブラウザー API の拡張子ホワイトリスト（cert/key）・不正 kind 400・仮想ドライブ表記維持・RBAC 403/200 を検証します。
    /// </summary>
    [Fact]
    public async Task UT_CERT_BROWSE_001_ExtensionWhitelist_VirtualDriveDisplay_And_Rbac()
    {
        using var env = await TestEnv.CreateAsync();
        string root = Path.Combine(env.TempDir, "share-root");
        string certDir = Path.Combine(root, "certs");
        Directory.CreateDirectory(certDir);
        Directory.CreateDirectory(Path.Combine(certDir, "sub"));
        File.WriteAllText(Path.Combine(certDir, "fullchain.pem"), "pem");
        File.WriteAllText(Path.Combine(certDir, "site.CRT"), "crt");
        File.WriteAllText(Path.Combine(certDir, "ca.cer"), "cer");
        File.WriteAllText(Path.Combine(certDir, "privkey.key"), "key");
        File.WriteAllText(Path.Combine(certDir, "notes.txt"), "txt");
        File.WriteAllText(Path.Combine(certDir, "tool.exe"), "exe");

        var fakeResolver = new MapVirtualDriveResolver(new Dictionary<string, SmbVirtualDriveResolutionResult>(StringComparer.OrdinalIgnoreCase)
        {
            [@"E:\"] = new(true, true, root, @"E:\", "E:", Guid.NewGuid(), root),
            [@"E:\certs"] = new(true, true, certDir, @"E:\certs", "E:", Guid.NewGuid(), root),
        });

        // 1) kind=cert は .pem / .crt / .cer のみ（.key / .txt / .exe 非表示）かつ仮想ドライブ表記維持
        CertificateFileBrowseResult certRes = CertificateFileBrowseService.Browse(@"E:\certs", "cert", virtualDriveResolver: fakeResolver);
        certRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        certRes.Response!.CurrentPath.Should().Be(@"E:\certs");
        certRes.Response.ParentPath.Should().Be(@"E:\");
        certRes.Response.Entries.Where(e => e.Kind == "Directory").Select(e => e.FullPath).Should().Equal(@"E:\certs\sub");
        certRes.Response.Entries.Where(e => e.Kind == "File").Select(e => e.Name)
            .Should().BeEquivalentTo(["ca.cer", "fullchain.pem", "site.CRT"]);
        certRes.Response.Entries.Where(e => e.Kind == "File").Select(e => e.FullPath)
            .Should().AllSatisfy(p => p.Should().StartWith(@"E:\certs\"));

        // 2) kind=key は .key / .pem のみ（.crt / .cer / .txt / .exe 非表示）
        CertificateFileBrowseResult keyRes = CertificateFileBrowseService.Browse(@"E:\certs", "key", virtualDriveResolver: fakeResolver);
        keyRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        keyRes.Response!.Entries.Where(e => e.Kind == "File").Select(e => e.Name)
            .Should().BeEquivalentTo(["fullchain.pem", "privkey.key"]);

        // 3) 不正 kind は 400
        CertificateFileBrowseService.Browse(@"E:\certs", "exe", virtualDriveResolver: fakeResolver)
            .StatusCode.Should().Be(StatusCodes.Status400BadRequest);

        // 4) VFS フォルダブラウザーのルート一覧に仮想ドライブ割り当て済み共有が表示されること
        IReadOnlyList<FilesystemBrowseEntry> vfsRoots = FilesystemBrowseService.ListRootDrivesCore(
            [],
            isWindows: true,
            registeredSmbShares:
            [
                new SmbShareDto(Guid.NewGuid(), "CertShare", @"\\server\share", null, false, true, true, true, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true, VirtualDriveLetter: "E:"),
            ]);
        vfsRoots.Should().Contain(e => e.Kind == "NetworkShare" && e.FullPath == @"E:\" && e.Label!.Contains(@"E:\ (\\server\share)"));

        // 5) HTTP RBAC: /api/v1/certificates/browse-files は SuperAdmin 専用、/api/v1/storage/smb-credentials は閲覧可・書込 SuperAdmin 専用
        await using WebApplication app = await env.StartTestApiAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        string opToken = env.IssueToken("op", ManagementRbac.RoleOperator);
        string audToken = env.IssueToken("aud", ManagementRbac.RoleAuditor);
        string superToken = env.IssueToken("super", ManagementRbac.RoleSuperAdmin);

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
        (await http.GetAsync("/api/v1/certificates/browse-files?kind=cert")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.GetAsync("/api/v1/storage/smb-credentials")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.PostAsync("/api/v1/storage/smb-credentials", new StringContent("{\"name\":\"a\",\"username\":\"u\"}", Encoding.UTF8, "application/json")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", audToken);
        (await http.GetAsync("/api/v1/certificates/browse-files?kind=key")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await http.GetAsync("/api/v1/storage/smb-credentials")).StatusCode.Should().Be(HttpStatusCode.OK);

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
        (await http.GetAsync("/api/v1/certificates/browse-files?kind=cert")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await http.GetAsync("/api/v1/certificates/browse-files?kind=bad")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    /// <summary>
    /// [UT_SMB_BACKUP_001_RoundTrip_CredentialsAndVirtualDrive_And_LegacyV180Compat]
    /// 資格情報プロファイル・CredentialProfileId・VirtualDriveLetter の暗号化エクスポート／リストア往復および旧 v1.8.0 JSON 後方互換性を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SMB_BACKUP_001_RoundTrip_CredentialsAndVirtualDrive_And_LegacyV180Compat()
    {
        using var env = await TestEnv.CreateAsync();
        AdminOperationResult<SmbCredentialProfileDto> prof = await env.Service.CreateCredentialProfileAsync(
            new SmbCredentialProfileUpsertRequest("ClusterCred", @"DOM\cluster", "TopSecret#9"),
            "super",
            "127.0.0.1");
        AdminOperationResult<SmbShareDto> share = await env.Service.CreateAsync(
            new SmbShareUpsertRequest("ClusterShare", @"\\nas\cluster", CredentialProfileId: prof.Value!.Id, VirtualDriveLetter: "F:", ConnectNow: false),
            "super",
            "127.0.0.1");

        string rawDbJson;
        await using (AsyncServiceScope scope = env.Provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            rawDbJson = (await db.Settings.SingleAsync(s => s.Key == SmbShareSettingKeys.Config)).Value;
        }

        string exported = env.Service.UnprotectDocumentForExport(rawDbJson);
        exported.Should().Contain("TopSecret#9");
        exported.Should().Contain("ClusterCred");
        exported.Should().Contain("F:");

        string reprotected = env.Service.ReprotectDocumentForRestore(exported);
        reprotected.Should().NotContain("TopSecret#9");
        reprotected.Should().Contain(prof.Value.Id);
        reprotected.Should().Contain("F:");

        // 旧 v1.8.0 形式 (credentialProfiles / virtualDriveLetter / credentialProfileId なし) が安全に復元できること
        string legacyJson = """{"shares":[{"id":"01950000-0000-7000-8000-000000000001","displayName":"Legacy","uncPath":"\\\\old\\share","username":"u","passwordEncrypted":"oldpw","enabled":true,"autoConnectOnStartup":true}]}""";
        string legacyReprotected = env.Service.ReprotectDocumentForRestore(legacyJson);
        legacyReprotected.Should().NotContain("oldpw");
        legacyReprotected.Should().Contain("Legacy");
        _ = share.Value;
    }

    private static (string CertPem, string KeyPem) CreateSelfSignedPem(string subjectName, TimeSpan validity)
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest(subjectName, ecdsa, HashAlgorithmName.SHA256);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        using X509Certificate2 cert = req.CreateSelfSigned(now.AddMinutes(-5), now.Add(validity));
        return (cert.ExportCertificatePem(), ecdsa.ExportPkcs8PrivateKeyPem());
    }

    private sealed class MapVirtualDriveResolver(Dictionary<string, SmbVirtualDriveResolutionResult> map) : ISmbVirtualDrivePathResolver
    {
        public Dictionary<string, SmbVirtualDriveResolutionResult> Map { get; } = map;

        public SmbVirtualDriveResolutionResult ResolvePath(string? inputPath)
        {
            if (string.IsNullOrWhiteSpace(inputPath))
            {
                return new SmbVirtualDriveResolutionResult(false, true, inputPath ?? string.Empty);
            }

            if (Map.TryGetValue(inputPath.Trim(), out SmbVirtualDriveResolutionResult? hit))
            {
                return hit;
            }

            return new SmbVirtualDriveResolutionResult(false, true, inputPath.Trim());
        }
    }

    private sealed class FakeConnector : ISmbNetworkConnector
    {
        public bool IsSupported => true;
        public string? LastUsername { get; private set; }
        public string? LastPassword { get; private set; }
        public HashSet<string> LocalPhysicalDrives { get; } = new(StringComparer.OrdinalIgnoreCase);

        public SmbNativeOperationResult Connect(string shareRootUnc, string? username, string? password)
        {
            LastUsername = username;
            LastPassword = password;
            return new SmbNativeOperationResult(true, 0, "ok");
        }

        public SmbNativeOperationResult Disconnect(string shareRootUnc, bool force = true) =>
            new(true, 0, "disconnected");

        public string? TryGetMappedDriveUnc(string localDriveName) => null;
        public bool DirectoryExists(string path) => true;
        public IReadOnlyCollection<string> GetLocalPhysicalDriveLetters() => LocalPhysicalDrives;
    }

    private sealed class TestEnv : IDisposable
    {
        public required string TempDir { get; init; }
        public required ServiceProvider Provider { get; init; }
        public required CertificateSecretProtector Protector { get; init; }
        public required FakeConnector Connector { get; init; }
        public required SmbShareConnectionService Service { get; init; }

        public static async Task<TestEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"jinraiftpd-smb-v190-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            var connector = new FakeConnector();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<JinraiFtpdDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(tempDir, "test.db")}"));
            services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.9.0", tempDir, DateTimeOffset.UtcNow));
            services.AddSingleton<CertificateSecretProtector>();
            services.AddSingleton<ISmbNetworkConnector>(connector);
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<SmbShareConnectionService>();
            services.AddSingleton<ISmbVirtualDrivePathResolver>(sp => sp.GetRequiredService<SmbShareConnectionService>());
            services.AddScoped<IAuditLogService, AuditLogService>();

            ServiceProvider sp = services.BuildServiceProvider();
            await using (AsyncServiceScope scope = sp.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
            }

            return new TestEnv
            {
                TempDir = tempDir,
                Provider = sp,
                Protector = sp.GetRequiredService<CertificateSecretProtector>(),
                Connector = connector,
                Service = sp.GetRequiredService<SmbShareConnectionService>(),
            };
        }

        public async Task<WebApplication> StartTestApiAsync()
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddLogging();
            builder.Services.AddDbContext<JinraiFtpdDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(TempDir, "test.db")}"));
            builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.9.0", TempDir, DateTimeOffset.UtcNow));
            builder.Services.AddSingleton<ISmbNetworkConnector>(Connector);
            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();
            _runningApp = app;
            return app;
        }

        private WebApplication? _runningApp;

        public string IssueToken(string username, string role)
        {
            var sessions = (_runningApp?.Services ?? Provider).GetRequiredService<ManagementSessionService>();
            return sessions.CreateSession(Guid.NewGuid(), username, role).Token;
        }

        public void Dispose()
        {
            if (_runningApp is not null)
            {
                try { _runningApp.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
            }

            Provider.Dispose();
            try { Directory.Delete(TempDir, recursive: true); } catch { }
        }
    }
}

