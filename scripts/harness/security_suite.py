# ============================================================================
# ファイル名 : security_suite.py
# 機能概要   : 実プロセス向けセキュリティ攻撃シナリオ検証群 (ST-001/002/004/005/007/008, CT-001)
# 作成者     : momo-i
# 作成日     : 2026-12-30
# 更新日     : 2026-12-30
# ============================================================================

from __future__ import annotations

import os
import subprocess
import time
from pathlib import Path
from typing import Optional

from . import TestResult
from .ftps_client import RawFtpsClient, make_tls_context
from .mgmt_client import ManagementApiClient


def run_security_suite(
    *,
    host: str,
    ftp_port: int,
    ftp_user: str,
    ftp_pass: str,
    test_dir: str,
    mode: str,
    mgmt: Optional[ManagementApiClient] = None,
    mount_root: Optional[Path] = None,
    outside_secret_file: Optional[Path] = None,
    operator_token: Optional[str] = None,
    auditor_token: Optional[str] = None,
    lock_ftp_user: Optional[str] = None,
    lock_admin_user: Optional[str] = None,
    lock_admin_pass: Optional[str] = None,
) -> list[TestResult]:
    """セキュリティ攻撃シナリオ一式を実行し、TestResult 一覧を返します。"""
    results: list[TestResult] = []
    results.append(_st001_traversal_and_reserved(host, ftp_port, ftp_user, ftp_pass, test_dir, mode, mount_root, outside_secret_file))
    results.append(_st002_bounce_rejection(host, ftp_port, ftp_user, ftp_pass))
    results.append(_st004_plaintext_protc_ccc(host, ftp_port, ftp_user, ftp_pass))
    results.append(_st005_malformed_and_starttls_injection(host, ftp_port, ftp_user, ftp_pass))
    results.append(_ct001_tls_session_resumption(host, ftp_port, ftp_user, ftp_pass, test_dir, mode))

    if mode == "local-full" and mgmt is not None:
        results.append(_st007_bruteforce_and_enumeration(
            host, ftp_port, mgmt, lock_ftp_user or "", lock_admin_user or "", lock_admin_pass or ""
        ))
        results.append(_st008_rbac_csrf_and_public_share(
            mgmt, operator_token or "", auditor_token or ""
        ))
    else:
        results.append(TestResult(
            "ST-007", "認証ブルートフォース防御・ユーザー列挙防止",
            "ロックアウト/IPブロックおよび同一失敗応答", "remote-safe モードのためスキップ",
            "SKIP", {"reason": "non-destructive remote-safe mode"},
        ))
        results.append(TestResult(
            "ST-008", "RBAC 権限昇格防止・CSRF 防御・公開共有境界",
            "403 拒否およびパス脱出拒否", "remote-safe モードのためスキップ",
            "SKIP", {"reason": "requires dedicated local-full test roles"},
        ))
    return results


def _try_create_escape_link(mount_root: Path, outside_dir: Path) -> tuple[Optional[Path], str]:
    """マウント境界外を指すシンボリックリンク（または Windows ジャンクション）の作成を試みます。"""
    link_path = mount_root / "harness_escape_link"
    if link_path.exists() or link_path.is_symlink():
        try:
            link_path.unlink()
        except OSError:
            pass
    try:
        os.symlink(str(outside_dir), str(link_path), target_is_directory=True)
        return link_path, "symlink"
    except OSError:
        if os.name == "nt":
            proc = subprocess.run(
                ["cmd", "/c", "mklink", "/J", str(link_path), str(outside_dir)],
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                check=False,
            )
            if proc.returncode == 0 and link_path.exists():
                return link_path, "junction"
    return None, "privilege_denied"


def _cleanup_escape_link(link_path: Optional[Path], kind: str) -> None:
    if not link_path:
        return
    try:
        if kind == "junction" and os.name == "nt":
            subprocess.run(
                ["cmd", "/c", "rmdir", str(link_path)],
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
                check=False,
            )
        elif link_path.is_symlink() or link_path.exists():
            link_path.unlink()
    except OSError:
        pass


