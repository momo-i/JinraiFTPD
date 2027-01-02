# -*- coding: utf-8 -*-
"""
File       : capture-manual-screenshots.py
Overview   : Serve wwwroot locally, intercept API calls with RFC-reserved/fictional mock data,
             and capture all Web UI & public share page screenshots for the MkDocs manual.
Author     : momo-i
Created    : 2026-12-29
Updated    : 2027-01-02
"""

from __future__ import annotations

import argparse
import http.server
import json
import mimetypes
import pathlib
import re
import socketserver
import threading
import urllib.parse
from datetime import datetime, timedelta, timezone
from typing import Any

from playwright.sync_api import Page, Route, sync_playwright

try:
    from PIL import Image

    HAS_PILLOW = True
except ImportError:
    HAS_PILLOW = False


REPO_ROOT = pathlib.Path(__file__).resolve().parent.parent
DEFAULT_WWWROOT = REPO_ROOT / "src" / "JinraiFTPD.Management.Api" / "wwwroot"
DEFAULT_OUT_DIR = REPO_ROOT / "docs" / "assets" / "screenshots"

SHARE_DOWNLOAD_TOKEN = "ManualDemoDownloadToken000000000001"
SHARE_UPLOAD_TOKEN = "ManualDemoUploadToken0000000000002"

USER_ALICE_ID = "11111111-1111-4111-8111-111111111101"
USER_BOB_ID = "11111111-1111-4111-8111-111111111102"
USER_CAROL_ID = "11111111-1111-4111-8111-111111111103"
USER_DAVE_ID = "11111111-1111-4111-8111-111111111104"

GROUP_ADMINS_ID = "22222222-2222-4222-8222-222222222201"
GROUP_USERS_ID = "22222222-2222-4222-8222-222222222202"

MOUNT_ROOT_ID = "33333333-3333-4333-8333-333333333301"
MOUNT_SHARED_ID = "33333333-3333-4333-8333-333333333302"
MOUNT_S3_ID = "33333333-3333-4333-8333-333333333303"

CERT_FTPS_ID = "44444444-4444-4444-8444-444444444401"
CERT_SELF_ID = "44444444-4444-4444-8444-444444444402"

ADMIN_SUPER_ID = "55555555-5555-4555-8555-555555555501"
ADMIN_OPS_ID = "55555555-5555-4555-8555-555555555502"
ADMIN_AUDITOR_ID = "55555555-5555-4555-8555-555555555503"

AUDIT_ID_1 = "66666666-6666-4666-8666-666666666601"
AUDIT_ID_2 = "66666666-6666-4666-8666-666666666602"
AUDIT_ID_3 = "66666666-6666-4666-8666-666666666603"
AUDIT_ID_4 = "66666666-6666-4666-8666-666666666604"
AUDIT_ID_5 = "66666666-6666-4666-8666-666666666605"

BASE_TIME = datetime(2027, 1, 2, 4, 0, 0, tzinfo=timezone.utc)

SMB_PROFILE_ID = "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaa01"
SMB_SHARE_DATA_ID = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbb01"
SMB_SHARE_CERT_ID = "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbb02"
CERT_WATCH_ID = "44444444-4444-4444-8444-444444444403"


def read_app_version() -> str:
    """Read the current release version from the repository root VERSION file."""
    return (REPO_ROOT / "VERSION").read_text(encoding="utf-8").strip()


def iso(dt: datetime) -> str:
    """Format a UTC datetime as an ISO-8601 string with Z suffix."""
    return dt.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def make_wwwroot_handler(wwwroot: pathlib.Path):
    """Create an HTTP handler serving wwwroot assets and /share/{token} routes."""

    class WwwrootHandler(http.server.SimpleHTTPRequestHandler):
        def __init__(self, *args: Any, **kwargs: Any) -> None:
            super().__init__(*args, directory=str(wwwroot), **kwargs)

        def do_GET(self) -> None:
            parsed = urllib.parse.urlsplit(self.path)
            path = parsed.path
            if re.match(r"^/share/[A-Za-z0-9_-]{32,128}$", path):
                share_html = wwwroot / "share.html"
                data = share_html.read_bytes()
                self.send_response(200)
                self.send_header("Content-Type", "text/html; charset=utf-8")
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)
                return
            if path == "/" or path == "":
                self.path = "/index.html"
            super().do_GET()

        def guess_type(self, path: str) -> str:
            ctype, _ = mimetypes.guess_type(path)
            if path.endswith(".js"):
                return "application/javascript; charset=utf-8"
            if path.endswith(".css"):
                return "text/css; charset=utf-8"
            if path.endswith(".html"):
                return "text/html; charset=utf-8"
            return ctype or "application/octet-stream"

        def log_message(self, format: str, *args: Any) -> None:
            return

    return WwwrootHandler


class ReusableThreadingTCPServer(socketserver.ThreadingMixIn, http.server.HTTPServer):
    """Threaded HTTP server that allows immediate port reuse."""

    daemon_threads = True
    allow_reuse_address = True


