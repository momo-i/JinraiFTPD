// ============================================================================
// ファイル名 : HolidayCalendarTests.cs
// 機能概要   : 3 層ハイブリッド日本祝日カレンダー基盤・祝日ポリシー評価・管理 API・バックアップ/クラスタ同期の単体/結合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Host;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Tests.Logging;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [HolidayCalendarTests] 日本の祝日計算・CSV 解析・3 層優先順位・接続許可時間帯祝日判定・管理 API・バックアップ/クラスタ同期を検証します。
/// </summary>
public sealed class HolidayCalendarTests
{
    // 実 CP932 (Shift_JIS) でエンコードした内閣府 syukujitsu.csv 形式サンプル (Python cp932 生成)
    private const string SampleShiftJisCsvBase64 =
        "jZGWr4LMj2qT+oFFi3iT+oyOk/osjZGWr4LMj2qT+oFFi3iT+pa8j8wNCjIwMjYvMS8xLIyzk/oNCjIwMjYvMi8xMSyMmo2Ri0yUT4LMk/oNCjIwMjYvNS82LIt4k/oNCjIwMjYvOS8yMiyNkZavgsyLeJP6DQoyMDI2LzEwLzEyLINYg3yBW4NjgsyT+g0KMjAyNi8xMS8yMyyLzphKirSO04LMk/oNCjIwMjYvMTIvMzAsk8GVyoNlg1iDZ49qk/oNCg==";

    /// <summary>
    /// [UT_HOLIDAY_001_AutoCalculator_Covers2026And2027Holidays]
    /// 2026 年および 2027 年の固定祝日・ハッピーマンデー・春分/秋分・振替休日・国民の休日が正確に算出されることを検証します。
    /// </summary>
    [Fact]
    public void UT_HOLIDAY_001_AutoCalculator_Covers2026And2027Holidays()
    {
        IReadOnlyDictionary<DateOnly, string> h2026 = JapaneseHolidayCalculator.GetHolidaysForYear(2026);
        h2026[new DateOnly(2026, 1, 1)].Should().Be("元日");
        h2026[new DateOnly(2026, 1, 12)].Should().Be("成人の日");
        h2026[new DateOnly(2026, 2, 11)].Should().Be("建国記念の日");
        h2026[new DateOnly(2026, 2, 23)].Should().Be("天皇誕生日");
        h2026[new DateOnly(2026, 3, 20)].Should().Be("春分の日");
        h2026[new DateOnly(2026, 4, 29)].Should().Be("昭和の日");
        h2026[new DateOnly(2026, 5, 3)].Should().Be("憲法記念日");
        h2026[new DateOnly(2026, 5, 4)].Should().Be("みどりの日");
        h2026[new DateOnly(2026, 5, 5)].Should().Be("こどもの日");
        h2026[new DateOnly(2026, 5, 6)].Should().Be("振替休日"); // 5/3(日) の振替
        h2026[new DateOnly(2026, 7, 20)].Should().Be("海の日");
        h2026[new DateOnly(2026, 8, 11)].Should().Be("山の日");
        h2026[new DateOnly(2026, 9, 21)].Should().Be("敬老の日");
        h2026[new DateOnly(2026, 9, 22)].Should().Be("国民の休日"); // 敬老の日(月)と秋分の日(水)の間
        h2026[new DateOnly(2026, 9, 23)].Should().Be("秋分の日");
        h2026[new DateOnly(2026, 10, 12)].Should().Be("スポーツの日");
        h2026[new DateOnly(2026, 11, 3)].Should().Be("文化の日");
        h2026[new DateOnly(2026, 11, 23)].Should().Be("勤労感謝の日");
        h2026.Should().HaveCount(18);
        h2026.ContainsKey(new DateOnly(2026, 9, 24)).Should().BeFalse();

        IReadOnlyDictionary<DateOnly, string> h2027 = JapaneseHolidayCalculator.GetHolidaysForYear(2027);
        h2027[new DateOnly(2027, 1, 1)].Should().Be("元日");
        h2027[new DateOnly(2027, 1, 11)].Should().Be("成人の日");
        h2027[new DateOnly(2027, 2, 11)].Should().Be("建国記念の日");
        h2027[new DateOnly(2027, 2, 23)].Should().Be("天皇誕生日");
        h2027[new DateOnly(2027, 3, 21)].Should().Be("春分の日"); // 日曜
        h2027[new DateOnly(2027, 3, 22)].Should().Be("振替休日"); // 3/21(日) の振替
        h2027[new DateOnly(2027, 7, 19)].Should().Be("海の日");
        h2027[new DateOnly(2027, 8, 11)].Should().Be("山の日");
        h2027[new DateOnly(2027, 9, 20)].Should().Be("敬老の日");
        h2027[new DateOnly(2027, 9, 23)].Should().Be("秋分の日");
        h2027[new DateOnly(2027, 10, 11)].Should().Be("スポーツの日");
        h2027[new DateOnly(2027, 11, 3)].Should().Be("文化の日");
        h2027[new DateOnly(2027, 11, 23)].Should().Be("勤労感謝の日");
        h2027.Should().HaveCount(17);
    }

