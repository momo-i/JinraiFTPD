//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : ストリーミング形式のダウンロード・アップロード転送処理および帯域幅制限（TokenBucket）
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-27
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
pub const DEFAULT_DATA_IO_TIMEOUT: Duration = Duration::from_secs(60);
const IPC_CLEANUP_TIMEOUT: Duration = Duration::from_secs(5);

#[derive(Debug, Error)]
pub enum TransferError {
    #[error("transfer cancelled")]
    Cancelled,
    #[error("data transfer timed out")]
    Timeout,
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
    pub data_io_timeout: Duration,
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
    let io_timeout = resolve_io_timeout(ctx.data_io_timeout);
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
                res = tokio::time::timeout(io_timeout, stream.message()) => match res {
                    Ok(Ok(opt)) => opt,
                    Ok(Err(e)) => return Err(TransferError::Ipc(e.to_string())),
                    Err(_) => return Err(TransferError::Timeout),
                },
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
                    res = tokio::time::timeout(io_timeout, data_stream.write_all(&chunk.data)) => match res {
                        Ok(Ok(())) => {}
                        Ok(Err(e)) => return Err(TransferError::Io(e.to_string())),
                        Err(_) => return Err(TransferError::Timeout),
                    },
                }
                bytes_sent += chunk.data.len() as u64;
            }

            if chunk.is_eof {
                break;
            }
        }

        let _ = tokio::time::timeout(IPC_CLEANUP_TIMEOUT, data_stream.shutdown()).await;
        Ok(())
    }
    .await;

    // Always execute CloseRead regardless of success, failure, or cancellation
    let mut close_client = ipc.client();
    let _ = tokio::time::timeout(
        IPC_CLEANUP_TIMEOUT,
        close_client.close_read(CloseReadRequest {
            engine_id: ipc.engine_id.clone(),
            read_handle,
            completed: transfer_result.is_ok(),
            bytes_sent: bytes_sent as i64,
            session_token: ctx.session_token,
        }),
    )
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
            require_existing: false,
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
    let io_timeout = resolve_io_timeout(ctx.data_io_timeout);
    let mut offset = open_resp.initial_offset;
    let chunk_size = ctx.chunk_size_bytes.clamp(65_536, 262_144);
    let mut bucket = TokenBucket::new(ctx.bandwidth_limit_bps);

    // Spawn the gRPC client-streaming WriteFile RPC immediately so `rx` drains
    // concurrently while reading from the FTP data channel (avoids deadlock when
    // payload exceeds the mpsc buffer capacity).
    let (tx, rx) = mpsc::channel::<WriteFileRequest>(8);
    let mut write_client = ipc.client();
    let mut write_task =
        tokio::spawn(async move { write_client.write_file(ReceiverStream::new(rx)).await });

    let read_loop_res: Result<(), TransferError> = async {
        let mut buf = vec![0u8; chunk_size];
        loop {
            let n = tokio::select! {
                _ = cancel.cancelled() => return Err(TransferError::Cancelled),
                res = tokio::time::timeout(io_timeout, data_stream.read(&mut buf)) => match res {
                    Ok(Ok(n)) => n,
                    Ok(Err(e)) => return Err(TransferError::Io(e.to_string())),
                    Err(_) => return Err(TransferError::Timeout),
                },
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

            tokio::select! {
                _ = cancel.cancelled() => return Err(TransferError::Cancelled),
                res = tokio::time::timeout(io_timeout, tx.send(req)) => match res {
                    Ok(Ok(())) => {}
                    Ok(Err(_)) => return Err(TransferError::Ipc(String::from("WriteFile stream closed"))),
                    Err(_) => return Err(TransferError::Timeout),
                },
            }
            offset += n as i64;
        }

        Ok(())
    }
    .await;

    drop(tx);

    let write_wait_timeout = if read_loop_res.is_err() {
        IPC_CLEANUP_TIMEOUT
    } else {
        io_timeout
    };
    let write_outcome = match tokio::time::timeout(write_wait_timeout, &mut write_task).await {
        Ok(Ok(Ok(resp))) => Ok(resp.into_inner()),
        Ok(Ok(Err(status))) => Err(TransferError::Ipc(status.to_string())),
        Ok(Err(join_err)) => Err(TransferError::Ipc(join_err.to_string())),
        Err(_) => {
            write_task.abort();
            Err(TransferError::Timeout)
        }
    };

    if let Err(read_err) = read_loop_res {
        abort_write_safely(
            ipc,
            &write_handle,
            &ctx.session_token,
            "Upload aborted or failed",
        )
        .await;
        return Err(read_err);
    }

    let write_resp = match write_outcome {
        Ok(resp) => resp,
        Err(write_err) => {
            abort_write_safely(
                ipc,
                &write_handle,
                &ctx.session_token,
                "WriteFile RPC failed",
            )
            .await;
            return Err(write_err);
        }
    };

    let write_code = write_resp
        .status
        .as_ref()
        .map(|s| error_code_from_i32(s.code))
        .unwrap_or(ErrorCode::InternalError);
    if write_code != ErrorCode::Ok {
        abort_write_safely(
            ipc,
            &write_handle,
            &ctx.session_token,
            "WriteFile returned error status",
        )
        .await;
        let (code, msg) = error_code_to_ftp_reply(write_code);
        return Err(TransferError::FtpError(code, msg));
    }

    let idempotency_key = next_idempotency_key(&ctx.transfer_id);
    let commit_resp = match client
        .commit_write(CommitWriteRequest {
            engine_id: ipc.engine_id.clone(),
            write_handle: write_handle.clone(),
            idempotency_key,
            expected_total_bytes: offset,
            session_token: ctx.session_token.clone(),
        })
        .await
    {
        Ok(resp) => resp.into_inner(),
        Err(e) => {
            abort_write_safely(
                ipc,
                &write_handle,
                &ctx.session_token,
                "CommitWrite RPC failed",
            )
            .await;
            return Err(TransferError::Ipc(e.to_string()));
        }
    };

    let commit_code = commit_resp
        .status
        .as_ref()
        .map(|s| error_code_from_i32(s.code))
        .unwrap_or(ErrorCode::InternalError);
    if commit_code != ErrorCode::Ok {
        abort_write_safely(
            ipc,
            &write_handle,
            &ctx.session_token,
            "CommitWrite returned error status",
        )
        .await;
        let (code, msg) = error_code_to_ftp_reply(commit_code);
        return Err(TransferError::FtpError(code, msg));
    }

    let _ = tokio::time::timeout(IPC_CLEANUP_TIMEOUT, data_stream.flush()).await;
    let _ = tokio::time::timeout(IPC_CLEANUP_TIMEOUT, data_stream.shutdown()).await;

    commit_resp
        .entry
        .ok_or(TransferError::Ipc(String::from("Missing committed entry")))
}

