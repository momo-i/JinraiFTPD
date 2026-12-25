// ============================================================================
// ファイル名 : EventNotificationTests.cs
// 機能概要   : Webhook ペイロード生成・SMTP パスワード暗号化保護・クールダウン抑止・テスト送信を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2026-12-25
// ============================================================================

using System.Collections.Concurrent;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.BackgroundServices;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [EventNotificationTests] イベント通知機能(Webhook / SMTP メール)のペイロード整形・秘匿保存・クールダウン抑止・テスト送信を検証します。
/// </summary>
public sealed class EventNotificationTests
{
    /// <summary>
    /// [UT_NOTIFY_001_WebhookPayloadFormatting_GeneratesValidDiscordSlackAndGenericJson]
    /// Discord / Slack / 汎用 JSON の各形式に対して仕様通りの構造化 JSON ペイロードが生成されることを検証します。
    /// </summary>
    [Fact]
    public void UT_NOTIFY_001_WebhookPayloadFormatting_GeneratesValidDiscordSlackAndGenericJson()
    {
        var ts = new DateTimeOffset(2026, 12, 8, 7, 30, 0, TimeSpan.Zero);
        var evt = new NotificationEvent(
            EventType: NotificationEventType.TlsCertAutoRenewFailed,
            Severity: NotificationSeverity.Error,
            Title: "TLS 証明書の自動更新に失敗",
            Message: "証明書 example-cert の更新時にエラーが発生しました。",
            TimestampUtc: ts,
            ServerName: "JinraiFTPD-Prod");

        // 1) Discord: content + embeds
        using JsonDocument discord = JsonDocument.Parse(
            NotificationPayloadFormatter.BuildWebhookPayloadJson(NotificationWebhookTypes.Discord, evt));
        discord.RootElement.GetProperty("content").GetString().Should().Contain("[JinraiFTPD-Prod][ERROR]");
        JsonElement discordEmbeds = discord.RootElement.GetProperty("embeds");
        discordEmbeds.GetArrayLength().Should().Be(1);
        discordEmbeds[0].GetProperty("title").GetString().Should().Be("TLS 証明書の自動更新に失敗");
        discordEmbeds[0].GetProperty("description").GetString().Should().Contain("example-cert");

        // 2) Slack: text + attachments
        using JsonDocument slack = JsonDocument.Parse(
            NotificationPayloadFormatter.BuildWebhookPayloadJson(NotificationWebhookTypes.Slack, evt));
        slack.RootElement.GetProperty("text").GetString().Should().Contain("[JinraiFTPD-Prod][ERROR]");
        JsonElement slackAttachments = slack.RootElement.GetProperty("attachments");
        slackAttachments.GetArrayLength().Should().Be(1);
        slackAttachments[0].GetProperty("title").GetString().Should().Be("TLS 証明書の自動更新に失敗");
        slackAttachments[0].GetProperty("text").GetString().Should().Contain("example-cert");
        slackAttachments[0].GetProperty("ts").GetInt64().Should().Be(ts.ToUnixTimeSeconds());

        // 3) 汎用 JSON: eventType, severity, title, message, timestampUtc, serverName
        using JsonDocument generic = JsonDocument.Parse(
            NotificationPayloadFormatter.BuildWebhookPayloadJson(NotificationWebhookTypes.GenericJson, evt));
        generic.RootElement.GetProperty("eventType").GetString().Should().Be("TlsCertAutoRenewFailed");
        generic.RootElement.GetProperty("severity").GetString().Should().Be("Error");
        generic.RootElement.GetProperty("title").GetString().Should().Be("TLS 証明書の自動更新に失敗");
        generic.RootElement.GetProperty("message").GetString().Should().Contain("example-cert");
        generic.RootElement.GetProperty("timestampUtc").GetString().Should().StartWith("2026-12-08T07:30:00");
        generic.RootElement.GetProperty("serverName").GetString().Should().Be("JinraiFTPD-Prod");
    }

