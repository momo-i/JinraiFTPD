using VirtualFTP.Core;

namespace VirtualFTP.Application.Auditing;

public sealed record AuditLogEntryInput(
    string ActorType,
    string ActorId,
    string SourceIp,
    string Action,
    string TargetResource,
    string Result,
    string DetailJson);

public interface IAuditLogService
{
    Task RecordAsync(AuditLogEntryInput entry, CancellationToken ct = default);

    Task<VfsResult<bool>> VerifyIntegrityAsync(CancellationToken ct = default);
}

