//! ============================================================================
//! ファイル名 : ssh_handler.rs
//! 機能概要   : SFTP 専用にハードニングされた russh サーバー接続ハンドラ実装
//! 作成者     : momo-i
//! 作成日     : 2026-12-27
//! 更新日     : 2026-12-30
//! ============================================================================

use std::collections::HashMap;
use std::net::SocketAddr;
use std::sync::Arc;

use russh::keys::PublicKeyBase64;
use russh::server::{Auth, ChannelOpenHandle, Msg, PublicKeyOffer, Session, VerifiedPublicKey};
use russh::{Channel, ChannelId, Pty};
use thiserror::Error;
use tokio::sync::{mpsc, watch, Mutex};
use tokio_util::sync::CancellationToken;
use tracing::{info, warn};

use crate::ipc::error_mapping::error_code_from_i32;
use crate::ipc::proto::v1::{EngineEvent, ErrorCode, RuntimeLimits};
use crate::ipc::IpcClient;
use crate::metrics::EngineMetrics;
use crate::protocol::redact_sensitive;
use crate::server::emit_engine_log;
use crate::session::SessionRegistry;

use super::handles::SftpSessionInfo;
use super::kex_observer::{is_post_quantum_ssh_kex, SharedNegotiatedKex};
use super::rate_limiter::SharedHandshakePermit;
use super::sftp_handler::SftpSubsystemHandler;

/// 1 SSH 接続あたりの最大認証試行回数。
pub const MAX_AUTH_ATTEMPTS: usize = 5;

/// 1 SSH 接続あたりの同時チャネル上限数。
pub const MAX_SFTP_CHANNELS: usize = 4;

/// SSH ハンドラ固有エラー型。
#[derive(Debug, Error)]
pub enum SshHandlerError {
    #[error("SSH protocol error: {0}")]
    Ssh(#[from] russh::Error),
}

/// 認証済みセッション状態を接続監視タスクと共有するホルダ。
pub type SharedSftpSession = Arc<Mutex<Option<SftpSessionInfo>>>;

/// 単一の SSH 接続を SFTP 専用として処理する `russh::server::Handler` 実装です。
pub struct SshConnectionHandler {
    ipc: IpcClient,
    limits_rx: watch::Receiver<RuntimeLimits>,
    event_tx: mpsc::Sender<EngineEvent>,
    registry: SessionRegistry,
    metrics: Arc<EngineMetrics>,
    session_cancel: CancellationToken,
    peer_addr: SocketAddr,
    connection_id: String,
    auth_attempts: usize,
    authenticated: SharedSftpSession,
    negotiated_kex: SharedNegotiatedKex,
    handshake_permit: Option<SharedHandshakePermit>,
    channels: HashMap<ChannelId, Channel<Msg>>,
}

impl SshConnectionHandler {
    /// [new] 単一 SSH 接続用のハードニング済み `SshConnectionHandler` を生成します。
    ///
    /// # 引数
    /// * `ipc` - gRPC IPC クライアント
    /// * `limits_rx` - 最新のランタイム制限設定チャネル
    /// * `event_tx` - エンジンイベント送信チャネル
    /// * `registry` - Kick・停止用セッションレジストリ
    /// * `metrics` - エンジンメトリクス
    /// * `session_cancel` - この接続を強制切断・停止するためのキャンセルトークン
    /// * `peer_addr` - クライアントの接続元アドレス
    /// * `connection_id` - SSH セッション識別子
    /// * `authenticated` - 接続監視タスクと共有する認証済みセッション情報ホルダ
    ///
    /// # 戻り値
    /// 初期化された `SshConnectionHandler` インスタンス
    ///
    /// # 注意点
    /// `session_cancel` はそのまま `SessionRegistry` へ登録されるため、`revoke_session` による個別切断が即時反映されます。
    #[allow(clippy::too_many_arguments)]
    pub fn new(
        ipc: IpcClient,
        limits_rx: watch::Receiver<RuntimeLimits>,
        event_tx: mpsc::Sender<EngineEvent>,
        registry: SessionRegistry,
        metrics: Arc<EngineMetrics>,
        session_cancel: CancellationToken,
        peer_addr: SocketAddr,
        connection_id: String,
        authenticated: SharedSftpSession,
        negotiated_kex: SharedNegotiatedKex,
    ) -> Self {
        Self {
            ipc,
            limits_rx,
            event_tx,
            registry,
            metrics,
            session_cancel,
            peer_addr,
            connection_id,
            auth_attempts: 0,
            authenticated,
            negotiated_kex,
            handshake_permit: None,
            channels: HashMap::new(),
        }
    }

