//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : FTP/FTPSサーバーの制御接続受付・コマンド処理・データチャネル制御を担うコアサーバーモジュール
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-14
//! ============================================================================

use rustls::ServerConfig;
use std::collections::HashMap;
use std::net::{IpAddr, Ipv4Addr, SocketAddr};
use std::pin::Pin;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::task::{Context, Poll};
use std::time::{Duration, SystemTime, UNIX_EPOCH};
use thiserror::Error;
use tokio::io::{AsyncRead, AsyncWrite, AsyncWriteExt, WriteHalf};
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::{mpsc, watch, Semaphore};
use tokio_rustls::server::TlsStream;
use tokio_util::sync::CancellationToken;
use tracing::{info, warn};

use crate::connection::{
    bind_tcp_listener_v6only, format_pasv_reply, parse_eprt_arg, parse_port_arg, validate_peer_ip,
    DataStream, PassiveDataListener,
};
use crate::ipc::error_mapping::{error_code_from_i32, error_code_to_ftp_reply};
use crate::ipc::proto::v1::{
    AuthenticateRequest, AuthorizePathRequest, CancelTransferRequest, CloseSessionRequest,
    CreateDirectoryRequest, DeleteEntryRequest, EngineEvent, EngineHeartbeatEvent, EngineLogEvent,
    ErrorCode, GetEntryRequest, ListDirectoryRequest, MoveEntryRequest, PathOperation,
    RuntimeLimits, SessionCommandEvent, VfsEntry, WriteMode,
};
use crate::ipc::{IpcClient, IpcEndpoint};
use crate::metrics::EngineMetrics;
use crate::protocol::{format_command_for_log, read_command_line, redact_sensitive, ProtocolError};
use crate::session::{
    SessionMachine, SessionRegistry, SessionSecurityPolicy, SessionState, TransferType,
};
use crate::tls::{create_tls_acceptor, ensure_data_protection, validate_prot_command};
use crate::transfer::{execute_download, execute_upload, TransferError, TransferRequestContext};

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

/// 平文 TCP または TLS で暗号化された FTP 制御ストリームを抽象化する列挙型です。
enum ControlStream {
    Plain(TcpStream),
    Tls(Box<TlsStream<TcpStream>>),
}

impl AsyncRead for ControlStream {
    /// [poll_read] 内包する平文または TLS ストリームから非同期読み込みを行います。
    ///
    /// # 引数
    /// * `self` - ピン留めされた制御ストリームへの可変参照
    /// * `cx` - 非同期タスクのコンテキスト
    /// * `buf` - 読み込んだデータを格納するバッファ
    ///
    /// # 戻り値
    /// 読み込み完了または待機状態を示す `Poll<std::io::Result<()>>`
    ///
    /// # 注意点
    /// 特になし。
    fn poll_read(
        self: Pin<&mut Self>,
        cx: &mut Context<'_>,
        buf: &mut tokio::io::ReadBuf<'_>,
    ) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            ControlStream::Plain(s) => Pin::new(s).poll_read(cx, buf),
            ControlStream::Tls(s) => Pin::new(s).poll_read(cx, buf),
        }
    }
}

impl AsyncWrite for ControlStream {
    /// [poll_write] 内包する平文または TLS ストリームへ非同期書き込みを行います。
    ///
    /// # 引数
    /// * `self` - ピン留めされた制御ストリームへの可変参照
    /// * `cx` - 非同期タスクのコンテキスト
    /// * `buf` - 書き込むバイト列スライス
    ///
    /// # 戻り値
    /// 書き込んだバイト数または待機状態を示す `Poll<std::io::Result<usize>>`
    ///
    /// # 注意点
    /// 特になし。
    fn poll_write(
        self: Pin<&mut Self>,
        cx: &mut Context<'_>,
        buf: &[u8],
    ) -> Poll<std::io::Result<usize>> {
        match self.get_mut() {
            ControlStream::Plain(s) => Pin::new(s).poll_write(cx, buf),
            ControlStream::Tls(s) => Pin::new(s).poll_write(cx, buf),
        }
    }

    /// [poll_flush] 内包する制御ストリームの送信バッファをフラッシュします。
    ///
    /// # 引数
    /// * `self` - ピン留めされた制御ストリームへの可変参照
    /// * `cx` - 非同期タスクのコンテキスト
    ///
    /// # 戻り値
    /// フラッシュ結果を示す `Poll<std::io::Result<()>>`
    ///
    /// # 注意点
    /// 特になし。
    fn poll_flush(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            ControlStream::Plain(s) => Pin::new(s).poll_flush(cx),
            ControlStream::Tls(s) => Pin::new(s).poll_flush(cx),
        }
    }

    /// [poll_shutdown] 内包する制御ストリームの書き込み側をシャットダウンします。
    ///
    /// # 引数
    /// * `self` - ピン留めされた制御ストリームへの可変参照
    /// * `cx` - 非同期タスクのコンテキスト
    ///
    /// # 戻り値
    /// シャットダウン結果を示す `Poll<std::io::Result<()>>`
    ///
    /// # 注意点
    /// 特になし。
    fn poll_shutdown(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            ControlStream::Plain(s) => Pin::new(s).poll_shutdown(cx),
            ControlStream::Tls(s) => Pin::new(s).poll_shutdown(cx),
        }
    }
}

/// 次の転送コマンドで使用される待機中データチャネルの状態を表します。
enum PendingDataChannel {
    None,
    Passive(PassiveDataListener),
    Active(SocketAddr),
}

/// FTP/FTPS 制御接続の受付とセッション・メトリクス・IPC連携を統括するサーバー本体です。
pub struct FtpServer {
    config: EngineConfig,
    shared_tls_config: Option<Arc<ServerConfig>>,
    lifecycle: ServerLifecycle,
    registry: SessionRegistry,
    metrics: Arc<EngineMetrics>,
}

impl FtpServer {
    /// [new] 指定された設定と TLS 構成で新しい FtpServer インスタンスを生成します。
    ///
    /// # 引数
    /// * `config` - エンジン設定（バインドアドレス、IPC接続先、セキュリティポリシー等）
    /// * `shared_tls_config` - FTPS 用に共有する `rustls::ServerConfig`（無効時は `None`）
    ///
    /// # 戻り値
    /// 初期化された `FtpServer` インスタンス
    ///
    /// # 注意点
    /// 特になし。
    pub fn new(config: EngineConfig, shared_tls_config: Option<Arc<ServerConfig>>) -> Self {
        Self {
            config,
            shared_tls_config,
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

        let control_addrs: Vec<SocketAddr> = if !initial_limits.resolved_bind_ips.is_empty() {
            let port = if initial_limits.explicit_ftps_port > 0
                && initial_limits.explicit_ftps_port <= 65_535
            {
                initial_limits.explicit_ftps_port as u16
            } else {
                self.config.control_bind_addr.port()
            };
            let parsed: Vec<SocketAddr> = initial_limits
                .resolved_bind_ips
                .iter()
                .filter_map(|s| s.trim().parse::<IpAddr>().ok())
                .map(|ip| SocketAddr::new(ip, port))
                .collect();
            if parsed.is_empty() {
                if self.config.control_bind_addrs.is_empty() {
                    vec![self.config.control_bind_addr]
                } else {
                    self.config.control_bind_addrs.clone()
                }
            } else {
                parsed
            }
        } else if !self.config.control_bind_addrs.is_empty() {
            self.config.control_bind_addrs.clone()
        } else {
            vec![self.config.control_bind_addr]
        };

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
                        format!("Failed to bind FTP/FTPS control listener on {addr}: {e}"),
                    );
                    return Err(ServerError::Bind(e.to_string()));
                }
            }
        }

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

        let implicit_addrs: Vec<SocketAddr> = if initial_limits.implicit_ftps_enabled
            && initial_limits.implicit_ftps_port > 0
            && initial_limits.implicit_ftps_port <= 65_535
        {
            let imp_port = initial_limits.implicit_ftps_port as u16;
            control_addrs
                .iter()
                .map(|a| SocketAddr::new(a.ip(), imp_port))
                .collect()
        } else if !self.config.implicit_tls_bind_addrs.is_empty() {
            self.config.implicit_tls_bind_addrs.clone()
        } else {
            self.config.implicit_tls_bind_addr.into_iter().collect()
        };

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
                    return Err(ServerError::Bind(e.to_string()));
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
        }

        let max_conns = (initial_limits.max_connections as usize).max(1);
        let conn_semaphore = Arc::new(Semaphore::new(max_conns));
        let ip_tracker = Arc::new(Mutex::new(HashMap::<IpAddr, usize>::new()));
        let shared_config = Arc::new(self.config);
        let mut accept_handles = Vec::new();

        for (bound_addr, imp_listener) in bound_implicit_listeners {
            let imp_ipc = ipc.clone();
            let imp_cfg = shared_config.clone();
            let imp_limits_rx = limits_rx.clone();
            let imp_event_tx = event_tx.clone();
            let imp_tls = self.shared_tls_config.clone();
            let imp_reg = self.registry.clone();
            let imp_metrics = self.metrics.clone();
            let imp_sem = conn_semaphore.clone();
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
                                        let mut s = stream;
                                        let _ = s.write_all(b"421 Service not available, maintenance in progress.\r\n").await;
                                        continue;
                                    }
                                    if !check_client_ip_policy(&imp_ips, peer_addr.ip(), &cur_limits) {
                                        let mut s = stream;
                                        let _ = s.write_all(b"421 Connection rejected by IP or per-IP limit policy.\r\n").await;
                                        continue;
                                    }
                                    let Ok(permit) = imp_sem.clone().try_acquire_owned() else {
                                        release_client_ip(&imp_ips, peer_addr.ip());
                                        drop(stream);
                                        continue;
                                    };
                                    let conn_ctx = ConnectionContext {
                                        ipc: imp_ipc.clone(),
                                        config: imp_cfg.clone(),
                                        limits_rx: imp_limits_rx.clone(),
                                        event_tx: imp_event_tx.clone(),
                                        tls_config: imp_tls.clone(),
                                        registry: imp_reg.clone(),
                                        metrics: imp_metrics.clone(),
                                        ip_tracker: imp_ips.clone(),
                                        session_cancel: imp_shutdown.child_token(),
                                        peer_addr,
                                        is_implicit_tls: true,
                                    };
                                    tokio::spawn(async move {
                                        let _permit = permit;
                                        handle_control_connection(stream, conn_ctx).await;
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
            let l_tls = self.shared_tls_config.clone();
            let l_reg = self.registry.clone();
            let l_metrics = self.metrics.clone();
            let l_sem = conn_semaphore.clone();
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
                                        let mut s = stream;
                                        let _ = s.write_all(b"421 Service not available, maintenance in progress.\r\n").await;
                                        continue;
                                    }
                                    if !check_client_ip_policy(&l_ips, peer_addr.ip(), &cur_limits) {
                                        let mut s = stream;
                                        let _ = s.write_all(b"421 Connection rejected by IP or per-IP limit policy.\r\n").await;
                                        continue;
                                    }

                                    let permit = match l_sem.clone().try_acquire_owned() {
                                        Ok(p) => p,
                                        Err(_) => {
                                            release_client_ip(&l_ips, peer_addr.ip());
                                            let mut s = stream;
                                            let _ = s.write_all(b"421 Too many connections, try again later.\r\n").await;
                                            continue;
                                        }
                                    };

                                    if !l_ipc.is_healthy() {
                                        release_client_ip(&l_ips, peer_addr.ip());
                                        let mut s = stream;
                                        let _ = s.write_all(b"421 Service not available.\r\n").await;
                                        drop(permit);
                                        continue;
                                    }

                                    let conn_ctx = ConnectionContext {
                                        ipc: l_ipc.clone(),
                                        config: l_cfg.clone(),
                                        limits_rx: l_limits_rx.clone(),
                                        event_tx: l_event_tx.clone(),
                                        tls_config: l_tls.clone(),
                                        registry: l_reg.clone(),
                                        metrics: l_metrics.clone(),
                                        ip_tracker: l_ips.clone(),
                                        session_cancel: l_shutdown.child_token(),
                                        peer_addr,
                                        is_implicit_tls: false,
                                    };

                                    tokio::spawn(async move {
                                        let _permit = permit;
                                        handle_control_connection(stream, conn_ctx).await;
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

        shutdown.cancelled().await;
        info!("FTP server shutting down gracefully");
        for h in accept_handles {
            let _ = h.await;
        }

        Ok(())
    }
}

/// 1クライアント制御接続の処理に必要な共有コンテキストを保持する構造体です。
struct ConnectionContext {
    ipc: IpcClient,
    config: Arc<EngineConfig>,
    limits_rx: watch::Receiver<RuntimeLimits>,
    event_tx: mpsc::Sender<EngineEvent>,
    tls_config: Option<Arc<ServerConfig>>,
    registry: SessionRegistry,
    metrics: Arc<EngineMetrics>,
    ip_tracker: Arc<Mutex<HashMap<IpAddr, usize>>>,
    session_cancel: CancellationToken,
    peer_addr: SocketAddr,
    is_implicit_tls: bool,
}

static TRANSFER_SEQ: AtomicU64 = AtomicU64::new(1);

/// [next_transfer_id] アトミックカウンタを用いて一意な転送ID文字列を生成します。
///
/// # 戻り値
/// `tx-<連番>` 形式の転送ID文字列
///
/// # 注意点
/// 特になし。
fn next_transfer_id() -> String {
    let seq = TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed);
    format!("tx-{seq}")
}

