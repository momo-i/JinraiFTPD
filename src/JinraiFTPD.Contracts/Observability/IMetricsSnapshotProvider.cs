// ============================================================================
// ファイル名 : IMetricsSnapshotProvider.cs
// 機能概要   : 監視メトリクス連携モジュール向けの軽量ホスト状態スナップショット契約
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

namespace JinraiFTPD.Contracts.Observability;

/// <summary>
/// [HostMetricsSnapshot] Prometheus / Zabbix 公開用の低カーディナリティなホスト稼働・通信・証明書スナップショットです。
/// </summary>
/// <param name="EngineConnected">Rust FTP/FTPS エンジンが接続中の場合は <see langword="true"/>。</param>
/// <param name="MaintenanceMode">メンテナンスモードが有効な場合は <see langword="true"/>。</param>
/// <param name="UptimeSeconds">ホスト起動からの経過秒数。</param>
/// <param name="ActiveSessions">現在のアクティブ FTP セッション数。</param>
/// <param name="ActiveTransfers">現在の進行中ファイル転送数。</param>
/// <param name="TransferBytesInTotal">累計受信バイト数。</param>
/// <param name="TransferBytesOutTotal">累計送信バイト数。</param>
/// <param name="TransferRateInBytesPerSecond">現在の受信速度（バイト/秒）。</param>
/// <param name="TransferRateOutBytesPerSecond">現在の送信速度（バイト/秒）。</param>
/// <param name="BlockedIpsCount">現在ブロック中の IP 件数。</param>
/// <param name="FtpsCertificateExpirySeconds">FTPS TLS 証明書の残り有効秒数（未取得時は <see langword="null"/>）。</param>
/// <param name="ManagementCertificateExpirySeconds">管理画面 HTTPS TLS 証明書の残り有効秒数（未取得時は <see langword="null"/>）。</param>
/// <param name="ServerName">監視対象サーバー識別名。</param>
public sealed record HostMetricsSnapshot(
    bool EngineConnected,
    bool MaintenanceMode,
    double UptimeSeconds,
    int ActiveSessions,
    int ActiveTransfers,
    long TransferBytesInTotal,
    long TransferBytesOutTotal,
    double TransferRateInBytesPerSecond,
    double TransferRateOutBytesPerSecond,
    int BlockedIpsCount,
    double? FtpsCertificateExpirySeconds,
    double? ManagementCertificateExpirySeconds,
    string ServerName);

/// <summary>
/// [IMetricsSnapshotProvider] ホスト側の稼働・トラフィック・証明書情報を拡張モジュールへ循環参照なしで供給する契約です。
/// </summary>
public interface IMetricsSnapshotProvider
{
    /// <summary>
    /// [CaptureSnapshot] 現在のホスト稼働・通信・証明書状態スナップショットをノンブロッキングに取得します。
    /// </summary>
    /// <returns><see cref="HostMetricsSnapshot"/>。</returns>
    HostMetricsSnapshot CaptureSnapshot();
}

