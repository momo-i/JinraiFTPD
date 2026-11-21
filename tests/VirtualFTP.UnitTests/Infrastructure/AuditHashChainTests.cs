using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Core;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;

namespace VirtualFTP.UnitTests.Infrastructure;

public sealed class AuditHashChainTests
{
    [Fact]
    public async Task UT010_AuditLogService_DetectsTamperingInHashChain()
    {
        DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        await using var db = new VirtualFtpDbContext(options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();

        var sut = new AuditLogService(db);

        await sut.RecordAsync(new AuditLogEntryInput("Admin", "admin-1", "127.0.0.1", "USER_CREATE", "user:alice", "Success", "{}"));
        await sut.RecordAsync(new AuditLogEntryInput("FtpUser", "alice", "192.0.2.10", "FILE_UPLOAD", "/pub/a.txt", "Success", "{\"bytes\":128}"));
        await sut.RecordAsync(new AuditLogEntryInput("SystemGC", "gc", "127.0.0.1", "TEMP_GC_DELETE", "/pub/.vftp.part.1.tmp", "Success", "{}"));

        VfsResult<bool> intactResult = await sut.VerifyIntegrityAsync();
        intactResult.IsSuccess.Should().BeTrue();
        intactResult.Value.Should().BeTrue();

        // Tamper with the second record
        AuditLogEntity second = await db.AuditLogs.OrderBy(x => x.Id).Skip(1).FirstAsync();
        second.Action = "USER_DELETE";
        await db.SaveChangesAsync();

        VfsResult<bool> tamperedResult = await sut.VerifyIntegrityAsync();
        tamperedResult.IsSuccess.Should().BeTrue();
        tamperedResult.Value.Should().BeFalse();
    }
}

