//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : rustls (aws-lc-rs) による FTPS サーバー設定・耐量子ハイブリッド鍵交換優先化・セッション再開構築および PROT 検証
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-28
//! ============================================================================

use rustls::crypto::aws_lc_rs::kx_group;
use rustls::crypto::SupportedKxGroup;
use rustls::pki_types::{CertificateDer, PrivateKeyDer};
use rustls::server::ServerSessionMemoryCache;
use rustls::{NamedGroup, ServerConfig, ServerConnection};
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
    /// [default] デフォルトの `TlsPolicy`（平文 FTP 禁止・PROT P 必須）を生成します。
    fn default() -> Self {
        Self {
            allow_plaintext_ftp: false,
            require_prot_p: true,
        }
    }
}

/// TLS ハンドシェイク完了後に抽出された鍵交換・プロトコル情報。
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct TlsHandshakeInfo {
    pub key_exchange_algorithm: String,
    pub is_post_quantum_kex: bool,
    pub protocol_version: String,
    pub cipher_suite: String,
}

/// 耐量子ハイブリッド優先 (`true`) と従来鍵交換のみ (`false`) の共有 `ServerConfig` ペア。
///
/// ランタイム設定変更時に既存接続を切断せず、新規接続から即座に適用するために保持します。
#[derive(Clone)]
pub struct SharedTlsConfigSet {
    pqc_preferred: Arc<ServerConfig>,
    classical_only: Arc<ServerConfig>,
}

impl SharedTlsConfigSet {
    /// [from_cert_and_key] 同一証明書・秘密鍵から耐量子優先版と従来鍵交換版の `ServerConfig` ペアを構築します。
    pub fn from_cert_and_key(
        cert_chain: Vec<CertificateDer<'static>>,
        private_key: PrivateKeyDer<'static>,
    ) -> Result<Self, TlsError> {
        let pqc_preferred =
            build_shared_server_config_with_pqc(cert_chain.clone(), private_key.clone_key(), true)?;
        let classical_only = build_shared_server_config_with_pqc(cert_chain, private_key, false)?;
        Ok(Self {
            pqc_preferred,
            classical_only,
        })
    }

    /// [from_single] 単一の `ServerConfig` をラップした互換セットを生成します。
    pub fn from_single(config: Arc<ServerConfig>) -> Self {
        Self {
            pqc_preferred: config.clone(),
            classical_only: config,
        }
    }

    /// [select] 設定フラグに応じて使用する `ServerConfig` を返します。
    pub fn select(&self, prefer_post_quantum: bool) -> Arc<ServerConfig> {
        if prefer_post_quantum {
            self.pqc_preferred.clone()
        } else {
            self.classical_only.clone()
        }
    }
}

/// [is_post_quantum_kx_group] 鍵交換グループ名が耐量子ハイブリッドまたは PQC グループかどうかを判定します。
pub fn is_post_quantum_kx_group(name: &str) -> bool {
    let lower = name.to_ascii_lowercase();
    lower.contains("mlkem") || lower.contains("kyber") || lower.contains("sntrup")
}

/// [format_kx_group_name] `rustls::crypto::SupportedKxGroup` を人間可読な標準グループ名文字列へ変換します。
pub fn format_kx_group_name(group: &'static dyn SupportedKxGroup) -> String {
    match group.name() {
        NamedGroup::X25519MLKEM768 => String::from("X25519MLKEM768"),
        NamedGroup::secp256r1MLKEM768 => String::from("secp256r1MLKEM768"),
        NamedGroup::MLKEM768 => String::from("MLKEM768"),
        NamedGroup::X25519 => String::from("X25519"),
        NamedGroup::secp256r1 => String::from("secp256r1"),
        NamedGroup::secp384r1 => String::from("secp384r1"),
        NamedGroup::secp521r1 => String::from("secp521r1"),
        other => format!("{other:?}"),
    }
}

