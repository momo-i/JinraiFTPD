// ============================================================================
// ファイル名 : ManagementValidationTests.cs
// 機能概要   : 管理 API バリデータ・設定ストア・テレメトリ・ログローテーション・管理セッションを検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using FluentAssertions;
using VirtualFTP.Application.Auth;
using VirtualFTP.Application.Settings;
using VirtualFTP.Application.Telemetry;
using VirtualFTP.Contracts.Ipc.V1;
using VirtualFTP.Core;
using VirtualFTP.Engine.Ipc;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Validation;

namespace VirtualFTP.UnitTests.Management;

/// <summary>
/// 管理 API の入力検証、ランタイム設定配信、ログ出力および管理セッション管理を検証するテストクラスです。
/// </summary>
public sealed class ManagementValidationTests
{
    /// <summary>
    /// [UI005_ServerSettingsValidator_RejectsInvalidPortsAndPasvRange] 範囲外ポート、逆転 PASV 範囲、重複ポート、不正バインドアドレスが拒否されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void UI005_ServerSettingsValidator_RejectsInvalidPortsAndPasvRange()
    {
        var validator = new ServerSettingsValidator();

        var invalidPort = new ServerSettingsUpdateRequest(
            FtpPort: 65_536,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 2000,
            MaxConnectionsPerIp: 50);
        validator.Validate(invalidPort).IsValid.Should().BeFalse();

        var invertedPasv = invalidPort with { FtpPort = 21, PasvPortMin = 50200, PasvPortMax = 50100 };
        validator.Validate(invertedPasv).IsValid.Should().BeFalse();

        var duplicatePorts = invalidPort with { FtpPort = 990, ImplicitFtpsPort = 990 };
        validator.Validate(duplicatePorts).IsValid.Should().BeFalse();

        var invalidBind = invalidPort with { FtpPort = 21, BindAddress = "not-an-ip" };
        validator.Validate(invalidBind).IsValid.Should().BeFalse();

        var valid = invalidPort with { FtpPort = 21 };
        validator.Validate(valid).IsValid.Should().BeTrue();
    }

    /// <summary>
    /// [UI005_BootstrapValidator_RejectsElevenCharPassword] 11 文字のパスワードが拒否され、12 文字かつ 4 文字種を満たすパスワードが許可されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void UI005_BootstrapValidator_RejectsElevenCharPassword()
    {
        var validator = new BootstrapRequestValidator();

        var shortPassword = new BootstrapRequest("token-1", "admin", "Abc123!@#45"); // 11 chars
        shortPassword.Password.Length.Should().Be(11);
        validator.Validate(shortPassword).IsValid.Should().BeFalse();

        var valid = new BootstrapRequest("token-1", "admin", "Abc123!@#456"); // 12 chars, 4 classes
        validator.Validate(valid).IsValid.Should().BeTrue();
    }

    /// <summary>
    /// [UI005_MountAndUserValidators_RejectInvalidVirtualPaths] 不正な形式の仮想パスがマウントおよび FTP ユーザー登録バリデータで拒否されることを検証します。
    /// </summary>
    /// <param name="invalidPath">検証対象の不正な仮想パス文字列。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Theory]
    [InlineData("../a")]
    [InlineData("relative/path")]
    [InlineData("/bad\x01path")]
    [InlineData("/win\\path")]
    public void UI005_MountAndUserValidators_RejectInvalidVirtualPaths(string invalidPath)
    {
        var mountValidator = new MountUpsertValidator();
        var userValidator = new FtpUserUpsertValidator();

        mountValidator.Validate(new MountUpsertRequest(invalidPath, "Local", "/srv/ftp", false, true))
            .IsValid.Should().BeFalse();

        userValidator.Validate(new FtpUserUpsertRequest("alice", "StrongPass1!", true, invalidPath, 0, 0, 0, null))
            .IsValid.Should().BeFalse();
    }

    /// <summary>
    /// [UI006_ServerSettingsValidator_ValidatesExtendedPoliciesAndIpLists] 拡張サーバーポリシーおよび追加・除外 IP リストのバリデーション境界を検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void UI006_ServerSettingsValidator_ValidatesExtendedPoliciesAndIpLists()
    {
        var validator = new ServerSettingsValidator();

        var valid = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10,
            PasvExternalIp: "203.0.113.10",
            IdleTimeoutSeconds: 300,
            BindAddress: "0.0.0.0",
            ServerName: "Corp FTPS Node",
            TlsVersionPolicy: "Tls13Only",
            ExplicitFtpsEnabled: true,
            ExplicitFtpsPort: 21,
            ImplicitFtpsEnabled: true,
            PlainFtpEnabled: false,
            PlainFtpPort: 2121,
            AutoDetectExternalIp: false,
            IpCheckMode: "Strict",
            MaxNormalUsers: 100,
            ShowHiddenFiles: false,
            CheckDataConnectionIp: true,
            EnableReverseDnsLookup: false,
            DisableNoopCommand: true,
            EnableUploadCrc32Check: true,
            ShowUnauthorizedFiles: false,
            GlobalDownloadSpeedLimitKbps: 10240,
            GlobalUploadSpeedLimitKbps: 5120,
            InputPacketQuotaEnabled: true,
            InputPacketQuotaMb: 2048,
            InputPacketWindowMinutes: 60,
            OutputPacketQuotaEnabled: true,
            OutputPacketQuotaMb: 4096,
            OutputPacketWindowMinutes: 120,
            AutoMultiIpDataConnection: true,
            AdditionalServerIps: ["203.0.113.11"],
            ExcludedIps: ["198.51.100.9"]);