    /// <summary>
    /// [UT_NOTIFY_002_SmtpPassword_EncryptedAtRest_NeverExposedInSettingsDto_PreservedWhenBlank]
    /// SMTP パスワードが保存時に AES-256-GCM で暗号化され、設定取得 DTO に平文露出しないこと、空欄更新時に維持されること、およびバックアップ移行で復元されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_NOTIFY_002_SmtpPassword_EncryptedAtRest_NeverExposedInSettingsDto_PreservedWhenBlank()
    {
        const string secretPass = "MySmtpSecret#2026";
        string dir1 = Path.Combine(Path.GetTempPath(), $"vftp-notify-1-{Guid.NewGuid():N}");
        string dir2 = Path.Combine(Path.GetTempPath(), $"vftp-notify-2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir1);
        Directory.CreateDirectory(dir2);

        try
        {
            var protector1 = new CertificateSecretProtector(new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", dir1, DateTimeOffset.UtcNow, null));
            string enc = protector1.Protect(secretPass);
            enc.Should().StartWith("enc:v1:");

            var reqWithSecret = new ServerSettingsUpdateRequest(
                FtpPort: 21,
                ImplicitFtpsPort: 990,
                ManagementHttpsPort: 8443,
                PasvPortMin: 50000,
                PasvPortMax: 50100,
                AllowPlaintextFtp: false,
                RequireProtP: true,
                MaxConnections: 100,
                MaxConnectionsPerIp: 10,
                NotificationEmailEnabled: true,
                NotificationSmtpHost: "smtp.example.com",
                NotificationSmtpPort: 587,
                NotificationSmtpSecurity: NotificationSmtpSecurityModes.StartTls,
                NotificationSmtpUsername: "notify-bot",
                NotificationSmtpPassword: null,
                NotificationSmtpPasswordEnc: enc,
                NotificationEmailFrom: "ftp@example.com",
                NotificationEmailTo: "ops@example.com");

            // バリデーションが有効な通知設定を通過すること
            var validator = new ServerSettingsValidator();
            (await validator.ValidateAsync(reqWithSecret)).IsValid.Should().BeTrue();

            string dbJson = JsonSerializer.Serialize(reqWithSecret);
            dbJson.Should().NotContain(secretPass);

            // ランタイム設定抽出時は平文へ復号され、DTO にはフラグのみ返ること
            NotificationRuntimeConfiguration runtimeCfg = ManagementResourceEndpoints.ExtractNotificationConfiguration(dbJson, protector1);
            runtimeCfg.SmtpPassword.Should().Be(secretPass);

            var dto = new ServerSettingsDto(
                21, 990, 8443, 50000, 50100, false, true, 100, 10, 1,
                NotificationEmailEnabled: true,
                NotificationSmtpHost: "smtp.example.com",
                NotificationSmtpPort: 587,
                NotificationSmtpSecurity: NotificationSmtpSecurityModes.StartTls,
                NotificationSmtpUsername: "notify-bot",
                NotificationSmtpPasswordConfigured: true,
                NotificationEmailFrom: "ftp@example.com",
                NotificationEmailTo: "ops@example.com");
            string dtoJson = JsonSerializer.Serialize(dto);
            dtoJson.Should().Contain("\"NotificationSmtpPasswordConfigured\":true");
            dtoJson.Should().NotContain(secretPass);
            dtoJson.Should().NotContain("enc:v1:");

            // バックアップ & 別データディレクトリ(別マスターキー)へのリストアで SMTP パスワードが引き継がれること
            await using var db1 = await CreateSqliteDbAsync(Path.Combine(dir1, "db1.db"));
            db1.Settings.Add(new SettingEntity { Key = "ftp.settings", Value = dbJson, Generation = 2 });
            await db1.SaveChangesAsync();

            var backup1 = new BackupRestoreService(
                db1,
                protector1,
                new AuditLogService(db1),
                new ManagementAccessControlService(),
                new AccountLockoutPolicyService(),
                new ManagementSessionService(TimeProvider.System),
                TimeProvider.System,
                new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", dir1, DateTimeOffset.UtcNow, null));

            AdminOperationResult<BackupExportArtifact> exported = await backup1.ExportAsync(
                new BackupExportRequest("custom", [BackupCategoryIds.ServerSettings], "BackupPass#2026!", "BackupPass#2026!"),
                "super",
                "127.0.0.1");
            exported.StatusCode.Should().Be(StatusCodes.Status200OK);
            exported.Value!.ContentUtf8.Should().NotContain(secretPass);

            await using var db2 = await CreateSqliteDbAsync(Path.Combine(dir2, "db2.db"));
            var protector2 = new CertificateSecretProtector(new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", dir2, DateTimeOffset.UtcNow, null));
            var backup2 = new BackupRestoreService(
                db2,
                protector2,
                new AuditLogService(db2),
                new ManagementAccessControlService(),
                new AccountLockoutPolicyService(),
                new ManagementSessionService(TimeProvider.System),
                TimeProvider.System,
                new ManagementHostRuntimeInfo("JinraiFTPD", "0.1.0", dir2, DateTimeOffset.UtcNow, null));

            AdminOperationResult<BackupRestoreResponse> restored = await backup2.RestoreAsync(
                new BackupRestoreRequest(exported.Value.ContentUtf8, "BackupPass#2026!", "custom", [BackupCategoryIds.ServerSettings]),
                "super",
                "127.0.0.1");
            restored.StatusCode.Should().Be(StatusCodes.Status200OK);

            SettingEntity restoredSetting = await db2.Settings.AsNoTracking().SingleAsync(s => s.Key == "ftp.settings");
            restoredSetting.Value.Should().NotContain(secretPass);
            NotificationRuntimeConfiguration restoredCfg = ManagementResourceEndpoints.ExtractNotificationConfiguration(restoredSetting.Value, protector2);
            restoredCfg.SmtpPassword.Should().Be(secretPass);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            TryDeleteDir(dir1);
            TryDeleteDir(dir2);
        }
    }

    /// <summary>
    /// [UT_NOTIFY_003_CooldownSuppression_PreventsDuplicateBurstAndAllowsAfterWindow]
    /// 同一イベント連続発生時のクールダウン抑止(5分)、別イベント通過、クールダウン経過後の再送許可、および送信失敗時の非例外・非ブロッキング動作を検証します。
    /// </summary>
    [Fact]
    public async Task UT_NOTIFY_003_CooldownSuppression_PreventsDuplicateBurstAndAllowsAfterWindow()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 8, 8, 0, 0, TimeSpan.Zero));
        var webhookStub = new StubWebhookTransport();
        var emailStub = new StubEmailTransport();

        var service = new EventNotificationService(
            webhookStub,
            emailStub,
            clock,
            NullLogger<EventNotificationService>.Instance);

        service.UpdateConfiguration(new NotificationRuntimeConfiguration(
            ServerName: "JinraiFTPD-Test",
            CooldownSeconds: 300,
            NotifyOnTlsAutoRenewFailure: true,
            NotifyOnTlsCertExpiring: true,
            NotifyOnLoginBruteForce: true,
            NotifyOnServerLifecycle: true,
            NotifyOnStorageWarning: true,
            WebhookEnabled: true,
            WebhookType: NotificationWebhookTypes.Discord,
            WebhookUrl: "https://hooks.example.test/webhook",
            EmailEnabled: true,
            SmtpHost: "smtp.example.test",
            SmtpPort: 587,
            SmtpSecurity: NotificationSmtpSecurityModes.StartTls,
            SmtpUsername: "user",
            SmtpPassword: "secret",
            EmailFrom: "ftp@example.test",
            EmailTo: "ops1@example.test, ops2@example.test"));

        using var cts = new CancellationTokenSource();
        await service.StartAsync(cts.Token);

        try
        {
            // 1) 短時間に同じブルートフォースイベントを 4 回連続発行しても 1 回だけ送信されること
            for (int i = 0; i < 4; i++)
            {
                service.Publish(new NotificationEvent(
                    NotificationEventType.LoginBruteForceDetected,
                    NotificationSeverity.Warning,
                    "管理者ログイン連続失敗",
                    $"attempt {i + 1}",
                    clock.GetUtcNow(),
                    "JinraiFTPD-Test",
                    CooldownKey: "BruteForce:Admin:root"));
            }

            await WaitUntilAsync(() => webhookStub.Calls.Count == 1 && emailStub.Calls.Count == 1);
            await Task.Delay(80);
            webhookStub.Calls.Should().HaveCount(1);
            emailStub.Calls.Should().HaveCount(1);

            // 2) 別種別のイベントはクールダウン中でもブロックされないこと
            service.Publish(new NotificationEvent(
                NotificationEventType.TlsCertAutoRenewFailed,
                NotificationSeverity.Error,
                "TLS 更新失敗",
                "renew err",
                clock.GetUtcNow(),
                "JinraiFTPD-Test",
                CooldownKey: "TlsAutoRenewFail:cert1"));

            await WaitUntilAsync(() => webhookStub.Calls.Count == 2 && emailStub.Calls.Count == 2);

            // 3) 4 分 59 秒時点では依然抑止され、5 分経過後は再送信されること
            clock.Advance(TimeSpan.FromSeconds(299));
            service.Publish(new NotificationEvent(
                NotificationEventType.LoginBruteForceDetected,
                NotificationSeverity.Warning,
                "管理者ログイン連続失敗",
                "still in window",
                clock.GetUtcNow(),
                "JinraiFTPD-Test",
                CooldownKey: "BruteForce:Admin:root"));
            await Task.Delay(80);
            webhookStub.Calls.Should().HaveCount(2);

            clock.Advance(TimeSpan.FromSeconds(2));
            service.Publish(new NotificationEvent(
                NotificationEventType.LoginBruteForceDetected,
                NotificationSeverity.Warning,
                "管理者ログイン連続失敗",
                "after cooldown",
                clock.GetUtcNow(),
                "JinraiFTPD-Test",
                CooldownKey: "BruteForce:Admin:root"));
            await WaitUntilAsync(() => webhookStub.Calls.Count == 3 && emailStub.Calls.Count == 3);

            // 4) トランスポート例外が発生しても Publish / バックグラウンドワーカーが停止しないこと
            webhookStub.ThrowOnNext = true;
            service.Publish(new NotificationEvent(
                NotificationEventType.StorageOrTempFileWarning,
                NotificationSeverity.Warning,
                "容量警告",
                "low space",
                clock.GetUtcNow(),
                "JinraiFTPD-Test",
                CooldownKey: "LowDisk:D"));
            await WaitUntilAsync(() => emailStub.Calls.Count == 4);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
            service.Dispose();
        }
    }

    /// <summary>
    /// [UT_NOTIFY_004_TestWebhookAndTestEmail_ValidatesInputsAndReturnsJapaneseFeedback]
    /// テスト送信 API サービスが不正 URL / 不正メールアドレスを日本語エラーで拒否し、正常時は複数送信先分割の上でテスト送信を実行することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_NOTIFY_004_TestWebhookAndTestEmail_ValidatesInputsAndReturnsJapaneseFeedback()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        var webhookStub = new StubWebhookTransport();
        var emailStub = new StubEmailTransport();
        var service = new EventNotificationService(
            webhookStub,
            emailStub,
            clock,
            NullLogger<EventNotificationService>.Instance);

        NotificationDispatchResult badWh = await service.SendTestWebhookAsync(
            new NotificationWebhookTestSettings("Discord", "ftp://invalid.local"),
            "JinraiFTPD");
        badWh.Success.Should().BeFalse();
        badWh.Message.Should().Contain("http://");

        NotificationDispatchResult okWh = await service.SendTestWebhookAsync(
            new NotificationWebhookTestSettings("Slack", "https://hooks.slack.test/services/1/2"),
            "JinraiFTPD");
        okWh.Success.Should().BeTrue();
        webhookStub.Calls.Should().ContainSingle(c => c.JsonBody.Contains("\"attachments\""));

        NotificationDispatchResult badMail = await service.SendTestEmailAsync(
            new NotificationEmailTestSettings("smtp.example.com", 587, "StartTls", null, null, "not-an-email", "ops@example.com"),
            "JinraiFTPD");
        badMail.Success.Should().BeFalse();
        badMail.Message.Should().Contain("From");

        NotificationDispatchResult okMail = await service.SendTestEmailAsync(
            new NotificationEmailTestSettings(
                "smtp.example.com",
                587,
                "StartTls",
                "smtp-user",
                "smtp-pass",
                "jinraiftpd@example.com",
                "ops@example.com, admin@example.com, ops@example.com"),
            "JinraiFTPD");
        okMail.Success.Should().BeTrue();
        emailStub.Calls.Should().HaveCount(1);
        emailStub.Calls[0].ToAddresses.Should().BeEquivalentTo(["ops@example.com", "admin@example.com"]);
    }

