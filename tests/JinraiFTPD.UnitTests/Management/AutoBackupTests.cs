// ============================================================================
// ファイル名 : AutoBackupTests.cs
// 機能概要   : SCR-044 定期自動バックアップ・80% 容量チェック・世代削除・ページ分割一覧・パストラバーサル拒否・保存済みパスフレーズ復元を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.Concurrent;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [AutoBackupTests] <see cref="AutoBackupService"/> および <see cref="AutoBackupSchedulerHostedService"/> の動作を検証します。
/// </summary>
public sealed class AutoBackupTests
{
    /// <summary>
    /// [UT_AUTOBACKUP_001_DriveCapacityCheck_Allows79Point9PercentAndBlocks80PercentWithNotification]
    /// 保存先ドライブ使用率が 79.9% ならバックアップを許可し、80.0% 以上なら HTTP 507 で中断して監査ログおよびイベント通知を発火することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_AUTOBACKUP_001_DriveCapacityCheck_Allows79Point9PercentAndBlocks80PercentWithNotification()
    {
        await using TestAutoBackupEnv env = await TestAutoBackupEnv.CreateAsync();
        await SeedAdminAsync(env.Db, "super_auto");

        const string passphrase = "AutoBackupPass#2026";
        AdminOperationResult<AutoBackupSettingsResponse> saveRes = await env.AutoService.UpdateSettingsAsync(
            new AutoBackupSettingsUpdateRequest(
                Enabled: true,
                ScheduleFrequency: "Daily",
                DayOfWeek: 0,
                TimeOfDay: "04:00",
                BackupDirectory: env.AutoDir,
                Mode: "all",
                Categories: null,
                Passphrase: passphrase,
                ConfirmPassphrase: passphrase,
                RetentionDays: 30,
                KeepAtLeastOne: true),
            actorId: "super_auto",
            sourceIp: "127.0.0.1");
        saveRes.StatusCode.Should().Be(StatusCodes.Status200OK);

        // 1) 使用率 79.9% (799 / 1000 GB) -> バックアップ許可＆ファイル生成
        env.DriveChecker.Snapshot = new DriveCapacitySnapshot(
            IsAvailable: true,
            DriveName: "D:\\",
            TotalBytes: 1_000_000_000_000L,
            AvailableFreeBytes: 201_000_000_000L,
            UsagePercent: 79.9);

        AdminOperationResult<AutoBackupRunResponse> okRes = await env.AutoService.RunBackupNowAsync(
            isManualTrigger: true,
            actorId: "super_auto",
            sourceIp: "127.0.0.1");
        okRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        okRes.Value.Should().NotBeNull();
        File.Exists(Path.Combine(env.AutoDir, okRes.Value!.FileName)).Should().BeTrue();
        env.Notifications.PublishedEvents.Should().BeEmpty();

        // 2) 使用率 80.0% (800 / 1000 GB) -> HTTP 507 で中断・ファイル非生成・通知発火
        env.DriveChecker.Snapshot = new DriveCapacitySnapshot(
            IsAvailable: true,
            DriveName: "D:\\",
            TotalBytes: 1_000_000_000_000L,
            AvailableFreeBytes: 200_000_000_000L,
            UsagePercent: 80.0);

        int countBefore = Directory.GetFiles(env.AutoDir, "*.jfbak").Length;
        AdminOperationResult<AutoBackupRunResponse> blockedRes = await env.AutoService.RunBackupNowAsync(
            isManualTrigger: false,
            actorId: "system-scheduler",
            sourceIp: "127.0.0.1");

        blockedRes.StatusCode.Should().Be(StatusCodes.Status507InsufficientStorage);
        blockedRes.Errors.Should().Contain(e => e.Contains("80%", StringComparison.Ordinal) && e.Contains("80.0%", StringComparison.Ordinal));
        Directory.GetFiles(env.AutoDir, "*.jfbak").Length.Should().Be(countBefore);

        env.Notifications.PublishedEvents.Should().ContainSingle(ev =>
            ev.EventType == NotificationEventType.StorageOrTempFileWarning
            && ev.Message.Contains("80.0%", StringComparison.Ordinal));

        List<AuditLogEntity> audits = await env.Db.AuditLogs.AsNoTracking().Where(a => a.Action == "BACKUP_AUTO_RUN").ToListAsync();
        audits.Should().Contain(a => a.Result == "Success");
        audits.Should().Contain(a => a.Result == "Failure");
    }

