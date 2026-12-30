# ============================================================================
# ファイル名 : load_suite.py
# 機能概要   : 同時接続・並列転送・Slow Read・SQLite 競合・Engine 強制終了自動回復試験群 (PT-001〜PT-005)
# 作成者     : momo-i
# 作成日     : 2026-12-30
# 更新日     : 2026-12-30
# ============================================================================

from __future__ import annotations

import concurrent.futures
import hashlib
import threading
import time
from pathlib import Path
from typing import Optional

from . import TestResult, percentile
from .ftps_client import RawFtpsClient
from .mgmt_client import ManagementApiClient
from .process_env import HarnessEnvironment, MemorySampler, kill_pid_force


def _wait_engine_setting_sync(delay: float = 0.6) -> None:
    time.sleep(delay)


def _count_temp_part_files(mount_root: Optional[Path]) -> int:
    if not mount_root or not mount_root.exists():
        return 0
    return sum(1 for p in mount_root.rglob(".vftp.part.*.tmp"))


def run_pt001_concurrency(
    *,
    host: str,
    port: int,
    user: str,
    password: str,
    concurrency: int,
    env: HarnessEnvironment,
    mgmt: ManagementApiClient,
) -> TestResult:
    """PT-001: 大量同時制御接続維持および maxConnectionsPerIp 上限拒否を検証します。"""
    target_limit = max(concurrency + 200, 500)
    mgmt.update_settings(lambda s: s.update({
        "maxConnections": target_limit,
        "maxNormalUsers": target_limit,
        "maxConnectionsPerIp": target_limit,
        "autoIpBlockEnabled": False,
    }))
    _wait_engine_setting_sync()

    sampler = MemorySampler(env.host_proc.pid if env.host_proc else 0, interval_sec=0.2)
    sampler.start()

    clients: list[RawFtpsClient] = []
    clients_lock = threading.Lock()
    handshake_ms: list[float] = []
    cmd_ms: list[float] = []
    errors: list[str] = []
    err_lock = threading.Lock()
    barrier = threading.Barrier(concurrency, timeout=60.0) if concurrency > 1 else None

    def worker(idx: int) -> bool:
        c = RawFtpsClient(host, port, timeout=25.0)
        try:
            t0 = time.monotonic()
            c.connect()
            c.login_ftps(user, password)
            hs = (time.monotonic() - t0) * 1000.0
            with clients_lock:
                clients.append(c)
                handshake_ms.append(hs)
            if barrier is not None:
                try:
                    barrier.wait(timeout=45.0)
                except threading.BrokenBarrierError:
                    pass
            t1 = time.monotonic()
            r_pwd = c.send_cmd("PWD")
            r_noop = c.send_cmd("NOOP")
            cm = (time.monotonic() - t1) * 1000.0
            with clients_lock:
                cmd_ms.append(cm)
            if not (r_pwd.startswith("257") and r_noop.startswith("200")):
                with err_lock:
                    errors.append(f"worker {idx}: pwd={r_pwd} noop={r_noop}")
                return False
            return True
        except Exception as ex:
            with err_lock:
                if len(errors) < 10:
                    errors.append(f"worker {idx}: {type(ex).__name__}: {ex}")
            c.close()
            return False

    pool_workers = min(concurrency, 250)
    ok_count = 0
    try:
        with concurrent.futures.ThreadPoolExecutor(max_workers=pool_workers) as pool:
            futs = [pool.submit(worker, i) for i in range(concurrency)]
            for fut in concurrent.futures.as_completed(futs):
                if fut.result():
                    ok_count += 1
    finally:
        for c in clients:
            c.close(send_quit=True)
        time.sleep(0.3)

    mem = sampler.stop()

    # 上限超過拒否確認（maxConnectionsPerIp = 3 の状態で 5 並列）
    limit_rejected = 0
    mgmt.update_settings(lambda s: s.update({"maxConnectionsPerIp": 3}))
    _wait_engine_setting_sync()
    limit_clients: list[RawFtpsClient] = []
    try:
        for _ in range(5):
            c = RawFtpsClient(host, port, timeout=8.0)
            try:
                c.connect()
                c.login_ftps(user, password)
                limit_clients.append(c)
            except Exception:
                limit_rejected += 1
                c.close()
    finally:
        for c in limit_clients:
            c.close(send_quit=True)
        mgmt.update_settings(lambda s: s.update({
            "maxConnections": target_limit,
            "maxNormalUsers": target_limit,
            "maxConnectionsPerIp": target_limit,
        }))
        _wait_engine_setting_sync()

    rate = round((ok_count / concurrency) * 100.0, 2) if concurrency > 0 else 0.0
    status = "PASS" if (ok_count == concurrency and limit_rejected >= 1) else "FAIL"
    actual = (
        f"成功 {ok_count}/{concurrency} ({rate}%), "
        f"HS p50/p95/p99={percentile(handshake_ms,50)}/{percentile(handshake_ms,95)}/{percentile(handshake_ms,99)}ms, "
        f"CMD p50/p95/p99={percentile(cmd_ms,50)}/{percentile(cmd_ms,95)}/{percentile(cmd_ms,99)}ms, "
        f"上限超過拒否={limit_rejected}/5"
    )
    return TestResult(
        "PT-001",
        f"大量同時制御接続維持 ({concurrency} 接続)",
        "全接続成功・上限超過時に安全拒否",
        actual,
        status,
        {
            "concurrency": concurrency,
            "ok_count": ok_count,
            "success_rate_pct": rate,
            "handshake_ms": {
                "p50": percentile(handshake_ms, 50),
                "p95": percentile(handshake_ms, 95),
                "p99": percentile(handshake_ms, 99),
            },
            "command_ms": {
                "p50": percentile(cmd_ms, 50),
                "p95": percentile(cmd_ms, 95),
                "p99": percentile(cmd_ms, 99),
            },
            "limit_rejected_of_5": limit_rejected,
            "memory": mem,
            "sample_errors": errors[:5],
        },
    )


