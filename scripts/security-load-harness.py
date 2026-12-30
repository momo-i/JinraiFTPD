#!/usr/bin/env python3
# ============================================================================
# ファイル名 : security-load-harness.py
# 機能概要   : JinraiFTPD 実プロセス向け統合セキュリティ攻撃シナリオ・負荷・障害回復試験ハーネス
# 作成者     : momo-i
# 作成日     : 2026-12-30
# 更新日     : 2026-12-30
# ============================================================================

from __future__ import annotations

import argparse
import json
import os
import sys
import time
from pathlib import Path

from harness import TestResult
from harness.load_suite import (
    run_pt001_concurrency,
    run_pt002_parallel_transfers,
    run_pt003_slow_read,
    run_pt004_engine_crash_recovery,
    run_pt005_sqlite_contention,
)
from harness.mgmt_client import ManagementApiClient
from harness.process_env import HarnessEnvironment
from harness.security_suite import run_security_suite


def _default_host_exe() -> Path:
    repo_root = Path(__file__).resolve().parent.parent
    exe = "JinraiFTPD.Host.exe" if os.name == "nt" else "JinraiFTPD.Host"
    return repo_root / "src" / "JinraiFTPD.Host" / "bin" / "Release" / "net10.0" / exe


def _default_engine_exe() -> Path:
    repo_root = Path(__file__).resolve().parent.parent
    exe = "jinraiftpd-engine.exe" if os.name == "nt" else "jinraiftpd-engine"
    return repo_root / "rust" / "jinraiftpd-engine" / "target" / "release" / exe


def _print_summary(results: list[TestResult]) -> None:
    print("\n" + "=" * 92)
    print(f"{'ID':<8} {'STATUS':<7} {'項目':<36} 結果要約")
    print("-" * 92)
    for r in results:
        print(f"{r.test_id:<8} {r.status:<7} {r.name:<36} {r.actual}")
    print("=" * 92)
    passed = sum(1 for r in results if r.status == "PASS")
    failed = sum(1 for r in results if r.status == "FAIL")
    skipped = sum(1 for r in results if r.status == "SKIP")
    print(f"SUMMARY: PASS={passed} FAIL={failed} SKIP={skipped} TOTAL={len(results)}")


def _parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="JinraiFTPD 実プロセス向け統合セキュリティ & 負荷試験ハーネス (Python 標準ライブラリのみ)"
    )
    parser.add_argument("--mode", choices=["local-full", "remote-safe"], default="local-full")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--ftp-port", type=int, default=21)
    parser.add_argument("--mgmt-port", type=int, default=8443)
    parser.add_argument("--ftp-user", default="")
    parser.add_argument("--ftp-pass", default="")
    parser.add_argument("--test-dir", default="/")
    parser.add_argument("--concurrency", type=int, default=200)
    parser.add_argument("--transfer-workers", type=int, default=10)
    parser.add_argument("--transfer-size-mb", type=int, default=10)
    parser.add_argument("--json-out", default="")
    parser.add_argument("--host-exe", default=str(_default_host_exe()))
    parser.add_argument("--engine-exe", default=str(_default_engine_exe()))
    args = parser.parse_args()
    if not (1 <= args.concurrency <= 2000):
        parser.error("--concurrency は 1〜2000 の範囲で指定してください。")
    if not (1 <= args.transfer_workers <= 100):
        parser.error("--transfer-workers は 1〜100 の範囲で指定してください。")
    if not (1 <= args.transfer_size_mb <= 500):
        parser.error("--transfer-size-mb は 1〜500 の範囲で指定してください。")
    return args