    /// <summary>
    /// [UT_AUTOBACKUP_002_RetentionAndManualPrune_RespectsUnlimitedAndKeepAtLeastOne]
    /// 保持日数 0(無制限)では削除されず、保持日数超過時の自動削除および手動 N 日前削除で「最低 1 世代を保護する」が機能することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_AUTOBACKUP_002_RetentionAndManualPrune_RespectsUnlimitedAndKeepAtLeastOne()
    {
        await using TestAutoBackupEnv env = await TestAutoBackupEnv.CreateAsync();
        await SeedAdminAsync(env.Db, "super_prune");
        Directory.CreateDirectory(env.AutoDir);

        DateTimeOffset now = env.Clock.GetUtcNow();
        string fOldest = Path.Combine(env.AutoDir, "jinraiftpd-auto-20261101-010000.jfbak");
        string fOld = Path.Combine(env.AutoDir, "jinraiftpd-auto-20261201-010000.jfbak");
        string fLeastOld = Path.Combine(env.AutoDir, "jinraiftpd-auto-20261205-010000.jfbak");
        await CreateStampedFileAsync(fOldest, now.AddDays(-40));
        await CreateStampedFileAsync(fOld, now.AddDays(-13));
        await CreateStampedFileAsync(fLeastOld, now.AddDays(-9));

        // 1) RetentionDays == 0 (無制限) のときは 1 件も削除されないこと
        (int zeroDel, _, _) = AutoBackupService.PruneAutoBackupFilesInDirectory(env.AutoDir, 0, true, now);
        zeroDel.Should().Be(0);
        Directory.GetFiles(env.AutoDir, "*.jfbak").Should().HaveCount(3);

        // 2) 全ファイルが 7 日より古い場合でも KeepAtLeastOne=true なら最新 1 件(fLeastOld)を保護して 2 件削除すること
        (int autoDel, _, IReadOnlyList<string> delNames) = AutoBackupService.PruneAutoBackupFilesInDirectory(env.AutoDir, 7, keepAtLeastOne: true, now);
        autoDel.Should().Be(2);
        delNames.Should().BeEquivalentTo(["jinraiftpd-auto-20261101-010000.jfbak", "jinraiftpd-auto-20261201-010000.jfbak"]);
        File.Exists(fLeastOld).Should().BeTrue();

        // 3) 手動一括削除でも KeepAtLeastOne=true は最新 1 件を残し、KeepAtLeastOne=false なら古い全件を削除すること
        await CreateStampedFileAsync(fOldest, now.AddDays(-20));
        AdminOperationResult<BackupFilesPruneResponse> pruneKeepRes = await env.AutoService.PruneBackupFilesAsync(
            new BackupFilesPruneRequest(OlderThanDays: 5, KeepAtLeastOne: true),
            "super_prune",
            "127.0.0.1");
        pruneKeepRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        pruneKeepRes.Value!.DeletedCount.Should().Be(1);
        File.Exists(fLeastOld).Should().BeTrue();

        AdminOperationResult<BackupFilesPruneResponse> pruneAllRes = await env.AutoService.PruneBackupFilesAsync(
            new BackupFilesPruneRequest(OlderThanDays: 5, KeepAtLeastOne: false),
            "super_prune",
            "127.0.0.1");
        pruneAllRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        pruneAllRes.Value!.DeletedCount.Should().Be(1);
        Directory.GetFiles(env.AutoDir, "*.jfbak").Should().BeEmpty();
    }