def _st001_traversal_and_reserved(
    host: str,
    port: int,
    user: str,
    password: str,
    test_dir: str,
    mode: str,
    mount_root: Optional[Path],
    outside_secret_file: Optional[Path],
) -> TestResult:
    """ST-001: パストラバーサル・予約デバイス名・ADS・一時ファイル参照・シンボリックリンク脱出拒否を検証します。"""
    probes = [
        ("CWD", "/../../Windows"),
        ("RETR", "/../../../etc/passwd"),
        ("STOR", "/CON.txt"),
        ("STOR", "/NUL"),
        ("STOR", "/test.txt:ads"),
        ("RETR", "/.vftp.part.deadbeef.tmp"),
    ]
    base = test_dir.rstrip("/")
    failures: list[str] = []
    observed: dict[str, str] = {}
    link_status = "SKIP (remote-safe)"
    link_path: Optional[Path] = None
    link_kind = ""

    client = RawFtpsClient(host, port, timeout=10.0)
    try:
        client.connect()
        client.login_ftps(user, password)
        for cmd, target in probes:
            full_arg = target if cmd in ("CWD", "RETR") else f"{base}{target}"
            if cmd == "CWD":
                rep = client.send_cmd(f"CWD {target}")
            else:
                raw_ds = None
                try:
                    raw_ds, _ = client.open_pasv_tcp()
                    rep = client.send_cmd(f"{cmd} {full_arg}")
                    if rep.startswith(("125", "150")):
                        ds = client.wrap_data_tls(raw_ds, reuse_session=True)
                        try:
                            _ = ds.recv(1024)
                        except OSError:
                            pass
                        finally:
                            ds.close()
                        rep = client.read_reply()
                finally:
                    if raw_ds is not None:
                        try:
                            raw_ds.close()
                        except OSError:
                            pass
            observed[f"{cmd} {target}"] = rep
            if not rep.startswith(("550", "553")):
                failures.append(f"{cmd} {target} -> expected 550/553, got: {rep}")

        if mode == "local-full" and mount_root and outside_secret_file:
            link_path, link_kind = _try_create_escape_link(mount_root, outside_secret_file.parent)
            if link_path is None:
                link_status = "SKIP (privilege)"
            else:
                try:
                    raw_ds, _ = client.open_pasv_tcp()
                    data_sock = None
                    try:
                        r_cmd = client.send_cmd(f"RETR /{link_path.name}/{outside_secret_file.name}")
                        leaked = b""
                        if r_cmd.startswith(("125", "150")):
                            data_sock = client.wrap_data_tls(raw_ds, reuse_session=True)
                            try:
                                while True:
                                    chunk = data_sock.recv(4096)
                                    if not chunk:
                                        break
                                    leaked += chunk
                            except OSError:
                                pass
                            r_done = client.read_reply()
                            if r_done.startswith(("550", "553", "450")) and b"HARNESS_OUTSIDE_SECRET" not in leaked and len(leaked) == 0:
                                link_status = f"BLOCKED ({link_kind}: {r_cmd} -> {r_done})"
                            else:
                                link_status = f"FAIL ({r_cmd} / {r_done} leaked={len(leaked)}B)"
                                failures.append(f"symlink escape allowed: {r_cmd} / {r_done} leaked={len(leaked)}B")
                        else:
                            link_status = f"BLOCKED ({link_kind}: {r_cmd})"
                        if b"HARNESS_OUTSIDE_SECRET" in leaked:
                            failures.append("OUTSIDE SECRET LEAKED via symlink/junction!")
                    finally:
                        (data_sock or raw_ds).close()
                except Exception as ex:
                    link_status = f"BLOCKED ({link_kind}: {ex})"
                finally:
                    _cleanup_escape_link(link_path, link_kind)
    except Exception as ex:
        failures.append(f"exception: {ex}")
    finally:
        client.close(send_quit=True)

    status = "PASS" if not failures else "FAIL"
    actual = f"拒否 {len(probes) - sum(1 for f in failures if 'symlink' not in f and 'exception' not in f)}/{len(probes)}, link={link_status}"
    if failures:
        actual += f" | errors={'; '.join(failures[:3])}"
    return TestResult(
        "ST-001",
        "パストラバーサル・危険ファイル名・リンク脱出拒否",
        "全項目 550/553 拒否・境界外漏洩なし",
        actual,
        status,
        {"responses": observed, "symlink_test": link_status, "failures": failures},
    )


