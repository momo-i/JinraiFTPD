// ============================================================================
// ファイル名 : ManagementSessionPolicyTests.cs
// 機能概要   : 管理画面多重ログイン制御（Allow / SingleLatestWins / SingleFirstWins）とセッション一覧/強制ログアウトの単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-03
// ============================================================================

using FluentAssertions;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;
using VirtualFTP.Management.Api.Validation;

namespace VirtualFTP.UnitTests.Management;

/// <summary>
/// <see cref="ManagementSessionService"/> の多重ログイン制御 3 モード・タイムアウト掃除・権限別一覧および強制ログアウトロジックを検証します。
/// </summary>
public sealed class ManagementSessionPolicyTests
{
    /// <summary>
    /// テスト用可変時刻プロバイダーです。
    /// </summary>
    /// <param name="initialUtc">初期 UTC 時刻。</param>
    private sealed class MutableClock(DateTimeOffset initialUtc) : TimeProvider
    {
        public DateTimeOffset CurrentUtc { get; set; } = initialUtc;

        /// <summary>
        /// [GetUtcNow] 現在のシミュレーション UTC 時刻を返します。
        /// </summary>
        /// <returns>設定されている UTC 時刻。</returns>
        public override DateTimeOffset GetUtcNow() => CurrentUtc;
    }

    /// <summary>
    /// [UT_SESS_001_ConcurrentPolicy_Allow_MaintainsMultipleSessionsAndMasksSessionId] Allow モードで同一管理者の複数セッションが維持され、一覧 API に生トークンが含まれないことを検証します。
    /// </summary>
    [Fact]
    public void UT_SESS_001_ConcurrentPolicy_Allow_MaintainsMultipleSessionsAndMasksSessionId()
    {
        var clock = new MutableClock(DateTimeOffset.Parse("2026-12-03T01:00:00Z"));
        var svc = new ManagementSessionService(clock);
        svc.ConfigureConcurrentSessionPolicy(AdminConcurrentSessionPolicies.Allow);

        Guid adminId = Guid.CreateVersion7();
        SessionCreationResult web = svc.TryCreateSession(adminId, "alice", "SuperAdmin", "WebUI", "192.168.1.10");
        SessionCreationResult desktop = svc.TryCreateSession(adminId, "alice", "SuperAdmin", "Desktop", "192.168.1.11");

        web.Succeeded.Should().BeTrue();
        desktop.Succeeded.Should().BeTrue();
        web.RevokedSessions.Should().BeEmpty();
        desktop.RevokedSessions.Should().BeEmpty();

        svc.TryValidateSession(web.Session!.Token, out _).Should().BeTrue();
        svc.TryValidateSession(desktop.Session!.Token, out _).Should().BeTrue();

        IReadOnlyList<ActiveAdminSessionSummary> list = svc.GetActiveSessions(adminId, isSuperAdmin: true, currentSessionToken: desktop.Session.Token);
        list.Should().HaveCount(2);
        list.Should().ContainSingle(s => s.IsCurrentSession && s.ClientType == "Desktop" && s.RemoteIpAddress == "192.168.1.11");
        list.Should().ContainSingle(s => !s.IsCurrentSession && s.ClientType == "WebUI" && s.RemoteIpAddress == "192.168.1.10");
        list.Select(s => s.SessionId).Should().NotContain([web.Session.Token, desktop.Session.Token]);
        list.All(s => s.SessionId.StartsWith("sess_", StringComparison.Ordinal)).Should().BeTrue();
    }

