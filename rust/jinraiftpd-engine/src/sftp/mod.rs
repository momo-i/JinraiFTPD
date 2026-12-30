//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : SFTP v3 リスナーの動的起動・停止・再ロード管理および接続ライフサイクル統合
//! 作成者     : momo-i
//! 作成日     : 2026-12-27
//! 更新日     : 2026-12-30
//! ============================================================================

pub mod handles;
pub mod kex_observer;
pub mod path;
pub mod rate_limiter;
pub mod sftp_handler;
pub mod ssh_handler;

use std::borrow::Cow;
use std::collections::HashMap;
use std::net::{IpAddr, SocketAddr};
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::Duration;

use russh::keys::{decode_secret_key, PrivateKey};
use russh::server::Config as SshConfig;
use russh::{Disconnect, MethodKind, MethodSet, SshId};
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::{mpsc, watch, Mutex as AsyncMutex};
use tokio_util::sync::CancellationToken;
use tracing::{error, info, warn};

use crate::connection::bind_tcp_listener_v6only;
use crate::ipc::proto::v1::{EngineEvent, RuntimeLimits, SshHostKeyData};
use crate::ipc::IpcClient;
use crate::metrics::EngineMetrics;
use crate::server::{
    check_client_ip_policy, emit_engine_log, release_client_ip, DynamicConnectionLimiter,
};
use crate::session::SessionRegistry;

use self::kex_observer::{build_preferred_kex, KexObservingStream, SharedNegotiatedKex};
use self::rate_limiter::{RateLimitRejection, SftpConnectionRateLimiter, SharedHandshakePermit};
use self::ssh_handler::{SharedSftpSession, SshConnectionHandler, MAX_AUTH_ATTEMPTS};

/// ハードニング済み SFTP 暗号アルゴリズム一覧（AEAD および CTR のみ。CBC を除外）。
const HARDENED_CIPHERS: &[russh::cipher::Name] = &[
    russh::cipher::CHACHA20_POLY1305,
    russh::cipher::AES_256_GCM,
    russh::cipher::AES_256_CTR,
    russh::cipher::AES_192_CTR,
    russh::cipher::AES_128_CTR,
];

/// ハードニング済み SFTP MAC アルゴリズム一覧（EtM 方式のみ）。
const HARDENED_MACS: &[russh::mac::Name] =
    &[russh::mac::HMAC_SHA512_ETM, russh::mac::HMAC_SHA256_ETM];

/// ハードニング済み SFTP 圧縮アルゴリズム一覧（CRIME/BREACH 対策のため圧縮無効のみ）。
const HARDENED_COMPRESSION: &[russh::compression::Name] = &[russh::compression::NONE];

/// SSH 識別バナー文字列。
const SFTP_SERVER_ID: &str = "SSH-2.0-JinraiFTPD";

/// 接続識別子生成用シーケンス。
static SFTP_CONN_SEQ: AtomicU64 = AtomicU64::new(1);

/// SFTP スーパーバイザ起動に必要な共有依存コンテキスト。
pub struct SftpSupervisorContext {
    pub ipc: IpcClient,
    pub engine_id: String,
    pub limits_rx: watch::Receiver<RuntimeLimits>,
    pub event_tx: mpsc::Sender<EngineEvent>,
    pub registry: SessionRegistry,
    pub metrics: Arc<EngineMetrics>,
    pub conn_limiter: Arc<DynamicConnectionLimiter>,
    pub ip_tracker: Arc<Mutex<HashMap<IpAddr, usize>>>,
    pub rate_limiter: Arc<SftpConnectionRateLimiter>,
    pub fallback_bind_addrs: Vec<SocketAddr>,
}

/// リスナー再バインド判定用の比較キー。
#[derive(Debug, Clone, PartialEq, Eq)]
struct SftpReloadKey {
    enabled: bool,
    port: u16,
    bind_ips: Vec<IpAddr>,
    host_key_fingerprints: Vec<(String, usize)>,
    idle_timeout_secs: u64,
    allow_password_auth: bool,
    allow_public_key_auth: bool,
    require_public_key: bool,
    prefer_post_quantum_key_exchange: bool,
}

