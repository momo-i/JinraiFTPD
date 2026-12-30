//! ============================================================================
//! ファイル名 : data_channel.rs
//! 機能概要   : FTP/FTPS データチャネルの確立・PORT/EPRT/PASV 解析およびピア IP 検証
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-30
//! ============================================================================

use rustls::{HandshakeKind, ServerConfig};
use socket2::{Domain, Protocol, Socket, Type};
use std::net::{IpAddr, Ipv4Addr, SocketAddr};
use std::pin::Pin;
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::Arc;
use std::task::{Context, Poll};
use tokio::io::{AsyncRead, AsyncWrite, AsyncWriteExt, ReadBuf};
use tokio::net::{TcpListener, TcpStream};
use tokio_rustls::server::TlsStream;
use tracing::warn;

use crate::tls::create_tls_acceptor;

/// TLS セッション再利用を伴わないデータ接続を拒否する際に返す FTP 応答コードとメッセージ。
pub const SESSION_REUSE_REQUIRED_REPLY: (u16, &str) =
    (522, "SSL connection failed: session reuse required.");

/// [verify_data_tls_resumption] データチャネル TLS ハンドシェイクが制御チャネルのセッションを再利用したかを検証します。
///
/// # 引数
/// * `tls_stream` - ハンドシェイク完了直後のサーバー側 TLS ストリーム
/// * `peer_ip` - 接続元クライアントの IP アドレス
///
/// # 戻り値
/// セッションが再利用された場合は `Ok(())`、新規フルハンドシェイク等の場合はストリームを切断して `Err((522, ...))` を返します。
///
/// # 注意点
/// TLS 1.2 の Session ID / Ticket 再開および TLS 1.3 の PSK Ticket 再開のいずれも `HandshakeKind::Resumed` で判定されます。
pub async fn verify_data_tls_resumption(
    tls_stream: &mut TlsStream<TcpStream>,
    peer_ip: IpAddr,
) -> Result<(), (u16, &'static str)> {
    let handshake_kind = tls_stream.get_ref().1.handshake_kind();
    if handshake_kind != Some(HandshakeKind::Resumed) {
        let _ = tls_stream.shutdown().await;
        warn!(
            peer = %peer_ip,
            handshake_kind = ?handshake_kind,
            "Rejected FTPS data connection without TLS session resumption"
        );
        return Err(SESSION_REUSE_REQUIRED_REPLY);
    }
    Ok(())
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum DataChannelMode {
    None,
    Passive,
    ExtendedPassive,
    Active,
    ExtendedActive,
}

pub enum DataStream {
    Plain(TcpStream),
    Tls(Box<TlsStream<TcpStream>>),
}

impl AsyncRead for DataStream {
    /// [poll_read] 非同期データストリーム（平文または TLS）からデータを読み取ります。
    ///
    /// # 引数
    /// * `cx` - 非同期タスクのコンテキスト
    /// * `buf` - 読み取ったデータを格納するバッファ
    ///
    /// # 戻り値
    /// 読み取り完了状態またはペンディング状態を `Poll<std::io::Result<()>>` で返します。
    ///
    /// # 注意点
    /// 特になし。
    fn poll_read(
        self: Pin<&mut Self>,
        cx: &mut Context<'_>,
        buf: &mut ReadBuf<'_>,
    ) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            DataStream::Plain(s) => Pin::new(s).poll_read(cx, buf),
            DataStream::Tls(s) => Pin::new(s).poll_read(cx, buf),
        }
    }
}

impl AsyncWrite for DataStream {
    /// [poll_write] 非同期データストリーム（平文または TLS）へバイト列を書き込みます。
    ///
    /// # 引数
    /// * `cx` - 非同期タスクのコンテキスト
    /// * `buf` - 書き込むバイトスライス
    ///
    /// # 戻り値
    /// 書き込んだバイト数またはペンディング状態を `Poll<std::io::Result<usize>>` で返します。
    ///
    /// # 注意点
    /// 特になし。
    fn poll_write(
        self: Pin<&mut Self>,
        cx: &mut Context<'_>,
        buf: &[u8],
    ) -> Poll<std::io::Result<usize>> {
        match self.get_mut() {
            DataStream::Plain(s) => Pin::new(s).poll_write(cx, buf),
            DataStream::Tls(s) => Pin::new(s).poll_write(cx, buf),
        }
    }