    /// [set_handshake_permit] 認証成功時に未認証同時ハンドシェイク枠を即時解放するためのハンドルを設定します。
    pub fn set_handshake_permit(&mut self, permit: SharedHandshakePermit) {
        self.handshake_permit = Some(permit);
    }

    fn current_kex_info(&self) -> (String, bool) {
        let kex = self
            .negotiated_kex
            .lock()
            .ok()
            .and_then(|g| g.clone())
            .unwrap_or_default();
        let is_pqc = is_post_quantum_ssh_kex(&kex);
        (kex, is_pqc)
    }

    /// [finalize_auth] gRPC 認証成功後にセッション情報を保持し、`SessionRegistry` へ登録します。
    ///
    /// # 引数
    /// * `username` - 認証成功したユーザー名
    /// * `resp` - gRPC `AuthenticateResponse`
    ///
    /// # 戻り値
    /// `Auth::Accept`
    ///
    /// # 注意点
    /// セッショントークンの生値はログへ出力せず、`redact_sensitive` でマスクします。
    async fn finalize_auth(
        &mut self,
        username: &str,
        resp: crate::ipc::proto::v1::AuthenticateResponse,
        key_exchange_algorithm: String,
        is_post_quantum_kex: bool,
    ) -> Auth {
        let token = resp.session_token;
        let home = if resp.home_virtual_path.trim().is_empty() {
            String::from("/")
        } else {
            resp.home_virtual_path
        };

        info!(
            peer = %self.peer_addr,
            session_token = redact_sensitive(&token),
            kex = %key_exchange_algorithm,
            is_pqc = is_post_quantum_kex,
            "SFTP user authenticated"
        );
        self.registry
            .register_session(token.clone(), self.session_cancel.clone())
            .await;

        let info = SftpSessionInfo {
            session_token: token,
            username: username.to_string(),
            home_virtual_path: home,
            user_bandwidth_limit_bps: resp.user_bandwidth_limit_bps,
            peer_addr: self.peer_addr,
            key_exchange_algorithm,
            is_post_quantum_kex,
        };
        *self.authenticated.lock().await = Some(info);
        if let Some(permit) = self.handshake_permit.take() {
            if let Ok(mut g) = permit.lock() {
                let _ = g.take();
            }
        }
        Auth::Accept
    }

    /// [record_auth_failure] 認証失敗回数を加算し、上限超過時は接続キャンセルを発火します。
    ///
    /// # 戻り値
    /// `Auth::reject()`
    ///
    /// # 注意点
    /// `auth_publickey_offered`（プローブ段階）では呼び出さないでください。
    fn record_auth_failure(&mut self) -> Auth {
        self.auth_attempts = self.auth_attempts.saturating_add(1);
        if self.auth_attempts >= MAX_AUTH_ATTEMPTS {
            warn!(peer = %self.peer_addr, "SFTP max authentication attempts exceeded");
            self.session_cancel.cancel();
        }
        Auth::reject()
    }
}

impl russh::server::Handler for SshConnectionHandler {
    type Error = SshHandlerError;

    /// [authentication_banner] SSH 認証前にクライアントへ表示するバナー文字列を返します。
    ///
    /// # 戻り値
    /// `sftp_banner`（未設定時は `server_name`）に改行を付与した文字列
    ///
    /// # 注意点
    /// 両方とも空の場合は `None` を返します。
    async fn authentication_banner(&mut self) -> Result<Option<String>, Self::Error> {
        let limits = self.limits_rx.borrow().clone();
        let banner = if !limits.sftp_banner.trim().is_empty() {
            limits.sftp_banner.trim().to_string()
        } else if !limits.server_name.trim().is_empty() {
            limits.server_name.trim().to_string()
        } else {
            return Ok(None);
        };
        Ok(Some(format!("{banner}\r\n")))
    }