        validator.Validate(valid).IsValid.Should().BeTrue();

        validator.Validate(valid with { TlsVersionPolicy = "Tls10" }).IsValid.Should().BeFalse();
        validator.Validate(valid with { IpCheckMode = "Invalid" }).IsValid.Should().BeFalse();
        validator.Validate(valid with { PlainFtpPort = 21 }).IsValid.Should().BeFalse();
        validator.Validate(valid with { AdditionalServerIps = ["invalid-ip"] }).IsValid.Should().BeFalse();
        validator.Validate(valid with { InputPacketWindowMinutes = 0 }).IsValid.Should().BeFalse();
    }

    /// <summary>
    /// [IPC010_EngineRuntimeSettingsStore_PublishesConfigUpdatedWithExtendedLimits] 設定更新通知時に拡張制限項目を含む ConfigUpdated イベントが購読エンジンへ配信されることを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public async Task IPC010_EngineRuntimeSettingsStore_PublishesConfigUpdatedWithExtendedLimits()
    {
        var hub = new EngineEventHub();
        var store = new EngineRuntimeSettingsStore(hub);
        var reader = hub.Subscribe("engine-01");

        ServerSettingsRuntimeSnapshot snapshot = ServerSettingsRuntimeSnapshot.CreateDefault(generation: 7) with
        {
            ServerName = "Raiden-Style VirtualFTP",
            DisableNoopCommand = true,
            ShowHiddenFiles = true,
            CheckDataConnectionIp = false,
            GlobalDownloadSpeedLimitKbps = 2048,
            AdditionalServerIps = ["203.0.113.50"],
            ExcludedIps = ["198.51.100.77"],
        };

        await store.NotifySettingsUpdatedAsync(snapshot);

        store.ActiveGeneration.Should().Be(7UL);
        HostCommandEvent evt = await reader.ReadAsync();
        evt.ConfigUpdated.Should().NotBeNull();
        evt.ConfigUpdated.NewConfigGeneration.Should().Be(7UL);
        evt.ConfigUpdated.Limits.ServerName.Should().Be("Raiden-Style VirtualFTP");
        evt.ConfigUpdated.Limits.DisableNoopCommand.Should().BeTrue();
        evt.ConfigUpdated.Limits.ShowHiddenFiles.Should().BeTrue();
        evt.ConfigUpdated.Limits.CheckDataConnectionIp.Should().BeFalse();
        evt.ConfigUpdated.Limits.GlobalDownloadSpeedLimitKbps.Should().Be(2048u);
        evt.ConfigUpdated.Limits.AdditionalServerIps.Should().ContainSingle("203.0.113.50");
        evt.ConfigUpdated.Limits.ExcludedIps.Should().ContainSingle("198.51.100.77");
    }

    /// <summary>
    /// [MON001_DashboardTelemetryService_CapsLogsAt200AndTracksSessionState] ダッシュボード用ライブログが 200 件に制限され、セッション・転送状態が追跡されることを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void MON001_DashboardTelemetryService_CapsLogsAt200AndTracksSessionState()
    {
        using var telemetry = new DashboardTelemetryService();
        telemetry.ConfigureFileLogging(false, null, "INFO", 50);
        for (int i = 1; i <= 250; i++)
        {
            telemetry.AppendLog(VirtualFtpLogLevel.Info, "DL", $"cmd-{i}");
        }

        IReadOnlyList<LiveLogEntry> logs = telemetry.GetLogs();
        logs.Should().HaveCount(200);
        logs[0].Message.Should().Be("cmd-51");
        logs[^1].Message.Should().Be("cmd-250");

        var session = new ActiveSession(
            SessionToken: "tok-1",
            EngineId: "engine-01",
            UserId: Guid.NewGuid(),
            Username: "ftpadmin",
            HomeVirtualPath: new VirtualPath("/"),
            BandwidthLimitBps: 0,
            GroupIds: [],
            ExpiresAtUtc: DateTimeOffset.UtcNow.AddHours(1),
            ClientIp: "127.0.0.1",
            CreatedAtUtc: DateTimeOffset.UtcNow,
            UserLevel: "Root",
            Memo: "Ops",
            GroupNames: ["ftp-admins"]);

        telemetry.RecordSessionAuthenticated(session);
        telemetry.RecordSessionCommand("tok-1", "127.0.0.1", "ftpadmin", "MLSD", "", "FileZilla", "/docs");
        telemetry.RecordTransferStarted("tok-1", isDownload: true, "/docs/report.pdf", 4096);
        telemetry.RecordTransferProgress("tok-1", isDownload: true, 2048);

        IReadOnlyList<SessionLiveTelemetrySnapshot> snaps = telemetry.GetSessionSnapshots([session]);
        snaps.Should().ContainSingle();
        snaps[0].ClientType.Should().Be("FileZilla");
        snaps[0].CurrentVirtualDirectory.Should().Be("/docs");
        snaps[0].TransferFileName.Should().Be("report.pdf");
        snaps[0].TransferBytesDone.Should().Be(2048);
        snaps[0].TransferBytesTotal.Should().Be(4096);

        telemetry.RecordTransferCompleted("tok-1", isDownload: true, 4096);
        snaps = telemetry.GetSessionSnapshots([session]);
        snaps[0].SessionDownloadBytes.Should().Be(4096);
        snaps[0].TransferFileName.Should().BeEmpty();
    }

    /// <summary>
    /// [MON002_RollingLogFileSink_SeparatesNormalAndDebugLogsAndFiltersDashboard] 通常ログとデバッグログが別ファイルへ分離出力され、ダッシュボードが INFO 以上のみ保持することを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：一時ディレクトリへ実ファイルを書き出し、finally 句で削除します。
    /// </remarks>
    [Fact]
    public void MON002_RollingLogFileSink_SeparatesNormalAndDebugLogsAndFiltersDashboard()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp_logtest_{Guid.NewGuid():N}");
        try
        {
            using (var telemetry = new DashboardTelemetryService())
            {
                telemetry.ConfigureFileLogging(true, tempDir, "TRACE", maxLogFileSizeMb: 50);

                telemetry.AppendLog(VirtualFtpLogLevel.Trace, "IPC", "trace detail");
                telemetry.AppendLog(VirtualFtpLogLevel.Debug, "FTP", "PASV detail");
                telemetry.AppendLog(VirtualFtpLogLevel.Info, "DL", "127.0.0.1 alice(users) \"/a.bin\" 1,024 bytes (500 KB/s)");
                telemetry.AppendLog(VirtualFtpLogLevel.Notice, "AUTH", "127.0.0.1 alice(users) logged in.");
                telemetry.AppendLog(VirtualFtpLogLevel.Warn, "ACL", "127.0.0.1 alice(users) \"/secret\" denied");
                telemetry.AppendLog(VirtualFtpLogLevel.Error, "TRANSFER", "disk write failed");

                // Dashboard live buffer only retains INFO+ (4 entries, never TRACE/DEBUG)
                IReadOnlyList<LiveLogEntry> dashAll = telemetry.GetLogs(0, VirtualFtpLogLevel.Info);
                dashAll.Should().HaveCount(4);
                dashAll.Select(x => x.Level).Should().ContainInOrder("INFO", "NOTICE", "WARN", "ERROR");

                IReadOnlyList<LiveLogEntry> dashWarn = telemetry.GetLogs(0, VirtualFtpLogLevel.Warn);
                dashWarn.Should().HaveCount(2);
                dashWarn.Select(x => x.Level).Should().ContainInOrder("WARN", "ERROR");

                string todayStamp = DateTimeOffset.UtcNow.ToLocalTime().ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
                using var normalFs = new FileStream(Path.Combine(tempDir, $"jinraiftpd-{todayStamp}.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var normalSr = new StreamReader(normalFs);
                string normalLog = normalSr.ReadToEnd();
                normalLog.Should().Contain("[INFO]");
                normalLog.Should().Contain("[DL] 127.0.0.1 alice(users)");
                normalLog.Should().Contain("[NOTICE]");
                normalLog.Should().Contain("[WARN]");
                normalLog.Should().Contain("[ERROR]");
                normalLog.Should().NotContain("[DEBUG]");
                normalLog.Should().NotContain("[TRACE]");

                using var debugFs = new FileStream(Path.Combine(tempDir, $"jinraiftpd-debug-{todayStamp}.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var debugSr = new StreamReader(debugFs);
                string debugLog = debugSr.ReadToEnd();
                debugLog.Should().Contain("[TRACE]");
                debugLog.Should().Contain("[DEBUG]");
                debugLog.Should().NotContain("[INFO]");
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// テスト用に現在 UTC 時刻を任意に設定・変更できる <see cref="TimeProvider"/> 実装です。
    /// </summary>
    /// <param name="initialUtc">初期 UTC 時刻。</param>
    /// <remarks>
    /// 注意点：スレッドセーフではありません。単一スレッドのテスト内でのみ使用してください。
    /// </remarks>
    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        public DateTimeOffset CurrentUtc { get; set; } = initialUtc;

        /// <summary>
        /// [GetUtcNow] 設定されている仮想 UTC 時刻を返却します。
        /// </summary>
        /// <returns>現在の仮想 UTC 日時オフセット。</returns>
        /// <remarks>
        /// 注意点：特になし。
        /// </remarks>
        public override DateTimeOffset GetUtcNow() => CurrentUtc;
    }

    /// <summary>
    /// [MON003_RollingLogFileSink_RotatesAcrossMidnightAndBySizeLimit] 日付跨ぎおよび 1 MB 超過サイズ上限によるログファイルのローテーションを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：一時ディレクトリへ 1 MB 超のログを書き出し、finally 句で削除します。
    /// </remarks>
    [Fact]
    public void MON003_RollingLogFileSink_RotatesAcrossMidnightAndBySizeLimit()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp_logrot_{Guid.NewGuid():N}");
        try
        {
            var day1Local = new DateTimeOffset(2026, 11, 25, 23, 59, 58, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 25, 23, 59, 58)));
            var day2Local = new DateTimeOffset(2026, 11, 26, 0, 0, 2, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 26, 0, 0, 2)));
            var clock = new MutableTimeProvider(day1Local.ToUniversalTime());

            using (var sink = new RollingLogFileSink(clock))
            {
                sink.Configure(enabled: true, logDirectory: tempDir, fileLogLevel: "TRACE", maxLogFileSizeMb: 1, logRetentionDays: 0);

                // Day 1 writes
                sink.Write(day1Local.ToUniversalTime(), VirtualFtpLogLevel.Info, "DL", "day1 normal event");
                sink.Write(day1Local.ToUniversalTime(), VirtualFtpLogLevel.Debug, "FTP", "day1 debug event");

                // Cross midnight while running
                clock.CurrentUtc = day2Local.ToUniversalTime();
                sink.Write(day2Local.ToUniversalTime(), VirtualFtpLogLevel.Info, "UL", "day2 normal event");
                sink.Write(day2Local.ToUniversalTime(), VirtualFtpLogLevel.Trace, "IPC", "day2 trace event");

                // Day 1 files must already be closed and readable cleanly with Day 1 content only
                File.ReadAllText(Path.Combine(tempDir, "jinraiftpd-20261125.log")).Should().Contain("day1 normal event").And.NotContain("day2 normal event");
                File.ReadAllText(Path.Combine(tempDir, "jinraiftpd-debug-20261125.log")).Should().Contain("day1 debug event").And.NotContain("day2 trace event");

                // Trigger same-day size rollover (> 1 MB) on Day 2
                string payload = new('A', 1024);
                for (int i = 0; i < 1100; i++)
                {
                    sink.Write(day2Local.ToUniversalTime(), VirtualFtpLogLevel.Info, "DL", $"bulk-{i}-{payload}");
                }
            }

            File.Exists(Path.Combine(tempDir, "jinraiftpd-20261126.1.log")).Should().BeTrue();
            File.Exists(Path.Combine(tempDir, "jinraiftpd-20261126.log")).Should().BeTrue();
            File.ReadAllText(Path.Combine(tempDir, "jinraiftpd-20261126.1.log")).Should().Contain("day2 normal event");
            File.ReadAllText(Path.Combine(tempDir, "jinraiftpd-20261126.log")).Should().Contain("bulk-1099-");
            File.ReadAllText(Path.Combine(tempDir, "jinraiftpd-debug-20261126.log")).Should().Contain("day2 trace event");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [MON004_RollingLogFileSink_DeletesExpiredLogsAtStartupAndDailyRolloverSafely] 起動時および日次ロールオーバー時の期限切れログ自動削除とロック中ファイルへの安全性を検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：Windows 環境ではファイルロック時の警告出力を確認し、finally 句で一時ディレクトリを削除します。
    /// </remarks>
    [Fact]
    public void MON004_RollingLogFileSink_DeletesExpiredLogsAtStartupAndDailyRolloverSafely()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp_loggc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var todayLocal = new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 11, 25, 12, 0, 0)));
            var nextDayLocal = todayLocal.AddDays(1);
            var clock = new MutableTimeProvider(todayLocal.ToUniversalTime());

            // Seed files: 10 days old (expired for 7d), 7 days old (boundary -> kept on day 0, expired on day +1), today, unrelated
            string oldNormal = Path.Combine(tempDir, "jinraiftpd-20261115.log");
            string oldRotated = Path.Combine(tempDir, "jinraiftpd-20261115.1.log");
            string oldDebug = Path.Combine(tempDir, "jinraiftpd-debug-20261115.log");
            string boundaryNormal = Path.Combine(tempDir, "jinraiftpd-20261118.log");
            string todayNormal = Path.Combine(tempDir, "jinraiftpd-20261125.log");
            string unrelatedFile = Path.Combine(tempDir, "unrelated.log");
            string lockedExpired = Path.Combine(tempDir, "jinraiftpd-20261110.log");

            File.WriteAllText(oldNormal, "old");
            File.WriteAllText(oldRotated, "old-rot");
            File.WriteAllText(oldDebug, "old-dbg");
            File.WriteAllText(boundaryNormal, "boundary");
            File.WriteAllText(todayNormal, "today");
            File.WriteAllText(unrelatedFile, "keep-me");
            File.WriteAllText(lockedExpired, "locked");

            var warnings = new List<string>();
            using var sink = new RollingLogFileSink(clock, warnings.Add);

            // 1) Retention disabled (0): nothing deleted
            sink.Configure(enabled: true, logDirectory: tempDir, fileLogLevel: "INFO", maxLogFileSizeMb: 50, logRetentionDays: 0);
            File.Exists(oldNormal).Should().BeTrue();
            File.Exists(oldRotated).Should().BeTrue();
            File.Exists(oldDebug).Should().BeTrue();

            // 2) Retention enabled (7 days) at startup, with one expired file locked
            using (new FileStream(lockedExpired, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                sink.Configure(enabled: true, logDirectory: tempDir, fileLogLevel: "INFO", maxLogFileSizeMb: 50, logRetentionDays: 7);

                File.Exists(oldNormal).Should().BeFalse();
                File.Exists(oldRotated).Should().BeFalse();
                File.Exists(oldDebug).Should().BeFalse();
                File.Exists(boundaryNormal).Should().BeTrue();
                File.Exists(todayNormal).Should().BeTrue();
                File.Exists(unrelatedFile).Should().BeTrue();

                // Locking error should not throw or halt logging; warning is emitted on Windows (Linux allows unlink of open files)
                if (OperatingSystem.IsWindows())
                {
                    warnings.Should().ContainSingle(w => w.Contains("jinraiftpd-20261110.log", StringComparison.OrdinalIgnoreCase));
                }

                // Active log writing must continue cleanly
                sink.Write(todayLocal.ToUniversalTime(), VirtualFtpLogLevel.Info, "SYSTEM", "still writing after gc");
            }

            // 3) Next day rollover triggers GC again: boundary file (now 8 days old) & unlocked old file are deleted, active day kept
            clock.CurrentUtc = nextDayLocal.ToUniversalTime();
            sink.Write(nextDayLocal.ToUniversalTime(), VirtualFtpLogLevel.Info, "SYSTEM", "next day event");

            File.Exists(boundaryNormal).Should().BeFalse();
            File.Exists(lockedExpired).Should().BeFalse();
            File.Exists(todayNormal).Should().BeTrue();
            File.Exists(Path.Combine(tempDir, "jinraiftpd-20261126.log")).Should().BeTrue();
            File.Exists(unrelatedFile).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [MON005_ServerSettingsValidator_ValidatesLogRetentionDays] ログ保持日数(0〜3650 日および境界外値)のバリデーション結果を検証します。
    /// </summary>
    /// <param name="retentionDays">検証対象のログ保持日数。</param>
    /// <param name="expectedValid">期待されるバリデーション成否。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Theory]
    [InlineData(0, true)]
    [InlineData(7, true)]
    [InlineData(14, true)]
    [InlineData(30, true)]
    [InlineData(90, true)]
    [InlineData(365, true)]
    [InlineData(3650, true)]
    [InlineData(-1, false)]
    [InlineData(3651, false)]
    public void MON005_ServerSettingsValidator_ValidatesLogRetentionDays(int retentionDays, bool expectedValid)
    {
        var validator = new ServerSettingsValidator();
        var req = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10,
            LogRetentionDays: retentionDays);

        validator.Validate(req).IsValid.Should().Be(expectedValid);
    }

    /// <summary>
    /// [MON006_ManagementSessionService_SlidingTimeoutAndInfiniteRetention] 管理セッションの無期限保持、明示的失効、およびスライディングタイムアウト延長を検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：<see cref="MutableTimeProvider"/> を用いて時間経過を模擬します。
    /// </remarks>
    [Fact]
    public void MON006_ManagementSessionService_SlidingTimeoutAndInfiniteRetention()
    {
        var startUtc = new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
        var clock = new MutableTimeProvider(startUtc);
        var svc = new ManagementSessionService(clock);

        // Default timeout = 0 (infinite): valid even after 30 days until explicit logout
        svc.SessionTimeoutSeconds.Should().Be(0);
        AdminSessionInfo s1 = svc.CreateSession(Guid.NewGuid(), "admin1", "SuperAdmin");
        clock.CurrentUtc = startUtc.AddDays(30);
        svc.TryValidateSession(s1.Token, out AdminSessionInfo? valid1).Should().BeTrue();
        valid1!.Username.Should().Be("admin1");

        // Explicit revocation invalidates immediately
        svc.RevokeSession(s1.Token).Should().BeTrue();
        svc.TryValidateSession(s1.Token, out _).Should().BeFalse();

        // Sliding timeout = 30 seconds
        svc.ConfigureSessionTimeout(30);
        svc.SessionTimeoutSeconds.Should().Be(30);
        AdminSessionInfo s2 = svc.CreateSession(Guid.NewGuid(), "admin2", "Operator");

        // +20s: valid and slides LastAccessedAt forward
        clock.CurrentUtc = clock.CurrentUtc.AddSeconds(20);
        svc.TryValidateSession(s2.Token, out _).Should().BeTrue();

        // +20s more (40s total, 20s since last access): still valid
        clock.CurrentUtc = clock.CurrentUtc.AddSeconds(20);
        svc.TryValidateSession(s2.Token, out _).Should().BeTrue();

        // +31s idle: expired and purged from memory
        clock.CurrentUtc = clock.CurrentUtc.AddSeconds(31);
        svc.TryValidateSession(s2.Token, out _).Should().BeFalse();
    }

    /// <summary>
    /// [MON007_ServerSettingsValidator_ValidatesAdminSessionTimeoutSeconds] 管理セッションタイムアウト秒数（プリセット値および不正値）のバリデーション結果を検証します。
    /// </summary>
    /// <param name="timeoutSec">検証対象のタイムアウト秒数。</param>
    /// <param name="expectedValid">期待されるバリデーション成否。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Theory]
    [InlineData(0, true)]
    [InlineData(30, true)]
    [InlineData(60, true)]
    [InlineData(300, true)]
    [InlineData(600, true)]
    [InlineData(900, true)]
    [InlineData(1800, true)]
    [InlineData(3600, true)]
    [InlineData(-1, false)]
    [InlineData(10, false)]
    [InlineData(29, false)]
    public void MON007_ServerSettingsValidator_ValidatesAdminSessionTimeoutSeconds(int timeoutSec, bool expectedValid)
    {
        var validator = new ServerSettingsValidator();
        var req = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10,
            AdminSessionTimeoutSeconds: timeoutSec);

        validator.Validate(req).IsValid.Should().Be(expectedValid);
    }

    /// <summary>
    /// [UI005_ServerSettingsValidator_ValidatesManagementBindAddressesAndPort] 管理画面待受 IP アドレス配列（空配列・不正文字列の拒否と IPv4/IPv6/0.0.0.0/:: の許可）およびポート番号・重複チェックを検証します。
    /// </summary>
    [Fact]
    public void UI005_ServerSettingsValidator_ValidatesManagementBindAddressesAndPort()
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

        validator.Validate(baseReq with { ManagementBindAddresses = ["127.0.0.1", "::1"], ManagementPort = 8443 }).IsValid.Should().BeTrue();
        validator.Validate(baseReq with { ManagementBindAddresses = ["0.0.0.0"], ManagementPort = 9443 }).IsValid.Should().BeTrue();
        validator.Validate(baseReq with { ManagementBindAddresses = ["::", "192.168.1.10"], ManagementPort = 8443 }).IsValid.Should().BeTrue();

        // Empty list, invalid IP string, invalid port, or overlapping FTP port must be rejected
        validator.Validate(baseReq with { ManagementBindAddresses = [] }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { ManagementBindAddresses = ["127.0.0.1", "invalid-host"] }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { ManagementBindAddresses = ["127.0.0.1"], ManagementPort = 0 }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { ManagementBindAddresses = ["127.0.0.1"], ManagementPort = 21 }).IsValid.Should().BeFalse();
    }

    /// <summary>
    /// [UI005_ManagementAccessControl_ValidatesFormatsMatchesCidrAndCachesDns] 管理画面 ACL の単一IP/CIDR/ホスト名形式検証、IPv4-mapped IPv6 正規化、60秒 DNS キャッシュおよび解決失敗時の安全な不一致動作を検証します。
    /// </summary>
    [Fact]
    public async Task UI005_ManagementAccessControl_ValidatesFormatsMatchesCidrAndCachesDns()
    {
        ManagementAccessControlService.IsValidAllowedClientEntry("192.168.1.50").Should().BeTrue();
        ManagementAccessControlService.IsValidAllowedClientEntry("::1").Should().BeTrue();
        ManagementAccessControlService.IsValidAllowedClientEntry("192.168.1.0/24").Should().BeTrue();
        ManagementAccessControlService.IsValidAllowedClientEntry("fe80::/10").Should().BeTrue();
        ManagementAccessControlService.IsValidAllowedClientEntry("0.0.0.0/0").Should().BeTrue();
        ManagementAccessControlService.IsValidAllowedClientEntry("::/0").Should().BeTrue();
        ManagementAccessControlService.IsValidAllowedClientEntry("admin-pc.local").Should().BeTrue();
        ManagementAccessControlService.IsValidAllowedClientEntry("ops.example.com").Should().BeTrue();

        ManagementAccessControlService.IsValidAllowedClientEntry("").Should().BeFalse();
        ManagementAccessControlService.IsValidAllowedClientEntry("192.168.1.0/33").Should().BeFalse();
        ManagementAccessControlService.IsValidAllowedClientEntry("999.999.999.999").Should().BeFalse();
        ManagementAccessControlService.IsValidAllowedClientEntry("bad/host/name").Should().BeFalse();

        var clock = new MutableTimeProvider(DateTimeOffset.Parse("2026-12-03T00:00:00Z"));
        int dnsCalls = 0;
        var svc = new ManagementAccessControlService(clock, (host, _) =>
        {
            dnsCalls++;
            if (host == "admin-pc.local")
            {
                return Task.FromResult(new[] { System.Net.IPAddress.Parse("192.168.1.50") });
            }

            throw new System.Net.Sockets.SocketException(11001);
        });

        svc.UpdatePolicy(["10.0.0.0/8", "admin-pc.local", "unreachable.invalid"], alwaysAllowLocalhost: true);

        // ::ffff:127.0.0.1 normalizes to loopback -> allowed
        (await svc.IsAllowedAsync(System.Net.IPAddress.Parse("::ffff:127.0.0.1"))).Should().BeTrue();
        // CIDR 10.0.0.0/8 match
        (await svc.IsAllowedAsync(System.Net.IPAddress.Parse("10.20.30.40"))).Should().BeTrue();
        // Hostname match uses 60-second cache
        (await svc.IsAllowedAsync(System.Net.IPAddress.Parse("192.168.1.50"))).Should().BeTrue();
        int callsAfterFirstHit = dnsCalls;
        (await svc.IsAllowedAsync(System.Net.IPAddress.Parse("192.168.1.50"))).Should().BeTrue();
        dnsCalls.Should().Be(callsAfterFirstHit);

        // After 61 seconds TTL expires and refreshes
        clock.CurrentUtc = clock.CurrentUtc.AddSeconds(61);
        (await svc.IsAllowedAsync(System.Net.IPAddress.Parse("192.168.1.50"))).Should().BeTrue();
        dnsCalls.Should().BeGreaterThan(callsAfterFirstHit);

        // Unmatched IP safely returns false even when unreachable.invalid throws DNS exception
        (await svc.IsAllowedAsync(System.Net.IPAddress.Parse("203.0.113.99"))).Should().BeFalse();

        var validator = new ServerSettingsValidator();
        var baseReq = new ServerSettingsUpdateRequest(21, 990, 8443, 50000, 50100, false, true, 100, 10);
        validator.Validate(baseReq with { ManagementAllowedClients = [], ManagementAlwaysAllowLocalhost = false }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { ManagementAllowedClients = ["bad host!"], ManagementAlwaysAllowLocalhost = true }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { ManagementAllowedClients = ["192.168.1.0/24", "admin-pc.local"], ManagementAlwaysAllowLocalhost = false }).IsValid.Should().BeTrue();
    }

    /// <summary>
    /// [UI007_AccountLockout_ValidatorAndPolicyHelperRules] アカウントロック設定バリデーション境界値と自動解除・有効期限判定ロジックを検証します。
    /// </summary>
    [Fact]
    public void UI007_AccountLockout_ValidatorAndPolicyHelperRules()
    {
        var validator = new ServerSettingsValidator();
        var baseReq = new ServerSettingsUpdateRequest(21, 990, 8443, 50000, 50100, false, true, 100, 10);

        validator.Validate(baseReq with
        {
            AdminLockoutEnabled = true,
            AdminMaxFailedAttempts = 5,
            AdminLockoutDurationHours = 0,
            FtpLockoutEnabled = true,
            FtpMaxFailedAttempts = 5,
            FtpLockoutDurationHours = 24,
        }).IsValid.Should().BeTrue();

        validator.Validate(baseReq with { AdminMaxFailedAttempts = 0 }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { AdminMaxFailedAttempts = 1001 }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { AdminLockoutDurationHours = -1 }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { AdminLockoutDurationHours = 87_601 }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { FtpMaxFailedAttempts = 0 }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { FtpMaxFailedAttempts = 1001 }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { FtpLockoutDurationHours = -1 }).IsValid.Should().BeFalse();
        validator.Validate(baseReq with { FtpLockoutDurationHours = 87_601 }).IsValid.Should().BeFalse();

        DateTimeOffset now = DateTimeOffset.Parse("2026-12-03T12:00:00Z");
        AccountLockoutPolicyService.ComputeLockedUntil(now, 0).Should().BeNull();
        AccountLockoutPolicyService.ComputeLockedUntil(now, 24).Should().Be(now.AddHours(24));

        // Permanent lock (lockedUntil == null) stays locked and is not expired
        AccountLockoutPolicyService.IsCurrentlyLocked(true, null, now).Should().BeTrue();
        AccountLockoutPolicyService.IsExpiredLock(true, null, now).Should().BeFalse();

        // Future lockedUntil stays locked and is not expired
        AccountLockoutPolicyService.IsCurrentlyLocked(true, now.AddMinutes(10), now).Should().BeTrue();
        AccountLockoutPolicyService.IsExpiredLock(true, now.AddMinutes(10), now).Should().BeFalse();

        // Past lockedUntil is no longer locked and is marked expired for DB reset
        AccountLockoutPolicyService.IsCurrentlyLocked(true, now.AddSeconds(-1), now).Should().BeFalse();
        AccountLockoutPolicyService.IsExpiredLock(true, now.AddSeconds(-1), now).Should().BeTrue();
    }

    /// <summary>
    /// [UI013_CertificateUploadValidator_ReturnsJapaneseFieldMessagesWithoutDuplicates]
    /// 手動証明書アップロード用バリデータが入力欄タイトルと一致した日本語エラーのみを返し、空欄時の形式エラー重複および英語プロパティ名を含まないことを検証します。
    /// </summary>
    [Fact]
    public void UI013_CertificateUploadValidator_ReturnsJapaneseFieldMessagesWithoutDuplicates()
    {
        var validator = new CertificateUploadValidator();

        // 1) 全項目未入力時: 3 項目各 1 件のみ返却され、形式エラー重複や英語プロパティ名が出ないこと
        var emptyReq = new CertificateUploadRequest(
            Name: "",
            Usage: "Ftps",
            CertPem: "",
            PrivateKeyPem: "",
            IsActive: true);
        FluentValidation.Results.ValidationResult emptyResult = validator.Validate(emptyReq);
        emptyResult.IsValid.Should().BeFalse();
        string[] emptyErrors = emptyResult.Errors.Select(e => e.ErrorMessage).ToArray();
        emptyErrors.Should().BeEquivalentTo([
            "証明書表示名を入力してください。",
            "PEM 証明書を入力してください。",
            "PEM 秘密鍵を入力してください。",
        ]);
        emptyErrors.Should().NotContain(e =>
            e.Contains("'Name'", StringComparison.Ordinal) ||
            e.Contains("'Cert Pem'", StringComparison.Ordinal) ||
            e.Contains("'Private Key Pem'", StringComparison.Ordinal) ||
            e.Contains("'Usage'", StringComparison.Ordinal));

        // 2) PEM 形式不正時: 日本語の形式エラーメッセージが返却されること
        var invalidPemReq = new CertificateUploadRequest(
            Name: "my-cert",
            Usage: "Both",
            CertPem: "invalid-cert-body",
            PrivateKeyPem: "invalid-key-body",
            IsActive: false);
        FluentValidation.Results.ValidationResult invalidPemResult = validator.Validate(invalidPemReq);
        invalidPemResult.IsValid.Should().BeFalse();
        string[] invalidPemErrors = invalidPemResult.Errors.Select(e => e.ErrorMessage).ToArray();
        invalidPemErrors.Should().BeEquivalentTo([
            "PEM 証明書の形式が正しくありません。-----BEGIN CERTIFICATE----- から始まる有効な PEM データを入力してください。",
            "PEM 秘密鍵の形式が正しくありません。有効な PEM 形式の秘密鍵データを入力してください。",
        ]);

        // 3) 用途不正時: 日本語エラーが返却されること
        var invalidUsageReq = new CertificateUploadRequest(
            Name: "my-cert",
            Usage: "InvalidUsage",
            CertPem: "-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----",
            PrivateKeyPem: "-----BEGIN PRIVATE KEY-----\nMIIE\n-----END PRIVATE KEY-----",
            IsActive: true);
        FluentValidation.Results.ValidationResult invalidUsageResult = validator.Validate(invalidUsageReq);
        invalidUsageResult.IsValid.Should().BeFalse();
        invalidUsageResult.Errors.Select(e => e.ErrorMessage).Should().ContainSingle(m => m.Contains("用途", StringComparison.Ordinal));

        // 4) 正常 PEM 指定時および PFX 指定時は通過すること
        validator.Validate(invalidUsageReq with { Usage = "Ftps" }).IsValid.Should().BeTrue();
        validator.Validate(new CertificateUploadRequest(
            Name: "pfx-cert",
            Usage: "ManagementHttps",
            CertPem: "",
            PrivateKeyPem: "",
            IsActive: true,
            PfxBase64: "MIIK")).IsValid.Should().BeTrue();
    }
}

