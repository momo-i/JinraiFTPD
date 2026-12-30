//! ============================================================================
//! ファイル名 : data_channel.rs
//! 機能概要   : PASV/EPSV/PORT/EPRT/ABOR コマンド処理およびデータチャネル確立を担うモジュール
//! 作成者     : momo-i
//! 作成日     : 2026-12-21
//! 更新日     : 2026-12-30
//! ============================================================================

use rustls::ServerConfig;
use std::net::{IpAddr, Ipv4Addr, SocketAddr};
use std::sync::atomic::Ordering;
use std::sync::Arc;
use std::time::Duration;
use tokio::io::{AsyncWriteExt, WriteHalf};
use tokio::net::TcpStream;
use tokio::sync::mpsc;
use tokio_util::sync::CancellationToken;

use crate::connection::{
    format_pasv_reply, parse_eprt_arg, parse_port_arg, validate_peer_ip,
    verify_data_tls_resumption, DataStream, PassiveDataListener, SESSION_REUSE_REQUIRED_REPLY,
};
use crate::ipc::proto::v1::{EngineEvent, RuntimeLimits};
use crate::session::SessionState;
use crate::tls::create_tls_acceptor;

use super::emit_engine_log;
use super::session::{send_reply, CommandFlow, ControlSession, ControlStream};
use super::TRANSFER_SEQ;

/// 次の転送コマンドで使用される待機中データチャネルの状態を表します。
pub(super) enum PendingDataChannel {
    None,
    Passive(PassiveDataListener),
    Active(SocketAddr),
}