/// [resolve_io_timeout] 0 指定時に既定のデータ I/O タイムアウトへフォールバックします。
///
/// # 引数
/// * `configured` - コンテキストで指定されたタイムアウト時間
///
/// # 戻り値
/// 有効なタイムアウト `Duration`
///
/// # 注意点
/// 特になし。
fn resolve_io_timeout(configured: Duration) -> Duration {
    if configured.is_zero() {
        DEFAULT_DATA_IO_TIMEOUT
    } else {
        configured
    }
}

/// [abort_write_safely] 新しい IPC クライアントを用い、タイムアウト付きで `abort_write` RPC を呼び出して一時ファイルを破棄します。
///
/// # 引数
/// * `ipc` - ホスト通信用 IPC クライアント
/// * `write_handle` - 中断対象の書き込みハンドル ID
/// * `session_token` - 対象セッショントークン
/// * `reason` - 中断理由（ログ・監査用）
///
/// # 注意点
/// クリーンアップ自体が長時間ブロックしないよう `IPC_CLEANUP_TIMEOUT` で待機を打ち切ります。
async fn abort_write_safely(
    ipc: &IpcClient,
    write_handle: &str,
    session_token: &str,
    reason: &str,
) {
    let mut abort_client = ipc.client();
    let _ = tokio::time::timeout(
        IPC_CLEANUP_TIMEOUT,
        abort_client.abort_write(AbortWriteRequest {
            engine_id: ipc.engine_id.clone(),
            write_handle: write_handle.to_string(),
            reason: reason.to_string(),
            session_token: session_token.to_string(),
        }),
    )
    .await;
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

#[cfg(test)]
mod tests {
    use super::*;
    use std::sync::atomic::AtomicBool;
    use std::sync::Arc;
    use tokio::net::{TcpListener, TcpStream};
    use tokio::sync::{oneshot, Mutex};
    use tonic::transport::{Endpoint, Server};
    use tonic::{Request, Response, Status, Streaming};

    use crate::ipc::proto::v1::engine_control_service_server::{
        EngineControlService, EngineControlServiceServer,
    };
    use crate::ipc::proto::v1::{
        AbortWriteResponse, AuthenticatePublicKeyRequest, AuthenticateRequest,
        AuthenticateResponse, AuthorizePathRequest, AuthorizePathResponse, CancelTransferRequest,
        CancelTransferResponse, CloseReadResponse, CloseSessionRequest, CloseSessionResponse,
        CommitWriteResponse, CreateDirectoryRequest, CreateDirectoryResponse, DeleteEntryRequest,
        DeleteEntryResponse, EngineEvent, GetEntryRequest, GetEntryResponse, HostCommandEvent,
        ListDirectoryRequest, ListDirectoryResponse, MoveEntryRequest, MoveEntryResponse,
        OpenReadResponse, OpenWriteResponse, OperationStatus, ReadAtRequest, ReadAtResponse,
        ReadFileResponse, RegisterEngineRequest, RegisterEngineResponse, RemoveDirectoryRequest,
        RemoveDirectoryResponse, ReportEngineStatusRequest, ReportEngineStatusResponse,
        StatRequest, StatResponse, ValidateSessionRequest, ValidateSessionResponse, WriteAtRequest,
        WriteAtResponse, WriteFileResponse,
    };

    #[derive(Clone, Default)]
    struct MockEngineControl {
        received: Arc<Mutex<Vec<u8>>>,
        abort_called: Arc<AtomicBool>,
    }

    impl MockEngineControl {
        fn ok_status() -> Option<OperationStatus> {
            Some(OperationStatus {
                code: ErrorCode::Ok as i32,
                debug_message: String::new(),
            })
        }
    }

    #[tonic::async_trait]
    impl EngineControlService for MockEngineControl {
        type WatchEngineEventsStream = ReceiverStream<Result<HostCommandEvent, Status>>;
        type ListDirectoryStream = ReceiverStream<Result<ListDirectoryResponse, Status>>;
        type ReadFileStream = ReceiverStream<Result<ReadFileResponse, Status>>;

        async fn register_engine(
            &self,
            _: Request<RegisterEngineRequest>,
        ) -> Result<Response<RegisterEngineResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn report_engine_status(
            &self,
            _: Request<ReportEngineStatusRequest>,
        ) -> Result<Response<ReportEngineStatusResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn watch_engine_events(
            &self,
            _: Request<Streaming<EngineEvent>>,
        ) -> Result<Response<Self::WatchEngineEventsStream>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn authenticate(
            &self,
            _: Request<AuthenticateRequest>,
        ) -> Result<Response<AuthenticateResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn validate_session(
            &self,
            _: Request<ValidateSessionRequest>,
        ) -> Result<Response<ValidateSessionResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn close_session(
            &self,
            _: Request<CloseSessionRequest>,
        ) -> Result<Response<CloseSessionResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn authorize_path(
            &self,
            _: Request<AuthorizePathRequest>,
        ) -> Result<Response<AuthorizePathResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn get_entry(
            &self,
            _: Request<GetEntryRequest>,
        ) -> Result<Response<GetEntryResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn list_directory(
            &self,
            _: Request<ListDirectoryRequest>,
        ) -> Result<Response<Self::ListDirectoryStream>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn create_directory(
            &self,
            _: Request<CreateDirectoryRequest>,
        ) -> Result<Response<CreateDirectoryResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn delete_entry(
            &self,
            _: Request<DeleteEntryRequest>,
        ) -> Result<Response<DeleteEntryResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn move_entry(
            &self,
            _: Request<MoveEntryRequest>,
        ) -> Result<Response<MoveEntryResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn open_read(
            &self,
            _: Request<OpenReadRequest>,
        ) -> Result<Response<OpenReadResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn read_file(
            &self,
            _: Request<ReadFileRequest>,
        ) -> Result<Response<Self::ReadFileStream>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn close_read(
            &self,
            _: Request<CloseReadRequest>,
        ) -> Result<Response<CloseReadResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn open_write(
            &self,
            _: Request<OpenWriteRequest>,
        ) -> Result<Response<OpenWriteResponse>, Status> {
            Ok(Response::new(OpenWriteResponse {
                status: Self::ok_status(),
                write_handle: String::from("wh-test-1"),
                normalized_virtual_path: String::from("/upload.bin"),
                initial_offset: 0,
            }))
        }

        async fn write_file(
            &self,
            request: Request<Streaming<WriteFileRequest>>,
        ) -> Result<Response<WriteFileResponse>, Status> {
            let mut stream = request.into_inner();
            let mut total: i64 = 0;
            while let Some(chunk) = stream.message().await? {
                total += chunk.data.len() as i64;
                let mut guard = self.received.lock().await;
                guard.extend_from_slice(&chunk.data);
            }
            Ok(Response::new(WriteFileResponse {
                status: Self::ok_status(),
                bytes_written: total,
            }))
        }

        async fn commit_write(
            &self,
            request: Request<CommitWriteRequest>,
        ) -> Result<Response<CommitWriteResponse>, Status> {
            let expected = request.into_inner().expected_total_bytes;
            Ok(Response::new(CommitWriteResponse {
                status: Self::ok_status(),
                entry: Some(VfsEntry {
                    name: String::from("upload.bin"),
                    virtual_path: String::from("/upload.bin"),
                    is_directory: false,
                    size_bytes: expected,
                    modified_at: None,
                    display_permissions: 0o644,
                    owner_name: String::from("alice"),
                    group_name: String::from("users"),
                }),
            }))
        }

        async fn abort_write(
            &self,
            _: Request<AbortWriteRequest>,
        ) -> Result<Response<AbortWriteResponse>, Status> {
            self.abort_called.store(true, Ordering::SeqCst);
            Ok(Response::new(AbortWriteResponse {
                status: Self::ok_status(),
            }))
        }

        async fn cancel_transfer(
            &self,
            _: Request<CancelTransferRequest>,
        ) -> Result<Response<CancelTransferResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn authenticate_public_key(
            &self,
            _: Request<AuthenticatePublicKeyRequest>,
        ) -> Result<Response<AuthenticateResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn stat(&self, _: Request<StatRequest>) -> Result<Response<StatResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn remove_directory(
            &self,
            _: Request<RemoveDirectoryRequest>,
        ) -> Result<Response<RemoveDirectoryResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn read_at(
            &self,
            _: Request<ReadAtRequest>,
        ) -> Result<Response<ReadAtResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }

        async fn write_at(
            &self,
            _: Request<WriteAtRequest>,
        ) -> Result<Response<WriteAtResponse>, Status> {
            Err(Status::unimplemented("not used"))
        }
    }

    async fn start_mock_ipc(
        mock: MockEngineControl,
    ) -> Result<
        (IpcClient, oneshot::Sender<()>, tokio::task::JoinHandle<()>),
        Box<dyn std::error::Error>,
    > {
        let listener = TcpListener::bind("127.0.0.1:0").await?;
        let addr = listener.local_addr()?;
        let incoming = tokio_stream::wrappers::TcpListenerStream::new(listener);
        let (shutdown_tx, shutdown_rx) = oneshot::channel::<()>();

        let server_task = tokio::spawn(async move {
            let _ = Server::builder()
                .add_service(EngineControlServiceServer::new(mock))
                .serve_with_incoming_shutdown(incoming, async move {
                    let _ = shutdown_rx.await;
                })
                .await;
        });

        let endpoint_uri = format!("http://{addr}");
        let channel = Endpoint::from_shared(endpoint_uri)?.connect().await?;
        let ipc = IpcClient::from_channel(channel, String::from("engine-unit-test"));
        Ok((ipc, shutdown_tx, server_task))
    }

    async fn connected_tcp_pair() -> Result<(TcpStream, TcpStream), Box<dyn std::error::Error>> {
        let listener = TcpListener::bind("127.0.0.1:0").await?;
        let addr = listener.local_addr()?;
        let (client, server) = tokio::try_join!(TcpStream::connect(addr), async {
            let (s, _) = listener.accept().await?;
            Ok(s)
        })?;
        Ok((client, server))
    }

    #[tokio::test]
    async fn ut_transfer_upload_streams_3mb_concurrently_without_deadlock(
    ) -> Result<(), Box<dyn std::error::Error>> {
        let mock = MockEngineControl::default();
        let (ipc, shutdown_tx, server_task) = start_mock_ipc(mock.clone()).await?;
        let (mut writer, reader) = connected_tcp_pair().await?;

        let total_size = 3 * 1024 * 1024usize;
        let payload: Vec<u8> = (0..total_size).map(|i| (i % 251) as u8).collect();
        let writer_payload = payload.clone();

        let send_task = tokio::spawn(async move {
            for slice in writer_payload.chunks(16 * 1024) {
                writer.write_all(slice).await?;
            }
            writer.shutdown().await?;
            Ok::<(), std::io::Error>(())
        });

        let ctx = TransferRequestContext {
            session_token: String::from("sess-1"),
            transfer_id: String::from("tx-3mb"),
            current_virtual_cwd: String::from("/"),
            target_path: String::from("/upload.bin"),
            chunk_size_bytes: 65_536,
            bandwidth_limit_bps: 0,
            data_io_timeout: Duration::from_secs(10),
        };

        let entry = execute_upload(
            &ipc,
            ctx,
            WriteMode::Overwrite,
            0,
            DataStream::Plain(reader),
            CancellationToken::new(),
        )
        .await?;
        send_task.await??;

        assert_eq!(entry.size_bytes, total_size as i64);
        assert!(!mock.abort_called.load(Ordering::SeqCst));
        let received = mock.received.lock().await;
        assert_eq!(*received, payload);

        let _ = shutdown_tx.send(());
        let _ = server_task.await;
        Ok(())
    }

    #[tokio::test]
    async fn ut_transfer_upload_aborts_temp_file_on_data_timeout(
    ) -> Result<(), Box<dyn std::error::Error>> {
        let mock = MockEngineControl::default();
        let (ipc, shutdown_tx, server_task) = start_mock_ipc(mock.clone()).await?;
        let (mut writer, reader) = connected_tcp_pair().await?;

        let partial = vec![0x5Au8; 32 * 1024];
        writer.write_all(&partial).await?;
        writer.flush().await?;

        let ctx = TransferRequestContext {
            session_token: String::from("sess-2"),
            transfer_id: String::from("tx-timeout"),
            current_virtual_cwd: String::from("/"),
            target_path: String::from("/stalled.bin"),
            chunk_size_bytes: 65_536,
            bandwidth_limit_bps: 0,
            data_io_timeout: Duration::from_millis(200),
        };

        let res = execute_upload(
            &ipc,
            ctx,
            WriteMode::Overwrite,
            0,
            DataStream::Plain(reader),
            CancellationToken::new(),
        )
        .await;

        assert!(matches!(res, Err(TransferError::Timeout)));
        assert!(mock.abort_called.load(Ordering::SeqCst));

        drop(writer);
        let _ = shutdown_tx.send(());
        let _ = server_task.await;
        Ok(())
    }
}
