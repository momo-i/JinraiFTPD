//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : FTP/FTPSサーバーの公開型定義・リスナー起動・接続受付およびサブモジュール統合を担うモジュール
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-30
//! ============================================================================

mod auth;
mod data_channel;
mod file_ops;
pub(crate) mod listing;
mod session;
#[cfg(test)]
mod tests;
mod transfer;

pub use session::ControlStream;

use rustls::ServerConfig;
use std::collections::HashMap;
use std::net::{IpAddr, SocketAddr};
use std::sync::atomic::{AtomicU64, AtomicUsize, Ordering};
use std::sync::{Arc, Mutex};
use std::time::Duration;
use thiserror::Error;
use tokio::io::AsyncWriteExt;
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::{mpsc, watch};
use tokio_util::sync::CancellationToken;
use tracing::{info, warn};

use crate::connection::bind_tcp_listener_v6only;
use crate::ipc::proto::v1::{EngineEvent, EngineHeartbeatEvent, EngineLogEvent, RuntimeLimits};
use crate::ipc::{IpcClient, IpcEndpoint};
use crate::metrics::EngineMetrics;
use crate::session::{SessionRegistry, SessionSecurityPolicy};
use crate::tls::SharedTlsConfigSet;

/// FTPサーバー起動および実行時に発生するエラー種別を表します。
#[derive(Debug, Error)]
pub enum ServerError {
    #[error("engine shutdown requested")]
    Shutdown,
    #[error("IPC initialization failed: {0}")]
    IpcInit(String),
    #[error("listener bind failed: {0}")]
    Bind(String),
}

/// FTPエンジンサーバーの起動設定を保持する構造体です。
#[derive(Debug, Clone)]
pub struct EngineConfig {
    pub engine_id: String,
    pub engine_version: String,
    pub ipc_endpoint: IpcEndpoint,
    pub control_bind_addr: SocketAddr,
    pub control_bind_addrs: Vec<SocketAddr>,
    pub implicit_tls_bind_addr: Option<SocketAddr>,
    pub implicit_tls_bind_addrs: Vec<SocketAddr>,
    pub pasv_port_start: u16,
    pub pasv_port_end: u16,
    pub security_policy: SessionSecurityPolicy,
}

impl Default for EngineConfig {
    /// [default] 既定値で初期化された EngineConfig を生成します。
    ///
    /// # 戻り値
    /// 既定のバインドアドレス・PASVポート範囲・セキュリティポリシーを持つ `EngineConfig`
    ///
    /// # 注意点
    /// 特になし。
    fn default() -> Self {
        let default_v4 = SocketAddr::from(([0, 0, 0, 0], 2121));
        let default_v6 = SocketAddr::from(([0u16; 8], 2121));
        Self {
            engine_id: String::from("engine-01"),
            engine_version: String::from(env!("CARGO_PKG_VERSION")),
            ipc_endpoint: IpcEndpoint::default(),
            control_bind_addr: default_v4,
            control_bind_addrs: vec![default_v4, default_v6],
            implicit_tls_bind_addr: None,
            implicit_tls_bind_addrs: Vec::new(),
            pasv_port_start: 50000,
            pasv_port_end: 50100,
            security_policy: SessionSecurityPolicy::default(),
        }
    }
}

/// サーバー全体のグレースフルシャットダウン状態を管理するライフサイクル管理構造体です。
pub struct ServerLifecycle {
    shutdown_token: CancellationToken,
}

impl ServerLifecycle {
    /// [new] 新しい ServerLifecycle インスタンスを生成します。
    ///
    /// # 戻り値
    /// 新規の `CancellationToken` を備えた `ServerLifecycle`
    ///
    /// # 注意点
    /// 特になし。
    pub fn new() -> Self {
        Self {
            shutdown_token: CancellationToken::new(),
        }
    }