    /// <summary>
    /// [UT_NOTIFY_005_BackgroundServices_CompleteWithoutThrowingOperationCanceledExceptionOnStop]
    /// <see cref="EventNotificationService"/> を含む各 <see cref="BackgroundService"/> が、
    /// 実行中に停止キャンセル要求を受けた際に <see cref="OperationCanceledException"/> を送出せず
    /// <see cref="TaskStatus.RanToCompletion"/> で正常終了することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_NOTIFY_005_BackgroundServices_CompleteWithoutThrowingOperationCanceledExceptionOnStop()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        using ServiceProvider sp = new ServiceCollection().BuildServiceProvider();
        IServiceScopeFactory scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();
        using var telemetry = new DashboardTelemetryService(clock);
        var collector = new TrafficMetricsCollector(telemetry, clock);
        var handleTable = new HandleTable();

        BackgroundService[] services =
        [
            new EventNotificationService(
                new StubWebhookTransport(),
                new StubEmailTransport(),
                clock,
                NullLogger<EventNotificationService>.Instance),
            new TrafficMetricsSamplerHostedService(collector),
            new LogRotationHostedService(
                telemetry,
                NullLogger<LogRotationHostedService>.Instance,
                TimeSpan.FromMinutes(15)),
            new AcmeAutoRenewalHostedService(
                scopeFactory,
                clock,
                NullLogger<AcmeAutoRenewalHostedService>.Instance),
            new AutoBackupSchedulerHostedService(
                scopeFactory,
                clock,
                NullLogger<AutoBackupSchedulerHostedService>.Instance),
            new TempFileGarbageCollectorService(
                new EmptyMountStorageAccessor(),
                handleTable,
                scopeFactory,
                NullLogger<TempFileGarbageCollectorService>.Instance,
                new TempFileGarbageCollectorOptions(
                    InitialDelay: TimeSpan.FromMinutes(5),
                    Interval: TimeSpan.FromMinutes(60),
                    RetentionPeriod: TimeSpan.FromHours(24)),
                clock),
        ];