    /// [poll_flush] 非同期データストリームのバッファ内容をフラッシュします。
    ///
    /// # 引数
    /// * `cx` - 非同期タスクのコンテキスト
    ///
    /// # 戻り値
    /// フラッシュ完了状態またはペンディング状態を `Poll<std::io::Result<()>>` で返します。
    ///
    /// # 注意点
    /// 特になし。
    fn poll_flush(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            DataStream::Plain(s) => Pin::new(s).poll_flush(cx),
            DataStream::Tls(s) => Pin::new(s).poll_flush(cx),
        }
    }

    /// [poll_shutdown] 非同期データストリームの書き込み側をシャットダウンします。
    ///
    /// # 引数
    /// * `cx` - 非同期タスクのコンテキスト
    ///
    /// # 戻り値
    /// シャットダウン完了状態またはペンディング状態を `Poll<std::io::Result<()>>` で返します。
    ///
    /// # 注意点
    /// 特になし。
    fn poll_shutdown(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            DataStream::Plain(s) => Pin::new(s).poll_shutdown(cx),
            DataStream::Tls(s) => Pin::new(s).poll_shutdown(cx),
        }
    }
}

/// [validate_peer_ip] FTP Bounce 攻撃防止のため、制御チャネルとデータチャネルの接続元 IP が一致するか検証します。
///
/// # 引数
/// * `control_ip` - 制御チャネル接続元クライアントの IP アドレス
/// * `candidate_ip` - データチャネル接続先または接続元の IP アドレス
///
/// # 戻り値
/// 正規化後の IP が一致すれば `Ok(())`、不一致の場合は `Err((501, メッセージ))` を返します。
///
/// # 注意点
/// IPv4-mapped IPv6 アドレスは IPv4 に正規化して比較します。
pub fn validate_peer_ip(
    control_ip: IpAddr,
    candidate_ip: IpAddr,
) -> Result<(), (u16, &'static str)> {
    if normalize_ip(control_ip) != normalize_ip(candidate_ip) {
        return Err((
            501,
            "Data connection IP address mismatch (FTP Bounce protection).",
        ));
    }
    Ok(())
}

/// [parse_port_arg] `PORT h1,h2,h3,h4,p1,p2` 形式の引数を `SocketAddr` に解析します。
///
/// # 引数
/// * `arg` - `PORT` コマンドの引数文字列
///
/// # 戻り値
/// 解析に成功した場合は `Ok(SocketAddr)`、構文エラーやポート 0 の場合は `Err((501, メッセージ))` を返します。
///
/// # 注意点
/// 特になし。
pub fn parse_port_arg(arg: &str) -> Result<SocketAddr, (u16, &'static str)> {
    let parts: Vec<&str> = arg.trim().split(',').collect();
    if parts.len() != 6 {
        return Err((501, "Syntax error in PORT parameters."));
    }

    let nums: Vec<u8> = parts
        .iter()
        .map(|p| p.trim().parse::<u8>())
        .collect::<Result<Vec<_>, _>>()
        .map_err(|_| (501, "Invalid numeric value in PORT parameters."))?;

    let ip = IpAddr::V4(Ipv4Addr::new(nums[0], nums[1], nums[2], nums[3]));
    let port = (u16::from(nums[4]) << 8) | u16::from(nums[5]);
    if port == 0 {
        return Err((501, "Invalid port 0 in PORT command."));
    }

    Ok(SocketAddr::new(ip, port))
}