    /// <summary>
    /// [UT_HOLIDAY_002_SyukujitsuCsvParser_Utf8AndShiftJisAndErrors]
    /// UTF-8 (BOM 有無) および実 Shift_JIS バイト列の取り込み成功と、不正ヘッダー・不正日付・サイズ超過・不正バイト列の拒否を検証します。
    /// </summary>
    [Fact]
    public void UT_HOLIDAY_002_SyukujitsuCsvParser_Utf8AndShiftJisAndErrors()
    {
        // 1) UTF-8 (BOM なし)
        const string utf8Csv = "国民の祝日・休日月日,国民の祝日・休日名称\r\n2026/1/1,元日\r\n2026-09-22,国民の休日\r\n";
        SyukujitsuCsvParseResult utf8Res = SyukujitsuCsvParser.Parse(Encoding.UTF8.GetBytes(utf8Csv));
        utf8Res.IsSuccess.Should().BeTrue();
        utf8Res.DetectedEncoding.Should().Be("UTF-8");
        utf8Res.Entries.Should().HaveCount(2);
        utf8Res.Entries[0].Should().Be(new OfficialCsvHolidayEntry("2026-01-01", "元日"));
        utf8Res.Entries[1].Should().Be(new OfficialCsvHolidayEntry("2026-09-22", "国民の休日"));

        // 2) UTF-8 (BOM あり)
        byte[] bomBytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(utf8Csv)];
        SyukujitsuCsvParseResult bomRes = SyukujitsuCsvParser.Parse(bomBytes);
        bomRes.IsSuccess.Should().BeTrue();
        bomRes.DetectedEncoding.Should().Be("UTF-8");
        bomRes.Entries.Should().HaveCount(2);

        // 3) Shift_JIS (CP932)
        byte[] sjisBytes = Convert.FromBase64String(SampleShiftJisCsvBase64);
        SyukujitsuCsvParseResult sjisRes = SyukujitsuCsvParser.Parse(sjisBytes);
        sjisRes.IsSuccess.Should().BeTrue();
        sjisRes.DetectedEncoding.Should().Be("Shift_JIS");
        sjisRes.Entries.Should().Contain(new OfficialCsvHolidayEntry("2026-02-11", "建国記念の日"));
        sjisRes.Entries.Should().Contain(new OfficialCsvHolidayEntry("2026-09-22", "国民の休日"));
        sjisRes.Entries.Should().Contain(new OfficialCsvHolidayEntry("2026-10-12", "スポーツの日"));
        sjisRes.Entries.Should().Contain(new OfficialCsvHolidayEntry("2026-12-30", "特別テスト祝日"));