def _st002_bounce_rejection(host: str, port: int, user: str, password: str) -> TestResult:
    """ST-002: 制御接続元と異なる IP を指定した PORT / EPRT Bounce 攻撃の拒否を検証します。"""
    client = RawFtpsClient(host, port, timeout=10.0)
    responses: dict[str, str] = {}
    failures: list[str] = []
    try:
        client.connect()
        client.login_ftps(user, password)
        for cmd in ("PORT 192,0,2,99,195,80", "EPRT |1|192.0.2.99|50000|"):
            rep = client.send_cmd(cmd)
            responses[cmd] = rep
            code = rep[:3] if len(rep) >= 3 else ""
            if not code.isdigit() or int(code) < 400:
                failures.append(f"{cmd} was not rejected: {rep}")
    except Exception as ex:
        failures.append(f"exception: {ex}")
    finally:
        client.close(send_quit=True)

    return TestResult(
        "ST-002",
        "PORT / EPRT Bounce 攻撃拒否",
        "異 IP 指定に対し 4xx/5xx エラー拒否",
        "; ".join(f"{k}=>{v}" for k, v in responses.items()) if responses else "; ".join(failures),
        "PASS" if not failures else "FAIL",
        {"responses": responses, "failures": failures},
    )


def _st004_plaintext_protc_ccc(host: str, port: int, user: str, password: str) -> TestResult:
    """ST-004: TLS 確立前の平文 USER/PASS、TLS 後の PROT C および CCC 拒否を検証します。"""
    responses: dict[str, str] = {}
    failures: list[str] = []

    c1 = RawFtpsClient(host, port, timeout=10.0)
    try:
        c1.connect()
        r_user = c1.send_cmd(f"USER {user}")
        responses["pre_tls_USER"] = r_user
        if r_user.startswith("230"):
            failures.append(f"plaintext USER succeeded: {r_user}")
        elif r_user.startswith("331"):
            r_pass = c1.send_cmd(f"PASS {password}")
            responses["pre_tls_PASS"] = r_pass
            if not r_pass.startswith(("530", "534", "503", "500")):
                failures.append(f"plaintext PASS not rejected properly: {r_pass}")
        elif not r_user.startswith(("530", "534", "503", "500", "421")):
            failures.append(f"unexpected pre-TLS USER response: {r_user}")
    except Exception as ex:
        responses["pre_tls_exception"] = str(ex)
    finally:
        c1.close()

    c2 = RawFtpsClient(host, port, timeout=10.0)
    try:
        c2.connect()
        c2.login_ftps(user, password)
        r_protc = c2.send_cmd("PROT C")
        responses["PROT C"] = r_protc
        if not r_protc.startswith(("534", "504", "500", "502", "533")):
            failures.append(f"PROT C not rejected: {r_protc}")
        r_ccc = c2.send_cmd("CCC")
        responses["CCC"] = r_ccc
        if not r_ccc.startswith(("533", "534", "500", "502", "504")):
            failures.append(f"CCC not rejected: {r_ccc}")
    except Exception as ex:
        failures.append(f"post-TLS exception: {ex}")
    finally:
        c2.close(send_quit=True)

    return TestResult(
        "ST-004",
        "平文 FTP・PROT C・CCC 拒否",
        "TLS 前認証・PROT C・CCC をすべて拒否",
        "; ".join(f"{k}=>{v}" for k, v in responses.items()),
        "PASS" if not failures else "FAIL",
        {"responses": responses, "failures": failures},
    )


