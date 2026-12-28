//! ============================================================================
//! ファイル名 : kex_observer.rs
//! 機能概要   : SFTP (russh) の耐量子ハイブリッド KEX 優先リスト構築および安全な受動的 KEXINIT 観測ストリーム
//! 作成者     : momo-i
//! 作成日     : 2026-12-28
//! 更新日     : 2026-12-28
//! ============================================================================

use std::borrow::Cow;
use std::io;
use std::pin::Pin;
use std::sync::{Arc, Mutex};
use std::task::{Context, Poll};

use russh::kex;
use tokio::io::{AsyncRead, AsyncWrite, ReadBuf};

/// `SSH_MSG_KEXINIT` パケットタイプ（RFC 4253 §7.1）。
const SSH_MSG_KEXINIT: u8 = 20;

/// 観測バッファの上限サイズ（32 KiB）。
const MAX_OBSERVE_BUFFER_BYTES: usize = 32 * 1024;

/// バナー／識別行読み取りの上限行数（RFC 4253 §4.2 の任意行に対する安全上限）。
const MAX_BANNER_LINES: usize = 32;

/// `russh` サーバーで選択された SSH KEX アルゴリズム名を接続単位で共有するホルダ。
pub type SharedNegotiatedKex = Arc<Mutex<Option<String>>>;

/// 耐量子ハイブリッド最優先時の SFTP KEX 提示順。
const PQC_PREFERRED_KEX: &[kex::Name] = &[
    kex::MLKEM768X25519_SHA256,
    kex::CURVE25519,
    kex::CURVE25519_PRE_RFC_8731,
    kex::ECDH_SHA2_NISTP256,
    kex::ECDH_SHA2_NISTP384,
    kex::DH_GEX_SHA256,
    kex::DH_G14_SHA256,
    kex::EXTENSION_SUPPORT_AS_SERVER,
    kex::EXTENSION_OPENSSH_STRICT_KEX_AS_SERVER,
];

/// 従来鍵交換のみ提示時の SFTP KEX 提示順。
const CLASSICAL_ONLY_KEX: &[kex::Name] = &[
    kex::CURVE25519,
    kex::CURVE25519_PRE_RFC_8731,
    kex::ECDH_SHA2_NISTP256,
    kex::ECDH_SHA2_NISTP384,
    kex::DH_GEX_SHA256,
    kex::DH_G14_SHA256,
    kex::EXTENSION_SUPPORT_AS_SERVER,
    kex::EXTENSION_OPENSSH_STRICT_KEX_AS_SERVER,
];

/// [is_post_quantum_ssh_kex] SSH KEX アルゴリズム名が耐量子ハイブリッド方式かを判定します。
pub fn is_post_quantum_ssh_kex(name: &str) -> bool {
    let lower = name.to_ascii_lowercase();
    lower.contains("mlkem") || lower.contains("sntrup")
}

/// [build_preferred_kex] 設定に応じて `russh::Preferred.kex` のアルゴリズム提示順を返します。
pub fn build_preferred_kex(prefer_post_quantum: bool) -> Cow<'static, [kex::Name]> {
    if prefer_post_quantum {
        Cow::Borrowed(PQC_PREFERRED_KEX)
    } else {
        Cow::Borrowed(CLASSICAL_ONLY_KEX)
    }
}

/// [is_kex_extension_name] RFC 8308 / OpenSSH strict KEX 等の拡張疑似名を判定します。
fn is_kex_extension_name(name: &str) -> bool {
    matches!(
        name,
        "ext-info-c"
            | "ext-info-s"
            | "kex-strict-c-v00@openssh.com"
            | "kex-strict-s-v00@openssh.com"
    )
}

/// [select_negotiated_kex] RFC 4253 §7.1 および `russh::negotiation::Server::select` と同一規則で合意 KEX 名を選択します。
pub fn select_negotiated_kex(
    client_kex_list: &[&str],
    server_kex_list: &[kex::Name],
) -> Option<String> {
    for client_algo in client_kex_list {
        let trimmed = client_algo.trim();
        if trimmed.is_empty() || is_kex_extension_name(trimmed) {
            continue;
        }
        if server_kex_list
            .iter()
            .any(|s| !is_kex_extension_name(s.as_ref()) && s.as_ref() == trimmed)
        {
            return Some(trimmed.to_string());
        }
    }
    None
}

