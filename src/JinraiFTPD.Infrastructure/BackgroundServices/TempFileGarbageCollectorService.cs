// ============================================================================
// ファイル名 : TempFileGarbageCollectorService.cs
// 機能概要   : 有効なマウント上に残存する期限切れ一時ファイルを定期回収し監査ログを記録するバックグラウンドサービス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-25
// ============================================================================

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Storage;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Storage.Abstractions;

namespace JinraiFTPD.Infrastructure.BackgroundServices;

/// <summary>
/// [TempFileGcMountTarget] ガベージコレクション対象となるマウントの識別子とストレージプロバイダの組を表すレコードです。
/// </summary>
/// <param name="MountId">マウントの一意識別子。</param>
/// <param name="StorageProvider">対象マウントを操作する <see cref="IStorageProvider"/>。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record TempFileGcMountTarget(Guid MountId, IStorageProvider StorageProvider);

/// <summary>
/// [TempFileGcCycleResult] 1 回分の一時ファイル GC 実行結果サマリーを表します。
/// </summary>
/// <param name="DeletedFiles">削除に成功した一時ファイル件数。</param>
/// <param name="FreedBytes">解放された合計サイズ（バイト）。</param>
/// <param name="ExecutedAtUtc">実行完了時刻（UTC）。</param>
public sealed record TempFileGcCycleResult(int DeletedFiles, long FreedBytes, DateTimeOffset ExecutedAtUtc);

/// <summary>
/// 有効化されているマウントのストレージプロバイダ一覧を取得するためのアクセサインターフェースです。
/// </summary>
public interface IMountStorageAccessor
{
    /// <summary>
    /// [GetEnabledMountsAsync] 現在有効なマウントの <see cref="TempFileGcMountTarget"/> 一覧を非同期で取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>有効マウント情報の読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<IReadOnlyList<TempFileGcMountTarget>> GetEnabledMountsAsync(CancellationToken ct = default);
}

/// <summary>
/// [TempFileGarbageCollectorOptions] 一時ファイルガベージコレクタの実行スケジュールと保持期間設定を表すレコードです。
/// </summary>
/// <param name="InitialDelay">サービス起動後から初回実行までの待機時間。</param>
/// <param name="Interval">定期実行の間隔。</param>
/// <param name="RetentionPeriod">孤立一時ファイルを削除対象とするまでの保持期間。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record TempFileGarbageCollectorOptions(
    TimeSpan InitialDelay,
    TimeSpan Interval,
    TimeSpan RetentionPeriod)
{
    public static TempFileGarbageCollectorOptions Default { get; } = new(
        InitialDelay: TimeSpan.FromSeconds(10),
        Interval: TimeSpan.FromMinutes(60),
        RetentionPeriod: TimeSpan.FromHours(24));
}

