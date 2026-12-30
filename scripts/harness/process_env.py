# ============================================================================
# ファイル名 : process_env.py
# 機能概要   : 隔離一時環境管理・空きポート割当・Host/Engine プロセス起動およびメモリ計測ヘルパー
# 作成者     : momo-i
# 作成日     : 2026-12-30
# 更新日     : 2026-12-30
# ============================================================================

from __future__ import annotations

import ctypes
import json
import os
import shutil
import signal
import socket
import subprocess
import tempfile
import threading
import time
from datetime import datetime
from pathlib import Path
from typing import Optional

IS_WINDOWS = os.name == "nt"


def allocate_free_port(host: str = "127.0.0.1") -> int:
    """ローカルで現在未使用の TCP ポート番号を 1 つ取得します。"""
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        s.bind((host, 0))
        return int(s.getsockname()[1])


def allocate_pasv_range(count: int = 300, host: str = "127.0.0.1") -> tuple[int, int]:
    """指定個数の連続空きポート範囲(開始, 終了)を探索して返します。"""
    candidates = [41000, 42000, 43000, 44000, 45000, 46000, 47000, 52000, 54000, 56000]
    for start in candidates:
        end = start + count - 1
        ok = True
        sockets: list[socket.socket] = []
        try:
            for port in (start, start + 1, start + count // 2, end):
                sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
                sock.bind((host, port))
                sockets.append(sock)
        except OSError:
            ok = False
        finally:
            for sock in sockets:
                sock.close()
        if ok:
            return start, end
    raise RuntimeError("連続した空き PASV ポート範囲を確保できませんでした。")


def find_child_engine_pids(host_pid: int, name_hint: str = "jinraiftpd-engine") -> list[int]:
    """指定された Host PID の子プロセスとして稼働中の Rust エンジン PID 一覧を返します。"""
    if IS_WINDOWS:
        return _find_children_windows(host_pid, name_hint)
    return _find_children_linux(host_pid, name_hint)


def _find_children_windows(host_pid: int, name_hint: str) -> list[int]:
    from ctypes import wintypes

    TH32CS_SNAPPROCESS = 0x00000002

    class PROCESSENTRY32W(ctypes.Structure):
        _fields_ = [
            ("dwSize", wintypes.DWORD),
            ("cntUsage", wintypes.DWORD),
            ("th32ProcessID", wintypes.DWORD),
            ("th32DefaultHeapID", ctypes.c_size_t),
            ("th32ModuleID", wintypes.DWORD),
            ("cntThreads", wintypes.DWORD),
            ("th32ParentProcessID", wintypes.DWORD),
            ("pcPriClassBase", ctypes.c_long),
            ("dwFlags", wintypes.DWORD),
            ("szExeFile", wintypes.WCHAR * 260),
        ]

    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    snap = kernel32.CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0)
    if snap == ctypes.c_void_p(-1).value or snap == 0:
        return []
    result: list[int] = []
    try:
        entry = PROCESSENTRY32W()
        entry.dwSize = ctypes.sizeof(PROCESSENTRY32W)
        ok = kernel32.Process32FirstW(snap, ctypes.byref(entry))
        while ok:
            exe = entry.szExeFile.lower()
            if entry.th32ParentProcessID == host_pid and name_hint.lower() in exe:
                result.append(int(entry.th32ProcessID))
            ok = kernel32.Process32NextW(snap, ctypes.byref(entry))
    finally:
        kernel32.CloseHandle(snap)
    return result


def _find_children_linux(host_pid: int, name_hint: str) -> list[int]:
    result: list[int] = []
    proc = Path("/proc")
    if not proc.exists():
        return result
    for child in proc.iterdir():
        if not child.name.isdigit():
            continue
        try:
            stat_text = (child / "stat").read_text(encoding="utf-8", errors="ignore")
            rparen = stat_text.rfind(")")
            comm = stat_text[stat_text.find("(") + 1 : rparen].lower()
            parts = stat_text[rparen + 2 :].split()
            ppid = int(parts[1])
            if ppid == host_pid and name_hint.lower() in comm:
                result.append(int(child.name))
        except (OSError, ValueError, IndexError):
            continue
    return result


def get_process_memory_mb(pid: int) -> Optional[float]:
    """対象 PID の Working Set (Windows) または VmRSS (Linux) を MB 単位で返します。"""
    if pid <= 0:
        return None
    if IS_WINDOWS:
        return _get_mem_windows(pid)
    return _get_mem_linux(pid)


