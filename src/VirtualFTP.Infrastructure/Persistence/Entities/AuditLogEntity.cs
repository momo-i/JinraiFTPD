namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class AuditLogEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;

    public string ActorType { get; set; } = string.Empty;

    public string ActorId { get; set; } = string.Empty;

    public string SourceIp { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string TargetResource { get; set; } = string.Empty;

    public string Result { get; set; } = string.Empty;

    public string DetailJson { get; set; } = "{}";

    public string PrevHash { get; set; } = string.Empty;
}