    /// [shutdown_token] シャットダウン通知用のキャンセルトークンの複製を返します。
    ///
    /// # 戻り値
    /// 複製された `CancellationToken`
    ///
    /// # 注意点
    /// 特になし。
    pub fn shutdown_token(&self) -> CancellationToken {
        self.shutdown_token.clone()
    }
}

impl Default for ServerLifecycle {
    /// [default] 既定の ServerLifecycle インスタンスを生成します。
    ///
    /// # 戻り値
    /// `ServerLifecycle::new()` で初期化されたインスタンス
    ///
    /// # 注意点
    /// 特になし。
    fn default() -> Self {
        Self::new()
    }
}

/// FTP/FTPS 制御接続の受付とセッション・メトリクス・IPC連携を統括するサーバー本体です。
pub struct FtpServer {
    config: EngineConfig,
    shared_tls_configs: Option<SharedTlsConfigSet>,
    lifecycle: ServerLifecycle,
    registry: SessionRegistry,
    metrics: Arc<EngineMetrics>,
}

impl FtpServer {
    /// [new] 指定された設定と単一 TLS 構成で新しい FtpServer インスタンスを生成します。
    pub fn new(config: EngineConfig, shared_tls_config: Option<Arc<ServerConfig>>) -> Self {
        Self::new_with_tls_configs(
            config,
            shared_tls_config.map(SharedTlsConfigSet::from_single),
        )
    }

    /// [new_with_tls_configs] 耐量子優先／従来互換の TLS 設定ペアを用いて FtpServer を生成します。
    pub fn new_with_tls_configs(
        config: EngineConfig,
        shared_tls_configs: Option<SharedTlsConfigSet>,
    ) -> Self {
        Self {
            config,
            shared_tls_configs,
            lifecycle: ServerLifecycle::new(),
            registry: SessionRegistry::new(),
            metrics: Arc::new(EngineMetrics::default()),
        }
    }

    /// [shutdown_token] サーバー停止を指示するためのキャンセルトークンを返します。
    ///
    /// # 戻り値
    /// 複製された `CancellationToken`
    ///
    /// # 注意点
    /// 特になし。
    pub fn shutdown_token(&self) -> CancellationToken {
        self.lifecycle.shutdown_token()
    }