/// [decode_ssh_host_keys] `RuntimeLimits.ssh_host_keys` の PEM 文字列群を `russh::keys::PrivateKey` へデコードします。
///
/// # 引数
/// * `keys` - IPC 経由で受信した SSH ホスト鍵データ一覧
///
/// # 戻り値
/// 正常にデコードできた `PrivateKey` のベクタ（無効鍵はスキップ）
///
/// # 注意点
/// 秘密鍵 PEM の内容はエラーログにも絶対に出力しません。
pub fn decode_ssh_host_keys(keys: &[SshHostKeyData]) -> Vec<PrivateKey> {
    let mut decoded = Vec::new();
    for entry in keys {
        let pem = entry.private_key_pem.trim();
        if pem.is_empty() {
            continue;
        }
        match decode_secret_key(pem, None) {
            Ok(pk) => decoded.push(pk),
            Err(_) => {
                warn!(
                    algorithm = %entry.algorithm,
                    fingerprint = %entry.fingerprint_sha256,
                    "Failed to decode SSH host key PEM; skipping key"
                );
            }
        }
    }
    decoded
}

/// [build_ssh_server_config] ランタイム制限設定とホスト鍵からハードニング済み `russh::server::Config` を構築します。
///
/// # 引数
/// * `limits` - 最新のランタイム制限設定
/// * `host_keys` - デコード済み SSH ホスト鍵群
///
/// # 戻り値
/// 初期化された `Arc<russh::server::Config>`
///
/// # 注意点
/// `none` や `keyboard-interactive` は許可せず、`password` と `publickey` のみをポリシーに応じて提示します。
pub fn build_ssh_server_config(
    limits: &RuntimeLimits,
    host_keys: Vec<PrivateKey>,
) -> Arc<SshConfig> {
    let mut methods = MethodSet::empty();
    if limits.sftp_allow_public_key_auth {
        methods.push(MethodKind::PublicKey);
    }
    if limits.sftp_allow_password_auth && !limits.sftp_require_public_key {
        methods.push(MethodKind::Password);
    }

    let idle_secs = u64::from(limits.idle_timeout_seconds.max(10));
    let preferred = russh::Preferred {
        kex: build_preferred_kex(limits.prefer_post_quantum_key_exchange),
        cipher: Cow::Borrowed(HARDENED_CIPHERS),
        mac: Cow::Borrowed(HARDENED_MACS),
        compression: Cow::Borrowed(HARDENED_COMPRESSION),
        ..russh::Preferred::default()
    };
    Arc::new(SshConfig {
        server_id: SshId::Standard(Cow::Borrowed(SFTP_SERVER_ID)),
        methods,
        auth_rejection_time: Duration::from_millis(200),
        auth_rejection_time_initial: Some(Duration::from_millis(0)),
        keys: host_keys,
        max_auth_attempts: MAX_AUTH_ATTEMPTS,
        inactivity_timeout: Some(Duration::from_secs(idle_secs)),
        nodelay: true,
        preferred,
        ..Default::default()
    })
}

/// [resolve_sftp_bind_ips] `RuntimeLimits` またはフォールバックアドレスから SFTP バインド対象 IP 一覧を解決します。
///
/// # 引数
/// * `limits` - 最新のランタイム制限設定
/// * `fallback_addrs` - FTP 制御チャネルで使用中のアドレス一覧
///
/// # 戻り値
/// バインド対象 `IpAddr` のベクタ
///
/// # 注意点
/// 特になし。
fn resolve_sftp_bind_ips(limits: &RuntimeLimits, fallback_addrs: &[SocketAddr]) -> Vec<IpAddr> {
    let parsed: Vec<IpAddr> = limits
        .resolved_bind_ips
        .iter()
        .filter_map(|s| s.trim().parse::<IpAddr>().ok())
        .collect();
    if !parsed.is_empty() {
        return parsed;
    }
    if !fallback_addrs.is_empty() {
        return fallback_addrs.iter().map(|a| a.ip()).collect();
    }
    vec![IpAddr::from([0, 0, 0, 0])]
}

