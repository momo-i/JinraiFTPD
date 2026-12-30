# ============================================================================
# ファイル名 : mgmt_client.py
# 機能概要   : 管理 HTTPS API 通信・TOTP 生成・初期ブートストラップ/アカウント構成クライアント
# 作成者     : momo-i
# 作成日     : 2026-12-30
# 更新日     : 2026-12-30
# ============================================================================

from __future__ import annotations

import base64
import hashlib
import hmac
import http.client
import json
import ssl
import struct
import time
from typing import Any, Callable, Optional


def generate_totp(base32_secret: str, timestamp: Optional[float] = None, digits: int = 6, period: int = 30) -> str:
    """RFC 6238 に準拠して Base32 シークレットから TOTP コードを生成します。"""
    normalized = base32_secret.strip().replace(" ", "").upper()
    padding = "=" * ((8 - len(normalized) % 8) % 8)
    key = base64.b32decode(normalized + padding, casefold=True)
    counter = int((time.time() if timestamp is None else timestamp) // period)
    msg = struct.pack(">Q", counter)
    digest = hmac.new(key, msg, hashlib.sha1).digest()
    offset = digest[-1] & 0x0F
    code_int = struct.unpack(">I", digest[offset : offset + 4])[0] & 0x7FFFFFFF
    return str(code_int % (10**digits)).zfill(digits)


class ManagementApiClient:
    """標準ライブラリのみで構成された JinraiFTPD 管理 HTTPS API クライアントです。"""

    def __init__(self, host: str, port: int, timeout: float = 15.0) -> None:
        self.host = host
        self.port = port
        self.timeout = timeout
        self._ctx = ssl._create_unverified_context()
        self.bearer_token: Optional[str] = None
        self.session_cookie: Optional[str] = None

    def request(
        self,
        method: str,
        path: str,
        body: Any = None,
        *,
        bearer: Optional[str] = None,
        cookie: Optional[str] = None,
        include_csrf_header: bool = True,
        origin: Optional[str] = None,
        timeout: Optional[float] = None,
    ) -> tuple[int, Any, str, dict[str, str]]:
        """HTTPS リクエストを実行し、(status, parsed_json_or_none, raw_text, headers) を返します。"""
        headers: dict[str, str] = {"Accept": "application/json"}
        payload_bytes: Optional[bytes] = None
        if body is not None:
            payload_bytes = json.dumps(body).encode("utf-8")
            headers["Content-Type"] = "application/json"
        if bearer:
            headers["Authorization"] = f"Bearer {bearer}"
        if cookie:
            headers["Cookie"] = f"jinrai_session={cookie}"
        if include_csrf_header:
            headers["X-Requested-With"] = "JinraiFTPD"
        if origin:
            headers["Origin"] = origin

        conn = http.client.HTTPSConnection(
            self.host,
            self.port,
            timeout=timeout or self.timeout,
            context=self._ctx,
        )
        try:
            conn.request(method, path, body=payload_bytes, headers=headers)
            resp = conn.getresponse()
            raw = resp.read().decode("utf-8", errors="replace")
            resp_headers = {k.lower(): v for k, v in resp.getheaders()}
            parsed: Any = None
            if raw:
                try:
                    parsed = json.loads(raw)
                except json.JSONDecodeError:
                    parsed = None
            return resp.status, parsed, raw, resp_headers
        finally:
            conn.close()

    def auth_request(self, method: str, path: str, body: Any = None) -> tuple[int, Any, str, dict[str, str]]:
        return self.request(method, path, body, bearer=self.bearer_token)

    def wait_ready(self, timeout_sec: float = 35.0) -> dict[str, Any]:
        """管理 API の稼働および Rust エンジン接続完了を待機します。"""
        deadline = time.monotonic() + timeout_sec
        last_err = ""
        while time.monotonic() < deadline:
            try:
                status, data, raw, _ = self.request("GET", "/api/v1/system/health", timeout=3.0)
                if status == 200 and isinstance(data, dict) and data.get("isEngineConnected") is True:
                    return data
                last_err = f"status={status} body={raw[:200]}"
            except OSError as ex:
                last_err = str(ex)
            time.sleep(0.3)
        raise TimeoutError(f"Host/Engine が準備完了になりませんでした: {last_err}")

    def wait_health_engine(self, timeout_sec: float = 30.0) -> tuple[bool, float]:
        """Engine 再接続完了まで待機し、(成功有無, 所要秒数) を返します。"""
        start = time.monotonic()
        deadline = start + timeout_sec
        while time.monotonic() < deadline:
            try:
                status, data, _, _ = self.request("GET", "/api/v1/system/health", timeout=2.0)
                if status == 200 and isinstance(data, dict) and data.get("isEngineConnected") is True:
                    return True, round(time.monotonic() - start, 3)
            except OSError:
                pass
            time.sleep(0.15)
        return False, round(time.monotonic() - start, 3)

    def bootstrap_and_login(self, bootstrap_token: str, username: str, password: str) -> str:
        """初期ブートストラップを実行し、TOTP を用いて SuperAdmin セッションを取得します。"""
        status, data, raw, _ = self.request(
            "POST",
            "/api/v1/auth/bootstrap",
            {
                "bootstrapToken": bootstrap_token,
                "username": username,
                "password": password,
            },
        )
        if status != 200 or not isinstance(data, dict):
            raise RuntimeError(f"ブートストラップ失敗: status={status} body={raw[:400]}")
        totp_secret = str(data.get("totpSecretBase32") or data.get("totpSecret") or "")
        if not totp_secret:
            raise RuntimeError(f"ブートストラップ応答に totpSecretBase32 が含まれていません: {raw[:300]}")
        token, cookie = self.login_with_password(username, password, totp_secret)
        self.bearer_token = token
        self.session_cookie = cookie
        return totp_secret

    def login_with_password(
        self,
        username: str,
        password: str,
        totp_secret: Optional[str] = None,
    ) -> tuple[str, Optional[str]]:
        """パスワード（および必要時 TOTP）でログインし、(bearer_token, cookie_value) を返します。"""
        status, data, raw, hdrs = self.request(
            "POST",
            "/api/v1/auth/login",
            {"username": username, "password": password},
        )
        if status != 200 or not isinstance(data, dict):
            raise RuntimeError(f"ログイン失敗 ({username}): status={status} body={raw[:300]}")
        cookie_val = _extract_session_cookie(hdrs.get("set-cookie", ""))
        if data.get("requiresMfa") or data.get("mfaRequired"):
            if not totp_secret:
                raise RuntimeError(f"TOTP が必要ですがシークレットが未指定です: {username}")
            mfa_token = str(data["mfaToken"])
            code = generate_totp(totp_secret)
            s2, d2, r2, h2 = self.request(
                "POST",
                "/api/v1/auth/totp",
                {"mfaToken": mfa_token, "code": code},
            )
            if s2 != 200 or not isinstance(d2, dict):
                raise RuntimeError(f"TOTP 認証失敗 ({username}): status={s2} body={r2[:300]}")
            cookie_val = _extract_session_cookie(h2.get("set-cookie", "")) or cookie_val
            return str(d2.get("accessToken") or d2.get("token") or ""), cookie_val
        return str(data.get("accessToken") or data.get("token") or ""), cookie_val

    def create_admin_user(self, username: str, password: str, role: str) -> dict[str, Any]:
        status, data, raw, _ = self.auth_request(
            "POST",
            "/api/v1/admin-users",
            {
                "username": username,
                "password": password,
                "role": role,
                "ed25519PublicKeyBase64": None,
                "keyIdentifier": None,
            },
        )
        if status not in (200, 201) or not isinstance(data, dict):
            raise RuntimeError(f"管理者作成失敗 ({username}/{role}): status={status} body={raw[:300]}")
        return data

    def create_mount(self, virtual_path: str, physical_path: str) -> dict[str, Any]:
        status, data, raw, _ = self.auth_request(
            "POST",
            "/api/v1/mounts",
            {
                "virtualPath": virtual_path,
                "providerType": "Local",
                "rootPathOrConfig": physical_path,
                "isReadOnly": False,
                "isEnabled": True,
                "physicalPaths": [physical_path],
                "ownerPermissionsMask": 63,
                "groupPermissionsMask": 63,
                "otherPermissionsMask": 63,
                "createDirectoryIfNotExists": True,
            },
        )
        if status not in (200, 201) or not isinstance(data, dict):
            raise RuntimeError(f"マウント作成失敗: status={status} body={raw[:300]}")
        return data

    def create_ftp_user(
        self,
        username: str,
        password: str,
        home_path: str = "/",
        max_concurrent_sessions: int = 0,
    ) -> dict[str, Any]:
        status, data, raw, _ = self.auth_request(
            "POST",
            "/api/v1/users",
            {
                "username": username,
                "password": password,
                "isEnabled": True,
                "homeVirtualPath": home_path,
                "maxConcurrentSessions": max_concurrent_sessions,
                "maxConcurrentTransfers": 0,
                "bandwidthLimitBps": 0,
                "groupIds": [],
                "userLevel": "Normal",
                "ignoreMaxUsersLimit": True,
                "maxConcurrentConnections": 0,
            },
        )
        if status not in (200, 201) or not isinstance(data, dict):
            raise RuntimeError(f"FTP ユーザー作成失敗 ({username}): status={status} body={raw[:300]}")
        return data

    def create_acl(self, virtual_path: str, user_id: str, permissions_mask: int = 63) -> dict[str, Any]:
        status, data, raw, _ = self.auth_request(
            "POST",
            "/api/v1/acls",
            {
                "virtualPathPrefix": virtual_path,
                "principalType": "User",
                "principalId": user_id,
                "effect": "Allow",
                "permissionsMask": permissions_mask,
                "inheritToChildren": True,
            },
        )
        if status not in (200, 201) or not isinstance(data, dict):
            raise RuntimeError(f"ACL 作成失敗: status={status} body={raw[:300]}")
        return data

    def get_settings(self) -> dict[str, Any]:
        status, data, raw, _ = self.auth_request("GET", "/api/v1/settings")
        if status != 200 or not isinstance(data, dict):
            raise RuntimeError(f"設定取得失敗: status={status} body={raw[:300]}")
        return data

    def update_settings(self, mutator: Callable[[dict[str, Any]], None]) -> dict[str, Any]:
        settings = self.get_settings()
        mutator(settings)
        settings.pop("generation", None)
        status, data, raw, _ = self.auth_request("PUT", "/api/v1/settings", settings)
        if status != 200 or not isinstance(data, dict):
            raise RuntimeError(f"設定更新失敗: status={status} body={raw[:400]}")
        return data

    def clear_ip_blocks(self) -> None:
        self.auth_request("DELETE", "/api/v1/security/ip-blocks")


def _extract_session_cookie(set_cookie_header: str) -> Optional[str]:
    if not set_cookie_header:
        return None
    for part in set_cookie_header.split(";"):
        piece = part.strip()
        if piece.startswith("jinrai_session="):
            return piece.split("=", 1)[1].strip()
    return None
