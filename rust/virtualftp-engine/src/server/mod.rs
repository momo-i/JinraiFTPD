use rustls::ServerConfig;
use std::collections::HashMap;
use std::net::{IpAddr, Ipv4Addr, SocketAddr};
use std::pin::Pin;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::task::{Context, Poll};
use std::time::Duration;
use thiserror::Error;
use tokio::io::{AsyncRead, AsyncWrite, AsyncWriteExt, WriteHalf};
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::{mpsc, watch, Semaphore};
use tokio_rustls::server::TlsStream;
use tokio_util::sync::CancellationToken;
use tracing::{info, warn};

use crate::connection::{
    format_pasv_reply, parse_eprt_arg, parse_port_arg, validate_peer_ip, DataStream,
    PassiveDataListener,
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

#[derive(Debug, Error)]
pub enum ServerError {
    #[error("engine shutdown requested")]
    Shutdown,
    #[error("IPC initialization failed: {0}")]
    IpcInit(String),
    #[error("listener bind failed: {0}")]
    Bind(String),
}

#[derive(Debug, Clone)]
pub struct EngineConfig {
    pub engine_id: String,
    pub engine_version: String,
    pub ipc_endpoint: IpcEndpoint,
    pub control_bind_addr: SocketAddr,
    pub implicit_tls_bind_addr: Option<SocketAddr>,
    pub pasv_port_start: u16,
    pub pasv_port_end: u16,
    pub security_policy: SessionSecurityPolicy,
}

impl Default for EngineConfig {
    fn default() -> Self {
        Self {
            engine_id: String::from("engine-01"),
            engine_version: String::from(env!("CARGO_PKG_VERSION")),
            ipc_endpoint: IpcEndpoint::default(),
            control_bind_addr: SocketAddr::from(([0, 0, 0, 0], 2121)),
            implicit_tls_bind_addr: None,
            pasv_port_start: 50000,
            pasv_port_end: 50100,
            security_policy: SessionSecurityPolicy::default(),
        }
    }
}

pub struct ServerLifecycle {
    shutdown_token: CancellationToken,
}

impl ServerLifecycle {
    pub fn new() -> Self {
        Self {
            shutdown_token: CancellationToken::new(),
        }
    }

    pub fn shutdown_token(&self) -> CancellationToken {
        self.shutdown_token.clone()
    }
}

impl Default for ServerLifecycle {
    fn default() -> Self {
        Self::new()
    }
}

enum ControlStream {
    Plain(TcpStream),
    Tls(Box<TlsStream<TcpStream>>),
}

impl AsyncRead for ControlStream {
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

    fn poll_flush(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            ControlStream::Plain(s) => Pin::new(s).poll_flush(cx),
            ControlStream::Tls(s) => Pin::new(s).poll_flush(cx),
        }
    }

    fn poll_shutdown(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            ControlStream::Plain(s) => Pin::new(s).poll_shutdown(cx),
            ControlStream::Tls(s) => Pin::new(s).poll_shutdown(cx),
        }
    }
}

enum PendingDataChannel {
    None,
    Passive(PassiveDataListener),
    Active(SocketAddr),
}

pub struct FtpServer {
    config: EngineConfig,
    shared_tls_config: Option<Arc<ServerConfig>>,
    lifecycle: ServerLifecycle,
    registry: SessionRegistry,
    metrics: Arc<EngineMetrics>,
}

impl FtpServer {
    pub fn new(config: EngineConfig, shared_tls_config: Option<Arc<ServerConfig>>) -> Self {
        Self {
            config,
            shared_tls_config,
            lifecycle: ServerLifecycle::new(),
            registry: SessionRegistry::new(),
            metrics: Arc::new(EngineMetrics::default()),
        }
    }

    pub fn shutdown_token(&self) -> CancellationToken {
        self.lifecycle.shutdown_token()
    }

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

        let listener = match TcpListener::bind(self.config.control_bind_addr).await {
            Ok(l) => {
                info!(addr = %self.config.control_bind_addr, "FTP/FTPS control listener bound successfully");
                l
            }
            Err(e) => {
                tracing::error!(addr = %self.config.control_bind_addr, error = %e, "Failed to bind FTP/FTPS control listener");
                emit_engine_log(
                    &event_tx,
                    &self.config.engine_id,
                    "FATAL",
                    "LISTENER",
                    format!("Failed to bind FTP/FTPS control listener on {}: {e}", self.config.control_bind_addr),
                );
                return Err(ServerError::Bind(e.to_string()));
            }
        };

        let implicit_listener = match self.config.implicit_tls_bind_addr {
            Some(addr) => Some(
                TcpListener::bind(addr)
                    .await
                    .map_err(|e| ServerError::Bind(e.to_string()))?,
            ),
            None => None,
        };

        let max_conns = (initial_limits.max_connections as usize).max(1);
        let conn_semaphore = Arc::new(Semaphore::new(max_conns));
        let ip_tracker = Arc::new(Mutex::new(HashMap::<IpAddr, usize>::new()));
        let shared_config = Arc::new(self.config);

