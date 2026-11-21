using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Application.Storage;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Infrastructure.BackgroundServices;

public sealed record TempFileGcMountTarget(Guid MountId, IStorageProvider StorageProvider);

public interface IMountStorageAccessor
{
    Task<IReadOnlyList<TempFileGcMountTarget>> GetEnabledMountsAsync(CancellationToken ct = default);
}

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

public sealed class TempFileGarbageCollectorService(
    IMountStorageAccessor mountStorageAccessor,
    IActiveHandleRegistry activeHandleRegistry,
    IAuditLogService auditLogService,
    ILogger<TempFileGarbageCollectorService> logger,
    TempFileGarbageCollectorOptions? options = null,
    TimeProvider? timeProvider = null) : BackgroundService
{
    private readonly TempFileGarbageCollectorOptions _options = options ?? TempFileGarbageCollectorOptions.Default;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(_options.InitialDelay, _timeProvider, stoppingToken);
        }
        catch (OperationCanceledException)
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
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public async Task<int> RunGarbageCollectionCycleAsync(CancellationToken ct = default)
    {
        int deletedCount = 0;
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
                }
            }
        }

        return deletedCount;
    }

    private async Task SafeRunCycleAsync(CancellationToken ct)
    {
        try
        {
            await RunGarbageCollectionCycleAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception during temporary file garbage collection.");
        }
    }
}