def build_mock_data(app_version: str) -> dict[str, Any]:
    """Build RFC-reserved / fictional mock API payloads matching Web UI schemas."""
    traffic_points = []
    for i in range(30):
        t = BASE_TIME - timedelta(seconds=(29 - i) * 10)
        wave = [
            1.8, 2.2, 2.7, 3.1, 2.9, 3.6, 4.4, 5.1, 4.8, 5.6,
            6.2, 5.4, 4.9, 4.1, 3.5, 3.9, 4.7, 5.3, 6.0, 6.4,
            5.8, 5.0, 4.5, 4.2, 4.8, 5.5, 5.9, 5.2, 4.7, 5.1,
        ][i]
        in_wave = [
            0.7, 0.9, 1.1, 1.3, 1.0, 1.5, 1.9, 2.2, 2.0, 2.5,
            2.9, 2.4, 2.1, 1.8, 1.4, 1.7, 2.0, 2.3, 2.8, 3.1,
            2.7, 2.3, 1.9, 1.6, 2.1, 2.6, 2.9, 2.4, 2.0, 2.2,
        ][i]
        traffic_points.append(
            {
                "timestampUtc": iso(t),
                "outBytesPerSec": int(wave * 1024 * 1024),
                "inBytesPerSec": int(in_wave * 1024 * 1024),
            }
        )

    users = [
        {
            "id": USER_ALICE_ID,
            "username": "alice",
            "userLevel": "Super",
            "isEnabled": True,
            "groupIds": [GROUP_ADMINS_ID],
            "groupNames": ["ftp-admins"],
            "expiresAtUtc": iso(BASE_TIME + timedelta(days=180)),
            "lastOnlineAtUtc": iso(BASE_TIME - timedelta(minutes=3)),
            "uploadedBytes": 2_480_120_832,
            "downloadedBytes": 5_912_480_256,
            "isLocked": False,
            "lockedUntilUtc": None,
            "maxConcurrentSessions": 5,
            "memo": "レポート配信担当",
            "ipAccessRules": [{"id": "r1", "action": "allow", "cidr": "192.0.2.0/24"}],
        },
        {
            "id": USER_BOB_ID,
            "username": "bob",
            "userLevel": "Normal",
            "isEnabled": True,
            "groupIds": [GROUP_USERS_ID],
            "groupNames": ["ftp-users"],
            "expiresAtUtc": iso(BASE_TIME + timedelta(days=90)),
            "lastOnlineAtUtc": iso(BASE_TIME - timedelta(minutes=12)),
            "uploadedBytes": 842_104_320,
            "downloadedBytes": 1_942_810_624,
            "isLocked": False,
            "lockedUntilUtc": None,
            "maxConcurrentSessions": 3,
            "memo": "外部連携オペレーター (SFTP)",
            "ipAccessRules": [{"id": "r2", "action": "allow", "cidr": "203.0.113.0/24"}],
        },
        {
            "id": USER_CAROL_ID,
            "username": "carol",
            "userLevel": "Guest",
            "isEnabled": True,
            "groupIds": [GROUP_USERS_ID],
            "groupNames": ["ftp-users"],
            "expiresAtUtc": None,
            "lastOnlineAtUtc": iso(BASE_TIME - timedelta(hours=2)),
            "uploadedBytes": 124_518_400,
            "downloadedBytes": 356_515_840,
            "isLocked": False,
            "lockedUntilUtc": None,
            "maxConcurrentSessions": 1,
            "memo": "参照専用アカウント",
            "ipAccessRules": [],
        },
        {
            "id": USER_DAVE_ID,
            "username": "dave",
            "userLevel": "Normal",
            "isEnabled": False,
            "groupIds": [GROUP_USERS_ID],
            "groupNames": ["ftp-users"],
            "expiresAtUtc": iso(BASE_TIME + timedelta(days=14)),
            "lastOnlineAtUtc": iso(BASE_TIME - timedelta(days=3)),
            "uploadedBytes": 18_432_000,
            "downloadedBytes": 54_210_560,
            "isLocked": True,
            "lockedUntilUtc": iso(datetime.now(timezone.utc) + timedelta(hours=3)),
            "maxConcurrentSessions": 1,
            "memo": "一時停止・ロック例",
            "ipAccessRules": [],
        },
    ]

    groups = [
        {
            "id": GROUP_ADMINS_ID,
            "name": "ftp-admins",
            "description": "FTP 管理ユーザーグループ",
            "isEnabled": True,
            "maxConcurrentSessions": 10,
            "memberCount": 1,
            "ipAccessRules": [],
            "scheduleEnabled": False,
            "allowedSchedules": [],
        },
        {
            "id": GROUP_USERS_ID,
            "name": "ftp-users",
            "description": "一般利用者グループ",
            "isEnabled": True,
            "maxConcurrentSessions": 5,
            "memberCount": 2,
            "ipAccessRules": [],
            "scheduleEnabled": True,
            "allowedSchedules": [
                {"dayOfWeek": 1, "startTime": "08:00", "endTime": "20:00"}
            ],
        },
    ]

    mounts = [
        {
            "id": MOUNT_ROOT_ID,
            "virtualPath": "/",
            "providerType": "Local",
            "rootPathOrConfig": r"D:\ftproot",
            "physicalPaths": [r"D:\ftproot"],
            "isReadOnly": False,
            "isEnabled": True,
            "ownerUserId": USER_ALICE_ID,
            "ownerGroupId": GROUP_ADMINS_ID,
            "ownerPermissionsMask": 63,
            "groupPermissionsMask": 3,
            "otherPermissionsMask": 0,
            "diskQuotaKb": 0,
        },
        {
            "id": MOUNT_SHARED_ID,
            "virtualPath": "/shared",
            "providerType": "Local",
            "rootPathOrConfig": r"E:\shared",
            "physicalPaths": [r"E:\shared"],
            "isReadOnly": False,
            "isEnabled": True,
            "ownerUserId": USER_ALICE_ID,
            "ownerGroupId": GROUP_USERS_ID,
            "ownerPermissionsMask": 63,
            "groupPermissionsMask": 15,
            "otherPermissionsMask": 0,
            "diskQuotaKb": 52428800,
        },
        {
            "id": MOUNT_S3_ID,
            "virtualPath": "/archive-s3",
            "providerType": "S3",
            "rootPathOrConfig": json.dumps(
                {
                    "bucket": "example-archive-bucket",
                    "prefix": "jinrai/",
                    "endpoint": "https://s3.example.com",
                    "region": "ap-northeast-1",
                    "accessKeyId": "EXAMPLEKEY00001",
                    "secretAccessKey": "********",
                    "forcePathStyle": True,
                }
            ),
            "physicalPaths": [],
            "isReadOnly": True,
            "isEnabled": True,
            "ownerUserId": USER_ALICE_ID,
            "ownerGroupId": GROUP_ADMINS_ID,
            "ownerPermissionsMask": 3,
            "groupPermissionsMask": 3,
            "otherPermissionsMask": 0,
            "diskQuotaKb": 0,
        },
    ]

    acls = [
        {
            "id": "77777777-7777-4777-8777-777777777701",
            "virtualPathPrefix": "/",
            "principalType": "Group",
            "principalId": GROUP_ADMINS_ID,
            "effect": "Allow",
            "permissionsMask": 63,
        },
        {
            "id": "77777777-7777-4777-8777-777777777702",
            "virtualPathPrefix": "/shared",
            "principalType": "Group",
            "principalId": GROUP_USERS_ID,
            "effect": "Allow",
            "permissionsMask": 15,
        },
        {
            "id": "77777777-7777-4777-8777-777777777703",
            "virtualPathPrefix": "/shared/internal",
            "principalType": "User",
            "principalId": USER_CAROL_ID,
            "effect": "Deny",
            "permissionsMask": 63,
        },
    ]

    audits = [
        {
            "id": AUDIT_ID_1,
            "occurredAtUtc": iso(BASE_TIME - timedelta(minutes=2)),
            "action": "FTPS_SESSION_OPENED",
            "result": "Succeeded",
            "actorType": "FtpUser",
            "actorId": USER_ALICE_ID,
            "actorDisplayName": "alice",
            "sourceIp": "192.0.2.10",
            "targetResource": "/reports/q4-summary.pdf",
            "prevHash": "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
            "entryHash": "a7f1c3d94e2b8810c54d2b3e6a1908f45e2c11d9a0b3c7d8e1f2a3b4c5d6e7f8",
            "detailJson": json.dumps(
                {
                    "protocol": "FTPS",
                    "kex": "X25519MLKEM768",
                    "username": "alice",
                    "ip": "192.0.2.10",
                },
                ensure_ascii=False,
            ),
        },
        {
            "id": AUDIT_ID_2,
            "occurredAtUtc": iso(BASE_TIME - timedelta(minutes=8)),
            "action": "SFTP_SESSION_OPENED",
            "result": "Succeeded",
            "actorType": "FtpUser",
            "actorId": USER_BOB_ID,
            "actorDisplayName": "bob",
            "sourceIp": "203.0.113.25",
            "targetResource": "/shared/release-notes.zip",
            "prevHash": "4b227777d4dd1fc61c6f884f48641d02b4d121d3fd328cb08b5531fcacdabf8a",
            "entryHash": "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
            "detailJson": json.dumps(
                {
                    "protocol": "SFTP",
                    "kex": "mlkem768x25519-sha256",
                    "username": "bob",
                    "ip": "203.0.113.25",
                },
                ensure_ascii=False,
            ),
        },
        {
            "id": AUDIT_ID_3,
            "occurredAtUtc": iso(BASE_TIME - timedelta(minutes=19)),
            "action": "SETTINGS_UPDATED",
            "result": "Succeeded",
            "actorType": "Admin",
            "actorId": ADMIN_SUPER_ID,
            "actorDisplayName": "superadmin",
            "sourceIp": "192.0.2.10",
            "targetResource": "server-config",
            "prevHash": "ef2d127de37b942baad06145e54b0c619a1f22327b2ebbcfbec78f5564afe39d",
            "entryHash": "4b227777d4dd1fc61c6f884f48641d02b4d121d3fd328cb08b5531fcacdabf8a",
            "detailJson": json.dumps(
                {"generation": 12, "reason": "PQC 設定確認"},
                ensure_ascii=False,
            ),
        },
        {
            "id": AUDIT_ID_4,
            "occurredAtUtc": iso(BASE_TIME - timedelta(minutes=34)),
            "action": "ADMIN_LOGIN",
            "result": "Succeeded",
            "actorType": "Admin",
            "actorId": ADMIN_SUPER_ID,
            "actorDisplayName": "superadmin",
            "sourceIp": "192.0.2.10",
            "targetResource": "management-ui",
            "prevHash": "e7f6c011776e8db7cd330b54174fd76f7d0216b612387a5ffcfb81e6f0919683",
            "entryHash": "ef2d127de37b942baad06145e54b0c619a1f22327b2ebbcfbec78f5564afe39d",
            "detailJson": json.dumps(
                {"mode": "Passkey", "deviceName": "Security Key (Windows Hello)"},
                ensure_ascii=False,
            ),
        },
        {
            "id": AUDIT_ID_5,
            "occurredAtUtc": iso(BASE_TIME - timedelta(hours=1)),
            "action": "FTP_LOGIN_FAILED",
            "result": "Failed",
            "actorType": "FtpUser",
            "actorId": "unknown",
            "actorDisplayName": "guest-test",
            "sourceIp": "198.51.100.42",
            "targetResource": "ftp",
            "prevHash": "0000000000000000000000000000000000000000000000000000000000000000",
            "entryHash": "e7f6c011776e8db7cd330b54174fd76f7d0216b612387a5ffcfb81e6f0919683",
            "detailJson": json.dumps(
                {"protocol": "FTPS", "reason": "パスワード不一致", "ip": "198.51.100.42"},
                ensure_ascii=False,
            ),
        },
    ]

    return {
        "health": {
            "isEngineConnected": True,
            "isInitialized": True,
            "isMaintenanceMode": False,
            "isShuttingDown": False,
        },
        "bootstrap_status": {
            "isInitialized": True,
            "hasPasskeys": True,
        },
        "system_status": {
            "hostingMode": "WindowsService",
            "isServiceInstalled": True,
            "serviceName": "JinraiFTPD",
            "osPlatform": "windows",
        },
        "maintenance": {
            "isMaintenanceMode": False,
            "isShuttingDown": False,
            "activeSessions": 3,
            "activeTransfers": 2,
            "reason": "",
        },
        "system_info": {
            "productName": "JinraiFTPD",
            "hostVersion": app_version,
            "engineVersion": app_version,
            "dotnetRuntime": ".NET 10.0.0",
            "osDescription": "Windows Server 2025 (x64)",
            "dataDirectory": r"C:\JinraiData\data",
            "serverStartedAtUtc": iso(BASE_TIME - timedelta(hours=4)),
            "localDocsAvailable": True,
            "localDocsPath": r"C:\JinraiData\data\docs\index.html",
            "localDocsArchiveFileName": f"jinraiftpd-docs-v{app_version}.zip",
            "localDocsInstallDirectory": r"C:\JinraiData\data\docs",
            "releasePageUrl": f"https://github.com/momo-i/JinraiFTPD/releases/tag/v{app_version}",
        },
        "update_status": {
            "enabled": True,
            "status": "UpToDate",
            "currentVersion": app_version,
            "latestVersion": app_version,
            "updateAvailable": False,
            "shouldShowBanner": False,
            "checkIntervalHours": 24,
            "lastCheckedAtUtc": iso(BASE_TIME - timedelta(minutes=25)),
            "publishedAtUtc": iso(BASE_TIME - timedelta(hours=1, minutes=20)),
            "isSkipped": False,
            "isSnoozed": False,
            "lastError": None,
        },
        "dashboard_snapshot": {
            "server": {
                "serverName": "JinraiFTPD-Prod",
                "serverState": "running",
                "address": "0.0.0.0",
                "lanIps": "192.0.2.10",
                "portsDisplay": "21 (Explicit FTPS) / 2222 (SFTP)",
                "maxUsers": 100,
                "timeoutSeconds": 300,
                "startupTimeUtc": iso(BASE_TIME - timedelta(hours=4)),
                "activeConnections": 3,
                "activeTransfers": 2,
                "outputBytesTotal": 1_845_493_760,
                "inputBytesTotal": 964_689_920,
                "preferPostQuantumKeyExchange": True,
                "postQuantumSessionCount": 2,
                "expiringUsersCount": 0,
                "expiredUsersCount": 0,
            },
            "clients": [
                {
                    "sessionToken": "sess-alice-ftps",
                    "username": "alice",
                    "clientIp": "192.0.2.10",
                    "protocol": "FTPS",
                    "keyExchangeAlgorithm": "X25519MLKEM768",
                    "isPostQuantumKeyExchange": True,
                    "lastCommand": "STOR /reports/q4-summary.pdf",
                    "transferDisplay": "14.2 MB / 20.0 MB",
                    "currentVirtualDirectory": "/reports",
                    "domainName": "ftp.example.com",
                    "memo": "レポート配信",
                    "lastDownloadSpeedKbps": 4250.5,
                    "lastUploadSpeedKbps": 3120.2,
                    "sessionDownloadBytes": 42_500_000,
                    "sessionUploadBytes": 14_889_779,
                    "clientType": "FileZilla 3.68",
                    "realtimeSpeedKbps": 3120.2,
                    "estimatedRemainingDisplay": "2sec",
                    "connectedDurationDisplay": "12m 34s",
                    "idleDurationDisplay": "0sec",
                    "rateLimitDisplay": "unlimited",
                    "userDownloadedBytes": 5_912_480_256,
                    "userUploadedBytes": 2_480_120_832,
                    "userLevel": "Super",
                    "groupNames": "ftp-admins",
                },
                {
                    "sessionToken": "sess-bob-sftp",
                    "username": "bob",
                    "clientIp": "203.0.113.25",
                    "protocol": "SFTP",
                    "keyExchangeAlgorithm": "mlkem768x25519-sha256",
                    "isPostQuantumKeyExchange": True,
                    "lastCommand": "RETR /shared/release-notes.zip",
                    "transferDisplay": "8.6 MB / 12.0 MB",
                    "currentVirtualDirectory": "/shared",
                    "domainName": "ftp.example.com",
                    "memo": "外部連携",
                    "lastDownloadSpeedKbps": 2840.0,
                    "lastUploadSpeedKbps": 0.0,
                    "sessionDownloadBytes": 9_017_753,
                    "sessionUploadBytes": 0,
                    "clientType": "OpenSSH_10.0",
                    "realtimeSpeedKbps": 2840.0,
                    "estimatedRemainingDisplay": "1sec",
                    "connectedDurationDisplay": "6m 18s",
                    "idleDurationDisplay": "0sec",
                    "rateLimitDisplay": "unlimited",
                    "userDownloadedBytes": 1_942_810_624,
                    "userUploadedBytes": 842_104_320,
                    "userLevel": "Normal",
                    "groupNames": "ftp-users",
                },
                {
                    "sessionToken": "sess-carol-ftps",
                    "username": "carol",
                    "clientIp": "198.51.100.42",
                    "protocol": "FTPS",
                    "keyExchangeAlgorithm": "X25519",
                    "isPostQuantumKeyExchange": False,
                    "lastCommand": "IDLE",
                    "transferDisplay": "0 / 0 bytes",
                    "currentVirtualDirectory": "/shared",
                    "domainName": "ftp.example.com",
                    "memo": "参照専用",
                    "lastDownloadSpeedKbps": 1120.4,
                    "lastUploadSpeedKbps": 0.0,
                    "sessionDownloadBytes": 1_048_576,
                    "sessionUploadBytes": 0,
                    "clientType": "WinSCP 6.3",
                    "realtimeSpeedKbps": 0.0,
                    "estimatedRemainingDisplay": "-",
                    "connectedDurationDisplay": "28m 05s",
                    "idleDurationDisplay": "42sec",
                    "rateLimitDisplay": "unlimited",
                    "userDownloadedBytes": 356_515_840,
                    "userUploadedBytes": 124_518_400,
                    "userLevel": "Guest",
                    "groupNames": "ftp-users",
                },
            ],
            "logs": [
                {
                    "id": 1,
                    "level": "INFO",
                    "category": "HOST",
                    "timestampUtc": iso(BASE_TIME - timedelta(minutes=15)),
                    "message": "JinraiFTPD 管理サーバーを起動しました (TLS 証明書: ftp.example.com)。",
                },
                {
                    "id": 2,
                    "level": "INFO",
                    "category": "ENGINE",
                    "timestampUtc": iso(BASE_TIME - timedelta(minutes=14)),
                    "message": "FTPS (21) / SFTP (2222) リスナーの待ち受けを開始しました (耐量子ハイブリッド鍵交換: 有効)。",
                },
                {
                    "id": 3,
                    "level": "NOTICE",
                    "category": "AUTH",
                    "timestampUtc": iso(BASE_TIME - timedelta(minutes=12)),
                    "message": "ユーザー bob が SFTP でログインしました (接続元: 203.0.113.25 / kex=mlkem768x25519-sha256)。",
                },
                {
                    "id": 4,
                    "level": "NOTICE",
                    "category": "AUTH",
                    "timestampUtc": iso(BASE_TIME - timedelta(minutes=3)),
                    "message": "ユーザー alice が FTPS でログインしました (接続元: 192.0.2.10 / kex=X25519MLKEM768)。",
                },
                {
                    "id": 5,
                    "level": "INFO",
                    "category": "TRANSFER",
                    "timestampUtc": iso(BASE_TIME - timedelta(minutes=2)),
                    "message": "alice がアップロードを開始しました: /reports/q4-summary.pdf (20.0 MB)。",
                },
                {
                    "id": 6,
                    "level": "INFO",
                    "category": "TRANSFER",
                    "timestampUtc": iso(BASE_TIME - timedelta(minutes=1)),
                    "message": "bob がダウンロードを開始しました: /shared/release-notes.zip (12.0 MB)。",
                },
                {
                    "id": 7,
                    "level": "INFO",
                    "category": "CLUSTER",
                    "timestampUtc": iso(BASE_TIME - timedelta(seconds=35)),
                    "message": "レプリカノード ftp-replica-01 との死活確認に成功しました (リビジョン: 42)。",
                },
            ],
        },
        "traffic_history": {
            "currentOutBytesPerSec": int(5.1 * 1024 * 1024),
            "currentInBytesPerSec": int(2.2 * 1024 * 1024),
            "totalOutBytes": 1_845_493_760,
            "totalInBytes": 964_689_920,
            "points": traffic_points,
        },
        "users": users,
        "groups": groups,
        "mounts": mounts,
        "acls": acls,
        "storage_providers": [
            {"providerType": "Local", "displayName": "Local ファイルシステム"},
            {"providerType": "S3", "displayName": "S3 互換ストレージ"},
        ],
        "quotas": [
            {
                "id": "88888888-8888-4888-8888-888888888801",
                "principalType": "User",
                "principalId": USER_ALICE_ID,
                "maxBytes": 100 * 1024 * 1024 * 1024,
                "usedBytesCached": 34_896_609_280,
                "updatedAtUtc": iso(BASE_TIME - timedelta(hours=3)),
            },
            {
                "id": "88888888-8888-4888-8888-888888888802",
                "principalType": "Group",
                "principalId": GROUP_USERS_ID,
                "maxBytes": 50 * 1024 * 1024 * 1024,
                "usedBytesCached": 18_253_611_008,
                "updatedAtUtc": iso(BASE_TIME - timedelta(days=1)),
            },
        ],
        "retention_settings": {
            "schedulerEnabled": True,
            "checkIntervalMinutes": 360,
            "maxFilesPerRun": 1000,
        },
        "retention_policies": {
            "policies": [
                {
                    "id": "99999999-9999-4999-8999-999999999901",
                    "name": "共有フォルダ古データ ZIP 退避",
                    "targetVirtualPath": "/shared",
                    "destinationVirtualPath": "/archive",
                    "retentionDays": 90,
                    "action": "ArchiveZip",
                    "enabled": True,
                    "filePattern": "*.log;*.csv",
                },
                {
                    "id": "99999999-9999-4999-8999-999999999902",
                    "name": "一時取込データ手動削除",
                    "targetVirtualPath": "/shared/tmp",
                    "destinationVirtualPath": None,
                    "retentionDays": 30,
                    "action": "Delete",
                    "enabled": False,
                    "filePattern": "*.tmp",
                },
            ],
            "mountCandidates": [
                {"virtualPath": "/", "providerType": "Local", "supported": True, "isReadOnly": False},
                {"virtualPath": "/shared", "providerType": "Local", "supported": True, "isReadOnly": False},
                {"virtualPath": "/archive-s3", "providerType": "S3", "supported": False, "isReadOnly": True},
            ],
        },
        "retention_history": [
            {
                "id": "rh-1",
                "startedAtUtc": iso(BASE_TIME - timedelta(hours=6)),
                "policyName": "共有フォルダ古データ ZIP 退避",
                "action": "ArchiveZip",
                "trigger": "Scheduled",
                "status": "Succeeded",
                "processedCount": 14,
                "reclaimedBytes": 268_435_456,
                "summaryMessage": "14 件を ZIP へアーカイブしました。",
            }
        ],
        "settings": {
            "serverName": "JinraiFTPD-Prod",
            "tlsVersionPolicy": "Tls12And13",
            "preferPostQuantumKeyExchange": True,
            "explicitFtpsEnabled": True,
            "explicitFtpsPort": 21,
            "ftpPort": 21,
            "implicitFtpsEnabled": False,
            "implicitFtpsPort": 990,
            "plainFtpEnabled": False,
            "allowPlaintextFtp": False,
            "plainFtpPort": 2121,
            "requireProtP": True,
            "managementPort": 8443,
            "managementHttpsPort": 8443,
            "managementBindAddresses": ["0.0.0.0"],
            "managementAlwaysAllowLocalhost": True,
            "managementAllowedClients": ["127.0.0.1", "::1", "192.0.2.0/24"],
            "currentClientIp": "192.0.2.10",
            "bindAddress": "0.0.0.0",
            "bindIpFamily": "DualStack",
            "ipv4BindMode": "All",
            "ipv4CustomAddress": "",
            "ipv6BindMode": "All",
            "ipv6CustomAddress": "",
            "pasvExternalIp": "203.0.113.10",
            "autoDetectExternalIp": False,
            "ipCheckMode": "Strict",
            "maxNormalUsers": 100,
            "maxConnections": 100,
            "maxConnectionsPerIp": 10,
            "pasvPortMin": 50000,
            "pasvPortMax": 50100,
            "idleTimeoutSeconds": 300,
            "globalDownloadSpeedLimitKbps": 0,
            "globalUploadSpeedLimitKbps": 0,
            "showHiddenFiles": False,
            "checkDataConnectionIp": True,
            "enableReverseDnsLookup": False,
            "disableNoopCommand": False,
            "enableUploadCrc32Check": False,
            "showUnauthorizedFiles": False,
            "inputPacketQuotaEnabled": False,
            "inputPacketQuotaMb": 1024,
            "inputPacketWindowMinutes": 60,
            "outputPacketQuotaEnabled": False,
            "outputPacketQuotaMb": 1024,
            "outputPacketWindowMinutes": 60,
            "autoMultiIpDataConnection": False,
            "additionalServerIps": [],
            "excludedIps": [],
            "enableFileLogging": True,
            "logDirectory": r"C:\JinraiData\logs",
            "fileLogLevel": "INFO",
            "maxLogFileSizeMb": 50,
            "logRetentionDays": 30,
            "logCompressArchive": True,
            "adminLockoutEnabled": True,
            "adminMaxFailedAttempts": 5,
            "adminLockoutDurationHours": 0,
            "ftpLockoutEnabled": True,
            "ftpMaxFailedAttempts": 5,
            "ftpLockoutDurationHours": 0,
            "adminConcurrentSessionPolicy": "Allow",
            "displayTimeZone": "Asia/Tokyo",
            "adminSessionTimeoutSeconds": 1800,
            "autoIpBlockEnabled": True,
            "autoIpBlockMaxFailures": 5,
            "autoIpBlockWindowMinutes": 10,
            "autoIpBlockDurationMinutes": 30,
            "autoIpBlockMonitorFtp": True,
            "autoIpBlockMonitorManagement": True,
            "autoIpBlockWhitelist": ["127.0.0.1", "::1", "192.0.2.0/24"],
            "passwordSprayProtectionEnabled": True,
            "passwordSprayUniqueUsersThreshold": 5,
            "passwordSprayWindowMinutes": 10,
            "passwordSprayDistributedThreshold": 20,
            "sftpEnabled": True,
            "sftpPort": 2222,
            "sftpBanner": "JinraiFTPD SFTP Service",
            "sftpAllowPasswordAuth": True,
            "sftpAllowPublicKeyAuth": True,
            "sftpRequirePublicKeyAuth": False,
            "shareLinksEnabled": True,
            "shareLinksPublicBaseUrl": "https://files.example.com:8443",
            "shareLinksDefaultExpiryHours": 72,
            "shareLinksMaxExpiryDays": 30,
            "shareLinksDefaultMaxUploadSizeMb": 100,
            "serverIpAccessRules": [],
            "accountExpiryNotificationEnabled": True,
            "accountExpiryWarningDays": [7, 3, 1],
            "accountExpiryCheckIntervalMinutes": 60,
        },
        "local_addresses": [
            {"address": "192.0.2.10", "family": "IPv4", "interfaceName": "Ethernet0", "isLoopback": False},
            {"address": "127.0.0.1", "family": "IPv4", "interfaceName": "Loopback", "isLoopback": True},
        ],
        "sftp_host_keys": [
            {
                "id": "hk-1",
                "algorithm": "ecdsa-sha2-nistp256",
                "fingerprintSha256": "SHA256:ExAmPlEfInGeRpRiNt0123456789abcdefghijklmno",
                "createdAtUtc": iso(BASE_TIME - timedelta(days=30)),
                "isActive": True,
            }
        ],
        "ip_blocks": [],
        "certificates_overview": {
            "activeFtps": {
                "certificateId": CERT_FTPS_ID,
                "name": "ftp.example.com (Let's Encrypt)",
                "domains": ["ftp.example.com"],
                "subject": "CN=ftp.example.com",
                "issuer": "CN=E5, O=Let's Encrypt, C=US",
                "notAfterUtc": iso(BASE_TIME + timedelta(days=74)),
                "remainingDays": 74,
                "status": "Active",
                "sourceType": "Acme",
                "isFallbackSelfSigned": False,
            },
            "activeManagement": {
                "certificateId": CERT_FTPS_ID,
                "name": "ftp.example.com (Let's Encrypt)",
                "domains": ["ftp.example.com"],
                "subject": "CN=ftp.example.com",
                "issuer": "CN=E5, O=Let's Encrypt, C=US",
                "notAfterUtc": iso(BASE_TIME + timedelta(days=74)),
                "remainingDays": 74,
                "status": "Active",
                "sourceType": "Acme",
                "isFallbackSelfSigned": False,
            },
            "items": [
                {
                    "id": CERT_FTPS_ID,
                    "name": "ftp.example.com (Let's Encrypt)",
                    "domains": ["ftp.example.com"],
                    "subject": "CN=ftp.example.com",
                    "issuer": "CN=E5, O=Let's Encrypt, C=US",
                    "sourceType": "Acme",
                    "acmeProvider": "LetsEncrypt",
                    "challengeType": "Http01",
                    "notAfterUtc": iso(BASE_TIME + timedelta(days=74)),
                    "remainingDays": 74,
                    "status": "Active",
                    "isActiveForFtps": True,
                    "isActiveForManagement": True,
                    "autoRenew": True,
                    "hasVerificationProgress": True,
                    "verificationStatus": "Succeeded",
                },
                {
                    "id": CERT_WATCH_ID,
                    "name": "ftp-manual.example.com (ファイル監視)",
                    "domains": ["ftp-manual.example.com"],
                    "subject": "CN=ftp-manual.example.com",
                    "issuer": "CN=Example Internal CA",
                    "sourceType": "Manual",
                    "notAfterUtc": iso(BASE_TIME + timedelta(days=60)),
                    "remainingDays": 60,
                    "status": "Idle",
                    "isActiveForFtps": False,
                    "isActiveForManagement": False,
                    "autoRenew": False,
                    "autoReloadEnabled": True,
                    "sourceCertFilePath": r"F:\live\fullchain.pem",
                    "sourceKeyFilePath": r"F:\live\privkey.pem",
                    "lastAutoReloadCheckAtUtc": iso(BASE_TIME - timedelta(minutes=18)),
                    "lastAutoReloadError": None,
                    "hasVerificationProgress": False,
                    "verificationStatus": None,
                },
                {
                    "id": CERT_SELF_ID,
                    "name": "初期自己署名証明書 (バックアップ)",
                    "domains": ["localhost", "192.0.2.10"],
                    "subject": "CN=JinraiFTPD-SelfSigned",
                    "issuer": "CN=JinraiFTPD-SelfSigned",
                    "sourceType": "Manual",
                    "notAfterUtc": iso(BASE_TIME + timedelta(days=340)),
                    "remainingDays": 340,
                    "status": "Idle",
                    "isActiveForFtps": False,
                    "isActiveForManagement": False,
                    "autoRenew": False,
                    "hasVerificationProgress": False,
                    "verificationStatus": None,
                },
            ],
        },
        "admin_users": [
            {
                "id": ADMIN_SUPER_ID,
                "username": "superadmin",
                "role": "SuperAdmin",
                "totpEnabled": True,
                "failedLoginCount": 0,
                "isLocked": False,
                "lockedUntilUtc": None,
            },
            {
                "id": ADMIN_OPS_ID,
                "username": "ops-admin",
                "role": "Operator",
                "totpEnabled": True,
                "failedLoginCount": 0,
                "isLocked": False,
                "lockedUntilUtc": None,
            },
            {
                "id": ADMIN_AUDITOR_ID,
                "username": "auditor01",
                "role": "Auditor",
                "totpEnabled": True,
                "failedLoginCount": 0,
                "isLocked": False,
                "lockedUntilUtc": None,
            },
        ],
        "passkeys": [
            {
                "id": "pk-1",
                "deviceName": "Security Key (Windows Hello)",
                "transports": "internal",
                "signCount": 18,
                "createdAtUtc": iso(BASE_TIME - timedelta(days=20)),
                "lastUsedAtUtc": iso(BASE_TIME - timedelta(minutes=34)),
            }
        ],
        "active_sessions": [
            {
                "sessionId": "adm-sess-0001",
                "adminUsername": "superadmin",
                "role": "SuperAdmin",
                "clientType": "WebUI",
                "remoteIpAddress": "192.0.2.10",
                "createdAtUtc": iso(BASE_TIME - timedelta(minutes=34)),
                "lastAccessedAtUtc": iso(BASE_TIME),
                "isCurrentSession": True,
            },
            {
                "sessionId": "adm-sess-0002",
                "adminUsername": "ops-admin",
                "role": "Operator",
                "clientType": "Desktop",
                "remoteIpAddress": "203.0.113.25",
                "createdAtUtc": iso(BASE_TIME - timedelta(hours=1)),
                "lastAccessedAtUtc": iso(BASE_TIME - timedelta(minutes=5)),
                "isCurrentSession": False,
            },
        ],
        "audit_logs": {
            "items": audits,
            "totalCount": 128,
            "page": 1,
            "pageSize": 50,
            "totalPages": 3,
            "hasPreviousPage": False,
            "hasNextPage": True,
        },
        "audit_verify": {
            "isValid": True,
            "checkedCount": 128,
            "verifiedAtUtc": iso(BASE_TIME),
            "firstEntryHash": "e7f6c011776e8db7cd330b54174fd76f7d0216b612387a5ffcfb81e6f0919683",
            "lastEntryHash": "a7f1c3d94e2b8810c54d2b3e6a1908f45e2c11d9a0b3c7d8e1f2a3b4c5d6e7f8",
        },
        "log_files": {
            "logDirectory": r"C:\JinraiData\logs",
            "files": [
                {
                    "fileName": "jinraiftpd-system-20261229.log",
                    "category": "System",
                    "categoryDisplay": "システム",
                    "lastModifiedUtc": iso(BASE_TIME - timedelta(minutes=1)),
                    "sizeBytes": 184_320,
                },
                {
                    "fileName": "jinraiftpd-access-20261229.log",
                    "category": "Access",
                    "categoryDisplay": "アクセス",
                    "lastModifiedUtc": iso(BASE_TIME - timedelta(minutes=2)),
                    "sizeBytes": 428_160,
                },
                {
                    "fileName": "jinraiftpd-system-20261228.log.gz",
                    "category": "System",
                    "categoryDisplay": "システム",
                    "lastModifiedUtc": iso(BASE_TIME - timedelta(days=1)),
                    "sizeBytes": 52_428,
                },
                {
                    "fileName": "jinraiftpd-access-20261228.log.gz",
                    "category": "Access",
                    "categoryDisplay": "アクセス",
                    "lastModifiedUtc": iso(BASE_TIME - timedelta(days=1)),
                    "sizeBytes": 114_688,
                },
            ],
        },
        "backup_auto_settings": {
            "enabled": True,
            "scheduleFrequency": "Daily",
            "dayOfWeek": 0,
            "timeOfDay": "03:00",
            "backupDirectory": r"C:\JinraiData\backups\auto",
            "defaultBackupDirectory": r"C:\JinraiData\backups\auto",
            "mode": "all",
            "categories": [
                "serverSettings",
                "ftpUsersAndGroups",
                "vfsAndAcl",
                "tlsCertificates",
                "adminAccounts",
            ],
            "passphraseConfigured": True,
            "retentionDays": 30,
            "keepAtLeastOne": True,
            "driveName": "C:\\",
            "driveUsagePercent": 42.3,
            "driveAvailableBytes": 295_000_000_000,
            "driveTotalBytes": 512_000_000_000,
            "driveCapacityWarning": False,
            "lastRunAtUtc": iso(BASE_TIME - timedelta(hours=10)),
            "lastRunStatus": "Succeeded",
            "lastRunMessage": "自動バックアップを完了しました。",
        },
        "backup_files": {
            "page": 1,
            "pageSize": 20,
            "totalCount": 3,
            "totalPages": 1,
            "items": [
                {
                    "fileName": "jinraiftpd-auto-20261229-030000.jfbak",
                    "sizeBytes": 3_420_160,
                    "createdAtUtc": iso(BASE_TIME - timedelta(hours=10)),
                    "source": "Auto",
                },
                {
                    "fileName": "jinraiftpd-auto-20261228-030000.jfbak",
                    "sizeBytes": 3_398_400,
                    "createdAtUtc": iso(BASE_TIME - timedelta(days=1, hours=10)),
                    "source": "Auto",
                },
                {
                    "fileName": "jinraiftpd-manual-20261227-180000.jfbak",
                    "sizeBytes": 3_340_800,
                    "createdAtUtc": iso(BASE_TIME - timedelta(days=1, hours=19)),
                    "source": "Manual",
                },
            ],
        },
        "smb_credentials": [
            {
                "id": SMB_PROFILE_ID,
                "name": "B-SAMBA",
                "username": r"WORKGROUP\smb-service",
                "hasPassword": True,
                "memo": "社内ファイルサーバー共通アカウント",
                "referencedShareCount": 2,
                "createdAtUtc": iso(BASE_TIME - timedelta(days=10)),
                "updatedAtUtc": iso(BASE_TIME - timedelta(days=1)),
            }
        ],
        "smb_shares": [
            {
                "id": SMB_SHARE_DATA_ID,
                "displayName": "社内共有",
                "uncPath": r"\\fileserver.example.local\shared",
                "username": None,
                "hasPassword": False,
                "credentialProfileId": SMB_PROFILE_ID,
                "credentialProfileName": "B-SAMBA",
                "virtualDriveLetter": "E:",
                "enabled": True,
                "autoConnectOnStartup": True,
                "isConnected": True,
                "lastConnectedAt": iso(BASE_TIME - timedelta(minutes=5)),
                "lastError": None,
                "isPlatformSupported": True,
            },
            {
                "id": SMB_SHARE_CERT_ID,
                "displayName": "証明書配布共有",
                "uncPath": r"\\fileserver.example.local\certs",
                "username": None,
                "hasPassword": False,
                "credentialProfileId": SMB_PROFILE_ID,
                "credentialProfileName": "B-SAMBA",
                "virtualDriveLetter": "F:",
                "enabled": True,
                "autoConnectOnStartup": True,
                "isConnected": True,
                "lastConnectedAt": iso(BASE_TIME - timedelta(minutes=5)),
                "lastError": None,
                "isPlatformSupported": True,
            },
        ],
        "holiday_calendar": {
            "hasOfficialCsv": True,
            "officialCsvMinYear": 1955,
            "officialCsvMaxYear": 2027,
            "officialCsvCount": 1120,
            "officialCsvImportedAtUtc": iso(BASE_TIME - timedelta(days=3)),
            "customHolidays": [
                {"date": "2026-12-31", "name": "大晦日休業"},
                {"date": "2027-01-02", "name": "年始休業"},
            ],
            "excludedDates": [
                {"date": "2027-02-11", "note": "特別稼働日"},
            ],
        },
        "modules": [
            {
                "id": "jinrai.notifications.webhook",
                "name": "カスタム Webhook 通知",
                "version": app_version,
                "category": "Notifications",
                "state": "Enabled",
                "configuredEnabled": True,
                "defaultEnabled": False,
                "restartRequired": False,
                "description": "FTP イベントを HMAC-SHA256 署名付きのカスタム JSON Webhook へ送信します。",
                "settings": {"endpointUrl": "https://hooks.example.com/jinraiftpd", "secret": "********"},
            },
            {
                "id": "jinrai.security.clamav",
                "name": "ClamAV ウイルススキャン",
                "version": app_version,
                "category": "Security",
                "state": "Enabled",
                "configuredEnabled": True,
                "defaultEnabled": False,
                "restartRequired": False,
                "description": "アップロード確定前に clamd へストリーム検査を依頼し、マルウェア検知時は一時ファイルを破棄します。",
                "settings": {"host": "192.0.2.50", "port": 3310, "failureMode": "FailClose"},
            },
            {
                "id": "jinrai.storage.s3",
                "name": "S3 互換ストレージ",
                "version": app_version,
                "category": "Storage",
                "state": "Enabled",
                "configuredEnabled": True,
                "defaultEnabled": False,
                "restartRequired": False,
                "description": "Amazon S3 / MinIO などのオブジェクトストレージを VFS マウント先として利用します。",
                "settings": {"endpointUrl": "https://s3.example.com", "region": "ap-northeast-1"},
            },
            {
                "id": "jinrai.auth.ldap",
                "name": "LDAP 認証",
                "version": app_version,
                "category": "Auth",
                "state": "Disabled",
                "configuredEnabled": False,
                "defaultEnabled": False,
                "restartRequired": False,
                "description": "Active Directory / OpenLDAP による FTP ユーザー外部認証を提供します。",
                "settings": {},
            },
            {
                "id": "jinrai.observability.logforwarder",
                "name": "SIEM & ログ転送",
                "version": app_version,
                "category": "Observability",
                "state": "Enabled",
                "configuredEnabled": True,
                "defaultEnabled": False,
                "restartRequired": False,
                "description": "FTP・セキュリティ・監査イベントを Syslog / SIEM HTTP / Windows イベントログへ非同期転送します。",
                "settings": {"syslogEnabled": True, "syslogHost": "192.0.2.60", "syslogPort": 6514},
            },
            {
                "id": "jinrai.observability.metrics",
                "name": "監視メトリクス連携",
                "version": app_version,
                "category": "Observability",
                "state": "Disabled",
                "configuredEnabled": False,
                "defaultEnabled": False,
                "restartRequired": False,
                "description": "Prometheus /metrics エンドポイント公開および Zabbix Trapper 定期送信を行います。",
                "settings": {},
            },
        ],
        "share_links": [
            {
                "id": "sl-1",
                "status": "active",
                "shareType": "download",
                "tokenPrefix": "AbC123dEf",
                "displayName": "2026年Q4レポート一式",
                "ownerUsername": "alice",
                "virtualPath": "/reports/q4-summary.pdf",
                "virtualPaths": [
                    "/reports/q4-summary.pdf",
                    "/reports/q4-metrics.xlsx",
                    "/reports/release-notes.txt",
                ],
                "bundleAsZip": True,
                "hasPassword": True,
                "usedCount": 2,
                "maxUses": 10,
                "isRevoked": False,
                "expiresAtUtc": iso(BASE_TIME + timedelta(days=5)),
            },
            {
                "id": "sl-2",
                "status": "active",
                "shareType": "upload",
                "tokenPrefix": "XyZ789qRs",
                "displayName": "パートナー資料提出フォルダ",
                "ownerUsername": "bob",
                "virtualPath": "/shared/incoming",
                "hasPassword": False,
                "usedCount": 5,
                "maxUses": 20,
                "isRevoked": False,
                "expiresAtUtc": iso(BASE_TIME + timedelta(days=10)),
            },
            {
                "id": "sl-3",
                "status": "expired",
                "shareType": "download",
                "tokenPrefix": "LmN456pQr",
                "displayName": "旧リリース配布ファイル",
                "ownerUsername": "alice",
                "virtualPath": "/shared/archive-202611.zip",
                "hasPassword": True,
                "usedCount": 4,
                "maxUses": 10,
                "isRevoked": False,
                "expiresAtUtc": iso(BASE_TIME - timedelta(days=2)),
            },
        ],
        "cluster_status": {
            "clusterRole": "primary",
            "clusterNodeId": "node-primary-01-example",
            "clusterNodeName": "ftp-primary-01",
            "clusterSyncIntervalSeconds": 300,
            "clusterPushNotificationsEnabled": True,
            "clusterSyncScope": {
                "syncServerSettings": True,
                "syncUsersAndGroups": True,
                "syncVfsAndAcl": True,
                "syncTlsCertificates": True,
                "syncIpBlocks": True,
                "syncShareLinks": True,
            },
            "syncRevision": 42,
            "lastSnapshotHash": "a1b2c3d4e5f60718293a4b5c6d7e8f90",
            "lastSyncedAtUtc": iso(BASE_TIME - timedelta(minutes=1)),
            "totalPeerCount": 1,
            "enabledPeerCount": 1,
            "healthyPeerCount": 1,
            "errorPeerCount": 0,
            "localPathMappings": [],
            "autoCreateMissingVfsSubdirectories": False,
            "missingLocalVfsPaths": [],
            "missingLocalVfsPathCount": 0,
            "managementCertSha256": "01:23:45:67:89:AB:CD:EF:01:23:45:67:89:AB:CD:EF:01:23:45:67:89:AB:CD:EF:01:23:45:67:89:AB:CD:EF",
            "managementCertSubject": "CN=ftp.example.com",
            "managementCertNotAfterUtc": iso(BASE_TIME + timedelta(days=74)),
            "managementCertIsSelfSigned": False,
        },
        "cluster_peers": [
            {
                "id": "peer-1",
                "peerNodeId": "node-replica-01-example",
                "name": "ftp-replica-01",
                "role": "replica",
                "endpointBaseUrl": "https://192.0.2.20:8443",
                "pinnedCertSha256": "FE:DC:BA:98:76:54:32:10:FE:DC:BA:98:76:54:32:10:FE:DC:BA:98:76:54:32:10:FE:DC:BA:98:76:54:32:10",
                "secretPrefix": "k9Xa...",
                "isEnabled": True,
                "lastSyncRevision": 42,
                "lastSnapshotHash": "a1b2c3d4e5f60718293a4b5c6d7e8f90",
                "lastSyncedAtUtc": iso(BASE_TIME - timedelta(minutes=1)),
                "lastHeartbeatAtUtc": iso(BASE_TIME - timedelta(seconds=35)),
                "lastStatus": "healthy",
                "lastErrorMessage": None,
                "createdAtUtc": iso(BASE_TIME - timedelta(days=14)),
                "updatedAtUtc": iso(BASE_TIME - timedelta(minutes=1)),
            }
        ],
        "system_telemetry": {
            "timestampUtc": iso(BASE_TIME),
            "pollIntervalSeconds": 3,
            "processorCount": 8,
            "host": {
                "cpuUsagePercent": 18.4,
                "memoryUsedBytes": 11_811_160_064,
                "memoryTotalBytes": 34_359_738_368,
                "memoryUsagePercent": 34.4,
            },
            "process": {
                "combined": {
                    "cpuUsagePercent": 2.6,
                    "memoryBytes": 188_743_680,
                    "memoryUsagePercentOfHost": 0.5,
                },
                "host": {
                    "pid": 4120,
                    "cpuUsagePercent": 1.5,
                    "memoryBytes": 138_412_032,
                },
                "engine": {
                    "connected": True,
                    "pid": 4188,
                    "cpuUsagePercent": 1.1,
                    "memoryBytes": 50_331_648,
                },
            },
        },
        "storage_telemetry": {
            "sampledAtUtc": iso(BASE_TIME),
            "fromCache": False,
            "cacheSeconds": 60,
            "smbTimeoutSeconds": 3,
            "physicalDrives": [
                {
                    "driveKey": "C:\\",
                    "label": "C:\\",
                    "driveType": "Fixed",
                    "fileSystem": "NTFS",
                    "reachable": True,
                    "totalBytes": 512_000_000_000,
                    "usedBytes": 216_576_000_000,
                    "freeBytes": 295_424_000_000,
                    "usagePercent": 42.3,
                    "status": "NORMAL",
                },
                {
                    "driveKey": "D:\\",
                    "label": "D:\\",
                    "driveType": "Fixed",
                    "fileSystem": "NTFS",
                    "reachable": True,
                    "totalBytes": 1_000_000_000_000,
                    "usedBytes": 618_000_000_000,
                    "freeBytes": 382_000_000_000,
                    "usagePercent": 61.8,
                    "status": "NORMAL",
                },
            ],
            "vfsMounts": [
                {
                    "virtualPath": "/",
                    "storageKind": "Local",
                    "providerType": "Local",
                    "targetDisplay": r"D:\ftproot",
                    "reachable": True,
                    "totalBytes": 1_000_000_000_000,
                    "freeBytes": 382_000_000_000,
                    "usagePercent": 61.8,
                    "status": "NORMAL",
                    "errorCode": None,
                    "errorMessage": None,
                },
                {
                    "virtualPath": "/shared",
                    "storageKind": "SMB",
                    "providerType": "Local",
                    "targetDisplay": r"E:\shared (\\fileserver.example.local\shared)",
                    "reachable": True,
                    "totalBytes": 2_000_000_000_000,
                    "freeBytes": 436_000_000_000,
                    "usagePercent": 78.2,
                    "status": "HIGH",
                    "errorCode": None,
                    "errorMessage": None,
                },
                {
                    "virtualPath": "/archive-s3",
                    "storageKind": "S3",
                    "providerType": "S3",
                    "targetDisplay": "s3://example-archive-bucket/jinrai/",
                    "reachable": True,
                    "totalBytes": None,
                    "freeBytes": None,
                    "usagePercent": None,
                    "status": "NORMAL",
                    "errorCode": None,
                    "errorMessage": None,
                },
            ],
        },
        "dashboard_layout": {"schemaVersion": 1, "widgets": []},
        "stats_today": {
            "dateDisplay": "2027-01-02",
            "displayTimeZone": "Asia/Tokyo",
            "downloadBytes": 5_912_480_256,
            "uploadBytes": 2_480_120_832,
            "transferCount": 142,
            "transferErrorCount": 1,
            "loginSuccessCount": 58,
            "loginFailureCount": 3,
            "ipBlockCount": 1,
            "warnErrorLogCount": 2,
        },
        "stats_transfers": {
            "displayTimeZone": "Asia/Tokyo",
            "generatedAtDisplay": "2027-01-02 13:00:00",
            "availableGroups": ["ftp-admins", "ftp-users"],
            "summary": {
                "totalDownloadBytes": 8_211_806_720,
                "totalUploadBytes": 3_446_743_552,
                "totalTransferCount": 286,
                "totalErrorCount": 2,
                "uniqueUsers": 3,
            },
            "items": [
                {
                    "period": "2027-01-02",
                    "username": "alice",
                    "groupName": "ftp-admins",
                    "protocol": "FTPS",
                    "downloadBytes": 4_120_480_000,
                    "uploadBytes": 1_840_120_000,
                    "transferCount": 112,
                    "errorCount": 0,
                },
                {
                    "period": "2027-01-02",
                    "username": "bob",
                    "groupName": "ftp-users",
                    "protocol": "SFTP",
                    "downloadBytes": 2_980_210_000,
                    "uploadBytes": 1_120_640_000,
                    "transferCount": 98,
                    "errorCount": 1,
                },
                {
                    "period": "2027-01-01",
                    "username": "alice",
                    "groupName": "ftp-admins",
                    "protocol": "FTPS",
                    "downloadBytes": 754_600_880,
                    "uploadBytes": 361_465_152,
                    "transferCount": 48,
                    "errorCount": 0,
                },
                {
                    "period": "2027-01-01",
                    "username": "carol",
                    "groupName": "ftp-users",
                    "protocol": "FTPS",
                    "downloadBytes": 356_515_840,
                    "uploadBytes": 124_518_400,
                    "transferCount": 28,
                    "errorCount": 1,
                },
            ],
        },
        "stats_logs": {
            "displayTimeZone": "Asia/Tokyo",
            "generatedAtDisplay": "2027-01-02 13:00:00",
            "accessSummary": {
                "loginSuccessCount": 58,
                "loginFailureCount": 3,
                "ipBlockCount": 1,
                "aclDeniedCount": 2,
            },
            "accessItems": [
                {
                    "period": "2027-01-02",
                    "eventType": "LOGIN_SUCCESS",
                    "target": "192.0.2.10",
                    "component": "FTPS",
                    "eventCount": 42,
                    "errorCount": 0,
                },
                {
                    "period": "2027-01-02",
                    "eventType": "LOGIN_FAILURE",
                    "target": "198.51.100.42",
                    "component": "FTPS",
                    "eventCount": 3,
                    "errorCount": 3,
                },
            ],
            "systemSummary": {
                "infoCount": 124,
                "noticeCount": 18,
                "warnCount": 4,
                "errorCount": 1,
                "fatalCount": 0,
                "totalEvents": 147,
            },
            "systemItems": [
                {
                    "period": "2027-01-02",
                    "level": "INFO",
                    "component": "HOST",
                    "eventCount": 124,
                    "errorCount": 0,
                },
                {
                    "period": "2027-01-02",
                    "level": "WARN",
                    "component": "ENGINE",
                    "eventCount": 4,
                    "errorCount": 4,
                },
            ],
        },
        "cluster_logs": {
            "page": 1,
            "pageSize": 20,
            "totalCount": 24,
            "totalPages": 2,
            "hasPreviousPage": False,
            "hasNextPage": True,
            "items": [
                {
                    "id": "clog-1",
                    "peerId": "peer-1",
                    "peerNodeId": "node-replica-01-example",
                    "peerName": "ftp-replica-01",
                    "direction": "heartbeat",
                    "trigger": "scheduled",
                    "revision": 42,
                    "snapshotHash": "a1b2c3d4e5f60718293a4b5c6d7e8f90",
                    "payloadBytes": 512,
                    "succeeded": True,
                    "message": "疎通確認成功 (12 ms)",
                    "startedAtUtc": iso(BASE_TIME - timedelta(seconds=36)),
                    "completedAtUtc": iso(BASE_TIME - timedelta(seconds=35)),
                },
                {
                    "id": "clog-2",
                    "peerId": "peer-1",
                    "peerNodeId": "node-replica-01-example",
                    "peerName": "ftp-replica-01",
                    "direction": "push_notify",
                    "trigger": "push",
                    "revision": 42,
                    "snapshotHash": "a1b2c3d4e5f60718293a4b5c6d7e8f90",
                    "payloadBytes": 1024,
                    "succeeded": True,
                    "message": "暗号化 Push 通知を送信しました。",
                    "startedAtUtc": iso(BASE_TIME - timedelta(minutes=20)),
                    "completedAtUtc": iso(BASE_TIME - timedelta(minutes=19)),
                },
                {
                    "id": "clog-3",
                    "peerId": "peer-1",
                    "peerNodeId": "node-replica-01-example",
                    "peerName": "ftp-replica-01",
                    "direction": "serve_snapshot",
                    "trigger": "push",
                    "revision": 42,
                    "snapshotHash": "a1b2c3d4e5f60718293a4b5c6d7e8f90",
                    "payloadBytes": 18_432,
                    "succeeded": True,
                    "message": "暗号化スナップショットを配信しました。",
                    "startedAtUtc": iso(BASE_TIME - timedelta(minutes=19)),
                    "completedAtUtc": iso(BASE_TIME - timedelta(minutes=19)),
                },
                {
                    "id": "clog-4",
                    "peerId": "peer-1",
                    "peerNodeId": "node-replica-01-example",
                    "peerName": "ftp-replica-01",
                    "direction": "push_notify",
                    "trigger": "scheduled",
                    "revision": 41,
                    "snapshotHash": "09f8e7d6c5b4a39281706f5e4d3c2b1a",
                    "payloadBytes": 1024,
                    "succeeded": False,
                    "message": "一時的なタイムアウトにより再試行待ちです。",
                    "startedAtUtc": iso(BASE_TIME - timedelta(hours=1)),
                    "completedAtUtc": iso(BASE_TIME - timedelta(hours=1) + timedelta(seconds=5)),
                },
            ],
        },
        "share_public_download": {
            "shareType": "download",
            "displayName": "2026年Q4レポート一式",
            "requiresPassword": False,
            "isVerified": True,
            "bundleAsZip": True,
            "fileCount": 3,
            "totalSizeBytes": 15_420_000,
            "fileSizeBytes": 15_420_000,
            "expiresAtUtc": iso(BASE_TIME + timedelta(days=5)),
            "remainingUses": 8,
            "files": [
                {"index": 0, "fileName": "q4-summary.pdf", "sizeBytes": 6_420_000},
                {"index": 1, "fileName": "q4-metrics.xlsx", "sizeBytes": 5_800_000},
                {"index": 2, "fileName": "release-notes.txt", "sizeBytes": 3_200_000},
            ],
        },
        "share_public_upload": {
            "shareType": "upload",
            "displayName": "パートナー資料提出フォルダ",
            "requiresPassword": False,
            "isVerified": True,
            "maxUploadSizeBytes": 104_857_600,
            "expiresAtUtc": iso(BASE_TIME + timedelta(days=10)),
            "remainingUses": 15,
        },
    }