def run_pt002_parallel_transfers(
    *,
    host: str,
    port: int,
    user: str,
    password: str,
    workers: int,
    size_mb: int,
    test_dir: str,
    env: Optional[HarnessEnvironment] = None,
) -> TestResult:
    """PT-002: 並列大容量 STOR/RETR・SHA-256 完全一致・中断時の一時ファイル残存ゼロを検証します。"""
    size_bytes = size_mb * 1024 * 1024
    sampler = MemorySampler(env.host_proc.pid, interval_sec=0.2) if (env and env.host_proc) else None
    if sampler:
        sampler.start()

    base = test_dir.rstrip("/")
    errors: list[str] = []
    err_lock = threading.Lock()
    sha_expected: dict[int, str] = {}
    up_lat_ms: list[float] = []
    dn_lat_ms: list[float] = []

    def upload_worker(idx: int) -> bool:
        c = RawFtpsClient(host, port, timeout=60.0)
        try:
            c.connect()
            c.login_ftps(user, password)
            t0 = time.monotonic()
            _, digest = c.stor_bytes_deterministic(f"{base}/pt002_{idx}.bin", size_bytes, seed_byte=0x40 + (idx % 32))
            up_lat_ms.append((time.monotonic() - t0) * 1000.0)
            sha_expected[idx] = digest
            return True
        except Exception as ex:
            with err_lock:
                errors.append(f"UP[{idx}]: {ex}")
            return False
        finally:
            c.close(send_quit=True)

    def download_worker(idx: int) -> bool:
        c = RawFtpsClient(host, port, timeout=60.0)
        try:
            c.connect()
            c.login_ftps(user, password)
            t0 = time.monotonic()
            rep, digest, got = c.retr_stream_sha256(f"{base}/pt002_{idx}.bin")
            dn_lat_ms.append((time.monotonic() - t0) * 1000.0)
            if not rep.startswith("226") or got != size_bytes or digest != sha_expected.get(idx):
                with err_lock:
                    errors.append(f"DN[{idx}]: rep={rep} got={got} match={digest == sha_expected.get(idx)}")
                return False
            return True
        except Exception as ex:
            with err_lock:
                errors.append(f"DN[{idx}]: {ex}")
            return False
        finally:
            c.close(send_quit=True)

    t_up0 = time.monotonic()
    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
        up_ok = sum(1 for ok in pool.map(upload_worker, range(workers)) if ok)
    up_sec = max(time.monotonic() - t_up0, 0.001)
    up_mbs = round((up_ok * size_mb) / up_sec, 2)

    t_dn0 = time.monotonic()
    with concurrent.futures.ThreadPoolExecutor(max_workers=workers) as pool:
        dn_ok = sum(1 for ok in pool.map(download_worker, range(workers)) if ok)
    dn_sec = max(time.monotonic() - t_dn0, 0.001)
    dn_mbs = round((dn_ok * size_mb) / dn_sec, 2)

    # 中断テスト（TCP 強制切断 + ABOR）後の残存一時ファイル検査
    leftover_tmp = 0
    if env is not None:
        # 1) TCP 強制切断
        ca = RawFtpsClient(host, port, timeout=10.0)
        try:
            ca.connect()
            ca.login_ftps(user, password)
            raw_a, _ = ca.open_pasv_tcp()
            r_a = ca.send_cmd(f"STOR {base}/pt002_abort_drop.bin")
            if r_a.startswith(("125", "150")):
                ds = ca.wrap_data_tls(raw_a, reuse_session=True)
                ds.sendall(b"X" * 262144)
                ds.close()
            else:
                raw_a.close()
        except OSError:
            pass
        finally:
            ca.close()
        # 2) ABOR 送信
        cb = RawFtpsClient(host, port, timeout=10.0)
        try:
            cb.connect()
            cb.login_ftps(user, password)
            raw_b, _ = cb.open_pasv_tcp()
            r_b = cb.send_cmd(f"STOR {base}/pt002_abort_cmd.bin")
            if r_b.startswith(("125", "150")):
                ds = cb.wrap_data_tls(raw_b, reuse_session=True)
                ds.sendall(b"Y" * 262144)
                try:
                    cb.send_cmd("ABOR")
                except OSError:
                    pass
                ds.close()
            else:
                raw_b.close()
        except OSError:
            pass
        finally:
            cb.close()
        time.sleep(1.0)
        leftover_tmp = _count_temp_part_files(env.mount_root)

    mem = sampler.stop() if sampler else {}
    ok_all = (up_ok == workers and dn_ok == workers and leftover_tmp == 0 and not errors)
    actual = (
        f"UP {up_ok}/{workers} ({up_mbs} MB/s), DN {dn_ok}/{workers} ({dn_mbs} MB/s), "
        f"残存 .vftp.part.*.tmp={leftover_tmp}"
    )
    return TestResult(
        "PT-002",
        f"並列大容量転送 ({workers} 並列 x {size_mb} MB)",
        "全件 SHA-256 完全一致・残存一時ファイル 0 件",
        actual,
        "PASS" if ok_all else "FAIL",
        {
            "workers": workers,
            "size_mb": size_mb,
            "upload_ok": up_ok,
            "upload_mb_per_sec": up_mbs,
            "upload_ms": {
                "p50": percentile(up_lat_ms, 50),
                "p95": percentile(up_lat_ms, 95),
                "p99": percentile(up_lat_ms, 99),
            },
            "download_ok": dn_ok,
            "download_mb_per_sec": dn_mbs,
            "download_ms": {
                "p50": percentile(dn_lat_ms, 50),
                "p95": percentile(dn_lat_ms, 95),
                "p99": percentile(dn_lat_ms, 99),
            },
            "leftover_temp_files": leftover_tmp,
            "memory": mem,
            "errors": errors[:5],
        },
    )


