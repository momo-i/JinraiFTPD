//! ============================================================================
//! ファイル名 : handles.rs
//! 機能概要   : SFTP ハンドル管理型・OpenFlags/帯域制限マッピング・切断時クリーンアップ
//! 作成者     : momo-i
//! 作成日     : 2026-12-27
//! 更新日     : 2026-12-27
//! ============================================================================

use std::collections::{HashMap, VecDeque};
use std::net::SocketAddr;
use std::sync::atomic::Ordering;
use std::sync::Arc;
use std::time::Duration;

use russh_sftp::protocol::OpenFlags;
use tokio::sync::Mutex;
use tracing::warn;

use crate::ipc::proto::v1::{ListDirectoryResponse, RuntimeLimits, VfsEntry, WriteMode};
use crate::ipc::IpcClient;
use crate::metrics::EngineMetrics;

/// 切断時の未クローズハンドル解放に許容する最大タイムアウト。
const CLEANUP_TIMEOUT: Duration = Duration::from_secs(5);

/// オープン中 SFTP ハンドルの種別および内部状態。
pub enum OpenSftpHandle {
    Dir {
        virtual_path: String,
        stream: Box<tonic::Streaming<ListDirectoryResponse>>,
        buffered: VecDeque<VfsEntry>,
        stream_finished: bool,
    },
    Read {
        read_handle: String,
        virtual_path: String,
        bytes_sent: u64,
    },
    Write {
        write_handle: String,
        virtual_path: String,
        bytes_written: u64,
        max_end_offset: u64,
    },
    ReadWrite {
        read_handle: Option<String>,
        write_handle: String,
        virtual_path: String,
        bytes_sent: u64,
        bytes_written: u64,
        max_end_offset: u64,
    },
}

/// 認証済み SFTP ユーザーセッション情報。
#[derive(Clone, Debug)]
pub struct SftpSessionInfo {
    pub session_token: String,
    pub username: String,
    pub home_virtual_path: String,
    pub user_bandwidth_limit_bps: u64,
    pub peer_addr: SocketAddr,
    pub key_exchange_algorithm: String,
    pub is_post_quantum_kex: bool,
}

/// SFTP ハンドルテーブルの共有型エイリアス。
pub type SftpHandleTable = Arc<Mutex<HashMap<String, OpenSftpHandle>>>;

/// [map_open_flags_to_write_mode] SFTP `OpenFlags` を gRPC `WriteMode` と `require_existing` フラグへ変換します。
///
/// # 引数
/// * `flags` - SFTP `OpenFlags`
///
/// # 戻り値
/// `(WriteMode, require_existing)` のタプル
///
/// # 注意点
/// `CREATE | EXCLUDE` は `CreateNew`、`APPEND` は `Append`、`TRUNCATE` は `Overwrite`、その他は `PartialWrite` に写像します。
pub fn map_open_flags_to_write_mode(flags: OpenFlags) -> (WriteMode, bool) {
    let has_create = flags.contains(OpenFlags::CREATE);
    if has_create && flags.contains(OpenFlags::EXCLUDE) {
        (WriteMode::CreateNew, false)
    } else if flags.contains(OpenFlags::APPEND) {
        (WriteMode::Append, !has_create)
    } else if flags.contains(OpenFlags::TRUNCATE) {
        (WriteMode::Overwrite, !has_create)
    } else {
        (WriteMode::PartialWrite, !has_create)
    }
}

/// [effective_bandwidth_bps] サーバー全体上限とユーザー個別上限から実効帯域制限（bps）を算出します。
///
/// # 引数
/// * `limits` - 最新のランタイム制限設定
/// * `session` - 認証済み SFTP セッション情報
///
/// # 戻り値
/// `(download_bps, upload_bps)` のタプル（`0` は無制限）
///
/// # 注意点
/// グローバル上限とユーザー上限の両方が正の場合は小さい方を採用します。
pub fn effective_bandwidth_bps(limits: &RuntimeLimits, session: &SftpSessionInfo) -> (u64, u64) {
    let user_bps = session.user_bandwidth_limit_bps;
    let global_dl = if limits.global_download_speed_limit_kbps > 0 {
        u64::from(limits.global_download_speed_limit_kbps).saturating_mul(1024)
    } else {
        limits.global_bandwidth_limit_bps
    };
    let global_ul = if limits.global_upload_speed_limit_kbps > 0 {
        u64::from(limits.global_upload_speed_limit_kbps).saturating_mul(1024)
    } else {
        limits.global_bandwidth_limit_bps
    };
    (
        min_nonzero(global_dl, user_bps),
        min_nonzero(global_ul, user_bps),
    )
}