/// [handle_control_connection] 単一の FTP/FTPS 制御接続を受け持ち、コマンドループと後処理を実行します。
///
/// # 引数
/// * `tcp_stream` - 受け付けたクライアントとの TCP ストリーム
/// * `ctx` - IPCクライアント・実行時制限・レジストリ・メトリクス等をまとめた接続コンテキスト
///
/// # 注意点
/// `is_implicit_tls` が有効な場合は先頭で TLS ハンドシェイクを行います。終了時（切断・タイムアウト・`QUIT`・キャンセル時）には必ず登録済みセッションのクローズ通知、`active_connections` の減算、および `ip_tracker` からの IP 解放を行います。`PASS` コマンドの引数はログおよびイベント送信時にマスクされます。
async fn handle_control_connection(tcp_stream: TcpStream, ctx: ConnectionContext) {
    ctx.metrics
        .active_connections
        .fetch_add(1, Ordering::Relaxed);

    let local_ip = tcp_stream
        .local_addr()
        .map(|a| a.ip())
        .unwrap_or(IpAddr::V4(Ipv4Addr::LOCALHOST));

    let control_stream = if ctx.is_implicit_tls {
        let Some(cfg) = ctx.tls_config.clone() else {
            ctx.metrics
                .active_connections
                .fetch_sub(1, Ordering::Relaxed);
            release_client_ip(&ctx.ip_tracker, ctx.peer_addr.ip());
            return;
        };
        let acceptor = create_tls_acceptor(cfg);
        match acceptor.accept(tcp_stream).await {
            Ok(mut tls) => {
                let _ = tls.flush().await;
                emit_engine_log(
                    &ctx.event_tx,
                    &ctx.ipc.engine_id,
                    "DEBUG",
                    "TLS",
                    format!("Implicit TLS handshake succeeded for {}", ctx.peer_addr),
                );
                ControlStream::Tls(Box::new(tls))
            }
            Err(e) => {
                warn!(peer = %ctx.peer_addr, error = %e, "Implicit TLS handshake failed");
                emit_engine_log(
                    &ctx.event_tx,
                    &ctx.ipc.engine_id,
                    "WARN",
                    "TLS",
                    format!("Implicit TLS handshake failed for {}: {e}", ctx.peer_addr),
                );
                ctx.metrics
                    .active_connections
                    .fetch_sub(1, Ordering::Relaxed);
                release_client_ip(&ctx.ip_tracker, ctx.peer_addr.ip());
                return;
            }
        }
    } else {
        ControlStream::Plain(tcp_stream)
    };

    let (mut reader, mut writer) = tokio::io::split(control_stream);
    let init_limits = ctx.limits_rx.borrow().clone();
    let banner_name = if init_limits.server_name.trim().is_empty() {
        "JinraiFTPD"
    } else {
        init_limits.server_name.trim()
    };
    let _ = send_reply(&mut writer, 220, &format!("{banner_name} Ready.")).await;

    let mut machine = SessionMachine::new(ctx.config.security_policy, ctx.is_implicit_tls);
    let mut pending_data = PendingDataChannel::None;

    loop {
        if ctx.session_cancel.is_cancelled() {
            let _ = send_reply(&mut writer, 421, "Session terminated.").await;
            break;
        }

        let current_limits = ctx.limits_rx.borrow().clone();
        let idle_secs = u64::from(current_limits.idle_timeout_seconds.max(10));
        let cmd_opt = tokio::select! {
            _ = ctx.session_cancel.cancelled() => {
                let _ = send_reply(&mut writer, 421, "Session terminated.").await;
                break;
            }
            timed = tokio::time::timeout(Duration::from_secs(idle_secs), read_command_line(&mut reader)) => {
                match timed {
                    Ok(Ok(Some(cmd))) => cmd,
                    Ok(Ok(None)) => break,
                    Ok(Err(ProtocolError::LineTooLong)) => {
                        let _ = send_reply(&mut writer, 500, "Command line too long.").await;
                        break;
                    }
                    Ok(Err(ProtocolError::ControlCharacterInjection)) => {
                        let _ = send_reply(&mut writer, 501, "Syntax error: invalid control characters.").await;
                        continue;
                    }
                    Ok(Err(ProtocolError::EmptyCommand)) => continue,
                    Ok(Err(ProtocolError::InvalidUtf8)) => {
                        let _ = send_reply(&mut writer, 501, "Invalid UTF-8 command.").await;
                        continue;
                    }
                    Ok(Err(ProtocolError::Io(_))) => break,
                    Err(_) => {
                        let _ = send_reply(&mut writer, 421, "Idle timeout exceeded.").await;
                        break;
                    }
                }
            }
        };

        let masked = format_command_for_log(&cmd_opt.verb, cmd_opt.arg.as_deref());
        info!(peer = %ctx.peer_addr, command = %masked, "FTP command");

        if !ctx.ipc.is_healthy() && cmd_opt.verb != "QUIT" {
            let _ = send_reply(&mut writer, 421, "Service not available.").await;
            break;
        }

        if let Err((code, msg)) = machine.validate_command_preconditions(&cmd_opt.verb) {
            let _ = send_reply(&mut writer, code, msg).await;
            continue;
        }

        match cmd_opt.verb.as_str() {
            "QUIT" => {
                if let Some(token) = machine.session_token.take() {
                    ctx.registry.unregister_session(&token).await;
                    let mut c = ctx.ipc.client();
                    let _ = c
                        .close_session(CloseSessionRequest {
                            engine_id: ctx.ipc.engine_id.clone(),
                            session_token: token,
                            reason: String::from("QUIT"),
                        })
                        .await;
                }
                let _ = send_reply(&mut writer, 221, "Goodbye.").await;
                break;
            }
            "AUTH" => {
                let mechanism = cmd_opt
                    .arg
                    .as_deref()
                    .unwrap_or("")
                    .trim()
                    .to_ascii_uppercase();
                if mechanism != "TLS" {
                    let _ = send_reply(&mut writer, 504, "AUTH mechanism not supported.").await;
                    continue;
                }
                let Some(cfg) = ctx.tls_config.clone() else {
                    let _ = send_reply(&mut writer, 534, "TLS certificate not configured.").await;
                    continue;
                };
                if send_reply(&mut writer, 234, "Proceed with negotiation.")
                    .await
                    .is_err()
                {
                    break;
                }
                let stream = reader.unsplit(writer);
                match stream {
                    ControlStream::Plain(tcp) => {
                        let acceptor = create_tls_acceptor(cfg);
                        match acceptor.accept(tcp).await {
                            Ok(mut tls) => {
                                let _ = tls.flush().await;
                                emit_engine_log(
                                    &ctx.event_tx,
                                    &ctx.ipc.engine_id,
                                    "DEBUG",
                                    "TLS",
                                    format!(
                                        "Explicit AUTH TLS handshake succeeded for {}",
                                        ctx.peer_addr
                                    ),
                                );
                                let (r, w) = tokio::io::split(ControlStream::Tls(Box::new(tls)));
                                reader = r;
                                writer = w;
                                machine.is_tls = true;
                                machine.state = SessionState::Unauthenticated;
                            }
                            Err(e) => {
                                warn!(peer = %ctx.peer_addr, error = %e, "Explicit AUTH TLS failed");
                                emit_engine_log(
                                    &ctx.event_tx,
                                    &ctx.ipc.engine_id,
                                    "WARN",
                                    "TLS",
                                    format!(
                                        "Explicit AUTH TLS handshake failed for {}: {e}",
                                        ctx.peer_addr
                                    ),
                                );
                                break;
                            }
                        }
                    }
                    ControlStream::Tls(_) => break,
                }
            }
            "PBSZ" => {
                machine.pbsz_received = true;
                let _ = send_reply(&mut writer, 200, "PBSZ=0").await;
            }
            "PROT" => {
                match validate_prot_command(cmd_opt.arg.as_deref(), machine.policy.require_prot_p) {
                    Ok(is_p) => {
                        machine.is_prot_p = is_p;
                        let _ = send_reply(&mut writer, 200, "Protection level set.").await;
                    }
                    Err((code, msg)) => {
                        let _ = send_reply(&mut writer, code, msg).await;
                    }
                }
            }
            "USER" => {
                let Some(username) = cmd_opt.arg.clone().filter(|s| !s.trim().is_empty()) else {
                    let _ = send_reply(&mut writer, 501, "Username required.").await;
                    continue;
                };
                machine.pending_username = Some(username.trim().to_string());
                machine.state = SessionState::Unauthenticated;
                let _ = send_reply(&mut writer, 331, "Password required.").await;
            }
            "PASS" => {
                let username = machine.pending_username.clone().unwrap_or_default();
                let password = cmd_opt.arg.clone().unwrap_or_default();
                let mut c = ctx.ipc.client();
                let auth_res = c
                    .authenticate(AuthenticateRequest {
                        engine_id: ctx.ipc.engine_id.clone(),
                        username,
                        password,
                        client_ip: ctx.peer_addr.ip().to_string(),
                        client_port: u32::from(ctx.peer_addr.port()),
                        is_tls: machine.is_tls,
                        protocol: String::from(if machine.is_tls { "FTPS" } else { "FTP" }),
                    })
                    .await;

                match auth_res {
                    Ok(resp) => {
                        let inner = resp.into_inner();
                        let code = inner
                            .status
                            .as_ref()
                            .map(|s| error_code_from_i32(s.code))
                            .unwrap_or(ErrorCode::InternalError);
                        if code == ErrorCode::Ok {
                            let token = inner.session_token;
                            info!(
                                session_token = redact_sensitive(&token),
                                "User authenticated"
                            );
                            ctx.registry
                                .register_session(token.clone(), ctx.session_cancel.child_token())
                                .await;
                            machine.session_token = Some(token);
                            machine.current_virtual_cwd = if inner.home_virtual_path.is_empty() {
                                String::from("/")
                            } else {
                                inner.home_virtual_path
                            };
                            machine.user_bandwidth_limit_bps = inner.user_bandwidth_limit_bps;
                            machine.state = SessionState::Authenticated;
                            let _ = send_reply(&mut writer, 230, "User logged in, proceed.").await;
                        } else if code == ErrorCode::RateLimited {
                            let _ = send_reply(
                                &mut writer,
                                421,
                                "Connection rejected: IP address is temporarily blocked.",
                            )
                            .await;
                            break;
                        } else if code == ErrorCode::MaintenanceMode {
                            let _ = send_reply(
                                &mut writer,
                                421,
                                "Service not available, maintenance in progress.",
                            )
                            .await;
                            break;
                        } else {
                            let (ftp_code, ftp_msg) = error_code_to_ftp_reply(code);
                            let _ = send_reply(&mut writer, ftp_code, ftp_msg).await;
                        }
                    }
                    Err(_) => {
                        ctx.ipc.mark_unhealthy();
                        let _ = send_reply(&mut writer, 421, "Service not available.").await;
                        break;
                    }
                }
            }
            "REIN" => {
                if let Some(token) = machine.session_token.take() {
                    ctx.registry.unregister_session(&token).await;
                    let mut c = ctx.ipc.client();
                    let _ = c
                        .close_session(CloseSessionRequest {
                            engine_id: ctx.ipc.engine_id.clone(),
                            session_token: token,
                            reason: String::from("REIN"),
                        })
                        .await;
                }
                pending_data = PendingDataChannel::None;
                machine.reset_on_rein();
                let _ = send_reply(&mut writer, 220, "Service ready for new user.").await;
                continue;
            }
            "FEAT" => {
                let feat = build_feat_response();
                let _ = writer.write_all(feat.as_bytes()).await;
            }
            "OPTS" => {
                let _ = send_reply(&mut writer, 200, "Options accepted.").await;
            }
            "CLNT" => {
                let clnt_name = cmd_opt
                    .arg
                    .as_deref()
                    .map(str::trim)
                    .filter(|s| !s.is_empty())
                    .unwrap_or("Unknown");
                machine.client_type = clnt_name.to_string();
                let _ = send_reply(&mut writer, 200, "Client type noted.").await;
            }
            "SYST" => {
                let _ = send_reply(&mut writer, 215, "UNIX Type: L8").await;
            }
            "NOOP" => {
                let cur_limits = ctx.limits_rx.borrow().clone();
                if cur_limits.disable_noop_command {
                    let _ = send_reply(&mut writer, 502, "NOOP command is disabled.").await;
                } else {
                    let _ = send_reply(&mut writer, 200, "NOOP ok.").await;
                }
            }
            "HELP" => {
                let _ = send_reply(&mut writer, 214, "JinraiFTPD commands supported.").await;
            }
            "STAT" => {
                let _ = send_reply(&mut writer, 211, "JinraiFTPD server status OK.").await;
            }
            "PWD" | "XPWD" => {
                let msg = format!("\"{}\" is current directory.", machine.current_virtual_cwd);
                let _ = send_reply(&mut writer, 257, &msg).await;
            }
            "CWD" | "XCWD" => {
                let target = cmd_opt.arg.clone().unwrap_or_else(|| String::from("/"));
                handle_cwd(&ctx.ipc, &mut machine, &mut writer, &target).await;
            }
            "CDUP" | "XCUP" => {
                handle_cwd(&ctx.ipc, &mut machine, &mut writer, "..").await;
            }
            "MKD" | "XMKD" => {
                let Some(target) = cmd_opt.arg.clone() else {
                    let _ = send_reply(&mut writer, 501, "Directory name required.").await;
                    continue;
                };
                let token = machine.session_token.clone().unwrap_or_default();
                let mut c = ctx.ipc.client();
                match c
                    .create_directory(CreateDirectoryRequest {
                        engine_id: ctx.ipc.engine_id.clone(),
                        session_token: token,
                        current_virtual_cwd: machine.current_virtual_cwd.clone(),
                        target_path: target,
                    })
                    .await
                {
                    Ok(resp) => {
                        let inner = resp.into_inner();
                        let code = inner
                            .status
                            .as_ref()
                            .map(|s| error_code_from_i32(s.code))
                            .unwrap_or(ErrorCode::InternalError);
                        if code == ErrorCode::Ok {
                            let path = inner
                                .entry
                                .map(|e| e.virtual_path)
                                .unwrap_or_else(|| String::from("/"));
                            let _ =
                                send_reply(&mut writer, 257, &format!("\"{path}\" created.")).await;
                        } else {
                            let (fc, fm) = error_code_to_ftp_reply(code);
                            let _ = send_reply(&mut writer, fc, fm).await;
                        }
                    }
                    Err(_) => {
                        let _ = send_reply(&mut writer, 451, "Storage request failed.").await;
                    }
                }
            }
            "RMD" | "XRMD" | "DELE" => {
                let Some(target) = cmd_opt.arg.clone() else {
                    let _ = send_reply(&mut writer, 501, "Path required.").await;
                    continue;
                };
                let directory_only = matches!(cmd_opt.verb.as_str(), "RMD" | "XRMD");
                let token = machine.session_token.clone().unwrap_or_default();
                let mut c = ctx.ipc.client();
                match c
                    .delete_entry(DeleteEntryRequest {
                        engine_id: ctx.ipc.engine_id.clone(),
                        session_token: token,
                        current_virtual_cwd: machine.current_virtual_cwd.clone(),
                        target_path: target,
                        directory_only,
                    })
                    .await
                {
                    Ok(resp) => {
                        let code = resp
                            .into_inner()
                            .status
                            .as_ref()
                            .map(|s| error_code_from_i32(s.code))
                            .unwrap_or(ErrorCode::InternalError);
                        if code == ErrorCode::Ok {
                            let _ = send_reply(
                                &mut writer,
                                250,
                                "Requested file action okay, completed.",
                            )
                            .await;
                        } else {
                            let (fc, fm) = error_code_to_ftp_reply(code);
                            let _ = send_reply(&mut writer, fc, fm).await;
                        }
                    }
                    Err(_) => {
                        let _ = send_reply(&mut writer, 451, "Storage request failed.").await;
                    }
                }
            }
            "RNFR" => {
                let Some(target) = cmd_opt.arg.clone() else {
                    let _ = send_reply(&mut writer, 501, "Source path required.").await;
                    continue;
                };
                let token = machine.session_token.clone().unwrap_or_default();
                let mut c = ctx.ipc.client();
                match c
                    .authorize_path(AuthorizePathRequest {
                        engine_id: ctx.ipc.engine_id.clone(),
                        session_token: token,
                        current_virtual_cwd: machine.current_virtual_cwd.clone(),
                        target_path: target,
                        operation: PathOperation::Rename as i32,
                    })
                    .await
                {
                    Ok(resp) => {
                        let inner = resp.into_inner();
                        let code = inner
                            .status
                            .as_ref()
                            .map(|s| error_code_from_i32(s.code))
                            .unwrap_or(ErrorCode::InternalError);
                        if code == ErrorCode::Ok && inner.is_allowed {
                            machine.pending_rnfr_path = Some(inner.normalized_virtual_path);
                            let _ = send_reply(&mut writer, 350, "Ready for RNTO.").await;
                        } else {
                            let (fc, fm) = error_code_to_ftp_reply(code);
                            let _ = send_reply(&mut writer, fc, fm).await;
                        }
                    }
                    Err(_) => {
                        let _ = send_reply(&mut writer, 451, "Storage request failed.").await;
                    }
                }
            }
            "RNTO" => {
                let Some(dest) = cmd_opt.arg.clone() else {
                    let _ = send_reply(&mut writer, 501, "Destination path required.").await;
                    continue;
                };
                let source = machine.pending_rnfr_path.clone().unwrap_or_default();
                let token = machine.session_token.clone().unwrap_or_default();
                let mut c = ctx.ipc.client();
                match c
                    .move_entry(MoveEntryRequest {
                        engine_id: ctx.ipc.engine_id.clone(),
                        session_token: token,
                        current_virtual_cwd: machine.current_virtual_cwd.clone(),
                        source_path: source,
                        destination_path: dest,
                    })
                    .await
                {
                    Ok(resp) => {
                        let code = resp
                            .into_inner()
                            .status
                            .as_ref()
                            .map(|s| error_code_from_i32(s.code))
                            .unwrap_or(ErrorCode::InternalError);
                        if code == ErrorCode::Ok {
                            let _ = send_reply(&mut writer, 250, "Rename successful.").await;
                        } else {
                            let (fc, fm) = error_code_to_ftp_reply(code);
                            let _ = send_reply(&mut writer, fc, fm).await;
                        }
                    }
                    Err(_) => {
                        let _ = send_reply(&mut writer, 451, "Storage request failed.").await;
                    }
                }
            }
            "SIZE" | "MDTM" | "MLST" => {
                let target = cmd_opt.arg.clone().unwrap_or_else(|| String::from("."));
                let token = machine.session_token.clone().unwrap_or_default();
                let mut c = ctx.ipc.client();
                match c
                    .get_entry(GetEntryRequest {
                        engine_id: ctx.ipc.engine_id.clone(),
                        session_token: token,
                        current_virtual_cwd: machine.current_virtual_cwd.clone(),
                        target_path: target,
                    })
                    .await
                {
                    Ok(resp) => {
                        let inner = resp.into_inner();
                        let code = inner
                            .status
                            .as_ref()
                            .map(|s| error_code_from_i32(s.code))
                            .unwrap_or(ErrorCode::InternalError);
                        if code == ErrorCode::Ok {
                            if let Some(entry) = inner.entry {
                                match cmd_opt.verb.as_str() {
                                    "SIZE" => {
                                        let _ = send_reply(
                                            &mut writer,
                                            213,
                                            &entry.size_bytes.to_string(),
                                        )
                                        .await;
                                    }
                                    "MDTM" => {
                                        let mdtm =
                                            format_rfc3659_modify(entry.modified_at.as_ref());
                                        let _ = send_reply(&mut writer, 213, &mdtm).await;
                                    }
                                    _ => {
                                        let fact = format_mlsx_entry(
                                            &entry,
                                            machine.pending_username.as_deref(),
                                            None,
                                        );
                                        let msg = format!("250-Listing\r\n {fact}\r\n250 End\r\n");
                                        let _ = writer.write_all(msg.as_bytes()).await;
                                    }
                                }
                            } else {
                                let _ = send_reply(&mut writer, 550, "File not found.").await;
                            }
                        } else {
                            let (fc, fm) = error_code_to_ftp_reply(code);
                            let _ = send_reply(&mut writer, fc, fm).await;
                        }
                    }
                    Err(_) => {
                        let _ = send_reply(&mut writer, 451, "Storage request failed.").await;
                    }
                }
            }
            "TYPE" => {
                let t = cmd_opt
                    .arg
                    .as_deref()
                    .unwrap_or("")
                    .trim()
                    .to_ascii_uppercase();
                match t.as_str() {
                    "I" | "L 8" | "L8" => {
                        machine.transfer_type = TransferType::Image;
                        let _ = send_reply(&mut writer, 200, "Type set to I.").await;
                    }
                    "A" | "A N" => {
                        machine.transfer_type = TransferType::Ascii;
                        let _ = send_reply(&mut writer, 200, "Type set to A.").await;
                    }
                    _ => {
                        let _ = send_reply(&mut writer, 504, "Unsupported TYPE parameter.").await;
                    }
                }
            }
            "MODE" => {
                let m = cmd_opt
                    .arg
                    .as_deref()
                    .unwrap_or("")
                    .trim()
                    .to_ascii_uppercase();
                if m == "S" {
                    let _ = send_reply(&mut writer, 200, "Mode S ok.").await;
                } else {
                    let _ = send_reply(&mut writer, 504, "Only MODE S is supported.").await;
                }
            }
            "STRU" => {
                let s = cmd_opt
                    .arg
                    .as_deref()
                    .unwrap_or("")
                    .trim()
                    .to_ascii_uppercase();
                if s == "F" {
                    let _ = send_reply(&mut writer, 200, "Structure F ok.").await;
                } else {
                    let _ = send_reply(&mut writer, 504, "Only STRU F is supported.").await;
                }
            }
            "ALLO" => {
                let _ = send_reply(&mut writer, 202, "ALLO command superfluous.").await;
            }
            "REST" => {
                let offset_res = cmd_opt
                    .arg
                    .as_deref()
                    .map(str::trim)
                    .unwrap_or("")
                    .parse::<u64>();
                match offset_res {
                    Ok(off) => {
                        machine.pending_rest_offset = Some(off);
                        let _ =
                            send_reply(&mut writer, 350, &format!("Restarting at {off}.")).await;
                    }
                    Err(_) => {
                        let _ = send_reply(&mut writer, 501, "Invalid REST offset.").await;
                    }
                }
            }
            "PASV" | "EPSV" => {
                let cur_limits = ctx.limits_rx.borrow().clone();
                if cmd_opt.verb == "PASV"
                    && matches!(local_ip, IpAddr::V6(v6) if v6.to_ipv4_mapped().is_none())
                    && cur_limits
                        .pasv_external_ip
                        .trim()
                        .parse::<Ipv4Addr>()
                        .is_err()
                {
                    let _ = send_reply(
                        &mut writer,
                        522,
                        "Network protocol not supported, use EPSV.",
                    )
                    .await;
                    continue;
                }

                let pasv_start = if cur_limits.pasv_port_min >= 1024 {
                    cur_limits.pasv_port_min as u16
                } else {
                    ctx.config.pasv_port_start
                };
                let pasv_end = if cur_limits.pasv_port_max >= u32::from(pasv_start)
                    && cur_limits.pasv_port_max <= 65_535
                {
                    cur_limits.pasv_port_max as u16
                } else {
                    ctx.config.pasv_port_end
                };

                match PassiveDataListener::bind_in_range(local_ip, pasv_start, pasv_end).await {
                    Ok(pasv) => {
                        let port = pasv.port;
                        pending_data = PendingDataChannel::Passive(pasv);
                        machine.state = SessionState::DataChannelReady;
                        if cmd_opt.verb == "EPSV" {
                            let _ = send_reply(
                                &mut writer,
                                229,
                                &format!("Entering Extended Passive Mode (|||{port}|)."),
                            )
                            .await;
                        } else {
                            let v4 = resolve_pasv_advertised_ipv4(local_ip, &cur_limits);
                            let line = format_pasv_reply(v4, port);
                            let _ = writer.write_all(format!("{line}\r\n").as_bytes()).await;
                        }
                    }
                    Err(_) => {
                        let _ =
                            send_reply(&mut writer, 425, "Cannot open passive data connection.")
                                .await;
                    }
                }
            }
            "PORT" | "EPRT" => {
                let arg = cmd_opt.arg.as_deref().unwrap_or("");
                let parsed = if cmd_opt.verb == "PORT" {
                    parse_port_arg(arg)
                } else {
                    parse_eprt_arg(arg)
                };

                let check_data_ip = ctx.limits_rx.borrow().check_data_connection_ip;
                match parsed {
                    Ok(addr) => {
                        if check_data_ip {
                            if let Err((code, msg)) =
                                validate_peer_ip(ctx.peer_addr.ip(), addr.ip())
                            {
                                let _ = send_reply(&mut writer, code, msg).await;
                                continue;
                            }
                        }
                        pending_data = PendingDataChannel::Active(addr);
                        machine.state = SessionState::DataChannelReady;
                        let _ = send_reply(&mut writer, 200, "Active data endpoint set.").await;
                    }
                    Err((code, msg)) => {
                        let _ = send_reply(&mut writer, code, msg).await;
                    }
                }
            }
            "ABOR" => {
                pending_data = PendingDataChannel::None;
                machine.state = SessionState::Authenticated;
                let _ = send_reply(&mut writer, 226, "Abort successful.").await;
            }
            "LIST" | "NLST" | "MLSD" => {
                if let Err((code, msg)) =
                    ensure_data_protection(machine.is_prot_p, machine.policy.require_prot_p)
                {
                    let _ = send_reply(&mut writer, code, msg).await;
                    continue;
                }
                let channel = std::mem::replace(&mut pending_data, PendingDataChannel::None);
                let target = cmd_opt.arg.clone().unwrap_or_else(|| String::from("."));
                let _ = send_reply(
                    &mut writer,
                    150,
                    "Opening data connection for directory list.",
                )
                .await;

                let cur_limits = ctx.limits_rx.borrow().clone();
                match open_data_stream(
                    channel,
                    ctx.peer_addr.ip(),
                    cur_limits.check_data_connection_ip,
                    ctx.tls_config.clone(),
                    machine.is_prot_p,
                )
                .await
                {
                    Ok(mut data_stream) => {
                        let token = machine.session_token.clone().unwrap_or_default();
                        let mut c = ctx.ipc.client();
                        match c
                            .list_directory(ListDirectoryRequest {
                                engine_id: ctx.ipc.engine_id.clone(),
                                session_token: token,
                                current_virtual_cwd: machine.current_virtual_cwd.clone(),
                                target_path: target,
                                batch_size: 128,
                            })
                            .await
                        {
                            Ok(resp) => {
                                let mut stream = resp.into_inner();
                                let mut failed = false;
                                while let Ok(Some(batch)) = stream.message().await {
                                    let code = batch
                                        .status
                                        .as_ref()
                                        .map(|s| error_code_from_i32(s.code))
                                        .unwrap_or(ErrorCode::InternalError);
                                    if code != ErrorCode::Ok {
                                        let (fc, fm) = error_code_to_ftp_reply(code);
                                        let _ = send_reply(&mut writer, fc, fm).await;
                                        failed = true;
                                        break;
                                    }
                                    for entry in batch.entries {
                                        if !cur_limits.show_hidden_files
                                            && entry.name.starts_with('.')
                                        {
                                            continue;
                                        }
                                        let line = match cmd_opt.verb.as_str() {
                                            "NLST" => format!("{}\r\n", entry.name),
                                            "MLSD" => format!(
                                                "{}\r\n",
                                                format_mlsx_entry(
                                                    &entry,
                                                    machine.pending_username.as_deref(),
                                                    None,
                                                )
                                            ),
                                            _ => format!(
                                                "{}\r\n",
                                                format_unix_list_entry(
                                                    &entry,
                                                    machine.pending_username.as_deref(),
                                                    None,
                                                )
                                            ),
                                        };
                                        if data_stream.write_all(line.as_bytes()).await.is_err() {
                                            failed = true;
                                            break;
                                        }
                                    }
                                    if batch.is_last || failed {
                                        break;
                                    }
                                }
                                let _ = data_stream.flush().await;
                                let _ = data_stream.shutdown().await;
                                if !failed {
                                    let _ =
                                        send_reply(&mut writer, 226, "Directory send OK.").await;
                                }
                            }
                            Err(_) => {
                                let _ =
                                    send_reply(&mut writer, 451, "Directory listing failed.").await;
                            }
                        }
                    }
                    Err((code, msg)) => {
                        let _ = send_reply(&mut writer, code, msg).await;
                    }
                }
                machine.state = SessionState::Authenticated;
            }
            "RETR" => {
                let Some(target) = cmd_opt.arg.clone() else {
                    let _ = send_reply(&mut writer, 501, "File path required.").await;
                    continue;
                };
                let channel = std::mem::replace(&mut pending_data, PendingDataChannel::None);
                let _ = send_reply(
                    &mut writer,
                    150,
                    "Opening data connection for file download.",
                )
                .await;

                let cur_limits = ctx.limits_rx.borrow().clone();
                match open_data_stream(
                    channel,
                    ctx.peer_addr.ip(),
                    cur_limits.check_data_connection_ip,
                    ctx.tls_config.clone(),
                    machine.is_prot_p,
                )
                .await
                {
                    Ok(data_stream) => {
                        let transfer_id = next_transfer_id();
                        let cancel = ctx.session_cancel.child_token();
                        ctx.registry
                            .register_transfer(transfer_id.clone(), cancel.clone())
                            .await;
                        ctx.metrics.active_transfers.fetch_add(1, Ordering::Relaxed);
                        machine.state = SessionState::Transferring;

                        let offset = machine.pending_rest_offset.take().unwrap_or(0) as i64;
                        let dl_limit = effective_bandwidth_bps(
                            machine.user_bandwidth_limit_bps,
                            cur_limits.global_download_speed_limit_kbps,
                        );
                        let req_ctx = TransferRequestContext {
                            session_token: machine.session_token.clone().unwrap_or_default(),
                            transfer_id: transfer_id.clone(),
                            current_virtual_cwd: machine.current_virtual_cwd.clone(),
                            target_path: target,
                            chunk_size_bytes: (cur_limits.chunk_size_bytes.max(65_536)) as usize,
                            bandwidth_limit_bps: dl_limit,
                        };

                        let res =
                            execute_download(&ctx.ipc, req_ctx, offset, data_stream, cancel).await;
                        ctx.registry.unregister_transfer(&transfer_id).await;
                        ctx.metrics.active_transfers.fetch_sub(1, Ordering::Relaxed);

                        match res {
                            Ok(bytes) => {
                                ctx.metrics
                                    .bytes_sent_total
                                    .fetch_add(bytes, Ordering::Relaxed);
                                let _ = send_reply(&mut writer, 226, "Transfer complete.").await;
                            }
                            Err(TransferError::Cancelled) => {
                                let mut c = ctx.ipc.client();
                                let _ = c
                                    .cancel_transfer(CancelTransferRequest {
                                        engine_id: ctx.ipc.engine_id.clone(),
                                        session_token: machine
                                            .session_token
                                            .clone()
                                            .unwrap_or_default(),
                                        transfer_id,
                                        reason: String::from("ABOR"),
                                    })
                                    .await;
                                let _ = send_reply(
                                    &mut writer,
                                    426,
                                    "Connection closed; transfer aborted.",
                                )
                                .await;
                            }
                            Err(TransferError::FtpError(code, msg)) => {
                                let _ = send_reply(&mut writer, code, msg).await;
                            }
                            Err(_) => {
                                let _ = send_reply(&mut writer, 451, "Transfer failed.").await;
                            }
                        }
                    }
                    Err((code, msg)) => {
                        let _ = send_reply(&mut writer, code, msg).await;
                    }
                }
                machine.state = SessionState::Authenticated;
            }
            "STOR" | "APPE" | "STOU" => {
                let target = cmd_opt.arg.clone().unwrap_or_else(next_transfer_id);
                let channel = std::mem::replace(&mut pending_data, PendingDataChannel::None);
                let _ = send_reply(&mut writer, 150, "Ok to send data.").await;

                let cur_limits = ctx.limits_rx.borrow().clone();
                match open_data_stream(
                    channel,
                    ctx.peer_addr.ip(),
                    cur_limits.check_data_connection_ip,
                    ctx.tls_config.clone(),
                    machine.is_prot_p,
                )
                .await
                {
                    Ok(data_stream) => {
                        let transfer_id = next_transfer_id();
                        let cancel = ctx.session_cancel.child_token();
                        ctx.registry
                            .register_transfer(transfer_id.clone(), cancel.clone())
                            .await;
                        ctx.metrics.active_transfers.fetch_add(1, Ordering::Relaxed);
                        machine.state = SessionState::Transferring;

                        let rest = machine.pending_rest_offset.take();
                        let mode = match cmd_opt.verb.as_str() {
                            "STOU" => WriteMode::CreateNew,
                            "APPE" => WriteMode::Append,
                            _ if rest.is_some() => WriteMode::Resume,
                            _ => WriteMode::Overwrite,
                        };

                        let ul_limit = effective_bandwidth_bps(
                            machine.user_bandwidth_limit_bps,
                            cur_limits.global_upload_speed_limit_kbps,
                        );
                        let req_ctx = TransferRequestContext {
                            session_token: machine.session_token.clone().unwrap_or_default(),
                            transfer_id: transfer_id.clone(),
                            current_virtual_cwd: machine.current_virtual_cwd.clone(),
                            target_path: target,
                            chunk_size_bytes: (cur_limits.chunk_size_bytes.max(65_536)) as usize,
                            bandwidth_limit_bps: ul_limit,
                        };

                        let res = execute_upload(
                            &ctx.ipc,
                            req_ctx,
                            mode,
                            rest.unwrap_or(0) as i64,
                            data_stream,
                            cancel,
                        )
                        .await;
                        ctx.registry.unregister_transfer(&transfer_id).await;
                        ctx.metrics.active_transfers.fetch_sub(1, Ordering::Relaxed);

                        match res {
                            Ok(entry) => {
                                ctx.metrics
                                    .bytes_received_total
                                    .fetch_add(entry.size_bytes.max(0) as u64, Ordering::Relaxed);
                                let _ = send_reply(&mut writer, 226, "Transfer complete.").await;
                            }
                            Err(TransferError::Cancelled) => {
                                let _ = send_reply(
                                    &mut writer,
                                    426,
                                    "Connection closed; transfer aborted.",
                                )
                                .await;
                            }
                            Err(TransferError::FtpError(code, msg)) => {
                                let _ = send_reply(&mut writer, code, msg).await;
                            }
                            Err(e) => {
                                warn!(error = %e, "Upload failed");
                                let _ = send_reply(&mut writer, 451, "Upload failed.").await;
                            }
                        }
                    }
                    Err((code, msg)) => {
                        let _ = send_reply(&mut writer, code, msg).await;
                    }
                }
                machine.state = SessionState::Authenticated;
            }
            _ => {
                let _ = send_reply(&mut writer, 502, "Command not implemented.").await;
            }
        }

        let arg_redacted = if cmd_opt.verb == "PASS" {
            String::from("********")
        } else {
            cmd_opt.arg.clone().unwrap_or_default()
        };
        let _ = ctx.event_tx.try_send(EngineEvent {
            engine_id: ctx.ipc.engine_id.clone(),
            sequence: TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed),
            occurred_at: None,
            payload: Some(
                crate::ipc::proto::v1::engine_event::Payload::SessionCommand(SessionCommandEvent {
                    session_token: machine.session_token.clone().unwrap_or_default(),
                    client_ip: ctx.peer_addr.ip().to_string(),
                    username: machine.pending_username.clone().unwrap_or_default(),
                    verb: cmd_opt.verb.clone(),
                    arg_redacted,
                    client_type: machine.client_type.clone(),
                    current_virtual_cwd: machine.current_virtual_cwd.clone(),
                }),
            ),
        });
        machine.on_command_completed(&cmd_opt.verb);
    }

    if let Some(token) = machine.session_token {
        ctx.registry.unregister_session(&token).await;
        let mut c = ctx.ipc.client();
        let _ = c
            .close_session(CloseSessionRequest {
                engine_id: ctx.ipc.engine_id.clone(),
                session_token: token,
                reason: String::from("DISCONNECT"),
            })
            .await;
    }
    ctx.metrics
        .active_connections
        .fetch_sub(1, Ordering::Relaxed);
    release_client_ip(&ctx.ip_tracker, ctx.peer_addr.ip());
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
fn emit_engine_log(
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
fn check_client_ip_policy(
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

/// [release_client_ip] クライアント切断時に IP 接続数トラッカーから該当 IP のカウントを減算・削除します。
///
/// # 引数
/// * `tracker` - IPアドレスごとの現在接続数を保持する共有マップ
/// * `ip` - 解放するクライアントのIPアドレス
///
/// # 注意点
/// カウントが 1 以下の場合はマップからエントリを削除します。`Mutex` がポイズン状態の場合は何もせず終了します。
fn release_client_ip(tracker: &Mutex<HashMap<IpAddr, usize>>, ip: IpAddr) {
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

/// [effective_bandwidth_bps] ユーザー別帯域制限とグローバル帯域制限から実効帯域上限（bytes/sec）を算出します。
///
/// # 引数
/// * `user_bps` - ユーザー個別の帯域制限（bytes/sec、0 は無制限）
/// * `global_kbps` - サーバー全体の帯域制限（KiB/sec、0 は無制限）
///
/// # 戻り値
/// 適用すべき実効帯域上限（bytes/sec）。双方が 0 の場合は無制限を表す `0`
///
/// # 注意点
/// 特になし。
fn effective_bandwidth_bps(user_bps: u64, global_kbps: u32) -> u64 {
    let global_bps = u64::from(global_kbps).saturating_mul(1024);
    match (user_bps, global_bps) {
        (0, 0) => 0,
        (u, 0) => u,
        (0, g) => g,
        (u, g) => u.min(g),
    }
}

/// [resolve_pasv_advertised_ipv4] PASV 応答でクライアントへ通知する IPv4 アドレスを決定します。
///
/// # 引数
/// * `local_ip` - 制御接続を受信したローカルソケットのIPアドレス
/// * `limits` - 外部通知IPおよびマルチIPデータ接続設定を含む実行時制限
///
/// # 戻り値
/// PASV 応答に埋め込む IPv4 アドレス
///
/// # 注意点
/// `pasv_external_ip`、`auto_multi_ip_data_connection` による `additional_server_ips` ローテーション、制御接続の `local_ip` の優先順で解決し、IPv6 の場合は IPv4射影アドレスまたは `127.0.0.1` にフォールバックします。
fn resolve_pasv_advertised_ipv4(local_ip: IpAddr, limits: &RuntimeLimits) -> Ipv4Addr {
    if let Ok(ext_ip) = limits.pasv_external_ip.trim().parse::<Ipv4Addr>() {
        return ext_ip;
    }

    if limits.auto_multi_ip_data_connection && !limits.additional_server_ips.is_empty() {
        let idx = (TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed) as usize)
            % limits.additional_server_ips.len();
        if let Ok(add_ip) = limits.additional_server_ips[idx].trim().parse::<Ipv4Addr>() {
            return add_ip;
        }
    }

    match local_ip {
        IpAddr::V4(ip) => ip,
        IpAddr::V6(v6) => v6.to_ipv4_mapped().unwrap_or(Ipv4Addr::LOCALHOST),
    }
}

/// [handle_cwd] CWD/CDUP 系コマンドを IPC 経由で認可検証し、カレント仮想ディレクトリを更新して応答を返します。
///
/// # 引数
/// * `ipc` - VFS認可問い合わせに使用する IPC クライアント
/// * `machine` - カレントディレクトリを更新するセッション状態機械
/// * `writer` - FTP応答を書き込む制御ストリームの書き込み側
/// * `target` - 移動先の仮想パス文字列
///
/// # 注意点
/// 特になし。
async fn handle_cwd(
    ipc: &IpcClient,
    machine: &mut SessionMachine,
    writer: &mut WriteHalf<ControlStream>,
    target: &str,
) {
    let token = machine.session_token.clone().unwrap_or_default();
    let mut c = ipc.client();
    match c
        .authorize_path(AuthorizePathRequest {
            engine_id: ipc.engine_id.clone(),
            session_token: token,
            current_virtual_cwd: machine.current_virtual_cwd.clone(),
            target_path: target.to_string(),
            operation: PathOperation::Stat as i32,
        })
        .await
    {
        Ok(resp) => {
            let inner = resp.into_inner();
            let code = inner
                .status
                .as_ref()
                .map(|s| error_code_from_i32(s.code))
                .unwrap_or(ErrorCode::InternalError);
            if code == ErrorCode::Ok && inner.is_allowed {
                machine.current_virtual_cwd = inner.normalized_virtual_path;
                let _ = send_reply(writer, 250, "Directory successfully changed.").await;
            } else {
                let (fc, fm) = error_code_to_ftp_reply(code);
                let _ = send_reply(writer, fc, fm).await;
            }
        }
        Err(_) => {
            let _ = send_reply(writer, 451, "Storage request failed.").await;
        }
    }
}

/// [open_data_stream] 準備済みのデータチャネル情報から実際の平文または TLS データストリームを確立します。
///
/// # 引数
/// * `channel` - PASV待機リスナーまたは PORT/EPRT 接続先を示す待機チャネル
/// * `expected_client_ip` - IP検証時に照合する制御接続元のクライアントIPアドレス
/// * `verify_client_ip` - データ接続元/先IPが制御接続元と一致するか検証するかどうか
/// * `tls_config` - PROT P 有効時に使用するサーバーTLS設定
/// * `use_tls` - データチャネルに TLS 暗号化を適用するかどうか
///
/// # 戻り値
/// * `Ok(DataStream)` - 確立されたデータ転送用ストリーム
/// * `Err((u16, &'static str))` - チャネル未準備、IP検証失敗、TCP接続失敗、またはTLSハンドシェイク失敗時のFTP応答コードとメッセージ
///
/// # 注意点
/// 特になし。
async fn open_data_stream(
    channel: PendingDataChannel,
    expected_client_ip: IpAddr,
    verify_client_ip: bool,
    tls_config: Option<Arc<ServerConfig>>,
    use_tls: bool,
) -> Result<DataStream, (u16, &'static str)> {
    match channel {
        PendingDataChannel::Passive(listener) => {
            listener
                .accept_verified(expected_client_ip, verify_client_ip, tls_config, use_tls)
                .await
        }
        PendingDataChannel::Active(addr) => {
            if verify_client_ip {
                validate_peer_ip(expected_client_ip, addr.ip())?;
            }
            let stream = TcpStream::connect(addr)
                .await
                .map_err(|_| (425, "Cannot open active data connection."))?;
            if use_tls {
                let cfg = tls_config.ok_or((425, "TLS configuration missing."))?;
                let acceptor = create_tls_acceptor(cfg);
                let mut tls = acceptor
                    .accept(stream)
                    .await
                    .map_err(|_| (425, "TLS handshake failed on active data connection."))?;
                let _ = tls.flush().await;
                Ok(DataStream::Tls(Box::new(tls)))
            } else {
                Ok(DataStream::Plain(stream))
            }
        }
        PendingDataChannel::None => Err((425, "Use PORT or PASV first.")),
    }
}

/// [send_reply] FTP 制御応答行（`<code> <message>\r\n`）を組み立てて送信・フラッシュします。
///
/// # 引数
/// * `writer` - 制御ストリームの書き込み側
/// * `code` - 3桁の FTP 応答コード
/// * `message` - 応答テキストメッセージ
///
/// # 戻り値
/// * `Ok(())` - 書き込みおよびフラッシュが正常完了した場合
/// * `Err(std::io::Error)` - ソケットへの書き込みまたはフラッシュで I/O エラーが発生した場合
///
/// # 注意点
/// 特になし。
async fn send_reply(
    writer: &mut WriteHalf<ControlStream>,
    code: u16,
    message: &str,
) -> std::io::Result<()> {
    let line = format!("{code} {message}\r\n");
    writer.write_all(line.as_bytes()).await?;
    writer.flush().await
}

/// [build_feat_response] FTP FEAT コマンドに対するサポート機能および MLST ファクト一覧応答を生成します。
///
/// # 戻り値
/// `211-Features:` で始まり `211 End\r\n` で終わる CRLF 区切り応答文字列を返します。
///
/// # 注意点
/// `MLST` 行のファクト宣言は `format_mlsx_entry` が実際に出力するファクト群と厳密に一致させています。
pub(crate) fn build_feat_response() -> &'static str {
    "211-Features:\r\n UTF8\r\n MLST type*;size*;modify*;perm*;UNIX.mode*;UNIX.owner*;UNIX.group*;\r\n SIZE\r\n MDTM\r\n REST STREAM\r\n EPSV\r\n PASV\r\n AUTH TLS\r\n PBSZ\r\n PROT\r\n211 End\r\n"
}

/// [unix_seconds_to_utc_ymdhms] UNIX エポック秒（UTC）をグレゴリオ暦の (年, 月, 日, 時, 分, 秒) へ変換します。
///
/// # 引数
/// * `seconds` - 1970-01-01T00:00:00Z からの経過秒数
///
/// # 戻り値
/// 年が 1970〜9999 の範囲に収まる場合は `Some((year, month, day, hour, minute, second))`、範囲外は `None`。
///
/// # 注意点
/// 外部クレートへ依存せず純粋な整数演算のみで変換を行います。
fn unix_seconds_to_utc_ymdhms(seconds: i64) -> Option<(i32, u32, u32, u32, u32, u32)> {
    if seconds < 0 {
        return None;
    }

    let days = seconds.div_euclid(86_400);
    let rem = seconds.rem_euclid(86_400) as u32;
    let hour = rem / 3_600;
    let minute = (rem % 3_600) / 60;
    let second = rem % 60;

    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = (z - era * 146_097) as u64;
    let yoe = (doe - doe / 1_460 + doe / 36_524 - doe / 146_096) / 365;
    let y = (yoe as i64) + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let month = (if mp < 10 { mp + 3 } else { mp - 9 }) as u32;
    let year = (y + if month <= 2 { 1 } else { 0 }) as i32;

    if !(1970..=9999).contains(&year) {
        return None;
    }

    Some((year, month, day, hour, minute, second))
}

/// [format_rfc3659_modify] Protobuf Timestamp を RFC 3659 準拠の 14 桁 UTC 文字列 (`YYYYMMDDHHMMSS`) へ変換します。
///
/// # 引数
/// * `ts` - 変換元のタイムスタンプ（`None` または無効日時時はフォールバック使用）
///
/// # 戻り値
/// 14 桁数値の UTC 時刻文字列（取得不能時は `"19700101000000"`）。
///
/// # 注意点
/// RFC 3659 準拠のためハイフンやコロン等の区切り文字は一切含めません。
pub(crate) fn format_rfc3659_modify(ts: Option<&prost_types::Timestamp>) -> String {
    let Some(t) = ts else {
        return String::from("19700101000000");
    };
    if t.seconds <= 0 {
        return String::from("19700101000000");
    }

    match unix_seconds_to_utc_ymdhms(t.seconds) {
        Some((y, m, d, hh, mm, ss)) => format!("{y:04}{m:02}{d:02}{hh:02}{mm:02}{ss:02}"),
        None => String::from("19700101000000"),
    }
}

/// [sanitize_fact_token] MLSD/LIST で区切り文字崩れを防ぐため所有者名・グループ名を安全な文字列へ整形します。
///
/// # 引数
/// * `raw` - 元の文字列
///
/// # 戻り値
/// トリムおよび禁止文字置換済みの文字列。空の場合は `None`。
///
/// # 注意点
/// 空白・セミコロン・改行文字をアンダースコア `_` へ置換します。
fn sanitize_fact_token(raw: &str) -> Option<String> {
    let trimmed = raw.trim();
    if trimmed.is_empty() {
        return None;
    }

    let cleaned: String = trimmed
        .chars()
        .map(|c| match c {
            ' ' | '\t' | ';' | '\r' | '\n' => '_',
            other => other,
        })
        .collect();
    Some(cleaned)
}

/// [resolve_owner_group] VfsEntry およびログインセッション情報から `UNIX.owner` / `UNIX.group` 表示名を解決します。
///
/// # 引数
/// * `entry` - VFS エントリ情報
/// * `fallback_owner` - エントリ所有者空時のフォールバックユーザー名
/// * `fallback_group` - エントリグループ空時のフォールバックグループ名
///
/// # 戻り値
/// `(owner, group)` のタプルを返します（最終フォールバックは `("jinrai", "ftp")`）。
///
/// # 注意点
/// 特になし。
fn resolve_owner_group(
    entry: &VfsEntry,
    fallback_owner: Option<&str>,
    fallback_group: Option<&str>,
) -> (String, String) {
    let owner = sanitize_fact_token(&entry.owner_name)
        .or_else(|| fallback_owner.and_then(sanitize_fact_token))
        .unwrap_or_else(|| String::from("jinrai"));
    let group = sanitize_fact_token(&entry.group_name)
        .or_else(|| fallback_group.and_then(sanitize_fact_token))
        .unwrap_or_else(|| String::from("ftp"));
    (owner, group)
}

/// [resolve_entry_permissions] VfsEntry の権限情報から RFC 3659 `perm`・`UNIX.mode`・UNIX `ls -l` モード文字列を算出します。
///
/// # 引数
/// * `entry` - VFS エントリ情報
///
/// # 戻り値
/// `(perm_string, unix_mode_octal, ls_mode_string)` のタプルを返します。
///
/// # 注意点
/// C# Host が上位ビット (`0x8000_0000`) へ実効 `VfsPermission` ビットマスクを付与している場合は個別操作権限文字を精密生成し、未付与時は下位 POSIX モードの書き込みビットから生成します。
fn resolve_entry_permissions(entry: &VfsEntry) -> (String, &'static str, &'static str) {
    let dp = entry.display_permissions;
    if (dp & 0x8000_0000) != 0 {
        let mask = (dp >> 16) & 0x3F;
        let can_read = (mask & 1) != 0;
        let can_list = (mask & 2) != 0;
        let can_write = (mask & 4) != 0;
        let can_delete = (mask & 8) != 0;
        let can_rename = (mask & 16) != 0;
        let can_create_dir = (mask & 32) != 0;

        if entry.is_directory {
            let mut perm = String::with_capacity(7);
            if can_write {
                perm.push('c');
            }
            if can_delete {
                perm.push('d');
            }
            if can_list || can_read {
                perm.push('e');
            }
            if can_rename {
                perm.push('f');
            }
            if can_list {
                perm.push('l');
            }
            if can_create_dir {
                perm.push('m');
            }
            if can_delete {
                perm.push('p');
            }
            if perm.is_empty() {
                perm.push('e');
            }
            let writable = can_write || can_create_dir || can_delete;
            let (octal, ls_mode) = if writable {
                ("0755", "drwxr-xr-x")
            } else {
                ("0555", "dr-xr-xr-x")
            };
            (perm, octal, ls_mode)
        } else {
            let mut perm = String::with_capacity(5);
            if can_write {
                perm.push('a');
            }
            if can_delete {
                perm.push('d');
            }
            if can_rename {
                perm.push('f');
            }
            if can_read {
                perm.push('r');
            }
            if can_write {
                perm.push('w');
            }
            if perm.is_empty() {
                perm.push('r');
            }
            let writable = can_write || can_delete;
            let (octal, ls_mode) = if writable {
                ("0644", "-rw-r--r--")
            } else {
                ("0444", "-r--r--r--")
            };
            (perm, octal, ls_mode)
        }
    } else {
        let mode = dp & 0x0FFF;
        let writable = (mode & 0o200) != 0;
        if entry.is_directory {
            if writable {
                (String::from("cdeflmp"), "0755", "drwxr-xr-x")
            } else {
                (String::from("el"), "0555", "dr-xr-xr-x")
            }
        } else if writable {
            (String::from("adfrw"), "0644", "-rw-r--r--")
        } else {
            (String::from("r"), "0444", "-r--r--r--")
        }
    }
}

/// [format_unix_list_entry] VfsEntry を現在 UTC 時刻基準の LIST コマンド向け UNIX `ls -l` 形式1行文字列に整形します。
///
/// # 引数
/// * `entry` - 整形対象の仮想ファイルシステムエントリ情報
/// * `fallback_owner` - エントリ所有者空時のフォールバックユーザー名
/// * `fallback_group` - エントリグループ空時のフォールバックグループ名
///
/// # 戻り値
/// UNIX `ls -l` 互換形式のファイル一覧行文字列（末尾改行なし）。
///
/// # 注意点
/// システム時刻は `SystemTime::now()` を使用し、取得失敗時は 0 秒へフォールバックします。
pub(crate) fn format_unix_list_entry(
    entry: &VfsEntry,
    fallback_owner: Option<&str>,
    fallback_group: Option<&str>,
) -> String {
    let now_secs = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs() as i64)
        .unwrap_or(0);
    format_unix_list_entry_at(entry, fallback_owner, fallback_group, now_secs)
}