    /// [run] IPC登録・監視タスク起動・FTP/FTPSリスナー待受を実行し、停止要求まで制御接続を処理します。
    ///
    /// # 戻り値
    /// * `Ok(())` - シャットダウントークンにより正常終了した場合
    /// * `Err(ServerError::IpcInit)` - C# Host への IPC 接続または `register_engine` に失敗した場合
    /// * `Err(ServerError::Bind)` - 制御リスナーまたは暗黙的 TLS リスナーのバインドに失敗した場合
    ///
    /// # 注意点
    /// 外部ポートのバインドは `register_engine` による起動同期完了後に行います。シャットダウン通知を受信すると新規接続受付を終了し、各セッションへキャンセルを伝播します。
    pub async fn run(self) -> Result<(), ServerError> {
        let ipc = IpcClient::connect(
            self.config.ipc_endpoint.clone(),
            self.config.engine_id.clone(),
        )
        .await
        .map_err(|e| ServerError::IpcInit(e.to_string()))?;

        // Startup sync: RegisterEngine must succeed before opening external FTP ports
        let limits = ipc
            .register_engine(&self.config.engine_version)
            .await
            .map_err(|e| ServerError::IpcInit(e.to_string()))?;

        info!(
            engine_id = %self.config.engine_id,
            max_connections = limits.max_connections,
            chunk_size_bytes = limits.chunk_size_bytes,
            "Engine registered with C# Host; starting FTP listeners"
        );

        let shutdown = self.lifecycle.shutdown_token();
        let initial_limits = limits.clone();
        let (limits_tx, limits_rx) = watch::channel(limits);
        let (event_tx, event_rx) = mpsc::channel::<EngineEvent>(128);
        let _ = event_tx
            .send(EngineEvent {
                engine_id: shared_config_id_helper(&self.config.engine_id),
                sequence: 1,
                occurred_at: None,
                payload: Some(crate::ipc::proto::v1::engine_event::Payload::Heartbeat(
                    EngineHeartbeatEvent {
                        active_connections: 0,
                        active_transfers: 0,
                    },
                )),
            })
            .await;
        let _watcher = ipc.spawn_event_watcher(
            event_rx,
            self.registry.clone(),
            Some(limits_tx),
            shutdown.clone(),
        );
        let _reporter = self
            .metrics
            .clone()
            .spawn_reporter(ipc.clone(), 1, shutdown.clone());

        let base_ips = resolve_base_bind_ips(&self.config, &initial_limits);
        let control_addrs = resolve_control_bind_addrs(&self.config, &initial_limits);

        let mut bound_control_listeners: Vec<(SocketAddr, TcpListener)> =
            Vec::with_capacity(control_addrs.len());
        for addr in &control_addrs {
            match bind_tcp_listener_v6only(*addr) {
                Ok(l) => {
                    let actual = l.local_addr().unwrap_or(*addr);
                    bound_control_listeners.push((actual, l));
                }
                Err(e) => {
                    tracing::error!(addr = %addr, error = %e, "Failed to bind FTP/FTPS control listener");
                    emit_engine_log(
                        &event_tx,
                        &self.config.engine_id,
                        "FATAL",
                        "LISTENER",
                        format!(
                            "FTP/FTPS 制御チャネルリスナーのバインドに失敗しました ({addr}): {e}"
                        ),
                    );
                    tokio::time::sleep(Duration::from_millis(50)).await;
                    return Err(ServerError::Bind(format!("FTPS control ({addr}): {e}")));
                }
            }
        }

        if !bound_control_listeners.is_empty() {
            let control_endpoints_display = bound_control_listeners
                .iter()
                .map(|(a, _)| a.to_string())
                .collect::<Vec<_>>()
                .join(", ");
            info!(endpoints = %control_endpoints_display, "FTP/FTPS control listeners bound successfully");
            emit_engine_log(
                &event_tx,
                &self.config.engine_id,
                "NOTICE",
                "LISTENER",
                format!("FTPS 制御チャネル待受を開始しました: {control_endpoints_display}"),
            );
        }

        let implicit_addrs = resolve_implicit_bind_addrs(&self.config, &initial_limits, &base_ips);

        let mut bound_implicit_listeners: Vec<(SocketAddr, TcpListener)> =
            Vec::with_capacity(implicit_addrs.len());
        for addr in &implicit_addrs {
            match bind_tcp_listener_v6only(*addr) {
                Ok(l) => {
                    let actual = l.local_addr().unwrap_or(*addr);
                    bound_implicit_listeners.push((actual, l));
                }
                Err(e) => {
                    tracing::error!(addr = %addr, error = %e, "Failed to bind Implicit FTPS listener");
                    emit_engine_log(
                        &event_tx,
                        &self.config.engine_id,
                        "FATAL",
                        "LISTENER",
                        format!("Implicit FTPS リスナーのバインドに失敗しました ({addr}): {e}"),
                    );
                    tokio::time::sleep(Duration::from_millis(50)).await;
                    return Err(ServerError::Bind(format!("Implicit FTPS ({addr}): {e}")));
                }
            }
        }
        if !bound_implicit_listeners.is_empty() {
            let imp_display = bound_implicit_listeners
                .iter()
                .map(|(a, _)| a.to_string())
                .collect::<Vec<_>>()
                .join(", ");
            info!(endpoints = %imp_display, "Implicit FTPS listeners bound successfully");
            emit_engine_log(
                &event_tx,
                &self.config.engine_id,
                "NOTICE",
                "LISTENER",
                format!("Implicit FTPS 待受を開始しました: {imp_display}"),
            );
        }

        let conn_limiter = Arc::new(DynamicConnectionLimiter::new());
        let ip_tracker = Arc::new(Mutex::new(HashMap::<IpAddr, usize>::new()));
        let shared_config = Arc::new(self.config);
        let mut accept_handles = Vec::new();

        for (bound_addr, imp_listener) in bound_implicit_listeners {
            let imp_ipc = ipc.clone();
            let imp_cfg = shared_config.clone();
            let imp_limits_rx = limits_rx.clone();
            let imp_event_tx = event_tx.clone();
            let imp_tls = self.shared_tls_configs.clone();
            let imp_reg = self.registry.clone();
            let imp_metrics = self.metrics.clone();
            let imp_limiter = conn_limiter.clone();
            let imp_ips = ip_tracker.clone();
            let imp_shutdown = shutdown.clone();
            accept_handles.push(tokio::spawn(async move {
                loop {
                    tokio::select! {
                        _ = imp_shutdown.cancelled() => break,
                        res = imp_listener.accept() => {
                            match res {
                                Ok((stream, peer_addr)) => {
                                    let cur_limits = imp_limits_rx.borrow().clone();
                                    if cur_limits.maintenance_mode {
                                        reject_with_421(
                                            stream,
                                            b"421 Service not available, maintenance in progress.\r\n",
                                        )
                                        .await;
                                        continue;
                                    }
                                    if !check_client_ip_policy(&imp_ips, peer_addr.ip(), &cur_limits) {
                                        reject_with_421(
                                            stream,
                                            b"421 Connection rejected by IP or per-IP limit policy.\r\n",
                                        )
                                        .await;
                                        continue;
                                    }
                                    let Some(permit) = imp_limiter.try_acquire(cur_limits.max_connections) else {
                                        release_client_ip(&imp_ips, peer_addr.ip());
                                        drop(stream);
                                        continue;
                                    };
                                    let conn_ctx = ConnectionContext {
                                        ipc: imp_ipc.clone(),
                                        config: imp_cfg.clone(),
                                        limits_rx: imp_limits_rx.clone(),
                                        event_tx: imp_event_tx.clone(),
                                        tls_configs: imp_tls.clone(),
                                        registry: imp_reg.clone(),
                                        metrics: imp_metrics.clone(),
                                        ip_tracker: imp_ips.clone(),
                                        session_cancel: imp_shutdown.child_token(),
                                        peer_addr,
                                        is_implicit_tls: true,
                                    };
                                    tokio::spawn(async move {
                                        let _permit = permit;
                                        session::handle_control_connection(stream, conn_ctx).await;
                                    });
                                }
                                Err(e) => {
                                    warn!(addr = %bound_addr, error = %e, "Implicit TLS listener accept error");
                                }
                            }
                        }
                    }
                }
            }));
        }

        for (bound_addr, listener) in bound_control_listeners {
            let l_ipc = ipc.clone();
            let l_cfg = shared_config.clone();
            let l_limits_rx = limits_rx.clone();
            let l_event_tx = event_tx.clone();
            let l_tls = self.shared_tls_configs.clone();
            let l_reg = self.registry.clone();
            let l_metrics = self.metrics.clone();
            let l_limiter = conn_limiter.clone();
            let l_ips = ip_tracker.clone();
            let l_shutdown = shutdown.clone();
            accept_handles.push(tokio::spawn(async move {
                loop {
                    tokio::select! {
                        _ = l_shutdown.cancelled() => break,
                        accept_res = listener.accept() => {
                            match accept_res {
                                Ok((stream, peer_addr)) => {
                                    let cur_limits = l_limits_rx.borrow().clone();
                                    if cur_limits.maintenance_mode {
                                        reject_with_421(
                                            stream,
                                            b"421 Service not available, maintenance in progress.\r\n",
                                        )
                                        .await;
                                        continue;
                                    }
                                    if !check_client_ip_policy(&l_ips, peer_addr.ip(), &cur_limits) {
                                        reject_with_421(
                                            stream,
                                            b"421 Connection rejected by IP or per-IP limit policy.\r\n",
                                        )
                                        .await;
                                        continue;
                                    }

                                    let Some(permit) = l_limiter.try_acquire(cur_limits.max_connections) else {
                                        release_client_ip(&l_ips, peer_addr.ip());
                                        reject_with_421(
                                            stream,
                                            b"421 Too many connections, try again later.\r\n",
                                        )
                                        .await;
                                        continue;
                                    };

                                    if !l_ipc.is_healthy() {
                                        release_client_ip(&l_ips, peer_addr.ip());
                                        reject_with_421(stream, b"421 Service not available.\r\n")
                                            .await;
                                        drop(permit);
                                        continue;
                                    }

                                    let conn_ctx = ConnectionContext {
                                        ipc: l_ipc.clone(),
                                        config: l_cfg.clone(),
                                        limits_rx: l_limits_rx.clone(),
                                        event_tx: l_event_tx.clone(),
                                        tls_configs: l_tls.clone(),
                                        registry: l_reg.clone(),
                                        metrics: l_metrics.clone(),
                                        ip_tracker: l_ips.clone(),
                                        session_cancel: l_shutdown.child_token(),
                                        peer_addr,
                                        is_implicit_tls: false,
                                    };

                                    tokio::spawn(async move {
                                        let _permit = permit;
                                        session::handle_control_connection(stream, conn_ctx).await;
                                    });
                                }
                                Err(e) => {
                                    warn!(addr = %bound_addr, error = %e, "Control listener accept error");
                                }
                            }
                        }
                    }
                }
            }));
        }

        let sftp_fallback_addrs: Vec<SocketAddr> = if control_addrs.is_empty() {
            base_ips.iter().map(|ip| SocketAddr::new(*ip, 0)).collect()
        } else {
            control_addrs.clone()
        };
        let sftp_supervisor = crate::sftp::spawn_sftp_supervisor(
            crate::sftp::SftpSupervisorContext {
                ipc: ipc.clone(),
                engine_id: shared_config.engine_id.clone(),
                limits_rx: limits_rx.clone(),
                event_tx: event_tx.clone(),
                registry: self.registry.clone(),
                metrics: self.metrics.clone(),
                conn_limiter: conn_limiter.clone(),
                ip_tracker: ip_tracker.clone(),
                rate_limiter: crate::sftp::rate_limiter::SftpConnectionRateLimiter::new(),
                fallback_bind_addrs: sftp_fallback_addrs,
            },
            shutdown.clone(),
        );

        shutdown.cancelled().await;
        info!("FTP server shutting down gracefully");
        let _ = sftp_supervisor.await;
        for h in accept_handles {
            let _ = h.await;
        }

        Ok(())
    }
}

