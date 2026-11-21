using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using VirtualFTP.Application.Storage;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Engine.Ipc;

public enum HandleKind
{
    Read = 1,
    Write = 2,
}

public sealed class ActiveHandleContext
{
    private long _lastAccessedTicks;

    public ActiveHandleContext(
        string handleId,
        HandleKind kind,
        string engineId,
        string sessionToken,
        string transferId,
        Guid userId,
        Guid mountId,
        string targetRelativePath,
        string? tempRelativePath,
        IStorageProvider storageProvider,
        IStorageReadHandle? readHandle,
        IStorageWriteHandle? writeHandle,
        DateTimeOffset createdAtUtc,
        long initialReadOffset = 0)
    {
        HandleId = handleId;
        Kind = kind;
        EngineId = engineId;
        SessionToken = sessionToken;
        TransferId = transferId;
        UserId = userId;
        MountId = mountId;
        TargetRelativePath = targetRelativePath;
        TempRelativePath = tempRelativePath;
        StorageProvider = storageProvider;
        ReadHandle = readHandle;
        WriteHandle = writeHandle;
        CreatedAtUtc = createdAtUtc;
        InitialReadOffset = initialReadOffset;
        _lastAccessedTicks = createdAtUtc.UtcTicks;
        CancellationSource = new CancellationTokenSource();
    }

    public string HandleId { get; }
    public HandleKind Kind { get; }
    public string EngineId { get; }
    public string SessionToken { get; }
    public string TransferId { get; }
    public Guid UserId { get; }
    public Guid MountId { get; }
    public string TargetRelativePath { get; }
    public string? TempRelativePath { get; }
    public IStorageProvider StorageProvider { get; }
    public IStorageReadHandle? ReadHandle { get; }
    public IStorageWriteHandle? WriteHandle { get; }
    public DateTimeOffset CreatedAtUtc { get; }
    public long InitialReadOffset { get; }
    public CancellationTokenSource CancellationSource { get; }

    public DateTimeOffset LastAccessedAtUtc => new(Interlocked.Read(ref _lastAccessedTicks), TimeSpan.Zero);

    public void Touch(DateTimeOffset nowUtc)
    {
        Interlocked.Exchange(ref _lastAccessedTicks, nowUtc.UtcTicks);
    }
}

public sealed record HandleTableOptions(
    TimeSpan IdleTimeout,
    TimeSpan MaxLifetime)
{
    public static HandleTableOptions Default { get; } = new(
        IdleTimeout: TimeSpan.FromSeconds(300),
        MaxLifetime: TimeSpan.FromHours(24));
}

