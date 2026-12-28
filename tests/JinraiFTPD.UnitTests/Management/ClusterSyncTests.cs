// ============================================================================
// ファイル名 : ClusterSyncTests.cs
// 機能概要   : サーバー間設定同期・暗号化分散通知 (HKDF/AES-256-GCM/HMAC/リプレイ防御/証明書ピンニング/2ノード実 HTTPS 結合) テスト
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [ClusterSyncTests] クラスタ設定同期・暗号化分散通知のセキュリティ不変条件および 2 ノード実 HTTPS 同期動作を検証します。
/// </summary>
public sealed class ClusterSyncTests
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [UT_CLUSTER_001_CryptoEnvelope_AadTamper_HmacTimestampReplay_And_SecretEncryption]
    /// HKDF/AES-256-GCM 往復復号・AAD 改ざん検出・HMAC 検証・タイムスタンプ許容境界（固定時刻 ±300/±301 秒 &amp; 実 HTTPS 期限外）・ノンスリプレイ拒否・DB 暗号化保存を検証します。
    /// </summary>
    [Fact]
    public async Task UT_CLUSTER_001_CryptoEnvelope_AadTamper_HmacTimestampReplay_And_SecretEncryption()
    {
        string secret = ClusterCryptoHelper.GenerateSharedSecret();
        secret.Length.Should().Be(43);

        byte[] plaintext = Encoding.UTF8.GetBytes("{\"hello\":\"cluster\"}");
        ClusterEnvelopeCipher cipher = ClusterCryptoHelper.EncryptEnvelope(secret, "snapshot", "node-a", 7, plaintext);
        byte[] roundtrip = ClusterCryptoHelper.DecryptEnvelope(secret, "snapshot", "node-a", 7, cipher.EncryptedPayload, cipher.Nonce, cipher.Tag);
        roundtrip.Should().Equal(plaintext);

        // AAD 改ざん検出 (種別・送信元・リビジョン不一致)
        Action tamperType = () => ClusterCryptoHelper.DecryptEnvelope(secret, "notify", "node-a", 7, cipher.EncryptedPayload, cipher.Nonce, cipher.Tag);
        tamperType.Should().Throw<CryptographicException>();
        Action tamperNode = () => ClusterCryptoHelper.DecryptEnvelope(secret, "snapshot", "node-b", 7, cipher.EncryptedPayload, cipher.Nonce, cipher.Tag);
        tamperNode.Should().Throw<CryptographicException>();
        Action tamperRev = () => ClusterCryptoHelper.DecryptEnvelope(secret, "snapshot", "node-a", 8, cipher.EncryptedPayload, cipher.Nonce, cipher.Tag);
        tamperRev.Should().Throw<CryptographicException>();

        // 実時計非依存の厳密なタイムスタンプ許容境界検証 (±300 秒許可 / ±301 秒拒否 / オーバーフロー安全)
        const long fixedNow = 1_767_000_000L;
        ClusterRequestAuthenticator.IsTimestampWithinTolerance(fixedNow, fixedNow - 301).Should().BeFalse();
        ClusterRequestAuthenticator.IsTimestampWithinTolerance(fixedNow, fixedNow - 300).Should().BeTrue();
        ClusterRequestAuthenticator.IsTimestampWithinTolerance(fixedNow, fixedNow).Should().BeTrue();
        ClusterRequestAuthenticator.IsTimestampWithinTolerance(fixedNow, fixedNow + 300).Should().BeTrue();
        ClusterRequestAuthenticator.IsTimestampWithinTolerance(fixedNow, fixedNow + 301).Should().BeFalse();
        ClusterRequestAuthenticator.IsTimestampWithinTolerance(fixedNow, long.MinValue).Should().BeFalse();
        ClusterRequestAuthenticator.IsTimestampWithinTolerance(fixedNow, long.MaxValue).Should().BeFalse();

        // 実ノード上でタイムスタンプ期限外・同一ノンスリプレイ・DB 平文非残存を検証
        await using var node = await ClusterNodeFixture.CreateAsync("primary-test");
        await node.UpdateClusterConfigAsync(ClusterRoles.Primary, "Primary Node", pushEnabled: false);

        ClusterPeerCreateResponse peerCreated = await node.CreatePeerAsync(new ClusterPeerCreateRequest(
            PeerNodeId: "replica-01",
            Name: "Replica 01",
            Role: ClusterRoles.Replica,
            EndpointBaseUrl: "https://127.0.0.1:9443"));
        peerCreated.RawSharedSecret.Length.Should().Be(43);
        peerCreated.Peer.SecretPrefix.Should().Be(peerCreated.RawSharedSecret[..8]);

        // DB に平文共有シークレットが存在しないこと
        using (IServiceScope scope = node.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            ClusterPeerEntity row = await db.ClusterPeers.SingleAsync(p => p.Id == peerCreated.Peer.Id);
            row.EncryptedSharedSecret.Should().StartWith("enc:v1:");
            row.EncryptedSharedSecret.Should().NotContain(peerCreated.RawSharedSecret);
        }

        // 一覧 JSON にシークレットが含まれないこと
        HttpResponseMessage listResp = await node.SendAdminAsync(HttpMethod.Get, "/api/v1/cluster/peers", node.SuperAdminToken);
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        string listJson = await listResp.Content.ReadAsStringAsync();
        listJson.Should().NotContain(peerCreated.RawSharedSecret);
        listJson.Should().NotContain("encryptedSharedSecret");

        // 正常署名リクエスト → 200 OK
        long validNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string validNonce = ClusterCryptoHelper.GenerateNonceHex();
        (await node.SendRawSignedHeartbeatAsync("replica-01", peerCreated.RawSharedSecret, validNow, validNonce)).StatusCode
            .Should().Be(HttpStatusCode.OK);

        // 同一ノンス再送 (リプレイ攻撃) → 401 Unauthorized
        (await node.SendRawSignedHeartbeatAsync("replica-01", peerCreated.RawSharedSecret, validNow, validNonce)).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        // タイムスタンプ期限外 (+360 / -360 秒: CI 遅延に耐える十分な余白) → 401 Unauthorized
        long futureBase = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        (await node.SendRawSignedHeartbeatAsync("replica-01", peerCreated.RawSharedSecret, futureBase + 360, ClusterCryptoHelper.GenerateNonceHex())).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        long pastBase = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        (await node.SendRawSignedHeartbeatAsync("replica-01", peerCreated.RawSharedSecret, pastBase - 360, ClusterCryptoHelper.GenerateNonceHex())).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        // 改ざん署名 → 401 Unauthorized
        long badSigNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        using HttpRequestMessage badSigReq = new(HttpMethod.Post, "/api/cluster/v1/heartbeat");
        badSigReq.Headers.TryAddWithoutValidation(ClusterCryptoHelper.NodeIdHeaderName, "replica-01");
        badSigReq.Headers.TryAddWithoutValidation(ClusterCryptoHelper.TimestampHeaderName, badSigNow.ToString());
        badSigReq.Headers.TryAddWithoutValidation(ClusterCryptoHelper.NonceHeaderName, ClusterCryptoHelper.GenerateNonceHex());
        badSigReq.Headers.TryAddWithoutValidation(ClusterCryptoHelper.SignatureHeaderName, new string('0', 64));
        (await node.Client.SendAsync(badSigReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// [UT_CLUSTER_002_StandaloneAttackSurface_Validation_And_Rbac]
    /// standalone 時の攻撃面ゼロ (全 /api/cluster/v1/* が 404)・URL/ピン検証・RBAC (SuperAdmin 限定変更) を検証します。
    /// </summary>
    [Fact]
    public async Task UT_CLUSTER_002_StandaloneAttackSurface_Validation_And_Rbac()
    {
        await using var node = await ClusterNodeFixture.CreateAsync("standalone-node");

        // 既定 standalone では全ノード間 API が 404
        (await node.Client.PostAsync("/api/cluster/v1/heartbeat", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await node.Client.GetAsync("/api/cluster/v1/snapshot")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await node.Client.PostAsync("/api/cluster/v1/notify", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // http://・クエリ付き URL・不正ピン拒否
        (await node.SendAdminAsync(HttpMethod.Post, "/api/v1/cluster/peers", node.SuperAdminToken,
            new ClusterPeerCreateRequest("p1", "Bad HTTP", ClusterRoles.Replica, "http://127.0.0.1:8443"))).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await node.SendAdminAsync(HttpMethod.Post, "/api/v1/cluster/peers", node.SuperAdminToken,
            new ClusterPeerCreateRequest("p2", "Bad Query", ClusterRoles.Replica, "https://127.0.0.1:8443?a=1"))).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await node.SendAdminAsync(HttpMethod.Post, "/api/v1/cluster/peers", node.SuperAdminToken,
            new ClusterPeerCreateRequest("p3", "Bad Pin", ClusterRoles.Replica, "https://127.0.0.1:8443", PinnedCertSha256: "INVALID"))).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);

        // Auditor / Operator は読み取り可・変更不可 (403)
        foreach (string token in new[] { node.AuditorToken, node.OperatorToken })
        {
            (await node.SendAdminAsync(HttpMethod.Get, "/api/v1/cluster/status", token)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await node.SendAdminAsync(HttpMethod.Get, "/api/v1/cluster/peers", token)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await node.SendAdminAsync(HttpMethod.Get, "/api/v1/cluster/logs", token)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await node.SendAdminAsync(HttpMethod.Put, "/api/v1/cluster/config", token,
                new ClusterConfigUpdateRequest(ClusterRoles.Primary, "Nope", 300, true, null))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await node.SendAdminAsync(HttpMethod.Post, "/api/v1/cluster/peers", token,
                new ClusterPeerCreateRequest("p4", "Nope", ClusterRoles.Replica, "https://127.0.0.1:8443"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await node.SendAdminAsync(HttpMethod.Post, "/api/v1/cluster/sync", token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    /// <summary>
    /// [UT_CLUSTER_003_TwoNodeRealHttps_CertPinning_PullSync_NoOp_And_Preservation]
    /// 2 ノード実 HTTPS 通信で証明書ピンニング検証・全カテゴリ Pull 同期・Replica 固有状態/SuperAdmin 保持・重複同期 No-Op を検証します。
    /// </summary>
    [Fact]
    public async Task UT_CLUSTER_003_TwoNodeRealHttps_CertPinning_PullSync_NoOp_And_Preservation()
    {
        await using var primary = await ClusterNodeFixture.CreateAsync("primary-https", enableFastWorker: false);
        await using var replica = await ClusterNodeFixture.CreateAsync("replica-https", enableFastWorker: false);

        ClusterNodeConfiguration pCfg = await primary.UpdateClusterConfigAsync(ClusterRoles.Primary, "Primary-A", pushEnabled: false);
        ClusterNodeConfiguration rCfg = await replica.UpdateClusterConfigAsync(ClusterRoles.Replica, "Replica-B", pushEnabled: false);

        string sharedSecret = ClusterCryptoHelper.GenerateSharedSecret();
        await primary.CreatePeerAsync(new ClusterPeerCreateRequest(
            rCfg.ClusterNodeId, "Replica-B", ClusterRoles.Replica, replica.BaseUrl, replica.CertSha256, sharedSecret));

        // 誤った証明書ピン → 疎通確認失敗
        string wrongPin = new('A', 64);
        ClusterPeerCreateResponse replicaPeer = await replica.CreatePeerAsync(new ClusterPeerCreateRequest(
            pCfg.ClusterNodeId, "Primary-A", ClusterRoles.Primary, primary.BaseUrl, wrongPin, sharedSecret));
        HttpResponseMessage badPinResp = await replica.SendAdminAsync(HttpMethod.Post, $"/api/v1/cluster/peers/{replicaPeer.Peer.Id}/test", replica.SuperAdminToken);
        badPinResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await badPinResp.Content.ReadFromJsonAsync<ClusterPeerTestResponse>(JsonOpts))!.Succeeded.Should().BeFalse();

        // 正しい証明書ピンへ更新 → 疎通確認成功
        (await replica.SendAdminAsync(
            HttpMethod.Put,
            $"/api/v1/cluster/peers/{replicaPeer.Peer.Id}",
            replica.SuperAdminToken,
            new ClusterPeerUpdateRequest("Primary-A", primary.BaseUrl, primary.CertSha256, true))).StatusCode.Should().Be(HttpStatusCode.OK);
        HttpResponseMessage okPinResp = await replica.SendAdminAsync(HttpMethod.Post, $"/api/v1/cluster/peers/{replicaPeer.Peer.Id}/test", replica.SuperAdminToken);
        ClusterPeerTestResponse? okTest = await okPinResp.Content.ReadFromJsonAsync<ClusterPeerTestResponse>(JsonOpts);
        okTest!.Succeeded.Should().BeTrue();
        okTest.RemoteNodeId.Should().Be(pCfg.ClusterNodeId);
        okTest.RemoteRole.Should().Be(ClusterRoles.Primary);

        // Primary 側にテストデータを投入 (FTP ユーザー・グループ・VFS マウント・ACL・IP ブロック・共有リンク)
        Guid ftpUserId = Guid.NewGuid();
        Guid ftpGroupId = Guid.NewGuid();
        Guid mountId = Guid.NewGuid();
        Guid shareId = Guid.NewGuid();
        using (IServiceScope scope = primary.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
            db.FtpGroups.Add(new FtpGroupEntity { Id = ftpGroupId, Name = "sync-group", IsEnabled = true });
            db.FtpUsers.Add(new FtpUserEntity
            {
                Id = ftpUserId,
                Username = "alice-sync",
                PasswordHash = hasher.HashPassword("AlicePass!123"),
                IsEnabled = true,
                HomeVirtualPath = "/",
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            db.FtpUserGroups.Add(new FtpUserGroupEntity { UserId = ftpUserId, GroupId = ftpGroupId, AssignedAt = DateTimeOffset.UtcNow });
            db.Mounts.Add(new MountEntity
            {
                Id = mountId,
                VirtualPath = "/shared",
                ProviderType = "Local",
                ProviderConfigEnc = primary.DataDir,
                IsEnabled = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            db.AclEntries.Add(new AclEntryEntity
            {
                Id = Guid.NewGuid(),
                VirtualPathPrefix = "/shared",
                PrincipalType = "User",
                PrincipalId = ftpUserId,
                Effect = "Allow",
                PermissionsMask = 3,
                InheritToChildren = true,
            });
            db.IpBlocks.Add(new IpBlockEntity
            {
                Id = Guid.NewGuid(),
                IpAddress = "203.0.113.77",
                BlockType = "Manual",
                Source = "Admin",
                Reason = "Cluster sync test",
                BlockedAtUtc = DateTimeOffset.UtcNow,
            });
            db.ShareLinks.Add(new ShareLinkEntity
            {
                Id = shareId,
                TokenHashSha256 = new string('f', 64),
                TokenPrefix = "syncpref",
                ShareType = "download",
                OwnerFtpUserId = ftpUserId,
                VirtualPath = "/shared/a.txt",
                DisplayName = "Synced Share",
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(3),
                CreatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        // Replica Pull 同期実行 → 全カテゴリ反映 + 自ノード識別・SuperAdmin 保持
        HttpResponseMessage syncResp1 = await replica.SendAdminAsync(HttpMethod.Post, "/api/v1/cluster/sync", replica.SuperAdminToken);
        syncResp1.StatusCode.Should().Be(HttpStatusCode.OK);
        ClusterSyncTriggerResponse? sync1 = await syncResp1.Content.ReadFromJsonAsync<ClusterSyncTriggerResponse>(JsonOpts);
        sync1!.Succeeded.Should().BeTrue();
        sync1.Status.Should().Be("applied");

        using (IServiceScope scope = replica.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            (await db.FtpUsers.AsNoTracking().AnyAsync(u => u.Username == "alice-sync")).Should().BeTrue();
            (await db.FtpGroups.AsNoTracking().AnyAsync(g => g.Name == "sync-group")).Should().BeTrue();
            (await db.Mounts.AsNoTracking().AnyAsync(m => m.Id == mountId)).Should().BeTrue();
            (await db.AclEntries.AsNoTracking().AnyAsync(a => a.VirtualPathPrefix == "/shared")).Should().BeTrue();
            (await db.IpBlocks.AsNoTracking().AnyAsync(b => b.IpAddress == "203.0.113.77")).Should().BeTrue();
            (await db.ShareLinks.AsNoTracking().AnyAsync(s => s.Id == shareId)).Should().BeTrue();
            (await db.AdminUsers.AsNoTracking().AnyAsync(a => a.Username == "replica-admin" && a.Role == ManagementRbac.RoleSuperAdmin)).Should().BeTrue();
        }

        ClusterNodeConfiguration replicaAfter = await replica.App.Services.GetRequiredService<ClusterConfigService>().GetConfigurationAsync();
        replicaAfter.ClusterRole.Should().Be(ClusterRoles.Replica);
        replicaAfter.ClusterNodeId.Should().Be(rCfg.ClusterNodeId);
        replicaAfter.ClusterNodeName.Should().Be("Replica-B");

        // 同リビジョン再同期 → up_to_date (ノーオペレーション)
        HttpResponseMessage syncResp2 = await replica.SendAdminAsync(HttpMethod.Post, "/api/v1/cluster/sync", replica.SuperAdminToken);
        ClusterSyncTriggerResponse? sync2 = await syncResp2.Content.ReadFromJsonAsync<ClusterSyncTriggerResponse>(JsonOpts);
        sync2!.Succeeded.Should().BeTrue();
        sync2.Status.Should().Be("up_to_date");
    }

    /// <summary>
    /// [UT_CLUSTER_004_TwoNodeRealHttps_PushNotification_AutoPull_Logs_And_JfbakBackup]
    /// Primary 変更トリガーによる暗号化 Push 通知 → Replica 自動 Pull 同期 → 履歴記録 → .jfbak バックアップ復元を検証します。
    /// </summary>
    [Fact]
    public async Task UT_CLUSTER_004_TwoNodeRealHttps_PushNotification_AutoPull_Logs_And_JfbakBackup()
    {
        await using var primary = await ClusterNodeFixture.CreateAsync("primary-push", enableFastWorker: true);
        await using var replica = await ClusterNodeFixture.CreateAsync("replica-push", enableFastWorker: true);

        ClusterNodeConfiguration pCfg = await primary.UpdateClusterConfigAsync(ClusterRoles.Primary, "Primary-Push", pushEnabled: true);
        ClusterNodeConfiguration rCfg = await replica.UpdateClusterConfigAsync(ClusterRoles.Replica, "Replica-Push", pushEnabled: true);

        string sharedSecret = ClusterCryptoHelper.GenerateSharedSecret();
        await primary.CreatePeerAsync(new ClusterPeerCreateRequest(
            rCfg.ClusterNodeId, "Replica-Push", ClusterRoles.Replica, replica.BaseUrl, replica.CertSha256, sharedSecret));
        await replica.CreatePeerAsync(new ClusterPeerCreateRequest(
            pCfg.ClusterNodeId, "Primary-Push", ClusterRoles.Primary, primary.BaseUrl, primary.CertSha256, sharedSecret));

        // Primary で管理 API 経由の IP ブロックを追加 → 変更通知フィルタが暗号化 Push 通知を起動
        HttpResponseMessage addBlockResp = await primary.SendAdminAsync(
            HttpMethod.Post,
            "/api/v1/security/ip-blocks",
            primary.SuperAdminToken,
            new IpBlockCreateRequest("198.51.100.42", "Push notification test", 60));
        addBlockResp.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.Created);

        // Replica DB に自動反映されるまで決定論的に待機 (最大 15 秒)
        bool replicated = false;
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            using IServiceScope scope = replica.App.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            if (await db.IpBlocks.AsNoTracking().AnyAsync(b => b.IpAddress == "198.51.100.42"))
            {
                replicated = true;
                break;
            }

            await Task.Delay(100);
        }

        replicated.Should().BeTrue("Primary の変更が暗号化 Push 通知経由で Replica へ自動同期される必要があります");

        // 同期履歴に push_notify (Primary) / pull_sync (Replica) が記録されていること
        List<ClusterSyncLogDto>? pLogs = await (await primary.SendAdminAsync(HttpMethod.Get, "/api/v1/cluster/logs?limit=20", primary.AuditorToken))
            .Content.ReadFromJsonAsync<List<ClusterSyncLogDto>>(JsonOpts);
        pLogs.Should().Contain(l => l.Direction == ClusterSyncDirections.PushNotify && l.Succeeded);

        List<ClusterSyncLogDto>? rLogs = await (await replica.SendAdminAsync(HttpMethod.Get, "/api/v1/cluster/logs?limit=20", replica.AuditorToken))
            .Content.ReadFromJsonAsync<List<ClusterSyncLogDto>>(JsonOpts);
        rLogs.Should().Contain(l => l.Direction == ClusterSyncDirections.PullSync && l.Succeeded);

        // .jfbak バックアップ/リストアで自ノード cluster.config が保持されること
        const string passphrase = "ClusterBackupPass!2026";
        using IServiceScope expScope = replica.App.Services.CreateScope();
        var backupSvc = expScope.ServiceProvider.GetRequiredService<BackupRestoreService>();
        AdminOperationResult<BackupExportArtifact> exported = await backupSvc.ExportAsync(
            new BackupExportRequest("custom", [BackupCategoryIds.ServerSettings], passphrase, passphrase),
            replica.SuperAdminId.ToString("D"),
            "127.0.0.1");
        exported.StatusCode.Should().Be(StatusCodes.Status200OK);

        await replica.UpdateClusterConfigAsync(ClusterRoles.Standalone, "Temp-Changed", pushEnabled: false);

        AdminOperationResult<BackupRestoreResponse> restored = await backupSvc.RestoreAsync(
            new BackupRestoreRequest(exported.Value!.ContentUtf8, passphrase, "custom", [BackupCategoryIds.ServerSettings]),
            replica.SuperAdminId.ToString("D"),
            "127.0.0.1");
        restored.StatusCode.Should().Be(StatusCodes.Status200OK);

        ClusterConfigService replicaCfgSvc = replica.App.Services.GetRequiredService<ClusterConfigService>();
        replicaCfgSvc.InvalidateCache();
        ClusterNodeConfiguration restoredCfg = await replicaCfgSvc.GetConfigurationAsync();
        restoredCfg.ClusterRole.Should().Be(ClusterRoles.Replica);
        restoredCfg.ClusterNodeName.Should().Be("Replica-Push");
    }

    private sealed class ClusterNodeFixture : IAsyncDisposable
    {
        public required WebApplication App { get; init; }
        public required HttpClient Client { get; init; }
        public required X509Certificate2 ServerCert { get; init; }
        public required string CertSha256 { get; init; }
        public required string BaseUrl { get; init; }
        public required string TempDir { get; init; }
        public required string DataDir { get; init; }
        public required Guid SuperAdminId { get; init; }
        public required string SuperAdminToken { get; init; }
        public required string OperatorToken { get; init; }
        public required string AuditorToken { get; init; }

        public static async Task<ClusterNodeFixture> CreateAsync(string label, bool enableFastWorker = false)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-cluster-{label}-{Guid.NewGuid():N}");
            string dataDir = Path.Combine(tempDir, "data");
            string logsDir = Path.Combine(tempDir, "logs");
            string dbPath = Path.Combine(dataDir, "jinraiftpd.db");
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(logsDir);

            X509Certificate2 serverCert = CreateSelfSignedLocalhostCertificate($"CN={label}");
            string certSha256 = serverCert.GetCertHashString(HashAlgorithmName.SHA256).ToUpperInvariant();

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(serverCert));
            });
            builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.5.4-test", dataDir, DateTimeOffset.UtcNow, null, logsDir));
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite($"Data Source={dbPath}"));
            builder.Services.AddSingleton(new VfsRetentionOptions(InitialStartupDelay: TimeSpan.FromHours(1)));
            builder.Services.AddSingleton(new UpdateCheckOptions(InitialStartupDelay: TimeSpan.FromHours(1)));
            builder.Services.AddSingleton(enableFastWorker
                ? new ClusterSyncOptions(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100))
                : new ClusterSyncOptions(TimeSpan.FromHours(1), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100)));
            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            Guid superId = Guid.CreateVersion7();
            Guid opId = Guid.CreateVersion7();
            Guid audId = Guid.CreateVersion7();

            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;");
                await db.EnsureSqliteSchemaColumnsAsync();

                var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
                string adminName = label.StartsWith("replica", StringComparison.OrdinalIgnoreCase) ? "replica-admin" : "primary-admin";
                db.AdminUsers.Add(new AdminUserEntity { Id = superId, Username = adminName, PasswordHash = hasher.HashPassword("SuperPass!1234"), Role = ManagementRbac.RoleSuperAdmin });
                db.AdminUsers.Add(new AdminUserEntity { Id = opId, Username = "op", PasswordHash = hasher.HashPassword("OpPass!123456"), Role = ManagementRbac.RoleOperator });
                db.AdminUsers.Add(new AdminUserEntity { Id = audId, Username = "aud", PasswordHash = hasher.HashPassword("AudPass!12345"), Role = ManagementRbac.RoleAuditor });
                await db.SaveChangesAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string superToken = sessions.CreateSession(superId, "admin", ManagementRbac.RoleSuperAdmin).Token;
            string opToken = sessions.CreateSession(opId, "op", ManagementRbac.RoleOperator).Token;
            string audToken = sessions.CreateSession(audId, "aud", ManagementRbac.RoleAuditor).Token;

            string baseUrl = app.Urls.First().TrimEnd('/');
            var httpFactory = app.Services.GetRequiredService<ClusterHttpClientFactory>();
            HttpClient client = httpFactory.CreateClient(certSha256, TimeSpan.FromSeconds(15));
            client.BaseAddress = new Uri(baseUrl);

            return new ClusterNodeFixture
            {
                App = app,
                Client = client,
                ServerCert = serverCert,
                CertSha256 = certSha256,
                BaseUrl = baseUrl,
                TempDir = tempDir,
                DataDir = dataDir,
                SuperAdminId = superId,
                SuperAdminToken = superToken,
                OperatorToken = opToken,
                AuditorToken = audToken,
            };
        }

        public async Task<HttpResponseMessage> SendAdminAsync(HttpMethod method, string path, string token, object? body = null)
        {
            using var req = new HttpRequestMessage(method, path);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null)
            {
                req.Content = JsonContent.Create(body);
            }

            return await Client.SendAsync(req);
        }

        public async Task<ClusterNodeConfiguration> UpdateClusterConfigAsync(string role, string nodeName, bool pushEnabled)
        {
            HttpResponseMessage resp = await SendAdminAsync(
                HttpMethod.Put,
                "/api/v1/cluster/config",
                SuperAdminToken,
                new ClusterConfigUpdateRequest(role, nodeName, 300, pushEnabled, new ClusterSyncScope()));
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            return (await resp.Content.ReadFromJsonAsync<ClusterNodeConfiguration>(JsonOpts))!;
        }

        public async Task<ClusterPeerCreateResponse> CreatePeerAsync(ClusterPeerCreateRequest req)
        {
            HttpResponseMessage resp = await SendAdminAsync(HttpMethod.Post, "/api/v1/cluster/peers", SuperAdminToken, req);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
            return (await resp.Content.ReadFromJsonAsync<ClusterPeerCreateResponse>(JsonOpts))!;
        }

        public async Task<HttpResponseMessage> SendRawSignedHeartbeatAsync(
            string senderNodeId,
            string sharedSecret,
            long timestampUnix,
            string nonceHex)
        {
            const string path = "/api/cluster/v1/heartbeat";
            string bodyHash = ClusterCryptoHelper.ComputeBodySha256Hex([]);
            string sig = ClusterCryptoHelper.ComputeRequestSignature(sharedSecret, "POST", path, timestampUnix, nonceHex, bodyHash);

            using var req = new HttpRequestMessage(HttpMethod.Post, path);
            req.Headers.TryAddWithoutValidation(ClusterCryptoHelper.NodeIdHeaderName, senderNodeId);
            req.Headers.TryAddWithoutValidation(ClusterCryptoHelper.TimestampHeaderName, timestampUnix.ToString());
            req.Headers.TryAddWithoutValidation(ClusterCryptoHelper.NonceHeaderName, nonceHex);
            req.Headers.TryAddWithoutValidation(ClusterCryptoHelper.SignatureHeaderName, sig);
            return await Client.SendAsync(req);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
            ServerCert.Dispose();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(TempDir))
            {
                try { Directory.Delete(TempDir, recursive: true); } catch { }
            }
        }

        private static X509Certificate2 CreateSelfSignedLocalhostCertificate(string subject)
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var req = new CertificateRequest(subject, ecdsa, HashAlgorithmName.SHA256);
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            san.AddDnsName("localhost");
            req.CertificateExtensions.Add(san.Build());

            using X509Certificate2 generated = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
            byte[] pfxBytes = generated.Export(X509ContentType.Pfx, "test-pfx");
            return X509CertificateLoader.LoadPkcs12(pfxBytes, "test-pfx", X509KeyStorageFlags.Exportable);
        }
    }
}

