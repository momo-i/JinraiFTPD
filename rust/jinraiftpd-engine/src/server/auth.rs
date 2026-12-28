//! ============================================================================
//! ファイル名 : auth.rs
//! 機能概要   : FTP/FTPSの認証・TLSネゴシエーション・セッション終了/再初期化コマンド処理を担うモジュール
//! 作成者     : momo-i
//! 作成日     : 2026-12-21
//! 更新日     : 2026-12-26
//! ============================================================================

use tokio::io::{AsyncWriteExt, WriteHalf};
use tracing::{info, warn};

use crate::ipc::error_mapping::{error_code_from_i32, error_code_to_ftp_reply};
use crate::ipc::proto::v1::{AuthenticateRequest, CloseSessionRequest, ErrorCode};
use crate::protocol::redact_sensitive;
use crate::session::SessionState;
use crate::tls::{create_tls_acceptor, extract_tls_handshake_info, validate_prot_command};

use super::data_channel::PendingDataChannel;
use super::emit_engine_log;
use super::session::{send_reply, CommandFlow, ControlIo, ControlSession, ControlStream};

impl ControlSession {
    /// [handle_quit] QUIT コマンドを処理し、登録済みセッションをクローズして切断を指示します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    ///
    /// # 戻り値
    /// 制御ループの切断を示す `CommandFlow::Disconnect`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_quit(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
    ) -> CommandFlow {
        if let Some(token) = self.machine.session_token.take() {
            self.ctx.registry.unregister_session(&token).await;
            let mut c = self.ctx.ipc.client();
            let _ = c
                .close_session(CloseSessionRequest {
                    engine_id: self.ctx.ipc.engine_id.clone(),
                    session_token: token,
                    reason: String::from("QUIT"),
                })
                .await;
        }
        let _ = send_reply(writer, 221, "Goodbye.").await;
        CommandFlow::Disconnect
    }

    /// [handle_auth] AUTH TLS コマンドを処理し、平文制御ストリームを TLS ストリームへ昇格させます。
    ///
    /// # 引数
    /// * `io` - 制御ストリームの読み込み・書き込みペア
    /// * `arg` - AUTH コマンドのメカニズム引数
    ///
    /// # 戻り値
    /// `(更新後 ControlIo（切断時は None）, 制御ループ遷移)` のタプル
    ///
    /// # 注意点
    /// `TLS` 以外のメカニズム指定や証明書未設定時はストリームを維持したまま `SkipPostHook` を返します。既に TLS 化済みの場合やハンドシェイク失敗時は切断します。
    pub(super) async fn handle_auth(
        &mut self,
        mut io: ControlIo,
        arg: Option<&str>,
    ) -> (Option<ControlIo>, CommandFlow) {
        let mechanism = arg.unwrap_or("").trim().to_ascii_uppercase();
        if mechanism != "TLS" {
            let _ = send_reply(&mut io.writer, 504, "AUTH mechanism not supported.").await;
            return (Some(io), CommandFlow::SkipPostHook);
        }
        let prefer_pqc = self.ctx.limits_rx.borrow().prefer_post_quantum_key_exchange;
        let Some(cfg) = self
            .ctx
            .tls_configs
            .as_ref()
            .map(|s| s.select(prefer_pqc))
        else {
            let _ = send_reply(&mut io.writer, 534, "TLS certificate not configured.").await;
            return (Some(io), CommandFlow::SkipPostHook);
        };
        if send_reply(&mut io.writer, 234, "Proceed with negotiation.")
            .await
            .is_err()
        {
            io.graceful_shutdown().await;
            return (None, CommandFlow::Disconnect);
        }
        let stream = io.reader.unsplit(io.writer);
        match stream {
            ControlStream::Plain(tcp) => {
                let acceptor = create_tls_acceptor(cfg.clone());
                match acceptor.accept(tcp).await {
                    Ok(mut tls) => {
                        let _ = tls.flush().await;
                        let tls_info = extract_tls_handshake_info(tls.get_ref().1);
                        emit_engine_log(
                            &self.ctx.event_tx,
                            &self.ctx.ipc.engine_id,
                            "DEBUG",
                            "TLS",
                            format!(
                                "Explicit AUTH TLS handshake succeeded for {} (kex={}, pqc={}, proto={})",
                                self.ctx.peer_addr,
                                tls_info.key_exchange_algorithm,
                                tls_info.is_post_quantum_kex,
                                tls_info.protocol_version
                            ),
                        );
                        let (reader, writer) = tokio::io::split(ControlStream::Tls(Box::new(tls)));
                        self.active_tls_config = Some(cfg);
                        self.machine.is_tls = true;
                        self.machine.key_exchange_algorithm = tls_info.key_exchange_algorithm;
                        self.machine.is_post_quantum_kex = tls_info.is_post_quantum_kex;
                        self.machine.state = SessionState::Unauthenticated;
                        (Some(ControlIo { reader, writer }), CommandFlow::Completed)
                    }
                    Err(e) => {
                        warn!(peer = %self.ctx.peer_addr, error = %e, "Explicit AUTH TLS failed");
                        emit_engine_log(
                            &self.ctx.event_tx,
                            &self.ctx.ipc.engine_id,
                            "WARN",
                            "TLS",
                            format!(
                                "Explicit AUTH TLS handshake failed for {}: {e}",
                                self.ctx.peer_addr
                            ),
                        );
                        (None, CommandFlow::Disconnect)
                    }
                }
            }
            ControlStream::Tls(_) => {
                stream.graceful_shutdown().await;
                (None, CommandFlow::Disconnect)
            }
        }
    }

    /// [handle_pbsz] PBSZ コマンドを処理し、保護バッファサイズ受信済みフラグを設定します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_pbsz(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
    ) -> CommandFlow {
        self.machine.pbsz_received = true;
        let _ = send_reply(writer, 200, "PBSZ=0").await;
        CommandFlow::Completed
    }

    /// [handle_prot] PROT コマンドを検証し、データチャネル保護レベルを更新します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - 保護レベル指定引数（`P` / `C` 等）
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_prot(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        match validate_prot_command(arg, self.machine.policy.require_prot_p) {
            Ok(is_p) => {
                self.machine.is_prot_p = is_p;
                let _ = send_reply(writer, 200, "Protection level set.").await;
            }
            Err((code, msg)) => {
                let _ = send_reply(writer, code, msg).await;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_user] USER コマンドを処理し、認証待ちユーザー名をセッションへ保持します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - ユーザー名引数
    ///
    /// # 戻り値
    /// 引数が欠落または空白のみの場合は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_user(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let Some(username) = arg.filter(|s| !s.trim().is_empty()) else {
            let _ = send_reply(writer, 501, "Username required.").await;
            return CommandFlow::SkipPostHook;
        };
        self.machine.pending_username = Some(username.trim().to_string());
        self.machine.state = SessionState::Unauthenticated;
        let _ = send_reply(writer, 331, "Password required.").await;
        CommandFlow::Completed
    }

    /// [handle_pass] PASS コマンドを IPC 経由で認証し、セッション登録および応答送信を行います。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - パスワード引数（ログ出力不可）
    ///
    /// # 戻り値
    /// IP ブロック・メンテナンスモード・IPC 障害時は `CommandFlow::Disconnect`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// パスワードおよびセッショントークンの生値はログへ絶対に出力しません。
    pub(super) async fn handle_pass(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let username = self.machine.pending_username.clone().unwrap_or_default();
        let password = arg.unwrap_or_default().to_string();
        let mut c = self.ctx.ipc.client();
        let auth_res = c
            .authenticate(AuthenticateRequest {
                engine_id: self.ctx.ipc.engine_id.clone(),
                username,
                password,
                client_ip: self.ctx.peer_addr.ip().to_string(),
                client_port: u32::from(self.ctx.peer_addr.port()),
                is_tls: self.machine.is_tls,
                protocol: String::from(if self.machine.is_tls { "FTPS" } else { "FTP" }),
                key_exchange_algorithm: self.machine.key_exchange_algorithm.clone(),
                is_post_quantum_kex: self.machine.is_post_quantum_kex,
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
                    self.ctx
                        .registry
                        .register_session(token.clone(), self.ctx.session_cancel.child_token())
                        .await;
                    self.machine.session_token = Some(token);
                    self.machine.current_virtual_cwd = if inner.home_virtual_path.is_empty() {
                        String::from("/")
                    } else {
                        inner.home_virtual_path
                    };
                    self.machine.user_bandwidth_limit_bps = inner.user_bandwidth_limit_bps;
                    self.machine.state = SessionState::Authenticated;
                    let _ = send_reply(writer, 230, "User logged in, proceed.").await;
                } else if code == ErrorCode::RateLimited {
                    let _ = send_reply(
                        writer,
                        421,
                        "Connection rejected: IP address is temporarily blocked.",
                    )
                    .await;
                    return CommandFlow::Disconnect;
                } else if code == ErrorCode::MaintenanceMode {
                    let _ = send_reply(
                        writer,
                        421,
                        "Service not available, maintenance in progress.",
                    )
                    .await;
                    return CommandFlow::Disconnect;
                } else {
                    let (ftp_code, ftp_msg) = error_code_to_ftp_reply(code);
                    let _ = send_reply(writer, ftp_code, ftp_msg).await;
                }
            }
            Err(_) => {
                self.ctx.ipc.mark_unhealthy();
                let _ = send_reply(writer, 421, "Service not available.").await;
                return CommandFlow::Disconnect;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_rein] REIN コマンドを処理し、既存セッションを終了して初期状態へ戻します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    ///
    /// # 戻り値
    /// 後続フックをスキップする `CommandFlow::SkipPostHook`
    ///
    /// # 注意点
    /// 待機中データチャネルを破棄し、セッション状態機械をリセットします。
    pub(super) async fn handle_rein(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
    ) -> CommandFlow {
        if let Some(token) = self.machine.session_token.take() {
            self.ctx.registry.unregister_session(&token).await;
            let mut c = self.ctx.ipc.client();
            let _ = c
                .close_session(CloseSessionRequest {
                    engine_id: self.ctx.ipc.engine_id.clone(),
                    session_token: token,
                    reason: String::from("REIN"),
                })
                .await;
        }
        self.pending_data = PendingDataChannel::None;
        self.machine.reset_on_rein();
        let _ = send_reply(writer, 220, "Service ready for new user.").await;
        CommandFlow::SkipPostHook
    }
}
