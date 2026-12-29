// ============================================================================
// ファイル名 : AdvancedAccessControlTests.cs
// 機能概要   : IPv4/IPv6 CIDR 統合ルール・接続許可時間帯・同時接続上限・有効期限通知・DB 移行・.jfbak 復元の単体・結合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-29
// ============================================================================

using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Contracts.Auth;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Host;
using JinraiFTPD.Host.Auth;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;
using Xunit;

namespace JinraiFTPD.UnitTests.Security;

/// <summary>
/// [AdvancedAccessControlTests] v1.5.2 Step 1 のアクセス制御高度化バックエンド基盤を網羅検証します。
/// </summary>
public sealed class AdvancedAccessControlTests
{
    /// <summary>
    /// [UT_AAC_001_IpCidr_Ipv4Ipv6AndMappedNormalization] IPv4/IPv6 単一・CIDR・IPv4 射影 IPv6 の透過正規化と一致判定を検証します。
    /// </summary>
    [Fact]
    public void UT_AAC_001_IpCidr_Ipv4Ipv6AndMappedNormalization()
    {
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("203.0.113.10"), "203.0.113.10").Should().BeTrue();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("203.0.113.11"), "203.0.113.10").Should().BeFalse();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("192.168.1.250"), "192.168.1.0/24").Should().BeTrue();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("192.168.2.1"), "192.168.1.0/24").Should().BeFalse();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("10.0.0.1"), "0.0.0.0/0").Should().BeTrue();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("192.168.1.5"), "192.168.1.55/24").Should().BeTrue();

        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("2001:db8::1"), "2001:db8::1").Should().BeTrue();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("2001:db8::2"), "2001:db8::1").Should().BeFalse();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("2001:db8:abcd::1"), "2001:db8::/32").Should().BeTrue();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("2001:db9::1"), "2001:db8::/32").Should().BeFalse();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("fe80::1"), "::/0").Should().BeTrue();

        // IPv4 射影 IPv6 の双方向透過正規化
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("::ffff:192.168.1.5"), "192.168.1.0/24").Should().BeTrue();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("192.168.1.5"), "::ffff:192.168.1.0/120").Should().BeTrue();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("::ffff:192.168.1.5"), "::ffff:192.168.1.5").Should().BeTrue();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("::ffff:192.168.2.5"), "192.168.1.0/24").Should().BeFalse();

        // 異ファミリーは不一致
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("192.168.1.5"), "::/0").Should().BeFalse();
        IpCidrRuleEvaluator.MatchesCidr(IPAddress.Parse("2001:db8::1"), "0.0.0.0/0").Should().BeFalse();
    }

    /// <summary>
    /// [UT_AAC_002_IpCidr_HierarchyDenyPriorityAndLegacyCompat] 階層評価の Deny 最優先・Allow 継承・旧パターン互換を検証します。
    /// </summary>
    [Fact]
    public void UT_AAC_002_IpCidr_HierarchyDenyPriorityAndLegacyCompat()
    {
        IpAccessRule[] serverRules =
        [
            new("allow", "10.0.0.0/8"),
            new("deny", "10.99.0.0/16"),
        ];
        IReadOnlyList<IpAccessRule>[] groupRuleSets =
        [
            [
                new("allow", "10.1.0.0/16"),
                new("deny", "10.1.9.9"),
            ],
        ];
        IpAccessRule[] userRules =
        [
            new("allow", "10.2.0.0/16"),
        ];

        // サーバー Deny は最優先で拒否
        IpCidrRuleEvaluator.EvaluateHierarchy("10.99.1.1", serverRules, groupRuleSets, userRules)
            .Should().BeEquivalentTo(new { IsAllowed = false, MatchedScope = "Server", Reason = "explicit_deny" });

        // グループ Deny もユーザー Allow より優先して拒否
        IpCidrRuleEvaluator.EvaluateHierarchy("10.1.9.9", serverRules, groupRuleSets, userRules)
            .Should().BeEquivalentTo(new { IsAllowed = false, MatchedScope = "Group", Reason = "explicit_deny" });

        // ユーザー Allow がある場合はグループ Allow より優先 (ただしサーバー Allow も満たす必要がある)
        IpCidrRuleEvaluator.EvaluateHierarchy("10.2.3.4", serverRules, groupRuleSets, userRules).IsAllowed.Should().BeTrue();
        IpCidrRuleEvaluator.EvaluateHierarchy("10.1.3.4", serverRules, groupRuleSets, userRules)
            .Should().BeEquivalentTo(new { IsAllowed = false, MatchedScope = "User" });

        // ユーザー Allow 未定義時はグループ Allow を継承
        IpCidrRuleEvaluator.EvaluateHierarchy("10.1.3.4", serverRules, groupRuleSets, userRules: null).IsAllowed.Should().BeTrue();
        IpCidrRuleEvaluator.EvaluateHierarchy("10.2.3.4", serverRules, groupRuleSets, userRules: null)
            .Should().BeEquivalentTo(new { IsAllowed = false, MatchedScope = "Group" });

        // ユーザー Allow がサーバー Allow の外なら拒否
        IpAccessRule[] outOfServerUser = [new("allow", "192.168.1.0/24")];
        IpCidrRuleEvaluator.EvaluateHierarchy("192.168.1.10", serverRules, null, outOfServerUser)
            .Should().BeEquivalentTo(new { IsAllowed = false, MatchedScope = "Server" });

        // 旧形式 AllowedIpPatterns の後方互換(ワイルドカードと ! 拒否)
        IpCidrRuleEvaluator.EvaluateHierarchy("192.168.1.50", null, null, null, "192.168.1.*\n!192.168.1.99").IsAllowed.Should().BeTrue();
        IpCidrRuleEvaluator.EvaluateHierarchy("192.168.1.99", null, null, null, "192.168.1.*\n!192.168.1.99").IsAllowed.Should().BeFalse();
        IpCidrRuleEvaluator.EvaluateHierarchy("10.0.0.1", null, null, null, "192.168.1.*").IsAllowed.Should().BeFalse();
    }

    /// <summary>
    /// [UT_AAC_003_IpCidr_ValidationRejectsInvalidAndOverLimit] 不正 CIDR・プレフィックス範囲外・操作不正・256 件超過の拒否を検証します。
    /// </summary>
    [Fact]
    public void UT_AAC_003_IpCidr_ValidationRejectsInvalidAndOverLimit()
    {
        IpCidrRuleEvaluator.ValidateRules([new("allow", "192.168.1.0/33")]).IsValid.Should().BeFalse();
        IpCidrRuleEvaluator.ValidateRules([new("allow", "2001:db8::/129")]).IsValid.Should().BeFalse();
        IpCidrRuleEvaluator.ValidateRules([new("allow", "192.168.1.0/-1")]).IsValid.Should().BeFalse();
        IpCidrRuleEvaluator.ValidateRules([new("allow", "")]).IsValid.Should().BeFalse();
        IpCidrRuleEvaluator.ValidateRules([new("allow", "not-an-ip")]).IsValid.Should().BeFalse();
        IpCidrRuleEvaluator.ValidateRules([new("block", "192.168.1.0/24")]).IsValid.Should().BeFalse();

        IpAccessRule[] tooMany = Enumerable.Range(0, IpCidrRuleEvaluator.MaxRulesPerScope + 1)
            .Select(i => new IpAccessRule("allow", $"10.0.{i / 256}.{i % 256}/32"))
            .ToArray();
        IpCidrRuleEvaluator.ValidateRules(tooMany, "サーバー全体").IsValid.Should().BeFalse();
    }

    /// <summary>
    /// [UT_AAC_004_Schedule_NormalOvernightBoundaryAndTimeZone] 通常レンジ・日跨ぎ・境界値(24:00 含む)・タイムゾーン変換を検証します。
    /// </summary>
    [Fact]
    public void UT_AAC_004_Schedule_NormalOvernightBoundaryAndTimeZone()
    {
        // 通常レンジ: 月曜 09:00〜18:00 (UTC)
        var normal = new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "09:00", "18:00")]);
        AccessScheduleEvaluator.IsWithinSchedule(normal, new DateTimeOffset(2026, 12, 21, 8, 59, 59, TimeSpan.Zero)).Should().BeFalse();
        AccessScheduleEvaluator.IsWithinSchedule(normal, new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero)).Should().BeTrue();
        AccessScheduleEvaluator.IsWithinSchedule(normal, new DateTimeOffset(2026, 12, 21, 17, 59, 59, TimeSpan.Zero)).Should().BeTrue();
        AccessScheduleEvaluator.IsWithinSchedule(normal, new DateTimeOffset(2026, 12, 21, 18, 0, 0, TimeSpan.Zero)).Should().BeFalse();

        // 24:00 終端
        var untilMidnight = new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "20:00", "24:00")]);
        AccessScheduleEvaluator.IsWithinSchedule(untilMidnight, new DateTimeOffset(2026, 12, 21, 23, 59, 59, TimeSpan.Zero)).Should().BeTrue();
        AccessScheduleEvaluator.IsWithinSchedule(untilMidnight, new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero)).Should().BeFalse();

        // 日跨ぎ: 金曜(5) 22:00〜06:00 -> 土曜(6) 05:59 許可・06:00 拒否・日曜(0) 05:59 拒否
        var overnight = new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([5], "22:00", "06:00")]);
        AccessScheduleEvaluator.IsWithinSchedule(overnight, new DateTimeOffset(2026, 12, 25, 22, 0, 0, TimeSpan.Zero)).Should().BeTrue();
        AccessScheduleEvaluator.IsWithinSchedule(overnight, new DateTimeOffset(2026, 12, 26, 5, 59, 59, TimeSpan.Zero)).Should().BeTrue();
        AccessScheduleEvaluator.IsWithinSchedule(overnight, new DateTimeOffset(2026, 12, 26, 6, 0, 0, TimeSpan.Zero)).Should().BeFalse();
        AccessScheduleEvaluator.IsWithinSchedule(overnight, new DateTimeOffset(2026, 12, 27, 5, 59, 59, TimeSpan.Zero)).Should().BeFalse();

        // 土曜(6) 22:00〜06:00 -> 日曜(0) 05:59 許可
        var satOvernight = new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([6], "22:00", "06:00")]);
        AccessScheduleEvaluator.IsWithinSchedule(satOvernight, new DateTimeOffset(2026, 12, 27, 5, 59, 59, TimeSpan.Zero)).Should().BeTrue();

        // タイムゾーン変換: 2026-12-21 00:30 UTC == 2026-12-21 09:30 JST (月曜 09:00〜18:00 JST)
        string tokyoTzId = AccessScheduleEvaluator.TryResolveTimeZone("Asia/Tokyo", out _) ? "Asia/Tokyo" : "Tokyo Standard Time";
        var jstSchedule = new AccessTimeSchedule(true, tokyoTzId, [new AccessTimeWindow([1], "09:00", "18:00")]);
        AccessScheduleEvaluator.IsWithinSchedule(jstSchedule, new DateTimeOffset(2026, 12, 21, 0, 30, 0, TimeSpan.Zero)).Should().BeTrue();
        AccessScheduleEvaluator.IsWithinSchedule(jstSchedule, new DateTimeOffset(2026, 12, 20, 23, 59, 0, TimeSpan.Zero)).Should().BeFalse();
    }

    /// <summary>
    /// [UT_AAC_005_Schedule_ValidationAndInheritance] スケジュール検証とユーザー優先・複数グループ和集合継承を検証します。
    /// </summary>
    [Fact]
    public void UT_AAC_005_Schedule_ValidationAndInheritance()
    {
        AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(true, "UTC", [])).IsValid.Should().BeFalse();
        AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "09:00", "09:00")])).IsValid.Should().BeFalse();
        AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(true, "Invalid/TimeZone", [new AccessTimeWindow([1], "09:00", "10:00")])).IsValid.Should().BeFalse();
        AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([7], "09:00", "10:00")])).IsValid.Should().BeFalse();
        AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "09:00", "24:01")])).IsValid.Should().BeFalse();

        AccessTimeWindow[] tooManyRules = Enumerable.Range(0, AccessScheduleEvaluator.MaxRules + 1)
            .Select(_ => new AccessTimeWindow([1], "09:00", "10:00"))
            .ToArray();
        AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(true, "UTC", tooManyRules)).IsValid.Should().BeFalse();

        var morning = new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "08:00", "12:00")]);
        var afternoon = new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "13:00", "17:00")]);
        var userOnlyNight = new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "20:00", "22:00")]);

        var monday14 = new DateTimeOffset(2026, 12, 21, 14, 0, 0, TimeSpan.Zero);
        var monday1230 = new DateTimeOffset(2026, 12, 21, 12, 30, 0, TimeSpan.Zero);

        // ユーザー無効時はグループ和集合
        AccessScheduleEvaluator.EvaluateHierarchy(monday14, null, [morning, afternoon]).IsAllowed.Should().BeTrue();
        AccessScheduleEvaluator.EvaluateHierarchy(monday1230, null, [morning, afternoon]).IsAllowed.Should().BeFalse();

        // ユーザー有効時はユーザー優先
        AccessScheduleEvaluator.EvaluateHierarchy(monday14, userOnlyNight, [morning, afternoon])
            .Should().BeEquivalentTo(new { IsAllowed = false, MatchedScope = "User" });

        // 両方無効時は常時許可
        AccessScheduleEvaluator.EvaluateHierarchy(monday1230, new AccessTimeSchedule(false), [new AccessTimeSchedule(false)]).IsAllowed.Should().BeTrue();
    }

    /// <summary>
    /// [UT_AAC_006_AuthPipeline_ScheduleConcurrentLimitsAndAudit] 認証パイプラインでの時間帯拒否・同時接続上限(FTPS/SFTP 合算)・グループ合計上限・監査ログ/SIEM 通知を検証します。
    /// </summary>
    [Fact]
    public async Task UT_AAC_006_AuthPipeline_ScheduleConcurrentLimitsAndAudit()
    {
        await using TestEnv env = await TestEnv.CreateAsync(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));
        var hasher = new PasswordHasher();
        var sink = new RecordingObservabilitySink();
        var sessionStore = new ActiveSessionStore();
        var authRegistry = new FtpAuthProviderRegistry([new StubExternalAuthProvider("ldap", "ext_user", "secret-pass", ["Ops"])]);

        ParsedSshPublicKey validKey = CreateTestEd25519Key();
        Guid opsGroupId;
        Guid aliceId;
        Guid bobId;

        using (IServiceScope scope = env.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var opsGroup = new FtpGroupEntity
            {
                Id = Guid.CreateVersion7(),
                Name = "Ops",
                IsEnabled = true,
                MaxConcurrentConnections = 2,
                AccessScheduleJson = AccessScheduleEvaluator.SerializeSchedule(
                    new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "09:00", "18:00")])),
            };
            var alice = new FtpUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "alice",
                PasswordHash = hasher.HashPassword("Passw0rd!"),
                IsEnabled = true,
                MaxConcurrentConnections = 2,
            };
            var bob = new FtpUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "bob",
                PasswordHash = hasher.HashPassword("Passw0rd!"),
                IsEnabled = true,
                MaxConcurrentConnections = 0, // 無制限だがグループ上限 2 に従う
            };
            alice.UserGroups.Add(new FtpUserGroupEntity { UserId = alice.Id, GroupId = opsGroup.Id });
            bob.UserGroups.Add(new FtpUserGroupEntity { UserId = bob.Id, GroupId = opsGroup.Id });
            alice.SshKeys.Add(new FtpUserSshKeyEntity
            {
                Id = Guid.CreateVersion7(),
                FtpUserId = alice.Id,
                Label = "main",
                Algorithm = validKey.Algorithm,
                PublicKeyOpenSsh = validKey.NormalizedOpenSsh,
                PublicKeyBlobBase64 = validKey.KeyBlobBase64,
                FingerprintSha256 = validKey.FingerprintSha256,
            });
            db.FtpGroups.Add(opsGroup);
            db.FtpUsers.AddRange(alice, bob);
            await db.SaveChangesAsync();

            opsGroupId = opsGroup.Id;
            aliceId = alice.Id;
            bobId = bob.Id;
        }

        var authenticator = new DbUserAuthenticator(
            env.Services.GetRequiredService<IServiceScopeFactory>(),
            hasher,
            timeProvider: env.Clock,
            authProviderRegistry: authRegistry,
            sessionStore: sessionStore,
            observabilitySinks: [sink]);

        var denialRecorder = new HostConcurrentLimitDenialRecorder(
            env.Services.GetRequiredService<IServiceScopeFactory>(),
            timeProvider: env.Clock,
            observabilitySinks: [sink]);

        var sessionMgr = new InMemorySessionManager(
            authenticator,
            env.Clock,
            sessionLifetime: TimeSpan.FromHours(12),
            sessionStore: sessionStore,
            limitDenialRecorder: denialRecorder);

        // 1) FTPS + SFTP 混在で alice が 2 セッション確立 -> 3 つ目の bob (同グループ) はグループ合計上限で拒否
        VfsResult<ActiveSession> s1 = await sessionMgr.AuthenticateAsync("eng-1", "alice", "Passw0rd!", "198.51.100.1", 50001, true, "FTPS");
        s1.IsSuccess.Should().BeTrue();
        VfsResult<ActiveSession> s2 = await sessionMgr.AuthenticatePublicKeyAsync("eng-1", "alice", validKey.KeyBlob, validKey.Algorithm, "198.51.100.1", 50002, "SFTP");
        s2.IsSuccess.Should().BeTrue();

        sessionMgr.GetActiveSessionCountByUser(aliceId).Should().Be(2);
        sessionMgr.GetActiveSessionCountByGroup(opsGroupId).Should().Be(2);

        VfsResult<ActiveSession> bobDenied = await sessionMgr.AuthenticateAsync("eng-1", "bob", "Passw0rd!", "198.51.100.2", 50003, true, "FTPS");
        bobDenied.IsSuccess.Should().BeFalse();
        bobDenied.ErrorCode.Should().Be(ErrorCode.RateLimited);

        // 2) 切断後は枠が解放され bob がログイン可能
        sessionMgr.CloseSessionByToken(s1.Value!.SessionToken).Should().NotBeNull();
        VfsResult<ActiveSession> bobOk = await sessionMgr.AuthenticateAsync("eng-1", "bob", "Passw0rd!", "198.51.100.2", 50004, false, "FTP");
        bobOk.IsSuccess.Should().BeTrue();
        sessionMgr.GetActiveSessionCountByUser(bobId).Should().Be(1);

        // 3) 営業時間外 (月曜 20:00 UTC) はローカルパスワード・SFTP 公開鍵・外部(LDAP)すべて拒否され監査ログ記録
        env.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero));
        (await sessionMgr.AuthenticateAsync("eng-1", "alice", "Passw0rd!", "198.51.100.1", 50005, true, "FTPS")).IsSuccess.Should().BeFalse();
        (await sessionMgr.AuthenticatePublicKeyAsync("eng-1", "alice", validKey.KeyBlob, validKey.Algorithm, "198.51.100.1", 50006, "SFTP")).IsSuccess.Should().BeFalse();
        (await sessionMgr.AuthenticateAsync("eng-1", "ext_user", "secret-pass", "198.51.100.3", 50007, true, "FTPS")).IsSuccess.Should().BeFalse();

        using (IServiceScope verifyScope = env.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            (await db.AuditLogs.CountAsync(a => a.Action == "LOGIN_DENIED_CONCURRENT_LIMIT")).Should().BeGreaterThanOrEqualTo(1);
            (await db.AuditLogs.CountAsync(a => a.Action == "LOGIN_DENIED_OUTSIDE_SCHEDULE")).Should().Be(3);
        }

        sink.Events.Should().Contain(e => e.EventType == "LOGIN_DENIED_CONCURRENT_LIMIT");
        sink.Events.Should().Contain(e => e.EventType == "LOGIN_DENIED_OUTSIDE_SCHEDULE");
    }

    /// <summary>
    /// [UT_AAC_007_AccountExpiry_WarningsDedupeExtensionAndExpiringList] 7/3/1 日前警告・期限切れ検知・重複抑止・期限延長後の再通知・無効ユーザー除外を検証します。
    /// </summary>
    [Fact]
    public async Task UT_AAC_007_AccountExpiry_WarningsDedupeExtensionAndExpiringList()
    {
        var baseNow = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        await using TestEnv env = await TestEnv.CreateAsync(baseNow);
        var notif = new RecordingNotificationService();
        var sink = new RecordingObservabilitySink();

        Guid userWarnId;
        Guid userExpiredId;
        using (IServiceScope scope = env.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            db.Settings.Add(new SettingEntity
            {
                Key = "ftp.settings",
                Value = JsonSerializer.Serialize(new
                {
                    accountExpiryNotificationEnabled = true,
                    accountExpiryWarningDays = "7,3,1",
                    accountExpiryCheckIntervalMinutes = 60,
                    serverName = "TestFTPD",
                }),
                Generation = 1,
            });
            var userWarn = new FtpUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "soon_user",
                PasswordHash = "hash",
                IsEnabled = true,
                ExpiresAt = baseNow.AddDays(6.5),
            };
            var userExpired = new FtpUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "expired_user",
                PasswordHash = "hash",
                IsEnabled = true,
                ExpiresAt = baseNow.AddHours(-2),
            };
            var disabledUser = new FtpUserEntity
            {
                Id = Guid.CreateVersion7(),
                Username = "disabled_expiring",
                PasswordHash = "hash",
                IsEnabled = false,
                ExpiresAt = baseNow.AddDays(1),
            };
            db.FtpUsers.AddRange(userWarn, userExpired, disabledUser);
            await db.SaveChangesAsync();

            userWarnId = userWarn.Id;
            userExpiredId = userExpired.Id;
        }

        var monitor = new AccountExpiryMonitorService(
            env.Services.GetRequiredService<IServiceScopeFactory>(),
            env.Clock,
            notif,
            observabilitySinks: [sink]);

        // 初回: warning_7d と expired が発火、disabled は除外
        AccountExpiryCheckSummary run1 = await monitor.RunCheckAsync();
        run1.CheckedUsers.Should().Be(2);
        run1.WarningNotificationsSent.Should().Be(1);
        run1.ExpiredNotificationsSent.Should().Be(1);

        // 再実行: 同一期限・種別は重複送信抑止
        AccountExpiryCheckSummary run2 = await monitor.RunCheckAsync();
        run2.WarningNotificationsSent.Should().Be(0);
        run2.ExpiredNotificationsSent.Should().Be(0);

        // 3 日前・1 日前しきい値到達時は新規発火
        env.Clock.SetUtcNow(baseNow.AddDays(4.0)); // soon_user 残り 2.5 日 -> warning_3d
        (await monitor.RunCheckAsync()).WarningNotificationsSent.Should().Be(1);
        env.Clock.SetUtcNow(baseNow.AddDays(5.8)); // soon_user 残り 0.7 日 -> warning_1d
        (await monitor.RunCheckAsync()).WarningNotificationsSent.Should().Be(1);

        // 有効期限延長時は新しい期限に対して再度通知対象
        using (IServiceScope scope = env.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            FtpUserEntity u = await db.FtpUsers.SingleAsync(x => x.Id == userWarnId);
            u.ExpiresAt = env.Clock.GetUtcNow().AddDays(2.5);
            await db.SaveChangesAsync();
        }
        (await monitor.RunCheckAsync()).WarningNotificationsSent.Should().Be(1);

        // BuildExpiringUsersList (/api/v1/ftp-users/expiring と共通)
        using (IServiceScope scope = env.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            List<FtpUserEntity> rows = await db.FtpUsers.AsNoTracking().Where(u => u.IsEnabled && u.ExpiresAt != null).ToListAsync();
            IReadOnlyList<ExpiringFtpUserDto> list = AccountExpiryMonitorService.BuildExpiringUsersList(rows, env.Clock.GetUtcNow(), 7);
            list.Should().HaveCount(2);
            list.Should().Contain(x => x.UserId == userExpiredId && x.Status == "expired" && x.RemainingDays <= 0);
            list.Should().Contain(x => x.UserId == userWarnId && x.Status == "expiring_soon" && x.RemainingDays == 3);
        }

        // 文字列 "7,3,1" の柔軟デシリアライズ確認
        ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(
            """{"ftpPort":21,"implicitFtpsPort":990,"managementHttpsPort":8443,"pasvPortMin":50000,"pasvPortMax":50100,"allowPlaintextFtp":false,"requireProtP":true,"maxConnections":100,"maxConnectionsPerIp":10,"accountExpiryWarningDays":"14, 7, 3, 1"}""",
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        parsed!.AccountExpiryWarningDays.Should().BeEquivalentTo([14, 7, 3, 1], opts => opts.WithStrictOrdering());
    }

    /// <summary>
    /// [UT_AAC_008_SqliteMigrationAndBackupRestoreConsistency] v1.5.1 DB からの自動移行および .jfbak エクスポート/リストア完全性を検証します。
    /// </summary>
    [Fact]
    public async Task UT_AAC_008_SqliteMigrationAndBackupRestoreConsistency()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-aac-mig-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "legacy.db");

        try
        {
            // 1) v1.5.1 相当の旧スキーマ(新カラム・新テーブルなし)を作成し既存データを投入
            await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
            {
                await conn.OpenAsync();
                using SqliteCommand cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE "ftp_users" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "username" TEXT NOT NULL,
                        "password_hash" TEXT NOT NULL,
                        "is_enabled" INTEGER NOT NULL DEFAULT 1,
                        "home_virtual_path" TEXT NOT NULL DEFAULT '/',
                        "max_concurrent_sessions" INTEGER NOT NULL DEFAULT 0,
                        "max_concurrent_transfers" INTEGER NOT NULL DEFAULT 0,
                        "bandwidth_limit_bps" INTEGER NOT NULL DEFAULT 0,
                        "created_at" TEXT NOT NULL,
                        "updated_at" TEXT NOT NULL
                    );
                    CREATE TABLE "ftp_groups" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "name" TEXT NOT NULL,
                        "is_enabled" INTEGER NOT NULL DEFAULT 1
                    );
                    CREATE TABLE "ftp_user_groups" (
                        "user_id" TEXT NOT NULL,
                        "group_id" TEXT NOT NULL,
                        "assigned_at" TEXT NOT NULL,
                        PRIMARY KEY ("user_id", "group_id")
                    );
                    CREATE TABLE "certificates" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "name" TEXT NOT NULL,
                        "usage" TEXT NOT NULL,
                        "cert_pem" TEXT NOT NULL,
                        "private_key_enc" TEXT NOT NULL,
                        "not_after" TEXT NOT NULL,
                        "is_active" INTEGER NOT NULL DEFAULT 0
                    );
                    CREATE TABLE "admin_users" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "username" TEXT NOT NULL,
                        "password_hash" TEXT NULL,
                        "role" TEXT NOT NULL,
                        "totp_secret_enc" TEXT NULL,
                        "totp_enabled" INTEGER NOT NULL DEFAULT 0
                    );
                    CREATE TABLE "mounts" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "virtual_path" TEXT NOT NULL,
                        "provider_type" TEXT NOT NULL,
                        "provider_config_enc" TEXT NOT NULL,
                        "is_read_only" INTEGER NOT NULL DEFAULT 0,
                        "is_enabled" INTEGER NOT NULL DEFAULT 1,
                        "created_at" TEXT NOT NULL
                    );
                    CREATE TABLE "acl_entries" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "virtual_path_prefix" TEXT NOT NULL,
                        "principal_type" TEXT NOT NULL,
                        "principal_id" TEXT NOT NULL,
                        "effect" TEXT NOT NULL,
                        "permissions_mask" INTEGER NOT NULL,
                        "inherit_to_children" INTEGER NOT NULL DEFAULT 1
                    );
                    CREATE TABLE "quotas" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "principal_type" TEXT NOT NULL,
                        "principal_id" TEXT NOT NULL,
                        "mount_id" TEXT NULL,
                        "max_bytes" INTEGER NOT NULL,
                        "used_bytes_cached" INTEGER NOT NULL DEFAULT 0,
                        "reserved_bytes" INTEGER NOT NULL DEFAULT 0,
                        "updated_at" TEXT NOT NULL
                    );
                    CREATE TABLE "admin_credentials" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "admin_user_id" TEXT NOT NULL,
                        "credential_type" TEXT NOT NULL,
                        "key_identifier" TEXT NOT NULL,
                        "public_key_or_hash" TEXT NOT NULL,
                        "scopes" TEXT NULL,
                        "expires_at" TEXT NULL
                    );
                    CREATE TABLE "settings" (
                        "key" TEXT NOT NULL PRIMARY KEY,
                        "value" TEXT NOT NULL,
                        "generation" INTEGER NOT NULL,
                        "requires_restart" INTEGER NOT NULL
                    );
                    CREATE TABLE "audit_logs" (
                        "id" TEXT NOT NULL PRIMARY KEY,
                        "occurred_at" TEXT NOT NULL,
                        "actor_type" TEXT NOT NULL,
                        "actor_id" TEXT NOT NULL,
                        "source_ip" TEXT NOT NULL,
                        "action" TEXT NOT NULL,
                        "target_resource" TEXT NOT NULL,
                        "result" TEXT NOT NULL,
                        "detail_json" TEXT NOT NULL,
                        "prev_hash" TEXT NOT NULL
                    );
                    INSERT INTO "ftp_users" ("id", "username", "password_hash", "created_at", "updated_at")
                    VALUES ('01940000-0000-7000-8000-000000000001', 'legacy_user', 'hash123', '2026-12-01T00:00:00.0000000+00:00', '2026-12-01T00:00:00.0000000+00:00');
                    INSERT INTO "ftp_groups" ("id", "name", "is_enabled")
                    VALUES ('01940000-0000-7000-8000-000000000002', 'legacy_group', 1);
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            DbContextOptions<JinraiFtpdDbContext> dbOpts = new DbContextOptionsBuilder<JinraiFtpdDbContext>()
                .UseSqlite($"Data Source={dbPath}")
                .Options;

            await using var db = new JinraiFtpdDbContext(dbOpts);
            await db.EnsureSqliteSchemaColumnsAsync();

            // 既存データ維持と新規カラム既定値の確認
            FtpUserEntity migratedUser = await db.FtpUsers.SingleAsync(u => u.Username == "legacy_user");
            migratedUser.MaxConcurrentConnections.Should().Be(0);
            migratedUser.IpAccessRulesJson.Should().BeEmpty();
            migratedUser.AccessScheduleJson.Should().BeEmpty();

            FtpGroupEntity migratedGroup = await db.FtpGroups.SingleAsync(g => g.Name == "legacy_group");
            migratedGroup.MaxConcurrentConnections.Should().Be(0);

            // 新規データを設定して .jfbak エクスポート
            var expiresUtc = new DateTimeOffset(2027, 1, 10, 0, 0, 0, TimeSpan.Zero);
            migratedUser.MaxConcurrentConnections = 3;
            migratedUser.IpAccessRulesJson = IpCidrRuleEvaluator.SerializeRules([new("allow", "192.168.1.0/24", "Office")]);
            migratedUser.AccessScheduleJson = AccessScheduleEvaluator.SerializeSchedule(
                new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1, 2, 3, 4, 5], "09:00", "18:00")]));
            migratedUser.ExpiresAt = expiresUtc;

            migratedGroup.MaxConcurrentConnections = 5;
            migratedGroup.IpAccessRulesJson = IpCidrRuleEvaluator.SerializeRules([new("deny", "192.168.1.200/32", "Blocked")]);
            migratedGroup.AccessScheduleJson = AccessScheduleEvaluator.SerializeSchedule(
                new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([5], "22:00", "06:00")]));

            db.AccountExpiryNotifications.Add(new AccountExpiryNotificationEntity
            {
                Id = Guid.CreateVersion7(),
                FtpUserId = migratedUser.Id,
                ExpiresAtUtc = expiresUtc,
                NotificationKind = "warning_7d",
                NotifiedAtUtc = new DateTimeOffset(2027, 1, 3, 0, 0, 0, TimeSpan.Zero),
            });
            await db.SaveChangesAsync();

            var runtimeInfo = new ManagementHostRuntimeInfo("JinraiFTPD", "1.5.2-test", tempDir, DateTimeOffset.UtcNow, null);
            var backupSvc = new BackupRestoreService(
                db,
                new CertificateSecretProtector(runtimeInfo),
                new AuditLogService(db),
                new ManagementAccessControlService(),
                new AccountLockoutPolicyService(),
                new ManagementSessionService(TimeProvider.System),
                TimeProvider.System,
                runtimeInfo);

            AdminOperationResult<BackupExportArtifact> exported = await backupSvc.ExportAsync(
                new BackupExportRequest("all", null, "StrongPassphrase!123", "StrongPassphrase!123"),
                "admin",
                "127.0.0.1");
            exported.StatusCode.Should().Be(200);

            // DB をクリアしてリストア
            await db.AccountExpiryNotifications.ExecuteDeleteAsync();
            await db.FtpUsers.ExecuteDeleteAsync();
            await db.FtpGroups.ExecuteDeleteAsync();

            AdminOperationResult<BackupRestoreResponse> restored = await backupSvc.RestoreAsync(
                new BackupRestoreRequest(exported.Value!.ContentUtf8, "StrongPassphrase!123", "custom", [BackupCategoryIds.FtpUsersAndGroups]),
                "admin",
                "127.0.0.1");
            restored.StatusCode.Should().Be(200);

            FtpUserEntity restoredUser = await db.FtpUsers.AsNoTracking().SingleAsync();
            restoredUser.MaxConcurrentConnections.Should().Be(3);
            IpCidrRuleEvaluator.DeserializeRules(restoredUser.IpAccessRulesJson).Should().ContainSingle(r => r.Cidr == "192.168.1.0/24");
            AccessScheduleEvaluator.DeserializeSchedule(restoredUser.AccessScheduleJson)!.Enabled.Should().BeTrue();

            FtpGroupEntity restoredGroup = await db.FtpGroups.AsNoTracking().SingleAsync();
            restoredGroup.MaxConcurrentConnections.Should().Be(5);
            IpCidrRuleEvaluator.DeserializeRules(restoredGroup.IpAccessRulesJson).Should().ContainSingle(r => r.Action == "deny");

            AccountExpiryNotificationEntity restoredNotif = await db.AccountExpiryNotifications.AsNoTracking().SingleAsync();
            restoredNotif.NotificationKind.Should().Be("warning_7d");
            restoredNotif.FtpUserId.Should().Be(migratedUser.Id);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }

    /// <summary>
    /// [UT_AAC_009_Validators_EnforceAccessControlBounds] ユーザー・グループ・サーバー設定バリデーターの境界値検証を確認します。
    /// </summary>
    [Fact]
    public void UT_AAC_009_Validators_EnforceAccessControlBounds()
    {
        var userVal = new FtpUserUpsertValidator();
        userVal.Validate(new FtpUserUpsertRequest("u1", "Passw0rd!", true, "/", 0, 0, 0, null, MaxConcurrentConnections: 10_001))
            .IsValid.Should().BeFalse();
        userVal.Validate(new FtpUserUpsertRequest("u1", "Passw0rd!", true, "/", 0, 0, 0, null,
            MaxConcurrentConnections: 5,
            IpAccessRules: [new("allow", "192.168.1.0/24")],
            AccessSchedule: new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1], "09:00", "18:00")])))
            .IsValid.Should().BeTrue();

        var groupVal = new FtpGroupUpsertValidator();
        groupVal.Validate(new FtpGroupUpsertRequest("grp", null, true, MaxConcurrentConnections: -1)).IsValid.Should().BeFalse();
        groupVal.Validate(new FtpGroupUpsertRequest("grp", null, true, IpAccessRules: [new("deny", "bad-cidr")])).IsValid.Should().BeFalse();
        groupVal.Validate(new FtpGroupUpsertRequest("grp", null, true,
            MaxConcurrentConnections: 10,
            IpAccessRules: [new("allow", "2001:db8::/32")],
            AccessSchedule: new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([5], "22:00", "06:00")])))
            .IsValid.Should().BeTrue();

        var settingsVal = new ServerSettingsValidator();
        settingsVal.Validate(new ServerSettingsUpdateRequest(21, 990, 8443, 50000, 50100, false, true, 100, 10,
            AccountExpiryCheckIntervalMinutes: 4)).IsValid.Should().BeFalse();
        settingsVal.Validate(new ServerSettingsUpdateRequest(21, 990, 8443, 50000, 50100, false, true, 100, 10,
            AccountExpiryWarningDays: [0])).IsValid.Should().BeFalse();
        settingsVal.Validate(new ServerSettingsUpdateRequest(21, 990, 8443, 50000, 50100, false, true, 100, 10,
            ServerIpAccessRules: [new("deny", "203.0.113.0/24")],
            AccountExpiryNotificationEnabled: true,
            AccountExpiryWarningDays: [7, 3, 1],
            AccountExpiryCheckIntervalMinutes: 60)).IsValid.Should().BeTrue();
    }

    /// <summary>
    /// [UT_AAC_010_GroupManagementService_CreateAndUpdate] グループ管理サービスでの作成・部分更新・不正値拒否を検証します。
    /// </summary>
    [Fact]
    public async Task UT_AAC_010_GroupManagementService_CreateAndUpdate()
    {
        await using TestEnv env = await TestEnv.CreateAsync(new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero));
        using IServiceScope scope = env.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var svc = new FtpGroupManagementService(db);

        AdminOperationResult<FtpGroupDto> invalid = await svc.CreateAsync(new FtpGroupUpsertRequest(
            "bad-group",
            null,
            true,
            FailOnDuplicate: true,
            MaxConcurrentConnections: 20_000));
        invalid.StatusCode.Should().Be(400);

        AdminOperationResult<FtpGroupDto> created = await svc.CreateAsync(new FtpGroupUpsertRequest(
            "ops-team",
            "Operations",
            true,
            FailOnDuplicate: true,
            MaxConcurrentConnections: 4,
            IpAccessRules: [new("allow", "192.168.10.0/24", "VPN")],
            AccessSchedule: new AccessTimeSchedule(true, "UTC", [new AccessTimeWindow([1, 2, 3, 4, 5], "09:00", "18:00")])));
        created.StatusCode.Should().Be(201);
        created.Value!.MaxConcurrentConnections.Should().Be(4);
        created.Value.IpAccessRules.Should().ContainSingle(r => r.Cidr == "192.168.10.0/24");
        created.Value.AccessSchedule!.Enabled.Should().BeTrue();

        // null 項目は既存値を維持し、指定項目のみ更新されること
        AdminOperationResult<FtpGroupDto> updated = await svc.UpdateAsync(
            created.Value.Id,
            new FtpGroupUpsertRequest("ops-team", "Updated", true, MaxConcurrentConnections: 8));
        updated.StatusCode.Should().Be(200);
        updated.Value!.Description.Should().Be("Updated");
        updated.Value.MaxConcurrentConnections.Should().Be(8);
        updated.Value.IpAccessRules.Should().ContainSingle(r => r.Cidr == "192.168.10.0/24");
        updated.Value.AccessSchedule!.Enabled.Should().BeTrue();
    }

    private static ParsedSshPublicKey CreateTestEd25519Key()
    {
        byte[] rawKey = RandomNumberGenerator.GetBytes(32);
        using var ms = new MemoryStream();
        WriteSshString(ms, "ssh-ed25519"u8);
        WriteSshString(ms, rawKey);
        byte[] blob = ms.ToArray();
        string openSsh = $"ssh-ed25519 {Convert.ToBase64String(blob)} test@example";
        SshPublicKeyHelper.TryParse(openSsh, out ParsedSshPublicKey? parsed, out string? error).Should().BeTrue(error);
        return parsed!;
    }

    private static void WriteSshString(Stream stream, ReadOnlySpan<byte> value)
    {
        Span<byte> len = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(len, (uint)value.Length);
        stream.Write(len);
        stream.Write(value);
    }

    private sealed class TestEnv : IAsyncDisposable
    {
        private readonly string _tempDir;
        public ServiceProvider Services { get; }
        public FakeTimeProvider Clock { get; }

        private TestEnv(string tempDir, ServiceProvider services, FakeTimeProvider clock)
        {
            _tempDir = tempDir;
            Services = services;
            Clock = clock;
        }

        public static async Task<TestEnv> CreateAsync(DateTimeOffset initialUtc)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vftp-aac-env-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string dbPath = Path.Combine(tempDir, "test.db");

            var clock = new FakeTimeProvider(initialUtc);
            var services = new ServiceCollection();
            services.AddSingleton<TimeProvider>(clock);
            services.AddDbContext<JinraiFtpdDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
            services.AddScoped<IAuditLogService, AuditLogService>();

            ServiceProvider sp = services.BuildServiceProvider();
            using (IServiceScope scope = sp.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
                await db.EnsureSqliteSchemaColumnsAsync();
            }

            return new TestEnv(tempDir, sp, clock);
        }

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
            {
                try { Directory.Delete(_tempDir, recursive: true); } catch { }
            }
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void SetUtcNow(DateTimeOffset next) => _utcNow = next;
    }

    private sealed class RecordingObservabilitySink : IObservabilityEventSink
    {
        public List<ObservabilityEvent> Events { get; } = [];
        public void Publish(ObservabilityEvent logEvent) => Events.Add(logEvent);
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        private NotificationRuntimeConfiguration _config = new();
        public List<NotificationEvent> Published { get; } = [];
        public void UpdateConfiguration(NotificationRuntimeConfiguration config) => _config = config;
        public NotificationRuntimeConfiguration GetConfiguration() => _config;
        public void Publish(NotificationEvent notification) => Published.Add(notification);
        public Task PublishAndWaitBestEffortAsync(NotificationEvent notification, TimeSpan maxWait, CancellationToken ct = default)
        {
            Published.Add(notification);
            return Task.CompletedTask;
        }
        public Task<NotificationDispatchResult> SendTestWebhookAsync(NotificationWebhookTestSettings settings, string serverName, CancellationToken ct = default) =>
            Task.FromResult(new NotificationDispatchResult(true, "OK"));
        public Task<NotificationDispatchResult> SendTestEmailAsync(NotificationEmailTestSettings settings, string serverName, CancellationToken ct = default) =>
            Task.FromResult(new NotificationDispatchResult(true, "OK"));
    }

    /// <summary>
    /// [UT_AAC_009_AccessSchedule_RejectsDuplicateDayAndTimeWindow_AndAllowsNonDuplicate]
    /// 同一曜日かつ同一時間帯の完全重複・部分曜日重複が検証エラーとなること、異なる曜日や時間帯・終日・日跨ぎが許可されること、
    /// および既存重複データが評価時にクラッシュしないことを検証します。
    /// </summary>
    [Fact]
    public void UT_AAC_009_AccessSchedule_RejectsDuplicateDayAndTimeWindow_AndAllowsNonDuplicate()
    {
        // 1) 完全重複 (火・水 09:00 〜 18:00 を 2 件)
        AccessScheduleValidationResult exactDup = AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(
            Enabled: true,
            TimeZoneId: "UTC",
            Rules:
            [
                new AccessTimeWindow([2, 3], "09:00", "18:00"),
                new AccessTimeWindow([3, 2], "09:00", "18:00"),
            ]));
        exactDup.IsValid.Should().BeFalse();
        exactDup.Errors.Should().Contain(e => e.Contains("重複") && e.Contains("火・水") && e.Contains("09:00 〜 18:00"));

        // 2) 部分曜日重複 (火 09:00 〜 18:00 + 火・水 09:00 〜 18:00)
        AccessScheduleValidationResult partialDup = AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(
            Enabled: true,
            TimeZoneId: "UTC",
            Rules:
            [
                new AccessTimeWindow([2], "09:00", "18:00"),
                new AccessTimeWindow([2, 3], "09:00", "18:00"),
            ]));
        partialDup.IsValid.Should().BeFalse();
        partialDup.Errors.Should().Contain(e => e.Contains("重複") && e.Contains("火") && e.Contains("09:00 〜 18:00"));

        // 3) 正常系: 異なる時間帯・異なる曜日・終日・日跨ぎ
        AccessScheduleValidationResult valid = AccessScheduleEvaluator.ValidateSchedule(new AccessTimeSchedule(
            Enabled: true,
            TimeZoneId: "UTC",
            Rules:
            [
                new AccessTimeWindow([1, 2], "09:00", "12:00"),
                new AccessTimeWindow([1, 2], "13:00", "18:00"),
                new AccessTimeWindow([3, 4], "09:00", "18:00"),
                new AccessTimeWindow([5], "00:00", "24:00"),
                new AccessTimeWindow([6], "22:00", "06:00"),
            ]));
        valid.IsValid.Should().BeTrue();
        valid.Errors.Should().BeEmpty();
        valid.NormalizedSchedule!.Rules.Should().HaveCount(5);

        // 4) 既存 DB 由来の重複データでも評価自体はクラッシュしないこと
        var legacyDuplicate = new AccessTimeSchedule(
            Enabled: true,
            TimeZoneId: "UTC",
            Rules:
            [
                new AccessTimeWindow([2], "09:00", "18:00"),
                new AccessTimeWindow([2], "09:00", "18:00"),
            ]);
        var tuesdayMorning = new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero); // Tuesday
        AccessScheduleEvaluator.IsWithinSchedule(legacyDuplicate, tuesdayMorning).Should().BeTrue();
    }

    private sealed class StubExternalAuthProvider(
        string providerId,
        string expectedUsername,
        string expectedPassword,
        IReadOnlyList<string> groups) : IFtpAuthProvider
    {
        public string ProviderId => providerId;
        public string DisplayName => $"Stub ({providerId})";
        public int Priority => 10;
        public TimeSpan Timeout => TimeSpan.FromSeconds(5);

        public Task<FtpAuthResult> AuthenticateAsync(FtpAuthRequest request, CancellationToken ct = default)
        {
            if (!string.Equals(request.Username, expectedUsername, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(FtpAuthResult.UserNotFound());
            }

            if (!string.Equals(request.Password, expectedPassword, StringComparison.Ordinal))
            {
                return Task.FromResult(FtpAuthResult.InvalidCredentials());
            }

            return Task.FromResult(FtpAuthResult.Succeeded(new FtpExternalIdentity(
                ProviderId: providerId,
                ExternalSubjectId: expectedUsername,
                Username: expectedUsername,
                ExternalGroups: groups)));
        }
    }
}
