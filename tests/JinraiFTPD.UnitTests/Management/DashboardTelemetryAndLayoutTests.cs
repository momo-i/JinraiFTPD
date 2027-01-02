// ============================================================================
// ファイル名 : DashboardTelemetryAndLayoutTests.cs
// 機能概要   : UT-020〜024 / IT-012 ダッシュボード CPU・メモリ分離、ストレージ重複排除・Linux mountinfo フィルタ・手動除外・動的レイアウト検証
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-03
// ============================================================================

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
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
/// [DashboardTelemetryAndLayoutTests] v1.10.0 Phase 1 のテレメトリ・ストレージ容量・動的レイアウト機能の単体/結合テスト群。
/// </summary>
public sealed class DashboardTelemetryAndLayoutTests
{
    private sealed class FakeTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class FakeHostResourceProbe(HostResourceRawSample initial) : IHostResourceProbe
    {
        public HostResourceRawSample Current { get; set; } = initial;

        public HostResourceRawSample CaptureSample() => Current;
    }

    private sealed class FakeStorageVolumeProbe : IStorageVolumeProbe
    {
        public List<RawPhysicalDriveSample> PhysicalDrives { get; set; } = [];
        public int EnumerateCallCount { get; private set; }
        public int PathProbeCallCount { get; private set; }
        public Func<string, bool, CancellationToken, Task<RawPathCapacitySample>>? PathHandler { get; set; }

        public IReadOnlyList<RawPhysicalDriveSample> EnumeratePhysicalDrives()
        {
            EnumerateCallCount++;
            return PhysicalDrives;
        }

        public Task<RawPathCapacitySample> QueryPathCapacityAsync(string physicalPath, bool isNetworkTarget, CancellationToken ct)
        {
            PathProbeCallCount++;
            return PathHandler is not null
                ? PathHandler(physicalPath, isNetworkTarget, ct)
                : Task.FromResult(new RawPathCapacitySample(true, 1000, 400));
        }
    }

    /// <summary>
    /// [UT_020_SystemTelemetry_SeparatesHostAndEngineCpuMemory_AndAggregatesCombined]
    /// ホスト・C# Host・Rust Engine の CPU/メモリが個別に算出・合算され、Engine 切断時に 0 へ戻ることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_020_SystemTelemetry_SeparatesHostAndEngineCpuMemory_AndAggregatesCombined()
    {
        await using SqliteConnection conn = new("DataSource=:memory:");
        await conn.OpenAsync();
        DbContextOptions<JinraiFtpdDbContext> dbOpts = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
            .UseSqlite(conn).Options;
        await using var db = new JinraiFtpdDbContext(dbOpts);
        await db.Database.EnsureCreatedAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
        var telemetry = new DashboardTelemetryService(clock);
        var hostProbe = new FakeHostResourceProbe(new HostResourceRawSample(
            SystemActiveTicks: 1_000,
            SystemTotalTicks: 10_000,
            MemoryTotalBytes: 10_000_000_000L,
            MemoryAvailableBytes: 6_000_000_000L,
            HostPid: 1111,
            HostProcessCpuTimeMs: 1_000,
            HostProcessMemoryBytes: 500_000_000L));

        var svc = new SystemTelemetryService(hostProbe, telemetry, clock);

        // 1 回目のベースラインサンプル
        telemetry.RecordEngineStatus(1, 0, 0, 0, memoryRssBytes: 200_000_000L, processCpuTimeMs: 500, processPid: 2222);
        _ = await svc.GetTelemetryAsync(db);

        // 10 秒経過後の 2 回目サンプル
        clock.Advance(TimeSpan.FromSeconds(10));
        int cpuCount = Math.Max(1, Environment.ProcessorCount);
        double hostDeltaMs = 1_000 * cpuCount; // ホストプロセス 10%
        double engineDeltaMs = 500 * cpuCount; // エンジンプロセス 5%
        telemetry.RecordEngineStatus(
            1, 0, 1024, 2048,
            memoryRssBytes: 250_000_000L,
            processCpuTimeMs: (long)(500 + engineDeltaMs),
            processPid: 2222);
        hostProbe.Current = new HostResourceRawSample(
            SystemActiveTicks: 3_500,  // +2500
            SystemTotalTicks: 20_000,  // +10000 => 25.0%
            MemoryTotalBytes: 10_000_000_000L,
            MemoryAvailableBytes: 5_000_000_000L, // used 50.0%
            HostPid: 1111,
            HostProcessCpuTimeMs: 1_000 + hostDeltaMs,
            HostProcessMemoryBytes: 550_000_000L);

        SystemTelemetryResponse res = await svc.GetTelemetryAsync(db);

        res.Host.CpuUsagePercent.Should().Be(25.0);
        res.Host.MemoryUsagePercent.Should().Be(50.0);
        res.Host.MemoryUsedBytes.Should().Be(5_000_000_000L);

        res.Process.Host.Pid.Should().Be(1111);
        res.Process.Host.CpuUsagePercent.Should().Be(10.0);
        res.Process.Host.MemoryBytes.Should().Be(550_000_000L);

        res.Process.Engine.Connected.Should().BeTrue();
        res.Process.Engine.Pid.Should().Be(2222);
        res.Process.Engine.CpuUsagePercent.Should().Be(5.0);
        res.Process.Engine.MemoryBytes.Should().Be(250_000_000L);

        res.Process.Combined.CpuUsagePercent.Should().Be(15.0);
        res.Process.Combined.MemoryBytes.Should().Be(800_000_000L);
        res.Process.Combined.MemoryUsagePercentOfHost.Should().Be(8.0);

        // エンジン切断後は Engine 値が 0 へリセットされ、合算値から除外されること
        telemetry.RecordEngineDisconnected("engine-01");
        SystemTelemetryResponse disconnected = await svc.GetTelemetryAsync(db);
        disconnected.Process.Engine.Connected.Should().BeFalse();
        disconnected.Process.Engine.CpuUsagePercent.Should().Be(0);
        disconnected.Process.Engine.MemoryBytes.Should().Be(0);
        disconnected.Process.Combined.MemoryBytes.Should().Be(550_000_000L);
    }

