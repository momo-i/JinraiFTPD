// ============================================================================
// ファイル名 : EngineRuntimeSettingsStore.cs
// 機能概要   : エンジンのランタイム設定スナップショット保持および更新通知を行うストア。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-27
// ============================================================================

using JinraiFTPD.Application.Settings;
using JinraiFTPD.Contracts.Ipc.V1;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Maintenance;

namespace JinraiFTPD.Engine.Ipc;

/// <summary>
/// ホスト内の最新ランタイム設定を保持し、変更時に接続中エンジンへ設定更新を通知するストアです。
/// </summary>
/// <param name="eventHub">設定変更通知の配信先となるイベントハブ。</param>
/// <param name="sshHostKeyProvider">アクティブ SSH ホスト鍵のランタイム供給プロバイダ（任意）。</param>
/// <remarks>
/// 注意点：スナップショットの読み書きは Volatile 操作によりスレッドセーフに行われます。
/// </remarks>
public sealed class EngineRuntimeSettingsStore(
    EngineEventHub eventHub,
    ISshHostKeyRuntimeProvider? sshHostKeyProvider = null) : IServerSettingsRuntimeNotifier, IMaintenanceStateNotifier
{
    private ServerSettingsRuntimeSnapshot _current = ServerSettingsRuntimeSnapshot.CreateDefault();
    private volatile bool _maintenanceMode;
    private string? _maintenanceReason;

    /// <summary>
    /// [Initialize] 初期設定スナップショットを設定ストアへ登録します。
    /// </summary>
    /// <param name="snapshot">初期化するサーバー設定ランタイムスナップショット。</param>
    /// <remarks>
    /// 注意点：イベントハブへの通知は行わず、ローカルの現在値のみを更新します。
    /// </remarks>
    public void Initialize(ServerSettingsRuntimeSnapshot snapshot) =>
        Volatile.Write(ref _current, snapshot);

    /// <summary>
    /// [GetCurrentSnapshot] 現在保持しているランタイム設定スナップショットを取得します。
    /// </summary>
    /// <returns>現在の ServerSettingsRuntimeSnapshot。未設定の場合は null。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public ServerSettingsRuntimeSnapshot? GetCurrentSnapshot() =>
        Volatile.Read(ref _current);

    /// <summary>
    /// 現在の設定世代番号を取得します（最小値 1）。
    /// </summary>
    public ulong ActiveGeneration => (ulong)Math.Max(1, Volatile.Read(ref _current).Generation);

    /// <summary>
    /// [BuildRuntimeLimits] 現在の設定スナップショットと IPC オプションから RuntimeLimits を構築します。
    /// </summary>
    /// <param name="options">デフォルトの IPC オプション値。</param>
    /// <returns>gRPC 契約用の RuntimeLimits メッセージ。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public RuntimeLimits BuildRuntimeLimits(EngineIpcOptions options)
    {
        RuntimeLimits limits = ToRuntimeLimits(Volatile.Read(ref _current), options);
        ApplyRuntimeExtras(limits);
        return limits;
    }

    /// <summary>
    /// [NotifyMaintenanceModeChangedAsync] メンテナンスモード変更時に接続中の全エンジンへ RuntimeLimits を即時再配信します。
    /// </summary>
    /// <param name="enabled">メンテナンスモード有効フラグ。</param>
    /// <param name="reason">メンテナンス理由。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期通知タスク。</returns>
    public async Task NotifyMaintenanceModeChangedAsync(bool enabled, string? reason, CancellationToken ct = default)
    {
        _maintenanceMode = enabled;
        Volatile.Write(ref _maintenanceReason, enabled && !string.IsNullOrWhiteSpace(reason) ? reason.Trim() : null);
        RuntimeLimits limits = ToRuntimeLimits(Volatile.Read(ref _current), new EngineIpcOptions());
        ApplyRuntimeExtras(limits);
        await eventHub.PublishConfigUpdatedAsync(ActiveGeneration, limits, ct);
    }

    /// <summary>
    /// [NotifySettingsUpdatedAsync] 設定スナップショットを更新し、接続中のすべてのエンジンへ設定更新イベントを配信します。
    /// </summary>
    /// <param name="snapshot">更新後のサーバー設定ランタイムスナップショット。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>通知送信の完了を表す Task。</returns>
    /// <remarks>
    /// 注意点：現在値を即時上書きした上で非同期配信を行います。
    /// </remarks>
    public async Task NotifySettingsUpdatedAsync(ServerSettingsRuntimeSnapshot snapshot, CancellationToken ct = default)
    {
        Volatile.Write(ref _current, snapshot);
        RuntimeLimits limits = ToRuntimeLimits(snapshot, new EngineIpcOptions());
        ApplyRuntimeExtras(limits);
        await eventHub.PublishConfigUpdatedAsync((ulong)Math.Max(1, snapshot.Generation), limits, ct);
    }

    /// <summary>
    /// [NotifySshHostKeysUpdatedAsync] SSH ホスト鍵の更新後に最新のホスト鍵一覧を含む RuntimeLimits をエンジンへ再配信します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期通知タスク。</returns>
    public async Task NotifySshHostKeysUpdatedAsync(CancellationToken ct = default)
    {
        ServerSettingsRuntimeSnapshot snapshot = Volatile.Read(ref _current);
        RuntimeLimits limits = ToRuntimeLimits(snapshot, new EngineIpcOptions());
        ApplyRuntimeExtras(limits);
        await eventHub.PublishConfigUpdatedAsync(ActiveGeneration, limits, ct);
    }

    /// <summary>
    /// [ApplyRuntimeExtras] メンテナンスフラグおよびアクティブ SSH ホスト鍵一覧を RuntimeLimits へ反映します。
    /// </summary>
    private void ApplyRuntimeExtras(RuntimeLimits limits)
    {
        limits.MaintenanceMode = _maintenanceMode;
        limits.MaintenanceReason = Volatile.Read(ref _maintenanceReason) ?? string.Empty;
        if (sshHostKeyProvider is not null)
        {
            foreach (SshHostKeyRuntimeEntry key in sshHostKeyProvider.GetActiveHostKeys())
            {
                limits.SshHostKeys.Add(new SshHostKeyData
                {
                    Algorithm = key.Algorithm,
                    PrivateKeyPem = key.PrivateKeyPem,
                    FingerprintSha256 = key.FingerprintSha256,
                });
            }
        }
    }

    /// <summary>
    /// [ToRuntimeLimits] 指定されたスナップショットと IPC オプションを gRPC 用の RuntimeLimits へ変換します。
    /// </summary>
    /// <param name="snapshot">変換元のサーバー設定ランタイムスナップショット。</param>
    /// <param name="options">チャンクサイズやタイムアウト等の基準 IPC オプション。</param>
    /// <returns>境界値クランプおよびデフォルト補完済みの RuntimeLimits。</returns>
    /// <remarks>
    /// 注意点：ポート番号やタイムアウト値など範囲制限のある項目は自動的にクランプされます。
    /// </remarks>
    public static RuntimeLimits ToRuntimeLimits(ServerSettingsRuntimeSnapshot snapshot, EngineIpcOptions options)
    {
        int maxBwKbps = Math.Max(snapshot.GlobalDownloadSpeedLimitKbps, snapshot.GlobalUploadSpeedLimitKbps);
        ulong globalBps = maxBwKbps > 0 ? (ulong)maxBwKbps * 1024UL : options.GlobalBandwidthLimitBps;
        ServerBindConfiguration bindCfg = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(
            snapshot.BindIpFamily,
            snapshot.Ipv4BindMode,
            snapshot.Ipv4CustomAddress,
            snapshot.Ipv6BindMode,
            snapshot.Ipv6CustomAddress,
            snapshot.BindAddress);
        IReadOnlyList<System.Net.IPAddress> resolvedIps = ServerBindSettingsHelper.ResolveBindIpAddresses(bindCfg);

        var limits = new RuntimeLimits
        {
            ChunkSizeBytes = options.DefaultChunkSizeBytes,
            MaxConnections = (uint)Math.Clamp(snapshot.MaxNormalUsers, 1, 100_000),
            MaxConnectionsPerIp = (uint)Math.Max(0, snapshot.MaxConnectionsPerIp),
            UnaryRpcTimeoutMs = options.UnaryRpcTimeoutMs,
            HandleIdleTimeoutSeconds = options.HandleIdleTimeoutSeconds,
            MaxHandleLifetimeSeconds = options.MaxHandleLifetimeSeconds,
            GlobalBandwidthLimitBps = globalBps,
            ServerName = string.IsNullOrWhiteSpace(snapshot.ServerName) ? "JinraiFTPD" : snapshot.ServerName,
            BindAddress = bindCfg.LegacyBindAddress,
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
            BindIpFamily = bindCfg.BindIpFamily,
            Ipv4BindMode = bindCfg.Ipv4BindMode,
            Ipv4CustomAddress = bindCfg.Ipv4CustomAddress ?? string.Empty,
            Ipv6BindMode = bindCfg.Ipv6BindMode,
            Ipv6CustomAddress = bindCfg.Ipv6CustomAddress ?? string.Empty,
            SftpEnabled = snapshot.SftpEnabled,
            SftpPort = (uint)Math.Clamp(snapshot.SftpPort, 1, 65_535),
            SftpAllowPasswordAuth = snapshot.SftpAllowPasswordAuth,
            SftpAllowPublicKeyAuth = snapshot.SftpAllowPublicKeyAuth,
            SftpRequirePublicKey = snapshot.SftpRequirePublicKey,
            SftpBanner = snapshot.SftpBanner ?? string.Empty,
            PreferPostQuantumKeyExchange = snapshot.PreferPostQuantumKeyExchange,
        };

        limits.AdditionalServerIps.AddRange(snapshot.AdditionalServerIps);
        limits.ExcludedIps.AddRange(snapshot.ExcludedIps);
        limits.ResolvedBindIps.AddRange(resolvedIps.Select(ServerBindSettingsHelper.StripIpv6ScopeId));
        return limits;
    }
}

