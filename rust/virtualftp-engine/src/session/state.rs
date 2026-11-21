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
    pub fn new() -> Self {
        Self::default()
    }

    pub async fn register_session(&self, session_token: String, token: CancellationToken) {
        let mut guard = self.sessions.write().await;
        guard.insert(session_token, token);
    }

    pub async fn unregister_session(&self, session_token: &str) {
        let mut guard = self.sessions.write().await;
        guard.remove(session_token);
    }

    pub async fn revoke_session(&self, session_token: &str) -> bool {
        let guard = self.sessions.read().await;
        if let Some(cancel) = guard.get(session_token) {
            cancel.cancel();
            return true;
        }
        false
    }

    pub async fn register_transfer(&self, transfer_id: String, token: CancellationToken) {
        let mut guard = self.transfers.write().await;
        guard.insert(transfer_id, token);
    }

    pub async fn unregister_transfer(&self, transfer_id: &str) {
        let mut guard = self.transfers.write().await;
        guard.remove(transfer_id);
    }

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
}

impl SessionMachine {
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
        }
    }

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