public sealed class HandleTable(
    HandleTableOptions? options = null,
    TimeProvider? timeProvider = null) : IActiveHandleRegistry
{
    private readonly ConcurrentDictionary<string, ActiveHandleContext> _handles = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, StorageEntryInfo> _commitIdempotencyCache = new(StringComparer.Ordinal);
    private readonly HandleTableOptions _options = options ?? HandleTableOptions.Default;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public string RegisterReadHandle(
        string engineId,
        string sessionToken,
        string transferId,
        Guid userId,
        Guid mountId,
        string targetRelativePath,
        IStorageProvider storageProvider,
        IStorageReadHandle readHandle,
        long initialReadOffset = 0)
    {
        string handleId = GenerateHandleId();
        var ctx = new ActiveHandleContext(
            handleId,
            HandleKind.Read,
            engineId,
            sessionToken,
            transferId,
            userId,
            mountId,
            targetRelativePath,
            tempRelativePath: null,
            storageProvider,
            readHandle,
            writeHandle: null,
            _timeProvider.GetUtcNow(),
            initialReadOffset);

        _handles[handleId] = ctx;
        return handleId;
    }

    public string RegisterWriteHandle(
        string engineId,
        string sessionToken,
        string transferId,
        Guid userId,
        Guid mountId,
        string targetRelativePath,
        string tempRelativePath,
        IStorageProvider storageProvider,
        IStorageWriteHandle writeHandle)
    {
        string handleId = GenerateHandleId();
        var ctx = new ActiveHandleContext(
            handleId,
            HandleKind.Write,
            engineId,
            sessionToken,
            transferId,
            userId,
            mountId,
            targetRelativePath,
            tempRelativePath,
            storageProvider,
            readHandle: null,
            writeHandle,
            _timeProvider.GetUtcNow());

        _handles[handleId] = ctx;
        return handleId;
    }

    public async Task<VfsResult<ActiveHandleContext>> ValidateAndTouchAsync(
        string handleId,
        HandleKind expectedKind,
        string engineId,
        string sessionToken,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(handleId) || !_handles.TryGetValue(handleId, out ActiveHandleContext? ctx))
        {
            return VfsResult<ActiveHandleContext>.Failure(ErrorCode.HandleExpired, "Handle not found or expired.");
        }

        if (ctx.Kind != expectedKind)
        {
            return VfsResult<ActiveHandleContext>.Failure(ErrorCode.AccessDenied, "Handle kind mismatch.");
        }

        if (!string.Equals(ctx.EngineId, engineId, StringComparison.Ordinal)
            || !string.Equals(ctx.SessionToken, sessionToken, StringComparison.Ordinal))
        {
            return VfsResult<ActiveHandleContext>.Failure(ErrorCode.AccessDenied, "Handle context binding mismatch.");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (now - ctx.CreatedAtUtc > _options.MaxLifetime || now - ctx.LastAccessedAtUtc > _options.IdleTimeout)
        {
            await RemoveAndDisposeHandleAsync(handleId, abortWrite: true, ct);
            return VfsResult<ActiveHandleContext>.Failure(ErrorCode.HandleExpired, "Handle expired.");
        }

        ctx.Touch(now);
        return VfsResult<ActiveHandleContext>.Success(ctx);
    }

    public async Task<VfsResult> RemoveAndDisposeHandleAsync(
        string handleId,
        bool abortWrite,
        CancellationToken ct = default)
    {
        if (!_handles.TryRemove(handleId, out ActiveHandleContext? ctx))
        {
            return VfsResult.Success();
        }

        await DisposeContextAsync(ctx, abortWrite, ct);
        return VfsResult.Success();
    }

    public async Task<int> InvalidateByEngineAsync(string engineId, CancellationToken ct = default)
    {
        int count = 0;
        foreach (KeyValuePair<string, ActiveHandleContext> kvp in _handles)
        {
            if (string.Equals(kvp.Value.EngineId, engineId, StringComparison.Ordinal)
                && _handles.TryRemove(kvp.Key, out ActiveHandleContext? removed))
            {
                await DisposeContextAsync(removed, abortWrite: true, ct);
                count++;
            }
        }

        return count;
    }

    public async Task<int> InvalidateBySessionAsync(string engineId, string sessionToken, CancellationToken ct = default)
    {
        int count = 0;
        foreach (KeyValuePair<string, ActiveHandleContext> kvp in _handles)
        {
            if (string.Equals(kvp.Value.EngineId, engineId, StringComparison.Ordinal)
                && string.Equals(kvp.Value.SessionToken, sessionToken, StringComparison.Ordinal)
                && _handles.TryRemove(kvp.Key, out ActiveHandleContext? removed))
            {
                await DisposeContextAsync(removed, abortWrite: true, ct);
                count++;
            }
        }

        return count;
    }

    public async Task<bool> CancelTransferAsync(string engineId, string sessionToken, string transferId, CancellationToken ct = default)
    {
        bool found = false;
        foreach (KeyValuePair<string, ActiveHandleContext> kvp in _handles)
        {
            if (string.Equals(kvp.Value.EngineId, engineId, StringComparison.Ordinal)
                && string.Equals(kvp.Value.SessionToken, sessionToken, StringComparison.Ordinal)
                && string.Equals(kvp.Value.TransferId, transferId, StringComparison.Ordinal)
                && _handles.TryRemove(kvp.Key, out ActiveHandleContext? removed))
            {
                await removed.CancellationSource.CancelAsync();
                await DisposeContextAsync(removed, abortWrite: true, ct);
                found = true;
            }
        }

        return found;
    }

    public bool TryGetCommittedEntry(string engineId, string sessionToken, string idempotencyKey, out StorageEntryInfo? entry)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            entry = null;
            return false;
        }

        string cacheKey = BuildIdempotencyKey(engineId, sessionToken, idempotencyKey);
        return _commitIdempotencyCache.TryGetValue(cacheKey, out entry);
    }

    public void RecordCommittedEntry(string engineId, string sessionToken, string idempotencyKey, StorageEntryInfo entry)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return;
        }

        string cacheKey = BuildIdempotencyKey(engineId, sessionToken, idempotencyKey);
        _commitIdempotencyCache[cacheKey] = entry;
    }

    public bool IsTempFileActive(Guid mountId, string relativeTempPath)
    {
        foreach (ActiveHandleContext ctx in _handles.Values)
        {
            if (ctx.Kind == HandleKind.Write
                && ctx.MountId == mountId
                && string.Equals(ctx.TempRelativePath, relativeTempPath, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string BuildIdempotencyKey(string engineId, string sessionToken, string idempotencyKey) =>
        string.Concat(engineId, "|", sessionToken, "|", idempotencyKey);

    private static string GenerateHandleId() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private static async Task DisposeContextAsync(ActiveHandleContext ctx, bool abortWrite, CancellationToken ct)
    {
        try
        {
            await ctx.CancellationSource.CancelAsync();
        }
        catch
        {
            // Ignore cancellation errors during teardown
        }

        if (ctx.ReadHandle is not null)
        {
            await ctx.ReadHandle.DisposeAsync();
        }

        if (ctx.WriteHandle is not null)
        {
            if (abortWrite)
            {
                await ctx.StorageProvider.AbortWriteAsync(ctx.WriteHandle, ct);
            }

            await ctx.WriteHandle.DisposeAsync();
        }

        ctx.CancellationSource.Dispose();
    }
}