    /// [auth_none] `none` 認証は常に拒否します。
    ///
    /// # 引数
    /// * `_user` - ユーザー名（未使用）
    ///
    /// # 戻り値
    /// 常に `Ok(Auth::reject())`
    ///
    /// # 注意点
    /// 特になし。
    async fn auth_none(&mut self, _user: &str) -> Result<Auth, Self::Error> {
        Ok(Auth::reject())
    }

    /// [auth_password] SFTP パスワード認証ポリシーを検証し、許可時のみ gRPC `Authenticate` を呼び出します。
    ///
    /// # 引数
    /// * `user` - ユーザー名
    /// * `password` - パスワード（ログ出力不可）
    ///
    /// # 戻り値
    /// 認証成功時は `Auth::Accept`、拒否時は `Auth::reject()`
    ///
    /// # 注意点
    /// `sftp_allow_password_auth == false` または `sftp_require_public_key == true` の場合は IPC を呼ばず即拒否します。
    async fn auth_password(&mut self, user: &str, password: &str) -> Result<Auth, Self::Error> {
        if self.auth_attempts >= MAX_AUTH_ATTEMPTS || self.session_cancel.is_cancelled() {
            self.session_cancel.cancel();
            return Ok(Auth::reject());
        }

        let limits = self.limits_rx.borrow().clone();
        if !limits.sftp_allow_password_auth || limits.sftp_require_public_key {
            emit_engine_log(
                &self.event_tx,
                &self.ipc.engine_id,
                "WARN",
                "SFTP",
                format!(
                    "ポリシーにより SFTP パスワード認証を拒否しました: {}",
                    self.peer_addr
                ),
            );
            return Ok(self.record_auth_failure());
        }

        let (kex_algo, is_pqc) = self.current_kex_info();
        match self
            .ipc
            .authenticate_password(
                user.to_string(),
                password.to_string(),
                self.peer_addr.ip().to_string(),
                u32::from(self.peer_addr.port()),
                true,
                "SFTP",
                kex_algo.clone(),
                is_pqc,
            )
            .await
        {
            Ok(resp) => {
                let code = resp
                    .status
                    .as_ref()
                    .map(|s| error_code_from_i32(s.code))
                    .unwrap_or(ErrorCode::InternalError);
                if code == ErrorCode::Ok {
                    Ok(self.finalize_auth(user, resp, kex_algo, is_pqc).await)
                } else {
                    if matches!(code, ErrorCode::RateLimited | ErrorCode::MaintenanceMode) {
                        self.session_cancel.cancel();
                    }
                    Ok(self.record_auth_failure())
                }
            }
            Err(_) => {
                self.ipc.mark_unhealthy();
                self.session_cancel.cancel();
                Ok(Auth::reject())
            }
        }
    }

    /// [auth_publickey_offered] 公開鍵認証のプローブ段階（署名未検証）を処理します。
    ///
    /// # 引数
    /// * `_user` - ユーザー名（未使用）
    /// * `_offer` - 提示された公開鍵およびアルゴリズム
    ///
    /// # 戻り値
    /// ポリシー許可時は `Auth::Accept`（署名検証フェーズへ進行）、禁止時は `Auth::reject()`
    ///
    /// # 注意点
    /// この段階ではセッション確定や `SessionRegistry` 登録を絶対に行いません。実際の認証は署名検証済みの `auth_publickey` で実行します。
    async fn auth_publickey_offered(
        &mut self,
        _user: &str,
        _offer: PublicKeyOffer<'_>,
    ) -> Result<Auth, Self::Error> {
        let limits = self.limits_rx.borrow().clone();
        if !limits.sftp_allow_public_key_auth {
            return Ok(Auth::reject());
        }
        Ok(Auth::Accept)
    }

