// ============================================================================
// ファイル名 : FtpEventHookDispatcherTests.cs
// 機能概要   : FtpEventHookDispatcher の Priority 順実行・ショートサーキット・Timeout/例外時の FailOpen/FailClose を検証するテスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

using FluentAssertions;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc.Hooks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [FtpEventHookDispatcherTests] イベントフックディスパッチャの優先順・タイムアウト・例外隔離・監査記録を検証します。
/// </summary>
public sealed class FtpEventHookDispatcherTests
{
    private static readonly FtpLoginContext SampleLogin = new("sess-1", "alice", "192.0.2.10", IsTls: true);
    private static readonly FtpTransferContext SampleUpload = new("sess-1", "alice", "192.0.2.10", "/up/a.txt", 128, "tx-1", Succeeded: true);
    private static readonly FtpPathContext SampleDelete = new("sess-1", "alice", "192.0.2.10", "/up/a.txt", Succeeded: true);
    private static readonly FtpUploadVerifyContext SampleUploadVerify = new("sess-1", "alice", "192.0.2.10", "/up/a.txt", 128, "tx-1");

    /// <summary>
    /// [UT_HOOK_001_ZeroHooksFastPath_ReturnsAllowAndCompletes]
    /// フック未登録時に即座に許可結果および正常完了を返すことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_001_ZeroHooksFastPath_ReturnsAllowAndCompletes()
    {
        var dispatcher = new FtpEventHookDispatcher([], NullLogger<FtpEventHookDispatcher>.Instance);

        (await dispatcher.DispatchPreLoginAsync(SampleLogin)).Allow.Should().BeTrue();
        (await dispatcher.DispatchPreUploadAsync(SampleUpload)).Allow.Should().BeTrue();
        (await dispatcher.DispatchPreDeleteAsync(SampleDelete)).Allow.Should().BeTrue();

        await dispatcher.DispatchPostLoginAsync(SampleLogin);
        await dispatcher.DispatchPostUploadAsync(SampleUpload);
        await dispatcher.DispatchPostDeleteAsync(SampleDelete);
    }

    /// <summary>
    /// [UT_HOOK_002_PriorityOrderingAndPreShortCircuit_StopsRemainingHooksOnDeny]
    /// <c>Priority</c> 昇順（同値時 <c>HookId</c> 昇順）で実行され、Pre フックの拒否で後続フックが打ち切られることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_002_PriorityOrderingAndPreShortCircuit_StopsRemainingHooksOnDeny()
    {
        var trace = new List<string>();
        var hookB = new DelegateHook("hook.b", priority: 20, trace: trace, preUpload: _ => Task.FromResult(HookResult.Deny(553, "Virus detected")));
        var hookA2 = new DelegateHook("hook.a2", priority: 10, trace: trace);
        var hookA1 = new DelegateHook("hook.a1", priority: 10, trace: trace);
        var hookNever = new DelegateHook("hook.z", priority: 30, trace: trace);

        var dispatcher = new FtpEventHookDispatcher(
            [hookNever, hookB, hookA2, hookA1],
            NullLogger<FtpEventHookDispatcher>.Instance);

        HookResult result = await dispatcher.DispatchPreUploadAsync(SampleUpload);
        result.Allow.Should().BeFalse();
        result.FtpStatusCode.Should().Be(553);
        result.Message.Should().Be("Virus detected");

        trace.Should().Equal("PreUpload:hook.a1", "PreUpload:hook.a2", "PreUpload:hook.b");
    }

    /// <summary>
    /// [UT_HOOK_003_ExceptionAndTimeout_RespectsFailOpenAndFailCloseAndAudits]
    /// 例外およびタイムアウト発生時に <see cref="HookFailurePolicy.FailOpen"/> は続行し、
    /// <see cref="HookFailurePolicy.FailClose"/> は拒否を返し監査ログへ記録することを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_003_ExceptionAndTimeout_RespectsFailOpenAndFailCloseAndAudits()
    {
        var auditStub = new RecordingAuditLogService();
        var services = new ServiceCollection();
        services.AddScoped<IAuditLogService>(_ => auditStub);
        using ServiceProvider sp = services.BuildServiceProvider();

        var trace = new List<string>();

        // FailOpen 例外・タイムアウトは後続フックへ続行される
        var openThrows = new DelegateHook("open.throw", 10, HookFailurePolicy.FailOpen, trace: trace,
            preDelete: _ => throw new InvalidOperationException("Webhook endpoint unreachable"));
        var openTimeout = new DelegateHook("open.timeout", 20, HookFailurePolicy.FailOpen, TimeSpan.FromMilliseconds(30), trace,
            preDelete: async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return HookResult.Ok();
            });
        var afterOpen = new DelegateHook("after.open", 30, trace: trace);

        var openDispatcher = new FtpEventHookDispatcher(
            [openThrows, openTimeout, afterOpen],
            NullLogger<FtpEventHookDispatcher>.Instance,
            sp.GetRequiredService<IServiceScopeFactory>());