/// [parse_eprt_arg] `EPRT |proto|addr|port|` 形式の拡張アドレス引数を `SocketAddr` に解析します。
///
/// # 引数
/// * `arg` - `EPRT` コマンドの引数文字列
///
/// # 戻り値
/// 解析に成功した場合は `Ok(SocketAddr)`、構文エラーは `Err((501, ...))`、プロトコル番号とアドレス種別不整合時は `Err((522, ...))` を返します。
///
/// # 注意点
/// プロトコル番号 `"1"` は IPv4、`"2"` は IPv6 のみ許可されます。
pub fn parse_eprt_arg(arg: &str) -> Result<SocketAddr, (u16, &'static str)> {
    let trimmed = arg.trim();
    let mut chars = trimmed.chars();
    let delim = chars.next().ok_or((501, "Empty EPRT argument."))?;
    let parts: Vec<&str> = trimmed.split(delim).collect();
    if parts.len() != 5 || !parts[0].is_empty() || !parts[4].is_empty() {
        return Err((501, "Syntax error in EPRT parameters."));
    }

    let proto = parts[1];
    let ip: IpAddr = parts[2].parse().map_err(|_| (501, "Invalid IP in EPRT."))?;
    let port: u16 = parts[3]
        .parse()
        .map_err(|_| (501, "Invalid port in EPRT."))?;
    if port == 0 {
        return Err((501, "Invalid port 0 in EPRT."));
    }

    match (proto, ip) {
        ("1", IpAddr::V4(_)) | ("2", IpAddr::V6(_)) => Ok(SocketAddr::new(ip, port)),
        _ => Err((522, "Network protocol not supported, use (1,2).")),
    }
}

/// [format_pasv_reply] パッシブモード応答用の `227 Entering Passive Mode (...)` 文字列を生成します。
///
/// # 引数
/// * `ip` - クライアントへ通知する待機 IPv4 アドレス
/// * `port` - 待機ポート番号
///
/// # 戻り値
/// RFC 959 準拠の 227 応答文字列（末尾改行なし）を返します。
///
/// # 注意点
/// 特になし。
pub fn format_pasv_reply(ip: Ipv4Addr, port: u16) -> String {
    let [a, b, c, d] = ip.octets();
    let p1 = port >> 8;
    let p2 = port & 0xFF;
    format!("227 Entering Passive Mode ({a},{b},{c},{d},{p1},{p2}).")
}

pub struct PassiveDataListener {
    listener: TcpListener,
    pub port: u16,
}

static PASV_PORT_CURSOR: AtomicUsize = AtomicUsize::new(0);

/// [bind_tcp_listener_v6only] IPv6 ソケットに対して必ず IPV6_V6ONLY (DualMode=false) を設定し、IPv4/IPv6 が競合しない独立した Tokio TcpListener をバインドします。
///
/// # 引数
/// * `addr` - バインド対象の IPv4 または IPv6 ソケットアドレス
///
/// # 戻り値
/// 非同期待受準備が完了した `Ok(TcpListener)`、またはバインドエラー時は `Err(std::io::Error)`
///
/// # 注意点
/// Windows / Linux のデュアルスタック構成において、`0.0.0.0` と `[::]` を同一ポートで独立待受するために `set_only_v6(true)` を明示設定します。
pub fn bind_tcp_listener_v6only(addr: SocketAddr) -> std::io::Result<TcpListener> {
    let domain = Domain::for_address(addr);
    let socket = Socket::new(domain, Type::STREAM, Some(Protocol::TCP))?;
    if addr.is_ipv6() {
        socket.set_only_v6(true)?;
    }
    #[cfg(unix)]
    {
        socket.set_reuse_address(true)?;
    }
    socket.set_nonblocking(true)?;
    socket.bind(&addr.into())?;
    socket.listen(1024)?;
    let std_listener: std::net::TcpListener = socket.into();
    TcpListener::from_std(std_listener)
}

