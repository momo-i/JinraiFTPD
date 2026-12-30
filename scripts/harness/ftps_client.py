# ============================================================================
# ファイル名 : ftps_client.py
# 機能概要   : 生 TCP / SSL ベースの Explicit FTPS テストクライアント（Session Resumption・異常入力・低速読取対応）
# 作成者     : momo-i
# 作成日     : 2026-12-30
# 更新日     : 2026-12-30
# ============================================================================

from __future__ import annotations

import hashlib
import re
import socket
import ssl
import time
from typing import Optional

_PASV_RE = re.compile(r"\((\d+),(\d+),(\d+),(\d+),(\d+),(\d+)\)")


def make_tls_context(tls12_only: bool = False) -> ssl.SSLContext:
    """自己署名証明書許容の TLS クライアントコンテキストを生成します。"""
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE
    ctx.minimum_version = ssl.TLSVersion.TLSv1_2
    if tls12_only:
        ctx.maximum_version = ssl.TLSVersion.TLSv1_2
    return ctx


class RawFtpsClient:
    """Explicit FTPS プロトコル検証・データチャネル TLS 再利用・負荷計測用クライアントです。"""

    def __init__(self, host: str, port: int, timeout: float = 15.0) -> None:
        self.host = host
        self.port = port
        self.timeout = timeout
        self.raw_sock: Optional[socket.socket] = None
        self.sock: Optional[socket.socket | ssl.SSLSocket] = None
        self.tls_ctx: Optional[ssl.SSLContext] = None
        self._buf = bytearray()
        self.banner = ""

    def connect(self) -> str:
        sock = socket.create_connection((self.host, self.port), timeout=self.timeout)
        sock.settimeout(self.timeout)
        self.raw_sock = sock
        self.sock = sock
        self.banner = self.read_reply()
        return self.banner

    def read_reply(self) -> str:
        """FTP 複数行応答（NNN-... 〜 NNN ...）を 1 応答として読み込みます。"""
        assert self.sock is not None
        lines: list[str] = []
        end_prefix: Optional[str] = None
        while True:
            line = self._readline()
            lines.append(line)
            if len(line) >= 4 and line[:3].isdigit():
                if line[3] == " ":
                    break
                if line[3] == "-" and end_prefix is None:
                    end_prefix = line[:3] + " "
            elif end_prefix is None:
                break
            if end_prefix and line.startswith(end_prefix):
                break
        return "\n".join(lines)

    def _readline(self) -> str:
        assert self.sock is not None
        while True:
            nl = self._buf.find(b"\n")
            if nl >= 0:
                line = bytes(self._buf[: nl + 1])
                del self._buf[: nl + 1]
                return line.decode("utf-8", errors="replace").rstrip("\r\n")
            chunk = self.sock.recv(4096)
            if not chunk:
                if self._buf:
                    rem = bytes(self._buf)
                    self._buf.clear()
                    return rem.decode("utf-8", errors="replace").rstrip("\r\n")
                raise ConnectionError("サーバーにより制御接続が切断されました。")
            self._buf.extend(chunk)

    def send_cmd(self, command: str) -> str:
        assert self.sock is not None
        self.sock.sendall((command + "\r\n").encode("utf-8"))
        return self.read_reply()

    def send_raw_bytes(self, data: bytes) -> None:
        assert self.sock is not None
        self.sock.sendall(data)

    def upgrade_tls(self, ctx: Optional[ssl.SSLContext] = None) -> str:
        """AUTH TLS を送信し、制御接続を TLS へアップグレードします。"""
        assert self.raw_sock is not None
        reply = self.send_cmd("AUTH TLS")
        if not reply.startswith("234"):
            raise RuntimeError(f"AUTH TLS が拒否されました: {reply}")
        self.tls_ctx = ctx or make_tls_context()
        tls_sock = self.tls_ctx.wrap_socket(self.raw_sock, server_hostname=self.host)
        tls_sock.settimeout(self.timeout)
        self.sock = tls_sock
        self._buf.clear()
        return reply

    def login_ftps(self, username: str, password: str, ctx: Optional[ssl.SSLContext] = None) -> None:
        """AUTH TLS → USER → PASS → PBSZ 0 → PROT P を順に実行します。"""
        self.upgrade_tls(ctx)
        r_user = self.send_cmd(f"USER {username}")
        if not r_user.startswith(("331", "230")):
            raise RuntimeError(f"USER 応答異常: {r_user}")
        if r_user.startswith("331"):
            r_pass = self.send_cmd(f"PASS {password}")
            if not r_pass.startswith("230"):
                raise RuntimeError(f"PASS 拒否: {r_pass}")
        r_pbsz = self.send_cmd("PBSZ 0")
        if not r_pbsz.startswith("200"):
            raise RuntimeError(f"PBSZ 0 異常: {r_pbsz}")
        r_prot = self.send_cmd("PROT P")
        if not r_prot.startswith("200"):
            raise RuntimeError(f"PROT P 異常: {r_prot}")

    def open_pasv_tcp(self) -> tuple[socket.socket, str]:
        """PASV で生 TCP データチャネルを接続して返します（TLS ハンドシェイクはコマンド送信後に行います）。"""
        reply = self.send_cmd("PASV")
        if not reply.startswith("227"):
            raise RuntimeError(f"PASV 失敗: {reply}")
        m = _PASV_RE.search(reply)
        if not m:
            raise RuntimeError(f"PASV 応答解析失敗: {reply}")
        p1, p2 = int(m.group(5)), int(m.group(6))
        data_port = p1 * 256 + p2
        raw_data = socket.create_connection((self.host, data_port), timeout=self.timeout)
        raw_data.settimeout(self.timeout)
        return raw_data, reply

    def wrap_data_tls(self, raw_data: socket.socket, *, reuse_session: bool = True) -> ssl.SSLSocket:
        """接続済みデータ TCP ソケットを TLS ラップします（制御接続セッション再利用切替対応）。"""
        if reuse_session and isinstance(self.sock, ssl.SSLSocket) and self.tls_ctx is not None:
            session = self.sock.session
            data_sock = self.tls_ctx.wrap_socket(raw_data, server_hostname=self.host, session=session)
        else:
            fresh_ctx = make_tls_context()
            data_sock = fresh_ctx.wrap_socket(raw_data, server_hostname=self.host)
        data_sock.settimeout(self.timeout)
        return data_sock

    def list_dir(self, path: str = "/", *, reuse_session: bool = True) -> tuple[str, str]:
        raw_data, _ = self.open_pasv_tcp()
        data_sock: Optional[ssl.SSLSocket] = None
        try:
            r_cmd = self.send_cmd(f"LIST {path}" if path else "LIST")
            if not r_cmd.startswith(("125", "150")):
                return r_cmd, ""
            data_sock = self.wrap_data_tls(raw_data, reuse_session=reuse_session)
            chunks: list[bytes] = []
            while True:
                buf = data_sock.recv(8192)
                if not buf:
                    break
                chunks.append(buf)
        finally:
            try:
                (data_sock or raw_data).close()
            except OSError:
                pass
        r_done = self.read_reply()
        return r_done, b"".join(chunks).decode("utf-8", errors="replace")

    def stor_bytes_deterministic(
        self,
        remote_path: str,
        size_bytes: int,
        seed_byte: int = 0x5A,
        chunk_size: int = 65536,
    ) -> tuple[str, str]:
        """決定論的データストリームをアップロードし、(完了応答, SHA-256 hex) を返します。"""
        raw_data, _ = self.open_pasv_tcp()
        data_sock: Optional[ssl.SSLSocket] = None
        h = hashlib.sha256()
        block = bytes([seed_byte & 0xFF]) * chunk_size
        remaining = size_bytes
        try:
            r_cmd = self.send_cmd(f"STOR {remote_path}")
            if not r_cmd.startswith(("125", "150")):
                raise RuntimeError(f"STOR 開始拒否 ({remote_path}): {r_cmd}")
            data_sock = self.wrap_data_tls(raw_data, reuse_session=True)
            while remaining > 0:
                to_send = block if remaining >= chunk_size else block[:remaining]
                data_sock.sendall(to_send)
                h.update(to_send)
                remaining -= len(to_send)
            try:
                data_sock.unwrap()
            except OSError:
                pass
        finally:
            try:
                (data_sock or raw_data).close()
            except OSError:
                pass
        r_done = self.read_reply()
        if not r_done.startswith("226"):
            raise RuntimeError(f"STOR 完了異常 ({remote_path}): {r_done}")
        return r_done, h.hexdigest()

    def retr_stream_sha256(
        self,
        remote_path: str,
        *,
        reuse_session: bool = True,
        chunk_size: int = 65536,
        slow_sleep_sec: float = 0.0,
        max_bytes: Optional[int] = None,
    ) -> tuple[str, str, int]:
        """RETR をストリーム受信して SHA-256 と総バイト数を返します（Slow Read 制御対応）。"""
        raw_data, _ = self.open_pasv_tcp()
        data_sock: Optional[ssl.SSLSocket] = None
        h = hashlib.sha256()
        total = 0
        try:
            r_cmd = self.send_cmd(f"RETR {remote_path}")
            if not r_cmd.startswith(("125", "150")):
                raise RuntimeError(f"RETR 開始拒否 ({remote_path}): {r_cmd}")
            data_sock = self.wrap_data_tls(raw_data, reuse_session=reuse_session)
            while True:
                buf = data_sock.recv(chunk_size)
                if not buf:
                    break
                h.update(buf)
                total += len(buf)
                if max_bytes is not None and total >= max_bytes:
                    break
                if slow_sleep_sec > 0:
                    time.sleep(slow_sleep_sec)
        finally:
            try:
                (data_sock or raw_data).close()
            except OSError:
                pass
        if max_bytes is not None:
            return "PARTIAL", h.hexdigest(), total
        r_done = self.read_reply()
        return r_done, h.hexdigest(), total

    def close(self, send_quit: bool = False) -> None:
        if send_quit and self.sock:
            try:
                self.sock.sendall(b"QUIT\r\n")
            except OSError:
                pass
        if self.sock:
            try:
                self.sock.close()
            except OSError:
                pass
            self.sock = None
        if self.raw_sock:
            try:
                self.raw_sock.close()
            except OSError:
                pass
            self.raw_sock = None

