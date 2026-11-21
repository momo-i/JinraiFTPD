using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Core;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;

namespace VirtualFTP.Infrastructure.Auditing;

public sealed class AuditLogService(VirtualFtpDbContext dbContext, TimeProvider? timeProvider = null) : IAuditLogService
{
    public static readonly string GenesisHash = new('0', 64);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task RecordAsync(AuditLogEntryInput entry, CancellationToken ct = default)
    {
        AuditLogEntity? previous = await dbContext.AuditLogs
            .AsNoTracking()
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

        string prevHash = previous is null ? GenesisHash : ComputeEntryHash(previous);

        var entity = new AuditLogEntity
        {
            Id = Guid.CreateVersion7(),
            OccurredAt = _timeProvider.GetUtcNow(),
            ActorType = entry.ActorType,
            ActorId = entry.ActorId,
            SourceIp = entry.SourceIp,
            Action = entry.Action,
            TargetResource = entry.TargetResource,
            Result = entry.Result,
            DetailJson = entry.DetailJson,
            PrevHash = prevHash,
        };

        dbContext.AuditLogs.Add(entity);
        await dbContext.SaveChangesAsync(ct);
    }

    public async Task<VfsResult<bool>> VerifyIntegrityAsync(CancellationToken ct = default)
    {
        List<AuditLogEntity> logs = await dbContext.AuditLogs
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(ct);

        string expectedPrevHash = GenesisHash;
        foreach (AuditLogEntity log in logs)
        {
            if (!string.Equals(log.PrevHash, expectedPrevHash, StringComparison.Ordinal))
            {
                return VfsResult<bool>.Success(false);
            }

            expectedPrevHash = ComputeEntryHash(log);
        }

        return VfsResult<bool>.Success(true);
    }

    public static string ComputeEntryHash(AuditLogEntity entry)
    {
        string payload = string.Join(
            '|',
            entry.Id.ToString("D"),
            entry.OccurredAt.ToUniversalTime().ToString("O"),
            entry.ActorType,
            entry.ActorId,
            entry.SourceIp,
            entry.Action,
            entry.TargetResource,
            entry.Result,
            entry.DetailJson,
            entry.PrevHash);

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(hash);
    }
}

