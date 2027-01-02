//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : エンジンの接続数・転送量メトリクス集計およびホストへの定期報告機能
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2027-01-02
//! ============================================================================

use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::Arc;
use std::time::Duration;
use tokio_util::sync::CancellationToken;

use crate::ipc::proto::v1::ReportEngineStatusRequest;
use crate::ipc::IpcClient;

/// エンジンプロセスのメモリ常駐サイズ・累計 CPU 時間・PID の採取結果。
#[derive(Debug, Clone, Copy, Default)]
pub struct ProcessResourceSample {
    pub memory_rss_bytes: u64,
    pub process_cpu_time_ms: u64,
    pub process_pid: u32,
}

/// [collect_process_metrics] 現在のエンジンプロセスの RSS メモリ・累計 CPU 時間(ms)・PID を採取します。
///
/// # 戻り値
/// プラットフォーム標準 API (`/proc` または Win32 API) から取得した `ProcessResourceSample`。
///
/// # 注意点
/// 取得に失敗した項目は 0 として返却し、パニックを発生させません。外部クレートは使用しません。
#[cfg(target_os = "windows")]
pub fn collect_process_metrics() -> ProcessResourceSample {
    #[repr(C)]
    #[derive(Clone, Copy, Default)]
    struct FileTime {
        low_date_time: u32,
        high_date_time: u32,
    }

    #[repr(C)]
    #[derive(Clone, Copy, Default)]
    struct ProcessMemoryCounters {
        cb: u32,
        page_fault_count: u32,
        peak_working_set_size: usize,
        working_set_size: usize,
        quota_peak_paged_pool_usage: usize,
        quota_paged_pool_usage: usize,
        quota_peak_non_paged_pool_usage: usize,
        quota_non_paged_pool_usage: usize,
        pagefile_usage: usize,
        peak_pagefile_usage: usize,
    }

    #[link(name = "kernel32")]
    extern "system" {
        fn GetCurrentProcess() -> *mut core::ffi::c_void;
        fn GetProcessTimes(
            process: *mut core::ffi::c_void,
            creation_time: *mut FileTime,
            exit_time: *mut FileTime,
            kernel_time: *mut FileTime,
            user_time: *mut FileTime,
        ) -> i32;
        fn K32GetProcessMemoryInfo(
            process: *mut core::ffi::c_void,
            ppsmem_counters: *mut ProcessMemoryCounters,
            cb: u32,
        ) -> i32;
    }

    let process_pid = std::process::id();
    let mut memory_rss_bytes = 0u64;
    let mut process_cpu_time_ms = 0u64;

    // SAFETY: GetCurrentProcess は常に有効な疑似ハンドルを返し、構造体はすべて初期化済みでサイズを指定している。
    unsafe {
        let handle = GetCurrentProcess();

        let mut counters = ProcessMemoryCounters {
            cb: std::mem::size_of::<ProcessMemoryCounters>() as u32,
            ..ProcessMemoryCounters::default()
        };
        if K32GetProcessMemoryInfo(handle, &mut counters, counters.cb) != 0 {
            memory_rss_bytes = counters.working_set_size as u64;
        }

        let mut creation = FileTime::default();
        let mut exit = FileTime::default();
        let mut kernel = FileTime::default();
        let mut user = FileTime::default();
        if GetProcessTimes(handle, &mut creation, &mut exit, &mut kernel, &mut user) != 0 {
            let kernel_100ns =
                ((kernel.high_date_time as u64) << 32) | (kernel.low_date_time as u64);
            let user_100ns = ((user.high_date_time as u64) << 32) | (user.low_date_time as u64);
            process_cpu_time_ms = kernel_100ns.saturating_add(user_100ns) / 10_000;
        }
    }

    ProcessResourceSample {
        memory_rss_bytes,
        process_cpu_time_ms,
        process_pid,
    }
}

