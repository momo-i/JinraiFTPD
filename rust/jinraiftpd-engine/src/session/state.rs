//! ============================================================================
//! ファイル名 : state.rs
//! 機能概要   : FTP セッション状態機械・コマンド前提条件検証・セッション/転送キャンセルレジストリ
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-11-21
//! ============================================================================

use std::collections::HashMap;
use std::sync::Arc;
use tokio::sync::RwLock;
use tokio_util::sync::CancellationToken;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SessionState {
    Connected,
    TlsNegotiating,
    Unauthenticated,
    Authenticated,
    DataChannelReady,
    Transferring,
    Closing,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TransferType {
    Ascii,
    Image,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct SessionSecurityPolicy {
    pub allow_plaintext_ftp: bool,
    pub require_prot_p: bool,
}

impl Default for SessionSecurityPolicy {
    /// [default] デフォルトの `SessionSecurityPolicy`（平文 FTP 禁止・PROT P 必須）を生成します。
    ///
    /// # 戻り値
    /// 既定のセキュリティポリシーを返します。
    ///
    /// # 注意点
    /// 特になし。
    fn default() -> Self {
        Self {
            allow_plaintext_ftp: false,
            require_prot_p: true,
        }
    }
}

#[derive(Debug, Default, Clone)]
pub struct SessionRegistry {
    sessions: Arc<RwLock<HashMap<String, CancellationToken>>>,
    transfers: Arc<RwLock<HashMap<String, CancellationToken>>>,
}

impl SessionRegistry {
    /// [new] 空の `SessionRegistry` インスタンスを生成します。
    ///
    /// # 戻り値
    /// 初期化された `SessionRegistry` を返します。
    ///
    /// # 注意点
    /// 特になし。
    pub fn new() -> Self {
        Self::default()
    }

    /// [register_session] セッショントークンとキャンセルトークンの組をレジストリへ登録します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `token` - セッション切断用の `CancellationToken`
    ///
    /// # 注意点
    /// `sessions` の書き込みロックを取得します。
    pub async fn register_session(&self, session_token: String, token: CancellationToken) {
        let mut guard = self.sessions.write().await;
        guard.insert(session_token, token);
    }

    /// [unregister_session] セッショントークンをレジストリから削除します。
    ///
    /// # 引数
    /// * `session_token` - 削除対象のセッショントークン
    ///
    /// # 注意点
    /// `sessions` の書き込みロックを取得します。
    pub async fn unregister_session(&self, session_token: &str) {
        let mut guard = self.sessions.write().await;
        guard.remove(session_token);
    }

    /// [revoke_session] 指定セッショントークンのキャンセルトークンを発火させて強制切断を要求します。
    ///
    /// # 引数
    /// * `session_token` - 失効対象のセッショントークン
    ///
    /// # 戻り値
    /// 対象セッションが存在しキャンセルを発火できた場合は `true`、存在しない場合は `false` を返します。
    ///
    /// # 注意点
    /// `sessions` の読み取りロックを取得します。
    pub async fn revoke_session(&self, session_token: &str) -> bool {
        let guard = self.sessions.read().await;
        if let Some(cancel) = guard.get(session_token) {
            cancel.cancel();
            return true;
        }
        false
    }

    /// [register_transfer] 実行中の転送 ID とキャンセルトークンの組をレジストリへ登録します。
    ///
    /// # 引数
    /// * `transfer_id` - 転送識別子
    /// * `token` - 転送中断用の `CancellationToken`
    ///
    /// # 注意点
    /// `transfers` の書き込みロックを取得します。
    pub async fn register_transfer(&self, transfer_id: String, token: CancellationToken) {
        let mut guard = self.transfers.write().await;
        guard.insert(transfer_id, token);
    }

    /// [unregister_transfer] 完了または中断した転送 ID をレジストリから削除します。
    ///
    /// # 引数
    /// * `transfer_id` - 削除対象の転送識別子
    ///
    /// # 注意点
    /// `transfers` の書き込みロックを取得します。
    pub async fn unregister_transfer(&self, transfer_id: &str) {
        let mut guard = self.transfers.write().await;
        guard.remove(transfer_id);
    }

    /// [cancel_transfer] 指定された転送 ID のキャンセルトークンを発火させて転送を中断します。
    ///
    /// # 引数
    /// * `transfer_id` - キャンセル対象の転送識別子
    ///
    /// # 戻り値
    /// 対象転送が存在しキャンセルを発火できた場合は `true`、存在しない場合は `false` を返します。
    ///
    /// # 注意点
    /// `transfers` の読み取りロックを取得します。
    pub async fn cancel_transfer(&self, transfer_id: &str) -> bool {
        let guard = self.transfers.read().await;
        if let Some(cancel) = guard.get(transfer_id) {
            cancel.cancel();
            return true;
        }
        false
    }
}

#[derive(Debug, Clone)]
pub struct SessionMachine {
    pub state: SessionState,
    pub policy: SessionSecurityPolicy,
    pub is_tls: bool,
    pub is_prot_p: bool,
    pub pbsz_received: bool,
    pub previous_command: Option<String>,
    pub pending_username: Option<String>,
    pub pending_rnfr_path: Option<String>,
    pub pending_rest_offset: Option<u64>,
    pub session_token: Option<String>,
    pub current_virtual_cwd: String,
    pub transfer_type: TransferType,
    pub user_bandwidth_limit_bps: u64,
    pub client_type: String,
    pub key_exchange_algorithm: String,
    pub is_post_quantum_kex: bool,
}

impl SessionMachine {
    /// [new] 指定されたセキュリティポリシーおよび TLS モードで `SessionMachine` を初期化します。
    ///
    /// # 引数
    /// * `policy` - 平文 FTP 許可や `PROT P` 必須などのセキュリティポリシー
    /// * `is_implicit_tls` - 暗黙的 FTPS 接続として開始するかどうか
    ///
    /// # 戻り値
    /// 初期状態が設定された `SessionMachine` を返します。
    ///
    /// # 注意点
    /// `is_implicit_tls` または `allow_plaintext_ftp` が有効な場合は `Unauthenticated`、それ以外は `Connected` で開始します。
    pub fn new(policy: SessionSecurityPolicy, is_implicit_tls: bool) -> Self {
        let state = if is_implicit_tls || policy.allow_plaintext_ftp {
            SessionState::Unauthenticated
        } else {
            SessionState::Connected
        };

        Self {
            state,
            policy,
            is_tls: is_implicit_tls,
            is_prot_p: false,
            pbsz_received: false,
            previous_command: None,
            pending_username: None,
            pending_rnfr_path: None,
            pending_rest_offset: None,
            session_token: None,
            current_virtual_cwd: String::from("/"),
            transfer_type: TransferType::Image,
            user_bandwidth_limit_bps: 0,
            client_type: String::from("Unknown"),
            key_exchange_algorithm: String::new(),
            is_post_quantum_kex: false,
        }
    }

    /// [validate_command_preconditions] 現在のセッション状態および直前コマンドに基づいて、指定 FTP コマンドの実行可否を検証します。
    ///
    /// # 引数
    /// * `verb` - 大文字正規化済みの FTP コマンド動詞
    ///
    /// # 戻り値
    /// 実行可能な場合は `Ok(())`、状態不正・認証不足・シーケンス違反・未実装の場合は `Err((FTP応答コード, メッセージ))` を返します。
    ///
    /// # 注意点
    /// `Transferring` 中は `ABOR`・`STAT`・`QUIT` のみ許可し、`RNTO` は直前が `RNFR` である必要があります。
    pub fn validate_command_preconditions(&self, verb: &str) -> Result<(), (u16, &'static str)> {
        if self.state == SessionState::Closing {
            return Err((421, "Service not available, closing control connection."));
        }

        if self.state == SessionState::Transferring {
            return match verb {
                "ABOR" | "STAT" | "QUIT" => Ok(()),
                _ => Err((503, "Command not allowed during active transfer.")),
            };
        }

        match verb {
            "NOOP" | "FEAT" | "SYST" | "HELP" | "STAT" | "OPTS" | "QUIT" => Ok(()),
            "AUTH" => {
                if self.state != SessionState::Connected {
                    Err((503, "AUTH not allowed in current state."))
                } else {
                    Ok(())
                }
            }
            "PBSZ" | "PROT" => {
                if !self.is_tls {
                    Err((530, "TLS negotiation required first."))
                } else {
                    Ok(())
                }
            }
            "USER" => {
                if self.state == SessionState::Connected
                    && !self.policy.allow_plaintext_ftp
                    && !self.is_tls
                {
                    Err((530, "Use AUTH TLS first."))
                } else if matches!(
                    self.state,
                    SessionState::DataChannelReady | SessionState::Transferring
                ) {
                    Err((503, "Bad sequence of commands."))
                } else {
                    Ok(())
                }
            }
            "PASS" => {
                if self.state != SessionState::Unauthenticated
                    || self.previous_command.as_deref() != Some("USER")
                    || self.pending_username.is_none()
                {
                    Err((503, "Login with USER first."))
                } else {
                    Ok(())
                }
            }
            "REIN" => {
                if !matches!(
                    self.state,
                    SessionState::Authenticated | SessionState::DataChannelReady
                ) {
                    Err((530, "Not logged in."))
                } else {
                    Ok(())
                }
            }
            "RNTO" => {
                if !matches!(
                    self.state,
                    SessionState::Authenticated | SessionState::DataChannelReady
                ) {
                    return Err((530, "Not logged in."));
                }
                if self.previous_command.as_deref() != Some("RNFR")
                    || self.pending_rnfr_path.is_none()
                {
                    return Err((503, "Bad sequence of commands: RNFR required before RNTO."));
                }
                Ok(())
            }
            "LIST" | "NLST" | "MLSD" | "RETR" | "STOR" | "APPE" | "STOU" => {
                if !matches!(
                    self.state,
                    SessionState::Authenticated | SessionState::DataChannelReady
                ) {
                    return Err((530, "Not logged in."));
                }
                if self.state != SessionState::DataChannelReady {
                    return Err((425, "Use PORT or PASV first."));
                }
                if self.policy.require_prot_p && !self.is_prot_p {
                    return Err((522, "Data connection requires PROT P."));
                }
                Ok(())
            }
            "PWD" | "XPWD" | "CWD" | "XCWD" | "CDUP" | "XCUP" | "MKD" | "XMKD" | "RMD" | "XRMD"
            | "MLST" | "SIZE" | "MDTM" | "REST" | "ALLO" | "DELE" | "RNFR" | "PASV" | "EPSV"
            | "PORT" | "EPRT" | "TYPE" | "MODE" | "STRU" | "ABOR" => {
                if !matches!(
                    self.state,
                    SessionState::Authenticated | SessionState::DataChannelReady
                ) {
                    Err((530, "Not logged in."))
                } else {
                    Ok(())
                }
            }
            _ => Err((502, "Command not implemented.")),
        }
    }

    /// [on_command_completed] コマンド実行完了後に一時状態（`RNFR` パスや `REST` オフセット）のクリアと直前コマンドの記録を行います。
    ///
    /// # 引数
    /// * `verb` - 完了した FTP コマンド動詞
    ///
    /// # 注意点
    /// `RNFR` 以外のコマンドでは `pending_rnfr_path` をクリアし、`REST` およびデータチャネル関連コマンド以外では `pending_rest_offset` をクリアします。
    pub fn on_command_completed(&mut self, verb: &str) {
        if verb != "RNFR" {
            self.pending_rnfr_path = None;
        }
        if !matches!(
            verb,
            "REST" | "PASV" | "EPSV" | "PORT" | "EPRT" | "TYPE" | "MODE" | "STRU"
        ) {
            self.pending_rest_offset = None;
        }
        self.previous_command = Some(verb.to_string());
    }

    /// [reset_on_rein] `REIN` コマンド受信時にセッション状態と認証・作業ディレクトリ情報を初期状態へリセットします。
    ///
    /// # 注意点
    /// 既存の TLS 状態（`is_tls`）およびセキュリティポリシーに応じて初期状態を再設定します。
    pub fn reset_on_rein(&mut self) {
        self.state = if self.is_tls || self.policy.allow_plaintext_ftp {
            SessionState::Unauthenticated
        } else {
            SessionState::Connected
        };
        self.previous_command = None;
        self.pending_username = None;
        self.pending_rnfr_path = None;
        self.pending_rest_offset = None;
        self.session_token = None;
        self.current_virtual_cwd = String::from("/");
        self.transfer_type = TransferType::Image;
        self.user_bandwidth_limit_bps = 0;
    }
}