/// [extract_tls_handshake_info] ハンドシェイク完了後の `rustls::ServerConnection` から鍵交換情報を抽出します。
pub fn extract_tls_handshake_info(conn: &ServerConnection) -> TlsHandshakeInfo {
    let key_exchange_algorithm = conn
        .negotiated_key_exchange_group()
        .map(format_kx_group_name)
        .unwrap_or_default();
    let is_post_quantum_kex = is_post_quantum_kx_group(&key_exchange_algorithm);
    let protocol_version = conn
        .protocol_version()
        .map(|v| format!("{v:?}"))
        .unwrap_or_default();
    let cipher_suite = conn
        .negotiated_cipher_suite()
        .map(|s| format!("{:?}", s.suite()))
        .unwrap_or_default();

    TlsHandshakeInfo {
        key_exchange_algorithm,
        is_post_quantum_kex,
        protocol_version,
        cipher_suite,
    }
}

/// [build_shared_server_config_with_pqc] 耐量子ハイブリッド鍵交換優先化オプション付きで共有 `rustls::ServerConfig` を構築します。
///
/// # 引数
/// * `cert_chain` - DER 形式のサーバー証明書チェーン
/// * `private_key` - DER 形式のサーバー秘密鍵
/// * `prefer_post_quantum` - `true` 時は `X25519MLKEM768` を最優先提示し、`false` 時は従来鍵交換のみ提示します
///
/// # 戻り値
/// セッション再開キャッシュと TLS 1.3 チケット設定を含む `Ok(Arc<ServerConfig>)`、構築失敗時は `Err(TlsError)`
pub fn build_shared_server_config_with_pqc(
    cert_chain: Vec<CertificateDer<'static>>,
    private_key: PrivateKeyDer<'static>,
    prefer_post_quantum: bool,
) -> Result<Arc<ServerConfig>, TlsError> {
    let mut provider = rustls::crypto::aws_lc_rs::default_provider();
    provider.kx_groups = if prefer_post_quantum {
        vec![
            kx_group::X25519MLKEM768,
            kx_group::X25519,
            kx_group::SECP256R1,
            kx_group::SECP384R1,
        ]
    } else {
        vec![kx_group::X25519, kx_group::SECP256R1, kx_group::SECP384R1]
    };

    let mut config = ServerConfig::builder_with_provider(Arc::new(provider))
        .with_protocol_versions(&[&rustls::version::TLS12, &rustls::version::TLS13])
        .map_err(|e| TlsError::Configuration(e.to_string()))?
        .with_no_client_auth()
        .with_single_cert(cert_chain, private_key)
        .map_err(|e| TlsError::Configuration(e.to_string()))?;

    // Mandatory for FileZilla / WinSCP FTPS data channel TLS session resumption (TLS 1.2 & 1.3)
    config.session_storage = ServerSessionMemoryCache::new(4096);
    config.ticketer = rustls::crypto::aws_lc_rs::Ticketer::new()
        .map_err(|e| TlsError::Configuration(e.to_string()))?;
    config.send_tls13_tickets = 4;

    Ok(Arc::new(config))
}

/// [build_shared_server_config] 既定（耐量子ハイブリッド最優先＋従来自動フォールバック）で共有 `rustls::ServerConfig` を構築します。
pub fn build_shared_server_config(
    cert_chain: Vec<CertificateDer<'static>>,
    private_key: PrivateKeyDer<'static>,
) -> Result<Arc<ServerConfig>, TlsError> {
    build_shared_server_config_with_pqc(cert_chain, private_key, true)
}

/// [create_tls_acceptor] 共有サーバー設定から `tokio_rustls::TlsAcceptor` を生成します。
pub fn create_tls_acceptor(server_config: Arc<ServerConfig>) -> TlsAcceptor {
    TlsAcceptor::from(server_config)
}

/// [validate_prot_command] `PROT` コマンドの保護レベル引数をポリシーに従って検証します。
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

/// [ensure_data_protection] データ転送開始前に `PROT P` ポリシー要件を満たしているか検証します。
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