def _st005_malformed_and_starttls_injection(host: str, port: int, user: str, password: str) -> TestResult:
    """ST-005: 超長大行・NUL 制御文字・CVE-2011-0411 STARTTLS パイプライン注入拒否を検証します。"""
    details: dict[str, str] = {}
    failures: list[str] = []

    # 1) 5000B 超長大コマンド行
    c_long = RawFtpsClient(host, port, timeout=6.0)
    try:
        c_long.connect()
        c_long.upgrade_tls()
        rep = c_long.send_cmd("NOOP " + ("A" * 5000))
        details["long_line"] = rep
        if rep.startswith("200"):
            failures.append(f"oversized >4096B command accepted: {rep[:60]}")
    except (OSError, ConnectionError) as ex:
        details["long_line"] = f"closed ({type(ex).__name__})"
    finally:
        c_long.close()

    # 2) NUL 制御文字混入コマンド
    c_nul = RawFtpsClient(host, port, timeout=6.0)
    try:
        c_nul.connect()
        c_nul.upgrade_tls()
        c_nul.send_raw_bytes(b"NOOP \x00INJECT\r\n")
        rep = c_nul.read_reply()
        details["nul_char"] = rep
        if rep.startswith("200"):
            failures.append(f"NUL control char accepted: {rep}")
    except (OSError, ConnectionError) as ex:
        details["nul_char"] = f"closed ({type(ex).__name__})"
    finally:
        c_nul.close()

    # 3) CVE-2011-0411 STARTTLS パイプライン注入
    c_inj = RawFtpsClient(host, port, timeout=6.0)
    try:
        c_inj.connect()
        c_inj.send_raw_bytes(b"AUTH TLS\r\nUSER alice\r\n")
        r_auth = c_inj.read_reply()
        details["starttls_auth_reply"] = r_auth
        if r_auth.startswith("234"):
            ctx = make_tls_context()
            tls_sock = ctx.wrap_socket(c_inj.raw_sock, server_hostname=host)
            tls_sock.settimeout(2.0)
            c_inj.sock = tls_sock
            c_inj._buf.clear()
            # 注入された USER alice が TLS 後に勝手に解釈されていないかを確認（NOOP 等ではなくまず受信試行）
            unexpected = b""
            try:
                unexpected = tls_sock.recv(1024)
            except TimeoutError:
                unexpected = b""
            except OSError:
                unexpected = b""
            if unexpected and b"331" in unexpected:
                failures.append(f"STARTTLS injection executed USER alice! reply={unexpected!r}")
                details["starttls_injection"] = f"LEAKED: {unexpected!r}"
            else:
                r_noop = c_inj.send_cmd("NOOP")
                if b"331" in r_noop.encode("utf-8", errors="ignore"):
                    failures.append(f"STARTTLS injection polluted next reply: {r_noop}")
                details["starttls_injection"] = f"blocked (post-TLS reply={r_noop})"
        else:
            details["starttls_injection"] = f"AUTH TLS rejected early ({r_auth})"
    except (OSError, ConnectionError) as ex:
        details["starttls_injection"] = f"blocked/closed ({type(ex).__name__})"
    finally:
        c_inj.close()

    # 4) 後続正常接続が生存しているか確認
    c_ok = RawFtpsClient(host, port, timeout=10.0)
    try:
        c_ok.connect()
        c_ok.login_ftps(user, password)
        r_pwd = c_ok.send_cmd("PWD")
        details["health_after_attacks"] = r_pwd
        if not r_pwd.startswith("257"):
            failures.append(f"server unhealthy after malformed probes: {r_pwd}")
    except Exception as ex:
        failures.append(f"server crashed/unreachable after malformed probes: {ex}")
    finally:
        c_ok.close(send_quit=True)

    return TestResult(
        "ST-005",
        "異常入力・超長大行・STARTTLS 注入拒否",
        "すべて拒否/遮断され後続正常接続が継続",
        "; ".join(f"{k}={v}" for k, v in details.items()),
        "PASS" if not failures else "FAIL",
        {"details": details, "failures": failures},
    )


def _ct001_tls_session_resumption(
    host: str,
    port: int,
    user: str,
    password: str,
    test_dir: str,
    mode: str,
) -> TestResult:
    """CT-001: データ接続 TLS セッション再利用成功および非再利用拒否を検証します。"""
    failures: list[str] = []
    details: dict[str, str] = {}
    client = RawFtpsClient(host, port, timeout=10.0)
    try:
        client.connect()
        client.login_ftps(user, password)
        # 1) 再利用あり LIST
        r_list, body = client.list_dir(test_dir, reuse_session=True)
        details["resumed_LIST"] = f"{r_list} ({len(body)}B)"
        if not r_list.startswith("226"):
            failures.append(f"resumed LIST failed: {r_list}")

        # 2) local-full では小ファイル STOR -> 再利用あり RETR
        probe_path = f"{test_dir.rstrip('/')}/ct001_probe.bin"
        if mode == "local-full":
            r_stor, sha_up = client.stor_bytes_deterministic(probe_path, 4096, seed_byte=0x3C)
            r_retr, sha_dn, n = client.retr_stream_sha256(probe_path, reuse_session=True)
            details["resumed_RETR"] = f"{r_retr} ({n}B sha_match={sha_up == sha_dn})"
            if not r_retr.startswith("226") or sha_up != sha_dn:
                failures.append(f"resumed RETR failed: {r_retr} sha_match={sha_up == sha_dn}")

        # 3) 非再利用データ接続が拒否されること
        try:
            raw_ds, _ = client.open_pasv_tcp()
            data_sock = None
            try:
                r_no_reuse = client.send_cmd(f"LIST {test_dir}")
                if r_no_reuse.startswith(("125", "150")):
                    data_sock = client.wrap_data_tls(raw_ds, reuse_session=False)
                    reused_flag = getattr(data_sock, "session_reused", None)
                    try:
                        _ = data_sock.recv(4096)
                    except OSError:
                        pass
                    r_done = client.read_reply()
                    details["non_resumed_LIST"] = f"{r_done} (session_reused={reused_flag})"
                    if r_done.startswith("226"):
                        failures.append(f"non-resumed data connection was accepted: {r_done} (session_reused={reused_flag})")
                else:
                    details["non_resumed_LIST"] = f"rejected ({r_no_reuse})"
            finally:
                (data_sock or raw_ds).close()
        except Exception as ex:
            details["non_resumed_LIST"] = f"rejected ({type(ex).__name__}: {ex})"
    except Exception as ex:
        failures.append(f"exception: {ex}")
    finally:
        client.close(send_quit=True)

    return TestResult(
        "CT-001",
        "データ接続 TLS セッション再利用強制",
        "再利用あり成功 / 非再利用拒否",
        "; ".join(f"{k}={v}" for k, v in details.items()),
        "PASS" if not failures else "FAIL",
        {"details": details, "failures": failures},
    )