        // 4) エラーケース
        SyukujitsuCsvParser.Parse([]).IsSuccess.Should().BeFalse();
        SyukujitsuCsvParser.Parse(new byte[SyukujitsuCsvParser.MaxCsvBytes + 1]).IsSuccess.Should().BeFalse();
        SyukujitsuCsvParser.Parse(Encoding.UTF8.GetBytes("date,name\n2026/1/1,元日\n")).IsSuccess.Should().BeFalse();
        SyukujitsuCsvParser.Parse(Encoding.UTF8.GetBytes("国民の祝日・休日月日,国民の祝日・休日名称\n2026/13/99,不正日\n")).IsSuccess.Should().BeFalse();
        SyukujitsuCsvParser.Parse(Encoding.UTF8.GetBytes("国民の祝日・休日月日,国民の祝日・休日名称\n")).IsSuccess.Should().BeFalse();
        SyukujitsuCsvParser.Parse([0xFF, 0xFE, 0x81]).IsSuccess.Should().BeFalse();
        SyukujitsuCsvParser.Parse([0xEF, 0xBB, 0xBF, 0x81, 0x40]).IsSuccess.Should().BeFalse(); // 不正 UTF-8 BOM 付き
    }

    /// <summary>
    /// [UT_HOLIDAY_003_ThreeLayerPriority_And_YearPreview]
    /// 除外日 &gt; カスタム休日 &gt; 公式 CSV (取り込み済み年のみ) &gt; オフライン自動計算 の優先順位を検証します。
    /// </summary>
    [Fact]
    public void UT_HOLIDAY_003_ThreeLayerPriority_And_YearPreview()
    {
        var data = new HolidayCalendarData(
            OfficialCsvHolidays:
            [
                new OfficialCsvHolidayEntry("2026-01-01", "元日(CSV)"),
                new OfficialCsvHolidayEntry("2026-12-30", "特別CSV祝日"),
            ],
            CustomHolidays:
            [
                new CustomHolidayEntry("2026-12-29", "年末年始休業"),
                new CustomHolidayEntry("2026-12-30", "社内優先休日"),
                new CustomHolidayEntry("2026-11-03", "カスタム上書き文化の日"),
            ],
            ExcludedDates:
            [
                new ExcludedHolidayEntry("2026-01-01", "保守稼働日"),
                new ExcludedHolidayEntry("2026-12-29", "出荷対応日"),
            ]);

        var engine = new JapaneseHolidayEngine(data);

        // 除外日 > カスタム休日 / 公式 CSV
        engine.CheckDate(new DateOnly(2026, 1, 1)).Should().Be(new HolidayCheckResult(false, null, HolidaySource.Excluded));
        engine.CheckDate(new DateOnly(2026, 12, 29)).Should().Be(new HolidayCheckResult(false, null, HolidaySource.Excluded));

        // カスタム休日 > 公式 CSV / 自動計算
        engine.CheckDate(new DateOnly(2026, 12, 30)).Should().Be(new HolidayCheckResult(true, "社内優先休日", HolidaySource.Custom));
        engine.CheckDate(new DateOnly(2026, 11, 3)).Should().Be(new HolidayCheckResult(true, "カスタム上書き文化の日", HolidaySource.Custom));

        // CSV 収録年 (2026) は CSV に載っていない日を非祝日扱い (自動計算へフォールバックしない)
        engine.CheckDate(new DateOnly(2026, 2, 11)).Should().Be(new HolidayCheckResult(false, null, HolidaySource.None));

        // CSV 未収録年 (2027) はオフライン自動計算へフォールバック
        engine.CheckDate(new DateOnly(2027, 2, 11)).Should().Be(new HolidayCheckResult(true, "建国記念の日", HolidaySource.Auto));

        IReadOnlyList<HolidayCalendarEntry> preview2026 = engine.GetYearPreview(2026);
        preview2026.Should().Contain(e => e.Date == new DateOnly(2026, 1, 1) && !e.IsHoliday && e.Source == HolidaySource.Excluded);
        preview2026.Should().Contain(e => e.Date == new DateOnly(2026, 12, 30) && e.IsHoliday && e.Source == HolidaySource.Custom);
        preview2026.Select(e => e.Date).Should().BeInAscendingOrder();
    }

    /// <summary>
    /// [UT_HOLIDAY_004_AccessScheduleEvaluator_HolidayPoliciesAndCompatibility]
    /// 接続許可時間帯の 4 種 <see cref="HolidayPolicy"/> (日跨ぎ含む) および旧 JSON 後方互換性を検証します。
    /// </summary>
    [Fact]
    public void UT_HOLIDAY_004_AccessScheduleEvaluator_HolidayPoliciesAndCompatibility()
    {
        // 2026-09-22 (火) は国民の休日 (JST)
        DateTimeOffset holidayTueDay = new(2026, 9, 22, 10, 0, 0, TimeSpan.FromHours(9));
        DateTimeOffset holidayTueNight = new(2026, 9, 22, 23, 0, 0, TimeSpan.FromHours(9));
        DateTimeOffset normalWedEarly = new(2026, 9, 23, 2, 0, 0, TimeSpan.FromHours(9)); // 2026-09-23 も秋分の日
        DateTimeOffset normalThuEarly = new(2026, 9, 24, 2, 0, 0, TimeSpan.FromHours(9)); // 前日 9/23 は秋分の日

        // 平日 (月〜金) 09:00〜18:00、日曜 (0) 12:00〜14:00
        var weekdayAndSunday = new[]
        {
            new AccessTimeWindow([1, 2, 3, 4, 5], "09:00", "18:00"),
            new AccessTimeWindow([0], "12:00", "14:00"),
        };

        // 1) Normal: 通常曜日 (火曜) 扱い
        var normalSched = new AccessTimeSchedule(true, "Asia/Tokyo", weekdayAndSunday, HolidayPolicy.Normal);
        AccessScheduleEvaluator.IsWithinSchedule(normalSched, holidayTueDay).Should().BeTrue();
        AccessScheduleEvaluator.IsWithinSchedule(normalSched, holidayTueNight).Should().BeFalse();

        // 2) DenyAllDay: 終日拒否
        var denySched = new AccessTimeSchedule(true, "Asia/Tokyo", weekdayAndSunday, HolidayPolicy.DenyAllDay);
        AccessScheduleEvaluator.IsWithinSchedule(denySched, holidayTueDay).Should().BeFalse();

        // 3) TreatAsSunday: 日曜時間帯 (12:00〜14:00) として評価
        var sundaySched = new AccessTimeSchedule(true, "Asia/Tokyo", weekdayAndSunday, HolidayPolicy.TreatAsSunday);
        AccessScheduleEvaluator.IsWithinSchedule(sundaySched, holidayTueDay).Should().BeFalse(); // 10:00 は日曜時間外
        AccessScheduleEvaluator.IsWithinSchedule(sundaySched, new DateTimeOffset(2026, 9, 22, 13, 0, 0, TimeSpan.FromHours(9))).Should().BeTrue();

        // 4) AllowAllDay: 終日許可
        var allowSched = new AccessTimeSchedule(true, "Asia/Tokyo", weekdayAndSunday, HolidayPolicy.AllowAllDay);
        AccessScheduleEvaluator.IsWithinSchedule(allowSched, holidayTueNight).Should().BeTrue();

        // 5) 日跨ぎ (22:00〜06:00) と DenyAllDay: 祝日前日からの尾を止める
        var overnightSched = new AccessTimeSchedule(
            true,
            "Asia/Tokyo",
            [new AccessTimeWindow([1, 2, 3, 4, 5], "22:00", "06:00")],
            HolidayPolicy.DenyAllDay);
        AccessScheduleEvaluator.IsWithinSchedule(overnightSched, normalWedEarly).Should().BeFalse(); // 9/23 当日が祝日
        AccessScheduleEvaluator.IsWithinSchedule(overnightSched, normalThuEarly).Should().BeFalse(); // 前日 9/23 が祝日

        // 6) 旧 JSON (holidayPolicy なし) は Normal で後方互換復元されること
        const string legacyJson = """{"enabled":true,"timeZoneId":"Asia/Tokyo","rules":[{"daysOfWeek":[1,2,3,4,5],"startTime":"09:00","endTime":"18:00"}]}""";
        AccessTimeSchedule? restored = AccessScheduleEvaluator.DeserializeSchedule(legacyJson);
        restored.Should().NotBeNull();
        restored!.HolidayPolicy.Should().Be(HolidayPolicy.Normal);

        // 7) 不正 enum 値はバリデーションで拒否されること
        var invalidSched = new AccessTimeSchedule(true, "Asia/Tokyo", weekdayAndSunday, (HolidayPolicy)99);
        AccessScheduleEvaluator.ValidateSchedule(invalidSched).IsValid.Should().BeFalse();
    }

    /// <summary>
    /// [UT_HOLIDAY_005_ManagementApi_RbacCsvFetchPreviewAndAudit]
    /// 祝日カレンダー管理 API 全 6 エンドポイント・RBAC・CSV アップロード・内閣府手動取得 (Shift_JIS モック)・クリア・監査ログを検証します。
    /// </summary>
    [Fact]
    public async Task UT_HOLIDAY_005_ManagementApi_RbacCsvFetchPreviewAndAudit()
    {
        byte[] sjisBytes = Convert.FromBase64String(SampleShiftJisCsvBase64);
        int fetchMode = 0; // 0: 正常 Shift_JIS, 1: HTTP 500, 2: サイズ超過
        var mockHandler = new StubHttpMessageHandler(_ =>
        {
            return fetchMode switch
            {
                0 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sjisBytes) }),
                1 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)),
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[SyukujitsuCsvParser.MaxCsvBytes + 10]) }),
            };
        });

        await using var fx = await HolidayCalendarTestFixture.CreateAsync(mockHandler);

        // GET summary (Auditor 閲覧可)
        fx.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fx.AuditorToken);
        HttpResponseMessage getRes = await fx.Client.GetAsync("/api/v1/settings/holiday-calendar");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
        HolidayCalendarSummaryDto? initial = await getRes.Content.ReadFromJsonAsync<HolidayCalendarSummaryDto>();
        initial!.HasOfficialCsv.Should().BeFalse();

        // GET preview (Auditor 閲覧可)
        HttpResponseMessage previewRes = await fx.Client.GetAsync("/api/v1/settings/holiday-calendar/preview?year=2026");
        previewRes.StatusCode.Should().Be(HttpStatusCode.OK);
        HolidayCalendarPreviewResponse? prev = await previewRes.Content.ReadFromJsonAsync<HolidayCalendarPreviewResponse>();
        prev!.Items.Should().Contain(i => i.Date == "2026-09-22" && i.Source == HolidaySource.Auto);

        // RBAC: Auditor / Operator の書き込み系は 403
        (await fx.Client.PutAsJsonAsync("/api/v1/settings/holiday-calendar", new HolidayCalendarUpdateRequest())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        fx.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fx.OperatorToken);
        (await fx.Client.PostAsync("/api/v1/settings/holiday-calendar/fetch-cao", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await fx.Client.DeleteAsync("/api/v1/settings/holiday-calendar/csv")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // SuperAdmin: カスタム休日・除外日保存
        fx.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fx.SuperAdminToken);
        HttpResponseMessage putRes = await fx.Client.PutAsJsonAsync(
            "/api/v1/settings/holiday-calendar",
            new HolidayCalendarUpdateRequest(
                CustomHolidays: [new CustomHolidayEntry("2026-12-29", "年末年始休業")],
                ExcludedDates: [new ExcludedHolidayEntry("2026-01-01", "特別保守日")]));
        putRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // SuperAdmin: multipart CSV インポート (UTF-8)
        using (var mp = new MultipartFormDataContent())
        {
            byte[] utf8 = Encoding.UTF8.GetBytes("国民の祝日・休日月日,国民の祝日・休日名称\r\n2026/1/1,元日\r\n2026/5/5,こどもの日\r\n");
            mp.Add(new ByteArrayContent(utf8), "file", "syukujitsu.csv");
            HttpResponseMessage impRes = await fx.Client.PostAsync("/api/v1/settings/holiday-calendar/import-csv", mp);
            impRes.StatusCode.Should().Be(HttpStatusCode.OK);
            HolidayCalendarCsvImportResponse? imp = await impRes.Content.ReadFromJsonAsync<HolidayCalendarCsvImportResponse>();
            imp!.ImportedCount.Should().Be(2);
            imp.DetectedEncoding.Should().Be("UTF-8");
        }

        // SuperAdmin: fetch-cao (Shift_JIS モック正常 / HTTP 500 / サイズ超過)
        fetchMode = 0;
        HttpResponseMessage fetchOk = await fx.Client.PostAsync("/api/v1/settings/holiday-calendar/fetch-cao", null);
        fetchOk.StatusCode.Should().Be(HttpStatusCode.OK);
        HolidayCalendarCsvImportResponse? fetched = await fetchOk.Content.ReadFromJsonAsync<HolidayCalendarCsvImportResponse>();
        fetched!.DetectedEncoding.Should().Be("Shift_JIS");
        fetched.ImportedCount.Should().Be(7);

        fetchMode = 1;
        (await fx.Client.PostAsync("/api/v1/settings/holiday-calendar/fetch-cao", null)).StatusCode.Should().Be(HttpStatusCode.BadGateway);

        fetchMode = 2;
        (await fx.Client.PostAsync("/api/v1/settings/holiday-calendar/fetch-cao", null)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // プレビューで 3 層優先順位確認
        HolidayCalendarPreviewResponse? afterFetch = await fx.Client.GetFromJsonAsync<HolidayCalendarPreviewResponse>("/api/v1/settings/holiday-calendar/preview?year=2026");
        afterFetch!.Items.Should().Contain(i => i.Date == "2026-01-01" && i.Source == HolidaySource.Excluded && !i.IsHoliday);
        afterFetch.Items.Should().Contain(i => i.Date == "2026-12-29" && i.Source == HolidaySource.Custom && i.IsHoliday);
        afterFetch.Items.Should().Contain(i => i.Date == "2026-12-30" && i.Source == HolidaySource.OfficialCsv && i.Name == "特別テスト祝日");

        // CSV クリア後はカスタム休日・除外日を保持しつつ自動計算へ戻る
        HttpResponseMessage delRes = await fx.Client.DeleteAsync("/api/v1/settings/holiday-calendar/csv");
        delRes.StatusCode.Should().Be(HttpStatusCode.OK);
        HolidayCalendarSummaryDto? cleared = await delRes.Content.ReadFromJsonAsync<HolidayCalendarSummaryDto>();
        cleared!.HasOfficialCsv.Should().BeFalse();
        cleared.CustomHolidays.Should().ContainSingle(x => x.Date == "2026-12-29");
        cleared.ExcludedDates.Should().ContainSingle(x => x.Date == "2026-01-01");

        // 監査ログ記録を確認
        using IServiceScope scope = fx.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        string[] actions = await db.AuditLogs.Select(a => a.Action).ToArrayAsync();
        actions.Should().Contain("HOLIDAY_CALENDAR_UPDATED");
        actions.Should().Contain("HOLIDAY_CALENDAR_CSV_IMPORTED");
        actions.Should().Contain("HOLIDAY_CALENDAR_CAO_FETCHED");
        actions.Should().Contain("HOLIDAY_CALENDAR_CSV_CLEARED");
    }

    /// <summary>
    /// [UT_HOLIDAY_006_BackupRestore_ClusterSync_And_Authenticator]
    /// 祝日カレンダー設定が .jfbak バックアップ/リストア・クラスタスナップショット同期で引き継がれ、
    /// <see cref="DbUserAuthenticator"/> の祝日ポリシー判定に反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_HOLIDAY_006_BackupRestore_ClusterSync_And_Authenticator()
    {
        await using var fx = await HolidayCalendarTestFixture.CreateAsync();

        // 1) 祝日カレンダーを設定
        var holidaySvc = fx.App.Services.GetRequiredService<HolidayCalendarService>();
        await holidaySvc.UpdateCustomAndExcludedAsync(
            new HolidayCalendarUpdateRequest(
                CustomHolidays: [new CustomHolidayEntry("2026-12-29", "社内休業")],
                ExcludedDates: [new ExcludedHolidayEntry("2026-01-01", "特別営業")]),
            "superadmin",
            "127.0.0.1");

        // 2) .jfbak エクスポート & DB 初期化後にリストア
        string backupContent;
        using (IServiceScope scope = fx.App.Services.CreateScope())
        {
            var backupSvc = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
            var exp = await backupSvc.ExportAsync(
                new BackupExportRequest("custom", [BackupCategoryIds.ServerSettings], "StrongPass!1234", "StrongPass!1234"),
                "superadmin",
                "127.0.0.1");
            exp.StatusCode.Should().Be(200);
            backupContent = exp.Value!.ContentUtf8;

            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Settings.Where(s => s.Key == HolidayCalendarSettingKeys.Config).ExecuteDeleteAsync();
        }

        await holidaySvc.InitializeFromDatabaseAsync();
        holidaySvc.CheckDate(new DateOnly(2026, 12, 29)).IsHoliday.Should().BeFalse();

        using (IServiceScope scope = fx.App.Services.CreateScope())
        {
            var backupSvc = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
            var res = await backupSvc.RestoreAsync(
                new BackupRestoreRequest(backupContent, "StrongPass!1234", "custom", [BackupCategoryIds.ServerSettings]),
                "superadmin",
                "127.0.0.1");
            res.StatusCode.Should().Be(200);
        }

        holidaySvc.CheckDate(new DateOnly(2026, 12, 29)).Should().Be(new HolidayCheckResult(true, "社内休業", HolidaySource.Custom));
        holidaySvc.CheckDate(new DateOnly(2026, 1, 1)).Should().Be(new HolidayCheckResult(false, null, HolidaySource.Excluded));

        // 3) クラスタスナップショット export -> clear -> apply で同期されること
        BackupRestoreService.ClusterSnapshotDocument snapshot;
        using (IServiceScope scope = fx.App.Services.CreateScope())
        {
            var backupSvc = scope.ServiceProvider.GetRequiredService<BackupRestoreService>();
            snapshot = await backupSvc.ExportClusterSnapshotAsync(new ClusterSyncScope(SyncServerSettings: true));
            snapshot.ServerSettings?.HolidayCalendarJson.Should().Contain("2026-12-29");

            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Settings.Where(s => s.Key == HolidayCalendarSettingKeys.Config).ExecuteDeleteAsync();
            await backupSvc.ApplyClusterSnapshotAsync(snapshot, new ClusterSyncScope(SyncServerSettings: true), "cluster", "192.0.2.1");
        }

        holidaySvc.CheckDate(new DateOnly(2026, 12, 29)).IsHoliday.Should().BeTrue();

        // 4) DbUserAuthenticator がカスタム休日 + DenyAllDay を反映してログインを拒否すること
        var scopeFactory = fx.App.Services.GetRequiredService<IServiceScopeFactory>();
        var hasher = fx.App.Services.GetRequiredService<PasswordHasher>();
        using (IServiceScope scope = fx.App.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var denySchedule = new AccessTimeSchedule(
                Enabled: true,
                TimeZoneId: "Asia/Tokyo",
                Rules: [new AccessTimeWindow([0, 1, 2, 3, 4, 5, 6], "00:00", "24:00")],
                HolidayPolicy: HolidayPolicy.DenyAllDay);

            db.FtpUsers.Add(new FtpUserEntity
            {
                Id = Guid.NewGuid(),
                Username = "holiday-user",
                PasswordHash = hasher.HashPassword("UserPass!123"),
                IsEnabled = true,
                HomeVirtualPath = "/",
                AccessScheduleJson = AccessScheduleEvaluator.SerializeSchedule(denySchedule),
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var fakeTime = new FixedTimeProvider(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.FromHours(9)));
        var authenticator = new DbUserAuthenticator(scopeFactory, hasher, timeProvider: fakeTime, holidayCalendar: holidaySvc);
        var authRes = await authenticator.AuthenticateAsync("holiday-user", "UserPass!123", "192.0.2.10", true);
        authRes.IsSuccess.Should().BeFalse();
        authRes.ErrorCode.Should().Be(ErrorCode.AccessDenied);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class HolidayCalendarTestFixture : IAsyncDisposable
    {
        public required WebApplication App { get; init; }
        public required HttpClient Client { get; init; }
        public required string TempDir { get; init; }
        public required string SuperAdminToken { get; init; }
        public required string OperatorToken { get; init; }
        public required string AuditorToken { get; init; }
        private readonly SqliteConnection _conn;

        private HolidayCalendarTestFixture(SqliteConnection conn) => _conn = conn;

        public static async Task<HolidayCalendarTestFixture> CreateAsync(HttpMessageHandler? httpHandler = null)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-holiday-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            string dbPath = Path.Combine(tempDir, "test.db");
            string connStr = $"Data Source={dbPath}";
            var conn = new SqliteConnection(connStr);
            await conn.OpenAsync();

            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Production",
                ContentRootPath = tempDir,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Logging.Services.AddSingleton<ILoggerProvider>(_ =>
                new TestFileLoggerProvider(nameof(HolidayCalendarTests)));

            builder.Services.AddSingleton(new ManagementHostRuntimeInfo(
                ProductName: "JinraiFTPD",
                HostVersion: "1.6.2",
                DataDirectory: tempDir,
                ServerStartedAtUtc: DateTimeOffset.UtcNow));
            builder.Services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, connStr));
            if (httpHandler is not null)
            {
                builder.Services.AddSingleton(new HolidayCalendarFetchOptions(HttpMessageHandler: httpHandler));
            }
            builder.Services.AddJinraiFtpdManagementApi();

            WebApplication app = builder.Build();
            app.UseJinraiFtpdManagementApi();

            Guid superId = Guid.NewGuid();
            Guid opId = Guid.NewGuid();
            Guid audId = Guid.NewGuid();

            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();

                var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
                db.AdminUsers.AddRange(
                    new AdminUserEntity { Id = superId, Username = "superadmin", PasswordHash = hasher.HashPassword("SuperPass!1234"), Role = ManagementRbac.RoleSuperAdmin },
                    new AdminUserEntity { Id = opId, Username = "op", PasswordHash = hasher.HashPassword("OpPass!123456"), Role = ManagementRbac.RoleOperator },
                    new AdminUserEntity { Id = audId, Username = "aud", PasswordHash = hasher.HashPassword("AudPass!12345"), Role = ManagementRbac.RoleAuditor });
                db.Settings.Add(new SettingEntity
                {
                    Key = "ftp.settings",
                    Value = """{"ftpPort":21,"implicitFtpsPort":990,"managementHttpsPort":8443,"pasvPortMin":50000,"pasvPortMax":50100}""",
                    Generation = 1,
                    RequiresRestart = false,
                });
                await db.SaveChangesAsync();
            }

            await app.Services.GetRequiredService<HolidayCalendarService>().InitializeFromDatabaseAsync();

            var sessionSvc = app.Services.GetRequiredService<ManagementSessionService>();
            string superToken = sessionSvc.CreateSession(superId, "superadmin", ManagementRbac.RoleSuperAdmin).Token;
            string opToken = sessionSvc.CreateSession(opId, "op", ManagementRbac.RoleOperator).Token;
            string audToken = sessionSvc.CreateSession(audId, "aud", ManagementRbac.RoleAuditor).Token;

            await app.StartAsync();
            var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            client.DefaultRequestHeaders.Add("X-Requested-With", "JinraiFTPD");

            return new HolidayCalendarTestFixture(conn)
            {
                App = app,
                Client = client,
                TempDir = tempDir,
                SuperAdminToken = superToken,
                OperatorToken = opToken,
                AuditorToken = audToken,
            };
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.DisposeAsync();
            await _conn.DisposeAsync();
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(TempDir))
                {
                    Directory.Delete(TempDir, recursive: true);
                }
            }
            catch
            {
                // 一時ディレクトリ削除失敗はテスト結果に影響させない
            }
        }
    }
}

