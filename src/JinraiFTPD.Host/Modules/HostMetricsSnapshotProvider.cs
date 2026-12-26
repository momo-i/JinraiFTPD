// ============================================================================
// ファイル名 : HostMetricsSnapshotProvider.cs
// 機能概要   : Host 側のテレメトリ・メンテナンス・IP ブロック・TLS 証明書状態を集約するメトリクス供給実装
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Security.Cryptography.X509Certificates;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Host.Modules;

/// <summary>
/// [HostMetricsSnapshotProvider] 循環参照を避けつつ <see cref="IMetricsSnapshotProvider"/> へ軽量スナップショットを供給します。
/// </summary>
public sealed class HostMetricsSnapshotProvider : IMetricsSnapshotProvider
{
    private static readonly TimeSpan CertificateCacheTtl = TimeSpan.FromSeconds(60);

    private readonly ISessionManager _sessionManager;
    private readonly HandleTable _handleTable;
    private readonly IDashboardTelemetryService _telemetry;
    private readonly ManagementHostRuntimeInfo _runtimeInfo;
    private readonly IMaintenanceCoordinator? _maintenanceCoordinator;
    private readonly IIpBlockService? _ipBlockService;
    private readonly INotificationService? _notificationService;
    private readonly ManagementCertificateHolder? _managementCertificateHolder;
    private readonly TlsCertificateRuntimeService? _tlsCertificateRuntimeService;
    private readonly TimeProvider _timeProvider;

    private readonly object _certCacheLock = new();
    private DateTimeOffset _ftpsCacheExpiresAtUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _ftpsLastWriteUtc = DateTimeOffset.MinValue;
    private DateTimeOffset? _ftpsNotAfterUtc;
    private DateTimeOffset _mgmtCacheExpiresAtUtc = DateTimeOffset.MinValue;
    private DateTimeOffset? _mgmtNotAfterUtc;