def fulfill_json(route: Route, payload: Any, status: int = 200) -> None:
    """Reply to an intercepted Playwright route with UTF-8 JSON."""
    route.fulfill(
        status=status,
        content_type="application/json; charset=utf-8",
        body=json.dumps(payload, ensure_ascii=False),
    )


def create_api_router(mock: dict[str, Any], auth_state: dict[str, bool]):
    """Build a route handler mapping JinraiFTPD API endpoints to mock payloads."""

    def handle(route: Route) -> None:
        parsed = urllib.parse.urlsplit(route.request.url)
        path = parsed.path
        method = route.request.method.upper()

        exact_map: dict[str, Any] = {
            "/api/v1/system/health": mock["health"],
            "/api/v1/system/bootstrap-status": mock["bootstrap_status"],
            "/api/v1/system/status": mock["system_status"],
            "/api/v1/system/maintenance": mock["maintenance"],
            "/api/v1/system/info": mock["system_info"],
            "/api/v1/system/update-status": mock["update_status"],
            "/api/v1/system/telemetry": mock["system_telemetry"],
            "/api/v1/system/telemetry/storage": mock["storage_telemetry"],
            "/api/v1/dashboard/snapshot": mock["dashboard_snapshot"],
            "/api/v1/dashboard/layout": mock["dashboard_layout"],
            "/api/v1/dashboard/traffic-history": mock["traffic_history"],
            "/api/v1/stats/today": mock["stats_today"],
            "/api/v1/stats/transfers": mock["stats_transfers"],
            "/api/v1/stats/logs": mock["stats_logs"],
            "/api/v1/users": mock["users"],
            "/api/v1/groups": mock["groups"],
            "/api/v1/mounts": mock["mounts"],
            "/api/v1/acls": mock["acls"],
            "/api/v1/storage/providers": mock["storage_providers"],
            "/api/v1/storage/smb-credentials": mock["smb_credentials"],
            "/api/v1/storage/smb-shares": mock["smb_shares"],
            "/api/v1/settings/holiday-calendar": mock["holiday_calendar"],
            "/api/v1/quotas": mock["quotas"],
            "/api/v1/retention/settings": mock["retention_settings"],
            "/api/v1/retention/policies": mock["retention_policies"],
            "/api/v1/retention/history": mock["retention_history"],
            "/api/v1/settings": mock["settings"],
            "/api/v1/network/local-addresses": mock["local_addresses"],
            "/api/v1/sftp/host-keys": mock["sftp_host_keys"],
            "/api/v1/security/ip-blocks": mock["ip_blocks"],
            "/api/v1/certificates/overview": mock["certificates_overview"],
            "/api/v1/certificates/acme/wizard-draft": {},
            "/api/v1/certificates/acme/verification-progress": {"status": "Succeeded", "logs": []},
            "/api/v1/admin-users": mock["admin_users"],
            "/api/v1/auth/passkeys": mock["passkeys"],
            "/api/v1/auth/sessions": mock["active_sessions"],
            "/api/v1/audit-logs": mock["audit_logs"],
            "/api/v1/logs/files": mock["log_files"],
            "/api/v1/backup/auto/settings": mock["backup_auto_settings"],
            "/api/v1/backup/files": mock["backup_files"],
            "/api/v1/modules": mock["modules"],
            "/api/v1/share-links": mock["share_links"],
            "/api/v1/cluster/status": mock["cluster_status"],
            "/api/v1/cluster/peers": mock["cluster_peers"],
            "/api/v1/cluster/logs": mock["cluster_logs"],
            "/api/v1/ftp-users/expiring": [],
            f"/api/public/shares/{SHARE_DOWNLOAD_TOKEN}/info": mock["share_public_download"],
            f"/api/public/shares/{SHARE_UPLOAD_TOKEN}/info": mock["share_public_upload"],
        }

        if path == "/api/v1/auth/session":
            if auth_state["authenticated"]:
                fulfill_json(route, {"authenticated": True, "username": "superadmin", "role": "SuperAdmin"})
            else:
                fulfill_json(route, {"authenticated": False})
            return

        if path == "/api/v1/settings/holiday-calendar/preview":
            qs = urllib.parse.parse_qs(parsed.query)
            year = int((qs.get("year") or ["2026"])[0])
            items = [
                {"date": f"{year}-01-01", "name": "元日", "source": "OfficialCsv"},
                {"date": f"{year}-01-02", "name": "年始休業", "source": "Custom"},
                {"date": f"{year}-02-11", "name": "建国記念の日", "source": "Excluded" if year == 2027 else "OfficialCsv"},
                {"date": f"{year}-02-23", "name": "天皇誕生日", "source": "OfficialCsv"},
                {"date": f"{year}-04-29", "name": "昭和の日", "source": "AutoCalculated"},
                {"date": f"{year}-05-03", "name": "憲法記念日", "source": "AutoCalculated"},
                {"date": f"{year}-05-04", "name": "みどりの日", "source": "AutoCalculated"},
                {"date": f"{year}-05-05", "name": "こどもの日", "source": "AutoCalculated"},
                {"date": f"{year}-12-31", "name": "大晦日休業", "source": "Custom"},
            ]
            fulfill_json(route, {"year": year, "items": items})
            return

        if path == "/api/v1/system/filesystem/browse":
            qs = urllib.parse.parse_qs(parsed.query)
            req_path = (qs.get("path") or [""])[0]
            if not req_path:
                fulfill_json(
                    route,
                    {
                        "currentPath": None,
                        "parentPath": None,
                        "entries": [
                            {"name": "C:\\", "fullPath": "C:\\", "kind": "Drive", "label": "C:\\ (System)"},
                            {"name": "D:\\", "fullPath": "D:\\", "kind": "Drive", "label": "D:\\ (Data)"},
                            {
                                "name": "E:\\",
                                "fullPath": "E:\\",
                                "kind": "NetworkShare",
                                "label": r"E:\ (\\fileserver.example.local\shared) - 社内共有 [接続済み]",
                            },
                        ],
                    },
                )
            else:
                fulfill_json(
                    route,
                    {
                        "currentPath": req_path,
                        "parentPath": None if req_path.endswith(":\\") else "E:\\",
                        "entries": [
                            {"name": "shared", "fullPath": r"E:\shared", "kind": "Directory", "label": "shared"},
                        ],
                    },
                )
            return

        if path == "/api/v1/certificates/browse-files":
            qs = urllib.parse.parse_qs(parsed.query)
            req_path = (qs.get("path") or [""])[0]
            kind = ((qs.get("kind") or ["cert"])[0]).lower()
            allowed = [".key", ".pem"] if kind == "key" else [".pem", ".crt", ".cer"]
            if not req_path:
                fulfill_json(
                    route,
                    {
                        "currentPath": None,
                        "parentPath": None,
                        "filterKind": kind,
                        "allowedExtensions": allowed,
                        "entries": [
                            {"name": "C:\\", "fullPath": "C:\\", "kind": "Drive", "label": "C:\\ (System)", "sizeBytes": None, "lastWriteTimeUtc": None},
                            {
                                "name": "F:\\",
                                "fullPath": "F:\\",
                                "kind": "NetworkShare",
                                "label": r"F:\ (\\fileserver.example.local\certs) - 証明書配布共有 [接続済み]",
                                "sizeBytes": None,
                                "lastWriteTimeUtc": None,
                            },
                        ],
                    },
                )
            elif req_path.rstrip("\\").upper() == "F:":
                fulfill_json(
                    route,
                    {
                        "currentPath": "F:\\",
                        "parentPath": None,
                        "filterKind": kind,
                        "allowedExtensions": allowed,
                        "entries": [
                            {"name": "live", "fullPath": r"F:\live", "kind": "Directory", "label": "live", "sizeBytes": None, "lastWriteTimeUtc": None},
                            {"name": "archive", "fullPath": r"F:\archive", "kind": "Directory", "label": "archive", "sizeBytes": None, "lastWriteTimeUtc": None},
                        ],
                    },
                )
            else:
                files = (
                    [
                        {"name": "privkey.pem", "fullPath": r"F:\live\privkey.pem", "kind": "File", "label": "privkey.pem", "sizeBytes": 1704, "lastWriteTimeUtc": iso(BASE_TIME - timedelta(hours=3))},
                        {"name": "server.key", "fullPath": r"F:\live\server.key", "kind": "File", "label": "server.key", "sizeBytes": 1679, "lastWriteTimeUtc": iso(BASE_TIME - timedelta(days=5))},
                    ]
                    if kind == "key"
                    else [
                        {"name": "fullchain.pem", "fullPath": r"F:\live\fullchain.pem", "kind": "File", "label": "fullchain.pem", "sizeBytes": 3912, "lastWriteTimeUtc": iso(BASE_TIME - timedelta(hours=3))},
                        {"name": "cert.crt", "fullPath": r"F:\live\cert.crt", "kind": "File", "label": "cert.crt", "sizeBytes": 1940, "lastWriteTimeUtc": iso(BASE_TIME - timedelta(days=5))},
                    ]
                )
                fulfill_json(
                    route,
                    {
                        "currentPath": req_path,
                        "parentPath": "F:\\",
                        "filterKind": kind,
                        "allowedExtensions": allowed,
                        "entries": files,
                    },
                )
            return

        if path == "/api/v1/audit-logs/verify-integrity" and method == "POST":
            fulfill_json(route, mock["audit_verify"])
            return

        if path in exact_map:
            fulfill_json(route, exact_map[path])
            return

        fulfill_json(route, {"ok": True})

    return handle