/// [collect_process_metrics] Linux の `/proc/self/status` および `/proc/self/stat` からプロセスの RSS・累計 CPU 時間(ms)・PID を採取します。
///
/// # 戻り値
/// 採取できた範囲の値を格納した `ProcessResourceSample`。
///
/// # 注意点
/// ファイル読込または解析に失敗した項目は 0 とし、パニックを発生させません。
#[cfg(target_os = "linux")]
pub fn collect_process_metrics() -> ProcessResourceSample {
    extern "C" {
        fn sysconf(name: i32) -> i64;
    }
    const SC_CLK_TCK: i32 = 2;

    let process_pid = std::process::id();
    let mut memory_rss_bytes = 0u64;
    let mut process_cpu_time_ms = 0u64;

    if let Ok(status) = std::fs::read_to_string("/proc/self/status") {
        for line in status.lines() {
            if let Some(rest) = line.strip_prefix("VmRSS:") {
                if let Some(kb_str) = rest.split_whitespace().next() {
                    if let Ok(kb) = kb_str.parse::<u64>() {
                        memory_rss_bytes = kb.saturating_mul(1024);
                    }
                }
                break;
            }
        }
    }

    if let Ok(stat) = std::fs::read_to_string("/proc/self/stat") {
        if let Some(close_idx) = stat.rfind(')') {
            let fields: Vec<&str> = stat[close_idx + 1..].split_whitespace().collect();
            // ')' 直後の 1 番目が state (index 0)、utime が index 11、stime が index 12。
            if let (Some(utime_s), Some(stime_s)) = (fields.get(11), fields.get(12)) {
                if let (Ok(utime), Ok(stime)) = (utime_s.parse::<u64>(), stime_s.parse::<u64>()) {
                    // SAFETY: sysconf(_SC_CLK_TCK) はプロセス全体の定数を読み取るのみで副作用はない。
                    let raw_ticks = unsafe { sysconf(SC_CLK_TCK) };
                    let clk_tck = if raw_ticks > 0 { raw_ticks as u64 } else { 100 };
                    let total_ticks = utime.saturating_add(stime);
                    process_cpu_time_ms = total_ticks.saturating_mul(1000) / clk_tck;
                }
            }
        }
    }

    ProcessResourceSample {
        memory_rss_bytes,
        process_cpu_time_ms,
        process_pid,
    }
}

/// [collect_process_metrics] Windows / Linux 以外のプラットフォーム向けフォールバック実装。
#[cfg(not(any(target_os = "windows", target_os = "linux")))]
pub fn collect_process_metrics() -> ProcessResourceSample {
    ProcessResourceSample {
        memory_rss_bytes: 0,
        process_cpu_time_ms: 0,
        process_pid: std::process::id(),
    }
}

#[derive(Debug, Default)]
pub struct EngineMetrics {
    pub active_connections: AtomicU64,
    pub active_transfers: AtomicU64,
    pub bytes_sent_total: AtomicU64,
    pub bytes_received_total: AtomicU64,
}

impl EngineMetrics {
    /// [snapshot_active_connections] 現在のアクティブ接続数のスナップショットを取得します。
    ///
    /// # 戻り値
    /// 現在のアクティブ接続数（`u64`）を返します。
    ///
    /// # 注意点
    /// `Ordering::Relaxed` によるアトミック読み込みを行います。
    pub fn snapshot_active_connections(&self) -> u64 {
        self.active_connections.load(Ordering::Relaxed)
    }

    /// [spawn_reporter] 2 秒間隔でホストへエンジンステータス（メトリクス）を報告するバックグラウンドタスクを起動します。
    ///
    /// # 引数
    /// * `ipc` - 報告送信に使用する IPC クライアント
    /// * `active_config_generation` - 現在適用中の設定世代番号
    /// * `shutdown` - 報告ループを停止するためのキャンセルトークン
    ///
    /// # 戻り値
    /// 起動された Tokio タスクの `JoinHandle<()>` を返します。
    ///
    /// # 注意点
    /// `shutdown` がキャンセルされると即座にループを終了します。RPC 送信エラーは無視して次回周期まで継続します。
    pub fn spawn_reporter(
        self: Arc<Self>,
        ipc: IpcClient,
        active_config_generation: u64,
        shutdown: CancellationToken,
    ) -> tokio::task::JoinHandle<()> {
        tokio::spawn(async move {
            let mut interval = tokio::time::interval(Duration::from_secs(2));
            loop {
                tokio::select! {
                    _ = shutdown.cancelled() => break,
                    _ = interval.tick() => {
                        let sample = collect_process_metrics();
                        let mut client = ipc.client();
                        let _ = client.report_engine_status(ReportEngineStatusRequest {
                            engine_id: ipc.engine_id.clone(),
                            active_config_generation,
                            active_connections: self.active_connections.load(Ordering::Relaxed) as u32,
                            active_transfers: self.active_transfers.load(Ordering::Relaxed) as u32,
                            bytes_sent_total: self.bytes_sent_total.load(Ordering::Relaxed),
                            bytes_received_total: self.bytes_received_total.load(Ordering::Relaxed),
                            memory_rss_bytes: sample.memory_rss_bytes,
                            reported_at: None,
                            process_cpu_time_ms: sample.process_cpu_time_ms,
                            process_pid: sample.process_pid,
                        }).await;
                    }
                }
            }
        })
    }
}

#[cfg(test)]
mod tests {
    use super::collect_process_metrics;

    #[test]
    fn collect_process_metrics_returns_current_pid_and_rss() {
        let sample = collect_process_metrics();
        assert_eq!(sample.process_pid, std::process::id());
        #[cfg(any(target_os = "windows", target_os = "linux"))]
        assert!(sample.memory_rss_bytes > 0);
    }
}
