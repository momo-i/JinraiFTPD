// ============================================================================
// ファイル名 : TrafficMetricsCollectorTests.cs
// 機能概要   : TrafficMetricsCollector の 1 秒サンプリング・600 件リングバッファ・seconds フィルタ・履歴 API 応答を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [TrafficMetricsCollectorTests] <see cref="TrafficMetricsCollector"/> の増分レート算出・600 件上限リングバッファ・直近 N 秒取得・API 応答を検証します。
/// </summary>
public sealed class TrafficMetricsCollectorTests
{
    /// <summary>
    /// [UT_TRAFFIC_001_SampleOnce_ComputesBytesPerSecFromCumulativeDeltas]
    /// エンジンの累計送受信バイト数の増分から 1 秒ごとの outBytesPerSec / inBytesPerSec および現在値・累計値が正確に算出されることを検証します。
    /// </summary>
    [Fact]
    public void UT_TRAFFIC_001_SampleOnce_ComputesBytesPerSecFromCumulativeDeltas()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 1, 0, 0, TimeSpan.Zero));
        var telemetry = new DashboardTelemetryService(clock);
        var collector = new TrafficMetricsCollector(telemetry, clock);

        // ベースライン取得（t = 0s）
        telemetry.RecordEngineStatus(1, 0, 1_000, 500, 1024);
        collector.SampleOnce();

        // 1 秒後に送信 +2048 B、受信 +512 B（t = 1s）
        clock.Advance(TimeSpan.FromSeconds(1));
        telemetry.RecordEngineStatus(1, 1, 3_048, 1_012, 1024);
        collector.SampleOnce();

        // さらに 2 秒後に送信 +4096 B、受信 +1024 B（t = 3s → 2048 B/s, 512 B/s）
        clock.Advance(TimeSpan.FromSeconds(2));
        telemetry.RecordEngineStatus(1, 1, 7_144, 2_036, 1024);
        collector.SampleOnce();

        TrafficHistorySnapshot snap = collector.GetHistory(60);
        snap.CurrentOutBytesPerSec.Should().Be(2048);
        snap.CurrentInBytesPerSec.Should().Be(512);
        snap.TotalOutBytes.Should().Be(7_144);
        snap.TotalInBytes.Should().Be(2_036);
        snap.Points.Should().HaveCount(3);
        snap.Points[0].OutBytesPerSec.Should().Be(0);
        snap.Points[0].InBytesPerSec.Should().Be(0);
        snap.Points[1].OutBytesPerSec.Should().Be(2048);
        snap.Points[1].InBytesPerSec.Should().Be(512);
        snap.Points[2].OutBytesPerSec.Should().Be(2048);
        snap.Points[2].InBytesPerSec.Should().Be(512);
    }

    /// <summary>
    /// [UT_TRAFFIC_002_RingBuffer_CapsAt600AndEvictsOldestAndSlicesBySeconds]
    /// 600 件を超えるサンプルを追加した際に古いデータからリングバッファで押し出され、seconds 指定で直近 N 秒分のみ取得できることを検証します。
    /// </summary>
    [Fact]
    public void UT_TRAFFIC_002_RingBuffer_CapsAt600AndEvictsOldestAndSlicesBySeconds()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 2, 0, 0, TimeSpan.Zero));
        var telemetry = new DashboardTelemetryService(clock);
        var collector = new TrafficMetricsCollector(telemetry, clock);

        long totalOut = 0;
        long totalIn = 0;
        for (int i = 0; i < 650; i++)
        {
            if (i > 0)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                totalOut += i * 10L;
                totalIn += i * 5L;
            }

            telemetry.RecordEngineStatus(1, 1, totalOut, totalIn, 2048);
            collector.SampleOnce();
        }

        // 上限 600 件のみ保持され、先頭 50 件が押し出されていること（先頭要素は i = 50 -> Out = 500 B/s）
        TrafficHistorySnapshot all = collector.GetHistory(600);
        all.Points.Should().HaveCount(600);
        all.Points[0].OutBytesPerSec.Should().Be(500);
        all.Points[^1].OutBytesPerSec.Should().Be(6490);

        // seconds 指定で直近 N 件のみ取得でき、範囲外は 60..600 にクランプされること
        TrafficHistorySnapshot last60 = collector.GetHistory(60);
        last60.Points.Should().HaveCount(60);
        last60.Points[0].OutBytesPerSec.Should().Be(5900);
        last60.Points[^1].OutBytesPerSec.Should().Be(6490);

        collector.GetHistory(10).Points.Should().HaveCount(60);
        collector.GetHistory(999).Points.Should().HaveCount(600);
        collector.GetHistory(300).Points.Should().HaveCount(300);
    }

    /// <summary>
    /// [UT_TRAFFIC_003_TrafficHistoryApiEndpoint_Returns200WithExpectedJsonContract]
    /// <c>GET /api/v1/dashboard/traffic-history</c> が認証付き要求に対して 200 OK と規定 JSON スキーマを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_TRAFFIC_003_TrafficHistoryApiEndpoint_Returns200WithExpectedJsonContract()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 8, 3, 0, 0, TimeSpan.Zero));
        var telemetry = new DashboardTelemetryService(clock);
        var collector = new TrafficMetricsCollector(telemetry, clock);

        telemetry.RecordEngineStatus(2, 1, 10_000, 4_000, 4096);
        collector.SampleOnce();
        clock.Advance(TimeSpan.FromSeconds(1));
        telemetry.RecordEngineStatus(2, 1, 18_192, 6_048, 4096);
        collector.SampleOnce();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ConfigureTestLogging("unit-tests");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddSingleton<IDashboardTelemetryService>(telemetry);
        builder.Services.AddSingleton<ITrafficMetricsCollector>(collector);
        builder.Services.AddJinraiFtpdManagementApi();
        // タイマーによる非同期上書き競合を防ぎ決定論的に検証するためサンプラー HostedService は除外する
        foreach (ServiceDescriptor desc in builder.Services
            .Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService)
                && d.ImplementationType == typeof(JinraiFTPD.Management.Api.Services.TrafficMetricsSamplerHostedService))
            .ToArray())
        {
            builder.Services.Remove(desc);
        }

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        app.UseJinraiFtpdManagementApi();
        await app.StartAsync();

        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string token = sessions.CreateSession(Guid.CreateVersion7(), "auditor", "Auditor").Token;

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            using var unauthResp = await http.GetAsync("/api/v1/dashboard/traffic-history?seconds=120");
            unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/dashboard/traffic-history?seconds=120");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using HttpResponseMessage resp = await http.SendAsync(req);

            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            TrafficHistoryResponseDto? payload = await resp.Content.ReadFromJsonAsync<TrafficHistoryResponseDto>();
            payload.Should().NotBeNull();
            payload!.CurrentOutBytesPerSec.Should().Be(8_192);
            payload.CurrentInBytesPerSec.Should().Be(2_048);
            payload.TotalOutBytes.Should().Be(18_192);
            payload.TotalInBytes.Should().Be(6_048);
            payload.Points.Should().HaveCountGreaterThanOrEqualTo(2);
            payload.Points.Should().Contain(p => p.OutBytesPerSec == 8_192 && p.InBytesPerSec == 2_048);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}