/// [has_host_listener_settings] ホストの `register_engine` 応答にリスナー設定が含まれているかを判定します。
///
/// # 引数
/// * `limits` - 受信した `RuntimeLimits`
///
/// # 戻り値
/// ホストからリスナー設定が配信されている場合は `true`、未配信（スタンドアロン・E2E フィクスチャ等）の場合は `false`
///
/// # 注意点
/// `true` の場合は `limits` の有効/無効フラグを権威ある設定として扱い、`EngineConfig` の環境変数フォールバックを抑止します。
pub(crate) fn has_host_listener_settings(limits: &RuntimeLimits) -> bool {
    !limits.resolved_bind_ips.is_empty()
        || limits.explicit_ftps_port > 0
        || limits.implicit_ftps_port > 0
        || limits.plain_ftp_port > 0
        || limits.explicit_ftps_enabled
        || limits.implicit_ftps_enabled
        || limits.plain_ftp_enabled
}

/// [resolve_base_bind_ips] リスナー待受に用いる基準 IP アドレス一覧を解決します。
///
/// # 引数
/// * `config` - エンジン起動設定
/// * `limits` - ホストから受信したランタイム制限設定
///
/// # 戻り値
/// バインド対象の `IpAddr` 一覧
///
/// # 注意点
/// `limits.resolved_bind_ips` が空または解析不能な場合は `config.control_bind_addrs`（空なら `config.control_bind_addr`）の IP へフォールバックします。
pub(crate) fn resolve_base_bind_ips(config: &EngineConfig, limits: &RuntimeLimits) -> Vec<IpAddr> {
    let parsed: Vec<IpAddr> = limits
        .resolved_bind_ips
        .iter()
        .filter_map(|s| s.trim().parse::<IpAddr>().ok())
        .collect();
    if !parsed.is_empty() {
        return parsed;
    }
    if !config.control_bind_addrs.is_empty() {
        return config.control_bind_addrs.iter().map(|a| a.ip()).collect();
    }
    vec![config.control_bind_addr.ip()]
}

