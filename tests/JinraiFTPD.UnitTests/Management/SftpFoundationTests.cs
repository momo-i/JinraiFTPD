// ============================================================================
// ファイル名 : SftpFoundationTests.cs
// 機能概要   : SFTP 管理 API・バックアップ/リストア・公開鍵認証・gRPC IPC 拡張（AuthenticatePublicKey/Stat/Rmdir/ReadAt/WriteAt/PartialWrite）の検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Engine.Ipc.Hooks;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Storage.Local;
using JinraiFTPD.Vfs;
using ProtoErrorCode = JinraiFTPD.Contracts.Ipc.V1.ErrorCode;
using ProtoWriteMode = JinraiFTPD.Contracts.Ipc.V1.WriteMode;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [SftpFoundationTests] Step 1 で追加した SFTP 管理 API・バックアップ整合・公開鍵認証・IPC 拡張を網羅検証します。
/// </summary>
public sealed class SftpFoundationTests
{
    private const string SampleEd25519KeyLine = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIOMqqnkVzrm0SdG6UOoqKLsabgH5C9okWi0dh2l9GKJl test@example.com";

    /// <summary>
    /// [UT_SFTP_API_001_HostKeyAndUserSshKeyEndpoints_EnforceRbacDuplicateLimitCascadeAndNoSecretLeak]
    /// ホスト鍵 API（秘密鍵非露出・SuperAdmin ローテーション・監査ログ）およびユーザー SSH 公開鍵 CRUD・重複/上限/カスケード削除を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SFTP_API_001_HostKeyAndUserSshKeyEndpoints_EnforceRbacDuplicateLimitCascadeAndNoSecretLeak()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "jinrai-sftp-api-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "api.db");

        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Logging.ConfigureTestLogging("unit-tests");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.4.5", tempDir, DateTimeOffset.UtcNow));
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite($"Data Source={dbPath}"));
            builder.Services.AddJinraiFtpdManagementApi();

            await using WebApplication app = builder.Build();
            Guid userId;
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                var user = new FtpUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "sftp_alice",
                    PasswordHash = "unused",
                    IsEnabled = true,
                    HomeVirtualPath = "/",
                };
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "backup_admin",
                    PasswordHash = "hash",
                    Role = "SuperAdmin",
                    TotpEnabled = false,
                });
                db.FtpUsers.Add(user);
                await db.SaveChangesAsync();
                userId = user.Id;
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string auditorToken = sessions.CreateSession(Guid.CreateVersion7(), "auditor", "Auditor").Token;
            string opToken = sessions.CreateSession(Guid.CreateVersion7(), "op", "Operator").Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super", "SuperAdmin").Token;

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            // 未認証は 401
            (await http.GetAsync("/api/v1/sftp/host-keys")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // Auditor はホスト鍵一覧取得可（秘密鍵は含まない）、ローテーション不可 (403)
            using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/sftp/host-keys"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auditorToken);
                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                string rawJson = await resp.Content.ReadAsStringAsync();
                rawJson.Should().NotContain("PRIVATE KEY");
                rawJson.Should().NotContain("encryptedPrivateKeyPem");
                rawJson.Should().NotContain("privateKeyPem");
                List<SshHostKeyDto>? keys = JsonSerializer.Deserialize<List<SshHostKeyDto>>(rawJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                keys.Should().NotBeNullOrEmpty();
            }

            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sftp/host-keys/rotate"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            // SuperAdmin はローテーション可
            using (var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sftp/host-keys/rotate"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.OK);
                string rawJson = await resp.Content.ReadAsStringAsync();
                rawJson.Should().NotContain("PRIVATE KEY");
            }

            // ユーザー SSH 公開鍵登録 (201) -> 重複登録 (409) -> 一覧 (1件)
            Guid addedKeyId;
            using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/ftp-users/{userId:D}/ssh-keys"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                req.Content = JsonContent.Create(new FtpUserSshKeyCreateRequest(SampleEd25519KeyLine, "Alice Laptop"));
                HttpResponseMessage resp = await http.SendAsync(req);
                resp.StatusCode.Should().Be(HttpStatusCode.Created);
                FtpUserSshKeyDto? dto = await resp.Content.ReadFromJsonAsync<FtpUserSshKeyDto>();
                dto.Should().NotBeNull();
                dto!.Label.Should().Be("Alice Laptop");
                addedKeyId = dto.Id;
            }

            using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/ftp-users/{userId:D}/ssh-keys"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                req.Content = JsonContent.Create(new FtpUserSshKeyCreateRequest(SampleEd25519KeyLine, "Duplicate"));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Conflict);
            }

            // 32 件上限検証（残り 31 件登録して 33 件目は 400）
            for (int i = 1; i < ManagementResourceEndpoints.MaxSshKeysPerUser; i++)
            {
                string uniqueKey = GenerateRandomEd25519Line($"key-{i}");
                using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/ftp-users/{userId:D}/ssh-keys");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                req.Content = JsonContent.Create(new FtpUserSshKeyCreateRequest(uniqueKey, $"Key {i}"));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Created);
            }

            using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/ftp-users/{userId:D}/ssh-keys"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                req.Content = JsonContent.Create(new FtpUserSshKeyCreateRequest(GenerateRandomEd25519Line("overflow"), "Overflow"));
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            }

            // 1 件削除 (204)
            using (var req = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/ftp-users/{userId:D}/ssh-keys/{addedKeyId:D}"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opToken);
                (await http.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.NoContent);
            }

            // 監査ログ確認
            using (IServiceScope auditScope = app.Services.CreateScope())
            {
                var db = auditScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                List<string> actions = await db.AuditLogs.Select(a => a.Action).ToListAsync();
                actions.Should().Contain("SFTP_HOST_KEY_ROTATE");
                actions.Should().Contain("FTP_USER_SSH_KEY_ADD");
                actions.Should().Contain("FTP_USER_SSH_KEY_DELETE");
            }

            // ユーザー削除時のカスケード削除確認
            using (IServiceScope delScope = app.Services.CreateScope())
            {
                var db = delScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                FtpUserEntity user = await db.FtpUsers.SingleAsync(u => u.Id == userId);
                db.FtpUsers.Remove(user);
                await db.SaveChangesAsync();
                (await db.FtpUserSshKeys.CountAsync()).Should().Be(0);
            }

            await app.StopAsync();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure on Windows
            }
        }
    }

    /// <summary>
    /// [UT_SFTP_BACKUP_001_BackupAndRestorePreservesHostKeysAndUserSshKeys]
    /// 暗号化バックアップ (.jfbak) とリストアが ssh_host_keys および ftp_user_ssh_keys を整合復元することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SFTP_BACKUP_001_BackupAndRestorePreservesHostKeysAndUserSshKeys()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "jinrai-sftp-bak-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "bak.db");

        try
        {
            var services = new ServiceCollection();
            services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, $"Data Source={dbPath}"));
            services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.4.5", tempDir, DateTimeOffset.UtcNow));
            services.AddSingleton(TimeProvider.System);
            services.AddSingleton<CertificateSecretProtector>();
            services.AddSingleton<SshHostKeyService>();
            services.AddSingleton<ManagementAccessControlService>();
            services.AddSingleton<AccountLockoutPolicyService>();
            services.AddSingleton<ManagementSessionService>();
            services.AddScoped<IAuditLogService, AuditLogService>();
            services.AddScoped<BackupRestoreService>();

            using ServiceProvider sp = services.BuildServiceProvider();
            SshHostKeyDto originalHostKey;
            Guid userId;
            Guid sshKeyId;
            const string passphrase = "StrongBackupPass#2026";

            using (IServiceScope scope = sp.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                var hostKeySvc = scope.ServiceProvider.GetRequiredService<SshHostKeyService>();
                originalHostKey = await hostKeySvc.EnsureActiveHostKeyAsync();

                SshPublicKeyHelper.TryParse(SampleEd25519KeyLine, out ParsedSshPublicKey? parsed, out _).Should().BeTrue();
                var user = new FtpUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "bak_alice",
                    PasswordHash = "hash",
                    IsEnabled = true,
                    HomeVirtualPath = "/",
                };
                var userKey = new FtpUserSshKeyEntity
                {
                    Id = Guid.CreateVersion7(),
                    FtpUserId = user.Id,
                    Label = "Backup Key",
                    Algorithm = parsed!.Algorithm,
                    PublicKeyOpenSsh = parsed.NormalizedOpenSsh,
                    PublicKeyBlobBase64 = parsed.KeyBlobBase64,
                    FingerprintSha256 = parsed.FingerprintSha256,
                };
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "backup_admin",
                    PasswordHash = "hash",
                    Role = "SuperAdmin",
                    TotpEnabled = false,
                });
                db.FtpUsers.Add(user);
                db.FtpUserSshKeys.Add(userKey);
                await db.SaveChangesAsync();
                userId = user.Id;
                sshKeyId = userKey.Id;

                var backupSvc = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
                AdminOperationResult<BackupExportArtifact> exp = await backupSvc.ExportAsync(
                    new BackupExportRequest("all", null, passphrase, passphrase),
                    "admin",
                    "127.0.0.1");
                exp.StatusCode.Should().Be(StatusCodes.Status200OK);
                string jfbak = exp.Value!.ContentUtf8;

                // プレビュー件数に SSH 鍵件数が含まれること
                AdminOperationResult<BackupPreviewResponse> prev = await backupSvc.PreviewAsync(
                    new BackupPreviewRequest(jfbak, passphrase),
                    "admin",
                    "127.0.0.1");
                prev.Value!.Categories.Single(c => c.Key == BackupCategoryIds.FtpUsersAndGroups).CountSummary.Should().Contain("SSH 公開鍵: 1 件");
                prev.Value.Categories.Single(c => c.Key == BackupCategoryIds.TlsCertificates).CountSummary.Should().Contain("SSH ホスト鍵: 1 件");

                // 削除してからリストア
                await db.FtpUserSshKeys.ExecuteDeleteAsync();
                await db.FtpUsers.ExecuteDeleteAsync();
                await db.SshHostKeys.ExecuteDeleteAsync();

                AdminOperationResult<BackupRestoreResponse> rest = await backupSvc.RestoreAsync(
                    new BackupRestoreRequest(jfbak, passphrase, "all", null),
                    "admin",
                    "127.0.0.1");
                rest.StatusCode.Should().Be(StatusCodes.Status200OK);

                SshHostKeyEntity restoredHk = await db.SshHostKeys.SingleAsync();
                restoredHk.Id.Should().Be(originalHostKey.Id);
                restoredHk.FingerprintSha256.Should().Be(originalHostKey.FingerprintSha256);
                restoredHk.EncryptedPrivateKeyPem.Should().StartWith("enc:v1:");

                FtpUserSshKeyEntity restoredUk = await db.FtpUserSshKeys.SingleAsync();
                restoredUk.Id.Should().Be(sshKeyId);
                restoredUk.FtpUserId.Should().Be(userId);
                restoredUk.Label.Should().Be("Backup Key");
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure on Windows
            }
        }
    }

    /// <summary>
    /// [UT_SFTP_AUTH_001_DbUserAuthenticatorPublicKey_SuccessMismatchLockoutIpBlockAndDisabled]
    /// 公開鍵認証の成功（LastUsedAtUtc/監査ログ）・鍵不一致・ロックアウト・IP ブロック・無効化設定拒否を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SFTP_AUTH_001_DbUserAuthenticatorPublicKey_SuccessMismatchLockoutIpBlockAndDisabled()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "jinrai-sftp-auth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "auth.db");

        try
        {
            SshPublicKeyHelper.TryParse(SampleEd25519KeyLine, out ParsedSshPublicKey? validKey, out _).Should().BeTrue();
            SshPublicKeyHelper.TryParse(GenerateRandomEd25519Line("wrong"), out ParsedSshPublicKey? wrongKey, out _).Should().BeTrue();

            var services = new ServiceCollection();
            services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, $"Data Source={dbPath}"));
            services.AddScoped<IAuditLogService, AuditLogService>();
            services.AddSingleton(TimeProvider.System);
            using ServiceProvider sp = services.BuildServiceProvider();

            using (IServiceScope initScope = sp.CreateScope())
            {
                var db = initScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                var user = new FtpUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "pubkey_user",
                    PasswordHash = "unused",
                    IsEnabled = true,
                    HomeVirtualPath = "/home/pubkey_user",
                };
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = Guid.CreateVersion7(),
                    Username = "backup_admin",
                    PasswordHash = "hash",
                    Role = "SuperAdmin",
                    TotpEnabled = false,
                });
                db.FtpUsers.Add(user);
                db.FtpUserSshKeys.Add(new FtpUserSshKeyEntity
                {
                    Id = Guid.CreateVersion7(),
                    FtpUserId = user.Id,
                    Label = "Primary",
                    Algorithm = validKey!.Algorithm,
                    PublicKeyOpenSsh = validKey.NormalizedOpenSsh,
                    PublicKeyBlobBase64 = validKey.KeyBlobBase64,
                    FingerprintSha256 = validKey.FingerprintSha256,
                });
                await db.SaveChangesAsync();
            }

            var lockout = new AccountLockoutPolicyService();
            lockout.Update(true, 5, 0, true, 2, 1);
            var ipBlock = new IpBlockService(
                sp.GetRequiredService<IServiceScopeFactory>(),
                TimeProvider.System,
                NullLogger<IpBlockService>.Instance);
            await ipBlock.InitializeFromDatabaseAsync();
            var settingsNotifier = new StubSettingsNotifier(ServerSettingsRuntimeSnapshot.CreateDefault() with
            {
                SftpEnabled = true,
                SftpAllowPublicKeyAuth = true,
            });

            var auth = new DbUserAuthenticator(
                sp.GetRequiredService<IServiceScopeFactory>(),
                new PasswordHasher(),
                lockoutPolicy: lockout,
                ipBlockService: ipBlock,
                settingsNotifier: settingsNotifier);

            // 1) 認証成功 -> LastUsedAtUtc 更新 & 監査ログ SFTP_LOGIN_SUCCESS
            VfsResult<AuthenticatedUser> ok = await auth.AuthenticatePublicKeyAsync("pubkey_user", validKey!.KeyBlob, validKey.Algorithm, "203.0.113.10");
            ok.IsSuccess.Should().BeTrue();
            ok.Value!.Username.Should().Be("pubkey_user");

            using (IServiceScope checkScope = sp.CreateScope())
            {
                var db = checkScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                FtpUserSshKeyEntity keyRow = await db.FtpUserSshKeys.SingleAsync();
                keyRow.LastUsedAtUtc.Should().NotBeNull();
                (await db.AuditLogs.AnyAsync(a => a.Action == "SFTP_LOGIN_SUCCESS")).Should().BeTrue();
            }

            // 2) SftpAllowPublicKeyAuth=false -> 拒否
            settingsNotifier.Current = settingsNotifier.Current with { SftpAllowPublicKeyAuth = false };
            VfsResult<AuthenticatedUser> disabledRes = await auth.AuthenticatePublicKeyAsync("pubkey_user", validKey.KeyBlob, validKey.Algorithm, "203.0.113.10");
            disabledRes.IsSuccess.Should().BeFalse();
            settingsNotifier.Current = settingsNotifier.Current with { SftpAllowPublicKeyAuth = true };

            // 3) IP ブロック中は RateLimited
            await ipBlock.AddManualBlockAsync("203.0.113.99", "test block", durationMinutes: 10, actorId: "admin", actorClientIp: "127.0.0.1");
            VfsResult<AuthenticatedUser> blockedIpRes = await auth.AuthenticatePublicKeyAsync("pubkey_user", validKey.KeyBlob, validKey.Algorithm, "203.0.113.99");
            blockedIpRes.IsSuccess.Should().BeFalse();
            blockedIpRes.ErrorCode.Should().Be(JinraiFTPD.Core.ErrorCode.RateLimited);

            // 4) 鍵不一致を 2 回でアカウントロック
            VfsResult<AuthenticatedUser> mismatch1 = await auth.AuthenticatePublicKeyAsync("pubkey_user", wrongKey!.KeyBlob, wrongKey.Algorithm, "203.0.113.11");
            mismatch1.IsSuccess.Should().BeFalse();
            VfsResult<AuthenticatedUser> mismatch2 = await auth.AuthenticatePublicKeyAsync("pubkey_user", wrongKey.KeyBlob, wrongKey.Algorithm, "203.0.113.11");
            mismatch2.IsSuccess.Should().BeFalse();

            // ロック後は正しい鍵でも拒否
            VfsResult<AuthenticatedUser> lockedRes = await auth.AuthenticatePublicKeyAsync("pubkey_user", validKey.KeyBlob, validKey.Algorithm, "203.0.113.11");
            lockedRes.IsSuccess.Should().BeFalse();

            using (IServiceScope auditScope = sp.CreateScope())
            {
                var db = auditScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                List<string> actions = await db.AuditLogs.Select(a => a.Action).ToListAsync();
                actions.Should().Contain("SFTP_LOGIN_FAILED");
                actions.Should().Contain("SFTP_USER_LOCKOUT");
                actions.Should().Contain("SFTP_LOGIN_LOCKED");
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // Ignore temp cleanup failure on Windows
            }
        }
    }

    /// <summary>
    /// [UT_SFTP_IPC_001_IpcEndpoints_AuthPublicKeyStatRmdirReadAtWriteAtPartialWriteAndHook]
    /// gRPC IPC 拡張（RuntimeLimits ホスト鍵配布・AuthenticatePublicKey・Stat・RemoveDirectory・ReadAt・WriteAt・PartialWrite・CommitWrite フック）を検証します。
    /// </summary>
    [Fact]
    public async Task UT_SFTP_IPC_001_IpcEndpoints_AuthPublicKeyStatRmdirReadAtWriteAtPartialWriteAndHook()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "jinrai-sftp-ipc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            SshPublicKeyHelper.TryParse(SampleEd25519KeyLine, out ParsedSshPublicKey? validKey, out _).Should().BeTrue();
            Guid userId = Guid.NewGuid();
            var stubAuth = new StubPublicKeyAuthenticator(userId, validKey!.KeyBlob);
            var sessionMgr = new InMemorySessionManager(stubAuth);
            using LocalStorageProvider localProvider = LocalStorageProvider.Create(tempRoot).Value!;
            var mountId = Guid.NewGuid();
            var mountCtx = new MountContext(
                MountId: mountId,
                VirtualPath: VirtualPath.Root,
                IsReadOnly: false,
                IsEnabled: true,
                StorageProvider: localProvider,
                OwnerUserId: userId,
                OwnerPermissionsMask: 63,
                GroupPermissionsMask: 63,
                OtherPermissionsMask: 63);
            var vfsProvider = new StubVfsContextProvider([mountCtx]);
            var eventHub = new EngineEventHub();
            var hostKeyProvider = new StubHostKeyProvider([
                new SshHostKeyRuntimeEntry("ecdsa-sha2-nistp256", "-----BEGIN PRIVATE KEY-----\nDUMMY\n-----END PRIVATE KEY-----", "SHA256:testfp"),
            ]);
            var settingsStore = new EngineRuntimeSettingsStore(eventHub, hostKeyProvider);
            settingsStore.Initialize(ServerSettingsRuntimeSnapshot.CreateDefault() with
            {
                SftpEnabled = true,
                SftpPort = 2222,
                SftpBanner = "Test SFTP Banner",
            });

            var hook = new RecordingHook();
            var telemetry = new DashboardTelemetryService();
            var dispatcher = new FtpEventHookDispatcher([hook], NullLogger<FtpEventHookDispatcher>.Instance);

            var ipc = new EngineIpcService(
                sessionMgr,
                vfsProvider,
                new VfsPathNormalizer(),
                new AclEvaluator(),
                new VfsService(),
                new QuotaCalculator(),
                new HandleTable(),
                eventHub,
                NullLogger<EngineIpcService>.Instance,
                settingsStore: settingsStore,
                telemetry: telemetry,
                hookDispatcher: dispatcher);

            // RuntimeLimits に SFTP 設定と SSH ホスト鍵が含まれること
            RuntimeLimits limits = settingsStore.BuildRuntimeLimits(new EngineIpcOptions());
            limits.SftpEnabled.Should().BeTrue();
            limits.SftpPort.Should().Be(2222);
            limits.SftpBanner.Should().Be("Test SFTP Banner");
            limits.SshHostKeys.Should().ContainSingle(k => k.Algorithm == "ecdsa-sha2-nistp256" && k.FingerprintSha256 == "SHA256:testfp");

            // AuthenticatePublicKey
            AuthenticateResponse authResp = await ipc.AuthenticatePublicKey(
                new AuthenticatePublicKeyRequest
                {
                    EngineId = "eng-1",
                    Username = "alice",
                    PublicKeyBlob = ByteString.CopyFrom(validKey.KeyBlob),
                    Algorithm = validKey.Algorithm,
                    ClientIp = "198.51.100.20",
                    ClientPort = 54321,
                    SessionId = "sftp-sess-1",
                    Protocol = "SFTP",
                },
                new TestServerCallContext());
            authResp.Status.Code.Should().Be(ProtoErrorCode.Ok);
            string token = authResp.SessionToken;
            sessionMgr.GetActiveSessions().Single().Protocol.Should().Be("SFTP");
            hook.PostLogins.Should().ContainSingle(x => x.Protocol == "SFTP" && x.Succeeded);

            // 初期ファイル作成: "0123456789"
            string targetFile = Path.Combine(tempRoot, "data.txt");
            await File.WriteAllTextAsync(targetFile, "0123456789", Encoding.ASCII);

            // Stat
            StatResponse statResp = await ipc.Stat(
                new StatRequest { EngineId = "eng-1", SessionToken = token, CurrentVirtualCwd = "/", TargetPath = "/data.txt" },
                new TestServerCallContext());
            statResp.Status.Code.Should().Be(ProtoErrorCode.Ok);
            statResp.Entry.SizeBytes.Should().Be(10);
            statResp.Entry.IsDirectory.Should().BeFalse();

            // ReadAt (offset 3, length 4 -> "3456")
            OpenReadResponse openRead = await ipc.OpenRead(
                new OpenReadRequest { EngineId = "eng-1", SessionToken = token, TransferId = "rd-1", CurrentVirtualCwd = "/", TargetPath = "/data.txt" },
                new TestServerCallContext());
            ReadAtResponse readAt = await ipc.ReadAt(
                new ReadAtRequest { EngineId = "eng-1", SessionToken = token, ReadHandle = openRead.ReadHandle, Offset = 3, Length = 4 },
                new TestServerCallContext());
            readAt.Status.Code.Should().Be(ProtoErrorCode.Ok);
            readAt.Data.ToStringUtf8().Should().Be("3456");
            readAt.IsEof.Should().BeFalse();
            await ipc.CloseRead(new CloseReadRequest { EngineId = "eng-1", SessionToken = token, ReadHandle = openRead.ReadHandle, Completed = true, BytesSent = 4 }, new TestServerCallContext());

            // WriteAt with PartialWrite & RequireExisting (offset 3, "ABCD" -> "012ABCD789")
            OpenWriteResponse missingResp = await ipc.OpenWrite(
                new OpenWriteRequest { EngineId = "eng-1", SessionToken = token, TransferId = "wr-miss", CurrentVirtualCwd = "/", TargetPath = "/nope.txt", Mode = ProtoWriteMode.PartialWrite, RequireExisting = true },
                new TestServerCallContext());
            missingResp.Status.Code.Should().Be(ProtoErrorCode.PathNotFound);

            OpenWriteResponse openWrite = await ipc.OpenWrite(
                new OpenWriteRequest { EngineId = "eng-1", SessionToken = token, TransferId = "wr-1", CurrentVirtualCwd = "/", TargetPath = "/data.txt", Mode = ProtoWriteMode.PartialWrite, RequireExisting = true },
                new TestServerCallContext());
            openWrite.Status.Code.Should().Be(ProtoErrorCode.Ok);

            WriteAtResponse writeAt = await ipc.WriteAt(
                new WriteAtRequest { EngineId = "eng-1", SessionToken = token, WriteHandle = openWrite.WriteHandle, Offset = 3, Data = ByteString.CopyFromUtf8("ABCD") },
                new TestServerCallContext());
            writeAt.Status.Code.Should().Be(ProtoErrorCode.Ok);
            writeAt.BytesWritten.Should().Be(4);
            writeAt.CurrentSizeBytes.Should().Be(10);

            CommitWriteResponse commit = await ipc.CommitWrite(
                new CommitWriteRequest { EngineId = "eng-1", SessionToken = token, WriteHandle = openWrite.WriteHandle, IdempotencyKey = "idem-1" },
                new TestServerCallContext());
            commit.Status.Code.Should().Be(ProtoErrorCode.Ok);
            (await File.ReadAllTextAsync(targetFile, Encoding.ASCII)).Should().Be("012ABCD789");
            hook.UploadVerifications.Should().ContainSingle();

            // CreateDirectory -> RemoveDirectory
            CreateDirectoryResponse mkdir = await ipc.CreateDirectory(
                new CreateDirectoryRequest { EngineId = "eng-1", SessionToken = token, CurrentVirtualCwd = "/", TargetPath = "/subdir" },
                new TestServerCallContext());
            mkdir.Status.Code.Should().Be(ProtoErrorCode.Ok);

            RemoveDirectoryResponse rmdir = await ipc.RemoveDirectory(
                new RemoveDirectoryRequest { EngineId = "eng-1", SessionToken = token, CurrentVirtualCwd = "/", TargetPath = "/subdir" },
                new TestServerCallContext());
            rmdir.Status.Code.Should().Be(ProtoErrorCode.Ok);
            Directory.Exists(Path.Combine(tempRoot, "subdir")).Should().BeFalse();
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
                // Ignore cleanup failure
            }
        }
    }

    private static string GenerateRandomEd25519Line(string comment)
    {
        byte[] alg = Encoding.ASCII.GetBytes("ssh-ed25519");
        byte[] key = RandomNumberGenerator.GetBytes(32);
        byte[] blob = new byte[4 + alg.Length + 4 + key.Length];
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(0, 4), (uint)alg.Length);
        alg.CopyTo(blob.AsSpan(4));
        BinaryPrimitives.WriteUInt32BigEndian(blob.AsSpan(4 + alg.Length, 4), (uint)key.Length);
        key.CopyTo(blob.AsSpan(8 + alg.Length));
        return $"ssh-ed25519 {Convert.ToBase64String(blob)} {comment}";
    }

    private sealed class StubSettingsNotifier(ServerSettingsRuntimeSnapshot initial) : IServerSettingsRuntimeNotifier
    {
        public ServerSettingsRuntimeSnapshot Current { get; set; } = initial;
        public ServerSettingsRuntimeSnapshot? GetCurrentSnapshot() => Current;
        public Task NotifySettingsUpdatedAsync(ServerSettingsRuntimeSnapshot snapshot, CancellationToken ct = default)
        {
            Current = snapshot;
            return Task.CompletedTask;
        }
    }

    private sealed class StubHostKeyProvider(IReadOnlyList<SshHostKeyRuntimeEntry> keys) : ISshHostKeyRuntimeProvider
    {
        public IReadOnlyList<SshHostKeyRuntimeEntry> GetActiveHostKeys() => keys;
        public Task RefreshCacheAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubPublicKeyAuthenticator(Guid userId, byte[] expectedBlob) : IUserAuthenticator
    {
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
            Task.FromResult(VfsResult<AuthenticatedUser>.Failure(JinraiFTPD.Core.ErrorCode.AuthInvalidCredentials, "No password."));

        public Task<VfsResult<AuthenticatedUser>> AuthenticatePublicKeyAsync(
            string username,
            ReadOnlyMemory<byte> publicKeyBlob,
            string? algorithm,
            string? clientIp,
            CancellationToken ct = default)
        {
            if (username == "alice" && CryptographicOperations.FixedTimeEquals(publicKeyBlob.Span, expectedBlob))
            {
                return Task.FromResult(VfsResult<AuthenticatedUser>.Success(
                    new AuthenticatedUser(userId, "alice", VirtualPath.Root, 0, [])));
            }

            return Task.FromResult(VfsResult<AuthenticatedUser>.Failure(JinraiFTPD.Core.ErrorCode.AuthInvalidCredentials, "Mismatch."));
        }
    }

    private sealed class StubVfsContextProvider(IReadOnlyList<MountContext> mounts) : IVfsContextProvider
    {
        public Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default) => Task.FromResult(mounts);
        public Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AclEntryRule>>([]);
        public Task<QuotaDefinition?> GetEffectiveQuotaAsync(Guid userId, IReadOnlyList<Guid> groupIds, Guid mountId, CancellationToken ct = default) =>
            Task.FromResult<QuotaDefinition?>(null);
    }

    private sealed class RecordingHook : IFtpEventHook
    {
        public string HookId => "test-recording";
        public int Priority => 100;
        public List<FtpLoginContext> PostLogins { get; } = [];
        public List<FtpUploadVerifyContext> UploadVerifications { get; } = [];

        public Task OnPostLoginAsync(FtpLoginContext context, CancellationToken ct)
        {
            PostLogins.Add(context);
            return Task.CompletedTask;
        }

        public Task<HookResult> OnUploadVerifyAsync(FtpUploadVerifyContext context, CancellationToken ct)
        {
            UploadVerifications.Add(context);
            return Task.FromResult(HookResult.Ok());
        }
    }

    private sealed class TestServerCallContext : ServerCallContext
    {
        protected override string MethodCore => "Test";
        protected override string HostCore => "localhost";
        protected override string PeerCore => "127.0.0.1";
        protected override DateTime DeadlineCore => DateTime.UtcNow.AddMinutes(1);
        protected override Metadata RequestHeadersCore => [];
        protected override CancellationToken CancellationTokenCore => CancellationToken.None;
        protected override Metadata ResponseTrailersCore => [];
        protected override Status StatusCore { get; set; }
        protected override WriteOptions? WriteOptionsCore { get; set; }
        protected override AuthContext AuthContextCore => new(string.Empty, []);
        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) => throw new NotSupportedException();
        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}