def run_pt003_slow_read(
    *,
    host: str,
    port: int,
    user: str,
    password: str,
    env: HarnessEnvironment,
) -> TestResult:
    """PT-003: 35 MB ファイルに対する複数並列 Slow Read でメモリ膨張しないことを検証します。"""
    file_mb = 35
    file_bytes = file_mb * 1024 * 1024
    remote = "/pt003_slow_35mb.bin"

    up = RawFtpsClient(host, port, timeout=60.0)
    try:
        up.connect()
        up.login_ftps(user, password)
        up.stor_bytes_deterministic(remote, file_bytes, seed_byte=0x77)
    finally:
        up.close(send_quit=True)

    sampler = MemorySampler(env.host_proc.pid if env.host_proc else 0, interval_sec=0.25)
    sampler.start()

    # 3 並列で 32 KB ごとに 150 ms スリープし、各 1.5 MB（約 7 秒）受信してバックプレッシャーを観測
    slow_bytes_each = 32768 * 48
    received: list[int] = []
    errors: list[str] = []

    def slow_reader(idx: int) -> None:
        c = RawFtpsClient(host, port, timeout=30.0)
        try:
            c.connect()
            c.login_ftps(user, password)
            _, _, n = c.retr_stream_sha256(
                remote,
                chunk_size=32768,
                slow_sleep_sec=0.15,
                max_bytes=slow_bytes_each,
            )
            received.append(n)
        except Exception as ex:
            errors.append(f"slow[{idx}]: {ex}")
        finally:
            c.close()

    with concurrent.futures.ThreadPoolExecutor(max_workers=3) as pool:
        futs = [pool.submit(slow_reader, i) for i in range(3)]
        for f in futs:
            f.result()

    mem = sampler.stop()
    eng_growth = round(mem["engine"]["peak_mb"] - mem["engine"]["start_mb"], 2)
    host_growth = round(mem["host"]["peak_mb"] - mem["host"]["start_mb"], 2)
    # 3 本累計 105 MB 未満（ストリーミングで 60 MB 以上の膨張がないこと）
    bounded = (eng_growth < 60.0 and host_growth < 120.0)
    status = "PASS" if (not errors and len(received) == 3 and bounded) else "FAIL"
    actual = (
        f"受信={len(received)}/3, Engine 増分={eng_growth}MB "
        f"(start={mem['engine']['start_mb']}/peak={mem['engine']['peak_mb']}/end={mem['engine']['end_mb']}), "
        f"Host 増分={host_growth}MB"
    )
    return TestResult(
        "PT-003",
        "低速クライアント (Slow Read) バックプレッシャー",
        "ストリーミング動作により Engine/Host メモリが無制限膨張しない",
        actual,
        status,
        {
            "file_mb": file_mb,
            "readers": 3,
            "received_bytes": received,
            "engine_delta_mb": eng_growth,
            "host_delta_mb": host_growth,
            "memory": mem,
            "errors": errors,
        },
    )