/// [build_reload_key] リスナー再バインド要否を判定するための比較キーを生成します。
///
/// # 引数
/// * `limits` - 最新のランタイム制限設定
/// * `fallback_addrs` - フォールバックアドレス一覧
///
/// # 戻り値
/// `SftpReloadKey`
///
/// # 注意点
/// 秘密鍵本体は保持せず、フィンガープリントと長さのみを保持します。
fn build_reload_key(limits: &RuntimeLimits, fallback_addrs: &[SocketAddr]) -> SftpReloadKey {
    let port = if limits.sftp_port > 0 && limits.sftp_port <= 65_535 {
        limits.sftp_port as u16
    } else {
        22
    };
    let host_key_fingerprints = limits
        .ssh_host_keys
        .iter()
        .map(|k| (k.fingerprint_sha256.clone(), k.private_key_pem.len()))
        .collect();
    SftpReloadKey {
        enabled: limits.sftp_enabled,
        port,
        bind_ips: resolve_sftp_bind_ips(limits, fallback_addrs),
        host_key_fingerprints,
        idle_timeout_secs: u64::from(limits.idle_timeout_seconds.max(10)),
        allow_password_auth: limits.sftp_allow_password_auth,
        allow_public_key_auth: limits.sftp_allow_public_key_auth,
        require_public_key: limits.sftp_require_public_key,
        prefer_post_quantum_key_exchange: limits.prefer_post_quantum_key_exchange,
    }
}

/// [spawn_sftp_supervisor] `RuntimeLimits` の変化を監視して SFTP リスナーを動的に起動・停止・再バインドするタスクを起動します。
///
/// # 引数
/// * `ctx` - SFTP スーパーバイザの共有コンテキスト
/// * `shutdown` - サーバー全体グレースフルシャットダウン用トークン
///
/// # 戻り値
/// スーパーバイザタスクの `JoinHandle<()>`
///
/// # 注意点
/// リスナー設定変更時は旧 accept タスクのみを停止し、既に確立済みの SFTP セッションは維持します。
pub fn spawn_sftp_supervisor(
    ctx: SftpSupervisorContext,
    shutdown: CancellationToken,
) -> tokio::task::JoinHandle<()> {
    tokio::spawn(async move {
        let mut limits_rx = ctx.limits_rx.clone();
        let mut active_key: Option<SftpReloadKey> = None;
        let mut listener_cancel = CancellationToken::new();
        let mut accept_handles: Vec<tokio::task::JoinHandle<()>> = Vec::new();

        loop {
            let cur_limits = limits_rx.borrow().clone();
            let next_key = build_reload_key(&cur_limits, &ctx.fallback_bind_addrs);

            if active_key.as_ref() != Some(&next_key) {
                // 旧 accept ループのみを停止する（既存接続は shutdown の子トークンのまま維持）
                listener_cancel.cancel();
                for h in accept_handles.drain(..) {
                    let _ = h.await;
                }
                listener_cancel = CancellationToken::new();
                active_key = Some(next_key.clone());

                if next_key.enabled {
                    let host_keys = decode_ssh_host_keys(&cur_limits.ssh_host_keys);
                    if host_keys.is_empty() {
                        error!("SFTP is enabled, but no valid SSH host keys are configured; skipping listener startup");
                        emit_engine_log(
                            &ctx.event_tx,
                            &ctx.engine_id,
                            "ERROR",
                            "SFTP",
                            String::from("SFTP が有効ですが有効な SSH ホスト鍵が 0 件のため、待受をスキップしました"),
                        );
                    } else {
                        let ssh_config = build_ssh_server_config(&cur_limits, host_keys);
                        let mut bound_display = Vec::new();
                        for ip in &next_key.bind_ips {
                            let addr = SocketAddr::new(*ip, next_key.port);
                            match bind_tcp_listener_v6only(addr) {
                                Ok(listener) => {
                                    let actual = listener.local_addr().unwrap_or(addr);
                                    bound_display.push(actual.to_string());
                                    accept_handles.push(spawn_accept_loop(
                                        listener,
                                        actual,
                                        ssh_config.clone(),
                                        &ctx,
                                        listener_cancel.clone(),
                                        shutdown.clone(),
                                    ));
                                }
                                Err(e) => {
                                    error!(addr = %addr, error = %e, "Failed to bind SFTP listener");
                                    emit_engine_log(
                                        &ctx.event_tx,
                                        &ctx.engine_id,
                                        "ERROR",
                                        "SFTP",
                                        format!(
                                            "SFTP リスナーのバインドに失敗しました ({addr}): {e}"
                                        ),
                                    );
                                }
                            }
                        }
                        if !bound_display.is_empty() {
                            let joined = bound_display.join(", ");
                            info!(endpoints = %joined, "SFTP listeners bound successfully");
                            emit_engine_log(
                                &ctx.event_tx,
                                &ctx.engine_id,
                                "NOTICE",
                                "SFTP",
                                format!("SFTP 待受を開始しました: {joined}"),
                            );
                        }
                    }
                } else {
                    info!("SFTP listener disabled by configuration");
                }
            }

            tokio::select! {
                _ = shutdown.cancelled() => break,
                changed = limits_rx.changed() => {
                    if changed.is_err() {
                        break;
                    }
                }
            }
        }

        listener_cancel.cancel();
        for h in accept_handles.drain(..) {
            let _ = h.await;
        }
        info!("SFTP supervisor stopped");
    })
}

