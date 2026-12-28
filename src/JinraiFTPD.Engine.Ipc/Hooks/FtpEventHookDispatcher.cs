// ============================================================================
// ファイル名 : FtpEventHookDispatcher.cs
// 機能概要   : IFtpEventHook 群を Priority 順・個別タイムアウト・例外隔離・FailOpen/FailClose 制御付きで実行するディスパッチャ
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-29
// ============================================================================

using System.Text.Json;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Hooks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Engine.Ipc.Hooks;

/// <summary>
/// [FtpEventHookDispatcher] DI 登録された <see cref="IFtpEventHook"/> 実装を優先順に実行し、
/// タイムアウト・例外・拒否判定を一元制御するディスパッチャです。
/// </summary>
/// <remarks>
/// 注意点：フックが 0 件の場合は割り当てを行わずに即座に正常終了を返します。
/// フック障害時は <see cref="IServiceScopeFactory"/> 経由で監査ログへも記録します。
/// </remarks>
public sealed class FtpEventHookDispatcher : IFtpEventHookDispatcher
{
    private static readonly TimeSpan DefaultFallbackTimeout = TimeSpan.FromSeconds(5);

    private readonly IFtpEventHook[] _hooks;
    private readonly ILogger<FtpEventHookDispatcher> _logger;
    private readonly IServiceScopeFactory? _scopeFactory;
    private readonly IDashboardTelemetryService? _telemetry;

    /// <summary>
    /// [FtpEventHookDispatcher] 登録済みフック群を優先度順に整列してディスパッチャを初期化します。
    /// </summary>
    /// <param name="hooks">DI コンテナから解決されたイベントフック一覧。</param>
    /// <param name="logger">診断ログ出力用ロガー。</param>
    /// <param name="scopeFactory">監査ログ記録に用いるスコープファクトリ（任意）。</param>
    /// <param name="telemetry">システムログ記録用テレメトリーサービス（任意）。</param>
    public FtpEventHookDispatcher(
        IEnumerable<IFtpEventHook> hooks,
        ILogger<FtpEventHookDispatcher> logger,
        IServiceScopeFactory? scopeFactory = null,
        IDashboardTelemetryService? telemetry = null)
    {
        ArgumentNullException.ThrowIfNull(hooks);
        ArgumentNullException.ThrowIfNull(logger);

        _hooks = hooks
            .Where(h => h is not null)
            .OrderBy(h => h.Priority)
            .ThenBy(h => h.HookId, StringComparer.Ordinal)
            .ToArray();
        _logger = logger;
        _scopeFactory = scopeFactory;
        _telemetry = telemetry;
    }