    /// <summary>
    /// [HostMetricsSnapshotProvider] ホスト側データ源サービスを受け取り初期化します。
    /// </summary>
    public HostMetricsSnapshotProvider(
        ISessionManager sessionManager,
        HandleTable handleTable,
        IDashboardTelemetryService telemetry,
        ManagementHostRuntimeInfo runtimeInfo,
        IMaintenanceCoordinator? maintenanceCoordinator = null,
        IIpBlockService? ipBlockService = null,
        INotificationService? notificationService = null,
        ManagementCertificateHolder? managementCertificateHolder = null,
        TlsCertificateRuntimeService? tlsCertificateRuntimeService = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(sessionManager);
        ArgumentNullException.ThrowIfNull(handleTable);
        ArgumentNullException.ThrowIfNull(telemetry);
        ArgumentNullException.ThrowIfNull(runtimeInfo);

        _sessionManager = sessionManager;
        _handleTable = handleTable;
        _telemetry = telemetry;
        _runtimeInfo = runtimeInfo;
        _maintenanceCoordinator = maintenanceCoordinator;
        _ipBlockService = ipBlockService;
        _notificationService = notificationService;
        _managementCertificateHolder = managementCertificateHolder;
        _tlsCertificateRuntimeService = tlsCertificateRuntimeService;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public HostMetricsSnapshot CaptureSnapshot()
    {
        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        EngineTelemetrySnapshot eng = _telemetry.GetEngineSnapshot();

        int activeSessions = Math.Max(_sessionManager.GetActiveSessions().Count, eng.ActiveConnections);
        int activeTransfers = Math.Max(_handleTable.ActiveHandleCount, eng.ActiveTransfers);
        bool maintenanceMode = _maintenanceCoordinator?.IsMaintenanceMode ?? false;
        double uptimeSeconds = Math.Max(0.0, (nowUtc - _runtimeInfo.ServerStartedAtUtc).TotalSeconds);
        double rateInBps = Math.Max(0.0, eng.InSpeedKbps * 1024.0);
        double rateOutBps = Math.Max(0.0, eng.OutSpeedKbps * 1024.0);
        int blockedIps = _ipBlockService?.GetActiveBlockCount() ?? 0;

        double? ftpsExpirySeconds = TryGetFtpsExpirySeconds(nowUtc);
        double? mgmtExpirySeconds = TryGetManagementExpirySeconds(nowUtc);

        string configuredName = _notificationService?.GetConfiguration().ServerName?.Trim() ?? string.Empty;
        string serverName = configuredName.Length > 0 ? configuredName : Environment.MachineName;

        return new HostMetricsSnapshot(
            EngineConnected: eng.IsEngineConnected,
            MaintenanceMode: maintenanceMode,
            UptimeSeconds: uptimeSeconds,
            ActiveSessions: activeSessions,
            ActiveTransfers: activeTransfers,
            TransferBytesInTotal: Math.Max(0L, eng.BytesReceivedTotal),
            TransferBytesOutTotal: Math.Max(0L, eng.BytesSentTotal),
            TransferRateInBytesPerSecond: rateInBps,
            TransferRateOutBytesPerSecond: rateOutBps,
            BlockedIpsCount: Math.Max(0, blockedIps),
            FtpsCertificateExpirySeconds: ftpsExpirySeconds,
            ManagementCertificateExpirySeconds: mgmtExpirySeconds,
            ServerName: serverName);
    }

    /// <summary>
    /// [TryGetFtpsExpirySeconds] FTPS 証明書ファイルの有効期限残り秒数を 60 秒キャッシュ付きで安全に取得します。
    /// </summary>
    private double? TryGetFtpsExpirySeconds(DateTimeOffset nowUtc)
    {
        try
        {
            string certPath = Path.Combine(_runtimeInfo.DataDirectory, "ftps-cert.der");
            DateTimeOffset? notAfter;
            lock (_certCacheLock)
            {
                if (nowUtc < _ftpsCacheExpiresAtUtc)
                {
                    notAfter = _ftpsNotAfterUtc;
                }
                else
                {
                    if (!File.Exists(certPath))
                    {
                        _ftpsNotAfterUtc = null;
                        _ftpsLastWriteUtc = DateTimeOffset.MinValue;
                        _ftpsCacheExpiresAtUtc = nowUtc.Add(CertificateCacheTtl);
                        return null;
                    }

                    DateTimeOffset lastWriteUtc = new(File.GetLastWriteTimeUtc(certPath), TimeSpan.Zero);
                    if (_ftpsNotAfterUtc is null || lastWriteUtc != _ftpsLastWriteUtc)
                    {
                        using X509Certificate2 cert = X509CertificateLoader.LoadCertificateFromFile(certPath);
                        _ftpsNotAfterUtc = cert.NotAfter.ToUniversalTime();
                        _ftpsLastWriteUtc = lastWriteUtc;
                    }

                    _ftpsCacheExpiresAtUtc = nowUtc.Add(CertificateCacheTtl);
                    notAfter = _ftpsNotAfterUtc;
                }
            }

            return notAfter.HasValue ? (notAfter.Value - nowUtc).TotalSeconds : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// [TryGetManagementExpirySeconds] 管理画面 HTTPS 証明書の有効期限残り秒数を安全に取得します。
    /// </summary>
    private double? TryGetManagementExpirySeconds(DateTimeOffset nowUtc)
    {
        try
        {
            X509Certificate2? liveCert = _managementCertificateHolder?.GetCertificate();
            if (liveCert is not null)
            {
                DateTimeOffset liveNotAfter = liveCert.NotAfter.ToUniversalTime();
                return (liveNotAfter - nowUtc).TotalSeconds;
            }

            if (_tlsCertificateRuntimeService is null)
            {
                return null;
            }

            DateTimeOffset? notAfter;
            lock (_certCacheLock)
            {
                if (nowUtc < _mgmtCacheExpiresAtUtc)
                {
                    notAfter = _mgmtNotAfterUtc;
                }
                else
                {
                    ActiveCertificateCardDto? fallback = _tlsCertificateRuntimeService.GetFallbackRuntimeCertificateInfo("ManagementHttps", nowUtc);
                    _mgmtNotAfterUtc = fallback?.NotAfterUtc;
                    _mgmtCacheExpiresAtUtc = nowUtc.Add(CertificateCacheTtl);
                    notAfter = _mgmtNotAfterUtc;
                }
            }

            return notAfter.HasValue ? (notAfter.Value - nowUtc).TotalSeconds : null;
        }
        catch
        {
            return null;
        }
    }
}