def wait_settled(page: Page, ms: int = 350) -> None:
    """Wait for web fonts, animation frames, and a short settle delay."""
    page.evaluate("() => document.fonts ? document.fonts.ready : Promise.resolve()")
    page.wait_for_timeout(ms)


def optimize_png(path: pathlib.Path) -> None:
    """Losslessly re-save PNG with Pillow compression when available."""
    if not HAS_PILLOW:
        return
    with Image.open(path) as img:
        img.save(path, format="PNG", optimize=True, compress_level=9)


def save_shot(page: Page, out_dir: pathlib.Path, file_name: str, full_page: bool = False) -> None:
    """Capture a viewport screenshot and apply optional lossless PNG optimization."""
    target = out_dir / file_name
    wait_settled(page)
    page.screenshot(path=str(target), full_page=full_page)
    optimize_png(target)
    size_kb = target.stat().st_size / 1024.0
    print(f"Captured {file_name} ({size_kb:.1f} KB)")


def launch_browser(playwright: Any, preferred_channel: str | None):
    """Launch headless Chromium using Edge, Chrome, or Playwright bundled Chromium."""
    candidates: list[str | None] = []
    if preferred_channel:
        candidates.append(None if preferred_channel == "chromium" else preferred_channel)
    else:
        candidates = ["msedge", "chrome", None]

    last_err: Exception | None = None
    for ch in candidates:
        try:
            if ch:
                return playwright.chromium.launch(headless=True, channel=ch), ch
            return playwright.chromium.launch(headless=True), "chromium"
        except Exception as exc:  # noqa: BLE001
            last_err = exc
    raise RuntimeError(f"Failed to launch headless browser: {last_err}")