    /// <summary>
    /// [UT_021_StorageTelemetry_DeduplicatesPhysicalDrives_Caches60s_AndEnforcesSmb3sTimeout]
    /// 物理ドライブ重複排除、60 秒キャッシュと強制再計測、SMB/UNC タイムアウト隔離および機密/スタック非漏洩を検証します。
    /// </summary>
    [Fact]
    public async Task UT_021_StorageTelemetry_DeduplicatesPhysicalDrives_Caches60s_AndEnforcesSmb3sTimeout()
    {
        await using SqliteConnection conn = new("DataSource=:memory:");
        await conn.OpenAsync();
        DbContextOptions<JinraiFtpdDbContext> dbOpts = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
            .UseSqlite(conn).Options;
        await using var db = new JinraiFtpdDbContext(dbOpts);
        await db.Database.EnsureCreatedAsync();

        string rootKey = OperatingSystem.IsWindows() ? @"C:\" : "/";
        string dupKey = OperatingSystem.IsWindows() ? @"c:\" : "/";
        string localTarget = OperatingSystem.IsWindows() ? @"C:\ftproot" : "/srv/ftproot";
        string smbTarget = @"\\slow-nas.example.local\share";

        db.Mounts.AddRange(
            new MountEntity { VirtualPath = "/local", ProviderType = "Local", ProviderConfigEnc = localTarget, IsEnabled = true },
            new MountEntity { VirtualPath = "/slow-smb", ProviderType = "Local", ProviderConfigEnc = smbTarget, IsEnabled = true },
            new MountEntity { VirtualPath = "/secret-url", ProviderType = "Local", ProviderConfigEnc = "smb://user:SuperSecretPass@nas.local/pub", IsEnabled = true });
        await db.SaveChangesAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));
        var probe = new FakeStorageVolumeProbe
        {
            PhysicalDrives =
            [
                new RawPhysicalDriveSample(rootKey, "System", "NTFS", "Fixed", 1_000_000, 250_000, true),
                new RawPhysicalDriveSample(dupKey, "SystemDup", "NTFS", "Fixed", 1_000_000, 250_000, true),
            ],
            PathHandler = async (path, isNet, ct) =>
            {
                if (path.Contains("slow-nas", StringComparison.OrdinalIgnoreCase))
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                    return new RawPathCapacitySample(true, 1000, 500);
                }

                if (path.Contains("SuperSecretPass", StringComparison.Ordinal))
                {
                    throw new IOException("Exception stack at JinraiFTPD.SecretToken=xyz");
                }

                return new RawPathCapacitySample(true, 2_000_000, 500_000);
            },
        };

        var svc = new StorageTelemetryService(probe, clock);
        var sw = Stopwatch.StartNew();
        StorageTelemetryResponse first = await svc.GetStorageTelemetryAsync(db, forceRefresh: false);
        sw.Stop();

        first.FromCache.Should().BeFalse();
        first.CacheSeconds.Should().Be(60);
        first.SmbTimeoutSeconds.Should().Be(3);
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(6)); // 既定 3 秒タイムアウトで 10 秒待機せず復帰
        first.PhysicalDrives.Should().HaveCount(1);
        first.PhysicalDrives[0].UsagePercent.Should().Be(75.0);

        VfsMountStorageTelemetryDto localRes = first.VfsMounts.Single(m => m.VirtualPath == "/local");
        localRes.Reachable.Should().BeTrue();
        localRes.StorageKind.Should().Be("Local");
        localRes.UsagePercent.Should().Be(75.0);

        VfsMountStorageTelemetryDto slowRes = first.VfsMounts.Single(m => m.VirtualPath == "/slow-smb");
        slowRes.Reachable.Should().BeFalse();
        slowRes.Status.Should().Be("TIMEOUT");
        slowRes.ErrorCode.Should().Be("TIMEOUT");

        VfsMountStorageTelemetryDto secretRes = first.VfsMounts.Single(m => m.VirtualPath == "/secret-url");
        secretRes.Reachable.Should().BeFalse();
        secretRes.TargetDisplay.Should().NotContain("SuperSecretPass");
        secretRes.ErrorMessage.Should().NotContain("Exception").And.NotContain("SecretToken");

        // 60 秒以内はキャッシュヒットし、再計測されないこと
        int countAfterFirst = probe.EnumerateCallCount;
        clock.Advance(TimeSpan.FromSeconds(30));
        StorageTelemetryResponse cached = await svc.GetStorageTelemetryAsync(db, forceRefresh: false);
        cached.FromCache.Should().BeTrue();
        probe.EnumerateCallCount.Should().Be(countAfterFirst);

        // forceRefresh=true のときはキャッシュをバイパスすること
        StorageTelemetryResponse refreshed = await svc.GetStorageTelemetryAsync(db, forceRefresh: true);
        refreshed.FromCache.Should().BeFalse();
        probe.EnumerateCallCount.Should().Be(countAfterFirst + 1);
    }

    /// <summary>
    /// [UT_022_DashboardLayout_PersistsNormalizes_IgnoresUnknown_AutoFillsMissing_FallsBackOnCorruptJson_AndBacksUp]
    /// 動的レイアウトの保存・未知 ID 無視・欠損ウィジェット補完・破損 JSON フォールバック・初期化・.jfbak バックアップ整合を検証します。
    /// </summary>
    [Fact]
    public async Task UT_022_DashboardLayout_PersistsNormalizes_IgnoresUnknown_AutoFillsMissing_FallsBackOnCorruptJson_AndBacksUp()
    {
        await using SqliteConnection conn = new("DataSource=:memory:");
        await conn.OpenAsync();
        DbContextOptions<JinraiFtpdDbContext> dbOpts = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
            .UseSqlite(conn).Options;
        await using var db = new JinraiFtpdDbContext(dbOpts);
        await db.Database.EnsureCreatedAsync();

        var layoutSvc = new DashboardLayoutService();

        // 未保存時は既定レイアウト
        DashboardLayoutDto initial = await layoutSvc.GetLayoutAsync(db);
        initial.SchemaVersion.Should().Be(1);
        initial.Widgets.Select(w => w.Id).Should().Equal(DashboardLayoutService.DefaultWidgetIds);

        // 未知 ID は無視され、省略された既定ウィジェットは末尾に visible=true で補完されること
        DashboardLayoutDto saved = await layoutSvc.SaveLayoutAsync(db, new DashboardLayoutUpdateRequest(
            SchemaVersion: 1,
            Widgets:
            [
                new DashboardLayoutWidgetDto("system-log", Visible: false, Order: 10),
                new DashboardLayoutWidgetDto("unknown-legacy-card", Visible: true, Order: 0),
                new DashboardLayoutWidgetDto("storage-capacity", Visible: true, Order: 1),
            ]));
        saved.Widgets.Select(w => w.Id).Should().NotContain("unknown-legacy-card");
        saved.Widgets[0].Id.Should().Be("storage-capacity");
        saved.Widgets[1].Id.Should().Be("system-log");
        saved.Widgets[1].Visible.Should().BeFalse();
        saved.Widgets.Should().HaveCount(DashboardLayoutService.DefaultWidgetIds.Count);
        saved.Widgets.Where(w => w.Id != "system-log").Should().OnlyContain(w => w.Visible);

        // .jfbak エクスポート/リストアで dashboard.layout.json が保持されること
        string tempKeyDir = Path.Combine(Path.GetTempPath(), $"jinrai-ut022-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempKeyDir);
        try
        {
            var protector = new CertificateSecretProtector(new ManagementHostRuntimeInfo(
                "JinraiFTPD", "1.9.6", tempKeyDir, DateTimeOffset.UtcNow));
            var backupSvc = new BackupRestoreService(
                db,
                protector,
                new FakeAuditLogService(),
                new ManagementAccessControlService(),
                new AccountLockoutPolicyService(),
                new ManagementSessionService(),
                TimeProvider.System);

            var exported = await backupSvc.ExportAsync(
                new BackupExportRequest("custom", [BackupCategoryIds.ServerSettings], "StrongPass!1234", "StrongPass!1234"),
                "superadmin", "127.0.0.1");
            exported.StatusCode.Should().Be(200);
            exported.Value.Should().NotBeNull();

            // 破損 JSON に差し替えても安全に既定レイアウトへフォールバックすること
            SettingEntity row = await db.Settings.SingleAsync(s => s.Key == DashboardLayoutService.SettingsKey);
            row.Value = "{not-valid-json";
            await db.SaveChangesAsync();

            DashboardLayoutDto fallback = await layoutSvc.GetLayoutAsync(db);
            fallback.Widgets.Select(w => w.Id).Should().Equal(DashboardLayoutService.DefaultWidgetIds);

            // リストア後に元のレイアウトが復元されること
            var restored = await backupSvc.RestoreAsync(
                new BackupRestoreRequest(exported.Value!.ContentUtf8, "StrongPass!1234", "custom", [BackupCategoryIds.ServerSettings]),
                "superadmin", "127.0.0.1");
            restored.StatusCode.Should().Be(200);

            DashboardLayoutDto afterRestore = await layoutSvc.GetLayoutAsync(db);
            afterRestore.Widgets[0].Id.Should().Be("storage-capacity");
            afterRestore.Widgets[1].Id.Should().Be("system-log");
            afterRestore.Widgets[1].Visible.Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(tempKeyDir))
            {
                Directory.Delete(tempKeyDir, recursive: true);
            }
        }

        // Reset で既定配置へ戻ること
        DashboardLayoutDto reset = await layoutSvc.ResetLayoutAsync(db);
        reset.Widgets.Select(w => w.Id).Should().Equal(DashboardLayoutService.DefaultWidgetIds);
        (await db.Settings.AnyAsync(s => s.Key == DashboardLayoutService.SettingsKey)).Should().BeFalse();
    }

    /// <summary>
    /// [IT_012_TelemetryStorageAndLayoutEndpoints_EnforceAuditorRbac_AndSeparateStorageProbing]
    /// 5 つの新エンドポイントが未認証を 401 で拒否し、Auditor 権限で 200 を返し、CPU/メモリ API がストレージ探索を呼ばないことを検証します。
    /// </summary>
    [Fact]
    public async Task IT_012_TelemetryStorageAndLayoutEndpoints_EnforceAuditorRbac_AndSeparateStorageProbing()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-it012-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "test.db");
        string connStr = $"Data Source={dbPath}";
        var storageProbe = new FakeStorageVolumeProbe
        {
            PhysicalDrives =
            [
                new RawPhysicalDriveSample(OperatingSystem.IsWindows() ? @"C:\" : "/", "System", "NTFS", "Fixed", 10_000, 4_000, true),
            ],
        };

        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ContentRootPath = tempDir,
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Logging.Services.AddSingleton<ILoggerProvider>(_ =>
            new TestFileLoggerProvider(nameof(DashboardTelemetryAndLayoutTests)));

        builder.Services.AddSingleton(new ManagementHostRuntimeInfo(
            "JinraiFTPD", "1.9.6", tempDir, DateTimeOffset.UtcNow));
        builder.Services.AddJinraiFtpdPersistence(new DatabaseOptions(DatabaseProvider.Sqlite, connStr));
        builder.Services.AddSingleton<IStorageVolumeProbe>(storageProbe);
        builder.Services.AddJinraiFtpdManagementApi();

        WebApplication app = builder.Build();
        app.UseJinraiFtpdManagementApi();

        Guid audId = Guid.NewGuid();
        try
        {
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
                var hasher = scope.ServiceProvider.GetRequiredService<PasswordHasher>();
                db.AdminUsers.Add(new AdminUserEntity
                {
                    Id = audId,
                    Username = "aud",
                    PasswordHash = hasher.HashPassword("AudPass!12345"),
                    Role = ManagementRbac.RoleAuditor,
                });
                await db.SaveChangesAsync();
            }

            string audToken = app.Services.GetRequiredService<ManagementSessionService>()
                .CreateSession(audId, "aud", ManagementRbac.RoleAuditor).Token;
            await app.StartAsync();

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            client.DefaultRequestHeaders.Add("X-Requested-With", "JinraiFTPD");

            // 未認証は 401
            (await client.GetAsync("/api/v1/system/telemetry")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.GetAsync("/api/v1/system/telemetry/storage")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.GetAsync("/api/v1/dashboard/layout")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.PutAsJsonAsync("/api/v1/dashboard/layout", DashboardLayoutService.CreateDefaultLayout()))
                .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.DeleteAsync("/api/v1/dashboard/layout")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", audToken);

            // 軽量テレメトリ API がストレージ探索を呼ばないこと
            HttpResponseMessage telResp = await client.GetAsync("/api/v1/system/telemetry");
            telResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string telJson = await telResp.Content.ReadAsStringAsync();
            telJson.Should().NotContain("Exception").And.NotContain("password");
            storageProbe.EnumerateCallCount.Should().Be(0);
            storageProbe.PathProbeCallCount.Should().Be(0);

            // ストレージ容量 API
            HttpResponseMessage storageResp = await client.GetAsync("/api/v1/system/telemetry/storage");
            storageResp.StatusCode.Should().Be(HttpStatusCode.OK);
            string storageJson = await storageResp.Content.ReadAsStringAsync();
            storageJson.Should().NotContain("Exception").And.NotContain("password");
            storageProbe.EnumerateCallCount.Should().Be(1);

            // レイアウト GET / PUT / DELETE
            HttpResponseMessage getLayout = await client.GetAsync("/api/v1/dashboard/layout");
            getLayout.StatusCode.Should().Be(HttpStatusCode.OK);

            var customPayload = new DashboardLayoutUpdateRequest(1, [new DashboardLayoutWidgetDto("system-log", false, 0)]);
            HttpResponseMessage putLayout = await client.PutAsJsonAsync("/api/v1/dashboard/layout", customPayload);
            putLayout.StatusCode.Should().Be(HttpStatusCode.OK);
            DashboardLayoutDto? saved = await putLayout.Content.ReadFromJsonAsync<DashboardLayoutDto>();
            saved.Should().NotBeNull();
            saved!.Widgets[0].Id.Should().Be("system-log");
            saved.Widgets[0].Visible.Should().BeFalse();

            HttpResponseMessage delLayout = await client.DeleteAsync("/api/v1/dashboard/layout");
            delLayout.StatusCode.Should().Be(HttpStatusCode.OK);
            DashboardLayoutDto? reset = await delLayout.Content.ReadFromJsonAsync<DashboardLayoutDto>();
            reset.Should().NotBeNull();
            reset!.Widgets[0].Id.Should().Be(DashboardLayoutService.DefaultWidgetIds[0]);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore temp cleanup */ }
            }
        }
    }

    /// <summary>
    /// [UT_023_LinuxMountInfo_ExcludesSingleFileBindAndPseudoMounts_AndDeduplicatesBtrfsSubvolumes]
    /// Linux <c>/proc/self/mountinfo</c> 解析で、単一ファイル bind mount・疑似/仮想/ネットワーク FS・chroot 配下・同一 major:minor のサブパス bind mount が除外され、
    /// Btrfs サブボリューム（同一 <c>major:minor</c>）が <c>/</c> 優先で重複排除されることを検証します。
    /// </summary>
    [Fact]
    public void UT_023_LinuxMountInfo_ExcludesSingleFileBindAndPseudoMounts_AndDeduplicatesBtrfsSubvolumes()
    {
        const string mountInfo = """
            22 28 0:21 / /proc rw,nosuid,nodev,noexec,relatime shared:14 - proc proc rw
            23 28 0:22 / /sys rw,nosuid,nodev,noexec,relatime shared:15 - sysfs sysfs rw
            24 28 0:23 / /run rw,nosuid,nodev shared:16 - tmpfs tmpfs rw
            25 28 0:24 / /dev/shm rw,nosuid,nodev shared:17 - tmpfs tmpfs rw
            26 28 0:30 / /mnt/nas rw,relatime shared:18 - cifs //nas/share rw
            27 28 0:31 / /snap/core/1 ro,nodev,relatime shared:19 - squashfs /dev/loop0 ro
            28 1 259:2 / / rw,relatime shared:1 - ext4 /dev/nvme0n1p2 rw
            29 28 259:2 /etc/resolv.conf /var/spool/postfix/etc/resolv.conf rw,relatime - ext4 /dev/nvme0n1p2 rw
            30 28 259:2 /srv/data /var/lib/chroot/data rw,relatime - ext4 /dev/nvme0n1p2 rw
            31 28 259:2 /home/user /var/www/bind-sub rw,relatime - ext4 /dev/nvme0n1p2 rw
            32 28 0:35 /@ /data rw,relatime shared:20 - btrfs /dev/sda1 rw,subvol=/@
            33 28 0:35 /@var /data/var rw,relatime shared:21 - btrfs /dev/sda1 rw,subvol=/@var
            34 28 8:16 / /backup\040disk rw,relatime shared:22 - ext4 /dev/sdb1 rw
            35 28 259:2 /etc/hosts /mnt/single-file.conf ro,relatime - ext4 /dev/nvme0n1p2 rw
            """;

        IReadOnlyList<LinuxMountInfoEntry> entries = OsStorageVolumeProbe.ParseLinuxMountInfo(mountInfo);
        entries.Should().NotBeEmpty();

        var nonDirs = new HashSet<string>(StringComparer.Ordinal)
        {
            "/var/spool/postfix/etc/resolv.conf",
            "/mnt/single-file.conf",
        };

        IReadOnlyList<RawPhysicalDriveSample> drives = OsStorageVolumeProbe.FilterAndDeduplicateLinuxMounts(
            entries,
            isDirectoryPredicate: path => !nonDirs.Contains(path),
            capacityReader: path => path switch
            {
                "/" => new RawPathCapacitySample(true, 100_000, 40_000),
                "/data" => new RawPathCapacitySample(true, 500_000, 200_000),
                "/backup disk" => new RawPathCapacitySample(true, 800_000, 600_000),
                _ => new RawPathCapacitySample(true, 100_000, 40_000),
            });

        drives.Select(d => d.DriveKey).Should().Equal("/", "/backup disk", "/data");
        RawPhysicalDriveSample btrfs = drives.Single(d => d.DriveKey == "/data");
        btrfs.Label.Should().Be("/data (/data, /data/var)");
        btrfs.FileSystem.Should().Be("btrfs");

        drives.Select(d => d.DriveKey).Should().NotContain(p => p.Contains("resolv.conf", StringComparison.Ordinal));
        drives.Select(d => d.DriveKey).Should().NotContain(p => p.Contains("single-file.conf", StringComparison.Ordinal));
        drives.Select(d => d.DriveKey).Should().NotContain(p => p.Contains("chroot", StringComparison.Ordinal));
        drives.Select(d => d.DriveKey).Should().NotContain("/var/www/bind-sub");
        drives.Select(d => d.DriveKey).Should().NotContain("/mnt/nas");
        drives.Select(d => d.DriveKey).Should().NotContain("/snap/core/1");
    }

    /// <summary>
    /// [UT_024_DashboardLayout_IgnoredStorageMounts_PersistsRestoresHandlesCorruptAndResets]
    /// <c>dashboard.layout.json</c> の <c>ignoredStorageMounts</c> が保存・復元・null 時保持・不正型フォールバック・重複排除・リセットを正しく処理することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_024_DashboardLayout_IgnoredStorageMounts_PersistsRestoresHandlesCorruptAndResets()
    {
        await using SqliteConnection conn = new("DataSource=:memory:");
        await conn.OpenAsync();
        DbContextOptions<JinraiFtpdDbContext> dbOpts = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
            .UseSqlite(conn).Options;
        await using var db = new JinraiFtpdDbContext(dbOpts);
        await db.Database.EnsureCreatedAsync();

        var layoutSvc = new DashboardLayoutService();

        // 既定は空配列
        DashboardLayoutDto initial = await layoutSvc.GetLayoutAsync(db);
        initial.IgnoredStorageMounts.Should().NotBeNull();
        initial.IgnoredStorageMounts.Should().BeEmpty();

        // 正規化（トリム・空文字除外・重複排除）して保存
        DashboardLayoutDto saved = await layoutSvc.SaveLayoutAsync(db, new DashboardLayoutUpdateRequest(
            SchemaVersion: 1,
            Widgets: [new DashboardLayoutWidgetDto("system-log", false, 0)],
            IgnoredStorageMounts: [" /mnt/tmp ", "", "   ", "/mnt/tmp", "/var/lib/snap"]));
        saved.IgnoredStorageMounts.Should().Equal("/mnt/tmp", "/var/lib/snap");

        // IgnoredStorageMounts を null（省略）で保存した場合は既存一覧が保持されること
        DashboardLayoutDto kept = await layoutSvc.SaveLayoutAsync(db, new DashboardLayoutUpdateRequest(
            SchemaVersion: 1,
            Widgets: [new DashboardLayoutWidgetDto("system-log", true, 0)],
            IgnoredStorageMounts: null));
        kept.IgnoredStorageMounts.Should().Equal("/mnt/tmp", "/var/lib/snap");
        kept.Widgets.Single(w => w.Id == "system-log").Visible.Should().BeTrue();

        // JSON 内の ignoredStorageMounts が不正型でもウィジェット設定を失わず空配列へフォールバックすること
        const string corruptIgnoredJson = """
            {
              "schemaVersion": 1,
              "widgets": [ { "id": "storage-capacity", "visible": false, "order": 0 } ],
              "ignoredStorageMounts": "not-an-array"
            }
            """;
        DashboardLayoutDto recovered = DashboardLayoutService.NormalizeFromJson(corruptIgnoredJson, out bool fellBack);
        fellBack.Should().BeFalse();
        recovered.Widgets[0].Id.Should().Be("storage-capacity");
        recovered.Widgets[0].Visible.Should().BeFalse();
        recovered.IgnoredStorageMounts.Should().BeEmpty();

        // 明示的な空配列で全解除できること
        DashboardLayoutDto cleared = await layoutSvc.SaveLayoutAsync(db, new DashboardLayoutUpdateRequest(
            SchemaVersion: 1,
            Widgets: [new DashboardLayoutWidgetDto("system-log", true, 0)],
            IgnoredStorageMounts: []));
        cleared.IgnoredStorageMounts.Should().BeEmpty();

        // リセットで空配列になること
        await layoutSvc.SaveLayoutAsync(db, new DashboardLayoutUpdateRequest(
            SchemaVersion: 1,
            Widgets: [],
            IgnoredStorageMounts: ["/mnt/extra"]));
        DashboardLayoutDto reset = await layoutSvc.ResetLayoutAsync(db);
        reset.IgnoredStorageMounts.Should().BeEmpty();
        reset.Widgets.Select(w => w.Id).Should().Equal(DashboardLayoutService.DefaultWidgetIds);
    }

    private sealed class FakeAuditLogService : IAuditLogService
    {
        public Task RecordAsync(AuditLogEntryInput entry, CancellationToken ct = default) => Task.CompletedTask;

        public Task<VfsResult<bool>> VerifyIntegrityAsync(CancellationToken ct = default) =>
            Task.FromResult(VfsResult<bool>.Success(true));
    }
}