impl PassiveDataListener {
    /// [bind_in_range] 指定ポート範囲内でラウンドロビン探索によりパッシブ待受ソケットをバインドします。
    ///
    /// # 引数
    /// * `bind_ip` - バインド対象のローカル IP アドレス
    /// * `start_port` - ポート範囲の開始番号
    /// * `end_port` - ポート範囲の終了番号
    ///
    /// # 戻り値
    /// バインドできた場合は `Ok(Self)`、範囲内の全ポートが使用中の場合は `Err(AddrInUse)` を返します。
    ///
    /// # 注意点
    /// `start_port > end_port` の場合は自動的に昇順へ入れ替えます。`PASV_PORT_CURSOR` を用いて同一ポートへの連続集中を回避します。
    pub async fn bind_in_range(
        bind_ip: IpAddr,
        start_port: u16,
        end_port: u16,
    ) -> std::io::Result<Self> {
        let (low, high) = if start_port <= end_port {
            (start_port, end_port)
        } else {
            (end_port, start_port)
        };
        let span = usize::from(high - low) + 1;
        let offset = PASV_PORT_CURSOR.fetch_add(1, Ordering::Relaxed) % span;

        for i in 0..span {
            let port = low + ((offset + i) % span) as u16;
            if let Ok(listener) = bind_tcp_listener_v6only(SocketAddr::new(bind_ip, port)) {
                return Ok(Self { listener, port });
            }
        }
        Err(std::io::Error::new(
            std::io::ErrorKind::AddrInUse,
            "No available port in PASV range",
        ))
    }

    /// [accept_verified] パッシブ待受リスナーで接続を受理し、ピア IP 検証および必要に応じた TLS ハンドシェイクを行います。
    ///
    /// # 引数
    /// * `expected_client_ip` - 制御チャネルから期待されるクライアント IP アドレス
    /// * `verify_client_ip` - ピア IP 一致検証を有効にするかどうか
    /// * `tls_config` - TLS 有効時に使用する共有サーバー設定
    /// * `use_tls` - データチャネルで TLS を使用するか（`PROT P` 時 `true`）
    ///
    /// # 戻り値
    /// 確立された `Ok(DataStream)`、または受理・TLS ハンドシェイク失敗時に `Err((425, メッセージ))` を返します。
    ///
    /// # 注意点
    /// `verify_client_ip` が有効な場合、IP が一致しない接続は破棄して待機を継続します。TLS ハンドシェイク後は `flush()` でセッションチケットを送信します。
    pub async fn accept_verified(
        self,
        expected_client_ip: IpAddr,
        verify_client_ip: bool,
        tls_config: Option<Arc<ServerConfig>>,
        use_tls: bool,
    ) -> Result<DataStream, (u16, &'static str)> {
        loop {
            let (stream, peer_addr) = self
                .listener
                .accept()
                .await
                .map_err(|_| (425, "Failed to accept data connection."))?;

            if verify_client_ip && validate_peer_ip(expected_client_ip, peer_addr.ip()).is_err() {
                drop(stream);
                continue;
            }

            if use_tls {
                let cfg =
                    tls_config.ok_or((425, "TLS configuration missing for data connection."))?;
                let acceptor = create_tls_acceptor(cfg);
                let mut tls_stream = acceptor
                    .accept(stream)
                    .await
                    .map_err(|_| (425, "TLS handshake failed on data connection."))?;
                verify_data_tls_resumption(&mut tls_stream, peer_addr.ip()).await?;
                let _ = tls_stream.flush().await;
                return Ok(DataStream::Tls(Box::new(tls_stream)));
            }

            return Ok(DataStream::Plain(stream));
        }
    }
}

/// [normalize_ip] IPv4 射影 IPv6 アドレスを通常の IPv4 アドレスへ正規化します。
///
/// # 引数
/// * `ip` - 正規化対象の IP アドレス
///
/// # 戻り値
/// 正規化された `IpAddr` を返します。
///
/// # 注意点
/// 特になし。
fn normalize_ip(ip: IpAddr) -> IpAddr {
    match ip {
        IpAddr::V6(v6) => match v6.to_ipv4_mapped() {
            Some(v4) => IpAddr::V4(v4),
            None => IpAddr::V6(v6),
        },
        other => other,
    }
}