/// [format_unix_list_entry_at] 指定基準時刻（UTC 秒）を用いて VfsEntry を UNIX `ls -l` 形式文字列へ整形します。
///
/// # 引数
/// * `entry` - 整形対象の仮想ファイルシステムエントリ情報
/// * `fallback_owner` - エントリ所有者空時のフォールバックユーザー名
/// * `fallback_group` - エントリグループ空時のフォールバックグループ名
/// * `now_unix_secs` - 6 ヶ月判定の基準となる現在時刻（UTC エポック秒）
///
/// # 戻り値
/// UNIX `ls -l` 互換形式の1行文字列（例：`-rw-r--r-- 1 alice ftp 329836349 Dec 06 05:30 sample.rar`）。
///
/// # 注意点
/// 現在時刻から 6 ヶ月（180 日）以内は `MMM DD HH:MM`、6 ヶ月超は `MMM DD  YYYY` 形式で出力します。
pub(crate) fn format_unix_list_entry_at(
    entry: &VfsEntry,
    fallback_owner: Option<&str>,
    fallback_group: Option<&str>,
    now_unix_secs: i64,
) -> String {
    const MONTHS: [&str; 12] = [
        "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec",
    ];
    const SIX_MONTHS_SECS: i64 = 180 * 86_400;

    let (_, _, ls_mode) = resolve_entry_permissions(entry);
    let (owner, group) = resolve_owner_group(entry, fallback_owner, fallback_group);
    let size = if entry.is_directory {
        0
    } else {
        entry.size_bytes.max(0)
    };

    let ts_secs = entry.modified_at.as_ref().map(|t| t.seconds).unwrap_or(0);
    let date_str = match if ts_secs > 0 {
        unix_seconds_to_utc_ymdhms(ts_secs)
    } else {
        None
    } {
        Some((year, month, day, hour, minute, _)) => {
            let month_name = MONTHS
                .get((month.saturating_sub(1)) as usize)
                .copied()
                .unwrap_or("Jan");
            let diff = now_unix_secs.saturating_sub(ts_secs);
            if (0..=SIX_MONTHS_SECS).contains(&diff)
                || (ts_secs > now_unix_secs && ts_secs.saturating_sub(now_unix_secs) <= 3_600)
            {
                format!("{month_name} {day:02} {hour:02}:{minute:02}")
            } else {
                format!("{month_name} {day:02}  {year:04}")
            }
        }
        None => String::from("Jan 01  1970"),
    };

    format!(
        "{ls_mode} 1 {owner} {group} {size} {date_str} {}",
        entry.name
    )
}