        if let Some(imp_listener) = implicit_listener {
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
            tokio::spawn(async move {
                loop {
                    tokio::select! {
                        _ = imp_shutdown.cancelled() => break,
                        res = imp_listener.accept() => {
                            if let Ok((stream, peer_addr)) = res {
                                let cur_limits = imp_limits_rx.borrow().clone();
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
                        }
                    }
                }
            });
        }

        loop {
            tokio::select! {
                _ = shutdown.cancelled() => {
                    info!("FTP server shutting down gracefully");
                    break;
                }
                accept_res = listener.accept() => {
                    match accept_res {
                        Ok((stream, peer_addr)) => {
                            let cur_limits = limits_rx.borrow().clone();
                            if !check_client_ip_policy(&ip_tracker, peer_addr.ip(), &cur_limits) {
                                let mut s = stream;
                                let _ = s.write_all(b"421 Connection rejected by IP or per-IP limit policy.\r\n").await;
                                continue;
                            }

                            let permit = match conn_semaphore.clone().try_acquire_owned() {
                                Ok(p) => p,
                                Err(_) => {
                                    release_client_ip(&ip_tracker, peer_addr.ip());
                                    let mut s = stream;
                                    let _ = s.write_all(b"421 Too many connections, try again later.\r\n").await;
                                    continue;
                                }
                            };

                            if !ipc.is_healthy() {
                                release_client_ip(&ip_tracker, peer_addr.ip());
                                let mut s = stream;
                                let _ = s.write_all(b"421 Service not available.\r\n").await;
                                drop(permit);
                                continue;
                            }

                            let conn_ctx = ConnectionContext {
                                ipc: ipc.clone(),
                                config: shared_config.clone(),
                                limits_rx: limits_rx.clone(),
                                event_tx: event_tx.clone(),
                                tls_config: self.shared_tls_config.clone(),
                                registry: self.registry.clone(),
                                metrics: self.metrics.clone(),
                                ip_tracker: ip_tracker.clone(),
                                session_cancel: shutdown.child_token(),
                                peer_addr,
                                is_implicit_tls: false,
                            };

                            tokio::spawn(async move {
                                let _permit = permit;
                                handle_control_connection(stream, conn_ctx).await;
                            });
                        }
                        Err(e) => {
                            warn!(error = %e, "Control listener accept error");
                        }
                    }
                }
            }
        }

        Ok(())
    }
}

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

fn next_transfer_id() -> String {
    let seq = TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed);
    format!("tx-{seq}")
}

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
        "VirtualFTP Server"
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
                                    format!("Explicit AUTH TLS handshake succeeded for {}", ctx.peer_addr),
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
                                    format!("Explicit AUTH TLS handshake failed for {}: {e}", ctx.peer_addr),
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
                let feat = "211-Features:\r\n UTF8\r\n MLST type*;size*;modify*;perm*;\r\n SIZE\r\n MDTM\r\n REST STREAM\r\n EPSV\r\n PASV\r\n AUTH TLS\r\n PBSZ\r\n PROT\r\n211 End\r\n";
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
                let _ = send_reply(&mut writer, 214, "VirtualFTP commands supported.").await;
            }
            "STAT" => {
                let _ = send_reply(&mut writer, 211, "VirtualFTP server status OK.").await;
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
                                        let ts = entry.modified_at.map(|t| t.seconds).unwrap_or(0);
                                        let _ =
                                            send_reply(&mut writer, 213, &format!("{ts}")).await;
                                    }
                                    _ => {
                                        let fact = format_mlsx_entry(&entry);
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
                            if let Err((code, msg)) = validate_peer_ip(ctx.peer_addr.ip(), addr.ip()) {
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
                                        if !cur_limits.show_hidden_files && entry.name.starts_with('.') {
                                            continue;
                                        }
                                        let line = match cmd_opt.verb.as_str() {
                                            "NLST" => format!("{}\r\n", entry.name),
                                            "MLSD" => format!("{}\r\n", format_mlsx_entry(&entry)),
                                            _ => format!("{}\r\n", format_unix_list_entry(&entry)),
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

fn shared_config_id_helper(id: &str) -> String {
    id.to_string()
}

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

fn effective_bandwidth_bps(user_bps: u64, global_kbps: u32) -> u64 {
    let global_bps = u64::from(global_kbps).saturating_mul(1024);
    match (user_bps, global_bps) {
        (0, 0) => 0,
        (u, 0) => u,
        (0, g) => g,
        (u, g) => u.min(g),
    }
}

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

async fn send_reply(
    writer: &mut WriteHalf<ControlStream>,
    code: u16,
    message: &str,
) -> std::io::Result<()> {
    let line = format!("{code} {message}\r\n");
    writer.write_all(line.as_bytes()).await?;
    writer.flush().await
}

fn format_unix_list_entry(entry: &VfsEntry) -> String {
    let kind = if entry.is_directory { 'd' } else { '-' };
    let size = entry.size_bytes;
    let owner = if entry.owner_name.is_empty() {
        "ftp"
    } else {
        &entry.owner_name
    };
    let group = if entry.group_name.is_empty() {
        "ftp"
    } else {
        &entry.group_name
    };
    format!(
        "{kind}rwxr-xr-x 1 {owner} {group} {size:>12} Jan 01 00:00 {}",
        entry.name
    )
}

fn format_mlsx_entry(entry: &VfsEntry) -> String {
    let kind = if entry.is_directory { "dir" } else { "file" };
    format!("type={kind};size={}; {}", entry.size_bytes, entry.name)
}
