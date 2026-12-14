//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : ストリーミング形式のダウンロード・アップロード転送処理および帯域幅制限（TokenBucket）
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-11-21
//! ============================================================================

use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Duration, Instant};
use thiserror::Error;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::sync::mpsc;
use tokio_stream::wrappers::ReceiverStream;
use tokio_util::sync::CancellationToken;

use crate::connection::DataStream;
use crate::ipc::error_mapping::{error_code_from_i32, error_code_to_ftp_reply};
use crate::ipc::proto::v1::{
    AbortWriteRequest, CloseReadRequest, CommitWriteRequest, ErrorCode, OpenReadRequest,
    OpenWriteRequest, ReadFileRequest, VfsEntry, WriteFileRequest, WriteMode,
};
use crate::ipc::IpcClient;

pub const DEFAULT_CHUNK_SIZE_BYTES: usize = 131_072;

#[derive(Debug, Error)]
pub enum TransferError {
    #[error("transfer cancelled")]
    Cancelled,
    #[error("IPC failure: {0}")]
    Ipc(String),
    #[error("data socket I/O error: {0}")]
    Io(String),
    #[error("remote error ({0}): {1}")]
    FtpError(u16, &'static str),
}

pub struct TokenBucket {
    rate_bps: u64,
    available: f64,
    last_refill: Instant,
}

impl TokenBucket {
    /// [new] 指定された帯域幅上限（bps）でトークンバケットを初期化します。
    ///
    /// # 引数
    /// * `rate_bps` - 1 秒あたりの許容バイト数（`0` の場合は無制限）
    ///
    /// # 戻り値
    /// 初期化された `TokenBucket` を返します。
    ///
    /// # 注意点
    /// 特になし。
    pub fn new(rate_bps: u64) -> Self {
        Self {
            rate_bps,
            available: rate_bps as f64,
            last_refill: Instant::now(),
        }
    }

