// ============================================================================
// ファイル名 : BackupRestoreService.ClusterSnapshot.cs
// 機能概要   : クラスタノード間同期用スナップショットの抽出 (ノード固有項目除外)・トランザクション適用・ランタイム再反映
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-29
// ============================================================================

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

public sealed partial class BackupRestoreService
{
    /// <summary>[ClusterSnapshotDocument] ノード間同期用の暗号化前 JSON スナップショットドキュメントです (クラスタ設定・ピア・管理者は常に除外されます)。</summary>
    internal sealed record ClusterSnapshotDocument(
        int SchemaVersion,
        DateTimeOffset GeneratedAtUtc,
        ClusterServerSettingsRecord? ServerSettings = null,
        ClusterUsersAndGroupsRecord? UsersAndGroups = null,
        IReadOnlyList<ClusterShareLinkRecord>? ShareLinks = null,
        ClusterVfsAndAclRecord? VfsAndAcl = null,
        ClusterTlsCertificatesRecord? TlsCertificates = null,
        IReadOnlyList<ClusterIpBlockRecord>? IpBlocks = null,
        ClusterSyncScope? SyncScope = null);

    internal sealed record ClusterServerSettingsRecord(
        string ValueJson,
        long Generation,
        string? HolidayCalendarJson = null,
        string? SmbSharesJson = null);

    internal sealed record ClusterUsersAndGroupsRecord(
        IReadOnlyList<ClusterFtpUserRecord> Users,
        IReadOnlyList<ClusterFtpGroupRecord> Groups,
        IReadOnlyList<ClusterFtpUserGroupRecord> UserGroups,
        IReadOnlyList<ClusterFtpUserSshKeyRecord> SshKeys);

    internal sealed record ClusterFtpUserRecord(
        Guid Id,
        string Username,
        string PasswordHash,
        bool IsEnabled,
        string HomeVirtualPath,
        int MaxConcurrentSessions,
        int MaxConcurrentTransfers,
        long BandwidthLimitBps,
        string UserLevel,
        DateTimeOffset? ExpiresAt,
        int UploadSpeedLimitKbps,
        int DownloadSpeedLimitKbps,
        bool IgnoreIpCheck,
        bool IgnoreMaxUsersLimit,
        string AllowedIpPatterns,
        string Memo,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        int MaxConcurrentConnections,
        string IpAccessRulesJson,
        string AccessScheduleJson);

    internal sealed record ClusterFtpGroupRecord(
        Guid Id,
        string Name,
        string? Description,
        bool IsEnabled,
        int MaxConcurrentConnections,
        string IpAccessRulesJson,
        string AccessScheduleJson);

    internal sealed record ClusterFtpUserGroupRecord(
        Guid UserId,
        Guid GroupId,
        DateTimeOffset AssignedAt);

    internal sealed record ClusterFtpUserSshKeyRecord(
        Guid Id,
        Guid FtpUserId,
        string Label,
        string Algorithm,
        string PublicKeyOpenSsh,
        string PublicKeyBlobBase64,
        string FingerprintSha256,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset? LastUsedAtUtc);

    internal sealed record ClusterShareLinkRecord(
        Guid Id,
        string TokenHashSha256,
        string TokenPrefix,
        string ShareType,
        Guid OwnerFtpUserId,
        string VirtualPath,
        string VirtualPathsJson,
        bool BundleAsZip,
        string DisplayName,
        string? PasswordHash,
        DateTimeOffset ExpiresAtUtc,
        int MaxUses,
        int UsedCount,
        long MaxUploadSizeBytes,
        bool AllowOverwrite,
        bool IsRevoked,
        DateTimeOffset? RevokedAtUtc,
        Guid? CreatedByAdminId,
        string CreatedByAdminUsername,
        string Note,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset? LastAccessedAtUtc);

    internal sealed record ClusterVfsAndAclRecord(
        IReadOnlyList<ClusterMountRecord> Mounts,
        IReadOnlyList<ClusterAclRecord> Acls,
        IReadOnlyList<ClusterQuotaRecord> Quotas);

    internal sealed record ClusterMountRecord(
        Guid Id,
        string VirtualPath,
        string ProviderType,
        string ProviderConfigEnc,
        bool IsReadOnly,
        bool IsEnabled,
        Guid? OwnerUserId,
        Guid? OwnerGroupId,
        int OwnerPermissionsMask,
        int GroupPermissionsMask,
        int OtherPermissionsMask,
        long DiskQuotaKb,
        int DownloadSpeedLimitKbps,
        int UploadSpeedLimitKbps,
        bool EnforceReadOnCwdAndList,
        DateTimeOffset CreatedAt);

    internal sealed record ClusterAclRecord(
        Guid Id,
        string VirtualPathPrefix,
        string PrincipalType,
        Guid PrincipalId,
        string Effect,
        int PermissionsMask,
        bool InheritToChildren);