/// [resolve_control_bind_addrs] Explicit FTPS / 平文 FTP 制御チャネルの待受ソケットアドレス一覧を解決します。
///
/// # 引数
/// * `config` - エンジン起動設定
/// * `limits` - ホストから受信したランタイム制限設定
///
/// # 戻り値
/// バインド対象の制御チャネル `SocketAddr` 一覧（無効時は空）
///
/// # 注意点
/// ホスト配信設定が存在し、かつ Explicit FTPS と平文 FTP が両方無効な場合は空ベクタを返します。
pub(crate) fn resolve_control_bind_addrs(
    config: &EngineConfig,
    limits: &RuntimeLimits,
) -> Vec<SocketAddr> {
    if has_host_listener_settings(limits) {
        let base_ips = resolve_base_bind_ips(config, limits);
        let port = if limits.explicit_ftps_enabled {
            if limits.explicit_ftps_port > 0 && limits.explicit_ftps_port <= 65_535 {
                limits.explicit_ftps_port as u16
            } else {
                config.control_bind_addr.port()
            }
        } else if limits.plain_ftp_enabled {
            if limits.plain_ftp_port > 0 && limits.plain_ftp_port <= 65_535 {
                limits.plain_ftp_port as u16
            } else {
                config.control_bind_addr.port()
            }
        } else {
            return Vec::new();
        };
        return base_ips
            .into_iter()
            .map(|ip| SocketAddr::new(ip, port))
            .collect();
    }

    if !config.control_bind_addrs.is_empty() {
        config.control_bind_addrs.clone()
    } else {
        vec![config.control_bind_addr]
    }
}