    /// <summary>
    /// [DispatchPreLoginAsync] 登録済みフックの <see cref="IFtpEventHook.OnPreLoginAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">ログイン試行コンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>許可時は <see cref="HookResult.Ok"/>、拒否または FailClose 時は拒否結果。</returns>
    public Task<HookResult> DispatchPreLoginAsync(FtpLoginContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.FromResult(HookResult.Ok())
            : DispatchPreCoreAsync(
                "PreLogin",
                ctx.Username,
                ctx.RemoteIp,
                ctx.SessionId ?? ctx.Username,
                (hook, hookCt) => hook.OnPreLoginAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchPostLoginAsync] 登録済みフックの <see cref="IFtpEventHook.OnPostLoginAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">認証結果コンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>全フック実行完了を表すタスク。</returns>
    public Task DispatchPostLoginAsync(FtpLoginContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.CompletedTask
            : DispatchPostCoreAsync(
                "PostLogin",
                ctx.Username,
                ctx.RemoteIp,
                ctx.SessionId ?? ctx.Username,
                (hook, hookCt) => hook.OnPostLoginAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchPreUploadAsync] 登録済みフックの <see cref="IFtpEventHook.OnPreUploadAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">転送コンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>許可時は <see cref="HookResult.Ok"/>、拒否または FailClose 時は拒否結果。</returns>
    public Task<HookResult> DispatchPreUploadAsync(FtpTransferContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.FromResult(HookResult.Ok())
            : DispatchPreCoreAsync(
                "PreUpload",
                ctx.Username,
                ctx.RemoteIp,
                ctx.VirtualPath,
                (hook, hookCt) => hook.OnPreUploadAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchPostUploadAsync] 登録済みフックの <see cref="IFtpEventHook.OnPostUploadAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">完了結果を含む転送コンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>全フック実行完了を表すタスク。</returns>
    public Task DispatchPostUploadAsync(FtpTransferContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.CompletedTask
            : DispatchPostCoreAsync(
                "PostUpload",
                ctx.Username,
                ctx.RemoteIp,
                ctx.VirtualPath,
                (hook, hookCt) => hook.OnPostUploadAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchUploadVerifyAsync] 登録済みフックの <see cref="IFtpEventHook.OnUploadVerifyAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">一時ファイル情報を含むアップロード検証コンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>全フック許可時は <see cref="HookResult.Ok"/>、拒否または FailClose 時は拒否結果。</returns>
    public Task<HookResult> DispatchUploadVerifyAsync(FtpUploadVerifyContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.FromResult(HookResult.Ok())
            : DispatchPreCoreAsync(
                "UploadVerify",
                ctx.Username,
                ctx.RemoteIp,
                ctx.VirtualPath,
                (hook, hookCt) => hook.OnUploadVerifyAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchPreDeleteAsync] 登録済みフックの <see cref="IFtpEventHook.OnPreDeleteAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">削除対象パスコンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>許可時は <see cref="HookResult.Ok"/>、拒否または FailClose 時は拒否結果。</returns>
    public Task<HookResult> DispatchPreDeleteAsync(FtpPathContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.FromResult(HookResult.Ok())
            : DispatchPreCoreAsync(
                "PreDelete",
                ctx.Username,
                ctx.RemoteIp,
                ctx.VirtualPath,
                (hook, hookCt) => hook.OnPreDeleteAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchPostDeleteAsync] 登録済みフックの <see cref="IFtpEventHook.OnPostDeleteAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">削除結果を含むパスコンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>全フック実行完了を表すタスク。</returns>
    public Task DispatchPostDeleteAsync(FtpPathContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.CompletedTask
            : DispatchPostCoreAsync(
                "PostDelete",
                ctx.Username,
                ctx.RemoteIp,
                ctx.VirtualPath,
                (hook, hookCt) => hook.OnPostDeleteAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchPostDownloadAsync] 登録済みフックの <see cref="IFtpEventHook.OnPostDownloadAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">転送完了結果を含むコンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>全フック実行完了を表すタスク。</returns>
    public Task DispatchPostDownloadAsync(FtpTransferContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.CompletedTask
            : DispatchPostCoreAsync(
                "PostDownload",
                ctx.Username,
                ctx.RemoteIp,
                ctx.VirtualPath,
                (hook, hookCt) => hook.OnPostDownloadAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchPostPathChangeAsync] 登録済みフックの <see cref="IFtpEventHook.OnPostPathChangeAsync"/> を優先順に実行します。
    /// </summary>
    /// <param name="ctx">パス変更結果を含むコンテキスト。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>全フック実行完了を表すタスク。</returns>
    public Task DispatchPostPathChangeAsync(FtpPathChangeContext ctx, CancellationToken ct = default)
        => _hooks.Length == 0
            ? Task.CompletedTask
            : DispatchPostCoreAsync(
                "PostPathChange",
                ctx.Username,
                ctx.RemoteIp,
                ctx.DestinationVirtualPath ?? ctx.VirtualPath,
                (hook, hookCt) => hook.OnPostPathChangeAsync(ctx, hookCt),
                ct);

    /// <summary>
    /// [DispatchPreCoreAsync] Pre 系フックの順次実行・ショートサーキット・タイムアウト/例外隔離および FailOpen/FailClose 分岐を実行します。
    /// </summary>
    /// <param name="stage">イベント種別名。</param>
    /// <param name="actorId">操作実行ユーザー名。</param>
    /// <param name="sourceIp">接続元 IP アドレス。</param>
    /// <param name="targetResource">対象リソース識別子。</param>
    /// <param name="invoker">各フックの非同期呼び出しデリゲート。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>最終的なフック許可または拒否判定。</returns>
    private async Task<HookResult> DispatchPreCoreAsync(
        string stage,
        string actorId,
        string sourceIp,
        string targetResource,
        Func<IFtpEventHook, CancellationToken, Task<HookResult>> invoker,
        CancellationToken ct)
    {
        foreach (IFtpEventHook hook in _hooks)
        {
            ct.ThrowIfCancellationRequested();

            TimeSpan effectiveTimeout = ResolveEffectiveTimeout(hook.Timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linkedCts.CancelAfter(effectiveTimeout);

            try
            {
                HookResult result = await invoker(hook, linkedCts.Token);
                if (!result.Allow)
                {
                    _logger.LogInformation(
                        "FTP hook {HookId} denied {Stage} operation on {Resource} (Status={StatusCode}, Message={Message}).",
                        hook.HookId,
                        stage,
                        targetResource,
                        result.FtpStatusCode,
                        result.Message);
                    if (string.Equals(stage, "UploadVerify", StringComparison.Ordinal))
                    {
                        await RecordHookDenialAsync(hook, stage, actorId, sourceIp, targetResource, result, ct);
                    }
                    return result;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                await RecordHookFailureAsync(hook, stage, actorId, sourceIp, targetResource, isTimeout: true, ex, ct);
                if (hook.FailurePolicy == HookFailurePolicy.FailClose)
                {
                    return HookResult.Deny(451, $"Requested action aborted: security hook '{hook.HookId}' timed out.");
                }
            }
            catch (Exception ex)
            {
                await RecordHookFailureAsync(hook, stage, actorId, sourceIp, targetResource, isTimeout: false, ex, ct);
                if (hook.FailurePolicy == HookFailurePolicy.FailClose)
                {
                    return HookResult.Deny(451, $"Requested action aborted: security hook '{hook.HookId}' failed.");
                }
            }
        }

        return HookResult.Ok();
    }

    /// <summary>
    /// [DispatchPostCoreAsync] Post 系フックの順次実行と個別タイムアウト・例外隔離を実行します。
    /// </summary>
    /// <param name="stage">イベント種別名。</param>
    /// <param name="actorId">操作実行ユーザー名。</param>
    /// <param name="sourceIp">接続元 IP アドレス。</param>
    /// <param name="targetResource">対象リソース識別子。</param>
    /// <param name="invoker">各フックの非同期呼び出しデリゲート。</param>
    /// <param name="ct">呼び出し元キャンセルトークン。</param>
    /// <returns>全フック処理の完了タスク。</returns>
    private async Task DispatchPostCoreAsync(
        string stage,
        string actorId,
        string sourceIp,
        string targetResource,
        Func<IFtpEventHook, CancellationToken, Task> invoker,
        CancellationToken ct)
    {
        foreach (IFtpEventHook hook in _hooks)
        {
            ct.ThrowIfCancellationRequested();

            TimeSpan effectiveTimeout = ResolveEffectiveTimeout(hook.Timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linkedCts.CancelAfter(effectiveTimeout);

            try
            {
                await invoker(hook, linkedCts.Token);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                await RecordHookFailureAsync(hook, stage, actorId, sourceIp, targetResource, isTimeout: true, ex, ct);
            }
            catch (Exception ex)
            {
                await RecordHookFailureAsync(hook, stage, actorId, sourceIp, targetResource, isTimeout: false, ex, ct);
            }
        }
    }

    /// <summary>
    /// [RecordHookFailureAsync] フックのタイムアウトまたは例外をログ・テレメトリー・監査ログへ記録します。
    /// </summary>
    /// <param name="hook">障害が発生したフック。</param>
    /// <param name="stage">イベント種別名。</param>
    /// <param name="actorId">操作実行ユーザー名。</param>
    /// <param name="sourceIp">接続元 IP アドレス。</param>
    /// <param name="targetResource">対象リソース識別子。</param>
    /// <param name="isTimeout">タイムアウトによる中断の場合は <see langword="true"/>。</param>
    /// <param name="ex">捕捉された例外。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>記録完了タスク。</returns>
    private async Task RecordHookFailureAsync(
        IFtpEventHook hook,
        string stage,
        string actorId,
        string sourceIp,
        string targetResource,
        bool isTimeout,
        Exception ex,
        CancellationToken ct)
    {
        string reason = isTimeout ? "timed out" : "threw an exception";
        string policyText = hook.FailurePolicy.ToString();

        _logger.LogWarning(
            ex,
            "FTP hook {HookId} {Reason} during {Stage} (Policy={Policy}, Resource={Resource}).",
            hook.HookId,
            reason,
            stage,
            policyText,
            targetResource);

        _telemetry?.AppendLog(
            hook.FailurePolicy == HookFailurePolicy.FailClose ? JinraiFtpdLogLevel.Error : JinraiFtpdLogLevel.Warn,
            "HOOK",
            $"FTP フック '{hook.HookId}' の実行中に{(isTimeout ? "タイムアウト" : "例外")}が発生しました (Stage={stage}, Policy={policyText}, Resource={targetResource}): {ex.Message}");

        if (_scopeFactory is null)
        {
            return;
        }

        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            IAuditLogService? audit = scope.ServiceProvider.GetService<IAuditLogService>();
            if (audit is null)
            {
                return;
            }

            string detailJson = JsonSerializer.Serialize(new
            {
                hookId = hook.HookId,
                stage,
                failurePolicy = policyText,
                reason = isTimeout ? "Timeout" : ex.GetType().Name,
                message = ex.Message,
            });

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "FtpHook",
                    ActorId: string.IsNullOrWhiteSpace(actorId) ? "anonymous" : actorId,
                    SourceIp: string.IsNullOrWhiteSpace(sourceIp) ? "unknown" : sourceIp,
                    Action: isTimeout ? "HookTimeout" : "HookException",
                    TargetResource: targetResource,
                    Result: hook.FailurePolicy == HookFailurePolicy.FailClose ? "Denied" : "AllowedFailOpen",
                    DetailJson: detailJson),
                ct);
        }
        catch (Exception auditEx)
        {
            _logger.LogWarning(auditEx, "Failed to write audit log entry for hook failure ({HookId}).", hook.HookId);
        }
    }

    /// <summary>
    /// [RecordHookDenialAsync] アップロード検証フック等による明示的な拒否判定をテレメトリーおよび監査ログへ記録します。
    /// </summary>
    private async Task RecordHookDenialAsync(
        IFtpEventHook hook,
        string stage,
        string actorId,
        string sourceIp,
        string targetResource,
        HookResult result,
        CancellationToken ct)
    {
        int statusCode = result.FtpStatusCode ?? 550;
        string reason = string.IsNullOrWhiteSpace(result.Message) ? "Denied by security hook." : result.Message;

        _telemetry?.AppendLog(
            JinraiFtpdLogLevel.Warn,
            "HOOK",
            $"FTP フック '{hook.HookId}' が {stage} を拒否しました (Resource={targetResource}, Status={statusCode}, User={actorId}, IP={sourceIp}): {reason}");

        if (_scopeFactory is null)
        {
            return;
        }

        try
        {
            using IServiceScope scope = _scopeFactory.CreateScope();
            IAuditLogService? audit = scope.ServiceProvider.GetService<IAuditLogService>();
            if (audit is null)
            {
                return;
            }

            string detailJson = JsonSerializer.Serialize(new
            {
                hookId = hook.HookId,
                stage,
                ftpStatusCode = statusCode,
                message = reason,
            });

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "FtpHook",
                    ActorId: string.IsNullOrWhiteSpace(actorId) ? "anonymous" : actorId,
                    SourceIp: string.IsNullOrWhiteSpace(sourceIp) ? "unknown" : sourceIp,
                    Action: "UploadVerifyDenied",
                    TargetResource: targetResource,
                    Result: "Denied",
                    DetailJson: detailJson),
                ct);
        }
        catch (Exception auditEx)
        {
            _logger.LogWarning(auditEx, "Failed to write audit log entry for hook denial ({HookId}).", hook.HookId);
        }
    }

    /// <summary>
    /// [ResolveEffectiveTimeout] 0 以下の不正なタイムアウト値に対して安全な既定値（5 秒）を補完します。
    /// </summary>
    /// <param name="configured">フックが宣言したタイムアウト。</param>
    /// <returns>有効な正の <see cref="TimeSpan"/>。</returns>
    private static TimeSpan ResolveEffectiveTimeout(TimeSpan configured)
        => configured > TimeSpan.Zero ? configured : DefaultFallbackTimeout;
}