    internal sealed record ClusterQuotaRecord(
        Guid Id,
        string PrincipalType,
        Guid PrincipalId,
        Guid? MountId,
        long MaxBytes,
        long UsedBytesCached,
        long ReservedBytes,
        DateTimeOffset UpdatedAt);

    internal sealed record ClusterTlsCertificatesRecord(
        IReadOnlyList<ClusterCertificateRecord> Certificates,
        string? ActiveCertificatesJson,
        IReadOnlyList<ClusterSshHostKeyRecord> SshHostKeys);

    internal sealed record ClusterCertificateRecord(
        Guid Id,
        string Name,
        string Usage,
        string CertPem,
        string PrivateKeyPlain,
        DateTimeOffset NotAfter,
        bool IsActive,
        string SourceType,
        string? AcmeProvider,
        string? AcmeDirectoryUrl,
        string? AcmeAccountEmail,
        string? AcmeAccountKeyPemPlain,
        string? AcmeAccountUrl,
        string? AcmeEabKid,
        string? AcmeEabHmacKeyPlain,
        string DomainsJson,
        string? ChallengeType,
        string? ChallengeConfigJson,
        string? PendingOrderJson,
        bool AutoRenewEnabled,
        int RenewBeforeDays,
        string Status,
        DateTimeOffset? RevokedAtUtc,
        string? RevokeReason,
        string Issuer,
        string Subject,
        DateTimeOffset? NotBeforeUtc,
        string Thumbprint,
        bool IsActiveForFtps,
        bool IsActiveForManagement,
        DateTimeOffset? CreatedAtUtc,
        DateTimeOffset? UpdatedAtUtc,
        bool AutoReloadEnabled = false,
        string? SourceCertFilePath = null,
        string? SourceKeyFilePath = null,
        DateTimeOffset? LastAutoReloadCheckAt = null,
        string? LastAutoReloadError = null);

    internal sealed record ClusterSshHostKeyRecord(
        Guid Id,
        string Algorithm,
        string PublicKeyOpenSsh,
        string FingerprintSha256,
        string PrivateKeyPemPlain,
        bool IsActive,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset UpdatedAtUtc);

    internal sealed record ClusterIpBlockRecord(
        Guid Id,
        string IpAddress,
        string BlockType,
        string Source,
        string Reason,
        int FailureCount,
        DateTimeOffset BlockedAtUtc,
        DateTimeOffset? ExpiresAtUtc,
        string? CreatedBy);

