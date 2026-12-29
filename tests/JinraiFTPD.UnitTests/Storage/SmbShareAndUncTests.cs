// ============================================================================
// ファイル名 : SmbShareAndUncTests.cs
// 機能概要   : SMB/UNC 資格情報接続管理・Win32 エラー変換・管理 API/RBAC・バックアップ/クラスタ同期・VFS UNC 検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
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
/// [SmbShareAndUncTests] SMB/UNC 共有接続マネージャー・ドライブ列挙・管理 API・バックアップ/クラスタ同期・UNC 境界判定を検証します。
/// </summary>
public sealed class SmbShareAndUncTests
{
    /// <summary>
    /// [UT_SMB_001_UncPathValidation_NormalizesValidAndRejectsInvalidOrTraversal]
    /// UNC パスの正規化・共有ルート抽出および不正形式・トラバーサル・デバイスパス拒否を検証します。
    /// </summary>
    [Fact]
    public void UT_SMB_001_UncPathValidation_NormalizesValidAndRejectsInvalidOrTraversal()
    {
        SmbSharePathHelper.TryNormalizeUncPath(@"\\fileserver\share\", out string norm1, out string? err1).Should().BeTrue();
        norm1.Should().Be(@"\\fileserver\share");
        err1.Should().BeNull();
        SmbSharePathHelper.ExtractShareRoot(norm1).Should().Be(@"\\fileserver\share");

        SmbSharePathHelper.TryNormalizeUncPath("//nas.local/ftp//certs/live/", out string norm2, out _).Should().BeTrue();
        norm2.Should().Be(@"\\nas.local\ftp\certs\live");
        SmbSharePathHelper.ExtractShareRoot(norm2).Should().Be(@"\\nas.local\ftp");

        string[] invalidPaths =
        [
            "",
            "   ",
            @"C:\local\dir",
            @"\\serveronly",
            @"\\server\",
            @"\\\server\share",
            @"\\?\C:\data",
            @"\\?\UNC\server\share",
            @"\\.\pipe\JinraiFTPD",
            @"\\server\share\..\other",
            @"\\server\share\.\sub",
            @"\\server\share\bad*name",
            "\\\\server\\share\\bad\0name",
        ];

        foreach (string bad in invalidPaths)
        {
            SmbSharePathHelper.TryNormalizeUncPath(bad, out _, out string? badErr).Should().BeFalse($"'{bad}' should be rejected");
            badErr.Should().NotBeNullOrWhiteSpace();
        }
    }

    /// <summary>
    /// [UT_SMB_002_Win32ErrorMapping_ReturnsClearJapaneseMessages]
    /// 主要な Win32 ネットワークエラーコードが分かりやすい日本語メッセージへ変換されることを検証します。
    /// </summary>
    [Theory]
    [InlineData(5, "アクセスが拒否")]
    [InlineData(53, "ネットワークパスが見つかりません")]
    [InlineData(67, "共有名が見つかりません")]
    [InlineData(86, "パスワード")]
    [InlineData(1219, "競合")]
    [InlineData(1326, "ログオンに失敗")]
    public void UT_SMB_002_Win32ErrorMapping_ReturnsClearJapaneseMessages(int code, string expectedKeyword)
    {
        string message = SmbSharePathHelper.MapWin32NetworkErrorMessage(code);
        message.Should().Contain(expectedKeyword);
        message.Should().Contain(code.ToString());
    }

    /// <summary>
    /// [UT_SMB_003_SmbShareService_EncryptsPasswordPreservesOnBlankUpdateAndHidesInDtoAndAudit]
    /// DB へのパスワード暗号化保存、DTO・監査ログでの平文非露出、および空欄更新時の既存保持・明示クリアを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SMB_003_SmbShareService_EncryptsPasswordPreservesOnBlankUpdateAndHidesInDtoAndAudit()
    {
        using var env = await SmbTestEnv.CreateAsync();
        const string secretPass = "SmbSuperSecret!2026";

        AdminOperationResult<SmbShareDto> created = await env.Service.CreateAsync(
            new SmbShareUpsertRequest(
                DisplayName: "NAS Share",
                UncPath: @"\\nas01\ftp\incoming\",
                Username: @"DOMAIN\svc_ftp",
                Password: secretPass,
                Enabled: true,
                AutoConnectOnStartup: true,
                ConnectNow: false),
            "super",
            "127.0.0.1");

        created.StatusCode.Should().Be(StatusCodes.Status201Created);
        created.Value!.UncPath.Should().Be(@"\\nas01\ftp\incoming");
        created.Value.HasPassword.Should().BeTrue();

        await using (var db = new JinraiFtpdDbContext(env.DbOptions))
        {
            SettingEntity row = await db.Settings.AsNoTracking().SingleAsync(s => s.Key == SmbShareSettingKeys.Config);
            row.Value.Should().NotContain(secretPass);
            row.Value.Should().Contain("enc:v1:");

            AuditLogEntity createAudit = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "SMB_SHARE_CREATE");
            createAudit.DetailJson.Should().NotContain(secretPass);
            createAudit.DetailJson.Should().Contain("\"hasPassword\":true");
        }

        // パスワード空欄で更新すると既存パスワードが維持される
        AdminOperationResult<SmbShareDto> updatedKeep = await env.Service.UpdateAsync(
            created.Value.Id,
            new SmbShareUpsertRequest(
                DisplayName: "NAS Share Renamed",
                UncPath: @"\\nas01\ftp\incoming",
                Username: @"DOMAIN\svc_ftp",
                Password: "",
                ClearPassword: false,
                Enabled: true,
                AutoConnectOnStartup: true),
            "super",
            "127.0.0.1");
        updatedKeep.StatusCode.Should().Be(StatusCodes.Status200OK);
        updatedKeep.Value!.HasPassword.Should().BeTrue();

        // 明示クリアするとパスワードが削除される
        AdminOperationResult<SmbShareDto> updatedClear = await env.Service.UpdateAsync(
            created.Value.Id,
            new SmbShareUpsertRequest(
                DisplayName: "NAS Share Renamed",
                UncPath: @"\\nas01\ftp\incoming",
                Username: @"DOMAIN\svc_ftp",
                Password: null,
                ClearPassword: true,
                Enabled: true,
                AutoConnectOnStartup: true),
            "super",
            "127.0.0.1");
        updatedClear.StatusCode.Should().Be(StatusCodes.Status200OK);
        updatedClear.Value!.HasPassword.Should().BeFalse();

        // 重複 UNC は 409 Conflict
        AdminOperationResult<SmbShareDto> dup = await env.Service.CreateAsync(
            new SmbShareUpsertRequest("Dup", @"\\NAS01\FTP\incoming"),
            "super",
            "127.0.0.1");
        dup.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    /// <summary>
    /// [UT_SMB_004_SmbShareService_StartupAutoConnectReconnectDisconnectAndTestCleanup]
    /// 起動時自動接続・失敗時の非停止記録・手動再接続・切断・保存前テスト時の一時接続後始末を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SMB_004_SmbShareService_StartupAutoConnectReconnectDisconnectAndTestCleanup()
    {
        using var env = await SmbTestEnv.CreateAsync();

        var okShare = await env.Service.CreateAsync(
            new SmbShareUpsertRequest("OK Share", @"\\nas01\ok\sub", "user1", "pass1", Enabled: true, AutoConnectOnStartup: true),
            "super", "127.0.0.1");
        var failShare = await env.Service.CreateAsync(
            new SmbShareUpsertRequest("Fail Share", @"\\nas02\fail", "user2", "badpass", Enabled: true, AutoConnectOnStartup: true),
            "super", "127.0.0.1");

        env.Connector.ExistingDirectories.Add(@"\\nas01\ok\sub");
        env.Connector.ConnectResults[@"\\nas02\fail"] = new SmbNativeOperationResult(false, 1326, SmbSharePathHelper.MapWin32NetworkErrorMessage(1326));

        await env.Service.InitializeAndAutoConnectAsync();

        IReadOnlyList<SmbShareDto> shares = env.Service.GetAllShares();
        shares.Single(s => s.Id == okShare.Value!.Id).IsConnected.Should().BeTrue();
        shares.Single(s => s.Id == okShare.Value!.Id).LastError.Should().BeNull();
        shares.Single(s => s.Id == failShare.Value!.Id).IsConnected.Should().BeFalse();
        shares.Single(s => s.Id == failShare.Value!.Id).LastError.Should().Contain("1326");

        // 手動再接続（エラー解消後）
        env.Connector.ConnectResults[@"\\nas02\fail"] = new SmbNativeOperationResult(true, 0, "ok");
        env.Connector.ExistingDirectories.Add(@"\\nas02\fail");
        var reconnect = await env.Service.ConnectAsync(failShare.Value!.Id, "super", "127.0.0.1");
        reconnect.Value!.Succeeded.Should().BeTrue();
        env.Service.GetAllShares().Single(s => s.Id == failShare.Value!.Id).IsConnected.Should().BeTrue();

        // 保存前の新規接続テストは成功後に必ず一時接続を切断して後始末する
        env.Connector.ExistingDirectories.Add(@"\\nas03\temp");
        env.Connector.DisconnectedRoots.Clear();
        var testRes = await env.Service.TestConnectionAsync(new SmbShareTestRequest(@"\\nas03\temp", "u3", "p3"));
        testRes.Value!.Succeeded.Should().BeTrue();
        env.Connector.DisconnectedRoots.Should().Contain(@"\\nas03\temp");

        // 手動切断
        var disconnect = await env.Service.DisconnectAsync(okShare.Value!.Id, "super", "127.0.0.1");
        disconnect.Value!.Succeeded.Should().BeTrue();
        env.Service.GetAllShares().Single(s => s.Id == okShare.Value!.Id).IsConnected.Should().BeFalse();
    }

    /// <summary>
    /// [UT_SMB_005_ManagementApi_RbacCrudConnectDisconnectTestAndBrowseWithNetworkShares]
    /// 管理 API の RBAC 制御・CRUD・接続/切断・テスト、および <c>DriveType.Network</c>＋登録済み共有のルート一覧返却を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SMB_005_ManagementApi_RbacCrudConnectDisconnectTestAndBrowseWithNetworkShares()
    {
        var mockConnector = new FakeSmbNetworkConnector();
        mockConnector.MappedDrives["Z:"] = @"\\nas01\archive";
        mockConnector.ExistingDirectories.Add(@"\\nas01\archive");

        // DriveType.Network 列挙（Ready / NotReady + UNC 併記）と登録済み SMB 共有のルート返却
        var sampleShare = new SmbShareDto(
            Guid.NewGuid(), "Archive Share", @"\\nas01\archive", "u1", true, true, true, true,
            DateTimeOffset.UtcNow, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, true);
        IReadOnlyList<FilesystemBrowseEntry> roots = FilesystemBrowseService.ListRootDrivesCore(
            [
                new FilesystemBrowseService.DriveEntrySnapshot(@"C:\", DriveType.Fixed, true, "System"),
                new FilesystemBrowseService.DriveEntrySnapshot(@"Z:\", DriveType.Network, false, null),
            ],
            isWindows: true,
            smbConnector: mockConnector,
            registeredSmbShares: [sampleShare]);

        roots.Should().Contain(e => e.Kind == "Drive" && e.FullPath == @"Z:\" && e.Label.Contains(@"\\nas01\archive") && e.Label.Contains("未接続"));
        roots.Should().Contain(e => e.Kind == "NetworkShare" && e.FullPath == @"\\nas01\archive" && e.Label.Contains("接続済み"));

        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-smb-api-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "jinraiftpd.db");

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ConfigureTestLogging("smb-tests");
            builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.7.2", tempDir, DateTimeOffset.UtcNow));
            builder.Services.AddSingleton<ISmbNetworkConnector>(mockConnector);
            builder.Services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, $"Data Source={dbPath}"));
            builder.Services.AddJinraiFtpdManagementApi();

            await using WebApplication app = builder.Build();
            await using (AsyncServiceScope scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            try
            {
                string baseUrl = app.Urls.First();
                using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
                var sessionSvc = app.Services.GetRequiredService<ManagementSessionService>();
                string superToken = sessionSvc.CreateSession(Guid.NewGuid(), "super", ManagementRbac.RoleSuperAdmin).Token;
                string auditorToken = sessionSvc.CreateSession(Guid.NewGuid(), "auditor", ManagementRbac.RoleAuditor).Token;

                // Auditor は閲覧可・書き込み不可
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auditorToken);
                (await client.GetAsync("/api/v1/storage/smb-shares")).StatusCode.Should().Be(HttpStatusCode.OK);
                (await client.PostAsync("/api/v1/storage/smb-shares", ContentJson(new { displayName = "X", uncPath = @"\\nas01\archive" })))
                    .StatusCode.Should().Be(HttpStatusCode.Forbidden);

                // SuperAdmin CRUD + 接続/切断/テスト + browse 統合
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage createResp = await client.PostAsync("/api/v1/storage/smb-shares", ContentJson(new
                {
                    displayName = "Archive Share",
                    uncPath = @"\\nas01\archive",
                    username = "nasuser",
                    password = "VerySecretPassword!",
                    enabled = true,
                    autoConnectOnStartup = true,
                    connectNow = true,
                }));
                createResp.StatusCode.Should().Be(HttpStatusCode.Created);
                string createBody = await createResp.Content.ReadAsStringAsync();
                createBody.Should().NotContain("VerySecretPassword!");
                SmbShareDto created = JsonSerializer.Deserialize<SmbShareDto>(createBody, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                created.HasPassword.Should().BeTrue();
                created.IsConnected.Should().BeTrue();

                HttpResponseMessage browseResp = await client.GetAsync("/api/v1/system/filesystem/browse");
                browseResp.StatusCode.Should().Be(HttpStatusCode.OK);
                FilesystemBrowseResponse browseResult = JsonSerializer.Deserialize<FilesystemBrowseResponse>(
                    await browseResp.Content.ReadAsStringAsync(),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
                browseResult.Entries.Should().Contain(e => e.Kind == "NetworkShare" && e.FullPath == @"\\nas01\archive" && e.Label.Contains("接続済み"));

                HttpResponseMessage testResp = await client.PostAsync("/api/v1/storage/smb-shares/test", ContentJson(new
                {
                    uncPath = @"\\nas01\archive",
                    username = "nasuser",
                    existingShareId = created.Id,
                }));
                testResp.StatusCode.Should().Be(HttpStatusCode.OK);

                HttpResponseMessage discResp = await client.PostAsync($"/api/v1/storage/smb-shares/{created.Id}/disconnect", null);
                discResp.StatusCode.Should().Be(HttpStatusCode.OK);

                HttpResponseMessage delResp = await client.DeleteAsync($"/api/v1/storage/smb-shares/{created.Id}");
                delResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    /// <summary>
    /// [UT_SMB_006_BackupRestoreAndClusterSnapshot_RoundTripsEncryptedSmbPasswordsAndBackwardCompat]
    /// 異なるマスターキー環境間での `.jfbak` バックアップ／リストアおよびクラスタ同期で SMB 資格情報が安全に再暗号化・自動接続されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SMB_006_BackupRestoreAndClusterSnapshot_RoundTripsEncryptedSmbPasswordsAndBackwardCompat()
    {
        using var primary = await SmbTestEnv.CreateAsync();
        using var replica = await SmbTestEnv.CreateAsync();
        const string secretPass = "ClusterSmbPass!99";

        var created = await primary.Service.CreateAsync(
            new SmbShareUpsertRequest("Primary NAS", @"\\nas-sync\shared", "syncuser", secretPass, Enabled: true, AutoConnectOnStartup: true),
            "super",
            "127.0.0.1");
        created.Value.Should().NotBeNull();
        replica.Connector.ExistingDirectories.Add(@"\\nas-sync\shared");

        await using var pDb = new JinraiFtpdDbContext(primary.DbOptions);
        await using var rDb = new JinraiFtpdDbContext(replica.DbOptions);

        var pBackup = new BackupRestoreService(
            pDb, primary.Protector, new AuditLogService(pDb),
            new ManagementAccessControlService(), new AccountLockoutPolicyService(),
            new ManagementSessionService(primary.Clock), primary.Clock,
            smbShareService: primary.Service);
        var rBackup = new BackupRestoreService(
            rDb, replica.Protector, new AuditLogService(rDb),
            new ManagementAccessControlService(), new AccountLockoutPolicyService(),
            new ManagementSessionService(replica.Clock), replica.Clock,
            smbShareService: replica.Service);

        // 1) .jfbak バックアップ -> 別マスターキー環境へリストア
        const string backupPass = "BackupPass!12345";
        var exportRes = await pBackup.ExportAsync(
            new BackupExportRequest("custom", [BackupCategoryIds.ServerSettings], backupPass, backupPass),
            "super", "127.0.0.1");
        exportRes.IsSuccess.Should().BeTrue();
        exportRes.Value!.ContentUtf8.Should().NotContain(secretPass);

        var restoreRes = await rBackup.RestoreAsync(
            new BackupRestoreRequest(exportRes.Value.ContentUtf8, backupPass, "custom", [BackupCategoryIds.ServerSettings]),
            "super", "127.0.0.1");
        restoreRes.IsSuccess.Should().BeTrue();

        SettingEntity restoredRow = await rDb.Settings.AsNoTracking().SingleAsync(s => s.Key == SmbShareSettingKeys.Config);
        restoredRow.Value.Should().NotContain(secretPass);
        restoredRow.Value.Should().Contain("enc:v1:");
        var restoredDoc = JsonSerializer.Deserialize<SmbShareStorageDocument>(restoredRow.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        replica.Protector.Unprotect(restoredDoc.Shares[0].PasswordEncrypted).Should().Be(secretPass);
        replica.Service.GetAllShares().Should().ContainSingle(s => s.UncPath == @"\\nas-sync\shared" && s.IsConnected);

        // 2) クラスタスナップショット同期（旧形式 SmbSharesJson=null 互換含む）
        await rDb.Settings.Where(s => s.Key == SmbShareSettingKeys.Config).ExecuteDeleteAsync();
        var scope = new ClusterSyncScope(
            SyncServerSettings: true,
            SyncUsersAndGroups: false,
            SyncVfsAndAcl: false,
            SyncCertificatesAndHostKeys: false,
            SyncIpBlocks: false,
            SyncShareLinks: false);
        BackupRestoreService.ClusterSnapshotDocument snapshot = await pBackup.ExportClusterSnapshotAsync(scope);
        snapshot.ServerSettings!.SmbSharesJson.Should().NotBeNullOrWhiteSpace();
        await rBackup.ApplyClusterSnapshotAsync(snapshot, scope, "cluster:test", "127.0.0.1");

        SettingEntity syncedRow = await rDb.Settings.AsNoTracking().SingleAsync(s => s.Key == SmbShareSettingKeys.Config);
        var syncedDoc = JsonSerializer.Deserialize<SmbShareStorageDocument>(syncedRow.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        replica.Protector.Unprotect(syncedDoc.Shares[0].PasswordEncrypted).Should().Be(secretPass);

        // 旧形式互換: SmbSharesJson = null でも例外なく適用されること
        var legacySnap = snapshot with { ServerSettings = snapshot.ServerSettings with { SmbSharesJson = null } };
        await rBackup.ApplyClusterSnapshotAsync(legacySnap, scope, "cluster:test", "127.0.0.1");
        (await rDb.Settings.AsNoTracking().SingleAsync(s => s.Key == SmbShareSettingKeys.Config)).Should().NotBeNull();
    }

    /// <summary>
    /// [UT_SMB_007_SafeHandleNavigatorAndLocalProvider_UncPathCanonicalNormalizationAndBoundaryCheck]
    /// <c>SafeHandleNavigator</c> の拡張 UNC パス（<c>\\?\UNC\server\share\</c>）境界検証および
    /// <c>LocalStorageProviderFactory</c> の UNC 検証・トラバーサル拒否を検証します。
    /// </summary>
    [Fact]
    public void UT_SMB_007_SafeHandleNavigatorAndLocalProvider_UncPathCanonicalNormalizationAndBoundaryCheck()
    {
        SafeHandleNavigator.NormalizeWindowsCanonicalPath(@"\\?\UNC\fileserver\ftp\").Should().Be(@"\\?\UNC\fileserver\ftp");
        SafeHandleNavigator.JoinWindowsPath(@"\\?\UNC\fileserver\ftp\", "incoming").Should().Be(@"\\?\UNC\fileserver\ftp\incoming");

        SafeHandleNavigator.IsWindowsPathWithinRoot(@"\\fileserver\ftp\team", @"\\?\UNC\fileserver\ftp\team").Should().BeTrue();
        SafeHandleNavigator.IsWindowsPathWithinRoot(@"\\fileserver\ftp\team", @"\\?\UNC\FILESERVER\FTP\team\sub\a.txt").Should().BeTrue();
        SafeHandleNavigator.IsWindowsPathWithinRoot(@"\\fileserver\ftp\team", @"\\?\UNC\fileserver\ftp\team2\a.txt").Should().BeFalse();
        SafeHandleNavigator.IsWindowsPathWithinRoot(@"\\fileserver\ftp\team", @"\\?\UNC\fileserver\other\a.txt").Should().BeFalse();

        var factory = new LocalStorageProviderFactory();
        factory.ValidateConfig(@"\\fileserver\ftp\team").IsValid.Should().BeTrue();
        factory.ValidateConfig(@"\\fileserver\ftp\..\secret").IsValid.Should().BeFalse();
        factory.ValidateConfig(@"\\fileserver").IsValid.Should().BeFalse();
        factory.ValidateConfig(@"\\?\C:\data").IsValid.Should().BeFalse();
    }

    private static StringContent ContentJson(object body) =>
        new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup locks
        }
    }

    private sealed class FakeSmbNetworkConnector : ISmbNetworkConnector
    {
        public bool IsSupported => true;
        public Dictionary<string, SmbNativeOperationResult> ConnectResults { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> MappedDrives { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ExistingDirectories { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> DisconnectedRoots { get; } = [];

        public SmbNativeOperationResult Connect(string shareRootUnc, string? username, string? password) =>
            ConnectResults.TryGetValue(shareRootUnc, out SmbNativeOperationResult? custom)
                ? custom
                : new SmbNativeOperationResult(true, 0, SmbSharePathHelper.MapWin32NetworkErrorMessage(0));

        public SmbNativeOperationResult Disconnect(string shareRootUnc, bool force = true)
        {
            DisconnectedRoots.Add(shareRootUnc);
            return new SmbNativeOperationResult(true, 0, "切断しました。");
        }

        public string? TryGetMappedDriveUnc(string localDriveName) =>
            MappedDrives.TryGetValue(localDriveName, out string? unc) ? unc : null;

        public bool DirectoryExists(string path) => ExistingDirectories.Contains(path);
    }

    private sealed class SmbTestEnv : IDisposable
    {
        public string TempDir { get; }
        public DbContextOptions<JinraiFtpdDbContext> DbOptions { get; }
        public TimeProvider Clock { get; } = TimeProvider.System;
        public CertificateSecretProtector Protector { get; }
        public FakeSmbNetworkConnector Connector { get; } = new();
        public SmbShareConnectionService Service { get; }
        private readonly ServiceProvider _sp;

        private SmbTestEnv(string tempDir, DbContextOptions<JinraiFtpdDbContext> dbOptions)
        {
            TempDir = tempDir;
            DbOptions = dbOptions;
            Protector = new CertificateSecretProtector(new ManagementHostRuntimeInfo("JinraiFTPD", "1.7.2", tempDir, Clock.GetUtcNow()));

            var services = new ServiceCollection();
            services.AddScoped(_ => new JinraiFtpdDbContext(dbOptions));
            services.AddScoped<IAuditLogService, AuditLogService>();
            _sp = services.BuildServiceProvider();

            Service = new SmbShareConnectionService(
                _sp.GetRequiredService<IServiceScopeFactory>(),
                Protector,
                Connector,
                Clock,
                NullLogger<SmbShareConnectionService>.Instance);
        }

        public static async Task<SmbTestEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-smb-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            await using (var db = new JinraiFtpdDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            return new SmbTestEnv(tempDir, options);
        }

        public void Dispose()
        {
            _sp.Dispose();
            TryDeleteDir(TempDir);
        }
    }
}