def run_pt005_sqlite_contention(
    *,
    host: str,
    port: int,
    user: str,
    password: str,
    env: HarnessEnvironment,
    mgmt: ManagementApiClient,
    total_requests: int = 200,
) -> TestResult:
    """PT-005: FTP ログイン/転送（監査書込）と管理 API 並列読取 200 件の SQLite WAL 競合耐性を検証します。"""
    sampler = MemorySampler(env.host_proc.pid if env.host_proc else 0, interval_sec=0.2)
    sampler.start()

    stop_bg = threading.Event()
    bg_ops = 0
    bg_lock = threading.Lock()

    def ftp_writer() -> None:
        nonlocal bg_ops
        seq = 0
        while not stop_bg.is_set():
            c = RawFtpsClient(host, port, timeout=10.0)
            try:
                c.connect()
                c.login_ftps(user, password)
                c.stor_bytes_deterministic(f"/pt005_bg_{seq % 5}.bin", 16384, seed_byte=seq % 250)
                with bg_lock:
                    bg_ops += 1
            except Exception:
                pass
            finally:
                c.close(send_quit=True)
            seq += 1

    bg_threads = [threading.Thread(target=ftp_writer, daemon=True) for _ in range(3)]
    for t in bg_threads:
        t.start()

    paths = [
        "/api/v1/dashboard/snapshot",
        "/api/v1/audit-logs",
        "/api/v1/system/health",
    ]
    lat_ms: list[float] = []
    errors_500 = 0
    locked_errors = 0
    other_errors: list[str] = []
    lock = threading.Lock()

    def api_worker(idx: int) -> None:
        nonlocal errors_500, locked_errors
        p = paths[idx % len(paths)]
        t0 = time.monotonic()
        try:
            st, _, raw, _ = mgmt.auth_request("GET", p)
            elapsed = (time.monotonic() - t0) * 1000.0
            with lock:
                lat_ms.append(elapsed)
                if st >= 500:
                    errors_500 += 1
                if "database is locked" in raw.lower():
                    locked_errors += 1
                if st != 200 and len(other_errors) < 5:
                    other_errors.append(f"{p} -> {st}")
        except Exception as ex:
            with lock:
                if len(other_errors) < 5:
                    other_errors.append(f"{p} -> {ex}")

    try:
        with concurrent.futures.ThreadPoolExecutor(max_workers=12) as pool:
            futs = [pool.submit(api_worker, i) for i in range(total_requests)]
            for f in futs:
                f.result()
    finally:
        stop_bg.set()
        for t in bg_threads:
            t.join(timeout=5.0)

    mem = sampler.stop()
    ok = (errors_500 == 0 and locked_errors == 0 and not other_errors)
    actual = (
        f"req={total_requests}, bg_ftp_ops={bg_ops}, HTTP500={errors_500}, locked={locked_errors}, "
        f"p50/p95/p99={percentile(lat_ms,50)}/{percentile(lat_ms,95)}/{percentile(lat_ms,99)}ms"
    )
    return TestResult(
        "PT-005",
        "管理 API & SQLite WAL 同時競合負荷",
        "HTTP 500 = 0 / database is locked = 0",
        actual,
        "PASS" if ok else "FAIL",
        {
            "total_requests": total_requests,
            "bg_ftp_ops": bg_ops,
            "http_500": errors_500,
            "sqlite_locked": locked_errors,
            "latency_ms": {
                "p50": percentile(lat_ms, 50),
                "p95": percentile(lat_ms, 95),
                "p99": percentile(lat_ms, 99),
            },
            "memory": mem,
            "other_errors": other_errors,
        },
    )