/// [resolve_implicit_bind_addrs] Implicit FTPS リスナーの待受ソケットアドレス一覧を解決します。
///
/// # 引数
/// * `config` - エンジン起動設定
/// * `limits` - ホストから受信したランタイム制限設定
/// * `base_ips` - 解決済みの基準 IP アドレス一覧
///
/// # 戻り値
/// バインド対象の Implicit FTPS `SocketAddr` 一覧（無効時は空）
///
/// # 注意点
/// ホスト配信設定が存在して `limits.implicit_ftps_enabled` が `false` の場合、環境変数由来の `config.implicit_tls_bind_addrs` へはフォールバックせず空ベクタを返します。
pub(crate) fn resolve_implicit_bind_addrs(
    config: &EngineConfig,
    limits: &RuntimeLimits,
    base_ips: &[IpAddr],
) -> Vec<SocketAddr> {
    if has_host_listener_settings(limits) {
        if limits.implicit_ftps_enabled
            && limits.implicit_ftps_port > 0
            && limits.implicit_ftps_port <= 65_535
        {
            let imp_port = limits.implicit_ftps_port as u16;
            return base_ips
                .iter()
                .map(|ip| SocketAddr::new(*ip, imp_port))
                .collect();
        }
        return Vec::new();
    }

    if !config.implicit_tls_bind_addrs.is_empty() {
        config.implicit_tls_bind_addrs.clone()
    } else {
        config.implicit_tls_bind_addr.into_iter().collect()
    }
}

