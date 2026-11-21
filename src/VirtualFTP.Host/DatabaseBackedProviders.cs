using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Quota;
using VirtualFTP.Application.Vfs;
using VirtualFTP.Core;
using VirtualFTP.Infrastructure.BackgroundServices;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Storage.Local;
using VirtualFTP.Vfs;

namespace VirtualFTP.Host;

internal sealed class DbUserAuthenticator(
    IServiceScopeFactory scopeFactory,
    PasswordHasher passwordHasher) : IUserAuthenticator
{
    public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, null, ct);

    public async Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Missing credentials.");
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();

        string normalized = username.Trim();
        FtpUserEntity? user = await db.FtpUsers
            .Include(u => u.UserGroups)
            .ThenInclude(ug => ug.Group)
            .FirstOrDefaultAsync(u => u.Username == normalized && u.IsEnabled, ct);

        if (user is null)
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        if (user.ExpiresAt is not null && user.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Account has expired.");
        }

        if (!user.IgnoreIpCheck && !IsIpAllowed(user.AllowedIpPatterns, clientIp))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AccessDenied, "Client IP is not permitted.");
        }

        bool valid = user.PasswordHash.StartsWith("$argon2id$", StringComparison.Ordinal)
            ? passwordHasher.VerifyPassword(password, user.PasswordHash)
            : string.Equals(user.PasswordHash, password, StringComparison.Ordinal);

        if (!valid)
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        user.LastOnlineAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        long effectiveBps = user.BandwidthLimitBps > 0
            ? user.BandwidthLimitBps
            : Math.Max(user.DownloadSpeedLimitKbps, user.UploadSpeedLimitKbps) * 1024L;

        Guid[] groupIds = user.UserGroups.Select(g => g.GroupId).ToArray();
        string[] groupNames = user.UserGroups
            .Select(g => g.Group?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .ToArray();
        return VfsResult<AuthenticatedUser>.Success(new AuthenticatedUser(
            user.Id,
            user.Username,
            new VirtualPath(user.HomeVirtualPath),
            effectiveBps,
            groupIds,
            user.UserLevel,
            user.Memo,
            groupNames,
            user.UploadedBytes,
            user.DownloadedBytes,
            user.UploadSpeedLimitKbps,
            user.DownloadSpeedLimitKbps));
    }

    private static bool IsIpAllowed(string allowedPatterns, string? clientIp)
    {
        if (string.IsNullOrWhiteSpace(allowedPatterns) || string.IsNullOrWhiteSpace(clientIp))
        {
            return true;
        }

        string[] tokens = allowedPatterns.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return true;
        }

        string ip = clientIp.Trim();
        var allowRules = new List<string>();
        foreach (string token in tokens)
        {
            if (token.StartsWith('!'))
            {
                if (MatchIpPattern(token[1..].Trim(), ip))
                {
                    return false;
                }
            }
            else
            {
                allowRules.Add(token);
            }
        }

        return allowRules.Count == 0 || allowRules.Any(p => MatchIpPattern(p, ip));
    }

    private static bool MatchIpPattern(string pattern, string ip)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        if (pattern == "*" || string.Equals(pattern, ip, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (pattern.EndsWith('*'))
        {
            return ip.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}

internal sealed class DbUserTransferStatsRecorder(IServiceScopeFactory scopeFactory) : IUserTransferStatsRecorder
{
    public async Task RecordUploadAsync(Guid userId, long bytes, CancellationToken ct = default)
    {
        if (bytes <= 0)
        {
            return;
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
        await db.FtpUsers
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.UploadedBytes, u => u.UploadedBytes + bytes), ct);
    }

    public async Task RecordDownloadAsync(Guid userId, long bytes, CancellationToken ct = default)
    {
        if (bytes <= 0)
        {
            return;
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();
        await db.FtpUsers
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DownloadedBytes, u => u.DownloadedBytes + bytes), ct);
    }
}

internal sealed class DbVfsContextProvider(IServiceScopeFactory scopeFactory) : IVfsContextProvider
{
    private readonly ConcurrentDictionary<string, LocalStorageProvider> _providerCache = new(StringComparer.Ordinal);

    public async Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();

        List<MountEntity> mounts = await db.Mounts
            .AsNoTracking()
            .Where(m => m.IsEnabled && m.ProviderType == "Local")
            .ToListAsync(ct);

        var result = new List<MountContext>(mounts.Count);
        foreach (MountEntity m in mounts)
        {
            string[] physicalPaths = m.ProviderConfigEnc.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (physicalPaths.Length == 0)
            {
                continue;
            }

            var providers = new List<IStorageProvider>(physicalPaths.Length);
            foreach (string physicalPath in physicalPaths)
            {
                LocalStorageProvider? provider = _providerCache.GetOrAdd(physicalPath, path =>
                {
                    VfsResult<LocalStorageProvider> created = LocalStorageProvider.Create(path);
                    return created.IsSuccess && created.Value is not null ? created.Value : null!;
                });

                if (provider is not null)
                {
                    providers.Add(provider);
                }
            }

            if (providers.Count > 0)
            {
                result.Add(new MountContext(
                    m.Id,
                    new VirtualPath(m.VirtualPath),
                    m.IsReadOnly,
                    m.IsEnabled,
                    providers[0],
                    providers.Count > 1 ? providers.Skip(1).ToArray() : null,
                    m.OwnerUserId,
                    m.OwnerGroupId,
                    m.OwnerPermissionsMask,
                    m.GroupPermissionsMask,
                    m.OtherPermissionsMask,
                    m.DiskQuotaKb,
                    m.DownloadSpeedLimitKbps,
                    m.UploadSpeedLimitKbps,
                    m.EnforceReadOnCwdAndList));
            }
        }

        return result;
    }

    public async Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();

        List<AclEntryEntity> entities = await db.AclEntries.AsNoTracking().ToListAsync(ct);
        return entities.Select(e => new AclEntryRule(
            e.VirtualPathPrefix,
            Enum.TryParse<AclPrincipalType>(e.PrincipalType, ignoreCase: true, out AclPrincipalType pType)
                ? pType
                : AclPrincipalType.User,
            e.PrincipalId,
            Enum.TryParse<AclEffect>(e.Effect, ignoreCase: true, out AclEffect effect)
                ? effect
                : AclEffect.Deny,
            (VfsPermission)e.PermissionsMask,
            e.InheritToChildren)).ToList();
    }

    public async Task<QuotaDefinition?> GetEffectiveQuotaAsync(
        Guid userId,
        IReadOnlyList<Guid> groupIds,
        Guid mountId,
        CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VirtualFtpDbContext>();

        QuotaEntity? quota = await db.Quotas
            .AsNoTracking()
            .FirstOrDefaultAsync(q => q.PrincipalType == "User" && q.PrincipalId == userId && (q.MountId == mountId || q.MountId == null), ct);

        return quota is null
            ? null
            : new QuotaDefinition(
                quota.Id,
                quota.PrincipalType,
                quota.PrincipalId,
                quota.MountId,
                quota.MaxBytes,
                quota.UsedBytesCached,
                quota.ReservedBytes);
    }
}

internal sealed class DbMountStorageAccessor(IVfsContextProvider vfsContextProvider) : IMountStorageAccessor
{
    public async Task<IReadOnlyList<TempFileGcMountTarget>> GetEnabledMountsAsync(CancellationToken ct = default)
    {
        IReadOnlyList<MountContext> mounts = await vfsContextProvider.GetMountsAsync(ct);
        return mounts
            .SelectMany(m => m.AllProviders.Select(p => new TempFileGcMountTarget(m.MountId, p)))
            .ToList();
    }
}