/// [spawn_accept_loop] バインド済み TCP リスナーで SFTP 接続を受け付けるタスクを起動します。
///
/// # 引数
/// * `listener` - 待受済み `TcpListener`
/// * `bound_addr` - 待受アドレス
/// * `ssh_config` - `russh::server::Config`
/// * `ctx` - スーパーバイザ共有コンテキスト
/// * `listener_cancel` - リスナー再バインド・停止用トークン
/// * `shutdown` - サーバー全体停止用トークン
///
/// # 戻り値
/// accept ループタスクの `JoinHandle<()>`
///
/// # 注意点
/// メンテナンスモード・除外 IP・IP 単位上限・全体上限・通常ユーザー上限を適用します。
fn spawn_accept_loop(
    listener: TcpListener,
    bound_addr: SocketAddr,
    ssh_config: Arc<SshConfig>,
    ctx: &SftpSupervisorContext,
    listener_cancel: CancellationToken,
    shutdown: CancellationToken,
) -> tokio::task::JoinHandle<()> {
    let ipc = ctx.ipc.clone();
    let limits_rx = ctx.limits_rx.clone();
    let event_tx = ctx.event_tx.clone();
    let registry = ctx.registry.clone();
    let metrics = ctx.metrics.clone();
    let conn_limiter = ctx.conn_limiter.clone();
    let ip_tracker = ctx.ip_tracker.clone();
    let rate_limiter = ctx.rate_limiter.clone();

    tokio::spawn(async move {
        loop {
            tokio::select! {
                _ = shutdown.cancelled() => break,
                _ = listener_cancel.cancelled() => break,
                res = listener.accept() => {
                    match res {
                        Ok((stream, peer_addr)) => {
                            let cur_limits = limits_rx.borrow().clone();
                            if !cur_limits.sftp_enabled || cur_limits.maintenance_mode || !ipc.is_healthy() {
                                drop(stream);
                                continue;
                            }
                            // DHEat DoS (CVE-2002-20001) 緩和: KEX 開始前に IP 単位レート制限および未認証同時ハンドシェイク制限を適用
                            let handshake_permit = match rate_limiter.try_acquire(peer_addr.ip()) {
                                Ok(permit) => permit,
                                Err(decision) => {
                                    if decision.should_log {
                                        let reason_label = match decision.reason {
                                            RateLimitRejection::RateExceeded => "rate_exceeded",
                                            RateLimitRejection::TooManyConcurrentHandshakes => "too_many_concurrent_handshakes",
                                        };
                                        warn!(peer = %peer_addr.ip(), reason = reason_label, "SFTP connection throttled before KEX");
                                    }
                                    drop(stream);
                                    continue;
                                }
                            };
                            if cur_limits.max_normal_users > 0
                                && metrics.snapshot_active_connections() >= u64::from(cur_limits.max_normal_users)
                            {
                                drop(handshake_permit);
                                drop(stream);
                                continue;
                            }
                            if !check_client_ip_policy(&ip_tracker, peer_addr.ip(), &cur_limits) {
                                drop(handshake_permit);
                                drop(stream);
                                continue;
                            }
                            let Some(permit) = conn_limiter.try_acquire(cur_limits.max_connections) else {
                                release_client_ip(&ip_tracker, peer_addr.ip());
                                drop(handshake_permit);
                                drop(stream);
                                continue;
                            };

                            let c_ipc = ipc.clone();
                            let c_limits_rx = limits_rx.clone();
                            let c_event_tx = event_tx.clone();
                            let c_registry = registry.clone();
                            let c_metrics = metrics.clone();
                            let c_ip_tracker = ip_tracker.clone();
                            let c_ssh_cfg = ssh_config.clone();
                            let c_session_cancel = shutdown.child_token();

                            tokio::spawn(async move {
                                let _permit = permit;
                                handle_sftp_connection_with_permit(
                                    stream,
                                    peer_addr,
                                    c_ssh_cfg,
                                    c_ipc,
                                    c_limits_rx,
                                    c_event_tx,
                                    c_registry,
                                    c_metrics,
                                    c_ip_tracker,
                                    c_session_cancel,
                                    Some(Arc::new(Mutex::new(Some(handshake_permit)))),
                                )
                                .await;
                            });
                        }
                        Err(e) => {
                            warn!(addr = %bound_addr, error = %e, "SFTP listener accept error");
                        }
                    }
                }
            }
        }
    })
}

