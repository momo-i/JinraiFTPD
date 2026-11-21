using System.Collections.Concurrent;
using System.Threading.Channels;
using Google.Protobuf.WellKnownTypes;
using VirtualFTP.Application.Auth;
using VirtualFTP.Contracts.Ipc.V1;

namespace VirtualFTP.Engine.Ipc;

public sealed class EngineEventHub(TimeProvider? timeProvider = null) : ISessionKickNotifier
{
    private readonly ConcurrentDictionary<string, Channel<HostCommandEvent>> _engineChannels = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public ChannelReader<HostCommandEvent> Subscribe(string engineId)
    {
        Channel<HostCommandEvent> channel = _engineChannels.GetOrAdd(
            engineId,
            static _ => Channel.CreateBounded<HostCommandEvent>(new BoundedChannelOptions(256)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false,
            }));

        return channel.Reader;
    }

    public void Unsubscribe(string engineId)
    {
        if (_engineChannels.TryRemove(engineId, out Channel<HostCommandEvent>? channel))
        {
            channel.Writer.TryComplete();
        }
    }

    public async ValueTask PublishConfigUpdatedAsync(
        ulong newConfigGeneration,
        RuntimeLimits limits,
        CancellationToken ct = default)
    {
        var evt = CreateEvent();
        evt.ConfigUpdated = new ConfigGenerationUpdatedCommand
        {
            NewConfigGeneration = newConfigGeneration,
            Limits = limits,
        };

        foreach (Channel<HostCommandEvent> channel in _engineChannels.Values)
        {
            await channel.Writer.WriteAsync(evt, ct);
        }
    }

    public async ValueTask<bool> PublishRevokeSessionAsync(
        string engineId,
        string sessionToken,
        string reason,
        CancellationToken ct = default)
    {
        if (!_engineChannels.TryGetValue(engineId, out Channel<HostCommandEvent>? channel))
        {
            return false;
        }

        var evt = CreateEvent();
        evt.ForceDisconnect = new ForceDisconnectSessionCommand
        {
            SessionToken = sessionToken,
            Reason = reason,
        };

        await channel.Writer.WriteAsync(evt, ct);
        return true;
    }

    public async Task<bool> DisconnectSessionAsync(
        string engineId,
        string sessionToken,
        string reason,
        CancellationToken ct = default) =>
        await PublishRevokeSessionAsync(engineId, sessionToken, reason, ct);

    public async ValueTask<bool> PublishCancelTransferAsync(
        string engineId,
        string transferId,
        string reason,
        CancellationToken ct = default)
    {
        if (!_engineChannels.TryGetValue(engineId, out Channel<HostCommandEvent>? channel))
        {
            return false;
        }

        var evt = CreateEvent();
        evt.CancelTransfer = new CancelTransferCommand
        {
            TransferId = transferId,
            Reason = reason,
        };

        await channel.Writer.WriteAsync(evt, ct);
        return true;
    }

    public async ValueTask<bool> PublishShutdownAsync(
        string engineId,
        bool graceful = true,
        int drainTimeoutSeconds = 1,
        CancellationToken ct = default)
    {
        if (!_engineChannels.TryGetValue(engineId, out Channel<HostCommandEvent>? channel))
        {
            return false;
        }

        var evt = CreateEvent();
        evt.Shutdown = new ShutdownEngineCommand
        {
            Graceful = graceful,
            DrainTimeoutSeconds = (uint)Math.Max(0, drainTimeoutSeconds),
        };

        await channel.Writer.WriteAsync(evt, ct);
        return true;
    }

    private HostCommandEvent CreateEvent() => new()
    {
        EventId = Guid.CreateVersion7().ToString("D"),
        IssuedAt = Timestamp.FromDateTimeOffset(_timeProvider.GetUtcNow()),
    };
}

