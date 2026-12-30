//! ============================================================================
//! ファイル名 : main.rs
//! 機能概要   : jinraiftpd-engine バイナリのエントリーポイントと設定読み込み・起動制御
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-30
//! ============================================================================

use jinraiftpd_engine::ipc::IpcEndpoint;
use jinraiftpd_engine::path_utils::{is_windows_unc_path, normalize_windows_path};
use jinraiftpd_engine::server::{EngineConfig, FtpServer};
use jinraiftpd_engine::session::SessionSecurityPolicy;
use jinraiftpd_engine::tls::{
    parse_certificate_chain, resolve_sibling_chain_pem_path, SharedTlsConfigSet,
};
use rustls::pki_types::PrivateKeyDer;
use std::net::{IpAddr, SocketAddr};
#[cfg(not(windows))]
use std::path::PathBuf;
use tracing::{error, info};

/// [main] 環境変数からエンジン設定を読み込み、FTP/FTPS サーバーを起動して終了シグナルを待機します。
///
/// # 戻り値
/// サーバーが正常終了した場合は `Ok(())`、初期化または実行時エラーが発生した場合は `Err` を返します。
///
/// # 注意点
/// Ctrl+C（Unix 環境では SIGTERM も対象）を受信するとグレースフルシャットダウンを開始します。
#[tokio::main]
async fn main() -> Result<(), Box<dyn std::error::Error>> {
    if std::env::args()
        .skip(1)
        .any(|a| a == "--version" || a == "-V")
    {
        println!("jinraiftpd-engine {}", env!("CARGO_PKG_VERSION"));
        return Ok(());
    }

    tracing_subscriber::fmt()
        .with_env_filter(tracing_subscriber::EnvFilter::from_default_env())
        .init();

    let engine_id =
        std::env::var("JINRAIFTPD_ENGINE_ID").unwrap_or_else(|_| String::from("engine-01"));

    let ipc_endpoint = match std::env::var("JINRAIFTPD_IPC_ENDPOINT") {
        Ok(val) if !val.is_empty() => {
            #[cfg(windows)]
            {
                IpcEndpoint::WindowsNamedPipe(val)
            }
            #[cfg(not(windows))]
            {
                IpcEndpoint::UnixSocket(PathBuf::from(val))
            }
        }
        _ => IpcEndpoint::default(),
    };

    let control_port: u16 = std::env::var("JINRAIFTPD_FTP_PORT")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(21);
    let bind_ips: Vec<IpAddr> = std::env::var("JINRAIFTPD_FTP_BIND_IPS")
        .ok()
        .map(|csv| {
            csv.split(',')
                .filter_map(|part| part.trim().parse::<IpAddr>().ok())
                .collect::<Vec<_>>()
        })
        .filter(|ips| !ips.is_empty())
        .unwrap_or_else(|| vec![IpAddr::from([0, 0, 0, 0]), IpAddr::from([0u16; 8])]);

    let control_bind_addrs: Vec<SocketAddr> = bind_ips
        .iter()
        .map(|ip| SocketAddr::new(*ip, control_port))
        .collect();
    let control_bind_addr = control_bind_addrs
        .first()
        .copied()
        .unwrap_or_else(|| SocketAddr::from(([0, 0, 0, 0], control_port)));

    let implicit_port_opt = std::env::var("JINRAIFTPD_IMPLICIT_FTPS_PORT")
        .ok()
        .and_then(|s| s.parse::<u16>().ok());
    let implicit_tls_bind_addrs: Vec<SocketAddr> = match implicit_port_opt {
        Some(p) => bind_ips.iter().map(|ip| SocketAddr::new(*ip, p)).collect(),
        None => Vec::new(),
    };
    let implicit_tls_bind_addr = implicit_tls_bind_addrs.first().copied();

    let pasv_port_start: u16 = std::env::var("JINRAIFTPD_PASV_START")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(50000);
    let pasv_port_end: u16 = std::env::var("JINRAIFTPD_PASV_END")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(50100);

    let allow_plaintext_ftp = std::env::var("JINRAIFTPD_ALLOW_PLAINTEXT")
        .map(|v| v == "1" || v.eq_ignore_ascii_case("true"))
        .unwrap_or(false);
    let require_prot_p = std::env::var("JINRAIFTPD_REQUIRE_PROT_P")
        .map(|v| v != "0" && !v.eq_ignore_ascii_case("false"))
        .unwrap_or(true);

    let shared_tls_configs = match (
        std::env::var("JINRAIFTPD_TLS_CERT_DER"),
        std::env::var("JINRAIFTPD_TLS_KEY_DER"),
    ) {
        (Ok(cert_path), Ok(key_path)) => {
            let resolved_cert_path = if cfg!(windows) && is_windows_unc_path(&cert_path) {
                normalize_windows_path(&cert_path)?
            } else {
                cert_path
            };
            let resolved_key_path = if cfg!(windows) && is_windows_unc_path(&key_path) {
                normalize_windows_path(&key_path)?
            } else {
                key_path
            };
            let cert_bytes = tokio::fs::read(&resolved_cert_path).await?;
            let key_bytes = tokio::fs::read(&resolved_key_path).await?;
            let chain_pem_path = match std::env::var("JINRAIFTPD_TLS_CERT_CHAIN_PEM") {
                Ok(p) if !p.trim().is_empty() => {
                    if cfg!(windows) && is_windows_unc_path(&p) {
                        normalize_windows_path(&p)?
                    } else {
                        p
                    }
                }
                _ => resolve_sibling_chain_pem_path(&resolved_cert_path)
                    .to_string_lossy()
                    .into_owned(),
            };
            let chain_pem_bytes = if std::path::Path::new(&chain_pem_path).exists() {
                Some(tokio::fs::read(&chain_pem_path).await?)
            } else {
                None
            };
            let cert_chain = parse_certificate_chain(chain_pem_bytes.as_deref(), &cert_bytes)?;
            info!(
                cert_count = cert_chain.len(),
                used_chain_pem = chain_pem_bytes.is_some(),
                "Loaded FTPS TLS certificate chain"
            );
            let key = PrivateKeyDer::Pkcs8(key_bytes.into());
            Some(SharedTlsConfigSet::from_cert_and_key(cert_chain, key)?)
        }
        _ => None,
    };

    let config = EngineConfig {
        engine_id: engine_id.clone(),
        engine_version: String::from(env!("CARGO_PKG_VERSION")),
        ipc_endpoint,
        control_bind_addr,
        control_bind_addrs: control_bind_addrs.clone(),
        implicit_tls_bind_addr,
        implicit_tls_bind_addrs,
        pasv_port_start,
        pasv_port_end,
        security_policy: SessionSecurityPolicy {
            allow_plaintext_ftp,
            require_prot_p,
        },
    };

    let endpoints_display = control_bind_addrs
        .iter()
        .map(ToString::to_string)
        .collect::<Vec<_>>()
        .join(", ");
    info!(
        engine_id = %engine_id,
        control_addrs = %endpoints_display,
        "Starting jinraiftpd-engine"
    );

    let server = FtpServer::new_with_tls_configs(config, shared_tls_configs);
    let shutdown = server.shutdown_token();
    tokio::spawn(async move {
        let ctrl_c = tokio::signal::ctrl_c();
        #[cfg(unix)]
        {
            if let Ok(mut sigterm) =
                tokio::signal::unix::signal(tokio::signal::unix::SignalKind::terminate())
            {
                tokio::select! {
                    _ = ctrl_c => {},
                    _ = sigterm.recv() => {},
                }
            } else {
                let _ = ctrl_c.await;
            }
        }
        #[cfg(not(unix))]
        {
            let _ = ctrl_c.await;
        }
        info!("Shutdown signal received; stopping jinraiftpd-engine gracefully");
        shutdown.cancel();
    });

    if let Err(e) = server.run().await {
        error!(error = %e, "jinraiftpd-engine exited with error");
        return Err(e.into());
    }

    Ok(())
}
