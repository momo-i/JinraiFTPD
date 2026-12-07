// ============================================================================
// ファイル名 : DisplayTimeZoneAndAuditTests.cs
// 機能概要   : DisplayTimeZoneHelper・設定バリデーション・監査ログ詳細整合性検証の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-07
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Core;
using VirtualFTP.Desktop.Services;
using VirtualFTP.Desktop.ViewModels;
using VirtualFTP.Infrastructure.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Services;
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

    /// <summary>
    /// [UT_AUDIT_003_AuditLogQueryService_FiltersByDateRangeAndCombinesConditions] AuditLogQueryService が fromUtc/toUtc 期間フィルタ・カテゴリ・結果・キーワードの AND 条件を SQLite クエリ上で正確に評価することを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_AUDIT_003_AuditLogQueryService_FiltersByDateRangeAndCombinesConditions()
    {
        DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        await using var db = new VirtualFtpDbContext(options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();

        // 1件目: 2026-12-01 (対象期間外)
        // 2件目: 2026-12-03 JST (2026-12-02T16:00:00Z), AUTH, Failure, alice
        // 3件目: 2026-12-03 JST (2026-12-03T10:00:00Z), AUTH, Success, bob
        // 4件目: 2026-12-03 JST (2026-12-03T12:00:00Z), SETTINGS, Success, superadmin
        // 5件目: 2026-12-04 JST (2026-12-03T15:30:00Z -> JST 2026-12-04 00:30:00), AUTH, Failure, alice
        var rows = new[]
        {
            new AuditLogEntity
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
                OccurredAt = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
                ActorType = "Admin",
                ActorId = "alice",
                SourceIp = "192.0.2.1",
                Action = "ADMIN_LOGIN",
                TargetResource = "admin:alice",
                Result = "Failure",
                DetailJson = "{}",
                PrevHash = AuditLogService.GenesisHash,
            },
            new AuditLogEntity
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000002"),
                OccurredAt = new DateTimeOffset(2026, 12, 2, 16, 0, 0, TimeSpan.Zero),
                ActorType = "Admin",
                ActorId = "alice",
                SourceIp = "192.0.2.20",
                Action = "ADMIN_LOGIN_FAILED",
                TargetResource = "admin:alice",
                Result = "Failure",
                DetailJson = "{\"reason\":\"bad_totp\"}",
                PrevHash = new string('1', 64),
            },
            new AuditLogEntity
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000003"),
                OccurredAt = new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero),
                ActorType = "Admin",
                ActorId = "bob",
                SourceIp = "127.0.0.1",
                Action = "ADMIN_LOGIN",
                TargetResource = "admin:bob",
                Result = "Success",
                DetailJson = "{}",
                PrevHash = new string('2', 64),
            },
            new AuditLogEntity
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000004"),
                OccurredAt = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero),
                ActorType = "Admin",
                ActorId = "superadmin",
                SourceIp = "127.0.0.1",
                Action = "SETTINGS_UPDATE",
                TargetResource = "ftp.settings",
                Result = "Success",
                DetailJson = "{}",
                PrevHash = new string('3', 64),
            },
            new AuditLogEntity
            {
                Id = Guid.Parse("00000000-0000-0000-0000-000000000005"),
                OccurredAt = new DateTimeOffset(2026, 12, 3, 15, 30, 0, TimeSpan.Zero),
                ActorType = "Admin",
                ActorId = "alice",
                SourceIp = "192.0.2.20",
                Action = "ADMIN_LOGIN_FAILED",
                TargetResource = "admin:alice",
                Result = "Failure",
                DetailJson = "{}",
                PrevHash = new string('4', 64),
            },
        };
        db.AuditLogs.AddRange(rows);
        await db.SaveChangesAsync();

        // JST 2026-12-03 の当日範囲 (2026-12-02T15:00:00Z .. 2026-12-03T14:59:59.999Z)
        bool ok = DisplayTimeZoneHelper.TryGetDateRangeUtc(
            new DateOnly(2026, 12, 3),
            new DateOnly(2026, 12, 3),
            "Asia/Tokyo",
            out DateTimeOffset? fromUtc,
            out DateTimeOffset? toUtc,
            out _);
        ok.Should().BeTrue();
        fromUtc.Should().Be(new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero));
        toUtc.Should().Be(new DateTimeOffset(2026, 12, 3, 14, 59, 59, 999, TimeSpan.Zero));

        // 1) 期間のみで 2件目・3件目・4件目の 3件が新しい順に取得されること
        AuditLogPageResponse rangeOnly = await AuditLogQueryService.QueryAsync(
            db,
            new AuditLogQueryParameters(FromUtc: fromUtc, ToUtc: toUtc));
        rangeOnly.TotalCount.Should().Be(3);
        rangeOnly.Items.Select(i => i.Id).Should().ContainInOrder(rows[3].Id, rows[2].Id, rows[1].Id);

        // 2) 期間 + AUTH + FAILURE + キーワード(alice) の AND 組み合わせで 2件目のみ取得されること
        AuditLogPageResponse combined = await AuditLogQueryService.QueryAsync(
            db,
            new AuditLogQueryParameters(
                FromUtc: fromUtc,
                ToUtc: toUtc,
                Category: "AUTH",
                Result: "FAILURE",
                Keyword: "bad_totp"));
        combined.TotalCount.Should().Be(1);
        combined.Items.Should().ContainSingle(i => i.Id == rows[1].Id);
        combined.Items[0].EntryHash.Should().NotBeNullOrWhiteSpace();
    }

    /// <summary>
    /// [UT_AUDIT_004_AuditLogQueryService_PaginatesAccurately] 既定 pageSize=50・任意 pageSize・範囲クランプ・ページ送りメタデータおよび 0 件応答が正確であることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_AUDIT_004_AuditLogQueryService_PaginatesAccurately()
    {
        DbContextOptions<VirtualFtpDbContext> options = new DbContextOptionsBuilder<VirtualFtpDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        await using var db = new VirtualFtpDbContext(options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();

        var startUtc = new DateTimeOffset(2026, 12, 3, 1, 0, 0, TimeSpan.Zero);
        for (int i = 0; i < 65; i++)
        {
            db.AuditLogs.Add(new AuditLogEntity
            {
                Id = Guid.Parse($"00000000-0000-0000-0000-{i + 1:D12}"),
                OccurredAt = startUtc.AddMinutes(i),
                ActorType = "Admin",
                ActorId = "superadmin",
                SourceIp = "127.0.0.1",
                Action = "FILE_UPLOAD",
                TargetResource = $"/pub/file_{i:D2}.dat",
                Result = "Success",
                DetailJson = "{}",
                PrevHash = AuditLogService.GenesisHash,
            });
        }
        await db.SaveChangesAsync();

        // 既定 (page=1, pageSize=50)
        AuditLogPageResponse page1 = await AuditLogQueryService.QueryAsync(db, new AuditLogQueryParameters());
        page1.TotalCount.Should().Be(65);
        page1.Page.Should().Be(1);
        page1.PageSize.Should().Be(50);
        page1.TotalPages.Should().Be(2);
        page1.HasPreviousPage.Should().BeFalse();
        page1.HasNextPage.Should().BeTrue();
        page1.Items.Should().HaveCount(50);
        page1.Items[0].TargetResource.Should().Be("/pub/file_64.dat");

        // 2ページ目 (page=2, pageSize=50) -> 残り 15 件
        AuditLogPageResponse page2 = await AuditLogQueryService.QueryAsync(db, new AuditLogQueryParameters(Page: 2, PageSize: 50));
        page2.TotalCount.Should().Be(65);
        page2.Page.Should().Be(2);
        page2.TotalPages.Should().Be(2);
        page2.HasPreviousPage.Should().BeTrue();
        page2.HasNextPage.Should().BeFalse();
        page2.Items.Should().HaveCount(15);
        page2.Items[^1].TargetResource.Should().Be("/pub/file_00.dat");

        // 範囲外 pageSize クランプ (10 未満 -> 10) かつ存在しないページ番号 (99 -> 最終ページ 7)
        AuditLogPageResponse clamped = await AuditLogQueryService.QueryAsync(db, new AuditLogQueryParameters(Page: 99, PageSize: 3));
        clamped.PageSize.Should().Be(10);
        clamped.TotalPages.Should().Be(7);
        clamped.Page.Should().Be(7);
        clamped.HasPreviousPage.Should().BeTrue();
        clamped.HasNextPage.Should().BeFalse();
        clamped.Items.Should().HaveCount(5);

        // 0 件時のメタデータ
        AuditLogPageResponse empty = await AuditLogQueryService.QueryAsync(db, new AuditLogQueryParameters(Keyword: "no-match-xyz"));
        empty.TotalCount.Should().Be(0);
        empty.TotalPages.Should().Be(0);
        empty.Page.Should().Be(1);
        empty.HasPreviousPage.Should().BeFalse();
        empty.HasNextPage.Should().BeFalse();
        empty.Items.Should().BeEmpty();
    }

    /// <summary>
    /// [UT_AUDIT_005_DesktopViewModel_DefaultTodayRangeValidationAndPagination] Desktop ViewModel の当日デフォルト範囲・逆転日付ブロック・既定 50 件・ページ遷移およびフィルタ変更時の 1 ページ目リセットを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_AUDIT_005_DesktopViewModel_DefaultTodayRangeValidationAndPagination()
    {
        var capturedQueries = new List<string>();
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new { displayTimeZone = "Asia/Tokyo" });
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/audit-logs")
            {
                capturedQueries.Add(req.RequestUri.Query);
                var query = HttpUtility.ParseQueryString(req.RequestUri.Query);
                int reqPage = int.TryParse(query["page"], out int p) ? p : 1;
                int reqSize = int.TryParse(query["pageSize"], out int s) ? s : 50;
                int total = 65;
                int totalPages = (int)Math.Ceiling(total / (double)reqSize);
                int count = reqPage < totalPages ? reqSize : total - ((reqPage - 1) * reqSize);
                var items = Enumerable.Range(0, Math.Max(0, count)).Select(idx => new DesktopAuditLog(
                    Guid.NewGuid(),
                    new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero),
                    "Admin",
                    "SETTINGS_UPDATE",
                    $"item-{reqPage}-{idx}",
                    "Success",
                    "superadmin",
                    "127.0.0.1",
                    "{}",
                    AuditLogService.GenesisHash,
                    new string('a', 64))).ToArray();

                return JsonResponse(HttpStatusCode.OK, new DesktopAuditLogPage(
                    items,
                    total,
                    reqPage,
                    reqSize,
                    totalPages,
                    reqPage > 1,
                    reqPage < totalPages));
            }

            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });

        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client);

        // 既定値検証: 表示件数 50、当日日付が開始日＝終了日で初期化されていること
        vm.SelectedAuditPageSize.Should().Be(50);
        vm.AuditCurrentPage.Should().Be(1);
        vm.AuditStartDate.Should().NotBeNull();
        vm.AuditEndDate.Should().Be(vm.AuditStartDate);
        vm.ApplyAuthenticatedSession("superadmin", "SuperAdmin");

        // 設定画面から Asia/Tokyo へ変更して日付指定し LoadAuditLogsAsync を実行
        vm.ActiveScreenId = "SCR-040";
        await vm.LoadSettingsAsync();
        await Task.Delay(50);

        vm.AuditStartDate = new DateTime(2026, 12, 3);
        vm.AuditEndDate = new DateTime(2026, 12, 3);
        vm.ActiveScreenId = "SCR-043";
        capturedQueries.Clear();
        await vm.LoadAuditLogsCommand.ExecuteAsync(null);

        capturedQueries.Should().ContainSingle();
        var q1 = HttpUtility.ParseQueryString(capturedQueries[0]);
        q1["page"].Should().Be("1");
        q1["pageSize"].Should().Be("50");
        DateTimeOffset.Parse(q1["fromUtc"]!).ToUniversalTime().Should().Be(new DateTimeOffset(2026, 12, 2, 15, 0, 0, TimeSpan.Zero));
        DateTimeOffset.Parse(q1["toUtc"]!).ToUniversalTime().Should().Be(new DateTimeOffset(2026, 12, 3, 14, 59, 59, 999, TimeSpan.Zero));
        vm.AuditHasPreviousPage.Should().BeFalse();
        vm.AuditHasNextPage.Should().BeTrue();
        vm.AuditPaginationSummaryText.Should().Be("全 65 件中 1〜50 件を表示(ページ 1 / 2)");

        // 次ページへ移動
        await vm.AuditNextPageCommand.ExecuteAsync(null);
        vm.AuditCurrentPage.Should().Be(2);
        vm.AuditHasPreviousPage.Should().BeTrue();
        vm.AuditHasNextPage.Should().BeFalse();
        vm.AuditPaginationSummaryText.Should().Be("全 65 件中 51〜65 件を表示(ページ 2 / 2)");

        // カテゴリ変更時は 1 ページ目へ自動リセットされること
        vm.SelectedAuditCategoryFilter = "AUTH";
        vm.AuditCurrentPage.Should().Be(1);
        await Task.Delay(50);

        // 開始日 > 終了日時はバリデーションエラーとなり API を呼ばないこと
        vm.ActiveScreenId = "SCR-040";
        vm.AuditStartDate = new DateTime(2026, 12, 5);
        vm.AuditEndDate = new DateTime(2026, 12, 3);
        vm.ActiveScreenId = "SCR-043";
        int callsBeforeInvalid = capturedQueries.Count;
        await vm.LoadAuditLogsCommand.ExecuteAsync(null);
        vm.AuditDateValidationError.Should().NotBeNullOrWhiteSpace();
        capturedQueries.Count.Should().Be(callsBeforeInvalid);

        // 日付修正後に前ページコマンドを検証
        vm.ActiveScreenId = "SCR-040";
        vm.AuditStartDate = new DateTime(2026, 12, 3);
        vm.ActiveScreenId = "SCR-043";
        await vm.LoadAuditLogsCommand.ExecuteAsync(null);
        await vm.AuditNextPageCommand.ExecuteAsync(null);
        vm.AuditCurrentPage.Should().Be(2);
        await vm.AuditPreviousPageCommand.ExecuteAsync(null);
        vm.AuditCurrentPage.Should().Be(1);

        // クイック全期間クリア時は fromUtc / toUtc が送信されないこと
        capturedQueries.Clear();
        await vm.ClearAuditDateRangeCommand.ExecuteAsync(null);
        capturedQueries.Should().NotBeEmpty();
        var clearedQ = HttpUtility.ParseQueryString(capturedQueries[^1]);
        clearedQ["fromUtc"].Should().BeNull();
        clearedQ["toUtc"].Should().BeNull();
    }

    /// <summary>
    /// [JsonResponse] テスト用の JSON HTTP レスポンスを構築します。
    /// </summary>
    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) =>
        new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    /// <summary>
    /// [StubHttpHandler] テスト用の HTTP リクエストインターセプトハンドラーです。
    /// </summary>
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}