/// [min_nonzero] 0 を無制限とみなし、2 つの帯域上限のうち厳しい方を返します。
///
/// # 引数
/// * `a` - 上限値 A（0 は無制限）
/// * `b` - 上限値 B（0 は無制限）
///
/// # 戻り値
/// 実効上限値（両方 0 の場合は 0）
///
/// # 注意点
/// 特になし。
pub fn min_nonzero(a: u64, b: u64) -> u64 {
    match (a, b) {
        (0, v) | (v, 0) => v,
        (x, y) => x.min(y),
    }
}

/// [cleanup_unclosed_handles] SFTP チャネル終了時に残存している未クローズハンドルを IPC 経由で確実に解放します。
///
/// # 引数
/// * `handles` - 共有ハンドルテーブル
/// * `ipc` - gRPC IPC クライアント
/// * `session_token` - セッショントークン
/// * `metrics` - アクティブ転送数メトリクス
///
/// # 注意点
/// 未クローズの書き込みハンドルは必ず `AbortWrite` で破棄し、読み取りハンドルは `CloseRead(completed=false)` で解放します。
pub async fn cleanup_unclosed_handles(
    handles: &SftpHandleTable,
    ipc: &IpcClient,
    session_token: &str,
    metrics: &EngineMetrics,
) {
    let remaining: Vec<(String, OpenSftpHandle)> = {
        let mut guard = handles.lock().await;
        guard.drain().collect()
    };

    for (id, h) in remaining {
        match h {
            OpenSftpHandle::Dir { .. } => {}
            OpenSftpHandle::Read {
                read_handle,
                bytes_sent,
                ..
            } => {
                metrics.active_transfers.fetch_sub(1, Ordering::Relaxed);
                let _ = tokio::time::timeout(
                    CLEANUP_TIMEOUT,
                    ipc.close_read(
                        session_token.to_string(),
                        read_handle,
                        false,
                        i64::try_from(bytes_sent).unwrap_or(i64::MAX),
                    ),
                )
                .await;
                warn!(handle = %id, "Closed leaked SFTP read handle on disconnect");
            }
            OpenSftpHandle::Write { write_handle, .. } => {
                metrics.active_transfers.fetch_sub(1, Ordering::Relaxed);
                let _ = tokio::time::timeout(
                    CLEANUP_TIMEOUT,
                    ipc.abort_write(
                        session_token.to_string(),
                        write_handle,
                        "SFTP channel disconnected before close",
                    ),
                )
                .await;
                warn!(handle = %id, "Aborted leaked SFTP write handle on disconnect");
            }
            OpenSftpHandle::ReadWrite {
                read_handle,
                write_handle,
                bytes_sent,
                ..
            } => {
                metrics.active_transfers.fetch_sub(1, Ordering::Relaxed);
                if let Some(rh) = read_handle {
                    let _ = tokio::time::timeout(
                        CLEANUP_TIMEOUT,
                        ipc.close_read(
                            session_token.to_string(),
                            rh,
                            false,
                            i64::try_from(bytes_sent).unwrap_or(i64::MAX),
                        ),
                    )
                    .await;
                }
                let _ = tokio::time::timeout(
                    CLEANUP_TIMEOUT,
                    ipc.abort_write(
                        session_token.to_string(),
                        write_handle,
                        "SFTP channel disconnected before close",
                    ),
                )
                .await;
                warn!(handle = %id, "Aborted leaked SFTP read-write handle on disconnect");
            }
        }
    }
}