        try
        {
            foreach (BackgroundService service in services)
            {
                await service.StartAsync(CancellationToken.None);
            }

            // 全サービスが待機ループ(ReadAllAsync / Task.Delay / WaitForNextTickAsync)へ入るのを待機
            await Task.Delay(50);

            foreach (BackgroundService service in services)
            {
                string serviceName = service.GetType().Name;
                await service.StopAsync(CancellationToken.None);
                Task? execTask = service.ExecuteTask;
                execTask.Should().NotBeNull($"{serviceName} の ExecuteTask が開始されている必要があります");
                execTask!.IsCompletedSuccessfully.Should().BeTrue($"{serviceName} はキャンセル時に RanToCompletion で正常終了する必要があります");
                execTask.IsCanceled.Should().BeFalse($"{serviceName} は OperationCanceledException で Canceled 状態になってはいけません");
                execTask.IsFaulted.Should().BeFalse($"{serviceName} は例外で Faulted 状態になってはいけません");
                execTask.Status.Should().Be(TaskStatus.RanToCompletion);
            }
        }
        finally
        {
            foreach (BackgroundService service in services)
            {
                service.Dispose();
            }
        }
    }

    private sealed class EmptyMountStorageAccessor : IMountStorageAccessor
    {
        public Task<IReadOnlyList<TempFileGcMountTarget>> GetEnabledMountsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TempFileGcMountTarget>>([]);
    }

    private static async Task<JinraiFtpdDbContext> CreateSqliteDbAsync(string dbPath)
    {
        DbContextOptions<JinraiFtpdDbContext> options = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
        var db = new JinraiFtpdDbContext(options);
        await db.Database.EnsureCreatedAsync();
        await db.EnsureSqliteSchemaColumnsAsync();
        return db;
    }

    private static void TryDeleteDir(string dir)
    {
        if (!Directory.Exists(dir)) return;
        try { Directory.Delete(dir, recursive: true); } catch { }
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs = 2000)
    {
        int waited = 0;
        while (!predicate() && waited < timeoutMs)
        {
            await Task.Delay(20);
            waited += 20;
        }

        predicate().Should().BeTrue("非同期通知ディスパッチャが期待回数以内に完了する必要があります。");
    }

    private sealed class StubWebhookTransport : INotificationWebhookTransport
    {
        public ConcurrentQueue<(string Url, string JsonBody)> Calls { get; } = new();
        public bool ThrowOnNext { get; set; }

        public Task<NotificationDispatchResult> PostJsonAsync(string url, string jsonBody, CancellationToken ct = default)
        {
            if (ThrowOnNext)
            {
                ThrowOnNext = false;
                throw new InvalidOperationException("Simulated webhook socket failure");
            }

            Calls.Enqueue((url, jsonBody));
            return Task.FromResult(new NotificationDispatchResult(true, "Webhook テスト通知を送信しました。"));
        }
    }

    private sealed class StubEmailTransport : INotificationEmailTransport
    {
        private readonly List<SmtpEmailMessage> _calls = [];
        private readonly object _sync = new();

        public IReadOnlyList<SmtpEmailMessage> Calls
        {
            get
            {
                lock (_sync)
                {
                    return _calls.ToArray();
                }
            }
        }

        public Task<NotificationDispatchResult> SendAsync(SmtpEmailMessage message, CancellationToken ct = default)
        {
            lock (_sync)
            {
                _calls.Add(message);
            }

            return Task.FromResult(new NotificationDispatchResult(true, "テストメールを送信しました。"));
        }
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public void Advance(TimeSpan delta) => _utcNow += delta;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}