/// クライアントからの初回識別行と `SSH_MSG_KEXINIT` パケットを受動観測し、
/// 通信バイト列を一切改変・遅延させずにネゴシエーション KEX 名を算出するストリームラッパー。
///
/// `russh 0.66.2` の公開 `server::Session` / `Handler` API に選択済み KEX 名の getter が
/// 存在しないため、`unsafe` を一切使わず標準ストリーム層で観測します。
pub struct KexObservingStream<S> {
    inner: S,
    server_kex_list: Cow<'static, [kex::Name]>,
    negotiated_kex: SharedNegotiatedKex,
    buffer: Vec<u8>,
    banner_done: bool,
    banner_lines_seen: usize,
    done: bool,
}

impl<S> KexObservingStream<S> {
    /// [new] 観測対象ストリームをラップする `KexObservingStream` を生成します。
    pub fn new(
        inner: S,
        server_kex_list: Cow<'static, [kex::Name]>,
        negotiated_kex: SharedNegotiatedKex,
    ) -> Self {
        Self {
            inner,
            server_kex_list,
            negotiated_kex,
            buffer: Vec::new(),
            banner_done: false,
            banner_lines_seen: 0,
            done: false,
        }
    }

    fn observe_bytes(&mut self, incoming: &[u8]) {
        if self.done || incoming.is_empty() {
            return;
        }

        let remaining = MAX_OBSERVE_BUFFER_BYTES.saturating_sub(self.buffer.len());
        if remaining == 0 {
            self.finish();
            return;
        }

        let take = incoming.len().min(remaining);
        self.buffer.extend_from_slice(&incoming[..take]);
        self.try_parse();
    }

    fn try_parse(&mut self) {
        if !self.banner_done {
            while let Some(pos) = self.buffer.iter().position(|&b| b == b'\n') {
                let line_end = if pos > 0 && self.buffer[pos - 1] == b'\r' {
                    pos - 1
                } else {
                    pos
                };
                let is_ssh_id = self.buffer[..line_end].starts_with(b"SSH-");
                self.buffer.drain(..=pos);
                self.banner_lines_seen = self.banner_lines_seen.saturating_add(1);
                if is_ssh_id {
                    self.banner_done = true;
                    break;
                }
                if self.banner_lines_seen >= MAX_BANNER_LINES {
                    self.finish();
                    return;
                }
            }
            if !self.banner_done {
                if self.buffer.len() >= MAX_OBSERVE_BUFFER_BYTES {
                    self.finish();
                }
                return;
            }
        }

        // Binary packet format (RFC 4253 §6): uint32 packet_length, byte padding_length, payload...
        if self.buffer.len() < 6 {
            return;
        }

        let packet_len = u32::from_be_bytes([
            self.buffer[0],
            self.buffer[1],
            self.buffer[2],
            self.buffer[3],
        ]) as usize;
        let padding_len = usize::from(self.buffer[4]);
        let msg_type = self.buffer[5];

        if msg_type != SSH_MSG_KEXINIT || !(18..=MAX_OBSERVE_BUFFER_BYTES).contains(&packet_len) {
            self.finish();
            return;
        }

        let total_len = match packet_len.checked_add(4) {
            Some(v) => v,
            None => {
                self.finish();
                return;
            }
        };

        if self.buffer.len() < total_len {
            return;
        }

        let payload_end = match (4usize).checked_add(packet_len) {
            Some(end) => end.saturating_sub(padding_len),
            None => {
                self.finish();
                return;
            }
        };
        if payload_end < 26 || payload_end > self.buffer.len() {
            self.finish();
            return;
        }

        // SSH_MSG_KEXINIT layout:
        // byte(20) [offset 5] + byte[16] cookie [offset 6..22] + string kex_algorithms [offset 22..]
        let kex_len_bytes = [
            self.buffer[22],
            self.buffer[23],
            self.buffer[24],
            self.buffer[25],
        ];
        let name_list_len = u32::from_be_bytes(kex_len_bytes) as usize;
        let list_start: usize = 26;
        let list_end = match list_start.checked_add(name_list_len) {
            Some(end) if end <= payload_end => end,
            _ => {
                self.finish();
                return;
            }
        };

        if let Ok(name_list) = std::str::from_utf8(&self.buffer[list_start..list_end]) {
            let client_algos: Vec<&str> = name_list.split(',').collect();
            let chosen = select_negotiated_kex(&client_algos, &self.server_kex_list);
            if let Ok(mut guard) = self.negotiated_kex.lock() {
                *guard = chosen;
            }
        }

        self.finish();
    }

    fn finish(&mut self) {
        self.done = true;
        self.buffer.clear();
        self.buffer.shrink_to_fit();
    }
}