    /// <summary>
    /// [UT_SESS_002_ConcurrentPolicy_SingleLatestWins_RevokesOlderSessionsOfSameAdminOnly] SingleLatestWins モードで同一管理者の既存セッションのみ自動切断され、他管理者は維持されることを検証します。
    /// </summary>
    [Fact]
    public void UT_SESS_002_ConcurrentPolicy_SingleLatestWins_RevokesOlderSessionsOfSameAdminOnly()
    {
        var clock = new MutableClock(DateTimeOffset.Parse("2026-12-03T02:00:00Z"));
        var svc = new ManagementSessionService(clock);
        svc.ConfigureConcurrentSessionPolicy(AdminConcurrentSessionPolicies.SingleLatestWins);

        Guid aliceId = Guid.CreateVersion7();
        Guid bobId = Guid.CreateVersion7();

        SessionCreationResult aliceOld = svc.TryCreateSession(aliceId, "alice", "Operator", "WebUI", "10.0.0.1");
        SessionCreationResult bob = svc.TryCreateSession(bobId, "bob", "Operator", "Desktop", "10.0.0.2");
        SessionCreationResult aliceNew = svc.TryCreateSession(aliceId, "alice", "Operator", "Desktop", "10.0.0.3");

        aliceOld.Succeeded.Should().BeTrue();
        aliceNew.Succeeded.Should().BeTrue();
        aliceNew.RevokedSessions.Should().HaveCount(1);
        aliceNew.RevokedSessions[0].SessionId.Should().Be(aliceOld.Session!.SessionId);

        svc.TryValidateSession(aliceOld.Session.Token, out _).Should().BeFalse();
        svc.TryValidateSession(aliceNew.Session!.Token, out _).Should().BeTrue();
        svc.TryValidateSession(bob.Session!.Token, out _).Should().BeTrue();
    }

    /// <summary>
    /// [UT_SESS_003_ConcurrentPolicy_SingleFirstWins_RejectsSecondLoginUntilTimeoutExpires] SingleFirstWins モードで既存有効セッション中は新規ログインを拒否し、タイムアウト超過後は自動掃除されてログイン可能になることを検証します。
    /// </summary>
    [Fact]
    public void UT_SESS_003_ConcurrentPolicy_SingleFirstWins_RejectsSecondLoginUntilTimeoutExpires()
    {
        var clock = new MutableClock(DateTimeOffset.Parse("2026-12-03T03:00:00Z"));
        var svc = new ManagementSessionService(clock);
        svc.ConfigureSessionTimeout(60);
        svc.ConfigureConcurrentSessionPolicy(AdminConcurrentSessionPolicies.SingleFirstWins);

        Guid adminId = Guid.CreateVersion7();
        SessionCreationResult first = svc.TryCreateSession(adminId, "alice", "SuperAdmin", "WebUI", "127.0.0.1");
        first.Succeeded.Should().BeTrue();

        SessionCreationResult second = svc.TryCreateSession(adminId, "alice", "SuperAdmin", "Desktop", "127.0.0.1");
        second.Succeeded.Should().BeFalse();
        second.Session.Should().BeNull();
        second.ConflictMessage.Should().Contain("すでに別の端末でログイン中です");

        // Advance clock past idle timeout (61 seconds): expired session is cleaned up automatically
        clock.CurrentUtc = clock.CurrentUtc.AddSeconds(61);
        SessionCreationResult afterExpiry = svc.TryCreateSession(adminId, "alice", "SuperAdmin", "Desktop", "127.0.0.1");
        afterExpiry.Succeeded.Should().BeTrue();
        svc.TryValidateSession(first.Session!.Token, out _).Should().BeFalse();
    }

