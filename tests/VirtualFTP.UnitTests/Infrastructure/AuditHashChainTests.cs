// ============================================================================
// ファイル名 : AuditHashChainTests.cs
// 機能概要   : AuditLogService のハッシュチェーン整合性検証と改ざん検知を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Core;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;

namespace VirtualFTP.UnitTests.Infrastructure;

/// <summary>
/// <see cref="AuditLogService"/> の監査ログハッシュチェーン検証機能をテストするクラスです。
/// </summary>
public sealed class AuditHashChainTests
{
    /// <summary>
    /// [UT010_AuditLogService_DetectsTamperingInHashChain] 正常な監査ログ連鎖が整合性検証を通過し、レコード改ざん後に整合性エラーとして検知されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：インメモリ SQLite データベースを使用して検証を行います。
    /// </remarks>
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