    /// [auth_publickey] 署名検証済み公開鍵を用いて gRPC `AuthenticatePublicKey` 認証を実行します。
    ///
    /// # 引数
    /// * `user` - ユーザー名
    /// * `key` - russh が所有権署名検証を完了した公開鍵情報
    ///
    /// # 戻り値
    /// 認証成功時は `Auth::Accept`、拒否時は `Auth::reject()`
    ///
    /// # 注意点
    /// `sftp_allow_public_key_auth == false` の場合は即座に拒否します。
    async fn auth_publickey(
        &mut self,
        user: &str,
        key: VerifiedPublicKey<'_>,
    ) -> Result<Auth, Self::Error> {
        if self.auth_attempts >= MAX_AUTH_ATTEMPTS || self.session_cancel.is_cancelled() {
            self.session_cancel.cancel();
            return Ok(Auth::reject());
        }

        let limits = self.limits_rx.borrow().clone();
        if !limits.sftp_allow_public_key_auth {
            return Ok(self.record_auth_failure());
        }

        let blob = key.public_key.public_key_bytes();
        let algorithm = key.algorithm.as_str().to_string();
        let (kex_algo, is_pqc) = self.current_kex_info();
        match self
            .ipc
            .authenticate_public_key(
                user.to_string(),
                blob,
                algorithm,
                self.peer_addr.ip().to_string(),
                u32::from(self.peer_addr.port()),
                self.connection_id.clone(),
                "SFTP",
                kex_algo.clone(),
                is_pqc,
            )
            .await
        {
            Ok(resp) => {
                let code = resp
                    .status
                    .as_ref()
                    .map(|s| error_code_from_i32(s.code))
                    .unwrap_or(ErrorCode::InternalError);
                if code == ErrorCode::Ok {
                    Ok(self.finalize_auth(user, resp, kex_algo, is_pqc).await)
                } else {
                    if matches!(code, ErrorCode::RateLimited | ErrorCode::MaintenanceMode) {
                        self.session_cancel.cancel();
                    }
                    Ok(self.record_auth_failure())
                }
            }
            Err(_) => {
                self.ipc.mark_unhealthy();
                self.session_cancel.cancel();
                Ok(Auth::reject())
            }
        }
    }

    /// [channel_open_session] 認証済みセッションからの session チャネル開設を上限付きで許可します。
    ///
    /// # 引数
    /// * `channel` - 開設要求されたチャネル
    /// * `reply` - 許可・拒否応答ハンドル
    /// * `_session` - SSH セッション
    ///
    /// # 戻り値
    /// 処理結果
    ///
    /// # 注意点
    /// 未認証または `MAX_SFTP_CHANNELS` 上限到達時は `reply` をドロップして自動拒否します。
    async fn channel_open_session(
        &mut self,
        channel: Channel<Msg>,
        reply: ChannelOpenHandle,
        _session: &mut Session,
    ) -> Result<(), Self::Error> {
        if self.authenticated.lock().await.is_none() || self.channels.len() >= MAX_SFTP_CHANNELS {
            return Ok(());
        }
        self.channels.insert(channel.id(), channel);
        reply.accept().await;
        Ok(())
    }

    /// [channel_open_direct_tcpip] ポート転送（local forwarding）要求を明示的に拒否します。
    ///
    /// # 注意点
    /// `reply` を受け取ってドロップすることで `AdministrativelyProhibited` 拒否が送信されます。
    async fn channel_open_direct_tcpip(
        &mut self,
        _channel: Channel<Msg>,
        _host_to_connect: &str,
        _port_to_connect: u32,
        _originator_address: &str,
        _originator_port: u32,
        _reply: ChannelOpenHandle,
        _session: &mut Session,
    ) -> Result<(), Self::Error> {
        Ok(())
    }

    /// [channel_close] クライアントがチャネルを閉じた際にローカル管理マップから除去します。
    ///
    /// # 引数
    /// * `channel` - 閉じられたチャネル ID
    /// * `_session` - SSH セッション
    ///
    /// # 戻り値
    /// `Ok(())`
    ///
    /// # 注意点
    /// 特になし。
    async fn channel_close(
        &mut self,
        channel: ChannelId,
        _session: &mut Session,
    ) -> Result<(), Self::Error> {
        let _ = self.channels.remove(&channel);
        Ok(())
    }

    /// [channel_eof] クライアントからの EOF 受信時にチャネルを閉じます。
    ///
    /// # 引数
    /// * `channel` - 対象チャネル ID
    /// * `session` - SSH セッション
    ///
    /// # 戻り値
    /// `Ok(())`
    ///
    /// # 注意点
    /// 特になし。
    async fn channel_eof(
        &mut self,
        channel: ChannelId,
        session: &mut Session,
    ) -> Result<(), Self::Error> {
        let _ = self.channels.remove(&channel);
        let _ = session.close(channel);
        Ok(())
    }

