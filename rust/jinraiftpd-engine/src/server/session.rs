//! ============================================================================
//! ファイル名 : session.rs
//! 機能概要   : FTP/FTPS制御ストリーム・セッション状態・メインコマンドループおよび応答送信を担うモジュール
//! 作成者     : momo-i
//! 作成日     : 2026-12-21
//! 更新日     : 2026-12-29
//! ============================================================================

use std::net::{IpAddr, Ipv4Addr};
use std::pin::Pin;
use std::sync::atomic::Ordering;
use std::task::{Context, Poll};
use std::time::Duration;
use tokio::io::{AsyncRead, AsyncReadExt, AsyncWrite, AsyncWriteExt, ReadHalf, WriteHalf};
use tokio::net::TcpStream;
use tokio_rustls::server::TlsStream;
use tracing::{info, warn};

use crate::ipc::proto::v1::{CloseSessionRequest, EngineEvent, SessionCommandEvent};
use crate::protocol::{format_command_for_log, read_command_line, ProtocolError};
use crate::session::SessionMachine;
use crate::tls::{create_tls_acceptor, extract_tls_handshake_info, TlsHandshakeInfo};

use super::data_channel::PendingDataChannel;
use super::{emit_engine_log, listing, release_client_ip, ConnectionContext, TRANSFER_SEQ};

/// 制御チャネルのフラッシュ・TLS close_notify・FIN 送信に許容する最大待機時間。
const CONTROL_SHUTDOWN_WRITE_TIMEOUT: Duration = Duration::from_secs(1);

/// 制御チャネル終了時にクライアントの close_notify / FIN をドレインする最大待機時間。
const CONTROL_SHUTDOWN_DRAIN_TIMEOUT: Duration = Duration::from_millis(500);

/// 制御チャネル終了時のドレイン読み込み上限バイト数。
const CONTROL_SHUTDOWN_MAX_DRAIN_BYTES: usize = 4096;

/// 平文 TCP または TLS で暗号化された FTP 制御ストリームを抽象化する列挙型です。
pub enum ControlStream {
    Plain(TcpStream),
    Tls(Box<TlsStream<TcpStream>>),
}

