// ============================================================================
// ファイル名 : DisplayTimeZoneAndAuditTests.cs
// 機能概要   : DisplayTimeZoneHelper・設定バリデーション・監査ログ詳細整合性検証の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-03
// ============================================================================

using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Core;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Validation;

namespace VirtualFTP.UnitTests.Management;

/// <summary>
/// [DisplayTimeZoneAndAuditTests] 表示タイムゾーン変換・検証ロジックおよび監査ログ詳細検証結果をテストするクラスです。
/// </summary>
public sealed class DisplayTimeZoneAndAuditTests
{
    /// <summary>
    /// [UT_TZ_001_DisplayTimeZoneHelper_ValidatesNormalizesAndFormats] DisplayTimeZoneHelper の検証・正規化・UTC/JST 変換フォーマットが正しく動作することを検証します。
    /// </summary>
    [Fact]
    public void UT_TZ_001_DisplayTimeZoneHelper_ValidatesNormalizesAndFormats()
    {
        DisplayTimeZoneHelper.IsValid("auto").Should().BeTrue();
        DisplayTimeZoneHelper.IsValid("UTC").Should().BeTrue();
        DisplayTimeZoneHelper.IsValid("Asia/Tokyo").Should().BeTrue();
        DisplayTimeZoneHelper.IsValid("America/New_York").Should().BeTrue();
        DisplayTimeZoneHelper.IsValid("Mars/Olympus").Should().BeFalse();
        DisplayTimeZoneHelper.IsValid("").Should().BeFalse();
        DisplayTimeZoneHelper.IsValid(null).Should().BeFalse();

        DisplayTimeZoneHelper.Normalize("  ASIA/TOKYO  ").Should().NotBeNullOrWhiteSpace();
        DisplayTimeZoneHelper.Normalize("auto").Should().Be("auto");
        DisplayTimeZoneHelper.Normalize("utc").Should().Be("UTC");
        DisplayTimeZoneHelper.Normalize("Invalid/Zone").Should().Be("auto");

        var utcTime = new DateTimeOffset(2026, 12, 3, 15, 30, 45, TimeSpan.Zero);
        DisplayTimeZoneHelper.FormatTimestamp(utcTime, "UTC").Should().Be("2026/12/03 15:30:45");
        DisplayTimeZoneHelper.FormatTimestamp(utcTime, "Asia/Tokyo").Should().Be("2026/12/04 00:30:45");
        DisplayTimeZoneHelper.FormatTimestampOrFallback(null, "Asia/Tokyo", "never").Should().Be("never");

        string preview = DisplayTimeZoneHelper.FormatPreview(utcTime, "Asia/Tokyo");
        preview.Should().Contain("2026/12/04 00:30:45");
        preview.Should().Contain("UTC+09:00");
        preview.Should().Contain("Asia/Tokyo");
    }

    /// <summary>
    /// [UT_TZ_002_ServerSettingsValidator_ValidatesDisplayTimeZone] ServerSettingsValidator が有効な表示タイムゾーンを許可し、無効なタイムゾーンを拒否することを検証します。
    /// </summary>
    [Fact]
    public void UT_TZ_002_ServerSettingsValidator_ValidatesDisplayTimeZone()
    {
        var validator = new ServerSettingsValidator();
        var baseReq = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10);

        validator.Validate(baseReq with { DisplayTimeZone = "auto" }).IsValid.Should().BeTrue();
        validator.Validate(baseReq with { DisplayTimeZone = "UTC" }).IsValid.Should().BeTrue();
        validator.Validate(baseReq with { DisplayTimeZone = "Asia/Tokyo" }).IsValid.Should().BeTrue();
        validator.Validate(baseReq with { DisplayTimeZone = "America/New_York" }).IsValid.Should().BeTrue();