    /// <summary>
    /// [ExportClusterSnapshotAsync] 指定された <see cref="ClusterSyncScope"/> のデータをノード固有情報・管理者・クラスタ設定を除外して抽出します。
    /// </summary>
    internal async Task<ClusterSnapshotDocument> ExportClusterSnapshotAsync(
        ClusterSyncScope scope,
        CancellationToken ct = default)
    {
        ClusterServerSettingsRecord? serverSettings = null;
        if (scope.SyncServerSettings)
        {
            SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ServerSettingsKey, ct);
            SettingEntity? holidaySetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == HolidayCalendarSettingKeys.Config, ct);
            SettingEntity? smbSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SmbShareSettingKeys.Config, ct);
            string? holidayJson = holidaySetting is not null && !string.IsNullOrWhiteSpace(holidaySetting.Value)
                ? holidaySetting.Value
                : null;
            string? smbSharesJson = smbSetting is not null && !string.IsNullOrWhiteSpace(smbSetting.Value)
                ? UnprotectSmbSharesForBackup(smbSetting.Value)
                : null;
            if ((setting is not null && !string.IsNullOrWhiteSpace(setting.Value)) || holidayJson is not null || smbSharesJson is not null)
            {
                string unprotected = setting is not null && !string.IsNullOrWhiteSpace(setting.Value)
                    ? UnprotectSettingsSecretsForBackup(setting.Value)
                    : "{}";
                serverSettings = new ClusterServerSettingsRecord(
                    StripNodeSpecificSettings(unprotected),
                    setting?.Generation ?? 1,
                    holidayJson,
                    smbSharesJson);
            }
        }

        ClusterUsersAndGroupsRecord? usersAndGroups = null;
        if (scope.SyncUsersAndGroups)
        {
            List<FtpUserEntity> users = await db.FtpUsers.AsNoTracking().OrderBy(u => u.Username).ToListAsync(ct);
            List<FtpGroupEntity> groups = await db.FtpGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync(ct);
            List<FtpUserGroupEntity> userGroups = await db.FtpUserGroups.AsNoTracking().ToListAsync(ct);
            List<FtpUserSshKeyEntity> sshKeys = await db.FtpUserSshKeys.AsNoTracking().OrderBy(k => k.CreatedAtUtc).ToListAsync(ct);

            usersAndGroups = new ClusterUsersAndGroupsRecord(
                Users: users.Select(u => new ClusterFtpUserRecord(
                    u.Id, u.Username, u.PasswordHash, u.IsEnabled, u.HomeVirtualPath,
                    u.MaxConcurrentSessions, u.MaxConcurrentTransfers, u.BandwidthLimitBps,
                    u.UserLevel, u.ExpiresAt, u.UploadSpeedLimitKbps, u.DownloadSpeedLimitKbps,
                    u.IgnoreIpCheck, u.IgnoreMaxUsersLimit, u.AllowedIpPatterns, u.Memo,
                    u.CreatedAt, u.UpdatedAt, u.MaxConcurrentConnections,
                    u.IpAccessRulesJson ?? string.Empty, u.AccessScheduleJson ?? string.Empty)).ToArray(),
                Groups: groups.Select(g => new ClusterFtpGroupRecord(
                    g.Id, g.Name, g.Description, g.IsEnabled,
                    g.MaxConcurrentConnections, g.IpAccessRulesJson ?? string.Empty, g.AccessScheduleJson ?? string.Empty)).ToArray(),
                UserGroups: userGroups.Select(ug => new ClusterFtpUserGroupRecord(ug.UserId, ug.GroupId, ug.AssignedAt)).ToArray(),
                SshKeys: sshKeys.Select(k => new ClusterFtpUserSshKeyRecord(
                    k.Id, k.FtpUserId, k.Label, k.Algorithm, k.PublicKeyOpenSsh,
                    k.PublicKeyBlobBase64, k.FingerprintSha256, k.CreatedAtUtc, k.LastUsedAtUtc)).ToArray());
        }

        IReadOnlyList<ClusterShareLinkRecord>? shareLinks = null;
        if (scope.SyncShareLinks)
        {
            List<ShareLinkEntity> links = await db.ShareLinks.AsNoTracking().OrderBy(s => s.CreatedAtUtc).ToListAsync(ct);
            shareLinks = links.Select(s => new ClusterShareLinkRecord(
                s.Id, s.TokenHashSha256, s.TokenPrefix, s.ShareType, s.OwnerFtpUserId,
                s.VirtualPath, s.VirtualPathsJson ?? string.Empty, s.BundleAsZip, s.DisplayName,
                s.PasswordHash, s.ExpiresAtUtc, s.MaxUses, s.UsedCount, s.MaxUploadSizeBytes,
                s.AllowOverwrite, s.IsRevoked, s.RevokedAtUtc, s.CreatedByAdminId,
                s.CreatedByAdminUsername ?? string.Empty, s.Note ?? string.Empty,
                s.CreatedAtUtc, s.LastAccessedAtUtc)).ToArray();
        }

        ClusterVfsAndAclRecord? vfsAndAcl = null;
        if (scope.SyncVfsAndAcl)
        {
            List<MountEntity> mounts = await db.Mounts.AsNoTracking().OrderBy(m => m.VirtualPath).ToListAsync(ct);
            List<AclEntryEntity> acls = await db.AclEntries.AsNoTracking().OrderBy(a => a.VirtualPathPrefix).ToListAsync(ct);
            List<QuotaEntity> quotas = await db.Quotas.AsNoTracking().ToListAsync(ct);

            vfsAndAcl = new ClusterVfsAndAclRecord(
                Mounts: mounts.Select(m => new ClusterMountRecord(
                    m.Id, m.VirtualPath, m.ProviderType, m.ProviderConfigEnc, m.IsReadOnly, m.IsEnabled,
                    m.OwnerUserId, m.OwnerGroupId, m.OwnerPermissionsMask, m.GroupPermissionsMask,
                    m.OtherPermissionsMask, m.DiskQuotaKb, m.DownloadSpeedLimitKbps, m.UploadSpeedLimitKbps,
                    m.EnforceReadOnCwdAndList, m.CreatedAt)).ToArray(),
                Acls: acls.Select(a => new ClusterAclRecord(
                    a.Id, a.VirtualPathPrefix, a.PrincipalType, a.PrincipalId, a.Effect, a.PermissionsMask, a.InheritToChildren)).ToArray(),
                Quotas: quotas.Select(q => new ClusterQuotaRecord(
                    q.Id, q.PrincipalType, q.PrincipalId, q.MountId, q.MaxBytes, q.UsedBytesCached, q.ReservedBytes, q.UpdatedAt)).ToArray());
        }

        ClusterTlsCertificatesRecord? tlsCerts = null;
        if (scope.SyncCertificatesAndHostKeys)
        {
            List<CertificateEntity> certs = await db.Certificates.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
            SettingEntity? activeCertSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ActiveCertificatesKey, ct);
            List<SshHostKeyEntity> hostKeys = await db.SshHostKeys.AsNoTracking().OrderBy(k => k.CreatedAtUtc).ToListAsync(ct);

            tlsCerts = new ClusterTlsCertificatesRecord(
                Certificates: certs.Select(c => new ClusterCertificateRecord(
                    c.Id, c.Name, c.Usage, c.CertPem, SafeUnprotect(c.PrivateKeyEnc), c.NotAfter, c.IsActive,
                    c.SourceType, c.AcmeProvider, c.AcmeDirectoryUrl, c.AcmeAccountEmail, SafeUnprotect(c.AcmeAccountKeyPem),
                    c.AcmeAccountUrl, c.AcmeEabKid, SafeUnprotect(c.AcmeEabHmacKey), c.DomainsJson,
                    c.ChallengeType, c.ChallengeConfigJson, c.PendingOrderJson, c.AutoRenewEnabled, c.RenewBeforeDays,
                    c.Status, c.RevokedAtUtc, c.RevokeReason, c.Issuer, c.Subject, c.NotBeforeUtc, c.Thumbprint,
                    c.IsActiveForFtps, c.IsActiveForManagement, c.CreatedAtUtc, c.UpdatedAtUtc,
                    c.AutoReloadEnabled, c.SourceCertFilePath, c.SourceKeyFilePath, c.LastAutoReloadCheckAt, c.LastAutoReloadError)).ToArray(),
                ActiveCertificatesJson: activeCertSetting?.Value,
                SshHostKeys: hostKeys.Select(k => new ClusterSshHostKeyRecord(
                    k.Id, k.Algorithm, k.PublicKeyOpenSsh, k.FingerprintSha256,
                    SafeUnprotect(k.EncryptedPrivateKeyPem), k.IsActive, k.CreatedAtUtc, k.UpdatedAtUtc)).ToArray());
        }

        IReadOnlyList<ClusterIpBlockRecord>? ipBlocks = null;
        if (scope.SyncIpBlocks)
        {
            List<IpBlockEntity> blocks = await db.IpBlocks.AsNoTracking().OrderBy(b => b.IpAddress).ToListAsync(ct);
            ipBlocks = blocks.Select(b => new ClusterIpBlockRecord(
                b.Id, b.IpAddress, b.BlockType, b.Source, b.Reason,
                b.FailureCount, b.BlockedAtUtc, b.ExpiresAtUtc, b.CreatedBy)).ToArray();
        }

        return new ClusterSnapshotDocument(
            SchemaVersion: 1,
            GeneratedAtUtc: DateTimeOffset.UnixEpoch,
            ServerSettings: serverSettings,
            UsersAndGroups: usersAndGroups,
            ShareLinks: shareLinks,
            VfsAndAcl: vfsAndAcl,
            TlsCertificates: tlsCerts,
            IpBlocks: ipBlocks,
            SyncScope: scope);
    }

    /// <summary>
    /// [ApplyClusterSnapshotAsync] 復号・ハッシュ検証済みスナップショットをトランザクション内で選択適用します。
    /// 自ノードの <c>cluster.config</c>・<c>cluster_peers</c>・ノード固有設定・管理者 <c>SuperAdmin</c> は常に保護・維持されます。
    /// </summary>
    internal async Task ApplyClusterSnapshotAsync(
        ClusterSnapshotDocument snapshot,
        ClusterSyncScope scope,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        bool applySettings = scope.SyncServerSettings && snapshot.ServerSettings is not null;
        bool applyUsers = scope.SyncUsersAndGroups && snapshot.UsersAndGroups is not null;
        bool applyShareLinks = scope.SyncShareLinks && snapshot.ShareLinks is not null;
        bool applyVfs = scope.SyncVfsAndAcl && snapshot.VfsAndAcl is not null;
        bool applyTls = scope.SyncCertificatesAndHostKeys && snapshot.TlsCertificates is not null;
        bool applyIpBlocks = scope.SyncIpBlocks && snapshot.IpBlocks is not null;

        string? prevSettingsJson = null;
        if (applySettings)
        {
            prevSettingsJson = await db.Settings
                .AsNoTracking()
                .Where(s => s.Key == ServerSettingsKey)
                .Select(s => s.Value)
                .FirstOrDefaultAsync(ct);
        }

        await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.ChangeTracker.Clear();

            if (applySettings && snapshot.ServerSettings is not null)
            {
                string mergedJson = MergeIncomingSettingsPreservingLocalNodeFields(prevSettingsJson, snapshot.ServerSettings.ValueJson);
                string reprotectedJson = ReprotectSettingsSecretsForRestore(mergedJson);
                SettingEntity? existing = await db.Settings.FirstOrDefaultAsync(s => s.Key == ServerSettingsKey, ct);
                if (existing is null)
                {
                    db.Settings.Add(new SettingEntity
                    {
                        Key = ServerSettingsKey,
                        Value = reprotectedJson,
                        Generation = Math.Max(1, snapshot.ServerSettings.Generation),
                        RequiresRestart = false,
                    });
                }
                else
                {
                    existing.Value = reprotectedJson;
                    existing.Generation = Math.Max(existing.Generation + 1, snapshot.ServerSettings.Generation);
                }

                if (snapshot.ServerSettings.HolidayCalendarJson is not null)
                {
                    SettingEntity? existingHoliday = await db.Settings.FirstOrDefaultAsync(s => s.Key == HolidayCalendarSettingKeys.Config, ct);
                    if (existingHoliday is null)
                    {
                        db.Settings.Add(new SettingEntity
                        {
                            Key = HolidayCalendarSettingKeys.Config,
                            Value = snapshot.ServerSettings.HolidayCalendarJson,
                            Generation = 1,
                            RequiresRestart = false,
                        });
                    }
                    else
                    {
                        existingHoliday.Value = snapshot.ServerSettings.HolidayCalendarJson;
                        existingHoliday.Generation++;
                    }
                }

                if (snapshot.ServerSettings.SmbSharesJson is not null)
                {
                    string reprotectedSmbJson = ReprotectSmbSharesForRestore(snapshot.ServerSettings.SmbSharesJson);
                    SettingEntity? existingSmb = await db.Settings.FirstOrDefaultAsync(s => s.Key == SmbShareSettingKeys.Config, ct);
                    if (existingSmb is null)
                    {
                        db.Settings.Add(new SettingEntity
                        {
                            Key = SmbShareSettingKeys.Config,
                            Value = reprotectedSmbJson,
                            Generation = 1,
                            RequiresRestart = false,
                        });
                    }
                    else
                    {
                        existingSmb.Value = reprotectedSmbJson;
                        existingSmb.Generation++;
                    }
                }
            }

            if (applyUsers && snapshot.UsersAndGroups is not null)
            {
                List<ShareLinkEntity> preservedShareLinks = [];
                if (!applyShareLinks)
                {
                    preservedShareLinks = await db.ShareLinks.AsNoTracking().ToListAsync(ct);
                }

                await db.ShareLinkAccessLogs.ExecuteDeleteAsync(ct);
                await db.ShareLinks.ExecuteDeleteAsync(ct);
                await db.AccountExpiryNotifications.ExecuteDeleteAsync(ct);
                await db.FtpUserSshKeys.ExecuteDeleteAsync(ct);
                await db.FtpUserGroups.ExecuteDeleteAsync(ct);
                await db.FtpUsers.ExecuteDeleteAsync(ct);
                await db.FtpGroups.ExecuteDeleteAsync(ct);

                foreach (ClusterFtpGroupRecord g in snapshot.UsersAndGroups.Groups)
                {
                    db.FtpGroups.Add(new FtpGroupEntity
                    {
                        Id = g.Id,
                        Name = g.Name,
                        Description = g.Description,
                        IsEnabled = g.IsEnabled,
                        MaxConcurrentConnections = g.MaxConcurrentConnections,
                        IpAccessRulesJson = g.IpAccessRulesJson ?? string.Empty,
                        AccessScheduleJson = g.AccessScheduleJson ?? string.Empty,
                    });
                }

                foreach (ClusterFtpUserRecord u in snapshot.UsersAndGroups.Users)
                {
                    db.FtpUsers.Add(new FtpUserEntity
                    {
                        Id = u.Id,
                        Username = u.Username,
                        PasswordHash = u.PasswordHash,
                        IsEnabled = u.IsEnabled,
                        HomeVirtualPath = u.HomeVirtualPath,
                        MaxConcurrentSessions = u.MaxConcurrentSessions,
                        MaxConcurrentTransfers = u.MaxConcurrentTransfers,
                        BandwidthLimitBps = u.BandwidthLimitBps,
                        UserLevel = u.UserLevel,
                        ExpiresAt = u.ExpiresAt,
                        UploadSpeedLimitKbps = u.UploadSpeedLimitKbps,
                        DownloadSpeedLimitKbps = u.DownloadSpeedLimitKbps,
                        IgnoreIpCheck = u.IgnoreIpCheck,
                        IgnoreMaxUsersLimit = u.IgnoreMaxUsersLimit,
                        AllowedIpPatterns = u.AllowedIpPatterns,
                        Memo = u.Memo,
                        CreatedAt = u.CreatedAt,
                        UpdatedAt = u.UpdatedAt,
                        MaxConcurrentConnections = u.MaxConcurrentConnections,
                        IpAccessRulesJson = u.IpAccessRulesJson ?? string.Empty,
                        AccessScheduleJson = u.AccessScheduleJson ?? string.Empty,
                    });
                }

                var validUserIds = snapshot.UsersAndGroups.Users.Select(u => u.Id).ToHashSet();
                var validGroupIds = snapshot.UsersAndGroups.Groups.Select(g => g.Id).ToHashSet();
                foreach (ClusterFtpUserGroupRecord ug in snapshot.UsersAndGroups.UserGroups)
                {
                    if (validUserIds.Contains(ug.UserId) && validGroupIds.Contains(ug.GroupId))
                    {
                        db.FtpUserGroups.Add(new FtpUserGroupEntity
                        {
                            UserId = ug.UserId,
                            GroupId = ug.GroupId,
                            AssignedAt = ug.AssignedAt,
                        });
                    }
                }

                foreach (ClusterFtpUserSshKeyRecord sk in snapshot.UsersAndGroups.SshKeys)
                {
                    if (validUserIds.Contains(sk.FtpUserId))
                    {
                        db.FtpUserSshKeys.Add(new FtpUserSshKeyEntity
                        {
                            Id = sk.Id,
                            FtpUserId = sk.FtpUserId,
                            Label = sk.Label,
                            Algorithm = sk.Algorithm,
                            PublicKeyOpenSsh = sk.PublicKeyOpenSsh,
                            PublicKeyBlobBase64 = sk.PublicKeyBlobBase64,
                            FingerprintSha256 = sk.FingerprintSha256,
                            CreatedAtUtc = sk.CreatedAtUtc,
                            LastUsedAtUtc = sk.LastUsedAtUtc,
                        });
                    }
                }

                if (!applyShareLinks && preservedShareLinks.Count > 0)
                {
                    foreach (ShareLinkEntity existingLink in preservedShareLinks)
                    {
                        if (validUserIds.Contains(existingLink.OwnerFtpUserId))
                        {
                            db.ShareLinks.Add(existingLink);
                        }
                    }
                }
            }

            if (applyShareLinks && snapshot.ShareLinks is not null)
            {
                if (!applyUsers)
                {
                    await db.ShareLinkAccessLogs.ExecuteDeleteAsync(ct);
                    await db.ShareLinks.ExecuteDeleteAsync(ct);
                }

                HashSet<Guid> validOwnerIds = applyUsers && snapshot.UsersAndGroups is not null
                    ? snapshot.UsersAndGroups.Users.Select(u => u.Id).ToHashSet()
                    : (await db.FtpUsers.AsNoTracking().Select(u => u.Id).ToListAsync(ct)).ToHashSet();

                foreach (ClusterShareLinkRecord sl in snapshot.ShareLinks)
                {
                    if (validOwnerIds.Contains(sl.OwnerFtpUserId))
                    {
                        db.ShareLinks.Add(new ShareLinkEntity
                        {
                            Id = sl.Id,
                            TokenHashSha256 = sl.TokenHashSha256,
                            TokenPrefix = sl.TokenPrefix,
                            ShareType = sl.ShareType,
                            OwnerFtpUserId = sl.OwnerFtpUserId,
                            VirtualPath = sl.VirtualPath,
                            VirtualPathsJson = sl.VirtualPathsJson ?? string.Empty,
                            BundleAsZip = sl.BundleAsZip,
                            DisplayName = sl.DisplayName,
                            PasswordHash = sl.PasswordHash,
                            ExpiresAtUtc = sl.ExpiresAtUtc,
                            MaxUses = sl.MaxUses,
                            UsedCount = sl.UsedCount,
                            MaxUploadSizeBytes = sl.MaxUploadSizeBytes,
                            AllowOverwrite = sl.AllowOverwrite,
                            IsRevoked = sl.IsRevoked,
                            RevokedAtUtc = sl.RevokedAtUtc,
                            CreatedByAdminId = sl.CreatedByAdminId,
                            CreatedByAdminUsername = sl.CreatedByAdminUsername ?? string.Empty,
                            Note = sl.Note ?? string.Empty,
                            CreatedAtUtc = sl.CreatedAtUtc,
                            LastAccessedAtUtc = sl.LastAccessedAtUtc,
                        });
                    }
                }
            }

            if (applyVfs && snapshot.VfsAndAcl is not null)
            {
                await db.Quotas.ExecuteDeleteAsync(ct);
                await db.AclEntries.ExecuteDeleteAsync(ct);
                await db.Mounts.ExecuteDeleteAsync(ct);

                var validMountIds = snapshot.VfsAndAcl.Mounts.Select(m => m.Id).ToHashSet();
                foreach (ClusterMountRecord m in snapshot.VfsAndAcl.Mounts)
                {
                    db.Mounts.Add(new MountEntity
                    {
                        Id = m.Id,
                        VirtualPath = m.VirtualPath,
                        ProviderType = m.ProviderType,
                        ProviderConfigEnc = m.ProviderConfigEnc,
                        IsReadOnly = m.IsReadOnly,
                        IsEnabled = m.IsEnabled,
                        OwnerUserId = m.OwnerUserId,
                        OwnerGroupId = m.OwnerGroupId,
                        OwnerPermissionsMask = m.OwnerPermissionsMask,
                        GroupPermissionsMask = m.GroupPermissionsMask,
                        OtherPermissionsMask = m.OtherPermissionsMask,
                        DiskQuotaKb = m.DiskQuotaKb,
                        DownloadSpeedLimitKbps = m.DownloadSpeedLimitKbps,
                        UploadSpeedLimitKbps = m.UploadSpeedLimitKbps,
                        EnforceReadOnCwdAndList = m.EnforceReadOnCwdAndList,
                        CreatedAt = m.CreatedAt,
                    });
                }

                foreach (ClusterAclRecord a in snapshot.VfsAndAcl.Acls)
                {
                    db.AclEntries.Add(new AclEntryEntity
                    {
                        Id = a.Id,
                        VirtualPathPrefix = a.VirtualPathPrefix,
                        PrincipalType = a.PrincipalType,
                        PrincipalId = a.PrincipalId,
                        Effect = a.Effect,
                        PermissionsMask = a.PermissionsMask,
                        InheritToChildren = a.InheritToChildren,
                    });
                }

                foreach (ClusterQuotaRecord q in snapshot.VfsAndAcl.Quotas)
                {
                    Guid? mountId = q.MountId.HasValue && validMountIds.Contains(q.MountId.Value) ? q.MountId : null;
                    db.Quotas.Add(new QuotaEntity
                    {
                        Id = q.Id,
                        PrincipalType = q.PrincipalType,
                        PrincipalId = q.PrincipalId,
                        MountId = mountId,
                        MaxBytes = q.MaxBytes,
                        UsedBytesCached = q.UsedBytesCached,
                        ReservedBytes = q.ReservedBytes,
                        UpdatedAt = q.UpdatedAt,
                    });
                }
            }

            if (applyTls && snapshot.TlsCertificates is not null)
            {
                await db.SshHostKeys.ExecuteDeleteAsync(ct);
                await db.Certificates.ExecuteDeleteAsync(ct);
                await db.Settings.Where(s => s.Key == ActiveCertificatesKey).ExecuteDeleteAsync(ct);

                foreach (ClusterCertificateRecord c in snapshot.TlsCertificates.Certificates)
                {
                    db.Certificates.Add(new CertificateEntity
                    {
                        Id = c.Id,
                        Name = c.Name,
                        Usage = c.Usage,
                        CertPem = c.CertPem,
                        PrivateKeyEnc = string.IsNullOrEmpty(c.PrivateKeyPlain) ? string.Empty : secretProtector.Protect(c.PrivateKeyPlain),
                        NotAfter = c.NotAfter,
                        IsActive = c.IsActive,
                        SourceType = c.SourceType,
                        AcmeProvider = c.AcmeProvider,
                        AcmeDirectoryUrl = c.AcmeDirectoryUrl,
                        AcmeAccountEmail = c.AcmeAccountEmail,
                        AcmeAccountKeyPem = string.IsNullOrEmpty(c.AcmeAccountKeyPemPlain) ? null : secretProtector.Protect(c.AcmeAccountKeyPemPlain),
                        AcmeAccountUrl = c.AcmeAccountUrl,
                        AcmeEabKid = c.AcmeEabKid,
                        AcmeEabHmacKey = string.IsNullOrEmpty(c.AcmeEabHmacKeyPlain) ? null : secretProtector.Protect(c.AcmeEabHmacKeyPlain),
                        DomainsJson = c.DomainsJson,
                        ChallengeType = c.ChallengeType,
                        ChallengeConfigJson = c.ChallengeConfigJson,
                        PendingOrderJson = c.PendingOrderJson,
                        AutoRenewEnabled = c.AutoRenewEnabled,
                        RenewBeforeDays = c.RenewBeforeDays,
                        Status = c.Status,
                        RevokedAtUtc = c.RevokedAtUtc,
                        RevokeReason = c.RevokeReason,
                        Issuer = c.Issuer,
                        Subject = c.Subject,
                        NotBeforeUtc = c.NotBeforeUtc,
                        Thumbprint = c.Thumbprint,
                        IsActiveForFtps = c.IsActiveForFtps,
                        IsActiveForManagement = c.IsActiveForManagement,
                        CreatedAtUtc = c.CreatedAtUtc,
                        UpdatedAtUtc = c.UpdatedAtUtc,
                        AutoReloadEnabled = c.AutoReloadEnabled,
                        SourceCertFilePath = c.SourceCertFilePath,
                        SourceKeyFilePath = c.SourceKeyFilePath,
                        LastAutoReloadCheckAt = c.LastAutoReloadCheckAt,
                        LastAutoReloadError = c.LastAutoReloadError,
                    });
                }

                if (!string.IsNullOrEmpty(snapshot.TlsCertificates.ActiveCertificatesJson))
                {
                    db.Settings.Add(new SettingEntity
                    {
                        Key = ActiveCertificatesKey,
                        Value = snapshot.TlsCertificates.ActiveCertificatesJson,
                        Generation = 1,
                        RequiresRestart = false,
                    });
                }

                foreach (ClusterSshHostKeyRecord hk in snapshot.TlsCertificates.SshHostKeys)
                {
                    db.SshHostKeys.Add(new SshHostKeyEntity
                    {
                        Id = hk.Id,
                        Algorithm = hk.Algorithm,
                        PublicKeyOpenSsh = hk.PublicKeyOpenSsh,
                        FingerprintSha256 = hk.FingerprintSha256,
                        EncryptedPrivateKeyPem = string.IsNullOrEmpty(hk.PrivateKeyPemPlain) ? string.Empty : secretProtector.Protect(hk.PrivateKeyPemPlain),
                        IsActive = hk.IsActive,
                        CreatedAtUtc = hk.CreatedAtUtc,
                        UpdatedAtUtc = hk.UpdatedAtUtc,
                    });
                }
            }

            if (applyIpBlocks && snapshot.IpBlocks is not null)
            {
                await db.IpBlocks.ExecuteDeleteAsync(ct);
                foreach (ClusterIpBlockRecord b in snapshot.IpBlocks)
                {
                    db.IpBlocks.Add(new IpBlockEntity
                    {
                        Id = b.Id,
                        IpAddress = b.IpAddress,
                        BlockType = b.BlockType,
                        Source = b.Source,
                        Reason = b.Reason,
                        FailureCount = b.FailureCount,
                        BlockedAtUtc = b.BlockedAtUtc,
                        ExpiresAtUtc = b.ExpiresAtUtc,
                        CreatedBy = b.CreatedBy,
                    });
                }
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }

        // トランザクション確定後のランタイム再配信
        if (applySettings)
        {
            await ReloadRuntimeSettingsAfterRestoreAsync(prevSettingsJson, ct);
        }

        if (applyTls)
        {
            if (certOrchestrator is not null)
            {
                try
                {
                    await certOrchestrator.ReconcileActiveCertificatesAsync(db, audit, actorId, sourceIp, "ClusterSync", ct);
                }
                catch
                {
                    // 証明書ランタイム切替失敗は DB 適用済み状態をロールバックさせない
                }
            }

            if (sshHostKeyService is not null)
            {
                await sshHostKeyService.RefreshCacheAsync(ct);
            }

            if (settingsNotifier is not null)
            {
                await settingsNotifier.NotifySshHostKeysUpdatedAsync(ct);
            }
        }

        if (applyIpBlocks && ipBlockService is not null)
        {
            await ipBlockService.InitializeFromDatabaseAsync(ct);
        }
    }

    private static string StripNodeSpecificSettings(string settingsJson)
    {
        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return settingsJson;
            }

            ServerSettingsUpdateRequest stripped = parsed with
            {
                BindAddress = "0.0.0.0",
                ManagementBindAddresses = null,
                ManagementPort = null,
                ManagementHttpsPort = 8443,
                PasvExternalIp = null,
                AutoDetectExternalIp = false,
                AdditionalServerIps = null,
                ExcludedIps = null,
                LogDirectory = "logs",
                BindIpFamily = null,
                Ipv4BindMode = null,
                Ipv4CustomAddress = null,
                Ipv6BindMode = null,
                Ipv6CustomAddress = null,
            };
            return JsonSerializer.Serialize(stripped);
        }
        catch
        {
            return settingsJson;
        }
    }

    private static string MergeIncomingSettingsPreservingLocalNodeFields(string? localJson, string incomingJson)
    {
        try
        {
            ServerSettingsUpdateRequest? incoming = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(incomingJson);
            if (incoming is null)
            {
                return incomingJson;
            }

            ServerSettingsUpdateRequest? local = !string.IsNullOrWhiteSpace(localJson)
                ? JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(localJson)
                : null;
            if (local is null)
            {
                return incomingJson;
            }

            ServerSettingsUpdateRequest merged = incoming with
            {
                FtpPort = local.FtpPort,
                ExplicitFtpsPort = local.ExplicitFtpsPort,
                ImplicitFtpsPort = local.ImplicitFtpsPort,
                PlainFtpPort = local.PlainFtpPort,
                PasvPortMin = local.PasvPortMin,
                PasvPortMax = local.PasvPortMax,
                ManagementHttpsPort = local.ManagementHttpsPort,
                ManagementPort = local.ManagementPort,
                ManagementBindAddresses = local.ManagementBindAddresses,
                BindAddress = local.BindAddress,
                PasvExternalIp = local.PasvExternalIp,
                AutoDetectExternalIp = local.AutoDetectExternalIp,
                AdditionalServerIps = local.AdditionalServerIps,
                ExcludedIps = local.ExcludedIps,
                LogDirectory = local.LogDirectory,
                BindIpFamily = local.BindIpFamily,
                Ipv4BindMode = local.Ipv4BindMode,
                Ipv4CustomAddress = local.Ipv4CustomAddress,
                Ipv6BindMode = local.Ipv6BindMode,
                Ipv6CustomAddress = local.Ipv6CustomAddress,
                SftpPort = local.SftpPort,
            };
            return JsonSerializer.Serialize(merged);
        }
        catch
        {
            return incomingJson;
        }
    }
}

