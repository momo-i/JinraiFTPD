using VirtualFTP.Application.Settings;
using VirtualFTP.Contracts.Ipc.V1;

namespace VirtualFTP.Engine.Ipc;

public sealed class EngineRuntimeSettingsStore(EngineEventHub eventHub) : IServerSettingsRuntimeNotifier
{
    private ServerSettingsRuntimeSnapshot _current = ServerSettingsRuntimeSnapshot.CreateDefault();

    public void Initialize(ServerSettingsRuntimeSnapshot snapshot) =>
        Volatile.Write(ref _current, snapshot);

    public ServerSettingsRuntimeSnapshot? GetCurrentSnapshot() =>
        Volatile.Read(ref _current);

    public ulong ActiveGeneration => (ulong)Math.Max(1, Volatile.Read(ref _current).Generation);

    public RuntimeLimits BuildRuntimeLimits(EngineIpcOptions options) =>
        ToRuntimeLimits(Volatile.Read(ref _current), options);

    public async Task NotifySettingsUpdatedAsync(ServerSettingsRuntimeSnapshot snapshot, CancellationToken ct = default)
    {
        Volatile.Write(ref _current, snapshot);
        RuntimeLimits limits = ToRuntimeLimits(snapshot, new EngineIpcOptions());
        await eventHub.PublishConfigUpdatedAsync((ulong)Math.Max(1, snapshot.Generation), limits, ct);
    }

    public static RuntimeLimits ToRuntimeLimits(ServerSettingsRuntimeSnapshot snapshot, EngineIpcOptions options)
    {
        int maxBwKbps = Math.Max(snapshot.GlobalDownloadSpeedLimitKbps, snapshot.GlobalUploadSpeedLimitKbps);
        ulong globalBps = maxBwKbps > 0 ? (ulong)maxBwKbps * 1024UL : options.GlobalBandwidthLimitBps;

        var limits = new RuntimeLimits
        {
            ChunkSizeBytes = options.DefaultChunkSizeBytes,
            MaxConnections = (uint)Math.Clamp(snapshot.MaxNormalUsers, 1, 100_000),
            MaxConnectionsPerIp = (uint)Math.Max(0, snapshot.MaxConnectionsPerIp),
            UnaryRpcTimeoutMs = options.UnaryRpcTimeoutMs,
            HandleIdleTimeoutSeconds = options.HandleIdleTimeoutSeconds,
            MaxHandleLifetimeSeconds = options.MaxHandleLifetimeSeconds,
            GlobalBandwidthLimitBps = globalBps,
            ServerName = string.IsNullOrWhiteSpace(snapshot.ServerName) ? "VirtualFTP Server" : snapshot.ServerName,
            BindAddress = string.IsNullOrWhiteSpace(snapshot.BindAddress) ? "0.0.0.0" : snapshot.BindAddress,
            TlsVersionPolicy = string.IsNullOrWhiteSpace(snapshot.TlsVersionPolicy) ? "Tls12And13" : snapshot.TlsVersionPolicy,
            ExplicitFtpsEnabled = snapshot.ExplicitFtpsEnabled,
            ExplicitFtpsPort = (uint)Math.Clamp(snapshot.ExplicitFtpsPort, 1, 65_535),
            ImplicitFtpsEnabled = snapshot.ImplicitFtpsEnabled,
            ImplicitFtpsPort = (uint)Math.Clamp(snapshot.ImplicitFtpsPort, 1, 65_535),
            PlainFtpEnabled = snapshot.PlainFtpEnabled,
            PlainFtpPort = (uint)Math.Clamp(snapshot.PlainFtpPort, 1, 65_535),
            PasvExternalIp = snapshot.PasvExternalIp ?? string.Empty,
            AutoDetectExternalIp = snapshot.AutoDetectExternalIp,
            IpCheckMode = string.IsNullOrWhiteSpace(snapshot.IpCheckMode) ? "Strict" : snapshot.IpCheckMode,
            MaxNormalUsers = (uint)Math.Clamp(snapshot.MaxNormalUsers, 1, 100_000),
            PasvPortMin = (uint)Math.Clamp(snapshot.PasvPortMin, 1024, 65_535),
            PasvPortMax = (uint)Math.Clamp(snapshot.PasvPortMax, 1024, 65_535),
            IdleTimeoutSeconds = (uint)Math.Clamp(snapshot.IdleTimeoutSeconds, 10, 86_400),
            ShowHiddenFiles = snapshot.ShowHiddenFiles,
            CheckDataConnectionIp = snapshot.CheckDataConnectionIp,
            EnableReverseDnsLookup = snapshot.EnableReverseDnsLookup,
            DisableNoopCommand = snapshot.DisableNoopCommand,
            EnableUploadCrc32Check = snapshot.EnableUploadCrc32Check,
            ShowUnauthorizedFiles = snapshot.ShowUnauthorizedFiles,
            GlobalDownloadSpeedLimitKbps = (uint)Math.Max(0, snapshot.GlobalDownloadSpeedLimitKbps),
            GlobalUploadSpeedLimitKbps = (uint)Math.Max(0, snapshot.GlobalUploadSpeedLimitKbps),
            InputPacketQuotaEnabled = snapshot.InputPacketQuotaEnabled,
            InputPacketQuotaMb = (ulong)Math.Max(0, snapshot.InputPacketQuotaMb),
            InputPacketWindowMinutes = (uint)Math.Max(1, snapshot.InputPacketWindowMinutes),
            OutputPacketQuotaEnabled = snapshot.OutputPacketQuotaEnabled,
            OutputPacketQuotaMb = (ulong)Math.Max(0, snapshot.OutputPacketQuotaMb),
            OutputPacketWindowMinutes = (uint)Math.Max(1, snapshot.OutputPacketWindowMinutes),
            AutoMultiIpDataConnection = snapshot.AutoMultiIpDataConnection,
            EnableFileLogging = snapshot.EnableFileLogging,
            LogDirectory = string.IsNullOrWhiteSpace(snapshot.LogDirectory) ? "logs" : snapshot.LogDirectory,
            FileLogLevel = string.IsNullOrWhiteSpace(snapshot.FileLogLevel) ? "INFO" : snapshot.FileLogLevel,
            MaxLogFileSizeMb = (uint)Math.Clamp(snapshot.MaxLogFileSizeMb, 1, 10_240),
        };

        limits.AdditionalServerIps.AddRange(snapshot.AdditionalServerIps);
        limits.ExcludedIps.AddRange(snapshot.ExcludedIps);
        return limits;
    }
}