def _run_local_full(args: argparse.Namespace) -> list[TestResult]:
    host_exe = Path(args.host_exe)
    engine_exe = Path(args.engine_exe)
    if not host_exe.exists():
        raise FileNotFoundError(f"Host バイナリが見つかりません: {host_exe}")
    if not engine_exe.exists():
        raise FileNotFoundError(f"Rust エンジンバイナリが見つかりません: {engine_exe}")

    pasv_needed = max(300, args.transfer_workers * 6 + 100)
    results: list[TestResult] = []
    with HarnessEnvironment(host_exe, engine_exe, pasv_count=pasv_needed) as env:
        print(
            f"[harness] local-full 起動: data={env.data_dir} "
            f"ftp={env.ftp_port} mgmt={env.mgmt_port} pasv={env.pasv_min}-{env.pasv_max}"
        )
        mgmt = ManagementApiClient("127.0.0.1", env.mgmt_port)
        try:
            health = mgmt.wait_ready(timeout_sec=35.0)
            print(f"[harness] Host/Engine 準備完了: {health}")
            token = env.read_bootstrap_token(timeout_sec=20.0)
            admin_user = "harness_super"
            admin_pass = "HarnessSuper!2026#Aa"
            mgmt.bootstrap_and_login(token, admin_user, admin_pass)

            op_user, op_pass = "harness_op", "HarnessOp!2026#Aa"
            aud_user, aud_pass = "harness_aud", "HarnessAud!2026#Aa"
            lock_admin_user, lock_admin_pass = "harness_lock_admin", "HarnessLock!2026#Aa"
            mgmt.create_admin_user(op_user, op_pass, "Operator")
            mgmt.create_admin_user(aud_user, aud_pass, "Auditor")
            mgmt.create_admin_user(lock_admin_user, lock_admin_pass, "Operator")

            op_token, _ = mgmt.login_with_password(op_user, op_pass)
            aud_token, _ = mgmt.login_with_password(aud_user, aud_pass)

            mgmt.create_mount("/", str(env.mount_root))
            ftp_user, ftp_pass = "harness_ftp", "HarnessFtp!2026#Aa"
            lock_ftp_user, lock_ftp_pass = "harness_lock_ftp", "HarnessLockFtp!2026#Aa"
            u_main = mgmt.create_ftp_user(ftp_user, ftp_pass, "/")
            u_lock = mgmt.create_ftp_user(lock_ftp_user, lock_ftp_pass, "/")
            mgmt.create_acl("/", str(u_main["id"]), 63)
            mgmt.create_acl("/", str(u_lock["id"]), 63)

            # テスト前の基本設定（同時接続・ロックアウト・IPブロック）を準備
            mgmt.update_settings(lambda s: s.update({
                "maxConnections": max(args.concurrency + 200, 500),
                "maxNormalUsers": max(args.concurrency + 200, 500),
                "maxConnectionsPerIp": max(args.concurrency + 200, 500),
                "adminLockoutEnabled": True,
                "adminMaxFailedAttempts": 5,
                "ftpLockoutEnabled": True,
                "ftpMaxFailedAttempts": 5,
                "autoIpBlockEnabled": True,
                "autoIpBlockMaxFailures": 10,
                "requireProtP": True,
                "allowPlaintextFtp": False,
                "plainFtpEnabled": False,
                "explicitFtpsEnabled": True,
                "explicitFtpsPort": env.ftp_port,
            }))
            time.sleep(0.6)

            print("[harness] セキュリティ攻撃シナリオ実行中 (ST-001/002/004/005/CT-001/ST-007/ST-008)...")
            results.extend(run_security_suite(
                host="127.0.0.1",
                ftp_port=env.ftp_port,
                ftp_user=ftp_user,
                ftp_pass=ftp_pass,
                test_dir="/",
                mode="local-full",
                mgmt=mgmt,
                mount_root=env.mount_root,
                outside_secret_file=env.outside_secret_file,
                operator_token=op_token,
                auditor_token=aud_token,
                lock_ftp_user=lock_ftp_user,
                lock_admin_user=lock_admin_user,
                lock_admin_pass=lock_admin_pass,
            ))

            print(f"[harness] PT-001 実行中 ({args.concurrency} 同時制御接続)...")
            results.append(run_pt001_concurrency(
                host="127.0.0.1",
                port=env.ftp_port,
                user=ftp_user,
                password=ftp_pass,
                concurrency=args.concurrency,
                env=env,
                mgmt=mgmt,
            ))

            print(f"[harness] PT-002 実行中 ({args.transfer_workers} 並列 x {args.transfer_size_mb} MB)...")
            results.append(run_pt002_parallel_transfers(
                host="127.0.0.1",
                port=env.ftp_port,
                user=ftp_user,
                password=ftp_pass,
                workers=args.transfer_workers,
                size_mb=args.transfer_size_mb,
                test_dir="/",
                env=env,
            ))

            print("[harness] PT-003 実行中 (Slow Read バックプレッシャー)...")
            results.append(run_pt003_slow_read(
                host="127.0.0.1",
                port=env.ftp_port,
                user=ftp_user,
                password=ftp_pass,
                env=env,
            ))

            print("[harness] PT-005 実行中 (管理 API & SQLite WAL 競合 200 req)...")
            results.append(run_pt005_sqlite_contention(
                host="127.0.0.1",
                port=env.ftp_port,
                user=ftp_user,
                password=ftp_pass,
                env=env,
                mgmt=mgmt,
                total_requests=200,
            ))

            print("[harness] PT-004 実行中 (Rust Engine 強制終了からの自動回復)...")
            results.append(run_pt004_engine_crash_recovery(
                host="127.0.0.1",
                port=env.ftp_port,
                user=ftp_user,
                password=ftp_pass,
                env=env,
                mgmt=mgmt,
            ))
        except Exception:
            print("[harness] 異常発生時の Host ログ末尾:\n" + env.tail_host_logs(), file=sys.stderr)
            raise
    return results


def _run_remote_safe(args: argparse.Namespace) -> list[TestResult]:
    if not args.ftp_user or not args.ftp_pass:
        raise ValueError("remote-safe モードでは --ftp-user と --ftp-pass が必須です。")
    safe_workers = min(args.transfer_workers, 3)
    safe_size_mb = min(args.transfer_size_mb, 2)
    print(
        f"[harness] remote-safe (非破壊モード) 実行: host={args.host} ftp={args.ftp_port} "
        f"test_dir={args.test_dir} workers={safe_workers} size={safe_size_mb}MB"
    )
    results = run_security_suite(
        host=args.host,
        ftp_port=args.ftp_port,
        ftp_user=args.ftp_user,
        ftp_pass=args.ftp_pass,
        test_dir=args.test_dir,
        mode="remote-safe",
    )
    results.append(run_pt002_parallel_transfers(
        host=args.host,
        port=args.ftp_port,
        user=args.ftp_user,
        password=args.ftp_pass,
        workers=safe_workers,
        size_mb=safe_size_mb,
        test_dir=args.test_dir,
        env=None,
    ))
    return results


def main() -> int:
    args = _parse_args()
    results = _run_local_full(args) if args.mode == "local-full" else _run_remote_safe(args)
    _print_summary(results)

    if args.json_out:
        out_path = Path(args.json_out)
        out_path.parent.mkdir(parents=True, exist_ok=True)
        payload = {
            "mode": args.mode,
            "generated_at": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
            "results": [r.to_dict() for r in results],
        }
        out_path.write_text(json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"[harness] JSON レポート出力: {out_path}")

    return 1 if any(r.status == "FAIL" for r in results) else 0


if __name__ == "__main__":
    raise SystemExit(main())