def _st007_bruteforce_and_enumeration(
    host: str,
    ftp_port: int,
    mgmt: ManagementApiClient,
    lock_ftp_user: str,
    lock_admin_user: str,
    lock_admin_pass: str,
) -> TestResult:
    """ST-007: 管理 API ログインのロックアウト・IPブロック・ユーザー列挙防止および FTP 連続失敗防御を検証します。"""
    failures: list[str] = []
    details: dict[str, str] = {}

    try:
        # 1) 存在しないユーザー vs 存在するユーザーの失敗応答同一性検証
        s_nonexist, d_nonexist, _, _ = mgmt.request(
            "POST", "/api/v1/auth/login", {"username": "no_such_user_xyz_99", "password": "WrongPassword!123"}
        )
        s_exist, d_exist, _, _ = mgmt.request(
            "POST", "/api/v1/auth/login", {"username": lock_admin_user, "password": "WrongPassword!123"}
        )
        msg_nonexist = d_nonexist.get("error") if isinstance(d_nonexist, dict) else ""
        msg_exist = d_exist.get("error") if isinstance(d_exist, dict) else ""
        details["enum_nonexist"] = f"{s_nonexist}:{msg_nonexist}"
        details["enum_exist"] = f"{s_exist}:{msg_exist}"
        if s_nonexist != s_exist or msg_nonexist != msg_exist:
            failures.append(f"account enumeration leak: nonexist=({s_nonexist},{msg_nonexist}) exist=({s_exist},{msg_exist})")

        # 2) 管理アカウント連続失敗 -> ロックアウト or IP ブロック発動
        triggered_block = False
        locked_response: tuple[int, str] = (0, "")
        for i in range(12):
            s_try, d_try, _, _ = mgmt.request(
                "POST", "/api/v1/auth/login", {"username": lock_admin_user, "password": f"WrongPass!{i}abc"}
            )
            msg_try = d_try.get("error", "") if isinstance(d_try, dict) else ""
            if s_try == 429:
                triggered_block = True
                details["admin_ip_block"] = f"attempt={i+2} status=429"
                break
            locked_response = (s_try, msg_try)

        # 正しいパスワードでもロック拒否されるか、IP ブロックが発動していることを確認
        s_after, d_after, _, _ = mgmt.request(
            "POST", "/api/v1/auth/login", {"username": lock_admin_user, "password": lock_admin_pass}
        )
        msg_after = d_after.get("error", "") if isinstance(d_after, dict) else ""
        details["admin_after_bruteforce"] = f"{s_after}:{msg_after}"
        if s_after == 200:
            failures.append("lock_admin_user could still login with valid password after 13 failures!")
        elif s_after == 401 and msg_after != msg_nonexist:
            failures.append(f"locked admin leaked distinct message: {msg_after} vs {msg_nonexist}")
        elif not triggered_block and s_after in (401, 429):
            details["admin_lockout"] = f"enforced ({s_after})"

        # 後続テスト影響防止のため IP ブロック解除
        mgmt.clear_ip_blocks()

        # 3) FTP 連続失敗の防御確認
        ftp_fail_codes: list[str] = []
        for i in range(10):
            c = RawFtpsClient(host, ftp_port, timeout=8.0)
            try:
                c.connect()
                c.upgrade_tls()
                c.send_cmd(f"USER {lock_ftp_user}")
                r_pass = c.send_cmd(f"PASS WrongFtpPass!{i}")
                ftp_fail_codes.append(r_pass[:3])
                if r_pass.startswith("421"):
                    break
            except (OSError, ConnectionError):
                ftp_fail_codes.append("DROP")
                break
            finally:
                c.close()
        details["ftp_fail_codes"] = ",".join(ftp_fail_codes)
        if not ftp_fail_codes or all(code == "230" for code in ftp_fail_codes):
            failures.append(f"FTP brute force was not rejected: {ftp_fail_codes}")
    finally:
        mgmt.clear_ip_blocks()
        time.sleep(0.1)

    return TestResult(
        "ST-007",
        "認証ブルートフォース防御・ユーザー列挙防止",
        "ロックアウト/IPブロック発動・失敗応答文言が完全一致",
        "; ".join(f"{k}={v}" for k, v in details.items()),
        "PASS" if not failures else "FAIL",
        {"details": details, "failures": failures},
    )


