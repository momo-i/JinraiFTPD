// ============================================================================
// ファイル名 : MetricsFtpEventHook.cs
// 機能概要   : FTP 事後イベントからメトリクスカウンタをノンブロッキング加算するフック実装
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using JinraiFTPD.Contracts.Hooks;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [MetricsFtpEventHook] ログイン・アップロード・ダウンロード・削除の事後イベントを <see cref="MetricsCollector"/> へ集計します。
/// </summary>
public sealed class MetricsFtpEventHook(MetricsCollector collector) : IFtpEventHook
{
    /// <summary>フック一意識別子。</summary>
    public const string DefaultHookId = "jinrai.observability.metrics.hook";

    /// <inheritdoc />
    public string HookId => DefaultHookId;

    /// <inheritdoc />
    public int Priority => 920;

    /// <inheritdoc />
    public HookFailurePolicy FailurePolicy => HookFailurePolicy.FailOpen;

    /// <inheritdoc />
    public TimeSpan Timeout => TimeSpan.FromSeconds(2);

    /// <inheritdoc />
    public Task OnPostLoginAsync(FtpLoginContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Succeeded)
        {
            collector.IncrementLoginSuccess();
        }
        else
        {
            collector.IncrementLoginFailure();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task OnPostUploadAsync(FtpTransferContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Succeeded)
        {
            collector.IncrementUploads();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task OnPostDownloadAsync(FtpTransferContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Succeeded)
        {
            collector.IncrementDownloads();
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task OnPostDeleteAsync(FtpPathContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Succeeded)
        {
            collector.IncrementDeletes();
        }

        return Task.CompletedTask;
    }
}