/// [reject_with_421] 早期拒否応答（421）を送信・フラッシュしたうえでソケット書き込み端を安全にシャットダウンします。
///
/// # 引数
/// * `stream` - 拒否対象の TCP ストリーム
/// * `msg` - 送信する 421 応答バイト列（CRLF 終端）
///
/// # 注意点
/// 特になし。
async fn reject_with_421(mut stream: TcpStream, msg: &[u8]) {
    let _ = stream.write_all(msg).await;
    let _ = stream.flush().await;
    let _ = stream.shutdown().await;
}

/// 1クライアント制御接続の処理に必要な共有コンテキストを保持する構造体です。
pub(super) struct ConnectionContext {
    pub(super) ipc: IpcClient,
    pub(super) config: Arc<EngineConfig>,
    pub(super) limits_rx: watch::Receiver<RuntimeLimits>,
    pub(super) event_tx: mpsc::Sender<EngineEvent>,
    pub(super) tls_configs: Option<SharedTlsConfigSet>,
    pub(super) registry: SessionRegistry,
    pub(super) metrics: Arc<EngineMetrics>,
    pub(super) ip_tracker: Arc<Mutex<HashMap<IpAddr, usize>>>,
    pub(super) session_cancel: CancellationToken,
    pub(super) peer_addr: SocketAddr,
    pub(super) is_implicit_tls: bool,
}

pub(crate) static TRANSFER_SEQ: AtomicU64 = AtomicU64::new(1);

/// [next_transfer_id] アトミックカウンタを用いて一意な転送ID文字列を生成します。
///
/// # 戻り値
/// `tx-<連番>` 形式の転送ID文字列
///
/// # 注意点
/// 特になし。
pub(crate) fn next_transfer_id() -> String {
    let seq = TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed);
    format!("tx-{seq}")
}

/// [shared_config_id_helper] エンジンID文字列スライスから所有権付きの String を生成します。
///
/// # 引数
/// * `id` - エンジン識別子の文字列スライス
///
/// # 戻り値
/// 複製されたエンジンIDの `String`
///
/// # 注意点
/// 特になし。
fn shared_config_id_helper(id: &str) -> String {
    id.to_string()
}

/// [emit_engine_log] エンジンログイベントを生成し、非同期イベントチャネルへ非ブロッキング送信します。
///
/// # 引数
/// * `tx` - `EngineEvent` 送信用チャネルの送信端
/// * `engine_id` - 送信元エンジンID
/// * `level` - ログレベル文字列（`"DEBUG"`, `"WARN"`, `"FATAL"` 等）
/// * `category` - ログカテゴリ文字列（`"TLS"`, `"LISTENER"` 等）
/// * `message` - ログメッセージ本文
///
/// # 注意点
/// `try_send` を使用するため、チャネルが満杯の場合はイベントを破棄します。
pub(crate) fn emit_engine_log(
    tx: &mpsc::Sender<EngineEvent>,
    engine_id: &str,
    level: &str,
    category: &str,
    message: String,
) {
    let _ = tx.try_send(EngineEvent {
        engine_id: engine_id.to_string(),
        sequence: TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed),
        occurred_at: None,
        payload: Some(crate::ipc::proto::v1::engine_event::Payload::EngineLog(
            EngineLogEvent {
                level: level.to_string(),
                category: category.to_string(),
                message,
            },
        )),
    });
}

