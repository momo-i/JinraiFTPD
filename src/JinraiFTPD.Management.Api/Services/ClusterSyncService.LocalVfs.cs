// ============================================================================
// ファイル名 : ClusterSyncService.LocalVfs.cs
// 機能概要   : レプリカ側ローカル VFS パス欠損検知・安全なサブフォルダ自動作成・自ノード管理証明書 SHA-256 解決
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-30
// ============================================================================

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Storage.Local;

namespace JinraiFTPD.Management.Api.Services;

public sealed partial class ClusterSyncService
{
    private readonly record struct ManagementCertificateSummary(
        string Sha256,
        string? Subject,
        DateTimeOffset? NotAfterUtc,
        bool IsSelfSigned);

    /// <summary>
    /// [RevalidateAndAuditLocalVfsPathsAsync] ローカル VFS マウントの実効パスを再検査し、欠損があれば監査・警告通知を記録します。
    /// </summary>
    public async Task<IReadOnlyList<ClusterMissingVfsPathInfo>> RevalidateAndAuditLocalVfsPathsAsync(
        ClusterNodeConfiguration cfg,
        bool allowAutoCreate,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!string.Equals(cfg.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
        {
            return [];
        }

        IReadOnlyList<ClusterMissingVfsPathInfo> missing = await InspectLocalVfsMountsAsync(cfg, allowAutoCreate, ct);
        if (missing.Count == 0)
        {
            return missing;
        }

        string sample = missing[0].ResolvedPhysicalPath;
        string summary = $"存在しないローカル VFS パスが {missing.Count} 件あります。代表パス: {sample}";

        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var audit = scope.ServiceProvider.GetService<IAuditLogService>();
            if (audit is not null)
            {
                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        "System",
                        actorId,
                        sourceIp,
                        "CLUSTER_VFS_PATH_MISSING",
                        $"cluster:{cfg.ClusterNodeId}",
                        "Warning",
                        JsonSerializer.Serialize(new
                        {
                            count = missing.Count,
                            paths = missing.Take(20).ToArray(),
                        })),
                    CancellationToken.None);
            }
        }
        catch
        {
            // 監査失敗で本体処理を中断しない
        }

        try
        {
            notificationService?.Publish(new NotificationEvent(
                NotificationEventType.StorageOrTempFileWarning,
                NotificationSeverity.Warning,
                "レプリカ VFS パス欠損警告",
                $"{summary} レプリカ用 VFS 物理パス置換マップを確認してください。",
                timeProvider.GetUtcNow(),
                cfg.ClusterNodeName,
                CooldownKey: $"cluster-vfs-missing:{cfg.ClusterNodeId}"));
        }
        catch
        {
            // 通知失敗を伝播させない
        }

        PublishObservability("CLUSTER_VFS_PATH_MISSING", "Warning", summary, cfg.ClusterNodeId, "Warning", 0);
        return missing;
    }

    /// <summary>
    /// [InspectLocalVfsMountsAsync] 有効なローカル VFS マウントの実効パス存在を確認し、許可時のみ安全なサブフォルダを自動作成します。
    /// </summary>
    internal async Task<IReadOnlyList<ClusterMissingVfsPathInfo>> InspectLocalVfsMountsAsync(
        ClusterNodeConfiguration cfg,
        bool allowAutoCreate,
        CancellationToken ct = default)
    {
        if (!string.Equals(cfg.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
        {
            return [];
        }

        List<MountEntity> mounts;
        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            mounts = await db.Mounts
                .AsNoTracking()
                .Where(m => m.IsEnabled)
                .OrderBy(m => m.VirtualPath)
                .ToListAsync(ct);
        }

        IReadOnlyList<ClusterLocalPathMapping> mappings = cfg.EffectiveLocalPathMappings;
        var missing = new List<ClusterMissingVfsPathInfo>();

        foreach (MountEntity mount in mounts)
        {
            string providerType = string.IsNullOrWhiteSpace(mount.ProviderType)
                ? LocalStorageProviderFactory.LocalProviderType
                : mount.ProviderType.Trim();
            if (!string.Equals(providerType, LocalStorageProviderFactory.LocalProviderType, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string[] rawPaths = (mount.ProviderConfigEnc ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            foreach (string rawPath in rawPaths)
            {
                string resolvedPath = LocalVfsPathMapper.MapPath(rawPath, mappings, out ClusterLocalPathMapping? matched);
                SmbVirtualDriveResolutionResult? vRes = virtualDriveResolver?.ResolvePath(resolvedPath);
                if (vRes is { IsVirtualDrivePath: true })
                {
                    if (!vRes.Succeeded)
                    {
                        missing.Add(new ClusterMissingVfsPathInfo(
                            mount.VirtualPath,
                            rawPath,
                            resolvedPath,
                            vRes.ErrorMessage ?? "仮想ドライブパスを解決できませんでした。"));
                        continue;
                    }

                    resolvedPath = vRes.ResolvedPath;
                }

                if (Directory.Exists(resolvedPath))
                {
                    continue;
                }

                bool rootExists = CheckBaseRootExists(resolvedPath, matched);
                if (allowAutoCreate
                    && rootExists
                    && !LocalVfsPathMapper.IsDangerousSystemOrRootPath(resolvedPath))
                {
                    try
                    {
                        Directory.CreateDirectory(resolvedPath);
                        if (Directory.Exists(resolvedPath))
                        {
                            logger.LogInformation(
                                "レプリカ VFS マウント '{VirtualPath}' の未作成サブフォルダを自動作成しました: {ResolvedPath}",
                                mount.VirtualPath,
                                resolvedPath);
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(
                            ex,
                            "レプリカ VFS サブフォルダ自動作成に失敗しました: {ResolvedPath}",
                            resolvedPath);
                    }
                }

                string reason = !rootExists
                    ? "ドライブまたはベースフォルダが存在しません。"
                    : "フォルダが見つかりません。";

                missing.Add(new ClusterMissingVfsPathInfo(
                    mount.VirtualPath,
                    rawPath,
                    resolvedPath,
                    reason));
            }
        }

        return missing;
    }

    private static bool CheckBaseRootExists(string resolvedPath, ClusterLocalPathMapping? matchedMapping)
    {
        try
        {
            if (matchedMapping is not null && !string.IsNullOrWhiteSpace(matchedMapping.TargetPrefix))
            {
                return Directory.Exists(matchedMapping.TargetPrefix);
            }

            string? rootDir = LocalVfsPathMapper.GetRootDirectory(resolvedPath);
            return !string.IsNullOrWhiteSpace(rootDir) && Directory.Exists(rootDir);
        }
        catch
        {
            return false;
        }
    }

    private ManagementCertificateSummary ResolveManagementCertificateSummary()
    {
        try
        {
            X509Certificate2? cert = managementCertificateHolder?.GetCertificate();
            bool disposeCert = false;
            if (cert is null)
            {
                string dataDir = !string.IsNullOrWhiteSpace(runtimeInfo?.DataDirectory)
                    ? runtimeInfo.DataDirectory
                    : Path.Combine(AppContext.BaseDirectory, "data");
                string pfxPath = Path.Combine(dataDir, "management-https.pfx");
                if (File.Exists(pfxPath))
                {
                    cert = X509CertificateLoader.LoadPkcs12FromFile(pfxPath, password: null);
                    disposeCert = true;
                }
            }

            if (cert is null)
            {
                return new ManagementCertificateSummary(string.Empty, null, null, false);
            }

            try
            {
                string sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256).ToUpperInvariant();
                bool isSelfSigned = !string.IsNullOrWhiteSpace(cert.Subject)
                                    && string.Equals(cert.Subject.Trim(), cert.Issuer.Trim(), StringComparison.OrdinalIgnoreCase);
                return new ManagementCertificateSummary(
                    sha256,
                    cert.Subject,
                    cert.NotAfter.ToUniversalTime(),
                    isSelfSigned);
            }
            finally
            {
                if (disposeCert)
                {
                    cert.Dispose();
                }
            }
        }
        catch
        {
            return new ManagementCertificateSummary(string.Empty, null, null, false);
        }
    }
}