    /// <summary>
    /// [UT_AUTOBACKUP_003_FileListPagination20PerPageAndPathTraversalRejection]
    /// 20 件単位の新しい順ページ分割一覧取得、およびダウンロード/削除/プレビュー/リストアでのパストラバーサル拒否を検証します。
    /// </summary>
    [Fact]
    public async Task UT_AUTOBACKUP_003_FileListPagination20PerPageAndPathTraversalRejection()
    {
        await using TestAutoBackupEnv env = await TestAutoBackupEnv.CreateAsync();
        await SeedAdminAsync(env.Db, "super_list");
        Directory.CreateDirectory(env.AutoDir);

        DateTimeOffset now = env.Clock.GetUtcNow();
        for (int i = 1; i <= 25; i++)
        {
            string name = $"jinraiftpd-auto-202612-{i:D2}.jfbak";
            await CreateStampedFileAsync(Path.Combine(env.AutoDir, name), now.AddMinutes(-25 + i));
        }

        // 1) ページ 1 (20件) と ページ 2 (5件) が新しい順で返ること
        BackupFileListResponse page1 = await env.AutoService.ListBackupFilesAsync(page: 1, pageSize: 20);
        page1.TotalCount.Should().Be(25);
        page1.TotalPages.Should().Be(2);
        page1.Page.Should().Be(1);
        page1.HasPreviousPage.Should().BeFalse();
        page1.HasNextPage.Should().BeTrue();
        page1.Items.Should().HaveCount(20);
        page1.Items[0].FileName.Should().Be("jinraiftpd-auto-202612-25.jfbak");
        page1.Items[0].KindDisplay.Should().Be("自動");

        BackupFileListResponse page2 = await env.AutoService.ListBackupFilesAsync(page: 2, pageSize: 20);
        page2.Page.Should().Be(2);
        page2.HasPreviousPage.Should().BeTrue();
        page2.HasNextPage.Should().BeFalse();
        page2.Items.Should().HaveCount(5);
        page2.Items[^1].FileName.Should().Be("jinraiftpd-auto-202612-01.jfbak");

        // 2) パストラバーサルや非 .jfbak 拡張子は全操作で HTTP 400 拒否されること
        string[] maliciousNames = ["../secret.jfbak", "..\\secret.jfbak", "sub/a.jfbak", "notes.txt", "..", "C:/evil.jfbak"];
        foreach (string bad in maliciousNames)
        {
            (await env.AutoService.DownloadBackupFileAsync(bad, "super_list", "127.0.0.1")).StatusCode
                .Should().Be(StatusCodes.Status400BadRequest);
            (await env.AutoService.DeleteBackupFileAsync(bad, "super_list", "127.0.0.1")).StatusCode
                .Should().Be(StatusCodes.Status400BadRequest);
            (await env.AutoService.PreviewServerBackupFileAsync(bad, new ServerBackupFilePreviewRequest("Pass123456789!"), "super_list", "127.0.0.1")).StatusCode
                .Should().Be(StatusCodes.Status400BadRequest);
            (await env.AutoService.RestoreServerBackupFileAsync(bad, new ServerBackupFileRestoreRequest("Pass123456789!", false, "all", null), "super_list", "127.0.0.1")).StatusCode
                .Should().Be(StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>
    /// [UT_AUTOBACKUP_004_SettingsPassphraseProtection_ServerFileRestoreWithStoredPassphrase_AndSchedulerTrigger]
    /// GET 応答でのパスフレーズ非露出・空欄更新時維持・serverSettings 経由リストア・保存済みパスフレーズでのサーバー内ファイルリストア・スケジューラ発火判定を検証します。
    /// </summary>
    [Fact]
    public async Task UT_AUTOBACKUP_004_SettingsPassphraseProtection_ServerFileRestoreWithStoredPassphrase_AndSchedulerTrigger()
    {
        await using TestAutoBackupEnv env = await TestAutoBackupEnv.CreateAsync();
        await SeedAdminAsync(env.Db, "super_restore");
        env.Db.FtpUsers.Add(new FtpUserEntity
        {
            Username = "ftp_before",
            PasswordHash = "hash-before",
            IsEnabled = true,
            HomeVirtualPath = "/before",
        });
        await env.Db.SaveChangesAsync();

        const string storedPass = "StoredAutoPass#2026";
        await env.AutoService.UpdateSettingsAsync(
            new AutoBackupSettingsUpdateRequest(
                Enabled: true,
                ScheduleFrequency: "Daily",
                DayOfWeek: 0,
                TimeOfDay: "02:30",
                BackupDirectory: env.AutoDir,
                Mode: "all",
                Categories: null,
                Passphrase: storedPass,
                ConfirmPassphrase: storedPass,
                RetentionDays: 14,
                KeepAtLeastOne: true),
            "super_restore",
            "127.0.0.1");

        // パスフレーズ空欄更新でも既存のパスフレーズが維持され、GET 応答に平文が含まれないこと
        AdminOperationResult<AutoBackupSettingsResponse> keepRes = await env.AutoService.UpdateSettingsAsync(
            new AutoBackupSettingsUpdateRequest(
                Enabled: true,
                ScheduleFrequency: "Daily",
                DayOfWeek: 0,
                TimeOfDay: "02:30",
                BackupDirectory: env.AutoDir,
                Mode: "all",
                Categories: null,
                Passphrase: "",
                ConfirmPassphrase: "",
                RetentionDays: 30,
                KeepAtLeastOne: true),
            "super_restore",
            "127.0.0.1");
        keepRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        keepRes.Value!.PassphraseConfigured.Should().BeTrue();
        JsonSerializer.Serialize(keepRes.Value).Should().NotContain(storedPass);

        // 自動バックアップを実行して .jfbak を生成
        AdminOperationResult<AutoBackupRunResponse> runRes = await env.AutoService.RunBackupNowAsync(
            true, "super_restore", "127.0.0.1");
        runRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        string backupFileName = runRes.Value!.FileName;

        // FTP ユーザーを変更したうえで、保存済みパスフレーズを用いたサーバー内バックアップからのプレビュー & リストアを実行
        await env.Db.FtpUsers.ExecuteDeleteAsync();
        env.Db.FtpUsers.Add(new FtpUserEntity
        {
            Username = "ftp_modified",
            PasswordHash = "hash-mod",
            IsEnabled = true,
            HomeVirtualPath = "/mod",
        });
        await env.Db.SaveChangesAsync();

        AdminOperationResult<BackupPreviewResponse> prevRes = await env.AutoService.PreviewServerBackupFileAsync(
            backupFileName,
            new ServerBackupFilePreviewRequest(Passphrase: null, UseStoredPassphrase: true),
            "super_restore",
            "127.0.0.1");
        prevRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        prevRes.Value!.Categories.Should().Contain(c => c.Key == BackupCategoryIds.FtpUsersAndGroups);

        AdminOperationResult<BackupRestoreResponse> restoreRes = await env.AutoService.RestoreServerBackupFileAsync(
            backupFileName,
            new ServerBackupFileRestoreRequest(null, UseStoredPassphrase: true, Mode: "custom", [BackupCategoryIds.FtpUsersAndGroups]),
            "super_restore",
            "127.0.0.1");
        restoreRes.StatusCode.Should().Be(StatusCodes.Status200OK);
        (await env.Db.FtpUsers.AsNoTracking().Select(u => u.Username).ToListAsync())
            .Should().BeEquivalentTo(["ftp_before"]);

        // スケジューラ判定(Asia/Tokyo の 02:30 に一致したときのみ 1 スロット 1 回発火すること)
        var sched = new AutoBackupSettingsStored
        {
            Enabled = true,
            ScheduleFrequency = "Daily",
            TimeOfDay = "02:30",
        };
        var tokyo0229Utc = new DateTimeOffset(2026, 12, 13, 17, 29, 0, TimeSpan.Zero); // 2026-12-14 02:29 JST
        var tokyo0230Utc = new DateTimeOffset(2026, 12, 13, 17, 30, 0, TimeSpan.Zero); // 2026-12-14 02:30 JST
        AutoBackupSchedulerHostedService.ShouldTriggerScheduledBackup(sched, "Asia/Tokyo", tokyo0229Utc, out _).Should().BeFalse();
        AutoBackupSchedulerHostedService.ShouldTriggerScheduledBackup(sched, "Asia/Tokyo", tokyo0230Utc, out string slot).Should().BeTrue();
        AutoBackupSchedulerHostedService.ShouldTriggerScheduledBackup(sched with { LastScheduledRunSlotKey = slot }, "Asia/Tokyo", tokyo0230Utc.AddMinutes(1), out _).Should().BeFalse();
    }

    private static async Task SeedAdminAsync(JinraiFtpdDbContext db, string username)
    {
        db.AdminUsers.Add(new AdminUserEntity
        {
            Username = username,
            PasswordHash = "hash-super",
            Role = "SuperAdmin",
            IsLocked = false,
        });
        await db.SaveChangesAsync();
    }

    private static async Task CreateStampedFileAsync(string path, DateTimeOffset utcTime)
    {
        await File.WriteAllTextAsync(path, "{}");
        File.SetCreationTimeUtc(path, utcTime.UtcDateTime);
        File.SetLastWriteTimeUtc(path, utcTime.UtcDateTime);
    }

    private sealed class TestAutoBackupEnv : IAsyncDisposable
    {
        public string TempDir { get; }
        public string AutoDir { get; }
        public JinraiFtpdDbContext Db { get; }
        public FakeTimeProvider Clock { get; }
        public StubDriveCapacityChecker DriveChecker { get; }
        public SpyNotificationService Notifications { get; }
        public AutoBackupService AutoService { get; }

        private TestAutoBackupEnv(
            string tempDir,
            string autoDir,
            JinraiFtpdDbContext db,
            FakeTimeProvider clock,
            StubDriveCapacityChecker driveChecker,
            SpyNotificationService notifications,
            AutoBackupService autoService)
        {
            TempDir = tempDir;
            AutoDir = autoDir;
            Db = db;
            Clock = clock;
            DriveChecker = driveChecker;
            Notifications = notifications;
            AutoService = autoService;
        }

        public static async Task<TestAutoBackupEnv> CreateAsync()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-autobackup-test-{Guid.NewGuid():N}");
            string autoDir = Path.Combine(tempDir, "backups", "auto");
            Directory.CreateDirectory(tempDir);

            string dbPath = Path.Combine(tempDir, "jinraiftpd.db");
            DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;
            var db = new JinraiFtpdDbContext(options);
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();

            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero));
            var runtimeInfo = new ManagementHostRuntimeInfo(
                ProductName: "JinraiFTPD",
                HostVersion: "0.1.0-test",
                DataDirectory: tempDir,
                ServerStartedAtUtc: clock.GetUtcNow(),
                FallbackEngineVersion: null);
            var secretProtector = new CertificateSecretProtector(runtimeInfo);
            var audit = new AuditLogService(db);
            var accessControl = new ManagementAccessControlService();
            var lockoutPolicy = new AccountLockoutPolicyService();
            var sessions = new ManagementSessionService(clock);
            var notify = new SpyNotificationService();
            var driveChecker = new StubDriveCapacityChecker();
            var restoreSvc = new BackupRestoreService(
                db,
                secretProtector,
                audit,
                accessControl,
                lockoutPolicy,
                sessions,
                clock,
                runtimeInfo,
                telemetry: null,
                settingsNotifier: null,
                certOrchestrator: null,
                notificationService: notify);
            var autoSvc = new AutoBackupService(
                db,
                restoreSvc,
                secretProtector,
                audit,
                driveChecker,
                new AutoBackupRunLock(),
                clock,
                runtimeInfo,
                telemetry: null,
                notificationService: notify,
                logger: NullLogger<AutoBackupService>.Instance);

            return new TestAutoBackupEnv(tempDir, autoDir, db, clock, driveChecker, notify, autoSvc);
        }

        public async ValueTask DisposeAsync()
        {
            await Db.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(TempDir))
            {
                try { Directory.Delete(TempDir, recursive: true); } catch { }
            }
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private readonly DateTimeOffset _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class StubDriveCapacityChecker : IDriveCapacityChecker
    {
        public DriveCapacitySnapshot Snapshot { get; set; } = new(
            IsAvailable: true,
            DriveName: "D:\\",
            TotalBytes: 1_000_000_000_000L,
            AvailableFreeBytes: 600_000_000_000L,
            UsagePercent: 40.0);

        public DriveCapacitySnapshot GetDriveCapacity(string directoryPath) => Snapshot;
    }

    private sealed class SpyNotificationService : INotificationService
    {
        public ConcurrentQueue<NotificationEvent> PublishedEvents { get; } = new();
        private NotificationRuntimeConfiguration _cfg = new(ServerName: "JinraiFTPD-Test");

        public void UpdateConfiguration(NotificationRuntimeConfiguration config) => _cfg = config;
        public NotificationRuntimeConfiguration GetConfiguration() => _cfg;
        public void Publish(NotificationEvent notification) => PublishedEvents.Enqueue(notification);
        public Task PublishAndWaitBestEffortAsync(NotificationEvent notification, TimeSpan maxWait, CancellationToken ct = default)
        {
            PublishedEvents.Enqueue(notification);
            return Task.CompletedTask;
        }
        public Task<NotificationDispatchResult> SendTestWebhookAsync(NotificationWebhookTestSettings settings, string serverName, CancellationToken ct = default)
            => Task.FromResult(new NotificationDispatchResult(true, "OK"));
        public Task<NotificationDispatchResult> SendTestEmailAsync(NotificationEmailTestSettings settings, string serverName, CancellationToken ct = default)
            => Task.FromResult(new NotificationDispatchResult(true, "OK"));
    }

    /// <summary>
    /// [UT_AUTOBACKUP_006_RejectsSystemCriticalDirectoriesAndAllowsSafeDirectory]
    /// 定期自動バックアップ保存先ディレクトリで Windows / Linux の重要システム領域およびドライブルートが 400 Bad Request で拒否され、
    /// 通常の安全なディレクトリが許可されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_AUTOBACKUP_006_RejectsSystemCriticalDirectoriesAndAllowsSafeDirectory()
    {
        // 1) Windows 向けシステム重要領域ガード単体検証
        string[] blockedWindows =
        [
            @"C:\",
            @"C:\Windows",
            @"C:\Windows\System32",
            @"C:\Program Files",
            @"C:\Program Files\JinraiFTPD",
            @"C:\Program Files (x86)\Test",
            @"C:\ProgramData",
            @"C:\ProgramData\Microsoft",
            @"C:\ProgramData\Microsoft\Windows",
            @"C:\Users",
            @"C:\System Volume Information",
            @"C:\$Recycle.Bin",
        ];
        foreach (string p in blockedWindows)
        {
            JinraiFTPD.Core.RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory(p, out string? reason, isWindowsOverride: true)
                .Should().BeFalse($"Windows 重要領域 '{p}' は拒否される必要があります");
            reason.Should().NotBeNullOrWhiteSpace();
        }

        JinraiFTPD.Core.RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory(@"C:\ProgramData\JinraiFTPD\backups\auto", out _, isWindowsOverride: true)
            .Should().BeTrue();
        JinraiFTPD.Core.RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory(@"D:\backups\jinraiftpd", out _, isWindowsOverride: true)
            .Should().BeTrue();

        // 2) Linux 向けシステム重要領域ガード単体検証
        string[] blockedUnix = ["/", "/bin", "/sbin", "/usr", "/usr/local", "/etc", "/etc/ssh", "/proc", "/sys", "/dev", "/boot", "/lib", "/lib64", "/run"];
        foreach (string p in blockedUnix)
        {
            JinraiFTPD.Core.RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory(p, out string? reason, isWindowsOverride: false)
                .Should().BeFalse($"Linux 重要領域 '{p}' は拒否される必要があります");
            reason.Should().NotBeNullOrWhiteSpace();
        }

        JinraiFTPD.Core.RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory("/var/lib/jinraiftpd/backups/auto", out _, isWindowsOverride: false)
            .Should().BeTrue();

        // 3) AutoBackupService.UpdateSettingsAsync 経由で HTTP 400 拒否・通常ディレクトリ許可
        await using TestAutoBackupEnv env = await TestAutoBackupEnv.CreateAsync();
        await SeedAdminAsync(env.Db, "super_guard");

        string badDir = OperatingSystem.IsWindows() ? @"C:\Windows\System32" : "/etc/ssl";
        AdminOperationResult<AutoBackupSettingsResponse> badRes = await env.AutoService.UpdateSettingsAsync(
            new AutoBackupSettingsUpdateRequest(
                Enabled: false,
                ScheduleFrequency: "Daily",
                DayOfWeek: 0,
                TimeOfDay: "03:00",
                BackupDirectory: badDir,
                Mode: "all",
                Categories: null,
                Passphrase: null,
                ConfirmPassphrase: null,
                RetentionDays: 30,
                KeepAtLeastOne: true),
            actorId: "super_guard",
            sourceIp: "127.0.0.1");
        badRes.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        badRes.Errors.Should().NotBeEmpty();

        AdminOperationResult<AutoBackupSettingsResponse> okRes = await env.AutoService.UpdateSettingsAsync(
            new AutoBackupSettingsUpdateRequest(
                Enabled: false,
                ScheduleFrequency: "Daily",
                DayOfWeek: 0,
                TimeOfDay: "03:00",
                BackupDirectory: env.AutoDir,
                Mode: "all",
                Categories: null,
                Passphrase: null,
                ConfirmPassphrase: null,
                RetentionDays: 30,
                KeepAtLeastOne: true),
            actorId: "super_guard",
            sourceIp: "127.0.0.1");
        okRes.StatusCode.Should().Be(StatusCodes.Status200OK);
    }
}