/// [check_client_ip_policy] クライアントIPの除外リストおよびIP単位の同時接続上限を検査し、許可時に接続数を加算します。
///
/// # 引数
/// * `tracker` - IPアドレスごとの現在接続数を保持する共有マップ
/// * `ip` - 接続元クライアントのIPアドレス
/// * `limits` - 最新の実行時制限設定（除外IPリスト・IP毎の最大接続数）
///
/// # 戻り値
/// 接続を許可しカウントを加算した場合は `true`、ポリシー違反で拒否する場合は `false`
///
/// # 注意点
/// `tracker` の `Mutex` がポイズン状態の場合はフェイルオープンとして `true` を返します。
pub(crate) fn check_client_ip_policy(
    tracker: &Mutex<HashMap<IpAddr, usize>>,
    ip: IpAddr,
    limits: &RuntimeLimits,
) -> bool {
    let ip_str = ip.to_string();
    if limits.excluded_ips.iter().any(|ex| ex.trim() == ip_str) {
        return false;
    }

    let Ok(mut map) = tracker.lock() else {
        return true;
    };
    let count = map.get(&ip).copied().unwrap_or(0);
    if limits.max_connections_per_ip > 0 && count >= limits.max_connections_per_ip as usize {
        return false;
    }
    map.insert(ip, count.saturating_add(1));
    true
}

/// 実行時に更新される最大同時接続数を無停止・ロックフリーで反映する接続枠リミッターです。
#[derive(Clone, Default)]
pub struct DynamicConnectionLimiter {
    active: Arc<AtomicUsize>,
}

/// 接続枠の保持を表す RAII ガードです。ドロップ時にアクティブ接続数を必ず 1 減算します。
pub struct ConnectionPermit {
    active: Arc<AtomicUsize>,
}

impl Drop for ConnectionPermit {
    /// [drop] 接続終了・キャンセル・パニック巻き戻し時にアクティブ接続数を安全に減算します。
    fn drop(&mut self) {
        self.active.fetch_sub(1, Ordering::AcqRel);
    }
}

impl DynamicConnectionLimiter {
    /// [new] 初期アクティブ接続数 0 の `DynamicConnectionLimiter` を生成します。
    pub fn new() -> Self {
        Self {
            active: Arc::new(AtomicUsize::new(0)),
        }
    }

    /// [active_count] 現在保持されているアクティブ接続枠の件数を返します。
    pub fn active_count(&self) -> usize {
        self.active.load(Ordering::Acquire)
    }

    /// [try_acquire] 最新の `max_connections` 上限を評価し、空きがあれば接続枠をアトミックに確保します。
    ///
    /// # 引数
    /// * `max_connections` - 現在の実行時最大同時接続数（0 以下の場合は 1 にクランプ）
    ///
    /// # 戻り値
    /// 枠を確保できた場合は `Some(ConnectionPermit)`、上限到達時は `None`
    pub fn try_acquire(&self, max_connections: u32) -> Option<ConnectionPermit> {
        let limit = (max_connections as usize).max(1);
        let mut current = self.active.load(Ordering::Acquire);
        loop {
            if current >= limit {
                return None;
            }
            match self.active.compare_exchange_weak(
                current,
                current + 1,
                Ordering::AcqRel,
                Ordering::Acquire,
            ) {
                Ok(_) => {
                    return Some(ConnectionPermit {
                        active: self.active.clone(),
                    });
                }
                Err(actual) => current = actual,
            }
        }
    }
}

/// [release_client_ip] クライアント切断時に IP 接続数トラッカーから該当 IP のカウントを減算・削除します。
///
/// # 引数
/// * `tracker` - IPアドレスごとの現在接続数を保持する共有マップ
/// * `ip` - 解放するクライアントのIPアドレス
///
/// # 注意点
/// カウントが 1 以下の場合はマップからエントリを削除します。`Mutex` がポイズン状態の場合は何もせず終了します。
pub(crate) fn release_client_ip(tracker: &Mutex<HashMap<IpAddr, usize>>, ip: IpAddr) {
    if let Ok(mut map) = tracker.lock() {
        if let Some(cnt) = map.get_mut(&ip) {
            if *cnt <= 1 {
                map.remove(&ip);
            } else {
                *cnt -= 1;
            }
        }
    }
}