def run_pt004_engine_crash_recovery(
    *,
    host: str,
    port: int,
    user: str,
    password: str,
    env: HarnessEnvironment,
    mgmt: ManagementApiClient,
) -> TestResult:
    """PT-004: 稼働中 jinraiftpd-engine の PID のみを強制終了し、自動再起動・復旧を検証します。"""
    failures: list[str] = []
    old_pids = env.engine_pids()
    if not old_pids:
        return TestResult("PT-004", "Rust Engine 強制終了からの自動回復", "PID 変化・自動再起動・再接続復旧", "初期 Engine PID が見つかりませんでした", "FAIL")
    old_pid = old_pids[0]

    # アクティブ制御接続を確立して保持
    active = RawFtpsClient(host, port, timeout=10.0)
    active.connect()
    active.login_ftps(user, password)

    sampler = MemorySampler(env.host_proc.pid if env.host_proc else 0, interval_sec=0.2)
    sampler.start()

    t_kill = time.monotonic()
    killed = kill_pid_force(old_pid)
    if not killed:
        failures.append(f"failed to kill engine PID {old_pid}")

    # 新 PID 出現とヘルス回復を待機
    new_pid: Optional[int] = None
    deadline = t_kill + 30.0
    while time.monotonic() < deadline:
        cur = env.engine_pids()
        candidates = [p for p in cur if p != old_pid]
        if candidates:
            new_pid = candidates[0]
            break
        time.sleep(0.15)

    healed, _ = mgmt.wait_health_engine(timeout_sec=30.0)
    recovery_sec = round(time.monotonic() - t_kill, 2)

    # 旧接続が切断されていることを確認
    old_disconnected = False
    try:
        active.send_cmd("NOOP")
    except (OSError, ConnectionError):
        old_disconnected = True
    finally:
        active.close()

    # 新規 FTPS ログイン・LIST・小ファイル STOR/RETR 復旧確認
    recovered_ops = False
    if new_pid is not None and healed:
        c = RawFtpsClient(host, port, timeout=15.0)
        try:
            c.connect()
            c.login_ftps(user, password)
            r_list, _ = c.list_dir("/")
            r_stor, sha_up = c.stor_bytes_deterministic("/pt004_recovered.bin", 8192, seed_byte=0xAA)
            r_retr, sha_dn, n = c.retr_stream_sha256("/pt004_recovered.bin")
            recovered_ops = (
                r_list.startswith("226")
                and r_stor.startswith("226")
                and r_retr.startswith("226")
                and n == 8192
                and sha_up == sha_dn
            )
            if not recovered_ops:
                failures.append(f"post-recovery ops abnormal: list={r_list} stor={r_stor} retr={r_retr}")
        except Exception as ex:
            failures.append(f"post-recovery FTPS failed: {ex}")
        finally:
            c.close(send_quit=True)
    else:
        failures.append(f"recovery timeout: new_pid={new_pid} healed={healed}")

    leftover_tmp = _count_temp_part_files(env.mount_root)
    mem = sampler.stop()
    if leftover_tmp != 0:
        failures.append(f"leftover temp files after crash: {leftover_tmp}")

    ok = (not failures and new_pid is not None and new_pid != old_pid and healed and old_disconnected and recovered_ops)
    actual = (
        f"PID {old_pid}->{new_pid}, 復旧={recovery_sec}s, "
        f"旧接続切断={old_disconnected}, 復旧後転送={recovered_ops}, 残存tmp={leftover_tmp}"
    )
    return TestResult(
        "PT-004",
        "Rust Engine 強制終了からの自動回復",
        "自動再起動(PID変化)・旧接続切断・新規転送復旧・残存tmp=0",
        actual,
        "PASS" if ok else "FAIL",
        {
            "old_pid": old_pid,
            "new_pid": new_pid,
            "recovery_sec": recovery_sec,
            "health_recovered": healed,
            "old_connection_dropped": old_disconnected,
            "recovered_ops_ok": recovered_ops,
            "leftover_temp_files": leftover_tmp,
            "memory": mem,
            "failures": failures,
        },
    )