def _get_mem_windows(pid: int) -> Optional[float]:
    from ctypes import wintypes

    PROCESS_QUERY_LIMITED_INFORMATION = 0x1000
    PROCESS_VM_READ = 0x0010

    class PROCESS_MEMORY_COUNTERS(ctypes.Structure):
        _fields_ = [
            ("cb", wintypes.DWORD),
            ("PageFaultCount", wintypes.DWORD),
            ("PeakWorkingSetSize", ctypes.c_size_t),
            ("WorkingSetSize", ctypes.c_size_t),
            ("QuotaPeakPagedPoolUsage", ctypes.c_size_t),
            ("QuotaPagedPoolUsage", ctypes.c_size_t),
            ("QuotaPeakNonPagedPoolUsage", ctypes.c_size_t),
            ("QuotaNonPagedPoolUsage", ctypes.c_size_t),
            ("PagefileUsage", ctypes.c_size_t),
            ("PeakPagefileUsage", ctypes.c_size_t),
        ]

    kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
    psapi = ctypes.WinDLL("psapi", use_last_error=True)
    handle = kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ, False, pid)
    if not handle:
        handle = kernel32.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, False, pid)
    if not handle:
        return None
    try:
        pmc = PROCESS_MEMORY_COUNTERS()
        pmc.cb = ctypes.sizeof(PROCESS_MEMORY_COUNTERS)
        if psapi.GetProcessMemoryInfo(handle, ctypes.byref(pmc), pmc.cb):
            return round(pmc.WorkingSetSize / (1024.0 * 1024.0), 2)
        return None
    finally:
        kernel32.CloseHandle(handle)


def _get_mem_linux(pid: int) -> Optional[float]:
    status_path = Path(f"/proc/{pid}/status")
    try:
        for line in status_path.read_text(encoding="utf-8", errors="ignore").splitlines():
            if line.startswith("VmRSS:"):
                kb = float(line.split()[1])
                return round(kb / 1024.0, 2)
    except (OSError, ValueError, IndexError):
        return None
    return None


def kill_pid_force(pid: int) -> bool:
    """単一プロセス PID を強制終了します。"""
    if pid <= 0:
        return False
    if IS_WINDOWS:
        PROCESS_TERMINATE = 0x0001
        kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        handle = kernel32.OpenProcess(PROCESS_TERMINATE, False, pid)
        if handle:
            try:
                if kernel32.TerminateProcess(handle, 137):
                    return True
            finally:
                kernel32.CloseHandle(handle)
        proc = subprocess.run(
            ["taskkill", "/F", "/PID", str(pid)],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            check=False,
        )
        return proc.returncode == 0
    try:
        os.kill(pid, signal.SIGKILL)
        return True
    except OSError:
        return False


class MemorySampler:
    """バックグラウンドで Host および Engine プロセスのメモリ使用量推移を計測します。"""

    def __init__(self, host_pid: int, interval_sec: float = 0.25) -> None:
        self._host_pid = host_pid
        self._interval_sec = interval_sec
        self._stop = threading.Event()
        self._thread: Optional[threading.Thread] = None
        self.host_samples: list[float] = []
        self.engine_samples: list[float] = []

    def sample_once(self) -> None:
        h = get_process_memory_mb(self._host_pid)
        if h is not None:
            self.host_samples.append(h)
        eng_pids = find_child_engine_pids(self._host_pid)
        if eng_pids:
            total = 0.0
            got = False
            for ep in eng_pids:
                em = get_process_memory_mb(ep)
                if em is not None:
                    total += em
                    got = True
            if got:
                self.engine_samples.append(round(total, 2))

    def start(self) -> None:
        self.sample_once()
        self._stop.clear()
        self._thread = threading.Thread(target=self._loop, daemon=True)
        self._thread.start()

    def _loop(self) -> None:
        while not self._stop.wait(self._interval_sec):
            self.sample_once()

    def stop(self) -> dict[str, dict[str, float]]:
        self._stop.set()
        if self._thread:
            self._thread.join(timeout=2.0)
        self.sample_once()

        def summarize(samples: list[float]) -> dict[str, float]:
            if not samples:
                return {"start_mb": 0.0, "peak_mb": 0.0, "end_mb": 0.0}
            return {
                "start_mb": samples[0],
                "peak_mb": max(samples),
                "end_mb": samples[-1],
            }

        return {
            "host": summarize(self.host_samples),
            "engine": summarize(self.engine_samples),
        }


