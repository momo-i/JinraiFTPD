// ============================================================================
// ファイル名 : DailyRollupStatsRecorder.cs
// 機能概要   : 転送・アクセス・システムログを日次ロールアップ (daily_rollup_stats) へ FailOpen で原子的インクリメント蓄積するサービス
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;

namespace JinraiFTPD.Infrastructure.Telemetry;

/// <summary>
/// [DailyRollupStatsRecorder] メモリ集約バッファ＋定期フラッシュ＋EF Core 原子的加算により、本番処理を阻害せず日次統計を蓄積する実装です。
/// </summary>
public sealed class DailyRollupStatsRecorder(
    IServiceScopeFactory scopeFactory,
    TimeProvider? timeProvider = null) : IDailyRollupStatsRecorder, IHostedService, IDisposable
{
    /// <summary>ロールアップ有効化フラグの DB 設定キー。</summary>
    public const string EnabledSettingKey = "stats.rollup.enabled";

    /// <summary>ロールアップ保持日数 (0=無期限) の DB 設定キー。</summary>
    public const string RetentionDaysSettingKey = "stats.rollup.retention_days";

    /// <summary>既定の保持日数 (3 年)。</summary>
    public const int DefaultRetentionDays = 1095;

    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SettingsCacheTtl = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetentionCleanupInterval = TimeSpan.FromHours(12);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<RollupKey, RollupDelta> _buffer = new();
    private readonly SemaphoreSlim _flushLock = new(1, 1);
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    private bool _cachedEnabled = true;
    private int _cachedRetentionDays = DefaultRetentionDays;
    private DateTimeOffset _settingsCachedAtUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastRetentionCleanupAtUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    private readonly record struct RollupKey(
        string StatDateUtc,
        string Category,
        string DimensionKey,
        string DimensionSub);

    private sealed class RollupDelta
    {
        public long UploadBytes;
        public long DownloadBytes;
        public long TransferCount;
        public long ErrorCount;
        public long EventCount;
        public long LatestOccurredTicks;

        public void Merge(long upload, long download, long transfer, long error, long ev, DateTimeOffset occurredAtUtc)
        {
            if (upload > 0) Interlocked.Add(ref UploadBytes, upload);
            if (download > 0) Interlocked.Add(ref DownloadBytes, download);
            if (transfer > 0) Interlocked.Add(ref TransferCount, transfer);
            if (error > 0) Interlocked.Add(ref ErrorCount, error);
            if (ev > 0) Interlocked.Add(ref EventCount, ev);

            long ticks = occurredAtUtc.ToUniversalTime().UtcTicks;
            long prev;
            do
            {
                prev = Interlocked.Read(ref LatestOccurredTicks);
                if (ticks <= prev) break;
            }
            while (Interlocked.CompareExchange(ref LatestOccurredTicks, ticks, prev) != prev);
        }

        public bool IsZero =>
            UploadBytes == 0 && DownloadBytes == 0 && TransferCount == 0 && ErrorCount == 0 && EventCount == 0;
    }

    /// <summary>
    /// [RecordTransfer] ファイル転送の完了または失敗・中断をメモリバッファへ非ブロッキング加算します。
    /// </summary>
    public void RecordTransfer(
        string? username,
        string? groupName,
        string? protocol,
        bool isDownload,
        long bytes,
        bool succeeded,
        DateTimeOffset? occurredAtUtc = null)
    {
        try
        {
            DateTimeOffset ts = (occurredAtUtc ?? _time.GetUtcNow()).ToUniversalTime();
            long safeBytes = Math.Max(0, bytes);
            var key = new RollupKey(
                DailyRollupCategories.FormatUtcDateKey(ts),
                DailyRollupCategories.Transfer,
                DailyRollupCategories.NormalizeUsername(username),
                DailyRollupCategories.EncodeTransferSub(protocol, groupName));

            Enqueue(
                key,
                upload: !isDownload ? safeBytes : 0,
                download: isDownload ? safeBytes : 0,
                transfer: succeeded ? 1 : 0,
                error: succeeded ? 0 : 1,
                ev: 1,
                ts);
        }
        catch
        {
            // FailOpen: 統計記録失敗が本番転送を阻害してはならない
        }
    }

    /// <summary>
    /// [RecordAccessEvent] ログイン成否・IP ブロック発火・ACL 拒否などのアクセスイベントを非ブロッキング加算します。
    /// </summary>
    public void RecordAccessEvent(
        string eventType,
        string? targetIpOrPath,
        string? component,
        bool isError = false,
        DateTimeOffset? occurredAtUtc = null)
    {
        try
        {
            DateTimeOffset ts = (occurredAtUtc ?? _time.GetUtcNow()).ToUniversalTime();
            var key = new RollupKey(
                DailyRollupCategories.FormatUtcDateKey(ts),
                DailyRollupCategories.Access,
                DailyRollupCategories.EncodeAccessKey(eventType, targetIpOrPath),
                DailyRollupCategories.NormalizeComponent(component, uppercase: false));

            Enqueue(key, upload: 0, download: 0, transfer: 0, error: isError ? 1 : 0, ev: 1, ts);
        }
        catch
        {
            // FailOpen
        }
    }

    /// <summary>
    /// [RecordSystemLog] システムログのレベル別発生件数を非ブロッキング加算します。
    /// </summary>
    public void RecordSystemLog(
        JinraiFtpdLogLevel level,
        string? component,
        DateTimeOffset? occurredAtUtc = null)
    {
        try
        {
            DateTimeOffset ts = (occurredAtUtc ?? _time.GetUtcNow()).ToUniversalTime();
            string levelLabel = JinraiFtpdLogLevelParser.ToLabel(level);
            var key = new RollupKey(
                DailyRollupCategories.FormatUtcDateKey(ts),
                DailyRollupCategories.System,
                levelLabel,
                DailyRollupCategories.NormalizeComponent(component, uppercase: true));

            Enqueue(
                key,
                upload: 0,
                download: 0,
                transfer: 0,
                error: level >= JinraiFtpdLogLevel.Warn ? 1 : 0,
                ev: 1,
                ts);
        }
        catch
        {
            // FailOpen
        }
    }

    /// <summary>
    /// [FlushAsync] バッファに蓄積された差分をデータベースへ原子的に反映します。DB 障害時も例外を送出しません (FailOpen)。
    /// </summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            return;
        }

        if (_buffer.IsEmpty)
        {
            return;
        }

        List<KeyValuePair<RollupKey, RollupDelta>> snapshot = DrainBuffer();
        if (snapshot.Count == 0)
        {
            return;
        }

        bool lockAcquired = false;
        try
        {
            await _flushLock.WaitAsync(ct);
            lockAcquired = true;

            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            DateTimeOffset now = _time.GetUtcNow();

            (bool enabled, int retentionDays) = await LoadRollupSettingsAsync(db, now, ct);
            if (!enabled)
            {
                return;
            }

            foreach (KeyValuePair<RollupKey, RollupDelta> pair in snapshot)
            {
                await UpsertDeltaAtomicAsync(db, pair.Key, pair.Value, now, ct);
            }

            if (retentionDays > 0
                && (_lastRetentionCleanupAtUtc == DateTimeOffset.MinValue || (now - _lastRetentionCleanupAtUtc) >= RetentionCleanupInterval))
            {
                _lastRetentionCleanupAtUtc = now;
                string cutoffDate = now.ToUniversalTime().AddDays(-retentionDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                await db.DailyRollupStats
                    .Where(x => string.Compare(x.StatDateUtc, cutoffDate) < 0)
                    .ExecuteDeleteAsync(ct);
            }
        }
        catch
        {
            // FailOpen: 統計フラッシュ障害は本番サービスおよび呼び出し元へ波及させない
        }
        finally
        {
            if (lockAcquired)
            {
                _flushLock.Release();
            }
        }
    }

    /// <summary>
    /// [StartAsync] 定期フラッシュバックグラウンドタスクを開始します。
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _loopCts = new CancellationTokenSource();
        CancellationToken token = _loopCts.Token;
        _loopTask = Task.Run(() => RunFlushLoopAsync(token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>
    /// [StopAsync] バックグラウンドループを停止し、残存バッファをベストエフォートでフラッシュします。
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_loopCts is not null)
        {
            try
            {
                await _loopCts.CancelAsync();
            }
            catch
            {
                // Ignore cancellation errors on shutdown
            }
        }

        if (_loopTask is not null)
        {
            try
            {
                await _loopTask;
            }
            catch
            {
                // Ignore loop errors on shutdown
            }
        }

        await FlushAsync(cancellationToken);
    }

    /// <summary>
    /// [Dispose] 管理リソースを解放します。
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _loopCts?.Dispose();
        _flushLock.Dispose();
    }

    private void Enqueue(RollupKey key, long upload, long download, long transfer, long error, long ev, DateTimeOffset ts)
    {
        RollupDelta acc = _buffer.GetOrAdd(key, static _ => new RollupDelta());
        acc.Merge(upload, download, transfer, error, ev, ts);
    }

    private List<KeyValuePair<RollupKey, RollupDelta>> DrainBuffer()
    {
        var drained = new List<KeyValuePair<RollupKey, RollupDelta>>();
        foreach (RollupKey key in _buffer.Keys)
        {
            if (_buffer.TryRemove(key, out RollupDelta? delta) && !delta.IsZero)
            {
                drained.Add(new KeyValuePair<RollupKey, RollupDelta>(key, delta));
            }
        }

        return drained;
    }

    private async Task RunFlushLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(FlushInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                await FlushAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    private async Task<(bool Enabled, int RetentionDays)> LoadRollupSettingsAsync(
        JinraiFtpdDbContext db,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (_settingsCachedAtUtc != DateTimeOffset.MinValue && (now - _settingsCachedAtUtc) < SettingsCacheTtl)
        {
            return (_cachedEnabled, _cachedRetentionDays);
        }

        bool enabled = true;
        int retentionDays = DefaultRetentionDays;
        try
        {
            List<SettingEntity> rows = await db.Settings
                .AsNoTracking()
                .Where(s => s.Key == EnabledSettingKey || s.Key == RetentionDaysSettingKey)
                .ToListAsync(ct);

            foreach (SettingEntity row in rows)
            {
                if (row.Key == EnabledSettingKey && bool.TryParse(row.Value?.Trim(), out bool parsedEnabled))
                {
                    enabled = parsedEnabled;
                }
                else if (row.Key == RetentionDaysSettingKey
                    && int.TryParse(row.Value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedDays))
                {
                    retentionDays = Math.Clamp(parsedDays, 0, 36500);
                }
            }
        }
        catch
        {
            // Fallback to defaults on read errors
        }

        _cachedEnabled = enabled;
        _cachedRetentionDays = retentionDays;
        _settingsCachedAtUtc = now;
        return (enabled, retentionDays);
    }

    private static async Task UpsertDeltaAtomicAsync(
        JinraiFtpdDbContext db,
        RollupKey key,
        RollupDelta delta,
        DateTimeOffset fallbackNow,
        CancellationToken ct)
    {
        DateTimeOffset latestUtc = delta.LatestOccurredTicks > 0
            ? new DateTimeOffset(delta.LatestOccurredTicks, TimeSpan.Zero)
            : fallbackNow.ToUniversalTime();

        long up = delta.UploadBytes;
        long dl = delta.DownloadBytes;
        long tc = delta.TransferCount;
        long ec = delta.ErrorCount;
        long ev = delta.EventCount;

        int updated = await db.DailyRollupStats
            .Where(x => x.StatDateUtc == key.StatDateUtc
                && x.Category == key.Category
                && x.DimensionKey == key.DimensionKey
                && x.DimensionSub == key.DimensionSub)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(x => x.UploadBytes, x => x.UploadBytes + up)
                    .SetProperty(x => x.DownloadBytes, x => x.DownloadBytes + dl)
                    .SetProperty(x => x.TransferCount, x => x.TransferCount + tc)
                    .SetProperty(x => x.ErrorCount, x => x.ErrorCount + ec)
                    .SetProperty(x => x.EventCount, x => x.EventCount + ev)
                    .SetProperty(x => x.UpdatedAt, latestUtc),
                ct);

        if (updated > 0)
        {
            return;
        }

        var entity = new DailyRollupStatEntity
        {
            Id = Guid.CreateVersion7(latestUtc),
            StatDateUtc = key.StatDateUtc,
            Category = key.Category,
            DimensionKey = key.DimensionKey,
            DimensionSub = key.DimensionSub,
            UploadBytes = up,
            DownloadBytes = dl,
            TransferCount = tc,
            ErrorCount = ec,
            EventCount = ev,
            UpdatedAt = latestUtc,
        };

        db.DailyRollupStats.Add(entity);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(entity).State = EntityState.Detached;
            await db.DailyRollupStats
                .Where(x => x.StatDateUtc == key.StatDateUtc
                    && x.Category == key.Category
                    && x.DimensionKey == key.DimensionKey
                    && x.DimensionSub == key.DimensionSub)
                .ExecuteUpdateAsync(
                    s => s
                        .SetProperty(x => x.UploadBytes, x => x.UploadBytes + up)
                        .SetProperty(x => x.DownloadBytes, x => x.DownloadBytes + dl)
                        .SetProperty(x => x.TransferCount, x => x.TransferCount + tc)
                        .SetProperty(x => x.ErrorCount, x => x.ErrorCount + ec)
                        .SetProperty(x => x.EventCount, x => x.EventCount + ev)
                        .SetProperty(x => x.UpdatedAt, latestUtc),
                    ct);
        }
    }
}