/// [handle_sftp_connection] 単一 TCP 接続上で SSH/SFTP セッションを実行し、Kick・切断・終了時クリーンアップを管理します。
///
/// # 引数
/// * `stream` - クライアント TCP ストリーム
/// * `peer_addr` - クライアント接続元アドレス
/// * `ssh_config` - `russh::server::Config`
/// * `ipc` - gRPC IPC クライアント
/// * `limits_rx` - ランタイム制限設定チャネル
/// * `event_tx` - イベント送信チャネル
/// * `registry` - セッションレジストリ
/// * `metrics` - エンジンメトリクス
/// * `ip_tracker` - IP 単位接続数トラッカー
/// * `session_cancel` - 個別 Kick / 全体停止用キャンセルトークン
///
/// # 注意点
/// セッション終了時は必ず `unregister_session`・`CloseSession`・`active_connections` 減算・`release_client_ip` を実行します。
#[allow(clippy::too_many_arguments)]
pub async fn handle_sftp_connection(
    stream: TcpStream,
    peer_addr: SocketAddr,
    ssh_config: Arc<SshConfig>,
    ipc: IpcClient,
    limits_rx: watch::Receiver<RuntimeLimits>,
    event_tx: mpsc::Sender<EngineEvent>,
    registry: SessionRegistry,
    metrics: Arc<EngineMetrics>,
    ip_tracker: Arc<Mutex<HashMap<IpAddr, usize>>>,
    session_cancel: CancellationToken,
) {
    handle_sftp_connection_with_permit(
        stream,
        peer_addr,
        ssh_config,
        ipc,
        limits_rx,
        event_tx,
        registry,
        metrics,
        ip_tracker,
        session_cancel,
        None,
    )
    .await;
}

