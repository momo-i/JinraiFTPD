// ============================================================================
// ファイル名 : MetricsCollector.cs
// 機能概要   : スレッドセーフな FTP/セキュリティ累積カウンタとホストスナップショット統合コレクタ
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Diagnostics;
using JinraiFTPD.Contracts.Observability;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [MetricsPointSnapshot] Prometheus / Zabbix 出力直前の統合メトリクススナップショットです。
/// </summary>
public sealed record MetricsPointSnapshot(
    bool EngineConnected,
    bool MaintenanceMode,
    double UptimeSeconds,
    long ProcessWorkingSetBytes,
    long GcHeapBytes,
    int ActiveSessions,
    int ActiveTransfers,
    long TransferBytesInTotal,
    long TransferBytesOutTotal,
    double TransferRateInBytesPerSecond,
    double TransferRateOutBytesPerSecond,
    long LoginsSuccessTotal,
    long LoginsFailureTotal,
    long UploadsTotal,
    long DownloadsTotal,
    long DeletesTotal,
    long SecurityMalwareTotal,
    long SecurityBruteForceTotal,
    long SecurityOtherTotal,
    int BlockedIpsCount,
    double? FtpsCertificateExpirySeconds,
    double? ManagementCertificateExpirySeconds,
    string ServerName);

/// <summary>
/// [MetricsCollector] <see cref="Interlocked"/> ベースで認証・ファイル操作・セキュリティイベントのカウンタを保持し、ホストスナップショットと統合します。
/// </summary>
public sealed class MetricsCollector
{
    private long _loginsSuccess;
    private long _loginsFailure;
    private long _uploadsTotal;
    private long _downloadsTotal;
    private long _deletesTotal;
    private long _securityMalwareTotal;
    private long _securityBruteForceTotal;
    private long _securityOtherTotal;

    /// <summary>[IncrementLoginSuccess] FTP ログイン成功カウンタを 1 加算します。</summary>
    public void IncrementLoginSuccess() => Interlocked.Increment(ref _loginsSuccess);

    /// <summary>[IncrementLoginFailure] FTP ログイン失敗カウンタを 1 加算します。</summary>
    public void IncrementLoginFailure() => Interlocked.Increment(ref _loginsFailure);

    /// <summary>[IncrementUploads] FTP アップロード成功カウンタを 1 加算します。</summary>
    public void IncrementUploads() => Interlocked.Increment(ref _uploadsTotal);

    /// <summary>[IncrementDownloads] FTP ダウンロード成功カウンタを 1 加算します。</summary>
    public void IncrementDownloads() => Interlocked.Increment(ref _downloadsTotal);

    /// <summary>[IncrementDeletes] FTP 削除成功カウンタを 1 加算します。</summary>
    public void IncrementDeletes() => Interlocked.Increment(ref _deletesTotal);

    /// <summary>[IncrementSecurityMalware] マルウェア検知セキュリティイベントを 1 加算します。</summary>
    public void IncrementSecurityMalware() => Interlocked.Increment(ref _securityMalwareTotal);

    /// <summary>[IncrementSecurityBruteForce] ブルートフォース系セキュリティイベントを 1 加算します。</summary>
    public void IncrementSecurityBruteForce() => Interlocked.Increment(ref _securityBruteForceTotal);

    /// <summary>[IncrementSecurityOther] その他セキュリティイベントを 1 加算します。</summary>
    public void IncrementSecurityOther() => Interlocked.Increment(ref _securityOtherTotal);

    /// <summary>
    /// [Collect] ホスト側スナップショットと内部カウンタ・プロセスメモリ指標を統合して返します。
    /// </summary>
    /// <param name="snapshotProvider">ホスト状態スナップショット供給元（任意）。</param>
    /// <returns><see cref="MetricsPointSnapshot"/>。</returns>
    public MetricsPointSnapshot Collect(IMetricsSnapshotProvider? snapshotProvider)
    {
        HostMetricsSnapshot host;
        try
        {
            host = snapshotProvider?.CaptureSnapshot() ?? new HostMetricsSnapshot(
                EngineConnected: false,
                MaintenanceMode: false,
                UptimeSeconds: 0.0,
                ActiveSessions: 0,
                ActiveTransfers: 0,
                TransferBytesInTotal: 0L,
                TransferBytesOutTotal: 0L,
                TransferRateInBytesPerSecond: 0.0,
                TransferRateOutBytesPerSecond: 0.0,
                BlockedIpsCount: 0,
                FtpsCertificateExpirySeconds: null,
                ManagementCertificateExpirySeconds: null,
                ServerName: Environment.MachineName);
        }
        catch
        {
            host = new HostMetricsSnapshot(
                EngineConnected: false,
                MaintenanceMode: false,
                UptimeSeconds: 0.0,
                ActiveSessions: 0,
                ActiveTransfers: 0,
                TransferBytesInTotal: 0L,
                TransferBytesOutTotal: 0L,
                TransferRateInBytesPerSecond: 0.0,
                TransferRateOutBytesPerSecond: 0.0,
                BlockedIpsCount: 0,
                FtpsCertificateExpirySeconds: null,
                ManagementCertificateExpirySeconds: null,
                ServerName: Environment.MachineName);
        }

        long workingSet = 0L;
        try
        {
            using Process proc = Process.GetCurrentProcess();
            workingSet = Math.Max(0L, proc.WorkingSet64);
        }
        catch
        {
            workingSet = 0L;
        }

        long gcHeap = Math.Max(0L, GC.GetTotalMemory(forceFullCollection: false));

        return new MetricsPointSnapshot(
            EngineConnected: host.EngineConnected,
            MaintenanceMode: host.MaintenanceMode,
            UptimeSeconds: Math.Max(0.0, host.UptimeSeconds),
            ProcessWorkingSetBytes: workingSet,
            GcHeapBytes: gcHeap,
            ActiveSessions: Math.Max(0, host.ActiveSessions),
            ActiveTransfers: Math.Max(0, host.ActiveTransfers),
            TransferBytesInTotal: Math.Max(0L, host.TransferBytesInTotal),
            TransferBytesOutTotal: Math.Max(0L, host.TransferBytesOutTotal),
            TransferRateInBytesPerSecond: Math.Max(0.0, host.TransferRateInBytesPerSecond),
            TransferRateOutBytesPerSecond: Math.Max(0.0, host.TransferRateOutBytesPerSecond),
            LoginsSuccessTotal: Interlocked.Read(ref _loginsSuccess),
            LoginsFailureTotal: Interlocked.Read(ref _loginsFailure),
            UploadsTotal: Interlocked.Read(ref _uploadsTotal),
            DownloadsTotal: Interlocked.Read(ref _downloadsTotal),
            DeletesTotal: Interlocked.Read(ref _deletesTotal),
            SecurityMalwareTotal: Interlocked.Read(ref _securityMalwareTotal),
            SecurityBruteForceTotal: Interlocked.Read(ref _securityBruteForceTotal),
            SecurityOtherTotal: Interlocked.Read(ref _securityOtherTotal),
            BlockedIpsCount: Math.Max(0, host.BlockedIpsCount),
            FtpsCertificateExpirySeconds: host.FtpsCertificateExpirySeconds,
            ManagementCertificateExpirySeconds: host.ManagementCertificateExpirySeconds,
            ServerName: host.ServerName);
    }
}