        var invalidResult = validator.Validate(baseReq with { DisplayTimeZone = "Mars/Olympus" });
        invalidResult.IsValid.Should().BeFalse();
        invalidResult.Errors.Should().Contain(e => e.PropertyName == nameof(ServerSettingsUpdateRequest.DisplayTimeZone));
    }

    /// <summary>
    /// [UT_AUDIT_001_VerifyIntegrityDetailedAsync_ReturnsChainDetailsWhenIntact] 空および正常な監査ログチェーンで VerifyIntegrityDetailedAsync が件数・先頭ハッシュ・末尾ハッシュを返すことを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_AUDIT_001_VerifyIntegrityDetailedAsync_ReturnsChainDetailsWhenIntact()
    {
        DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        await using var db = new VirtualFtpDbContext(options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();

        var sut = new AuditLogService(db);

        AuditLogService.AuditIntegrityDetailedResult emptyRes = await sut.VerifyIntegrityDetailedAsync();
        emptyRes.IsValid.Should().BeTrue();
        emptyRes.CheckedCount.Should().Be(0);
        emptyRes.FirstEntryHash.Should().BeNull();
        emptyRes.LastEntryHash.Should().BeNull();
        emptyRes.MismatchRecordId.Should().BeNull();

        await sut.RecordAsync(new AuditLogEntryInput("Admin", "superadmin", "127.0.0.1", "BOOTSTRAP_COMPLETE", "admin:superadmin", "Success", "{}"));
        await sut.RecordAsync(new AuditLogEntryInput("Admin", "superadmin", "127.0.0.1", "SETTINGS_UPDATE", "ftp.settings", "Success", "{\"displayTimeZone\":\"Asia/Tokyo\"}"));

        List<AuditLogEntity> entities = await db.AuditLogs.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        string expectedFirstHash = AuditLogService.ComputeEntryHash(entities[0]);
        string expectedLastHash = AuditLogService.ComputeEntryHash(entities[1]);

        AuditLogService.AuditIntegrityDetailedResult intactRes = await sut.VerifyIntegrityDetailedAsync();
        intactRes.IsValid.Should().BeTrue();
        intactRes.CheckedCount.Should().Be(2);
        intactRes.FirstEntryHash.Should().Be(expectedFirstHash);
        intactRes.LastEntryHash.Should().Be(expectedLastHash);
        intactRes.MismatchRecordId.Should().BeNull();
        intactRes.ExpectedPrevHash.Should().BeNull();
        intactRes.ActualPrevHash.Should().BeNull();
    }

    /// <summary>
    /// [UT_AUDIT_002_VerifyIntegrityDetailedAsync_ReportsMismatchDetailsOnTampering] 監査ログ改ざん時に VerifyIntegrityDetailedAsync が不整合レコード ID と期待/実測ハッシュを特定して返すことを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_AUDIT_002_VerifyIntegrityDetailedAsync_ReportsMismatchDetailsOnTampering()
    {
        DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        await using var db = new VirtualFtpDbContext(options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();

        var sut = new AuditLogService(db);

        await sut.RecordAsync(new AuditLogEntryInput("Admin", "superadmin", "127.0.0.1", "ADMIN_LOGIN", "admin:superadmin", "Success", "{}"));
        await sut.RecordAsync(new AuditLogEntryInput("FtpUser", "alice", "192.0.2.10", "FILE_UPLOAD", "/pub/a.txt", "Success", "{\"bytes\":64}"));
        await sut.RecordAsync(new AuditLogEntryInput("Admin", "superadmin", "127.0.0.1", "SETTINGS_UPDATE", "ftp.settings", "Success", "{}"));

        List<AuditLogEntity> ordered = await db.AuditLogs.OrderBy(x => x.Id).ToListAsync();
        AuditLogEntity second = ordered[1];
        AuditLogEntity third = ordered[2];
        string originalThirdPrev = third.PrevHash;

        // 2件目のアクションを改ざん（後続 3件目の PrevHash と不整合になる）
        second.Action = "FILE_DELETE";
        await db.SaveChangesAsync();

        string recomputedSecondHash = AuditLogService.ComputeEntryHash(second);
        AuditLogService.AuditIntegrityDetailedResult detailRes = await sut.VerifyIntegrityDetailedAsync();

        detailRes.IsValid.Should().BeFalse();
        detailRes.CheckedCount.Should().Be(3);
        detailRes.MismatchRecordId.Should().Be(third.Id);
        detailRes.ExpectedPrevHash.Should().Be(recomputedSecondHash);
        detailRes.ActualPrevHash.Should().Be(originalThirdPrev);
    }
}

