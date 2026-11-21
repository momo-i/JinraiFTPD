namespace VirtualFTP.Infrastructure.Persistence.Entities;

public sealed class CertificateEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public string Usage { get; set; } = "Ftps";

    public string CertPem { get; set; } = string.Empty;

    public string PrivateKeyEnc { get; set; } = string.Empty;

    public DateTimeOffset NotAfter { get; set; }

    public bool IsActive { get; set; }
}

