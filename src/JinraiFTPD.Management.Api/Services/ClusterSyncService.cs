// ============================================================================
// ファイル名 : ClusterSyncService.cs
// 機能概要   : ピア CRUD・暗号化スナップショット生成/検証/適用・署名付き Heartbeat / Push 通知 / Pull 同期サービス
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2027-01-02
// ============================================================================

using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ClusterSyncService] Primary ↔ Replica 間の暗号化設定同期・分散通知・ピア管理・履歴記録を統括します。
/// </summary>
public sealed partial class ClusterSyncService(
    IServiceScopeFactory scopeFactory,
    ClusterConfigService configService,
    CertificateSecretProtector secretProtector,
    ClusterHttpClientFactory httpClientFactory,
    TimeProvider timeProvider,
    ILogger<ClusterSyncService> logger,
    INotificationService? notificationService = null,
    IEnumerable<IObservabilityEventSink>? observabilitySinks = null,
    ManagementHostRuntimeInfo? runtimeInfo = null,
    ManagementCertificateHolder? managementCertificateHolder = null,
    ISmbVirtualDrivePathResolver? virtualDriveResolver = null) : IDisposable
{
    public const string EnvelopeTypeHeartbeat = "heartbeat";
    public const string EnvelopeTypeNotify = "notify";
    public const string EnvelopeTypeSnapshot = "snapshot";

    private const int MaxSyncLogsRetained = 1000;
    private const int MaxErrorMessageLength = 512;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly IObservabilityEventSink[] _observabilitySinks =
        observabilitySinks?.Where(static s => s is not null).ToArray() ?? [];
    private readonly SemaphoreSlim _pullGate = new(1, 1);

    /// <summary>
    /// [GetStatusAsync] 自ノードのクラスタ状態およびピア健全性サマリーを返します。
    /// </summary>
    public async Task<ClusterStatusResponse> GetStatusAsync(CancellationToken ct = default)
    {
        ClusterNodeConfiguration cfg = await configService.GetConfigurationAsync(ct);
        ClusterNodeState state = await configService.GetStateAsync(ct);

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        List<ClusterPeerEntity> peers = await db.ClusterPeers.AsNoTracking().ToListAsync(ct);

        int enabled = peers.Count(p => p.IsEnabled);
        int healthy = peers.Count(p => p.IsEnabled && p.LastStatus == ClusterPeerStatuses.Healthy);
        int error = peers.Count(p => p.IsEnabled && p.LastStatus == ClusterPeerStatuses.Error);

        IReadOnlyList<ClusterMissingVfsPathInfo> missingPaths = string.Equals(cfg.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal)
            ? await InspectLocalVfsMountsAsync(cfg, allowAutoCreate: false, ct)
            : [];
        ManagementCertificateSummary certInfo = ResolveManagementCertificateSummary();

        return new ClusterStatusResponse(
            cfg.ClusterRole,
            cfg.ClusterNodeId,
            cfg.ClusterNodeName,
            cfg.ClusterSyncIntervalSeconds,
            cfg.ClusterPushNotificationsEnabled,
            cfg.EffectiveScope,
            state.SyncRevision,
            state.LastSnapshotHash,
            state.LastSyncedAtUtc,
            peers.Count,
            enabled,
            healthy,
            error,
            LocalPathMappings: cfg.EffectiveLocalPathMappings,
            AutoCreateMissingVfsSubdirectories: cfg.AutoCreateMissingVfsSubdirectories,
            MissingLocalVfsPaths: missingPaths,
            MissingLocalVfsPathCount: missingPaths.Count,
            ManagementCertSha256: certInfo.Sha256,
            ManagementCertSubject: certInfo.Subject,
            ManagementCertNotAfterUtc: certInfo.NotAfterUtc,
            ManagementCertIsSelfSigned: certInfo.IsSelfSigned);
    }

    /// <summary>
    /// [ListPeersAsync] 登録済みピア一覧をシークレット非露出で返します。
    /// </summary>
    public async Task<IReadOnlyList<ClusterPeerDto>> ListPeersAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        List<ClusterPeerEntity> rows = await db.ClusterPeers
            .AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync(ct);
        return rows.Select(ToPeerDto).ToArray();
    }

    /// <summary>
    /// [CreatePeerAsync] 新規ピアノードを検証・登録します。共有シークレットは暗号化保存し、応答でのみ 1 回限り返却します。
    /// </summary>
    public async Task<AdminOperationResult<ClusterPeerCreateResponse>> CreatePeerAsync(
        ClusterPeerCreateRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        string peerNodeId = (req.PeerNodeId ?? string.Empty).Trim();
        string name = (req.Name ?? string.Empty).Trim();
        string role = (req.Role ?? string.Empty).Trim().ToLowerInvariant();

        if (string.IsNullOrEmpty(peerNodeId) || peerNodeId.Length > 128)
        {
            return new AdminOperationResult<ClusterPeerCreateResponse>(
                StatusCodes.Status400BadRequest, null, ["ピアノード ID は 1〜128 文字で入力してください。"]);
        }

        if (string.IsNullOrEmpty(name) || name.Length > 128)
        {
            return new AdminOperationResult<ClusterPeerCreateResponse>(
                StatusCodes.Status400BadRequest, null, ["ピア表示名は 1〜128 文字で入力してください。"]);
        }

        if (!ClusterRoles.IsValidPeerRole(role))
        {
            return new AdminOperationResult<ClusterPeerCreateResponse>(
                StatusCodes.Status400BadRequest, null, ["ピアの役割は primary または replica を指定してください。"]);
        }

        ClusterNodeConfiguration selfConfig = await configService.GetConfigurationAsync(ct);
        if (string.Equals(peerNodeId, selfConfig.ClusterNodeId, StringComparison.OrdinalIgnoreCase))
        {
            return new AdminOperationResult<ClusterPeerCreateResponse>(
                StatusCodes.Status400BadRequest, null, ["自ノード自身をピアとして登録することはできません。"]);
        }

        if (!ClusterCryptoHelper.ValidateHttpsEndpointBaseUrl(req.EndpointBaseUrl, out string normalizedUrl, out string? urlError))
        {
            return new AdminOperationResult<ClusterPeerCreateResponse>(
                StatusCodes.Status400BadRequest, null, [urlError ?? "接続先エンドポイント URL が不正です。"]);
        }

        if (!ClusterCryptoHelper.TryNormalizeCertPinSha256(req.PinnedCertSha256, out string? normalizedPin))
        {
            return new AdminOperationResult<ClusterPeerCreateResponse>(
                StatusCodes.Status400BadRequest, null, ["TLS 証明書 SHA-256 フィンガープリントは 64 桁の 16 進文字列で入力してください。"]);
        }

        string rawSecret;
        if (string.IsNullOrWhiteSpace(req.SharedSecret))
        {
            rawSecret = ClusterCryptoHelper.GenerateSharedSecret();
        }
        else
        {
            rawSecret = req.SharedSecret.Trim();
            if (!ClusterCryptoHelper.IsValidSharedSecret(rawSecret))
            {
                return new AdminOperationResult<ClusterPeerCreateResponse>(
                    StatusCodes.Status400BadRequest, null, ["共有シークレットは 32 バイト以上の長さで入力してください。"]);
            }
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        bool exists = await db.ClusterPeers.AsNoTracking().AnyAsync(p => p.PeerNodeId == peerNodeId, ct);
        if (exists)
        {
            return new AdminOperationResult<ClusterPeerCreateResponse>(
                StatusCodes.Status409Conflict, null, ["同一のピアノード ID がすでに登録済みです。"]);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        var entity = new ClusterPeerEntity
        {
            Id = Guid.CreateVersion7(),
            PeerNodeId = peerNodeId,
            Name = name,
            Role = role,
            EndpointBaseUrl = normalizedUrl,
            PinnedCertSha256 = normalizedPin,
            EncryptedSharedSecret = secretProtector.Protect(rawSecret),
            SecretPrefix = ClusterCryptoHelper.GetSecretPrefix(rawSecret),
            IsEnabled = req.IsEnabled,
            LastStatus = ClusterPeerStatuses.Unknown,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        db.ClusterPeers.Add(entity);
        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "CLUSTER_PEER_ADD",
                    $"cluster-peer:{entity.Id:D}",
                    "Success",
                    JsonSerializer.Serialize(new { entity.PeerNodeId, entity.Name, entity.Role, entity.EndpointBaseUrl, hasPin = normalizedPin is not null })),
                ct);
        }

        return new AdminOperationResult<ClusterPeerCreateResponse>(
            StatusCodes.Status201Created,
            new ClusterPeerCreateResponse(ToPeerDto(entity), rawSecret),
            []);
    }

    /// <summary>
    /// [UpdatePeerAsync] ピア設定を更新します。必要に応じ共有シークレットをローテーションできます。
    /// </summary>
    public async Task<AdminOperationResult<ClusterPeerUpdateResponse>> UpdatePeerAsync(
        Guid id,
        ClusterPeerUpdateRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        string name = (req.Name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 128)
        {
            return new AdminOperationResult<ClusterPeerUpdateResponse>(
                StatusCodes.Status400BadRequest, null, ["ピア表示名は 1〜128 文字で入力してください。"]);
        }

        if (!ClusterCryptoHelper.ValidateHttpsEndpointBaseUrl(req.EndpointBaseUrl, out string normalizedUrl, out string? urlError))
        {
            return new AdminOperationResult<ClusterPeerUpdateResponse>(
                StatusCodes.Status400BadRequest, null, [urlError ?? "接続先エンドポイント URL が不正です。"]);
        }

        if (!ClusterCryptoHelper.TryNormalizeCertPinSha256(req.PinnedCertSha256, out string? normalizedPin))
        {
            return new AdminOperationResult<ClusterPeerUpdateResponse>(
                StatusCodes.Status400BadRequest, null, ["TLS 証明書 SHA-256 フィンガープリントは 64 桁の 16 進文字列で入力してください。"]);
        }

        string? rotatedSecret = null;
        if (!string.IsNullOrWhiteSpace(req.NewSharedSecret))
        {
            string candidate = req.NewSharedSecret.Trim();
            if (!ClusterCryptoHelper.IsValidSharedSecret(candidate))
            {
                return new AdminOperationResult<ClusterPeerUpdateResponse>(
                    StatusCodes.Status400BadRequest, null, ["共有シークレットは 32 バイト以上の長さで入力してください。"]);
            }

            rotatedSecret = candidate;
        }
        else if (req.RotateSharedSecret)
        {
            rotatedSecret = ClusterCryptoHelper.GenerateSharedSecret();
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        ClusterPeerEntity? entity = await db.ClusterPeers.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null)
        {
            return new AdminOperationResult<ClusterPeerUpdateResponse>(
                StatusCodes.Status404NotFound, null, ["指定されたピアが見つかりません。"]);
        }

        entity.Name = name;
        entity.EndpointBaseUrl = normalizedUrl;
        entity.PinnedCertSha256 = normalizedPin;
        entity.IsEnabled = req.IsEnabled;
        if (rotatedSecret is not null)
        {
            entity.EncryptedSharedSecret = secretProtector.Protect(rotatedSecret);
            entity.SecretPrefix = ClusterCryptoHelper.GetSecretPrefix(rotatedSecret);
        }

        entity.UpdatedAtUtc = timeProvider.GetUtcNow();
        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "CLUSTER_PEER_UPDATE",
                    $"cluster-peer:{entity.Id:D}",
                    "Success",
                    JsonSerializer.Serialize(new { entity.PeerNodeId, entity.Name, entity.EndpointBaseUrl, entity.IsEnabled, secretRotated = rotatedSecret is not null })),
                ct);
        }

        return new AdminOperationResult<ClusterPeerUpdateResponse>(
            StatusCodes.Status200OK,
            new ClusterPeerUpdateResponse(ToPeerDto(entity), rotatedSecret),
            []);
    }

    /// <summary>
    /// [DeletePeerAsync] 指定されたピアノードを削除します (過去の同期ログの PeerId は null に保持されます)。
    /// </summary>
    public async Task<AdminOperationResult<bool>> DeletePeerAsync(
        Guid id,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        ClusterPeerEntity? entity = await db.ClusterPeers.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null)
        {
            return new AdminOperationResult<bool>(StatusCodes.Status404NotFound, false, ["指定されたピアが見つかりません。"]);
        }

        string peerNodeId = entity.PeerNodeId;
        db.ClusterPeers.Remove(entity);
        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "CLUSTER_PEER_DELETE",
                    $"cluster-peer:{id:D}",
                    "Success",
                    JsonSerializer.Serialize(new { peerNodeId })),
                ct);
        }

        return new AdminOperationResult<bool>(StatusCodes.Status204NoContent, true, []);
    }

    /// <summary>
    /// [ListSyncLogsAsync] 直近の同期・分散通知・疎通確認履歴を取得します。
    /// </summary>
    public async Task<IReadOnlyList<ClusterSyncLogDto>> ListSyncLogsAsync(int limit = 100, CancellationToken ct = default)
    {
        int safeLimit = Math.Clamp(limit, 1, 200);
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        List<ClusterSyncLogEntity> rows = await db.ClusterSyncLogs
            .AsNoTracking()
            .OrderByDescending(l => l.StartedAtUtc)
            .Take(safeLimit)
            .ToListAsync(ct);

        return rows.Select(static l => new ClusterSyncLogDto(
            l.Id,
            l.PeerId,
            l.PeerNodeId,
            l.PeerName,
            l.Direction,
            l.Trigger,
            l.Revision,
            l.SnapshotHash,
            l.PayloadBytes,
            l.Succeeded,
            l.Message,
            l.StartedAtUtc,
            l.CompletedAtUtc)).ToArray();
    }

    /// <summary>
    /// [QuerySyncLogsPageAsync] 結果フィルタおよびページング指定付きで同期・分散通知・疎通確認履歴を取得します。
    /// </summary>
    /// <param name="page">取得ページ番号（1 始まり、範囲外は有効範囲へクランプ）。</param>
    /// <param name="pageSize">1 ページあたりの表示件数（1〜200 にクランプ、既定 20）。</param>
    /// <param name="result">結果フィルタ（<c>all</c> / <c>success</c> / <c>failure</c>）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ページングメタデータおよび履歴項目を含む <see cref="ClusterSyncLogPageResponse"/>。</returns>
    public async Task<ClusterSyncLogPageResponse> QuerySyncLogsPageAsync(
        int page = 1,
        int pageSize = 20,
        string? result = null,
        CancellationToken ct = default)
    {
        int safePageSize = Math.Clamp(pageSize, 1, 200);
        string normalizedResult = (result ?? string.Empty).Trim().ToLowerInvariant();

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        IQueryable<ClusterSyncLogEntity> query = db.ClusterSyncLogs.AsNoTracking();

        if (normalizedResult == "success")
        {
            query = query.Where(static l => l.Succeeded);
        }
        else if (normalizedResult == "failure")
        {
            query = query.Where(static l => !l.Succeeded);
        }

        int totalCount = await query.CountAsync(ct);
        int totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)safePageSize);
        int effectivePage = totalPages == 0 ? 1 : Math.Clamp(page, 1, totalPages);

        List<ClusterSyncLogEntity> rows = totalCount == 0
            ? []
            : await query
                .OrderByDescending(static l => l.StartedAtUtc)
                .ThenByDescending(static l => l.Id)
                .Skip((effectivePage - 1) * safePageSize)
                .Take(safePageSize)
                .ToListAsync(ct);

        ClusterSyncLogDto[] items = rows.Select(static l => new ClusterSyncLogDto(
            l.Id,
            l.PeerId,
            l.PeerNodeId,
            l.PeerName,
            l.Direction,
            l.Trigger,
            l.Revision,
            l.SnapshotHash,
            l.PayloadBytes,
            l.Succeeded,
            l.Message,
            l.StartedAtUtc,
            l.CompletedAtUtc)).ToArray();

        return new ClusterSyncLogPageResponse(
            Items: items,
            TotalCount: totalCount,
            Page: effectivePage,
            PageSize: safePageSize,
            TotalPages: totalPages,
            HasPreviousPage: totalPages > 0 && effectivePage > 1,
            HasNextPage: totalPages > 0 && effectivePage < totalPages);
    }

    /// <summary>
    /// [BuildHeartbeatResponseEnvelopeAsync] 受信したハートビートに対して暗号化応答エンベロープを生成します。
    /// </summary>
    public async Task<ClusterEncryptedEnvelope> BuildHeartbeatResponseEnvelopeAsync(
        ClusterPeerEntity peer,
        string plainSharedSecret,
        CancellationToken ct)
    {
        ClusterNodeConfiguration cfg = await configService.GetConfigurationAsync(ct);
        ClusterNodeState state = await configService.GetStateAsync(ct);
        DateTimeOffset now = timeProvider.GetUtcNow();

        var payload = new ClusterHeartbeatPayload(
            cfg.ClusterNodeId,
            cfg.ClusterNodeName,
            cfg.ClusterRole,
            ResolveAppVersion(),
            state.SyncRevision,
            state.LastSnapshotHash,
            now,
            SyncScope: string.Equals(cfg.ClusterRole, ClusterRoles.Primary, StringComparison.Ordinal) ? cfg.EffectiveScope : null);

        byte[] plainBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        ClusterEnvelopeCipher cipher = ClusterCryptoHelper.EncryptEnvelope(
            plainSharedSecret,
            EnvelopeTypeHeartbeat,
            cfg.ClusterNodeId,
            state.SyncRevision,
            plainBytes);

        await UpdatePeerHeartbeatAsync(peer.Id, now, ClusterPeerStatuses.Healthy, null, ct);

        return new ClusterEncryptedEnvelope(
            EnvelopeTypeHeartbeat,
            cfg.ClusterNodeId,
            state.SyncRevision,
            state.LastSnapshotHash,
            SchemaVersion: 1,
            GeneratedAtUtc: now,
            IsCompressed: false,
            EncryptedPayload: cipher.EncryptedPayload,
            Nonce: cipher.Nonce,
            Tag: cipher.Tag);
    }

    /// <summary>
    /// [BuildSnapshotResponseAsync] Primary 側で暗号化スナップショットエンベロープを生成して返します。
    /// 変更なし (<c>currentRevision</c> と <c>currentHash</c> が一致) の場合は <c>UpToDate = true</c> を返します。
    /// </summary>
    public async Task<ClusterSnapshotApiResponse> BuildSnapshotResponseAsync(
        ClusterPeerEntity replicaPeer,
        string plainSharedSecret,
        long? currentRevision,
        string? currentHash,
        CancellationToken ct)
    {
        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        ClusterNodeConfiguration cfg = await configService.GetConfigurationAsync(ct);
        ClusterNodeState state = await configService.GetStateAsync(ct);

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var backupSvc = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
        BackupRestoreService.ClusterSnapshotDocument snapshot = await backupSvc.ExportClusterSnapshotAsync(cfg.EffectiveScope, ct);
        byte[] snapshotJson = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOpts);
        string snapshotHash = ClusterCryptoHelper.ComputeBodySha256Hex(snapshotJson);

        long effectiveRevision = state.SyncRevision;
        if (effectiveRevision == 0 || !string.Equals(state.LastSnapshotHash, snapshotHash, StringComparison.OrdinalIgnoreCase))
        {
            if (effectiveRevision == 0)
            {
                effectiveRevision = 1;
            }

            state = await configService.UpdateStateAsync(effectiveRevision, snapshotHash, startedAt, ct);
        }

        if (currentRevision.HasValue
            && currentRevision.Value == state.SyncRevision
            && !string.IsNullOrWhiteSpace(currentHash)
            && string.Equals(currentHash.Trim(), snapshotHash, StringComparison.OrdinalIgnoreCase))
        {
            await RecordSyncLogAsync(
                replicaPeer.Id,
                replicaPeer.PeerNodeId,
                replicaPeer.Name,
                ClusterSyncDirections.ServeSnapshot,
                ClusterSyncTriggers.Scheduled,
                state.SyncRevision,
                snapshotHash,
                0,
                succeeded: true,
                "最新リビジョンのためスナップショット配信を省略しました。",
                startedAt,
                timeProvider.GetUtcNow(),
                CancellationToken.None);

            return new ClusterSnapshotApiResponse(true, state.SyncRevision, snapshotHash, null, SyncScope: cfg.EffectiveScope);
        }

        byte[] compressed = GzipCompress(snapshotJson);
        ClusterEnvelopeCipher cipher = ClusterCryptoHelper.EncryptEnvelope(
            plainSharedSecret,
            EnvelopeTypeSnapshot,
            cfg.ClusterNodeId,
            state.SyncRevision,
            compressed);

        var envelope = new ClusterEncryptedEnvelope(
            EnvelopeTypeSnapshot,
            cfg.ClusterNodeId,
            state.SyncRevision,
            snapshotHash,
            SchemaVersion: 1,
            GeneratedAtUtc: timeProvider.GetUtcNow(),
            IsCompressed: true,
            EncryptedPayload: cipher.EncryptedPayload,
            Nonce: cipher.Nonce,
            Tag: cipher.Tag);

        await UpdatePeerSyncSuccessAsync(replicaPeer.Id, state.SyncRevision, snapshotHash, timeProvider.GetUtcNow(), CancellationToken.None);
        await RecordSyncLogAsync(
            replicaPeer.Id,
            replicaPeer.PeerNodeId,
            replicaPeer.Name,
            ClusterSyncDirections.ServeSnapshot,
            ClusterSyncTriggers.Manual,
            state.SyncRevision,
            snapshotHash,
            compressed.LongLength,
            succeeded: true,
            "暗号化スナップショットを配信しました。",
            startedAt,
            timeProvider.GetUtcNow(),
            CancellationToken.None);

        return new ClusterSnapshotApiResponse(false, state.SyncRevision, snapshotHash, envelope, SyncScope: cfg.EffectiveScope);
    }

    /// <summary>
    /// [SendHeartbeatTestAsync] 指定ピアへ署名付き暗号化 Heartbeat を送信し、疎通・証明書ピン・認証を検証します。
    /// </summary>
    public async Task<AdminOperationResult<ClusterPeerTestResponse>> SendHeartbeatTestAsync(Guid peerId, CancellationToken ct = default)
    {
        ClusterPeerEntity? peer;
        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            peer = await db.ClusterPeers.AsNoTracking().FirstOrDefaultAsync(p => p.Id == peerId, ct);
        }

        if (peer is null)
        {
            return new AdminOperationResult<ClusterPeerTestResponse>(
                StatusCodes.Status404NotFound, null, ["指定されたピアが見つかりません。"]);
        }

        ClusterNodeConfiguration selfCfg = await configService.GetConfigurationAsync(ct);
        ClusterNodeState selfState = await configService.GetStateAsync(ct);
        string plainSecret = secretProtector.Unprotect(peer.EncryptedSharedSecret);
        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        var sw = Stopwatch.StartNew();

        ClusterTlsValidationDiagnostic? tlsDiag = null;
        try
        {
            var reqPayload = new ClusterHeartbeatPayload(
                selfCfg.ClusterNodeId,
                selfCfg.ClusterNodeName,
                selfCfg.ClusterRole,
                ResolveAppVersion(),
                selfState.SyncRevision,
                selfState.LastSnapshotHash,
                startedAt);
            byte[] plainBytes = JsonSerializer.SerializeToUtf8Bytes(reqPayload, JsonOpts);
            ClusterEnvelopeCipher cipher = ClusterCryptoHelper.EncryptEnvelope(
                plainSecret,
                EnvelopeTypeHeartbeat,
                selfCfg.ClusterNodeId,
                selfState.SyncRevision,
                plainBytes);
            var reqEnv = new ClusterEncryptedEnvelope(
                EnvelopeTypeHeartbeat,
                selfCfg.ClusterNodeId,
                selfState.SyncRevision,
                selfState.LastSnapshotHash,
                1,
                startedAt,
                false,
                cipher.EncryptedPayload,
                cipher.Nonce,
                cipher.Tag);

            byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(reqEnv, JsonOpts);
            using HttpClient client = httpClientFactory.CreateClient(peer.PinnedCertSha256, ClusterHttpClientFactory.HeartbeatTimeout, out tlsDiag);
            using HttpRequestMessage req = BuildSignedRequest(
                HttpMethod.Post,
                peer.EndpointBaseUrl,
                "/api/cluster/v1/heartbeat",
                selfCfg.ClusterNodeId,
                plainSecret,
                bodyBytes);

            using HttpResponseMessage resp = await client.SendAsync(req, ct);
            sw.Stop();
            if (!resp.IsSuccessStatusCode)
            {
                string errMsg = $"疎通確認に失敗しました。HTTP ステータス: {(int)resp.StatusCode}";
                await UpdatePeerErrorAsync(peer.Id, errMsg, CancellationToken.None);
                await RecordSyncLogAsync(peer.Id, peer.PeerNodeId, peer.Name, ClusterSyncDirections.Heartbeat, ClusterSyncTriggers.Manual, 0, null, bodyBytes.LongLength, false, errMsg, startedAt, timeProvider.GetUtcNow(), CancellationToken.None);
                return new AdminOperationResult<ClusterPeerTestResponse>(
                    StatusCodes.Status200OK,
                    new ClusterPeerTestResponse(false, errMsg, LatencyMs: sw.ElapsedMilliseconds),
                    []);
            }

            ClusterEncryptedEnvelope? respEnv = await resp.Content.ReadFromJsonAsync<ClusterEncryptedEnvelope>(JsonOpts, ct);
            if (respEnv is null || !string.Equals(respEnv.EnvelopeType, EnvelopeTypeHeartbeat, StringComparison.Ordinal))
            {
                const string errMsg = "ピアからの応答エンベロープ形式が不正です。";
                await UpdatePeerErrorAsync(peer.Id, errMsg, CancellationToken.None);
                return new AdminOperationResult<ClusterPeerTestResponse>(
                    StatusCodes.Status200OK,
                    new ClusterPeerTestResponse(false, errMsg, LatencyMs: sw.ElapsedMilliseconds),
                    []);
            }

            byte[] decrypted = ClusterCryptoHelper.DecryptEnvelope(
                plainSecret,
                respEnv.EnvelopeType,
                respEnv.SenderNodeId,
                respEnv.Revision,
                respEnv.EncryptedPayload,
                respEnv.Nonce,
                respEnv.Tag);
            ClusterHeartbeatPayload? remote = JsonSerializer.Deserialize<ClusterHeartbeatPayload>(decrypted, JsonOpts);
            if (string.Equals(selfCfg.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal)
                && string.Equals(remote?.Role, ClusterRoles.Primary, StringComparison.OrdinalIgnoreCase)
                && remote?.SyncScope is not null)
            {
                await configService.ApplySyncedScopeFromPrimaryAsync(remote.SyncScope, CancellationToken.None);
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            await UpdatePeerHeartbeatAsync(peer.Id, now, ClusterPeerStatuses.Healthy, null, CancellationToken.None);
            await RecordSyncLogAsync(peer.Id, peer.PeerNodeId, peer.Name, ClusterSyncDirections.Heartbeat, ClusterSyncTriggers.Manual, remote?.Revision ?? 0, remote?.SnapshotHash, bodyBytes.LongLength, true, "ピアとの疎通確認に成功しました。", startedAt, now, CancellationToken.None);

            return new AdminOperationResult<ClusterPeerTestResponse>(
                StatusCodes.Status200OK,
                new ClusterPeerTestResponse(
                    true,
                    "ピアとの疎通確認に成功しました。",
                    remote?.NodeId,
                    remote?.NodeName,
                    remote?.Role,
                    remote?.Version,
                    remote?.Revision,
                    sw.ElapsedMilliseconds,
                    remote?.SyncScope),
                []);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            string detail = ClusterHttpClientFactory.FormatTransportException(ex, peer.PinnedCertSha256, tlsDiag);
            string errMsg = Truncate($"疎通確認に失敗しました: {detail}", MaxErrorMessageLength);
            await UpdatePeerErrorAsync(peer.Id, errMsg, CancellationToken.None);
            await RecordSyncLogAsync(peer.Id, peer.PeerNodeId, peer.Name, ClusterSyncDirections.Heartbeat, ClusterSyncTriggers.Manual, 0, null, 0, false, errMsg, startedAt, timeProvider.GetUtcNow(), CancellationToken.None);
            return new AdminOperationResult<ClusterPeerTestResponse>(
                StatusCodes.Status200OK,
                new ClusterPeerTestResponse(false, errMsg, LatencyMs: sw.ElapsedMilliseconds),
                []);
        }
    }

    /// <summary>
    /// [PushNotifyAllReplicasAsync] Primary から有効な全 Replica へ並列・障害隔離付きで暗号化分散通知を送信します。
    /// </summary>
    public async Task<ClusterSyncTriggerResponse> PushNotifyAllReplicasAsync(
        string eventType,
        string reason,
        string trigger,
        long revision,
        string? snapshotHash,
        CancellationToken ct = default)
    {
        ClusterNodeConfiguration selfCfg = await configService.GetConfigurationAsync(ct);
        List<ClusterPeerEntity> replicas;
        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            replicas = await db.ClusterPeers
                .AsNoTracking()
                .Where(p => p.IsEnabled && p.Role == ClusterRoles.Replica)
                .ToListAsync(ct);
        }

        if (replicas.Count == 0)
        {
            return new ClusterSyncTriggerResponse(
                true,
                "push_notify",
                "no_replicas",
                "有効な Replica ピアが登録されていないため通知をスキップしました。",
                revision,
                snapshotHash,
                0,
                0,
                0);
        }

        int succeeded = 0;
        int failed = 0;
        await Task.WhenAll(replicas.Select(async replica =>
        {
            bool ok = await SendPushNotifyToSingleReplicaAsync(selfCfg, replica, eventType, reason, trigger, revision, snapshotHash, ct);
            if (ok)
            {
                Interlocked.Increment(ref succeeded);
            }
            else
            {
                Interlocked.Increment(ref failed);
            }
        }));

        bool overallOk = failed == 0;
        string msg = overallOk
            ? $"有効な Replica {succeeded} 件へ暗号化分散通知を送信しました。"
            : $"暗号化分散通知の一部が失敗しました。成功は {succeeded} 件、失敗は {failed} 件です。";

        return new ClusterSyncTriggerResponse(
            overallOk,
            "push_notify",
            overallOk ? "notified" : "partial_failure",
            msg,
            revision,
            snapshotHash,
            replicas.Count,
            succeeded,
            failed);
    }

    /// <summary>
    /// [PullFromPrimaryAsync] Replica が登録済み Primary から暗号化スナップショットを取得・検証・適用します。
    /// </summary>
    public async Task<ClusterSyncTriggerResponse> PullFromPrimaryAsync(
        string trigger,
        string actorId = "system",
        string sourceIp = "cluster",
        CancellationToken ct = default)
    {
        if (!await _pullGate.WaitAsync(0, ct))
        {
            ClusterNodeState busyState = await configService.GetStateAsync(ct);
            return new ClusterSyncTriggerResponse(true, "pull_sync", "busy", "別の同期処理が進行中です。", busyState.SyncRevision, busyState.LastSnapshotHash);
        }

        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        ClusterPeerEntity? primaryPeer = null;
        ClusterTlsValidationDiagnostic? tlsDiag = null;
        try
        {
            ClusterNodeConfiguration selfCfg = await configService.GetConfigurationAsync(ct);
            if (!string.Equals(selfCfg.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
            {
                return new ClusterSyncTriggerResponse(false, "pull_sync", "invalid_role", "Replica 役割のノードのみ Pull 同期を実行できます。", 0, null);
            }

            await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                primaryPeer = await db.ClusterPeers
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.IsEnabled && p.Role == ClusterRoles.Primary, ct);
            }

            if (primaryPeer is null)
            {
                return new ClusterSyncTriggerResponse(false, "pull_sync", "no_primary", "有効な Primary ピアが登録されていません。", 0, null);
            }

            ClusterNodeState state = await configService.GetStateAsync(ct);
            string plainSecret = secretProtector.Unprotect(primaryPeer.EncryptedSharedSecret);
            string pathAndQuery = $"/api/cluster/v1/snapshot?currentRevision={state.SyncRevision}&currentHash={Uri.EscapeDataString(state.LastSnapshotHash ?? string.Empty)}";

            using HttpClient client = httpClientFactory.CreateClient(primaryPeer.PinnedCertSha256, ClusterHttpClientFactory.SnapshotTimeout, out tlsDiag);
            using HttpRequestMessage req = BuildSignedRequest(
                HttpMethod.Get,
                primaryPeer.EndpointBaseUrl,
                pathAndQuery,
                selfCfg.ClusterNodeId,
                plainSecret,
                []);

            using HttpResponseMessage resp = await client.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.NotModified)
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                await UpdatePeerHeartbeatAsync(primaryPeer.Id, now, ClusterPeerStatuses.Healthy, null, CancellationToken.None);
                await RecordSyncLogAsync(primaryPeer.Id, primaryPeer.PeerNodeId, primaryPeer.Name, ClusterSyncDirections.PullSync, trigger, state.SyncRevision, state.LastSnapshotHash, 0, true, "最新状態のため同期をスキップしました。", startedAt, now, CancellationToken.None);
                return new ClusterSyncTriggerResponse(true, "pull_sync", "up_to_date", "すでに最新リビジョンと同期済みです。", state.SyncRevision, state.LastSnapshotHash, 1, 1, 0);
            }

            if (!resp.IsSuccessStatusCode)
            {
                string errMsg = $"スナップショット取得に失敗しました。HTTP ステータス: {(int)resp.StatusCode}";
                await HandlePullFailureAsync(selfCfg, primaryPeer, trigger, errMsg, actorId, sourceIp, startedAt, ct);
                return new ClusterSyncTriggerResponse(false, "pull_sync", "error", errMsg, state.SyncRevision, state.LastSnapshotHash, 1, 0, 1);
            }

            ClusterSnapshotApiResponse? apiResp = await resp.Content.ReadFromJsonAsync<ClusterSnapshotApiResponse>(JsonOpts, ct);
            if (apiResp is null)
            {
                const string errMsg = "スナップショット応答が空または不正な形式です。";
                await HandlePullFailureAsync(selfCfg, primaryPeer, trigger, errMsg, actorId, sourceIp, startedAt, ct);
                return new ClusterSyncTriggerResponse(false, "pull_sync", "error", errMsg, state.SyncRevision, state.LastSnapshotHash, 1, 0, 1);
            }

            if (apiResp.SyncScope is not null)
            {
                await configService.ApplySyncedScopeFromPrimaryAsync(apiResp.SyncScope, CancellationToken.None);
            }

            if (apiResp.UpToDate)
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                await UpdatePeerHeartbeatAsync(primaryPeer.Id, now, ClusterPeerStatuses.Healthy, null, CancellationToken.None);
                await RecordSyncLogAsync(primaryPeer.Id, primaryPeer.PeerNodeId, primaryPeer.Name, ClusterSyncDirections.PullSync, trigger, apiResp.Revision, apiResp.SnapshotHash, 0, true, "最新状態のため同期をスキップしました。", startedAt, now, CancellationToken.None);
                return new ClusterSyncTriggerResponse(true, "pull_sync", "up_to_date", "すでに最新リビジョンと同期済みです。", apiResp.Revision, apiResp.SnapshotHash, 1, 1, 0);
            }

            ClusterEncryptedEnvelope? env = apiResp.Envelope;
            if (env is null || !string.Equals(env.EnvelopeType, EnvelopeTypeSnapshot, StringComparison.Ordinal))
            {
                const string errMsg = "スナップショット暗号化エンベロープが欠落しているか不正です。";
                await HandlePullFailureAsync(selfCfg, primaryPeer, trigger, errMsg, actorId, sourceIp, startedAt, ct);
                return new ClusterSyncTriggerResponse(false, "pull_sync", "error", errMsg, state.SyncRevision, state.LastSnapshotHash, 1, 0, 1);
            }

            byte[] decryptedBytes = ClusterCryptoHelper.DecryptEnvelope(
                plainSecret,
                env.EnvelopeType,
                env.SenderNodeId,
                env.Revision,
                env.EncryptedPayload,
                env.Nonce,
                env.Tag);

            byte[] jsonBytes = env.IsCompressed ? GzipDecompress(decryptedBytes) : decryptedBytes;
            string actualHash = ClusterCryptoHelper.ComputeBodySha256Hex(jsonBytes);
            if (string.IsNullOrWhiteSpace(env.SnapshotHash)
                || !string.Equals(actualHash, env.SnapshotHash, StringComparison.OrdinalIgnoreCase))
            {
                const string errMsg = "スナップショットの SHA-256 整合性検証に失敗しました。";
                await HandlePullFailureAsync(selfCfg, primaryPeer, trigger, errMsg, actorId, sourceIp, startedAt, ct);
                return new ClusterSyncTriggerResponse(false, "pull_sync", "error", errMsg, state.SyncRevision, state.LastSnapshotHash, 1, 0, 1);
            }

            if (env.Revision == state.SyncRevision
                && string.Equals(actualHash, state.LastSnapshotHash, StringComparison.OrdinalIgnoreCase))
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                await UpdatePeerHeartbeatAsync(primaryPeer.Id, now, ClusterPeerStatuses.Healthy, null, CancellationToken.None);
                await RecordSyncLogAsync(primaryPeer.Id, primaryPeer.PeerNodeId, primaryPeer.Name, ClusterSyncDirections.PullSync, trigger, env.Revision, actualHash, decryptedBytes.LongLength, true, "最新状態のため適用をスキップしました。", startedAt, now, CancellationToken.None);
                return new ClusterSyncTriggerResponse(true, "pull_sync", "up_to_date", "すでに最新リビジョンと同期済みです。", env.Revision, actualHash, 1, 1, 0);
            }

            BackupRestoreService.ClusterSnapshotDocument? snapshot =
                JsonSerializer.Deserialize<BackupRestoreService.ClusterSnapshotDocument>(jsonBytes, JsonOpts);
            if (snapshot is null)
            {
                const string errMsg = "復号済みスナップショットの解析に失敗しました。";
                await HandlePullFailureAsync(selfCfg, primaryPeer, trigger, errMsg, actorId, sourceIp, startedAt, ct);
                return new ClusterSyncTriggerResponse(false, "pull_sync", "error", errMsg, state.SyncRevision, state.LastSnapshotHash, 1, 0, 1);
            }

            ClusterSyncScope effectiveScope = snapshot.SyncScope ?? apiResp.SyncScope ?? selfCfg.EffectiveScope;
            await using (AsyncServiceScope applyScope = scopeFactory.CreateAsyncScope())
            {
                var backupSvc = applyScope.ServiceProvider.GetRequiredService<BackupRestoreService>();
                var audit = applyScope.ServiceProvider.GetService<IAuditLogService>();

                await backupSvc.ApplyClusterSnapshotAsync(snapshot, effectiveScope, actorId, sourceIp, ct);
                if (audit is not null)
                {
                    await audit.RecordAsync(
                        new AuditLogEntryInput(
                            "System",
                            actorId,
                            sourceIp,
                            "CLUSTER_SYNC_APPLIED",
                            $"cluster:{primaryPeer.PeerNodeId}",
                            "Success",
                            JsonSerializer.Serialize(new { revision = env.Revision, snapshotHash = actualHash, trigger, payloadBytes = decryptedBytes.LongLength })),
                        CancellationToken.None);
                }
            }

            await configService.ApplySyncedScopeFromPrimaryAsync(effectiveScope, CancellationToken.None);
            ClusterNodeConfiguration latestSelfCfg = await configService.GetConfigurationAsync(CancellationToken.None);
            IReadOnlyList<ClusterMissingVfsPathInfo> missingPaths = await RevalidateAndAuditLocalVfsPathsAsync(
                latestSelfCfg,
                allowAutoCreate: latestSelfCfg.AutoCreateMissingVfsSubdirectories,
                actorId,
                sourceIp,
                CancellationToken.None);

            string missingSuffix = missingPaths.Count > 0
                ? $" 警告: 存在しないローカル VFS パスが {missingPaths.Count} 件あります。代表パス: {missingPaths[0].ResolvedPhysicalPath}"
                : string.Empty;

            DateTimeOffset completedAt = timeProvider.GetUtcNow();
            await configService.UpdateStateAsync(env.Revision, actualHash, completedAt, CancellationToken.None);
            await UpdatePeerSyncSuccessAsync(primaryPeer.Id, env.Revision, actualHash, completedAt, CancellationToken.None);
            await RecordSyncLogAsync(primaryPeer.Id, primaryPeer.PeerNodeId, primaryPeer.Name, ClusterSyncDirections.PullSync, trigger, env.Revision, actualHash, decryptedBytes.LongLength, true, $"リビジョン {env.Revision} を同期適用しました。{missingSuffix}", startedAt, completedAt, CancellationToken.None);
            PublishObservability("CLUSTER_SYNC_APPLIED", missingPaths.Count > 0 ? "Warning" : "Info", $"クラスタ同期を適用しました: Revision={env.Revision}, Primary={primaryPeer.Name}{missingSuffix}", primaryPeer.PeerNodeId, "Success", decryptedBytes.LongLength);

            return new ClusterSyncTriggerResponse(true, "pull_sync", "applied", $"リビジョン {env.Revision} の設定同期を適用しました。{missingSuffix}", env.Revision, actualHash, 1, 1, 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string detail = ClusterHttpClientFactory.FormatTransportException(ex, primaryPeer?.PinnedCertSha256, tlsDiag);
            string errMsg = Truncate($"同期適用に失敗しました: {detail}", MaxErrorMessageLength);
            logger.LogWarning(ex, "クラスタ Pull 同期に失敗しました。");
            if (primaryPeer is not null)
            {
                ClusterNodeConfiguration selfCfg = await configService.GetConfigurationAsync(CancellationToken.None);
                await HandlePullFailureAsync(selfCfg, primaryPeer, trigger, errMsg, actorId, sourceIp, startedAt, CancellationToken.None);
            }

            return new ClusterSyncTriggerResponse(false, "pull_sync", "error", errMsg, 0, null, 1, 0, 1);
        }
        finally
        {
            _pullGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _pullGate.Dispose();

    private async Task<bool> SendPushNotifyToSingleReplicaAsync(
        ClusterNodeConfiguration selfCfg,
        ClusterPeerEntity replica,
        string eventType,
        string reason,
        string trigger,
        long revision,
        string? snapshotHash,
        CancellationToken ct)
    {
        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        ClusterTlsValidationDiagnostic? tlsDiag = null;
        try
        {
            string plainSecret = secretProtector.Unprotect(replica.EncryptedSharedSecret);
            var payload = new ClusterNotifyPayload(eventType, revision, snapshotHash, Truncate(reason, 128), startedAt);
            byte[] plainBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
            ClusterEnvelopeCipher cipher = ClusterCryptoHelper.EncryptEnvelope(plainSecret, EnvelopeTypeNotify, selfCfg.ClusterNodeId, revision, plainBytes);
            var env = new ClusterEncryptedEnvelope(EnvelopeTypeNotify, selfCfg.ClusterNodeId, revision, snapshotHash, 1, startedAt, false, cipher.EncryptedPayload, cipher.Nonce, cipher.Tag);
            byte[] bodyBytes = JsonSerializer.SerializeToUtf8Bytes(env, JsonOpts);

            using HttpClient client = httpClientFactory.CreateClient(replica.PinnedCertSha256, ClusterHttpClientFactory.NotifyTimeout, out tlsDiag);
            using HttpRequestMessage req = BuildSignedRequest(HttpMethod.Post, replica.EndpointBaseUrl, "/api/cluster/v1/notify", selfCfg.ClusterNodeId, plainSecret, bodyBytes);

            using HttpResponseMessage resp = await client.SendAsync(req, ct);
            DateTimeOffset completedAt = timeProvider.GetUtcNow();
            if (resp.IsSuccessStatusCode)
            {
                await UpdatePeerHeartbeatAsync(replica.Id, completedAt, ClusterPeerStatuses.Healthy, null, CancellationToken.None);
                await RecordSyncLogAsync(replica.Id, replica.PeerNodeId, replica.Name, ClusterSyncDirections.PushNotify, trigger, revision, snapshotHash, bodyBytes.LongLength, true, "暗号化分散通知を送信しました。", startedAt, completedAt, CancellationToken.None);
                return true;
            }

            string errMsg = $"暗号化分散通知に失敗しました。HTTP ステータス: {(int)resp.StatusCode}";
            await UpdatePeerErrorAsync(replica.Id, errMsg, CancellationToken.None);
            await RecordSyncLogAsync(replica.Id, replica.PeerNodeId, replica.Name, ClusterSyncDirections.PushNotify, trigger, revision, snapshotHash, bodyBytes.LongLength, false, errMsg, startedAt, completedAt, CancellationToken.None);
            PublishClusterSyncFailedNotification(selfCfg, replica.Name, errMsg);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string detail = ClusterHttpClientFactory.FormatTransportException(ex, replica.PinnedCertSha256, tlsDiag);
            string errMsg = Truncate($"暗号化分散通知に失敗しました: {detail}", MaxErrorMessageLength);
            await UpdatePeerErrorAsync(replica.Id, errMsg, CancellationToken.None);
            await RecordSyncLogAsync(replica.Id, replica.PeerNodeId, replica.Name, ClusterSyncDirections.PushNotify, trigger, revision, snapshotHash, 0, false, errMsg, startedAt, timeProvider.GetUtcNow(), CancellationToken.None);
            PublishClusterSyncFailedNotification(selfCfg, replica.Name, errMsg);
            return false;
        }
    }

    private async Task HandlePullFailureAsync(
        ClusterNodeConfiguration selfCfg,
        ClusterPeerEntity primaryPeer,
        string trigger,
        string errMsg,
        string actorId,
        string sourceIp,
        DateTimeOffset startedAt,
        CancellationToken ct)
    {
        DateTimeOffset completedAt = timeProvider.GetUtcNow();
        await UpdatePeerErrorAsync(primaryPeer.Id, errMsg, CancellationToken.None);
        await RecordSyncLogAsync(primaryPeer.Id, primaryPeer.PeerNodeId, primaryPeer.Name, ClusterSyncDirections.PullSync, trigger, 0, null, 0, false, errMsg, startedAt, completedAt, CancellationToken.None);
        PublishObservability("CLUSTER_SYNC_FAILED", "Warning", $"クラスタ同期に失敗しました: Primary={primaryPeer.Name}, Reason={errMsg}", primaryPeer.PeerNodeId, "Failure", 0);
        PublishClusterSyncFailedNotification(selfCfg, primaryPeer.Name, errMsg);

        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var audit = scope.ServiceProvider.GetService<IAuditLogService>();
            if (audit is not null)
            {
                await audit.RecordAsync(
                    new AuditLogEntryInput("System", actorId, sourceIp, "CLUSTER_SYNC_FAILED", $"cluster:{primaryPeer.PeerNodeId}", "Failure", JsonSerializer.Serialize(new { trigger, error = errMsg })),
                    CancellationToken.None);
            }
        }
        catch
        {
            // 監査失敗でエラー経路を中断しない
        }
    }

    private void PublishClusterSyncFailedNotification(ClusterNodeConfiguration selfCfg, string peerName, string errorMessage)
    {
        try
        {
            notificationService?.Publish(new NotificationEvent(
                NotificationEventType.ClusterSyncFailed,
                NotificationSeverity.Error,
                "クラスタ同期エラー",
                $"ピア「{peerName}」との設定同期または分散通知に失敗しました。詳細: {errorMessage}",
                timeProvider.GetUtcNow(),
                selfCfg.ClusterNodeName,
                CooldownKey: $"cluster-sync-failed:{peerName}"));
        }
        catch
        {
            // 通知失敗を伝播させない
        }
    }

    private void PublishObservability(string eventType, string severity, string message, string targetResource, string outcome, long bytes)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        var obsEvent = new ObservabilityEvent(
            Category: "System",
            EventType: eventType,
            Severity: severity,
            Message: message,
            TimestampUtc: now,
            TargetResource: targetResource,
            Outcome: outcome,
            BytesTransferred: bytes);
        foreach (IObservabilityEventSink sink in _observabilitySinks)
        {
            try
            {
                sink.Publish(obsEvent);
            }
            catch
            {
                // シンク障害を業務処理へ伝播させない
            }
        }
    }

    private async Task UpdatePeerHeartbeatAsync(Guid peerId, DateTimeOffset timestampUtc, string status, string? error, CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.ClusterPeers
                .Where(p => p.Id == peerId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.LastHeartbeatAtUtc, timestampUtc)
                    .SetProperty(p => p.LastStatus, status)
                    .SetProperty(p => p.LastErrorMessage, error)
                    .SetProperty(p => p.UpdatedAtUtc, timestampUtc), ct);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "ピア状態更新に失敗しました (PeerId={PeerId})。", peerId);
        }
    }

    private async Task UpdatePeerSyncSuccessAsync(Guid peerId, long revision, string snapshotHash, DateTimeOffset timestampUtc, CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.ClusterPeers
                .Where(p => p.Id == peerId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.LastSyncRevision, revision)
                    .SetProperty(p => p.LastSnapshotHash, snapshotHash)
                    .SetProperty(p => p.LastSyncedAtUtc, timestampUtc)
                    .SetProperty(p => p.LastHeartbeatAtUtc, timestampUtc)
                    .SetProperty(p => p.LastStatus, ClusterPeerStatuses.Healthy)
                    .SetProperty(p => p.LastErrorMessage, (string?)null)
                    .SetProperty(p => p.UpdatedAtUtc, timestampUtc), ct);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "ピア同期完了状態更新に失敗しました (PeerId={PeerId})。", peerId);
        }
    }

    private async Task UpdatePeerErrorAsync(Guid peerId, string errorMessage, CancellationToken ct)
    {
        try
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            string truncated = Truncate(errorMessage, MaxErrorMessageLength);
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.ClusterPeers
                .Where(p => p.Id == peerId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.LastStatus, ClusterPeerStatuses.Error)
                    .SetProperty(p => p.LastErrorMessage, truncated)
                    .SetProperty(p => p.UpdatedAtUtc, now), ct);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "ピアエラー状態更新に失敗しました (PeerId={PeerId})。", peerId);
        }
    }

    private async Task RecordSyncLogAsync(
        Guid? peerId,
        string peerNodeId,
        string peerName,
        string direction,
        string trigger,
        long revision,
        string? snapshotHash,
        long payloadBytes,
        bool succeeded,
        string message,
        DateTimeOffset startedAtUtc,
        DateTimeOffset completedAtUtc,
        CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            db.ClusterSyncLogs.Add(new ClusterSyncLogEntity
            {
                Id = Guid.CreateVersion7(),
                PeerId = peerId,
                PeerNodeId = Truncate(peerNodeId, 128),
                PeerName = Truncate(peerName, 128),
                Direction = Truncate(direction, 32),
                Trigger = Truncate(trigger, 32),
                Revision = revision,
                SnapshotHash = snapshotHash,
                PayloadBytes = Math.Max(0, payloadBytes),
                Succeeded = succeeded,
                Message = Truncate(message, MaxErrorMessageLength),
                StartedAtUtc = startedAtUtc,
                CompletedAtUtc = completedAtUtc,
            });
            await db.SaveChangesAsync(ct);

            List<ClusterSyncLogEntity> stale = await db.ClusterSyncLogs
                .OrderByDescending(l => l.StartedAtUtc)
                .Skip(MaxSyncLogsRetained)
                .ToListAsync(ct);
            if (stale.Count > 0)
            {
                db.ClusterSyncLogs.RemoveRange(stale);
                await db.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "クラスタ同期ログ記録に失敗しました。");
        }
    }

    private HttpRequestMessage BuildSignedRequest(
        HttpMethod method,
        string baseUrl,
        string pathAndQuery,
        string senderNodeId,
        string plainSharedSecret,
        byte[] bodyBytes)
    {
        long timestamp = timeProvider.GetUtcNow().ToUnixTimeSeconds();
        string nonceHex = ClusterCryptoHelper.GenerateNonceHex();
        string bodyHash = ClusterCryptoHelper.ComputeBodySha256Hex(bodyBytes);
        string signature = ClusterCryptoHelper.ComputeRequestSignature(
            plainSharedSecret,
            method.Method,
            pathAndQuery,
            timestamp,
            nonceHex,
            bodyHash);

        var req = new HttpRequestMessage(method, baseUrl.TrimEnd('/') + pathAndQuery);
        req.Headers.TryAddWithoutValidation(ClusterCryptoHelper.NodeIdHeaderName, senderNodeId);
        req.Headers.TryAddWithoutValidation(ClusterCryptoHelper.TimestampHeaderName, timestamp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        req.Headers.TryAddWithoutValidation(ClusterCryptoHelper.NonceHeaderName, nonceHex);
        req.Headers.TryAddWithoutValidation(ClusterCryptoHelper.SignatureHeaderName, signature);

        if (bodyBytes.Length > 0)
        {
            var content = new ByteArrayContent(bodyBytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            req.Content = content;
        }

        return req;
    }

    private string ResolveAppVersion() =>
        !string.IsNullOrWhiteSpace(runtimeInfo?.HostVersion)
            ? runtimeInfo.HostVersion
            : SystemInfoService.ResolveAssemblyVersion(Assembly.GetEntryAssembly() ?? typeof(ClusterSyncService).Assembly);

    private static byte[] GzipCompress(byte[] rawBytes)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            gz.Write(rawBytes, 0, rawBytes.Length);
        }

        return ms.ToArray();
    }

    private static byte[] GzipDecompress(byte[] compressedBytes)
    {
        using var input = new MemoryStream(compressedBytes);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gz.CopyTo(output);
        return output.ToArray();
    }

    private static ClusterPeerDto ToPeerDto(ClusterPeerEntity p) => new(
        p.Id,
        p.PeerNodeId,
        p.Name,
        p.Role,
        p.EndpointBaseUrl,
        p.PinnedCertSha256,
        p.SecretPrefix,
        p.IsEnabled,
        p.LastSyncRevision,
        p.LastSnapshotHash,
        p.LastSyncedAtUtc,
        p.LastHeartbeatAtUtc,
        p.LastStatus,
        p.LastErrorMessage,
        p.CreatedAtUtc,
        p.UpdatedAtUtc);

    private static string Truncate(string? value, int maxLen)
    {
        string text = value ?? string.Empty;
        return text.Length <= maxLen ? text : text[..maxLen];
    }
}