    /// [consume] 指定バイト数分の送信・受信トークンを消費し、不足時は補充まで非同期待機します。
    ///
    /// # 引数
    /// * `bytes` - 消費するバイト数
    /// * `cancel` - 待機中に転送を中断するためのキャンセルトークン
    ///
    /// # 戻り値
    /// トークンを確保できた場合は `Ok(())`、キャンセルされた場合は `Err(TransferError::Cancelled)` を返します。
    ///
    /// # 注意点
    /// `rate_bps == 0` または `bytes == 0` の場合は待機せず即座に `Ok(())` を返します。
    pub async fn consume(
        &mut self,
        bytes: usize,
        cancel: &CancellationToken,
    ) -> Result<(), TransferError> {
        if self.rate_bps == 0 || bytes == 0 {
            return Ok(());
        }

        let needed = bytes as f64;
        loop {
            if cancel.is_cancelled() {
                return Err(TransferError::Cancelled);
            }

            let now = Instant::now();
            let elapsed = now.duration_since(self.last_refill).as_secs_f64();
            self.last_refill = now;
            self.available =
                (self.available + elapsed * (self.rate_bps as f64)).min(self.rate_bps as f64);

            if self.available >= needed {
                self.available -= needed;
                return Ok(());
            }

            let deficit = needed - self.available;
            let wait_secs = deficit / (self.rate_bps as f64);
            let wait_dur = Duration::from_secs_f64(wait_secs.max(0.005));

            tokio::select! {
                _ = cancel.cancelled() => return Err(TransferError::Cancelled),
                _ = tokio::time::sleep(wait_dur) => {}
            }
        }
    }
}

pub struct TransferRequestContext {
    pub session_token: String,
    pub transfer_id: String,
    pub current_virtual_cwd: String,
    pub target_path: String,
    pub chunk_size_bytes: usize,
    pub bandwidth_limit_bps: u64,
}

/// [execute_download] ホスト IPC からファイルを読み取り、帯域制限を適用しつつデータチャネルへダウンロード転送を実行します。
///
/// # 引数
/// * `ipc` - ホスト通信用 IPC クライアント
/// * `ctx` - 転送コンテキスト情報（トークン・パス・チャンクサイズ・帯域制限）
/// * `offset` - 読み取り開始オフセット（`REST` 指定時）
/// * `data_stream` - クライアントとのデータチャネルストリーム
/// * `cancel` - 転送中断用のキャンセルトークン
///
/// # 戻り値
/// 転送完了時は送信総バイト数 `Ok(u64)`、エラーまたはキャンセル時は `Err(TransferError)` を返します。
///
/// # 注意点
/// 成功・失敗・キャンセルの別を問わず、終了時に必ず `close_read` RPC を呼び出してリードハンドルを解放します。
pub async fn execute_download(
    ipc: &IpcClient,
    ctx: TransferRequestContext,
    offset: i64,
    mut data_stream: DataStream,
    cancel: CancellationToken,
) -> Result<u64, TransferError> {
    let mut client = ipc.client();
    let open_resp = client
        .open_read(OpenReadRequest {
            engine_id: ipc.engine_id.clone(),
            session_token: ctx.session_token.clone(),
            transfer_id: ctx.transfer_id.clone(),
            current_virtual_cwd: ctx.current_virtual_cwd,
            target_path: ctx.target_path,
            offset,
            length: 0,
        })
        .await
        .map_err(|e| TransferError::Ipc(e.to_string()))?
        .into_inner();

    let open_code = open_resp
        .status
        .as_ref()
        .map(|s| error_code_from_i32(s.code))
        .unwrap_or(ErrorCode::InternalError);
    if open_code != ErrorCode::Ok {
        let (code, msg) = error_code_to_ftp_reply(open_code);
        return Err(TransferError::FtpError(code, msg));
    }

    let read_handle = open_resp.read_handle;
    let mut bytes_sent: u64 = 0;
    let mut bucket = TokenBucket::new(ctx.bandwidth_limit_bps);

    let transfer_result: Result<(), TransferError> = async {
        let mut stream = client
            .read_file(ReadFileRequest {
                engine_id: ipc.engine_id.clone(),
                read_handle: read_handle.clone(),
                chunk_size_bytes: ctx.chunk_size_bytes as u32,
                session_token: ctx.session_token.clone(),
            })
            .await
            .map_err(|e| TransferError::Ipc(e.to_string()))?
            .into_inner();

        loop {
            let chunk_opt = tokio::select! {
                _ = cancel.cancelled() => return Err(TransferError::Cancelled),
                res = stream.message() => res.map_err(|e| TransferError::Ipc(e.to_string()))?,
            };

            let Some(chunk) = chunk_opt else {
                break;
            };

            let chunk_code = chunk
                .status
                .as_ref()
                .map(|s| error_code_from_i32(s.code))
                .unwrap_or(ErrorCode::InternalError);
            if chunk_code != ErrorCode::Ok {
                let (code, msg) = error_code_to_ftp_reply(chunk_code);
                return Err(TransferError::FtpError(code, msg));
            }

            if !chunk.data.is_empty() {
                bucket.consume(chunk.data.len(), &cancel).await?;
                tokio::select! {
                    _ = cancel.cancelled() => return Err(TransferError::Cancelled),
                    res = data_stream.write_all(&chunk.data) => {
                        res.map_err(|e| TransferError::Io(e.to_string()))?;
                    }
                }
                bytes_sent += chunk.data.len() as u64;
            }

            if chunk.is_eof {
                break;
            }
        }

        let _ = data_stream.shutdown().await;
        Ok(())
    }
    .await;

    // Always execute CloseRead regardless of success, failure, or cancellation
    let _ = client
        .close_read(CloseReadRequest {
            engine_id: ipc.engine_id.clone(),
            read_handle,
            completed: transfer_result.is_ok(),
            bytes_sent: bytes_sent as i64,
            session_token: ctx.session_token,
        })
        .await;

    transfer_result.map(|()| bytes_sent)
}

/// [execute_upload] データチャネルからデータを受信し、ホスト IPC へストリーミング書き込み・コミットを実行します。
///
/// # 引数
/// * `ipc` - ホスト通信用 IPC クライアント
/// * `ctx` - 転送コンテキスト情報（トークン・パス・チャンクサイズ・帯域制限）
/// * `mode` - 書き込みモード（新規作成・上書き・追記等）
/// * `resume_offset` - 再開オフセット（`REST` 指定時）
/// * `data_stream` - クライアントとのデータチャネルストリーム
/// * `cancel` - 転送中断用のキャンセルトークン
///
/// # 戻り値
/// コミット成功時は作成・更新された `Ok(VfsEntry)`、エラーまたはキャンセル時は `Err(TransferError)` を返します。
///
/// # 注意点
/// チャンクサイズは 64KiB〜256KiB にクランプされます。受信または書き込み失敗時は必ず `abort_write` RPC で一時データを破棄します。
pub async fn execute_upload(
    ipc: &IpcClient,
    ctx: TransferRequestContext,
    mode: WriteMode,
    resume_offset: i64,
    mut data_stream: DataStream,
    cancel: CancellationToken,
) -> Result<VfsEntry, TransferError> {
    let mut client = ipc.client();
    let open_resp = client
        .open_write(OpenWriteRequest {
            engine_id: ipc.engine_id.clone(),
            session_token: ctx.session_token.clone(),
            transfer_id: ctx.transfer_id.clone(),
            current_virtual_cwd: ctx.current_virtual_cwd,
            target_path: ctx.target_path,
            mode: mode as i32,
            resume_offset,
        })
        .await
        .map_err(|e| TransferError::Ipc(e.to_string()))?
        .into_inner();

    let open_code = open_resp
        .status
        .as_ref()
        .map(|s| error_code_from_i32(s.code))
        .unwrap_or(ErrorCode::InternalError);
    if open_code != ErrorCode::Ok {
        let (code, msg) = error_code_to_ftp_reply(open_code);
        return Err(TransferError::FtpError(code, msg));
    }

    let write_handle = open_resp.write_handle;
    let mut offset = open_resp.initial_offset;
    let chunk_size = ctx.chunk_size_bytes.clamp(65_536, 262_144);
    let mut bucket = TokenBucket::new(ctx.bandwidth_limit_bps);

    let (tx, rx) = mpsc::channel::<WriteFileRequest>(8);
    let write_rpc_fut = client.write_file(ReceiverStream::new(rx));

    let read_loop_res: Result<(), TransferError> = async {
        let mut buf = vec![0u8; chunk_size];
        loop {
            let n = tokio::select! {
                _ = cancel.cancelled() => return Err(TransferError::Cancelled),
                res = data_stream.read(&mut buf) => res.map_err(|e| TransferError::Io(e.to_string()))?,
            };

            if n == 0 {
                break;
            }

            bucket.consume(n, &cancel).await?;

            let req = WriteFileRequest {
                engine_id: ipc.engine_id.clone(),
                write_handle: write_handle.clone(),
                offset,
                data: buf[..n].to_vec(),
                session_token: ctx.session_token.clone(),
            };

            tx.send(req)
                .await
                .map_err(|_| TransferError::Ipc(String::from("WriteFile stream closed")))?;
            offset += n as i64;
        }

        Ok(())
    }
    .await;

    drop(tx);
    let write_resp = write_rpc_fut.await;

    if read_loop_res.is_err() || write_resp.is_err() {
        let _ = client
            .abort_write(AbortWriteRequest {
                engine_id: ipc.engine_id.clone(),
                write_handle,
                reason: String::from("Upload aborted or failed"),
                session_token: ctx.session_token,
            })
            .await;

        return match read_loop_res {
            Err(e) => Err(e),
            Ok(()) => Err(TransferError::Ipc(
                write_resp
                    .err()
                    .map(|s| s.to_string())
                    .unwrap_or_else(|| String::from("WriteFile RPC failed")),
            )),
        };
    }

    let idempotency_key = next_idempotency_key(&ctx.transfer_id);
    let commit_resp = client
        .commit_write(CommitWriteRequest {
            engine_id: ipc.engine_id.clone(),
            write_handle,
            idempotency_key,
            expected_total_bytes: offset,
            session_token: ctx.session_token,
        })
        .await
        .map_err(|e| TransferError::Ipc(e.to_string()))?
        .into_inner();

    let commit_code = commit_resp
        .status
        .as_ref()
        .map(|s| error_code_from_i32(s.code))
        .unwrap_or(ErrorCode::InternalError);
    if commit_code != ErrorCode::Ok {
        let (code, msg) = error_code_to_ftp_reply(commit_code);
        return Err(TransferError::FtpError(code, msg));
    }

    let _ = data_stream.flush().await;
    let _ = data_stream.shutdown().await;

    commit_resp
        .entry
        .ok_or(TransferError::Ipc(String::from("Missing committed entry")))
}

static IDEMPOTENCY_SEQ: AtomicU64 = AtomicU64::new(1);

/// [next_idempotency_key] 転送 ID と単調増加シーケンス番号から一意な冪等性キーを生成します。
///
/// # 引数
/// * `transfer_id` - 対象の転送識別子
///
/// # 戻り値
/// `<transfer_id>-<seq>` 形式の冪等性キー文字列を返します。
///
/// # 注意点
/// プロセス内で原子的に採番されます。
fn next_idempotency_key(transfer_id: &str) -> String {
    let seq = IDEMPOTENCY_SEQ.fetch_add(1, Ordering::Relaxed);
    format!("{transfer_id}-{seq}")
}