impl ControlStream {
    /// [graceful_shutdown] 制御チャネルのバッファをフラッシュし、TLS `close_notify` および TCP FIN を送信したうえで受信側を短時間ドレインして安全に切断します。
    ///
    /// # 引数
    /// * `self` - 所有権を移動した制御ストリーム
    ///
    /// # 注意点
    /// Windows TCP スタックでの `RST` 発生を防ぎ、FileZilla / GnuTLS が `GnuTLS error -110` を報告しないよう、
    /// `shutdown()` 後に短いタイムアウト（500 ms）付きで EOF（`Ok(0)`）またはエラーまで受信側をドレインします。
    pub async fn graceful_shutdown(mut self) {
        let _ = tokio::time::timeout(CONTROL_SHUTDOWN_WRITE_TIMEOUT, async {
            let _ = self.flush().await;
            let _ = self.shutdown().await;
        })
        .await;

        if matches!(self, ControlStream::Tls(_)) {
            let _ = tokio::time::timeout(CONTROL_SHUTDOWN_DRAIN_TIMEOUT, async {
                let mut buf = [0u8; 256];
                let mut drained = 0usize;
                while drained < CONTROL_SHUTDOWN_MAX_DRAIN_BYTES {
                    match self.read(&mut buf).await {
                        Ok(0) | Err(_) => break,
                        Ok(n) => {
                            drained = drained.saturating_add(n);
                        }
                    }
                }
            })
            .await;
        }
    }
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

/// 分割済み制御ストリームの読み込み端・書き込み端をまとめて保持する構造体です。
pub(super) struct ControlIo {
    pub(super) reader: ReadHalf<ControlStream>,
    pub(super) writer: WriteHalf<ControlStream>,
}

impl ControlIo {
    /// [graceful_shutdown] 分割済み制御ストリームを再結合し、グレースフルシャットダウンを実行します。
    ///
    /// # 引数
    /// * `self` - 所有権を移動した制御ストリーム入出力ペア
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn graceful_shutdown(self) {
        self.reader.unsplit(self.writer).graceful_shutdown().await;
    }
}

/// コマンドハンドラ実行後の制御ループ遷移を表します。
pub(super) enum CommandFlow {
    Completed,
    SkipPostHook,
    Disconnect,
}

use rustls::ServerConfig;
use std::sync::Arc;

/// 単一クライアント制御接続の実行状態と依存コンテキストを保持する構造体です。
pub(super) struct ControlSession {
    pub(super) ctx: ConnectionContext,
    pub(super) local_ip: IpAddr,
    pub(super) machine: SessionMachine,
    pub(super) pending_data: PendingDataChannel,
    pub(super) active_tls_config: Option<Arc<ServerConfig>>,
}

/// [handle_control_connection] 単一の FTP/FTPS 制御接続を受け持ち、コマンドループと後処理を実行します。
///
/// # 引数
/// * `tcp_stream` - 受け付けたクライアントとの TCP ストリーム
/// * `ctx` - IPCクライアント・実行時制限・レジストリ・メトリクス等をまとめた接続コンテキスト
///
/// # 注意点
/// `is_implicit_tls` が有効な場合は先頭で TLS ハンドシェイクを行います。終了時（切断・タイムアウト・`QUIT`・キャンセル時）には必ず登録済みセッションのクローズ通知、`active_connections` の減算、および `ip_tracker` からの IP 解放を行います。`PASS` コマンドの引数はログおよびイベント送信時にマスクされます。
pub(super) async fn handle_control_connection(tcp_stream: TcpStream, ctx: ConnectionContext) {
    ctx.metrics
        .active_connections
        .fetch_add(1, Ordering::Relaxed);

    let local_ip = tcp_stream
        .local_addr()
        .map(|a| a.ip())
        .unwrap_or(IpAddr::V4(Ipv4Addr::LOCALHOST));

    let init_limits = ctx.limits_rx.borrow().clone();
    let mut initial_tls_config: Option<Arc<ServerConfig>> = None;
    let mut initial_tls_info = TlsHandshakeInfo::default();
    let control_stream = if ctx.is_implicit_tls {
        let Some(cfg) = ctx
            .tls_configs
            .as_ref()
            .map(|s| s.select(init_limits.prefer_post_quantum_key_exchange))
        else {
            ctx.metrics
                .active_connections
                .fetch_sub(1, Ordering::Relaxed);
            release_client_ip(&ctx.ip_tracker, ctx.peer_addr.ip());
            return;
        };
        initial_tls_config = Some(cfg.clone());
        let acceptor = create_tls_acceptor(cfg);
        match acceptor.accept(tcp_stream).await {
            Ok(mut tls) => {
                let _ = tls.flush().await;
                initial_tls_info = extract_tls_handshake_info(tls.get_ref().1);
                emit_engine_log(
                    &ctx.event_tx,
                    &ctx.ipc.engine_id,
                    "DEBUG",
                    "TLS",
                    format!(
                        "Implicit TLS ハンドシェイクが完了しました: {} (kex={}, pqc={}, proto={})",
                        ctx.peer_addr,
                        initial_tls_info.key_exchange_algorithm,
                        initial_tls_info.is_post_quantum_kex,
                        initial_tls_info.protocol_version
                    ),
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
                    format!(
                        "Implicit TLS ハンドシェイクに失敗しました ({}): {e}",
                        ctx.peer_addr
                    ),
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

    let (reader, writer) = tokio::io::split(control_stream);
    let mut io = Some(ControlIo { reader, writer });
    let banner_name = if init_limits.server_name.trim().is_empty() {
        "JinraiFTPD"
    } else {
        init_limits.server_name.trim()
    };
    if let Some(cur_io) = io.as_mut() {
        let _ = send_reply(&mut cur_io.writer, 220, &format!("{banner_name} Ready.")).await;
    }

    let mut machine = SessionMachine::new(ctx.config.security_policy, ctx.is_implicit_tls);
    machine.key_exchange_algorithm = initial_tls_info.key_exchange_algorithm;
    machine.is_post_quantum_kex = initial_tls_info.is_post_quantum_kex;
    let mut session = ControlSession {
        ctx,
        local_ip,
        machine,
        pending_data: PendingDataChannel::None,
        active_tls_config: initial_tls_config,
    };

    while let Some(cur_io) = io.as_mut() {
        if session.ctx.session_cancel.is_cancelled() {
            let _ = send_reply(&mut cur_io.writer, 421, "Session terminated.").await;
            break;
        }

        let current_limits = session.ctx.limits_rx.borrow().clone();
        let idle_secs = u64::from(current_limits.idle_timeout_seconds.max(10));
        let cmd_opt = tokio::select! {
            _ = session.ctx.session_cancel.cancelled() => {
                let _ = send_reply(&mut cur_io.writer, 421, "Session terminated.").await;
                break;
            }
            timed = tokio::time::timeout(Duration::from_secs(idle_secs), read_command_line(&mut cur_io.reader)) => {
                match timed {
                    Ok(Ok(Some(cmd))) => cmd,
                    Ok(Ok(None)) => break,
                    Ok(Err(ProtocolError::LineTooLong)) => {
                        let _ = send_reply(&mut cur_io.writer, 500, "Command line too long.").await;
                        break;
                    }
                    Ok(Err(ProtocolError::ControlCharacterInjection)) => {
                        let _ = send_reply(&mut cur_io.writer, 501, "Syntax error: invalid control characters.").await;
                        continue;
                    }
                    Ok(Err(ProtocolError::EmptyCommand)) => continue,
                    Ok(Err(ProtocolError::InvalidUtf8)) => {
                        let _ = send_reply(&mut cur_io.writer, 501, "Invalid UTF-8 command.").await;
                        continue;
                    }
                    Ok(Err(ProtocolError::Io(_))) => break,
                    Err(_) => {
                        let _ = send_reply(&mut cur_io.writer, 421, "Idle timeout exceeded.").await;
                        break;
                    }
                }
            }
        };

        let masked = format_command_for_log(&cmd_opt.verb, cmd_opt.arg.as_deref());
        info!(peer = %session.ctx.peer_addr, command = %masked, "FTP command");

        if !session.ctx.ipc.is_healthy() && cmd_opt.verb != "QUIT" {
            let _ = send_reply(&mut cur_io.writer, 421, "Service not available.").await;
            break;
        }

        if let Err((code, msg)) = session
            .machine
            .validate_command_preconditions(&cmd_opt.verb)
        {
            let _ = send_reply(&mut cur_io.writer, code, msg).await;
            continue;
        }

        let flow = match cmd_opt.verb.as_str() {
            "QUIT" => session.handle_quit(&mut cur_io.writer).await,
            "AUTH" => {
                let Some(owned_io) = io.take() else {
                    break;
                };
                let (next_io, auth_flow) =
                    session.handle_auth(owned_io, cmd_opt.arg.as_deref()).await;
                let Some(restored_io) = next_io else {
                    break;
                };
                io = Some(restored_io);
                auth_flow
            }
            "PBSZ" => session.handle_pbsz(&mut cur_io.writer).await,
            "PROT" => {
                session
                    .handle_prot(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "USER" => {
                session
                    .handle_user(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "PASS" => {
                session
                    .handle_pass(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "REIN" => session.handle_rein(&mut cur_io.writer).await,
            "FEAT" => {
                let feat = listing::build_feat_response();
                let _ = cur_io.writer.write_all(feat.as_bytes()).await;
                let _ = cur_io.writer.flush().await;
                CommandFlow::Completed
            }
            "OPTS" => {
                let _ = send_reply(&mut cur_io.writer, 200, "Options accepted.").await;
                CommandFlow::Completed
            }
            "CLNT" => {
                let clnt_name = cmd_opt
                    .arg
                    .as_deref()
                    .map(str::trim)
                    .filter(|s| !s.is_empty())
                    .unwrap_or("Unknown");
                session.machine.client_type = clnt_name.to_string();
                let _ = send_reply(&mut cur_io.writer, 200, "Client type noted.").await;
                CommandFlow::Completed
            }
            "SYST" => {
                let _ = send_reply(&mut cur_io.writer, 215, "UNIX Type: L8").await;
                CommandFlow::Completed
            }
            "NOOP" => {
                let cur_limits = session.ctx.limits_rx.borrow().clone();
                if cur_limits.disable_noop_command {
                    let _ = send_reply(&mut cur_io.writer, 502, "NOOP command is disabled.").await;
                } else {
                    let _ = send_reply(&mut cur_io.writer, 200, "NOOP ok.").await;
                }
                CommandFlow::Completed
            }
            "HELP" => {
                let _ = send_reply(&mut cur_io.writer, 214, "JinraiFTPD commands supported.").await;
                CommandFlow::Completed
            }
            "STAT" => {
                let _ = send_reply(&mut cur_io.writer, 211, "JinraiFTPD server status OK.").await;
                CommandFlow::Completed
            }
            "PWD" | "XPWD" => session.handle_pwd(&mut cur_io.writer).await,
            "CWD" | "XCWD" => {
                let target = cmd_opt.arg.as_deref().unwrap_or("/");
                session.handle_cwd(&mut cur_io.writer, target).await
            }
            "CDUP" | "XCUP" => session.handle_cwd(&mut cur_io.writer, "..").await,
            "MKD" | "XMKD" => {
                session
                    .handle_mkd(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "RMD" | "XRMD" | "DELE" => {
                session
                    .handle_delete(&mut cur_io.writer, &cmd_opt.verb, cmd_opt.arg.as_deref())
                    .await
            }
            "RNFR" => {
                session
                    .handle_rnfr(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "RNTO" => {
                session
                    .handle_rnto(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "SIZE" | "MDTM" | "MLST" => {
                session
                    .handle_entry_query(&mut cur_io.writer, &cmd_opt.verb, cmd_opt.arg.as_deref())
                    .await
            }
            "TYPE" => {
                session
                    .handle_type(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "MODE" => {
                session
                    .handle_mode(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "STRU" => {
                session
                    .handle_stru(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "ALLO" => {
                let _ = send_reply(&mut cur_io.writer, 202, "ALLO command superfluous.").await;
                CommandFlow::Completed
            }
            "REST" => {
                session
                    .handle_rest(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "PASV" | "EPSV" => {
                session
                    .handle_pasv_epsv(&mut cur_io.writer, &cmd_opt.verb)
                    .await
            }
            "PORT" | "EPRT" => {
                session
                    .handle_port_eprt(&mut cur_io.writer, &cmd_opt.verb, cmd_opt.arg.as_deref())
                    .await
            }
            "ABOR" => session.handle_abor(&mut cur_io.writer).await,
            "LIST" | "NLST" | "MLSD" => {
                session
                    .handle_list_like(&mut cur_io.writer, &cmd_opt.verb, cmd_opt.arg.as_deref())
                    .await
            }
            "RETR" => {
                session
                    .handle_retr(&mut cur_io.writer, cmd_opt.arg.as_deref())
                    .await
            }
            "STOR" | "APPE" | "STOU" => {
                session
                    .handle_upload(&mut cur_io.writer, &cmd_opt.verb, cmd_opt.arg.as_deref())
                    .await
            }
            _ => {
                let _ = send_reply(&mut cur_io.writer, 502, "Command not implemented.").await;
                CommandFlow::Completed
            }
        };

        match flow {
            CommandFlow::Disconnect => break,
            CommandFlow::SkipPostHook => continue,
            CommandFlow::Completed => {}
        }

        let arg_redacted = if cmd_opt.verb == "PASS" {
            String::from("********")
        } else {
            cmd_opt.arg.clone().unwrap_or_default()
        };
        let _ = session.ctx.event_tx.try_send(EngineEvent {
            engine_id: session.ctx.ipc.engine_id.clone(),
            sequence: TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed),
            occurred_at: None,
            payload: Some(
                crate::ipc::proto::v1::engine_event::Payload::SessionCommand(SessionCommandEvent {
                    session_token: session.machine.session_token.clone().unwrap_or_default(),
                    client_ip: session.ctx.peer_addr.ip().to_string(),
                    username: session.machine.pending_username.clone().unwrap_or_default(),
                    verb: cmd_opt.verb.clone(),
                    arg_redacted,
                    client_type: session.machine.client_type.clone(),
                    current_virtual_cwd: session.machine.current_virtual_cwd.clone(),
                    protocol: String::from(if session.machine.is_tls {
                        "FTPS"
                    } else {
                        "FTP"
                    }),
                    key_exchange_algorithm: session.machine.key_exchange_algorithm.clone(),
                    is_post_quantum_kex: session.machine.is_post_quantum_kex,
                }),
            ),
        });
        session.machine.on_command_completed(&cmd_opt.verb);
    }

    if let Some(remaining_io) = io {
        remaining_io.graceful_shutdown().await;
    }

    if let Some(token) = session.machine.session_token {
        session.ctx.registry.unregister_session(&token).await;
        let mut c = session.ctx.ipc.client();
        let _ = c
            .close_session(CloseSessionRequest {
                engine_id: session.ctx.ipc.engine_id.clone(),
                session_token: token,
                reason: String::from("DISCONNECT"),
            })
            .await;
    }
    session
        .ctx
        .metrics
        .active_connections
        .fetch_sub(1, Ordering::Relaxed);
    release_client_ip(&session.ctx.ip_tracker, session.ctx.peer_addr.ip());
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
pub(super) async fn send_reply(
    writer: &mut WriteHalf<ControlStream>,
    code: u16,
    message: &str,
) -> std::io::Result<()> {
    let line = format!("{code} {message}\r\n");
    writer.write_all(line.as_bytes()).await?;
    writer.flush().await
}