    /// <summary>
    /// [UT_SESS_004_ActiveSessions_RoleBasedListingAndForceLogoutPermissions] SuperAdmin と一般管理者のセッション一覧可視範囲・強制ログアウト権限境界・一括ログアウト範囲を検証します。
    /// </summary>
    [Fact]
    public void UT_SESS_004_ActiveSessions_RoleBasedListingAndForceLogoutPermissions()
    {
        var clock = new MutableClock(DateTimeOffset.Parse("2026-12-03T04:00:00Z"));
        var svc = new ManagementSessionService(clock);

        Guid superId = Guid.CreateVersion7();
        Guid opId = Guid.CreateVersion7();

        SessionCreationResult superSess1 = svc.TryCreateSession(superId, "super", "SuperAdmin", "WebUI", "192.168.0.1");
        SessionCreationResult superSess2 = svc.TryCreateSession(superId, "super", "SuperAdmin", "Desktop", "192.168.0.2");
        SessionCreationResult opSess1 = svc.TryCreateSession(opId, "operator", "Operator", "WebUI", "192.168.0.10");
        SessionCreationResult opSess2 = svc.TryCreateSession(opId, "operator", "Operator", "Desktop", "192.168.0.11");

        // Operator sees only their own sessions (2 of 4)
        IReadOnlyList<ActiveAdminSessionSummary> opList = svc.GetActiveSessions(opId, isSuperAdmin: false, opSess1.Session!.Token);
        opList.Should().HaveCount(2);
        opList.All(s => s.AdminUserId == opId).Should().BeTrue();

        // Operator cannot revoke SuperAdmin's session (forbidden = true)
        bool opRevokeSuper = svc.RevokeSessionById(superSess1.Session!.SessionId, opId, isSuperAdmin: false, out _, out bool forbidden);
        opRevokeSuper.Should().BeFalse();
        forbidden.Should().BeTrue();
        svc.TryValidateSession(superSess1.Session.Token, out _).Should().BeTrue();

        // Operator revoke-others only revokes Operator's other session (opSess2), leaving opSess1 and both SuperAdmin sessions intact
        IReadOnlyList<ActiveAdminSessionSummary> opRevokedOthers = svc.RevokeOtherSessions(opId, isSuperAdmin: false, opSess1.Session.Token);
        opRevokedOthers.Should().ContainSingle(s => s.SessionId == opSess2.Session!.SessionId);
        svc.TryValidateSession(opSess1.Session.Token, out _).Should().BeTrue();
        svc.TryValidateSession(opSess2.Session!.Token, out _).Should().BeFalse();
        svc.TryValidateSession(superSess1.Session.Token, out _).Should().BeTrue();

        // SuperAdmin sees all remaining sessions and can revoke all others across admins
        IReadOnlyList<ActiveAdminSessionSummary> superList = svc.GetActiveSessions(superId, isSuperAdmin: true, superSess1.Session.Token);
        superList.Should().HaveCount(3);
        IReadOnlyList<ActiveAdminSessionSummary> superRevoked = svc.RevokeOtherSessions(superId, isSuperAdmin: true, superSess1.Session.Token);
        superRevoked.Should().HaveCount(2);
        svc.TryValidateSession(superSess1.Session.Token, out _).Should().BeTrue();
        svc.TryValidateSession(superSess2.Session!.Token, out _).Should().BeFalse();
        svc.TryValidateSession(opSess1.Session.Token, out _).Should().BeFalse();
    }

    /// <summary>
    /// [UT_SESS_005_ServerSettingsValidator_ValidatesAdminConcurrentSessionPolicy] 多重ログイン制御設定バリデーションの許容値および拒否境界を検証します。
    /// </summary>
    [Fact]
    public void UT_SESS_005_ServerSettingsValidator_ValidatesAdminConcurrentSessionPolicy()
    {
        var validator = new ServerSettingsValidator();
        var baseReq = new ServerSettingsUpdateRequest(21, 990, 8443, 50000, 50100, false, true, 100, 10);

        validator.Validate(baseReq with { AdminConcurrentSessionPolicy = "Allow" }).IsValid.Should().BeTrue();
        validator.Validate(baseReq with { AdminConcurrentSessionPolicy = "SingleLatestWins" }).IsValid.Should().BeTrue();
        validator.Validate(baseReq with { AdminConcurrentSessionPolicy = "SingleFirstWins" }).IsValid.Should().BeTrue();
        validator.Validate(baseReq with { AdminConcurrentSessionPolicy = "InvalidPolicy" }).IsValid.Should().BeFalse();
    }
}