/// <summary>
/// [TempFileGarbageCollectorService] アクティブでない古い一時ファイルを定期走査して削除するホストサービスです。
/// </summary>
/// <param name="mountStorageAccessor">有効マウントのストレージプロバイダを取得するアクセサ。</param>
/// <param name="activeHandleRegistry">現在転送中の一時ファイルを判定するレジストリ。</param>
/// <param name="scopeFactory">削除結果を記録する監査ログサービスを都度スコープ解決するためのファクトリ。</param>
/// <param name="logger">ログ出力用ロガー。</param>
/// <param name="options">GC 実行設定（省略時は <see cref="TempFileGarbageCollectorOptions.Default"/>）。</param>
/// <param name="timeProvider">時刻およびタイマー制御用プロバイダ（省略時は <see cref="TimeProvider.System"/>）。</param>
/// <remarks>
/// 注意点：削除実行前に <see cref="IActiveHandleRegistry.IsTempFileActive"/> で使用中の一時ファイルを除外します。
/// </remarks>
public sealed class TempFileGarbageCollectorService(
    IMountStorageAccessor mountStorageAccessor,
    IActiveHandleRegistry activeHandleRegistry,
    IServiceScopeFactory scopeFactory,
    ILogger<TempFileGarbageCollectorService> logger,
    TempFileGarbageCollectorOptions? options = null,
    TimeProvider? timeProvider = null,
    INotificationService? notificationService = null) : BackgroundService
{
    private readonly TempFileGarbageCollectorOptions _options = options ?? TempFileGarbageCollectorOptions.Default;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// [ExecuteAsync] バックグラウンドループを開始し、初期遅延後に定期的な一時ファイル回収を実行します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止時に発火するキャンセルトークン。</param>
    /// <returns>バックグラウンド実行タスク。</returns>
    /// <remarks>
    /// 注意点：キャンセル例外は正常終了として捕捉し、例外発生時もループを維持します。
    /// </remarks>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(_options.InitialDelay, _timeProvider, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        await SafeRunCycleAsync(stoppingToken);

        using var timer = new PeriodicTimer(_options.Interval, _timeProvider);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }

                await SafeRunCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// [RunGarbageCollectionCycleAsync] 全有効マウントを走査し、保持期間を超過した非アクティブな一時ファイルを削除します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除に成功した一時ファイルの件数。</returns>
    /// <remarks>
    /// 注意点：削除成功ごとにファイル削除と監査ログ永続化の副作用が発生します。削除失敗時は警告ログを出力して処理を継続します。
    /// </remarks>
    public async Task<int> RunGarbageCollectionCycleAsync(CancellationToken ct = default)
        => (await RunGarbageCollectionCycleDetailedAsync(ct)).DeletedFiles;

    /// <summary>
    /// [RunGarbageCollectionCycleDetailedAsync] 全有効マウントを走査し、削除件数・解放バイト数・実行時刻（UTC）を返します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除件数および解放サイズを含む実行サマリー。</returns>
    public async Task<TempFileGcCycleResult> RunGarbageCollectionCycleDetailedAsync(CancellationToken ct = default)
    {
        int deletedCount = 0;
        long freedBytes = 0;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        IReadOnlyList<TempFileGcMountTarget> mounts = await mountStorageAccessor.GetEnabledMountsAsync(ct);

        foreach (TempFileGcMountTarget mount in mounts)
        {
            await foreach (StorageEntryInfo tempEntry in mount.StorageProvider.EnumerateTempFilesAsync(ct))
            {
                if (activeHandleRegistry.IsTempFileActive(mount.MountId, tempEntry.RelativePath))
                {
                    continue;
                }

                if (now - tempEntry.ModifiedAtUtc <= _options.RetentionPeriod)
                {
                    continue;
                }

                VfsResult deleteResult = await mount.StorageProvider.DeleteEntryAsync(
                    tempEntry.RelativePath,
                    directoryOnly: false,
                    ct);

                if (deleteResult.IsSuccess)
                {
                    deletedCount++;
                    freedBytes += Math.Max(0L, tempEntry.SizeBytes);
                    using IServiceScope scope = scopeFactory.CreateScope();
                    var auditLogService = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                    await auditLogService.RecordAsync(
                        new AuditLogEntryInput(
                            ActorType: "SystemGC",
                            ActorId: "TempFileGarbageCollectorService",
                            SourceIp: "127.0.0.1",
                            Action: "TEMP_GC_DELETE",
                            TargetResource: $"{mount.MountId}:{tempEntry.RelativePath}",
                            Result: "Success",
                            DetailJson: $"{{\"sizeBytes\":{tempEntry.SizeBytes}}}"),
                        ct);
                }
                else
                {
                    logger.LogWarning(
                        "Failed to delete orphaned temp file on mount {MountId}: {ErrorCode}",
                        mount.MountId,
                        deleteResult.ErrorCode);
                    PublishStorageWarning(
                        "孤立一時ファイルの削除に失敗",
                        $"マウント({mount.MountId:D})の一時ファイル '{tempEntry.RelativePath}' の削除に失敗しました({deleteResult.ErrorCode})。",
                        $"TempDeleteFail:{mount.MountId:D}");
                }
            }
        }

        if (deletedCount >= 10 || freedBytes >= 100L * 1024L * 1024L)
        {
            double freedMb = Math.Round(freedBytes / (1024.0 * 1024.0), 2);
            PublishStorageWarning(
                "大量の孤立一時ファイルを回収",
                $"一時ファイル GC により {deletedCount} 件(解放容量: {freedMb:F2} MB)の孤立一時ファイルを削除しました。",
                "TempGcLargeCleanup");
        }

        CheckHostDataDriveFreeSpace();

        return new TempFileGcCycleResult(deletedCount, freedBytes, now);
    }

    private void CheckHostDataDriveFreeSpace()
    {
        try
        {
            string? root = Path.GetPathRoot(AppContext.BaseDirectory);
            if (string.IsNullOrWhiteSpace(root))
            {
                return;
            }

            var drive = new DriveInfo(root);
            if (!drive.IsReady || drive.TotalSize <= 0)
            {
                return;
            }

            double freePercent = (drive.AvailableFreeSpace * 100.0) / drive.TotalSize;
            if (freePercent < 10.0)
            {
                double freeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                PublishStorageWarning(
                    "ストレージ空き容量の低下を検知",
                    $"ドライブ({drive.Name})の空き容量が {freePercent:F1}% (残り {freeGb:F2} GB) に低下しています。",
                    $"LowDisk:{drive.Name}");
            }
        }
        catch
        {
            // DriveInfo check is best-effort
        }
    }

    private void PublishStorageWarning(string title, string message, string cooldownKey)
    {
        if (notificationService is null)
        {
            return;
        }

        string serverName = notificationService.GetConfiguration().ServerName;
        notificationService.Publish(new NotificationEvent(
            EventType: NotificationEventType.StorageOrTempFileWarning,
            Severity: NotificationSeverity.Warning,
            Title: title,
            Message: message,
            TimestampUtc: _timeProvider.GetUtcNow(),
            ServerName: serverName,
            CooldownKey: cooldownKey));
    }

    /// <summary>
    /// [SafeRunCycleAsync] 1 回分の GC サイクルを実行し、キャンセル以外の未処理例外を捕捉してエラーログに記録します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表す <see cref="Task"/>。</returns>
    /// <remarks>
    /// 注意点：バックグラウンドループが予期しない例外で停止するのを防ぐために使用します。
    /// </remarks>
    private async Task SafeRunCycleAsync(CancellationToken ct)
    {
        try
        {
            await RunGarbageCollectionCycleAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception during temporary file garbage collection.");
        }
    }
}