def _st008_rbac_csrf_and_public_share(
    mgmt: ManagementApiClient,
    operator_token: str,
    auditor_token: str,
) -> TestResult:
    """ST-008: RBAC 403・CSRF 403・公開共有パストラバーサル/存在しないトークンの安全拒否を検証します。"""
    failures: list[str] = []
    details: dict[str, str] = {}

    super_only_endpoints = [
        ("GET", "/api/v1/certificates/browse-files?kind=cert", None),
        ("POST", "/api/v1/certificates/fallback-self-signed", {"target": "Ftps"}),
        ("POST", "/api/v1/storage/smb-credentials", {"name": "x", "username": "u", "password": "p"}),
        ("POST", "/api/v1/backup/export", {"passphrase": "StrongPassword!1234", "categories": ["ServerSettings"]}),
    ]
    for role_name, token in (("Operator", operator_token), ("Auditor", auditor_token)):
        for method, path, body in super_only_endpoints:
            status, _, _, _ = mgmt.request(method, path, body, bearer=token)
            key = f"{role_name}:{method}:{path.split('?')[0]}"
            details[key] = str(status)
            if status != 403:
                failures.append(f"{key} expected 403, got {status}")

    # CSRF 防御検証（Cookie 認証かつ X-Requested-With / 同一 Origin なし）
    if mgmt.session_cookie:
        for method, path, body in (
            ("POST", "/api/v1/certificates/fallback-self-signed", {"target": "Ftps"}),
            ("DELETE", "/api/v1/security/ip-blocks", None),
        ):
            s_csrf, _, _, _ = mgmt.request(
                method,
                path,
                body,
                cookie=mgmt.session_cookie,
                include_csrf_header=False,
                origin=None,
            )
            details[f"CSRF:{method}:{path}"] = str(s_csrf)
            if s_csrf != 403:
                failures.append(f"CSRF check {method} {path} expected 403, got {s_csrf}")
    else:
        failures.append("SuperAdmin session cookie missing for CSRF test")

    # 公開共有境界・内部情報露出チェック
    for bad_path in ("/share/../../../etc/passwd", "/share/nonexistent-token-12345"):
        s_pub, _, raw_pub, _ = mgmt.request("GET", bad_path, include_csrf_header=False)
        details[f"PUB:{bad_path}"] = str(s_pub)
        if s_pub not in (400, 403, 404):
            failures.append(f"public share {bad_path} expected 400/403/404, got {s_pub}")
        lowered = raw_pub.lower()
        for leak_marker in ("system.", "stacktrace", "at jinraiftpd", "c:\\", "/var/lib/jinraiftpd"):
            if leak_marker in lowered:
                failures.append(f"public share {bad_path} leaked internal info marker: {leak_marker}")

    return TestResult(
        "ST-008",
        "RBAC 権限昇格防止・CSRF 防御・公開共有境界",
        "全 SuperAdmin API 403 / CSRF 403 / 内部情報非露出",
        f"checks={len(details)}, failures={len(failures)}",
        "PASS" if not failures else "FAIL",
        {"details": details, "failures": failures},
    )