impl ControlSession {
    /// [handle_pasv_epsv] PASV / EPSV コマンドを処理し、パッシブデータ待受リスナーを準備します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `verb` - 実行コマンド名（`"PASV"` または `"EPSV"`）
    ///
    /// # 戻り値
    /// IPv6 専用接続での `PASV` 拒否時は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_pasv_epsv(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        verb: &str,
    ) -> CommandFlow {
        let cur_limits = self.ctx.limits_rx.borrow().clone();
        if verb == "PASV"
            && matches!(self.local_ip, IpAddr::V6(v6) if v6.to_ipv4_mapped().is_none())
            && cur_limits
                .pasv_external_ip
                .trim()
                .parse::<Ipv4Addr>()
                .is_err()
        {
            let _ = send_reply(writer, 522, "Network protocol not supported, use EPSV.").await;
            return CommandFlow::SkipPostHook;
        }

        let pasv_start = if cur_limits.pasv_port_min >= 1024 {
            cur_limits.pasv_port_min as u16
        } else {
            self.ctx.config.pasv_port_start
        };
        let pasv_end = if cur_limits.pasv_port_max >= u32::from(pasv_start)
            && cur_limits.pasv_port_max <= 65_535
        {
            cur_limits.pasv_port_max as u16
        } else {
            self.ctx.config.pasv_port_end
        };

        match PassiveDataListener::bind_in_range(self.local_ip, pasv_start, pasv_end).await {
            Ok(pasv) => {
                let port = pasv.port;
                self.pending_data = PendingDataChannel::Passive(pasv);
                self.machine.state = SessionState::DataChannelReady;
                if verb == "EPSV" {
                    let _ = send_reply(
                        writer,
                        229,
                        &format!("Entering Extended Passive Mode (|||{port}|)."),
                    )
                    .await;
                } else {
                    let v4 = resolve_pasv_advertised_ipv4(self.local_ip, &cur_limits);
                    let line = format_pasv_reply(v4, port);
                    let _ = writer.write_all(format!("{line}\r\n").as_bytes()).await;
                }
            }
            Err(_) => {
                let _ = send_reply(writer, 425, "Cannot open passive data connection.").await;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_port_eprt] PORT / EPRT コマンドを検証し、アクティブデータ接続先を保持します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `verb` - 実行コマンド名（`"PORT"` または `"EPRT"`）
    /// * `arg` - アドレス・ポート引数文字列
    ///
    /// # 戻り値
    /// データ接続 IP 検証失敗時は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// `check_data_connection_ip` 有効時は制御接続元 IP と一致しない接続先を拒否します。
    pub(super) async fn handle_port_eprt(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        verb: &str,
        arg: Option<&str>,
    ) -> CommandFlow {
        let raw_arg = arg.unwrap_or("");
        let parsed = if verb == "PORT" {
            parse_port_arg(raw_arg)
        } else {
            parse_eprt_arg(raw_arg)
        };

        let check_data_ip = self.ctx.limits_rx.borrow().check_data_connection_ip;
        match parsed {
            Ok(addr) => {
                if check_data_ip {
                    if let Err((code, msg)) = validate_peer_ip(self.ctx.peer_addr.ip(), addr.ip()) {
                        let _ = send_reply(writer, code, msg).await;
                        return CommandFlow::SkipPostHook;
                    }
                }
                self.pending_data = PendingDataChannel::Active(addr);
                self.machine.state = SessionState::DataChannelReady;
                let _ = send_reply(writer, 200, "Active data endpoint set.").await;
            }
            Err((code, msg)) => {
                let _ = send_reply(writer, code, msg).await;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_abor] ABOR コマンドを処理し、待機中データチャネルを破棄して認証済み状態へ戻します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_abor(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
    ) -> CommandFlow {
        self.pending_data = PendingDataChannel::None;
        self.machine.state = SessionState::Authenticated;
        let _ = send_reply(writer, 226, "Abort successful.").await;
        CommandFlow::Completed
    }
}

/// [resolve_pasv_advertised_ipv4] PASV 応答でクライアントへ通知する IPv4 アドレスを決定します。
///
/// # 引数
/// * `local_ip` - 制御接続を受信したローカルソケットのIPアドレス
/// * `limits` - 外部通知IPおよびマルチIPデータ接続設定を含む実行時制限
///
/// # 戻り値
/// PASV 応答に埋め込む IPv4 アドレス
///
/// # 注意点
/// `pasv_external_ip`、`auto_multi_ip_data_connection` による `additional_server_ips` ローテーション、制御接続の `local_ip` の優先順で解決し、IPv6 の場合は IPv4射影アドレスまたは `127.0.0.1` にフォールバックします。
fn resolve_pasv_advertised_ipv4(local_ip: IpAddr, limits: &RuntimeLimits) -> Ipv4Addr {
    if let Ok(ext_ip) = limits.pasv_external_ip.trim().parse::<Ipv4Addr>() {
        return ext_ip;
    }

    if limits.auto_multi_ip_data_connection && !limits.additional_server_ips.is_empty() {
        let idx = (TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed) as usize)
            % limits.additional_server_ips.len();
        if let Ok(add_ip) = limits.additional_server_ips[idx].trim().parse::<Ipv4Addr>() {
            return add_ip;
        }
    }

    match local_ip {
        IpAddr::V4(ip) => ip,
        IpAddr::V6(v6) => v6.to_ipv4_mapped().unwrap_or(Ipv4Addr::LOCALHOST),
    }
}

/// [open_data_stream] 準備済みのデータチャネル情報から実際の平文または TLS データストリームを確立します。
///
/// # 引数
/// * `channel` - PASV待機リスナーまたは PORT/EPRT 接続先を示す待機チャネル
/// * `expected_client_ip` - IP検証時に照合する制御接続元のクライアントIPアドレス
/// * `verify_client_ip` - データ接続元/先IPが制御接続元と一致するか検証するかどうか
/// * `tls_config` - PROT P 有効時に使用するサーバーTLS設定
/// * `use_tls` - データチャネルに TLS 暗号化を適用するかどうか
/// * `cancel` - 待機・接続中に中断するためのセッションキャンセルトークン
/// * `connect_timeout` - 接続受理・TCP 接続・TLS ハンドシェイクのタイムアウト時間
/// * `event_tx` - セキュリティ警告ログ送信用のイベントチャネル
/// * `engine_id` - ログイベントに付与するエンジン識別子
///
/// # 戻り値
/// * `Ok(DataStream)` - 確立されたデータ転送用ストリーム
/// * `Err((u16, &'static str))` - チャネル未準備、IP検証失敗、キャンセル、タイムアウト、TCP接続失敗、TLSハンドシェイク失敗、またはセッション再利用違反時のFTP応答コードとメッセージ
///
/// # 注意点
/// `use_tls` が `true` の場合は、パッシブ・アクティブいずれのデータ接続でも TLS セッション再利用を強制します。
#[allow(clippy::too_many_arguments)]
pub(super) async fn open_data_stream(
    channel: PendingDataChannel,
    expected_client_ip: IpAddr,
    verify_client_ip: bool,
    tls_config: Option<Arc<ServerConfig>>,
    use_tls: bool,
    cancel: &CancellationToken,
    connect_timeout: Duration,
    event_tx: &mpsc::Sender<EngineEvent>,
    engine_id: &str,
) -> Result<DataStream, (u16, &'static str)> {
    let result = match channel {
        PendingDataChannel::Passive(listener) => {
            tokio::select! {
                _ = cancel.cancelled() => Err((426, "Connection closed; transfer aborted.")),
                res = tokio::time::timeout(
                    connect_timeout,
                    listener.accept_verified(expected_client_ip, verify_client_ip, tls_config, use_tls),
                ) => match res {
                    Ok(inner) => inner,
                    Err(_) => Err((425, "Data connection timed out.")),
                },
            }
        }
        PendingDataChannel::Active(addr) => {
            if verify_client_ip {
                validate_peer_ip(expected_client_ip, addr.ip())?;
            }
            let stream = tokio::select! {
                _ = cancel.cancelled() => return Err((426, "Connection closed; transfer aborted.")),
                res = tokio::time::timeout(connect_timeout, TcpStream::connect(addr)) => match res {
                    Ok(Ok(s)) => s,
                    Ok(Err(_)) => return Err((425, "Cannot open active data connection.")),
                    Err(_) => return Err((425, "Data connection timed out.")),
                },
            };
            if use_tls {
                let cfg = tls_config.ok_or((425, "TLS configuration missing."))?;
                let acceptor = create_tls_acceptor(cfg);
                let mut tls = tokio::select! {
                    _ = cancel.cancelled() => return Err((426, "Connection closed; transfer aborted.")),
                    res = tokio::time::timeout(connect_timeout, acceptor.accept(stream)) => match res {
                        Ok(Ok(t)) => t,
                        Ok(Err(_)) => return Err((425, "TLS handshake failed on active data connection.")),
                        Err(_) => return Err((425, "Data connection timed out.")),
                    },
                };
                if let Err(err) = verify_data_tls_resumption(&mut tls, addr.ip()).await {
                    emit_engine_log(
                        event_tx,
                        engine_id,
                        "WARN",
                        "TLS",
                        format!(
                            "TLS セッション再利用のない FTPS データ接続を拒否しました (Peer={expected_client_ip})"
                        ),
                    );
                    return Err(err);
                }
                let _ = tls.flush().await;
                Ok(DataStream::Tls(Box::new(tls)))
            } else {
                Ok(DataStream::Plain(stream))
            }
        }
        PendingDataChannel::None => Err((425, "Use PORT or PASV first.")),
    };

    if matches!(result, Err(err) if err == SESSION_REUSE_REQUIRED_REPLY) {
        emit_engine_log(
            event_tx,
            engine_id,
            "WARN",
            "TLS",
            format!(
                "TLS セッション再利用のない FTPS データ接続を拒否しました (Peer={expected_client_ip})"
            ),
        );
    }

    result
}
