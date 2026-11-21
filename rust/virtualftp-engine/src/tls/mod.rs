use rustls::pki_types::{CertificateDer, PrivateKeyDer};
use rustls::server::ServerSessionMemoryCache;
use rustls::ServerConfig;
use std::sync::Arc;
use thiserror::Error;
use tokio_rustls::TlsAcceptor;

#[derive(Debug, Error)]
pub enum TlsError {
    #[error("TLS configuration error: {0}")]
    Configuration(String),
}

#[derive(Debug, Clone, Copy)]
pub struct TlsPolicy {
    pub allow_plaintext_ftp: bool,
    pub require_prot_p: bool,
}

impl Default for TlsPolicy {
    fn default() -> Self {
        Self {
            allow_plaintext_ftp: false,
            require_prot_p: true,
        }
    }
}

pub fn build_shared_server_config(
    cert_chain: Vec<CertificateDer<'static>>,
    private_key: PrivateKeyDer<'static>,
) -> Result<Arc<ServerConfig>, TlsError> {
    let provider = Arc::new(rustls::crypto::ring::default_provider());
    let mut config = ServerConfig::builder_with_provider(provider)
        .with_protocol_versions(&[&rustls::version::TLS12, &rustls::version::TLS13])
        .map_err(|e| TlsError::Configuration(e.to_string()))?
        .with_no_client_auth()
        .with_single_cert(cert_chain, private_key)
        .map_err(|e| TlsError::Configuration(e.to_string()))?;

    // Mandatory for FileZilla / WinSCP FTPS data channel TLS session resumption (TLS 1.2 & 1.3)
    config.session_storage = ServerSessionMemoryCache::new(4096);
    config.ticketer = rustls::crypto::ring::Ticketer::new()
        .map_err(|e| TlsError::Configuration(e.to_string()))?;
    config.send_tls13_tickets = 4;

    Ok(Arc::new(config))
}

pub fn create_tls_acceptor(server_config: Arc<ServerConfig>) -> TlsAcceptor {
    TlsAcceptor::from(server_config)
}

pub fn validate_prot_command(
    arg: Option<&str>,
    require_prot_p: bool,
) -> Result<bool, (u16, &'static str)> {
    let level = arg.map(str::trim).unwrap_or("").to_ascii_uppercase();

    match level.as_str() {
        "P" => Ok(true),
        "C" | "S" | "E" if require_prot_p => {
            Err((534, "Protection level denied; PROT P is required."))
        }
        "C" => Ok(false),
        _ => Err((504, "Command not implemented for that parameter.")),
    }
}

pub fn ensure_data_protection(
    is_prot_p: bool,
    require_prot_p: bool,
) -> Result<(), (u16, &'static str)> {
    if require_prot_p && !is_prot_p {
        return Err((
            522,
            "Data connection cannot be opened with this PROT setting; PROT P required.",
        ));
    }
    Ok(())
}
