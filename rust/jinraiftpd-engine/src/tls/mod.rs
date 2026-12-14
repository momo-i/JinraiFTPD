//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : rustls による FTPS サーバー設定・セッション再開キャッシュ構築および PROT 検証
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-11-21
//! ============================================================================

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
    /// [default] デフォルトの `TlsPolicy`（平文 FTP 禁止・PROT P 必須）を生成します。
    ///
    /// # 戻り値
    /// 既定のセキュリティポリシー設定を返します。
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

/// [build_shared_server_config] 証明書チェーンと秘密鍵から共有 `rustls::ServerConfig` を構築します。
///
/// # 引数
/// * `cert_chain` - DER 形式のサーバー証明書チェーン
/// * `private_key` - DER 形式のサーバー秘密鍵
///
/// # 戻り値
/// セッション再開キャッシュと TLS 1.3 チケット設定を含む `Ok(Arc<ServerConfig>)`、構築失敗時は `Err(TlsError)` を返します。
///
/// # 注意点
/// FileZilla / WinSCP 等のデータチャネル TLS セッション再開に対応するため、メモリキャッシュ（4096 エントリ）および Ticketer を有効化します。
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

/// [create_tls_acceptor] 共有サーバー設定から `tokio_rustls::TlsAcceptor` を生成します。
///
/// # 引数
/// * `server_config` - 共有の `rustls::ServerConfig`
///
/// # 戻り値
/// 生成された `TlsAcceptor` インスタンスを返します。
///
/// # 注意点
/// 特になし。
pub fn create_tls_acceptor(server_config: Arc<ServerConfig>) -> TlsAcceptor {
    TlsAcceptor::from(server_config)
}

/// [validate_prot_command] `PROT` コマンドの保護レベル引数をポリシーに従って検証します。
///
/// # 引数
/// * `arg` - `PROT` コマンドの引数（`"P"`, `"C"` 等）
/// * `require_prot_p` - `PROT P` を必須とするかどうか
///
/// # 戻り値
/// `PROT P` の場合は `Ok(true)`、ポリシー許可下の `PROT C` は `Ok(false)`、拒否または未対応引数は `Err((FTP応答コード, メッセージ))` を返します。
///
/// # 注意点
/// `require_prot_p` が `true` の場合、`C` / `S` / `E` は 534 エラーで拒否されます。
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
///
/// # 引数
/// * `is_prot_p` - 現在のセッションで `PROT P` が有効かどうか
/// * `require_prot_p` - `PROT P` を必須とするポリシーかどうか
///
/// # 戻り値
/// 要件を満たしている場合は `Ok(())`、未満足の場合は `Err((522, メッセージ))` を返します。
///
/// # 注意点
/// 特になし。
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