impl<S: AsyncRead + Unpin> AsyncRead for KexObservingStream<S> {
    fn poll_read(
        self: Pin<&mut Self>,
        cx: &mut Context<'_>,
        buf: &mut ReadBuf<'_>,
    ) -> Poll<io::Result<()>> {
        let this = self.get_mut();
        let before = buf.filled().len();
        let poll = Pin::new(&mut this.inner).poll_read(cx, buf);
        if matches!(poll, Poll::Ready(Ok(()))) && !this.done {
            let filled = buf.filled();
            if filled.len() > before {
                this.observe_bytes(&filled[before..]);
            }
        }
        poll
    }
}

impl<S: AsyncWrite + Unpin> AsyncWrite for KexObservingStream<S> {
    fn poll_write(
        self: Pin<&mut Self>,
        cx: &mut Context<'_>,
        buf: &[u8],
    ) -> Poll<io::Result<usize>> {
        Pin::new(&mut self.get_mut().inner).poll_write(cx, buf)
    }

    fn poll_flush(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<io::Result<()>> {
        Pin::new(&mut self.get_mut().inner).poll_flush(cx)
    }

    fn poll_shutdown(self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<io::Result<()>> {
        Pin::new(&mut self.get_mut().inner).poll_shutdown(cx)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn build_kexinit_packet(kex_list: &str) -> Vec<u8> {
        let kex_bytes = kex_list.as_bytes();
        let mut payload = Vec::with_capacity(1 + 16 + 4 + kex_bytes.len());
        payload.push(SSH_MSG_KEXINIT);
        payload.extend_from_slice(&[0x11; 16]);
        payload.extend_from_slice(&(kex_bytes.len() as u32).to_be_bytes());
        payload.extend_from_slice(kex_bytes);

        let padding_len: u8 = 8;
        let packet_len = 1 + payload.len() + usize::from(padding_len);
        let mut packet = Vec::with_capacity(4 + packet_len);
        packet.extend_from_slice(&(packet_len as u32).to_be_bytes());
        packet.push(padding_len);
        packet.extend_from_slice(&payload);
        packet.extend_from_slice(&vec![0u8; usize::from(padding_len)]);
        packet
    }

    #[test]
    fn selects_pqc_kex_when_both_support_mlkem() {
        let server = build_preferred_kex(true);
        let chosen = select_negotiated_kex(
            &["ext-info-c", "mlkem768x25519-sha256", "curve25519-sha256"],
            &server,
        );
        assert_eq!(chosen.as_deref(), Some("mlkem768x25519-sha256"));
        assert!(is_post_quantum_ssh_kex("mlkem768x25519-sha256"));
    }

    #[test]
    fn falls_back_to_classical_when_client_lacks_pqc() {
        let server = build_preferred_kex(true);
        let chosen = select_negotiated_kex(&["curve25519-sha256", "ecdh-sha2-nistp256"], &server);
        assert_eq!(chosen.as_deref(), Some("curve25519-sha256"));
        assert!(!is_post_quantum_ssh_kex("curve25519-sha256"));
    }

    #[test]
    fn omits_pqc_when_disabled_by_server() {
        let server = build_preferred_kex(false);
        let chosen =
            select_negotiated_kex(&["mlkem768x25519-sha256", "curve25519-sha256"], &server);
        assert_eq!(chosen.as_deref(), Some("curve25519-sha256"));
    }

    #[test]
    fn observes_split_chunks_and_pre_banner_lines() {
        let negotiated: SharedNegotiatedKex = Arc::new(Mutex::new(None));
        let mut obs = KexObservingStream::new(
            tokio::io::empty(),
            build_preferred_kex(true),
            negotiated.clone(),
        );

        let mut wire = b"Pre-banner notice\r\nSSH-2.0-OpenSSH_10.0\r\n".to_vec();
        wire.extend_from_slice(&build_kexinit_packet(
            "mlkem768x25519-sha256,curve25519-sha256,kex-strict-c-v00@openssh.com",
        ));

        for chunk in wire.chunks(5) {
            obs.observe_bytes(chunk);
        }

        let recorded = negotiated.lock().ok().and_then(|g| g.clone());
        assert_eq!(recorded.as_deref(), Some("mlkem768x25519-sha256"));
        assert!(obs.done);
    }

    #[test]
    fn stops_buffering_on_oversized_or_non_kexinit_input() {
        let negotiated: SharedNegotiatedKex = Arc::new(Mutex::new(None));
        let mut obs = KexObservingStream::new(
            tokio::io::empty(),
            build_preferred_kex(true),
            negotiated.clone(),
        );
        obs.observe_bytes(&vec![b'A'; MAX_OBSERVE_BUFFER_BYTES + 128]);
        assert!(obs.done);
        assert!(obs.buffer.is_empty());
        assert!(negotiated.lock().ok().and_then(|g| g.clone()).is_none());
    }
}
