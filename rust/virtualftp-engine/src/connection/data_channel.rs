use rustls::ServerConfig;
use std::net::{IpAddr, Ipv4Addr, SocketAddr};
use std::pin::Pin;
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::Arc;
use std::task::{Context, Poll};
use tokio::io::{AsyncRead, AsyncWrite, AsyncWriteExt, ReadBuf};
use tokio::net::{TcpListener, TcpStream};
use tokio_rustls::server::TlsStream;

use crate::tls::create_tls_acceptor;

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

    fn poll_flush(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            DataStream::Plain(s) => Pin::new(s).poll_flush(cx),
            DataStream::Tls(s) => Pin::new(s).poll_flush(cx),
        }
    }

    fn poll_shutdown(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<std::io::Result<()>> {
        match self.get_mut() {
            DataStream::Plain(s) => Pin::new(s).poll_shutdown(cx),
            DataStream::Tls(s) => Pin::new(s).poll_shutdown(cx),
        }
    }
}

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

impl PassiveDataListener {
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
            if let Ok(listener) = TcpListener::bind(SocketAddr::new(bind_ip, port)).await {
                return Ok(Self { listener, port });
            }
        }
        Err(std::io::Error::new(
            std::io::ErrorKind::AddrInUse,
            "No available port in PASV range",
        ))
    }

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
                let _ = tls_stream.flush().await;
                return Ok(DataStream::Tls(Box::new(tls_stream)));
            }

            return Ok(DataStream::Plain(stream));
        }
    }
}

fn normalize_ip(ip: IpAddr) -> IpAddr {
    match ip {
        IpAddr::V6(v6) => match v6.to_ipv4_mapped() {
            Some(v4) => IpAddr::V4(v4),
            None => IpAddr::V6(v6),
        },
        other => other,
    }
}