class HarnessEnvironment:
    """%TEMP% 配下に隔離された JinraiFTPD テストインスタンスのライフサイクルを管理します。"""

    def __init__(self, host_exe: Path, engine_exe: Path, pasv_count: int = 300) -> None:
        self.host_exe = host_exe.resolve()
        self.engine_exe = engine_exe.resolve()
        ts = datetime.now().strftime("%Y%m%d-%H%M%S-%f")
        self.root_dir = Path(tempfile.gettempdir()) / f"jinraiftpd-harness-{ts}"
        self.data_dir = self.root_dir / "data"
        self.log_dir = self.root_dir / "logs"
        self.mount_root = self.root_dir / "mount_root"
        self.outside_dir = self.root_dir / "outside_dir"
        self.outside_secret_file = self.outside_dir / "secret_outside.txt"
        self.ftp_port = allocate_free_port()
        self.implicit_ftps_port = allocate_free_port()
        self.mgmt_port = allocate_free_port()
        while self.mgmt_port in (self.ftp_port, self.implicit_ftps_port):
            self.mgmt_port = allocate_free_port()
        self.pasv_min, self.pasv_max = allocate_pasv_range(count=pasv_count)
        self.host_proc: Optional[subprocess.Popen[bytes]] = None
        self.host_stdout_path = self.root_dir / "host_stdout.log"
        self.host_stderr_path = self.root_dir / "host_stderr.log"
        self._stdout_file = None
        self._stderr_file = None

    def start(self) -> None:
        for d in (self.data_dir, self.log_dir, self.mount_root, self.outside_dir):
            d.mkdir(parents=True, exist_ok=True)
        self.outside_secret_file.write_text("HARNESS_OUTSIDE_SECRET_DO_NOT_LEAK\n", encoding="utf-8")

        port_cfg = {
            "FtpPort": self.ftp_port,
            "ImplicitFtpsPort": self.implicit_ftps_port,
            "ManagementPort": self.mgmt_port,
            "PasvMinPort": self.pasv_min,
            "PasvMaxPort": self.pasv_max,
        }
        (self.data_dir / "server-config.json").write_text(
            json.dumps(port_cfg, indent=2),
            encoding="utf-8",
        )

        env = os.environ.copy()
        env["DOTNET_ENVIRONMENT"] = "Production"
        env["ASPNETCORE_ENVIRONMENT"] = "Production"
        env["Engine__ExecutablePath"] = str(self.engine_exe)
        env["Engine__ExternalManualMode"] = "false"

        self._stdout_file = open(self.host_stdout_path, "wb")
        self._stderr_file = open(self.host_stderr_path, "wb")
        self.host_proc = subprocess.Popen(
            [
                str(self.host_exe),
                "--data-dir",
                str(self.data_dir),
                "--log-dir",
                str(self.log_dir),
            ],
            cwd=str(self.host_exe.parent),
            env=env,
            stdout=self._stdout_file,
            stderr=self._stderr_file,
        )

    def read_bootstrap_token(self, timeout_sec: float = 20.0) -> str:
        token_path = self.data_dir / "bootstrap.token"
        deadline = time.monotonic() + timeout_sec
        while time.monotonic() < deadline:
            if token_path.exists():
                token = token_path.read_text(encoding="utf-8").strip()
                if token:
                    return token
            time.sleep(0.2)
        raise TimeoutError(f"bootstrap.token が生成されませんでした: {token_path}")

    def engine_pids(self) -> list[int]:
        if not self.host_proc:
            return []
        return find_child_engine_pids(self.host_proc.pid)

    def tail_host_logs(self, max_chars: int = 2000) -> str:
        chunks: list[str] = []
        for label, path in (("STDOUT", self.host_stdout_path), ("STDERR", self.host_stderr_path)):
            if path.exists():
                text = path.read_text(encoding="utf-8", errors="replace")
                if text:
                    chunks.append(f"--- {label} ---\n{text[-max_chars:]}")
        return "\n".join(chunks)

    def cleanup(self) -> None:
        if self.host_proc:
            host_pid = self.host_proc.pid
            for ep in find_child_engine_pids(host_pid):
                kill_pid_force(ep)
            try:
                self.host_proc.terminate()
                self.host_proc.wait(timeout=8.0)
            except (subprocess.TimeoutExpired, OSError):
                kill_pid_force(host_pid)
                try:
                    self.host_proc.wait(timeout=5.0)
                except (subprocess.TimeoutExpired, OSError):
                    pass
            # 残存エンジン子プロセスを再掃討
            for ep in find_child_engine_pids(host_pid):
                kill_pid_force(ep)
            self.host_proc = None

        for fh in (self._stdout_file, self._stderr_file):
            if fh:
                try:
                    fh.close()
                except OSError:
                    pass
        self._stdout_file = None
        self._stderr_file = None

        if self.root_dir.exists():
            for _ in range(15):
                try:
                    shutil.rmtree(self.root_dir)
                    break
                except OSError:
                    time.sleep(0.3)

    def __enter__(self) -> HarnessEnvironment:
        self.start()
        return self

    def __exit__(self, exc_type, exc, tb) -> None:
        self.cleanup()