def click_sidebar(page: Page, scr_id: str) -> None:
    """Click the sidebar navigation button for the given screen ID."""
    page.locator(f'#sidebar button[data-scr="{scr_id}"]').first.click()
    page.locator(f"#{scr_id}").wait_for(state="visible", timeout=10000)


def capture_all(wwwroot: pathlib.Path, out_dir: pathlib.Path, channel: str | None) -> None:
    """Serve wwwroot, mock APIs, and capture all 21 manual screenshots."""
    out_dir.mkdir(parents=True, exist_ok=True)
    app_version = read_app_version()
    mock = build_mock_data(app_version)
    auth_state = {"authenticated": False}

    handler = make_wwwroot_handler(wwwroot)
    server = ReusableThreadingTCPServer(("127.0.0.1", 0), handler)
    port = server.server_address[1]
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()
    base_url = f"http://localhost:{port}"

    try:
        with sync_playwright() as p:
            browser, used_channel = launch_browser(p, channel)
            print(f"Browser launched: {used_channel}")
            context = browser.new_context(
                viewport={"width": 1440, "height": 900},
                locale="ja-JP",
                timezone_id="Asia/Tokyo",
                device_scale_factor=1,
                color_scheme="dark",
            )
            context.route("**/api/**", create_api_router(mock, auth_state))
            page = context.new_page()
            console_errors: list[str] = []
            page.on("pageerror", lambda err: console_errors.append(str(err)))

            # 0. Bootstrap Wizard (SCR-002)
            mock["bootstrap_status"]["isInitialized"] = False
            mock["health"]["isInitialized"] = False
            auth_state["authenticated"] = False
            page.goto(f"{base_url}/", wait_until="networkidle")
            page.wait_for_function("() => !document.body.classList.contains('auth-initializing')")
            page.locator("#SCR-002").wait_for(state="visible")
            save_shot(page, out_dir, "bootstrap-wizard.png")

            # 1. Login screen (Passkey visible)
            mock["bootstrap_status"]["isInitialized"] = True
            mock["health"]["isInitialized"] = True
            auth_state["authenticated"] = False
            page.goto(f"{base_url}/", wait_until="networkidle")
            page.wait_for_function("() => !document.body.classList.contains('auth-initializing')")
            page.locator("#SCR-003").wait_for(state="visible")
            page.locator("#passkey-login-section").wait_for(state="visible")
            save_shot(page, out_dir, "login.png")

            # Authenticated session
            auth_state["authenticated"] = True
            page.goto(f"{base_url}/", wait_until="networkidle")
            page.wait_for_function("() => !document.body.classList.contains('auth-initializing')")

            # 2. Dashboard (SCR-010)
            page.locator("#SCR-010").wait_for(state="visible")
            page.locator("#dash-tree .dash-pqc-badge").first.wait_for(state="visible")
            page.wait_for_function("() => document.querySelectorAll('#dash-live-log > div').length >= 5")
            page.wait_for_function("() => document.getElementById('traffic-out-rate')?.textContent !== '0.00 KB/s'")
            page.wait_for_function("() => document.getElementById('tel-host-cpu-val')?.textContent !== '0.0%'")
            page.wait_for_function("() => document.querySelectorAll('#storage-physical-tbody tr').length >= 1")
            page.evaluate("() => { const m = document.querySelector('main'); if (m) m.scrollTop = 0; }")
            save_shot(page, out_dir, "dashboard.png")

            # 2b. Dashboard Telemetry (Storage Capacity) & Dynamic Layout Edit UI
            page.locator("#btn-dash-edit-layout").click()
            page.locator("#dash-layout-toolbar").wait_for(state="visible")
            page.evaluate("() => { const el = document.querySelector('.dash-widget[data-widget-id=\"storage-capacity\"]'); if (el) el.scrollIntoView({block: 'center'}); }")
            save_shot(page, out_dir, "dashboard-telemetry.png")
            page.locator("#btn-dash-layout-cancel").click()
            page.evaluate("() => { const m = document.querySelector('main'); if (m) m.scrollTop = 0; }")

            # 3. FTP Users (SCR-020)
            click_sidebar(page, "SCR-020")
            page.locator("#users-tbody tr").first.wait_for(state="visible")
            save_shot(page, out_dir, "users.png")

            # 4. VFS & Mounts (SCR-030)
            click_sidebar(page, "SCR-030")
            page.locator("#vfs-mount-list div").first.wait_for(state="visible")
            page.locator("#acls-tbody tr").first.wait_for(state="visible")
            save_shot(page, out_dir, "vfs-mounts.png")

            # 5. Storage & Retention (SCR-032)
            click_sidebar(page, "SCR-032")
            page.locator("#ret-policies-tbody tr").first.wait_for(state="visible")
            page.locator("#smb-credentials-tbody tr").first.wait_for(state="visible")
            page.locator("#smb-shares-tbody tr").first.wait_for(state="visible")
            page.evaluate("() => { const m = document.querySelector('main'); if (m) m.scrollTop = 0; }")
            save_shot(page, out_dir, "storage.png")

            # 5b. Storage SMB Credential Profiles & Network Shares (SCR-032)
            page.evaluate("() => { const el = document.getElementById('smb-credentials-card'); if (el) el.scrollIntoView({block: 'start'}); }")
            save_shot(page, out_dir, "storage-smb.png")

            # 6. Server Settings (SCR-040) - Section 1 with submenu expanded through 12. 祝日カレンダー設定
            click_sidebar(page, "SCR-040")
            page.locator("#s-prefer-pqc-kex").wait_for(state="visible")
            page.evaluate("() => { if (typeof setSettingsSubmenuExpanded === 'function') setSettingsSubmenuExpanded(true); const m = document.querySelector('main'); if (m) m.scrollTop = 0; }")
            page.locator("#nav-scr040-sec-12").wait_for(state="visible")
            page.evaluate("() => { const sb = document.getElementById('sidebar'); if (sb) sb.scrollTop = 0; }")
            save_shot(page, out_dir, "server-settings.png")

            # 6b. Server Settings - Section 7 Display Time Zone (SCR-040)
            page.evaluate("() => { const el = document.getElementById('scr040-sec-7'); if (el) el.scrollIntoView({block: 'start'}); }")
            save_shot(page, out_dir, "server-settings-timezone.png")

            # 6c. Server Settings - Section 12 Holiday Calendar (SCR-040)
            page.locator("#nav-scr040-sec-12").click()
            page.locator("#hc-preview-tbody tr").first.wait_for(state="visible")
            page.evaluate("() => { const el = document.getElementById('scr040-sec-12'); if (el) el.scrollIntoView({block: 'start'}); }")
            save_shot(page, out_dir, "server-settings-holidays.png")

            # 6d. Server Settings - Database Policy Read-Only Guide (SCR-040 bottom)
            page.evaluate("() => { const el = document.getElementById('scr040-db-policy-note'); if (el) el.scrollIntoView({block: 'end'}); }")
            save_shot(page, out_dir, "server-settings-db-policy.png")

            # 7. TLS Certificates (SCR-041)
            click_sidebar(page, "SCR-041")
            page.locator("#cert-tbody tr").first.wait_for(state="visible")
            page.wait_for_function("() => !(document.getElementById('cert-card-ftps')?.textContent || '').includes('読み込み中')")
            save_shot(page, out_dir, "certificates.png")

            # 7b. TLS Certificates - Manual Import Default Usage (Both)
            page.locator("#cert-tab-btn-manual").click()
            page.locator("#c-usage").wait_for(state="visible")
            page.evaluate("() => { const el = document.getElementById('c-usage'); if (el) el.scrollIntoView({block: 'center'}); }")
            save_shot(page, out_dir, "certificates-usage.png")

            # 7c. TLS Certificates - File Browser Modal (SCR-041 Manual import tab)
            page.locator("#c-auto-reload-enabled").check()
            page.locator("#btn-browse-manual-cert-path").wait_for(state="visible")
            page.locator("#btn-browse-manual-cert-path").click()
            page.locator("#cert-file-browser-modal").wait_for(state="visible")
            page.locator("#cfb-list .cfb-row").nth(1).locator("button").click()
            page.wait_for_function("() => (document.getElementById('cfb-current-path')?.textContent || '').includes('F:\\\\')")
            page.locator("#cfb-list .cfb-row").first.locator("button").click()
            page.wait_for_function("() => (document.getElementById('cfb-current-path')?.textContent || '').includes('live')")
            save_shot(page, out_dir, "certificates-file-browser.png")
            page.locator("#btn-cfb-close").click()

            # 8. Admins & Credentials (SCR-042)
            click_sidebar(page, "SCR-042")
            page.locator("#admins-tbody tr").first.wait_for(state="visible")
            page.locator("#passkeys-body tr").first.wait_for(state="visible")
            page.locator("#active-sessions-tbody tr").first.wait_for(state="visible")
            save_shot(page, out_dir, "admins.png")

            # 9. Audit Logs & Verification (SCR-043 tab 1)
            click_sidebar(page, "SCR-043")
            page.locator("#audit-tbody tr").first.wait_for(state="visible")
            page.get_by_role("button", name="ハッシュチェーン整合性検証を実行").click()
            page.wait_for_function("() => (document.getElementById('audit-verify-status')?.textContent || '').includes('正常')")
            page.locator("#audit-tbody tr").first.click()
            page.locator("#audit-detail-panel").wait_for(state="visible")
            page.evaluate("() => { const p = document.getElementById('audit-detail-panel'); if (p) p.scrollIntoView({block: 'end'}); }")
            save_shot(page, out_dir, "logs-audit.png")

            # 10. System / Access Log Files (SCR-043 tab 2)
            page.locator("#scr043-tab-btn-files").click()
            page.locator("#log-files-tbody tr").first.wait_for(state="visible")
            page.evaluate("() => { const m = document.querySelector('main'); if (m) m.scrollTop = 0; }")
            save_shot(page, out_dir, "logs-files.png")

            # 11. Backup & Restore - Auto Backup tab (SCR-044)
            click_sidebar(page, "SCR-044")
            page.locator("#backup-tab-btn-auto").click()
            page.wait_for_function("() => (document.getElementById('bk-auto-dir')?.value || '').length > 0")
            page.evaluate("() => { const m = document.querySelector('main'); if (m) m.scrollTop = 0; }")
            save_shot(page, out_dir, "backup-restore.png")

            # 12. Modules (SCR-045)
            click_sidebar(page, "SCR-045")
            page.locator("#modules-list-container .module-card").first.wait_for(state="visible")
            save_shot(page, out_dir, "modules.png")

            # 13. Share Links (SCR-046)
            click_sidebar(page, "SCR-046")
            page.locator("#share-links-tbody tr").first.wait_for(state="visible")
            save_shot(page, out_dir, "share-links.png")

            # 14. Cluster / Sync (SCR-047)
            click_sidebar(page, "SCR-047")
            page.wait_for_function("() => (document.getElementById('cluster-self-node-id')?.textContent || '').includes('node-primary-01')")
            page.locator("#cluster-logs-tbody tr").first.wait_for(state="visible")
            page.evaluate("() => { const m = document.querySelector('main'); if (m) m.scrollTop = 0; }")
            save_shot(page, out_dir, "cluster.png")

            # 14b. Cluster / Sync Logs (Result Filter, Pagination & Japanese Pill Badges)
            page.evaluate("() => { const el = document.querySelector('.cluster-logs-toolbar'); if (el) el.scrollIntoView({block: 'start'}); }")
            save_shot(page, out_dir, "cluster-logs.png")

            # 14c. Statistics (SCR-048)
            click_sidebar(page, "SCR-048")
            page.locator("#stats-transfers-tbody tr").first.wait_for(state="visible")
            page.evaluate("() => { const m = document.querySelector('main'); if (m) m.scrollTop = 0; }")
            save_shot(page, out_dir, "stats.png")

            # 15. Help & Updates (SCR-050)
            click_sidebar(page, "SCR-050")
            page.wait_for_function(f"() => (document.getElementById('sysinfo-host-ver')?.textContent || '').trim() === '{app_version}'")
            page.wait_for_function("() => (document.getElementById('update-status-badge')?.textContent || '').trim() === '最新です'")
            save_shot(page, out_dir, "help-updates.png")

            # 16. Public share - Download
            page.goto(f"{base_url}/share/{SHARE_DOWNLOAD_TOKEN}", wait_until="networkidle")
            page.locator("#share-download-panel").wait_for(state="visible")
            save_shot(page, out_dir, "share-public-download.png")

            # 17. Public share - Upload
            page.goto(f"{base_url}/share/{SHARE_UPLOAD_TOKEN}", wait_until="networkidle")
            page.locator("#share-upload-panel").wait_for(state="visible")
            save_shot(page, out_dir, "share-public-upload.png")

            browser.close()

            if console_errors:
                raise RuntimeError(f"Page errors detected during capture:\n" + "\n".join(console_errors))
    finally:
        server.shutdown()
        server.server_close()


def main() -> None:
    """Parse CLI options and capture all manual screenshots."""
    parser = argparse.ArgumentParser(description="Capture JinraiFTPD Web UI manual screenshots.")
    parser.add_argument("--wwwroot", type=pathlib.Path, default=DEFAULT_WWWROOT)
    parser.add_argument("--out-dir", type=pathlib.Path, default=DEFAULT_OUT_DIR)
    parser.add_argument("--channel", type=str, default=None, help="Browser channel: msedge, chrome, or chromium")
    args = parser.parse_args()
    capture_all(args.wwwroot.resolve(), args.out_dir.resolve(), args.channel)


if __name__ == "__main__":
    main()