/// [format_mlsx_entry] VfsEntry を MLST/MLSD コマンド向けの RFC 3659 ファクト形式文字列に整形します。
///
/// # 引数
/// * `entry` - 整形対象の仮想ファイルシステムエントリ情報
/// * `fallback_owner` - エントリ所有者空時のフォールバックユーザー名
/// * `fallback_group` - エントリグループ空時のフォールバックグループ名
///
/// # 戻り値
/// `type=...;modify=...;perm=...;UNIX.mode=...;UNIX.owner=...;UNIX.group=...; <名前>` 形式文字列（末尾改行なし）。
///
/// # 注意点
/// ファイルエントリは `size` ファクトを含み、ディレクトリは `dir`（`.` は `cdir`、`..` は `pdir`）として出力します。
pub(crate) fn format_mlsx_entry(
    entry: &VfsEntry,
    fallback_owner: Option<&str>,
    fallback_group: Option<&str>,
) -> String {
    let kind = if entry.is_directory {
        match entry.name.as_str() {
            "." => "cdir",
            ".." => "pdir",
            _ => "dir",
        }
    } else {
        "file"
    };
    let modify = format_rfc3659_modify(entry.modified_at.as_ref());
    let (perm, unix_mode, _) = resolve_entry_permissions(entry);
    let (owner, group) = resolve_owner_group(entry, fallback_owner, fallback_group);

    if entry.is_directory {
        format!(
            "type={kind};modify={modify};perm={perm};UNIX.mode={unix_mode};UNIX.owner={owner};UNIX.group={group}; {}",
            entry.name
        )
    } else {
        let size = entry.size_bytes.max(0);
        format!(
            "type={kind};size={size};modify={modify};perm={perm};UNIX.mode={unix_mode};UNIX.owner={owner};UNIX.group={group}; {}",
            entry.name
        )
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// [make_ts] テスト用に秒数指定の Prost Timestamp を生成します。
    fn make_ts(seconds: i64) -> Option<prost_types::Timestamp> {
        Some(prost_types::Timestamp { seconds, nanos: 0 })
    }

    /// [pack_effective_perms] C# Host と同一のビット形式で実効権限と POSIX モードをパックします。
    fn pack_effective_perms(is_dir: bool, mask: u32) -> u32 {
        let can_write = (mask & 4) != 0;
        let can_del = (mask & 8) != 0;
        let can_mkdir = (mask & 32) != 0;
        let writable = if is_dir {
            can_write || can_mkdir || can_del
        } else {
            can_write || can_del
        };
        let posix = if is_dir {
            if writable {
                0o755
            } else {
                0o555
            }
        } else if writable {
            0o644
        } else {
            0o444
        };
        0x8000_0000 | ((mask & 0x3F) << 16) | posix
    }

    /// [test_mlsd_file_and_dir_writable_and_readonly] MLSD/MLST ファクト（type/size/modify/perm/UNIX.mode/owner/group）と権限差を検証します。
    #[test]
    fn test_mlsd_file_and_dir_writable_and_readonly() {
        // 2026-12-06T05:30:15Z
        let ts_2026_12_06 = 1_796_535_015;
        let full_mask = 1 | 2 | 4 | 8 | 16 | 32;
        let ro_mask = 1 | 2;

        let file_entry = VfsEntry {
            name: String::from("sample.rar"),
            virtual_path: String::from("/sample.rar"),
            is_directory: false,
            size_bytes: 329_836_349,
            modified_at: make_ts(ts_2026_12_06),
            display_permissions: pack_effective_perms(false, full_mask),
            owner_name: String::from("alice"),
            group_name: String::from("ftp"),
        };
        assert_eq!(
            format_mlsx_entry(&file_entry, None, None),
            "type=file;size=329836349;modify=20261206053015;perm=adfrw;UNIX.mode=0644;UNIX.owner=alice;UNIX.group=ftp; sample.rar"
        );

        let dir_entry = VfsEntry {
            name: String::from("incoming"),
            virtual_path: String::from("/incoming"),
            is_directory: true,
            size_bytes: 0,
            modified_at: make_ts(ts_2026_12_06),
            display_permissions: pack_effective_perms(true, full_mask),
            owner_name: String::from("alice"),
            group_name: String::from("ftp"),
        };
        assert_eq!(
            format_mlsx_entry(&dir_entry, None, None),
            "type=dir;modify=20261206053015;perm=cdeflmp;UNIX.mode=0755;UNIX.owner=alice;UNIX.group=ftp; incoming"
        );

        // 読み取り専用 VFS (ファイル・ディレクトリ) とタイムスタンプ/所有者フォールバック検証
        let ro_file = VfsEntry {
            name: String::from("readme.txt"),
            virtual_path: String::from("/readme.txt"),
            is_directory: false,
            size_bytes: 128,
            modified_at: None,
            display_permissions: pack_effective_perms(false, ro_mask),
            owner_name: String::new(),
            group_name: String::new(),
        };
        assert_eq!(
            format_mlsx_entry(&ro_file, Some("bob"), Some("staff")),
            "type=file;size=128;modify=19700101000000;perm=r;UNIX.mode=0444;UNIX.owner=bob;UNIX.group=staff; readme.txt"
        );

        let ro_dir = VfsEntry {
            name: String::from("readonly"),
            virtual_path: String::from("/readonly"),
            is_directory: true,
            size_bytes: 0,
            modified_at: make_ts(ts_2026_12_06),
            display_permissions: pack_effective_perms(true, ro_mask),
            owner_name: String::new(),
            group_name: String::new(),
        };
        assert_eq!(
            format_mlsx_entry(&ro_dir, None, None),
            "type=dir;modify=20261206053015;perm=el;UNIX.mode=0555;UNIX.owner=jinrai;UNIX.group=ftp; readonly"
        );

        let cur_dir = VfsEntry {
            name: String::from("."),
            virtual_path: String::from("/"),
            is_directory: true,
            size_bytes: 0,
            modified_at: make_ts(ts_2026_12_06),
            display_permissions: pack_effective_perms(true, ro_mask),
            owner_name: String::from("alice"),
            group_name: String::from("ftp"),
        };
        assert!(format_mlsx_entry(&cur_dir, None, None).starts_with("type=cdir;"));
    }

    /// [test_unix_list_format_recent_and_old_dates_and_modes] UNIX ls -l 互換出力の 6 ヶ月以内/超日付表記および権限文字列を検証します。
    #[test]
    fn test_unix_list_format_recent_and_old_dates_and_modes() {
        let ts_2026_12_06 = 1_796_535_015; // 2026-12-06 05:30:15 UTC
        let now_2026_12_06_later = ts_2026_12_06 + 3_600;
        let full_mask = 1 | 2 | 4 | 8 | 16 | 32;
        let ro_mask = 1 | 2;

        let file_entry = VfsEntry {
            name: String::from("sample.rar"),
            virtual_path: String::from("/sample.rar"),
            is_directory: false,
            size_bytes: 329_836_349,
            modified_at: make_ts(ts_2026_12_06),
            display_permissions: pack_effective_perms(false, full_mask),
            owner_name: String::from("alice"),
            group_name: String::from("ftp"),
        };
        assert_eq!(
            format_unix_list_entry_at(&file_entry, None, None, now_2026_12_06_later),
            "-rw-r--r-- 1 alice ftp 329836349 Dec 06 05:30 sample.rar"
        );

        // 6 ヶ月以上前 (2024-12-06 05:30:15 UTC = 1733463015)
        let ts_2024_12_06 = 1_733_463_015;
        let old_dir = VfsEntry {
            name: String::from("archive"),
            virtual_path: String::from("/archive"),
            is_directory: true,
            size_bytes: 0,
            modified_at: make_ts(ts_2024_12_06),
            display_permissions: pack_effective_perms(true, ro_mask),
            owner_name: String::from("alice"),
            group_name: String::from("ftp"),
        };
        assert_eq!(
            format_unix_list_entry_at(&old_dir, None, None, now_2026_12_06_later),
            "dr-xr-xr-x 1 alice ftp 0 Dec 06  2024 archive"
        );

        let rw_dir = VfsEntry {
            display_permissions: pack_effective_perms(true, full_mask),
            modified_at: make_ts(ts_2026_12_06),
            ..old_dir
        };
        assert!(
            format_unix_list_entry_at(&rw_dir, None, None, now_2026_12_06_later)
                .starts_with("drwxr-xr-x 1 alice ftp 0 Dec 06 05:30 archive")
        );

        let ro_file = VfsEntry {
            display_permissions: pack_effective_perms(false, ro_mask),
            ..file_entry
        };
        assert!(
            format_unix_list_entry_at(&ro_file, None, None, now_2026_12_06_later)
                .starts_with("-r--r--r-- 1 alice ftp 329836349 Dec 06 05:30 sample.rar")
        );
    }

    /// [test_feat_response_declares_mlst_facts] FEAT 応答内の MLST ファクト宣言行が RFC 3659 出力仕様と一致することを検証します。
    #[test]
    fn test_feat_response_declares_mlst_facts() {
        let feat = build_feat_response();
        assert!(feat
            .contains(" MLST type*;size*;modify*;perm*;UNIX.mode*;UNIX.owner*;UNIX.group*;\r\n"));
        assert!(feat.ends_with("211 End\r\n"));
    }
}