    /// [subsystem_request] `"sftp"` サブシステム要求のみを受け入れ、それ以外は拒否します。
    ///
    /// # 引数
    /// * `channel_id` - 対象チャネル ID
    /// * `name` - サブシステム名
    /// * `session` - SSH セッション
    ///
    /// # 戻り値
    /// `Ok(())`
    ///
    /// # 注意点
    /// `"sftp"` 以外は `channel_failure` を返却して拒否します。
    async fn subsystem_request(
        &mut self,
        channel_id: ChannelId,
        name: &str,
        session: &mut Session,
    ) -> Result<(), Self::Error> {
        if name != "sftp" {
            warn!(peer = %self.peer_addr, subsystem = %name, "Rejected non-SFTP subsystem request");
            let _ = session.channel_failure(channel_id);
            return Ok(());
        }

        let Some(auth_info) = self.authenticated.lock().await.clone() else {
            let _ = session.channel_failure(channel_id);
            return Ok(());
        };
        let Some(channel) = self.channels.remove(&channel_id) else {
            let _ = session.channel_failure(channel_id);
            return Ok(());
        };

        let _ = session.channel_success(channel_id);
        let handler = SftpSubsystemHandler::new(
            self.ipc.clone(),
            auth_info,
            self.limits_rx.clone(),
            self.event_tx.clone(),
            self.metrics.clone(),
            self.session_cancel.clone(),
        );
        russh_sftp::server::run(channel.into_stream(), handler).await;
        Ok(())
    }

    /// [shell_request] シェル起動要求は SFTP 専用サーバーのため常に拒否します。
    async fn shell_request(
        &mut self,
        channel: ChannelId,
        session: &mut Session,
    ) -> Result<(), Self::Error> {
        let _ = session.channel_failure(channel);
        Ok(())
    }

    /// [exec_request] 任意コマンド実行要求は SFTP 専用サーバーのため常に拒否します。
    async fn exec_request(
        &mut self,
        channel: ChannelId,
        _data: &[u8],
        session: &mut Session,
    ) -> Result<(), Self::Error> {
        let _ = session.channel_failure(channel);
        Ok(())
    }

    /// [pty_request] PTY 要求は SFTP 専用サーバーのため常に拒否します。
    #[allow(clippy::too_many_arguments)]
    async fn pty_request(
        &mut self,
        channel: ChannelId,
        _term: &str,
        _col_width: u32,
        _row_height: u32,
        _pix_width: u32,
        _pix_height: u32,
        _modes: &[(Pty, u32)],
        session: &mut Session,
    ) -> Result<(), Self::Error> {
        let _ = session.channel_failure(channel);
        Ok(())
    }

    /// [env_request] 環境変数設定要求は SFTP 専用サーバーのため常に拒否します。
    async fn env_request(
        &mut self,
        channel: ChannelId,
        _variable_name: &str,
        _variable_value: &str,
        session: &mut Session,
    ) -> Result<(), Self::Error> {
        let _ = session.channel_failure(channel);
        Ok(())
    }

    /// [x11_request] X11 転送要求は SFTP 専用サーバーのため常に拒否します。
    async fn x11_request(
        &mut self,
        channel: ChannelId,
        _single_connection: bool,
        _x11_auth_protocol: &str,
        _x11_auth_cookie: &str,
        _x11_screen_number: u32,
        session: &mut Session,
    ) -> Result<(), Self::Error> {
        let _ = session.channel_failure(channel);
        Ok(())
    }

    /// [agent_request] SSH エージェント転送要求は SFTP 専用サーバーのため常に拒否します。
    async fn agent_request(
        &mut self,
        channel: ChannelId,
        session: &mut Session,
    ) -> Result<bool, Self::Error> {
        let _ = session.channel_failure(channel);
        Ok(false)
    }

    /// [tcpip_forward] リモートポート転送要求は常に拒否します。
    async fn tcpip_forward(
        &mut self,
        _address: &str,
        _port: &mut u32,
        _session: &mut Session,
    ) -> Result<bool, Self::Error> {
        Ok(false)
    }

    /// [cancel_tcpip_forward] リモートポート転送解除要求は常に拒否します。
    async fn cancel_tcpip_forward(
        &mut self,
        _address: &str,
        _port: u32,
        _session: &mut Session,
    ) -> Result<bool, Self::Error> {
        Ok(false)
    }
}
