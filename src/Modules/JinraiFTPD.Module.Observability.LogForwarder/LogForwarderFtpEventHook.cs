// ============================================================================
// ファイル名 : LogForwarderFtpEventHook.cs
// 機能概要   : FTP 事後イベント（ログイン・アップロード・ダウンロード・削除・MKDIR/リネーム）をログ転送キューへ投入するフック
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using JinraiFTPD.Contracts.Hooks;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [LogForwarderFtpEventHook] FTP 事後フックを受け取り、ノンブロッキングで <see cref="LogForwarderDispatcher"/> へ渡します。
/// </summary>
public sealed class LogForwarderFtpEventHook(LogForwarderDispatcher dispatcher) : IFtpEventHook
{
    /// <summary>フック一意識別子。</summary>
    public const string DefaultHookId = "jinrai.observability.logforwarder.hook";

    /// <inheritdoc />
    public string HookId => DefaultHookId;

    /// <inheritdoc />
    public int Priority => 910;

    /// <inheritdoc />
    public HookFailurePolicy FailurePolicy => HookFailurePolicy.FailOpen;

    /// <inheritdoc />
    public TimeSpan Timeout => TimeSpan.FromSeconds(2);

    /// <inheritdoc />
    public Task OnPostLoginAsync(FtpLoginContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        int eventId = ctx.Succeeded ? LogForwarderEventIds.LoginSuccess : LogForwarderEventIds.LoginFailed;
        string eventType = ctx.Succeeded ? "LoginSuccess" : "LoginFailed";
        LogForwarderSeverity severity = ctx.Succeeded ? LogForwarderSeverity.Info : LogForwarderSeverity.Warning;
        string message = ctx.Succeeded
            ? $"FTP login succeeded for user '{ctx.Username}' from {ctx.RemoteIp}."
            : $"FTP login failed for user '{ctx.Username}' from {ctx.RemoteIp}.";

        dispatcher.Enqueue(new LogForwarderEvent(
            EventId: eventId,
            Category: ctx.Succeeded ? "LoginSuccess" : "LoginFailed",
            EventType: eventType,
            Severity: severity,
            Message: message,
            TimestampUtc: DateTimeOffset.UtcNow,
            Username: ctx.Username,
            RemoteIp: ctx.RemoteIp,
            Outcome: ctx.Succeeded ? "Success" : "Failed"));

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task OnPostUploadAsync(FtpTransferContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        dispatcher.Enqueue(new LogForwarderEvent(
            EventId: LogForwarderEventIds.FileTransfer,
            Category: "FileTransfer",
            EventType: "PostUpload",
            Severity: ctx.Succeeded ? LogForwarderSeverity.Info : LogForwarderSeverity.Warning,
            Message: ctx.Succeeded
                ? $"FTP upload completed for '{ctx.VirtualPath}' ({ctx.FileSizeBytes} bytes)."
                : $"FTP upload failed for '{ctx.VirtualPath}'.",
            TimestampUtc: DateTimeOffset.UtcNow,
            Username: ctx.Username,
            RemoteIp: ctx.RemoteIp,
            VirtualPath: ctx.VirtualPath,
            Outcome: ctx.Succeeded ? "Success" : "Failed",
            BytesTransferred: ctx.FileSizeBytes));

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task OnPostDownloadAsync(FtpTransferContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        dispatcher.Enqueue(new LogForwarderEvent(
            EventId: LogForwarderEventIds.FileTransfer,
            Category: "FileTransfer",
            EventType: "PostDownload",
            Severity: ctx.Succeeded ? LogForwarderSeverity.Info : LogForwarderSeverity.Warning,
            Message: ctx.Succeeded
                ? $"FTP download completed for '{ctx.VirtualPath}' ({ctx.FileSizeBytes} bytes)."
                : $"FTP download aborted for '{ctx.VirtualPath}'.",
            TimestampUtc: DateTimeOffset.UtcNow,
            Username: ctx.Username,
            RemoteIp: ctx.RemoteIp,
            VirtualPath: ctx.VirtualPath,
            Outcome: ctx.Succeeded ? "Success" : "Failed",
            BytesTransferred: ctx.FileSizeBytes));

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task OnPostDeleteAsync(FtpPathContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        string targetKind = ctx.DirectoryOnly ? "directory" : "file";
        dispatcher.Enqueue(new LogForwarderEvent(
            EventId: LogForwarderEventIds.FileChange,
            Category: "FileChange",
            EventType: "PostDelete",
            Severity: ctx.Succeeded ? LogForwarderSeverity.Notice : LogForwarderSeverity.Warning,
            Message: ctx.Succeeded
                ? $"FTP {targetKind} deleted: '{ctx.VirtualPath}'."
                : $"FTP {targetKind} delete failed: '{ctx.VirtualPath}'.",
            TimestampUtc: DateTimeOffset.UtcNow,
            Username: ctx.Username,
            RemoteIp: ctx.RemoteIp,
            VirtualPath: ctx.VirtualPath,
            Outcome: ctx.Succeeded ? "Success" : "Failed"));

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task OnPostPathChangeAsync(FtpPathChangeContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        string op = string.IsNullOrWhiteSpace(ctx.Operation) ? "PathChange" : ctx.Operation;
        string msg = !string.IsNullOrWhiteSpace(ctx.DestinationVirtualPath)
            ? $"FTP {op} from '{ctx.VirtualPath}' to '{ctx.DestinationVirtualPath}' ({(ctx.Succeeded ? "Success" : "Failed")})."
            : $"FTP {op} on '{ctx.VirtualPath}' ({(ctx.Succeeded ? "Success" : "Failed")}).";

        dispatcher.Enqueue(new LogForwarderEvent(
            EventId: LogForwarderEventIds.FileChange,
            Category: "FileChange",
            EventType: op,
            Severity: ctx.Succeeded ? LogForwarderSeverity.Notice : LogForwarderSeverity.Warning,
            Message: msg,
            TimestampUtc: DateTimeOffset.UtcNow,
            Username: ctx.Username,
            RemoteIp: ctx.RemoteIp,
            VirtualPath: ctx.VirtualPath,
            DestinationVirtualPath: ctx.DestinationVirtualPath,
            Outcome: ctx.Succeeded ? "Success" : "Failed"));

        return Task.CompletedTask;
    }
}