/// [handle_sftp_connection_with_permit] 未認証ハンドシェイク枠ガード付きで単一 SFTP 接続を処理します。
#[allow(clippy::too_many_arguments)]
async fn handle_sftp_connection_with_permit(
    stream: TcpStream,
    peer_addr: SocketAddr,
    ssh_config: Arc<SshConfig>,
    ipc: IpcClient,
    limits_rx: watch::Receiver<RuntimeLimits>,
    event_tx: mpsc::Sender<EngineEvent>,
    registry: SessionRegistry,
    metrics: Arc<EngineMetrics>,
    ip_tracker: Arc<Mutex<HashMap<IpAddr, usize>>>,
    session_cancel: CancellationToken,
    handshake_permit: Option<SharedHandshakePermit>,
) {
    metrics.active_connections.fetch_add(1, Ordering::Relaxed);
    let conn_seq = SFTP_CONN_SEQ.fetch_add(1, Ordering::Relaxed);
    let conn_id = format!("sftp-conn-{conn_seq}");
    let authenticated: SharedSftpSession = Arc::new(AsyncMutex::new(None));
    let negotiated_kex: SharedNegotiatedKex = Arc::new(Mutex::new(None));
    let observing_stream = KexObservingStream::new(
        stream,
        ssh_config.preferred.kex.clone(),
        negotiated_kex.clone(),
    );

    let mut handler = SshConnectionHandler::new(
        ipc.clone(),
        limits_rx,
        event_tx,
        registry.clone(),
        metrics.clone(),
        session_cancel.clone(),
        peer_addr,
        conn_id,
        authenticated.clone(),
        negotiated_kex,
    );
    if let Some(permit) = handshake_permit.clone() {
        handler.set_handshake_permit(permit);
    }

    let mut close_reason = "DISCONNECT";
    match russh::server::run_stream(ssh_config, observing_stream, handler).await {
        Ok(mut running) => {
            let ssh_handle = running.handle();
            tokio::select! {
                res = &mut running => {
                    if let Err(e) = res {
                        warn!(peer = %peer_addr, error = %e, "SFTP session ended with error");
                    }
                }
                _ = session_cancel.cancelled() => {
                    close_reason = "KICK_OR_SHUTDOWN";
                    let _ = ssh_handle
                        .disconnect(
                            Disconnect::ByApplication,
                            String::from("Session terminated."),
                            String::from("en-US"),
                        )
                        .await;
                    let _ = tokio::time::timeout(Duration::from_secs(2), running).await;
                }
            }
        }
        Err(e) => {
            warn!(peer = %peer_addr, error = %e, "SFTP handshake failed");
        }
    }

    if let Some(auth_info) = authenticated.lock().await.take() {
        registry.unregister_session(&auth_info.session_token).await;
        let _ = ipc
            .close_session(auth_info.session_token, close_reason)
            .await;
    }

    metrics.active_connections.fetch_sub(1, Ordering::Relaxed);
    release_client_ip(&ip_tracker, peer_addr.ip());
}

/// [start_sftp_listener_for_test] 結合テスト向けにループバックの一時ポートへ SFTP リスナーを起動します。
///
/// # 引数
/// * `ipc` - モック gRPC サーバーへ接続した `IpcClient`
/// * `limits_rx` - テスト用 `RuntimeLimits` チャネル
/// * `host_key` - テスト用 SSH ホスト鍵
/// * `registry` - セッションレジストリ
/// * `metrics` - エンジンメトリクス
/// * `shutdown` - 停止用キャンセルトークン
///
/// # 戻り値
/// `(待受済み SocketAddr, accept タスク JoinHandle)`
///
/// # 注意点
/// 結合テストから SFTP サーバー本体と同一経路で検証するために公開しています。
pub async fn start_sftp_listener_for_test(
    ipc: IpcClient,
    limits_rx: watch::Receiver<RuntimeLimits>,
    host_key: PrivateKey,
    registry: SessionRegistry,
    metrics: Arc<EngineMetrics>,
    shutdown: CancellationToken,
) -> std::io::Result<(SocketAddr, tokio::task::JoinHandle<()>)> {
    let listener = TcpListener::bind("127.0.0.1:0").await?;
    let addr = listener.local_addr()?;
    let cur_limits = limits_rx.borrow().clone();
    let ssh_config = build_ssh_server_config(&cur_limits, vec![host_key]);
    let (event_tx, _event_rx) = mpsc::channel(64);
    let ip_tracker = Arc::new(Mutex::new(HashMap::new()));
    let conn_limiter = Arc::new(DynamicConnectionLimiter::new());

    let ctx = SftpSupervisorContext {
        ipc,
        engine_id: String::from("test-engine"),
        limits_rx,
        event_tx,
        registry,
        metrics,
        conn_limiter,
        ip_tracker,
        rate_limiter: SftpConnectionRateLimiter::with_config(rate_limiter::RateLimiterConfig {
            burst_capacity: 64.0,
            refill_rate_per_sec: 100.0,
            max_unauth_handshakes_per_ip: 64,
            ..Default::default()
        }),
        fallback_bind_addrs: vec![addr],
    };

    let listener_cancel = CancellationToken::new();
    let handle = spawn_accept_loop(listener, addr, ssh_config, &ctx, listener_cancel, shutdown);
    Ok((addr, handle))
}