        HookResult openRes = await openDispatcher.DispatchPreDeleteAsync(SampleDelete);
        openRes.Allow.Should().BeTrue();
        trace.Should().Contain("PreDelete:after.open");
        auditStub.Entries.Should().HaveCount(2);
        auditStub.Entries[0].Action.Should().Be("HookException");
        auditStub.Entries[0].Result.Should().Be("AllowedFailOpen");
        auditStub.Entries[1].Action.Should().Be("HookTimeout");
        auditStub.Entries[1].Result.Should().Be("AllowedFailOpen");

        // FailClose タイムアウト / 例外は即座に Deny(451)
        var closeTimeout = new DelegateHook("close.timeout", 10, HookFailurePolicy.FailClose, TimeSpan.FromMilliseconds(30), trace,
            preLogin: async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return HookResult.Ok();
            });
        var closeDispatcher = new FtpEventHookDispatcher(
            [closeTimeout, afterOpen],
            NullLogger<FtpEventHookDispatcher>.Instance,
            sp.GetRequiredService<IServiceScopeFactory>());

        HookResult closeRes = await closeDispatcher.DispatchPreLoginAsync(SampleLogin);
        closeRes.Allow.Should().BeFalse();
        closeRes.FtpStatusCode.Should().Be(451);
        auditStub.Entries.Should().HaveCount(3);
        auditStub.Entries[2].Action.Should().Be("HookTimeout");
        auditStub.Entries[2].Result.Should().Be("Denied");
    }

    /// <summary>
    /// [UT_HOOK_004_PostHooks_IsolateExceptionsAndTimeoutsAcrossAllHooks]
    /// Post 系フック内で例外またはタイムアウトが発生しても後続のすべての Post フックが実行されることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_004_PostHooks_IsolateExceptionsAndTimeoutsAcrossAllHooks()
    {
        var trace = new List<string>();
        var throwsHook = new DelegateHook("post.throw", 10, HookFailurePolicy.FailClose, trace: trace,
            postUpload: _ => throw new Exception("Post hook failure"));
        var timeoutHook = new DelegateHook("post.timeout", 20, HookFailurePolicy.FailClose, TimeSpan.FromMilliseconds(30), trace,
            postUpload: ct => Task.Delay(TimeSpan.FromSeconds(5), ct));
        var healthyHook = new DelegateHook("post.healthy", 30, trace: trace);

        var dispatcher = new FtpEventHookDispatcher(
            [throwsHook, timeoutHook, healthyHook],
            NullLogger<FtpEventHookDispatcher>.Instance);

        await dispatcher.DispatchPostUploadAsync(SampleUpload);
        trace.Should().Equal("PostUpload:post.throw", "PostUpload:post.timeout", "PostUpload:post.healthy");
    }

    /// <summary>
    /// [UT_HOOK_005_UploadVerify_OrdersPriorityShortCircuitsRecordsAuditAndEnforcesFailurePolicy]
    /// <see cref="FtpEventHookDispatcher.DispatchUploadVerifyAsync"/> の 0 件高速パス・Priority 順実行・拒否時ショートサーキット・監査記録・FailOpen/FailClose 隔離を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_HOOK_005_UploadVerify_OrdersPriorityShortCircuitsRecordsAuditAndEnforcesFailurePolicy()
    {
        // 1) 0 件時は即座に Allow を返すこと
        var emptyDispatcher = new FtpEventHookDispatcher([], NullLogger<FtpEventHookDispatcher>.Instance);
        (await emptyDispatcher.DispatchUploadVerifyAsync(SampleUploadVerify)).Allow.Should().BeTrue();

        // 2) Priority 昇順実行・拒否時ショートサーキット・UploadVerifyDenied 監査記録
        var trace = new List<string>();
        var auditStub = new RecordingAuditLogService();
        var services = new ServiceCollection();
        services.AddSingleton<IAuditLogService>(auditStub);
        using ServiceProvider sp = services.BuildServiceProvider();

        var allowFirst = new DelegateHook("av.first", priority: 10, trace: trace);
        var denySecond = new DelegateHook("av.deny", priority: 20, trace: trace,
            uploadVerify: _ => Task.FromResult(HookResult.Deny(550, "Malware signature found")));
        var neverThird = new DelegateHook("av.never", priority: 30, trace: trace);

        var denyDispatcher = new FtpEventHookDispatcher(
            [neverThird, denySecond, allowFirst],
            NullLogger<FtpEventHookDispatcher>.Instance,
            sp.GetRequiredService<IServiceScopeFactory>());

        HookResult denyRes = await denyDispatcher.DispatchUploadVerifyAsync(SampleUploadVerify);
        denyRes.Allow.Should().BeFalse();
        denyRes.FtpStatusCode.Should().Be(550);
        denyRes.Message.Should().Be("Malware signature found");
        trace.Should().Equal("UploadVerify:av.first", "UploadVerify:av.deny");
        auditStub.Entries.Should().ContainSingle(e =>
            e.Action == "UploadVerifyDenied"
            && e.ActorId == "alice"
            && e.SourceIp == "192.0.2.10"
            && e.TargetResource == "/up/a.txt"
            && e.Result == "Denied");

        // 3) FailOpen 例外・タイムアウト時は続行し、FailClose 例外・タイムアウト時は 451 で拒否すること
        var openExHook = new DelegateHook("av.open.ex", 10, HookFailurePolicy.FailOpen,
            uploadVerify: _ => throw new InvalidOperationException("Scanner temporarily unavailable"));
        var openTimeoutHook = new DelegateHook("av.open.to", 20, HookFailurePolicy.FailOpen, TimeSpan.FromMilliseconds(30),
            uploadVerify: async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return HookResult.Ok();
            });
        var closeExHook = new DelegateHook("av.close.ex", 30, HookFailurePolicy.FailClose,
            uploadVerify: _ => throw new TimeoutException("ClamAV daemon crashed"));

        var failCloseDispatcher = new FtpEventHookDispatcher(
            [openExHook, openTimeoutHook, closeExHook],
            NullLogger<FtpEventHookDispatcher>.Instance,
            sp.GetRequiredService<IServiceScopeFactory>());

        HookResult failCloseRes = await failCloseDispatcher.DispatchUploadVerifyAsync(SampleUploadVerify);
        failCloseRes.Allow.Should().BeFalse();
        failCloseRes.FtpStatusCode.Should().Be(451);

        var timeoutCloseHook = new DelegateHook("av.close.to", 10, HookFailurePolicy.FailClose, TimeSpan.FromMilliseconds(30),
            uploadVerify: async ct =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                return HookResult.Ok();
            });
        var timeoutCloseDispatcher = new FtpEventHookDispatcher(
            [timeoutCloseHook],
            NullLogger<FtpEventHookDispatcher>.Instance,
            sp.GetRequiredService<IServiceScopeFactory>());

        HookResult timeoutRes = await timeoutCloseDispatcher.DispatchUploadVerifyAsync(SampleUploadVerify);
        timeoutRes.Allow.Should().BeFalse();
        timeoutRes.FtpStatusCode.Should().Be(451);
    }

    private sealed class DelegateHook(
        string hookId,
        int priority = 100,
        HookFailurePolicy policy = HookFailurePolicy.FailOpen,
        TimeSpan? timeout = null,
        List<string>? trace = null,
        Func<CancellationToken, Task<HookResult>>? preLogin = null,
        Func<CancellationToken, Task<HookResult>>? preUpload = null,
        Func<CancellationToken, Task<HookResult>>? uploadVerify = null,
        Func<CancellationToken, Task>? postUpload = null,
        Func<CancellationToken, Task<HookResult>>? preDelete = null) : IFtpEventHook
    {
        public string HookId => hookId;
        public int Priority => priority;
        public HookFailurePolicy FailurePolicy => policy;
        public TimeSpan Timeout => timeout ?? TimeSpan.FromSeconds(5);

        public Task<HookResult> OnPreLoginAsync(FtpLoginContext ctx, CancellationToken ct)
        {
            trace?.Add($"PreLogin:{HookId}");
            return preLogin is not null
                ? preLogin(ct)
                : Task.FromResult(HookResult.Ok());
        }

        public Task<HookResult> OnPreUploadAsync(FtpTransferContext ctx, CancellationToken ct)
        {
            trace?.Add($"PreUpload:{HookId}");
            return preUpload is not null
                ? preUpload(ct)
                : Task.FromResult(HookResult.Ok());
        }

        public Task OnPostUploadAsync(FtpTransferContext ctx, CancellationToken ct)
        {
            trace?.Add($"PostUpload:{HookId}");
            return postUpload is not null
                ? postUpload(ct)
                : Task.CompletedTask;
        }

        public Task<HookResult> OnPreDeleteAsync(FtpPathContext ctx, CancellationToken ct)
        {
            trace?.Add($"PreDelete:{HookId}");
            return preDelete is not null
                ? preDelete(ct)
                : Task.FromResult(HookResult.Ok());
        }

        public Task<HookResult> OnUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct)
        {
            trace?.Add($"UploadVerify:{HookId}");
            return uploadVerify is not null
                ? uploadVerify(ct)
                : Task.FromResult(HookResult.Ok());
        }
    }

    private sealed class RecordingAuditLogService : IAuditLogService
    {
        public List<AuditLogEntryInput> Entries { get; } = [];

        public Task RecordAsync(AuditLogEntryInput entry, CancellationToken ct = default)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }

        public Task<VfsResult<bool>> VerifyIntegrityAsync(CancellationToken ct = default)
            => Task.FromResult(VfsResult<bool>.Success(true));
    }
}

