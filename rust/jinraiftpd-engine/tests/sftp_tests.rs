//! ============================================================================
//! ファイル名 : sftp_tests.rs
//! 機能概要   : モック gRPC IPC サーバーと実 russh / russh-sftp クライアントを用いた SFTP v3 結合テスト
//! 作成者     : momo-i
//! 作成日     : 2026-12-27
//! 更新日     : 2026-12-30
//! ============================================================================

use std::collections::{HashMap, HashSet};
use std::pin::Pin;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::Arc;
use std::time::Duration;

use jinraiftpd_engine::ipc::proto::v1::engine_control_service_server::{
    EngineControlService, EngineControlServiceServer,
};
use jinraiftpd_engine::ipc::proto::v1::{
    AbortWriteRequest, AbortWriteResponse, AuthenticatePublicKeyRequest, AuthenticateRequest,
    AuthenticateResponse, AuthorizePathRequest, AuthorizePathResponse, CancelTransferRequest,
    CancelTransferResponse, CloseReadRequest, CloseReadResponse, CloseSessionRequest,
    CloseSessionResponse, CommitWriteRequest, CommitWriteResponse, CreateDirectoryRequest,
    CreateDirectoryResponse, DeleteEntryRequest, DeleteEntryResponse, EngineEvent, ErrorCode,
    GetEntryRequest, GetEntryResponse, HostCommandEvent, ListDirectoryRequest,
    ListDirectoryResponse, MoveEntryRequest, MoveEntryResponse, OpenReadRequest, OpenReadResponse,
    OpenWriteRequest, OpenWriteResponse, OperationStatus, ReadAtRequest, ReadAtResponse,
    ReadFileRequest, ReadFileResponse, RegisterEngineRequest, RegisterEngineResponse,
    RemoveDirectoryRequest, RemoveDirectoryResponse, ReportEngineStatusRequest,
    ReportEngineStatusResponse, RuntimeLimits, StatRequest, StatResponse, ValidateSessionRequest,
    ValidateSessionResponse, VfsEntry, WriteAtRequest, WriteAtResponse, WriteFileRequest,
    WriteFileResponse, WriteMode,
};
use jinraiftpd_engine::ipc::IpcClient;
use jinraiftpd_engine::metrics::EngineMetrics;
use jinraiftpd_engine::session::SessionRegistry;
use jinraiftpd_engine::sftp::start_sftp_listener_for_test;
use russh::client::{self, Handle as ClientHandle};
use russh::keys::{
    Algorithm, PrivateKey, PrivateKeyWithHashAlg, PublicKeyBase64, PublicKeyOrCertificate,
};
use russh_sftp::client::SftpSession;
use russh_sftp::protocol::{FileAttributes, OpenFlags, StatusCode};
use tokio::io::{AsyncReadExt, AsyncSeekExt, AsyncWriteExt};
use tokio::net::TcpListener;
use tokio::sync::{watch, Mutex};
use tokio_stream::wrappers::TcpListenerStream;
use tokio_stream::Stream;
use tokio_util::sync::CancellationToken;
use tonic::transport::{Channel, Server};
use tonic::{Request, Response, Status, Streaming};

type TestResult<T = ()> = Result<T, Box<dyn std::error::Error + Send + Sync>>;

/// インプロセス・モック VFS の内部状態。
#[derive(Default)]
struct MockVfsState {
    files: HashMap<String, Vec<u8>>,
    dirs: HashSet<String>,
    allowed_keys: HashSet<Vec<u8>>,
    open_reads: HashMap<String, String>,
    open_writes: HashMap<String, (String, Vec<u8>, bool)>,
    aborted_writes: Vec<String>,
    aborted_reads: Vec<String>,
    closed_sessions: Vec<String>,
}

/// 結合テスト用モック `EngineControlService` 実装。
#[derive(Clone, Default)]
struct MockEngineControl {
    state: Arc<Mutex<MockVfsState>>,
    seq: Arc<AtomicU64>,
}

impl MockEngineControl {
    /// [new] ルートディレクトリ `/` を備えた空のモック IPC 状態を生成します。
    ///
    /// # 戻り値
    /// 初期化された `MockEngineControl`
    ///
    /// # 注意点
    /// 結合テスト専用です。
    fn new() -> Self {
        let mut st = MockVfsState::default();
        st.dirs.insert(String::from("/"));
        Self {
            state: Arc::new(Mutex::new(st)),
            seq: Arc::new(AtomicU64::new(1)),
        }
    }

    /// [ok_status] `ErrorCode::Ok` の `OperationStatus` を生成します。
    ///
    /// # 戻り値
    /// 成功ステータス
    ///
    /// # 注意点
    /// 特になし。
    fn ok_status() -> Option<OperationStatus> {
        Some(OperationStatus {
            code: ErrorCode::Ok as i32,
            debug_message: String::new(),
        })
    }

    /// [err_status] 指定エラーコードの `OperationStatus` を生成します。
    ///
    /// # 引数
    /// * `code` - 返却する `ErrorCode`
    ///
    /// # 戻り値
    /// 失敗ステータス（`debug_message` には内部名を入れて露出防止も検証）
    ///
    /// # 注意点
    /// 特になし。
    fn err_status(code: ErrorCode) -> Option<OperationStatus> {
        Some(OperationStatus {
            code: code as i32,
            debug_message: String::from("INTERNAL_SECRET_PATH_C:\\secret"),
        })
    }

    /// [next_id] モック用の連番識別子を生成します。
    ///
    /// # 引数
    /// * `prefix` - 接頭辞
    ///
    /// # 戻り値
    /// `<prefix>-<連番>` 文字列
    ///
    /// # 注意点
    /// 特になし。
    fn next_id(&self, prefix: &str) -> String {
        let n = self.seq.fetch_add(1, Ordering::Relaxed);
        format!("{prefix}-{n}")
    }

    /// [entry_for] 仮想パスがファイルまたはディレクトリとして存在する場合に `VfsEntry` を返します。
    ///
    /// # 引数
    /// * `st` - モック VFS 状態参照
    /// * `path` - 正規化済み仮想パス
    ///
    /// # 戻り値
    /// 存在する場合は `Some(VfsEntry)`、存在しない場合は `None`
    ///
    /// # 注意点
    /// 特になし。
    fn entry_for(st: &MockVfsState, path: &str) -> Option<VfsEntry> {
        let norm = if path.is_empty() { "/" } else { path };
        let name = if norm == "/" {
            String::from("/")
        } else {
            norm.rsplit('/').next().unwrap_or(norm).to_string()
        };
        if st.dirs.contains(norm) {
            return Some(VfsEntry {
                name,
                virtual_path: norm.to_string(),
                is_directory: true,
                size_bytes: 0,
                modified_at: Some(prost_types::Timestamp {
                    seconds: 1_700_000_000,
                    nanos: 0,
                }),
                display_permissions: 0o755,
                owner_name: String::from("alice"),
                group_name: String::from("ftp"),
            });
        }
        st.files.get(norm).map(|data| VfsEntry {
            name,
            virtual_path: norm.to_string(),
            is_directory: false,
            size_bytes: data.len() as i64,
            modified_at: Some(prost_types::Timestamp {
                seconds: 1_700_000_000,
                nanos: 0,
            }),
            display_permissions: 0o644,
            owner_name: String::from("alice"),
            group_name: String::from("ftp"),
        })
    }
}

#[tonic::async_trait]
impl EngineControlService for MockEngineControl {
    type WatchEngineEventsStream =
        Pin<Box<dyn Stream<Item = Result<HostCommandEvent, Status>> + Send + 'static>>;
    type ListDirectoryStream =
        Pin<Box<dyn Stream<Item = Result<ListDirectoryResponse, Status>> + Send + 'static>>;
    type ReadFileStream =
        Pin<Box<dyn Stream<Item = Result<ReadFileResponse, Status>> + Send + 'static>>;

    /// [register_engine] テスト用スタブ応答を返します。
    async fn register_engine(
        &self,
        _request: Request<RegisterEngineRequest>,
    ) -> Result<Response<RegisterEngineResponse>, Status> {
        Ok(Response::new(RegisterEngineResponse {
            status: Self::ok_status(),
            protocol_major_version: 1,
            active_config_generation: 1,
            limits: Some(RuntimeLimits::default()),
        }))
    }

    /// [report_engine_status] テスト用スタブ応答を返します。
    async fn report_engine_status(
        &self,
        _request: Request<ReportEngineStatusRequest>,
    ) -> Result<Response<ReportEngineStatusResponse>, Status> {
        Ok(Response::new(ReportEngineStatusResponse {
            status: Self::ok_status(),
        }))
    }

    /// [watch_engine_events] テスト用空ストリームを返します。
    async fn watch_engine_events(
        &self,
        _request: Request<Streaming<EngineEvent>>,
    ) -> Result<Response<Self::WatchEngineEventsStream>, Status> {
        Ok(Response::new(Box::pin(tokio_stream::empty())))
    }

    /// [authenticate] 固定テスト資格情報（`alice` / `sftp-pass`）を検証します。
    async fn authenticate(
        &self,
        request: Request<AuthenticateRequest>,
    ) -> Result<Response<AuthenticateResponse>, Status> {
        let req = request.into_inner();
        if req.protocol == "SFTP" && req.username == "alice" && req.password == "sftp-pass" {
            Ok(Response::new(AuthenticateResponse {
                status: Self::ok_status(),
                session_token: self.next_id("sess-pw"),
                user_id: String::from("user-alice"),
                home_virtual_path: String::from("/"),
                user_bandwidth_limit_bps: 0,
                expires_at: None,
            }))
        } else {
            Ok(Response::new(AuthenticateResponse {
                status: Self::err_status(ErrorCode::AuthInvalidCredentials),
                ..Default::default()
            }))
        }
    }

    /// [authenticate_public_key] 登録済み公開鍵ブロブ集合と照合します。
    async fn authenticate_public_key(
        &self,
        request: Request<AuthenticatePublicKeyRequest>,
    ) -> Result<Response<AuthenticateResponse>, Status> {
        let req = request.into_inner();
        let allowed = self
            .state
            .lock()
            .await
            .allowed_keys
            .contains(&req.public_key_blob);
        if req.protocol == "SFTP" && req.username == "alice" && allowed {
            Ok(Response::new(AuthenticateResponse {
                status: Self::ok_status(),
                session_token: self.next_id("sess-pk"),
                user_id: String::from("user-alice"),
                home_virtual_path: String::from("/"),
                user_bandwidth_limit_bps: 0,
                expires_at: None,
            }))
        } else {
            Ok(Response::new(AuthenticateResponse {
                status: Self::err_status(ErrorCode::AuthInvalidCredentials),
                ..Default::default()
            }))
        }
    }

    /// [validate_session] 常に有効を返します。
    async fn validate_session(
        &self,
        _request: Request<ValidateSessionRequest>,
    ) -> Result<Response<ValidateSessionResponse>, Status> {
        Ok(Response::new(ValidateSessionResponse {
            status: Self::ok_status(),
            is_valid: true,
            expires_at: None,
        }))
    }

    /// [close_session] 終了済みセッショントークンを記録します。
    async fn close_session(
        &self,
        request: Request<CloseSessionRequest>,
    ) -> Result<Response<CloseSessionResponse>, Status> {
        self.state
            .lock()
            .await
            .closed_sessions
            .push(request.into_inner().session_token);
        Ok(Response::new(CloseSessionResponse {
            status: Self::ok_status(),
        }))
    }

    /// [authorize_path] テスト用許可応答を返します。
    async fn authorize_path(
        &self,
        request: Request<AuthorizePathRequest>,
    ) -> Result<Response<AuthorizePathResponse>, Status> {
        Ok(Response::new(AuthorizePathResponse {
            status: Self::ok_status(),
            normalized_virtual_path: request.into_inner().target_path,
            is_allowed: true,
        }))
    }

    /// [get_entry] モック VFS からエントリ属性を返します。
    async fn get_entry(
        &self,
        request: Request<GetEntryRequest>,
    ) -> Result<Response<GetEntryResponse>, Status> {
        let st = self.state.lock().await;
        match Self::entry_for(&st, &request.into_inner().target_path) {
            Some(entry) => Ok(Response::new(GetEntryResponse {
                status: Self::ok_status(),
                entry: Some(entry),
            })),
            None => Ok(Response::new(GetEntryResponse {
                status: Self::err_status(ErrorCode::PathNotFound),
                entry: None,
            })),
        }
    }

    /// [stat] モック VFS からエントリ属性を返します。
    async fn stat(&self, request: Request<StatRequest>) -> Result<Response<StatResponse>, Status> {
        let st = self.state.lock().await;
        match Self::entry_for(&st, &request.into_inner().target_path) {
            Some(entry) => Ok(Response::new(StatResponse {
                status: Self::ok_status(),
                entry: Some(entry),
            })),
            None => Ok(Response::new(StatResponse {
                status: Self::err_status(ErrorCode::PathNotFound),
                entry: None,
            })),
        }
    }

    /// [list_directory] 指定ディレクトリ直下エントリ一覧を返します。
    async fn list_directory(
        &self,
        request: Request<ListDirectoryRequest>,
    ) -> Result<Response<Self::ListDirectoryStream>, Status> {
        let target = request.into_inner().target_path;
        let st = self.state.lock().await;
        if !st.dirs.contains(&target) {
            let item = ListDirectoryResponse {
                status: Self::err_status(ErrorCode::PathNotFound),
                entries: Vec::new(),
                is_last: true,
            };
            return Ok(Response::new(Box::pin(tokio_stream::once(Ok(item)))));
        }

        let prefix = if target == "/" {
            String::from("/")
        } else {
            format!("{target}/")
        };
        let mut entries = Vec::new();
        for dir in &st.dirs {
            if dir == &target {
                continue;
            }
            if let Some(rest) = dir.strip_prefix(&prefix) {
                if !rest.contains('/') {
                    if let Some(e) = Self::entry_for(&st, dir) {
                        entries.push(e);
                    }
                }
            }
        }
        for path in st.files.keys() {
            if let Some(rest) = path.strip_prefix(&prefix) {
                if !rest.contains('/') {
                    if let Some(e) = Self::entry_for(&st, path) {
                        entries.push(e);
                    }
                }
            }
        }
        let item = ListDirectoryResponse {
            status: Self::ok_status(),
            entries,
            is_last: true,
        };
        Ok(Response::new(Box::pin(tokio_stream::once(Ok(item)))))
    }

    /// [create_directory] モック VFS へディレクトリを作成します。
    async fn create_directory(
        &self,
        request: Request<CreateDirectoryRequest>,
    ) -> Result<Response<CreateDirectoryResponse>, Status> {
        let path = request.into_inner().target_path;
        let mut st = self.state.lock().await;
        if st.dirs.contains(&path) || st.files.contains_key(&path) {
            return Ok(Response::new(CreateDirectoryResponse {
                status: Self::err_status(ErrorCode::PathConflict),
                entry: None,
            }));
        }
        st.dirs.insert(path.clone());
        let entry = Self::entry_for(&st, &path);
        Ok(Response::new(CreateDirectoryResponse {
            status: Self::ok_status(),
            entry,
        }))
    }

    /// [delete_entry] モック VFS からファイルまたはディレクトリを削除します。
    async fn delete_entry(
        &self,
        request: Request<DeleteEntryRequest>,
    ) -> Result<Response<DeleteEntryResponse>, Status> {
        let req = request.into_inner();
        let mut st = self.state.lock().await;
        if req.directory_only {
            if st.dirs.remove(&req.target_path) {
                return Ok(Response::new(DeleteEntryResponse {
                    status: Self::ok_status(),
                }));
            }
        } else if st.files.remove(&req.target_path).is_some() {
            return Ok(Response::new(DeleteEntryResponse {
                status: Self::ok_status(),
            }));
        }
        Ok(Response::new(DeleteEntryResponse {
            status: Self::err_status(ErrorCode::PathNotFound),
        }))
    }

    /// [remove_directory] モック VFS からディレクトリを削除します。
    async fn remove_directory(
        &self,
        request: Request<RemoveDirectoryRequest>,
    ) -> Result<Response<RemoveDirectoryResponse>, Status> {
        let path = request.into_inner().target_path;
        let mut st = self.state.lock().await;
        let status = if st.dirs.remove(&path) {
            Self::ok_status()
        } else {
            Self::err_status(ErrorCode::PathNotFound)
        };
        Ok(Response::new(RemoveDirectoryResponse { status }))
    }

    /// [move_entry] モック VFS 内のファイル・ディレクトリをリネームします。
    async fn move_entry(
        &self,
        request: Request<MoveEntryRequest>,
    ) -> Result<Response<MoveEntryResponse>, Status> {
        let req = request.into_inner();
        let mut st = self.state.lock().await;
        if let Some(data) = st.files.remove(&req.source_path) {
            st.files.insert(req.destination_path.clone(), data);
            let entry = Self::entry_for(&st, &req.destination_path);
            return Ok(Response::new(MoveEntryResponse {
                status: Self::ok_status(),
                entry,
            }));
        }
        if st.dirs.remove(&req.source_path) {
            st.dirs.insert(req.destination_path.clone());
            let entry = Self::entry_for(&st, &req.destination_path);
            return Ok(Response::new(MoveEntryResponse {
                status: Self::ok_status(),
                entry,
            }));
        }
        Ok(Response::new(MoveEntryResponse {
            status: Self::err_status(ErrorCode::PathNotFound),
            entry: None,
        }))
    }

    /// [open_read] 読み取りハンドルを発行します。
    async fn open_read(
        &self,
        request: Request<OpenReadRequest>,
    ) -> Result<Response<OpenReadResponse>, Status> {
        let path = request.into_inner().target_path;
        let mut st = self.state.lock().await;
        let Some(data) = st.files.get(&path) else {
            return Ok(Response::new(OpenReadResponse {
                status: Self::err_status(ErrorCode::PathNotFound),
                ..Default::default()
            }));
        };
        let len = data.len() as i64;
        let rh = self.next_id("rh");
        st.open_reads.insert(rh.clone(), path.clone());
        Ok(Response::new(OpenReadResponse {
            status: Self::ok_status(),
            read_handle: rh,
            total_size_bytes: len,
            normalized_virtual_path: path,
        }))
    }

    /// [read_file] 未使用スタブ。
    async fn read_file(
        &self,
        _request: Request<ReadFileRequest>,
    ) -> Result<Response<Self::ReadFileStream>, Status> {
        Ok(Response::new(Box::pin(tokio_stream::empty())))
    }

    /// [read_at] 指定オフセットからバイト列を読み取ります。
    async fn read_at(
        &self,
        request: Request<ReadAtRequest>,
    ) -> Result<Response<ReadAtResponse>, Status> {
        let req = request.into_inner();
        let st = self.state.lock().await;
        let Some(path) = st.open_reads.get(&req.read_handle) else {
            return Ok(Response::new(ReadAtResponse {
                status: Self::err_status(ErrorCode::HandleExpired),
                is_eof: true,
                ..Default::default()
            }));
        };
        let Some(content) = st.files.get(path) else {
            return Ok(Response::new(ReadAtResponse {
                status: Self::err_status(ErrorCode::PathNotFound),
                is_eof: true,
                ..Default::default()
            }));
        };
        let offset = req.offset.max(0) as usize;
        if offset >= content.len() {
            return Ok(Response::new(ReadAtResponse {
                status: Self::ok_status(),
                data: Vec::new(),
                offset: req.offset,
                is_eof: true,
            }));
        }
        let end = offset
            .saturating_add(req.length as usize)
            .min(content.len());
        let data = content[offset..end].to_vec();
        Ok(Response::new(ReadAtResponse {
            status: Self::ok_status(),
            data,
            offset: req.offset,
            is_eof: end >= content.len(),
        }))
    }

    /// [close_read] 読み取りハンドルを解放し、未完了切断を記録します。
    async fn close_read(
        &self,
        request: Request<CloseReadRequest>,
    ) -> Result<Response<CloseReadResponse>, Status> {
        let req = request.into_inner();
        let mut st = self.state.lock().await;
        let _ = st.open_reads.remove(&req.read_handle);
        if !req.completed {
            st.aborted_reads.push(req.read_handle);
        }
        Ok(Response::new(CloseReadResponse {
            status: Self::ok_status(),
        }))
    }

    /// [open_write] ステージング書き込みハンドルを発行します。
    async fn open_write(
        &self,
        request: Request<OpenWriteRequest>,
    ) -> Result<Response<OpenWriteResponse>, Status> {
        let req = request.into_inner();
        let mut st = self.state.lock().await;
        let exists = st.files.contains_key(&req.target_path);
        if req.require_existing && !exists {
            return Ok(Response::new(OpenWriteResponse {
                status: Self::err_status(ErrorCode::PathNotFound),
                ..Default::default()
            }));
        }
        let mode = WriteMode::try_from(req.mode).unwrap_or(WriteMode::Overwrite);
        if mode == WriteMode::CreateNew && exists {
            return Ok(Response::new(OpenWriteResponse {
                status: Self::err_status(ErrorCode::PathConflict),
                ..Default::default()
            }));
        }
        let buf = match mode {
            WriteMode::Append | WriteMode::PartialWrite => {
                st.files.get(&req.target_path).cloned().unwrap_or_default()
            }
            _ => Vec::new(),
        };
        let initial_offset = if mode == WriteMode::Append {
            buf.len() as i64
        } else {
            0
        };
        let wh = self.next_id("wh");
        st.open_writes
            .insert(wh.clone(), (req.target_path.clone(), buf, true));
        Ok(Response::new(OpenWriteResponse {
            status: Self::ok_status(),
            write_handle: wh,
            normalized_virtual_path: req.target_path,
            initial_offset,
        }))
    }

    /// [write_file] 未使用スタブ。
    async fn write_file(
        &self,
        _request: Request<Streaming<WriteFileRequest>>,
    ) -> Result<Response<WriteFileResponse>, Status> {
        Ok(Response::new(WriteFileResponse {
            status: Self::ok_status(),
            bytes_written: 0,
        }))
    }

    /// [write_at] ステージングバッファの任意オフセットへ書き込みます。
    async fn write_at(
        &self,
        request: Request<WriteAtRequest>,
    ) -> Result<Response<WriteAtResponse>, Status> {
        let req = request.into_inner();
        let mut st = self.state.lock().await;
        let Some((_, buf, _)) = st.open_writes.get_mut(&req.write_handle) else {
            return Ok(Response::new(WriteAtResponse {
                status: Self::err_status(ErrorCode::HandleExpired),
                ..Default::default()
            }));
        };
        let offset = req.offset.max(0) as usize;
        let end = offset.saturating_add(req.data.len());
        if buf.len() < end {
            buf.resize(end, 0);
        }
        buf[offset..end].copy_from_slice(&req.data);
        Ok(Response::new(WriteAtResponse {
            status: Self::ok_status(),
            bytes_written: req.data.len() as i64,
            current_size_bytes: buf.len() as i64,
        }))
    }

    /// [commit_write] ステージング内容を確定ファイルへ反映します。
    async fn commit_write(
        &self,
        request: Request<CommitWriteRequest>,
    ) -> Result<Response<CommitWriteResponse>, Status> {
        let req = request.into_inner();
        let mut st = self.state.lock().await;
        let Some((path, data, _)) = st.open_writes.remove(&req.write_handle) else {
            return Ok(Response::new(CommitWriteResponse {
                status: Self::err_status(ErrorCode::HandleExpired),
                entry: None,
            }));
        };
        st.files.insert(path.clone(), data);
        let entry = Self::entry_for(&st, &path);
        Ok(Response::new(CommitWriteResponse {
            status: Self::ok_status(),
            entry,
        }))
    }

    /// [abort_write] 書き込みハンドルを破棄し、中断されたハンドル ID を記録します。
    async fn abort_write(
        &self,
        request: Request<AbortWriteRequest>,
    ) -> Result<Response<AbortWriteResponse>, Status> {
        let req = request.into_inner();
        let mut st = self.state.lock().await;
        let _ = st.open_writes.remove(&req.write_handle);
        st.aborted_writes.push(req.write_handle);
        Ok(Response::new(AbortWriteResponse {
            status: Self::ok_status(),
        }))
    }

    /// [cancel_transfer] 未使用スタブ。
    async fn cancel_transfer(
        &self,
        _request: Request<CancelTransferRequest>,
    ) -> Result<Response<CancelTransferResponse>, Status> {
        Ok(Response::new(CancelTransferResponse {
            status: Self::ok_status(),
        }))
    }
}

/// 結合テスト用 `russh::client::Handler` 実装。
struct TestSshClient;

impl client::Handler for TestSshClient {
    type Error = russh::Error;

    /// [check_server_key] テスト用の一時ホスト鍵を常に受け入れます。
    async fn check_server_key(
        &mut self,
        _server_public_key: &PublicKeyOrCertificate,
    ) -> Result<bool, Self::Error> {
        Ok(true)
    }
}

/// テスト環境一式を保持する構造体。
struct TestHarness {
    sftp_addr: std::net::SocketAddr,
    mock: MockEngineControl,
    limits_tx: watch::Sender<RuntimeLimits>,
    registry: SessionRegistry,
    shutdown: CancellationToken,
    _grpc_task: tokio::task::JoinHandle<()>,
    _sftp_task: tokio::task::JoinHandle<()>,
}

impl TestHarness {
    /// [start] モック gRPC サーバーと実 SFTP リスナーを一時ポートへ起動します。
    ///
    /// # 引数
    /// * `limits` - 初期ランタイム制限設定
    ///
    /// # 戻り値
    /// 起動済み `TestHarness`
    ///
    /// # 注意点
    /// テスト終了時に `shutdown.cancel()` を呼び出して停止してください。
    async fn start(limits: RuntimeLimits) -> TestResult<Self> {
        let host_key = PrivateKey::random(&mut rand::rng(), Algorithm::Ed25519)?;
        Self::start_with_host_key(limits, host_key).await
    }

    async fn start_with_host_key(limits: RuntimeLimits, host_key: PrivateKey) -> TestResult<Self> {
        let mock = MockEngineControl::new();
        let grpc_listener = TcpListener::bind("127.0.0.1:0").await?;
        let grpc_addr = grpc_listener.local_addr()?;
        let svc = EngineControlServiceServer::new(mock.clone());
        let shutdown = CancellationToken::new();
        let grpc_shutdown = shutdown.clone();
        let grpc_task = tokio::spawn(async move {
            let _ = Server::builder()
                .add_service(svc)
                .serve_with_incoming_shutdown(
                    TcpListenerStream::new(grpc_listener),
                    grpc_shutdown.cancelled(),
                )
                .await;
        });

        let channel = Channel::from_shared(format!("http://{grpc_addr}"))?
            .connect()
            .await?;
        let ipc = IpcClient::from_channel(channel, String::from("test-engine"));
        let (limits_tx, limits_rx) = watch::channel(limits);
        let registry = SessionRegistry::new();
        let metrics = Arc::new(EngineMetrics::default());
        let (sftp_addr, sftp_task) = start_sftp_listener_for_test(
            ipc,
            limits_rx,
            host_key,
            registry.clone(),
            metrics,
            shutdown.clone(),
        )
        .await?;

        Ok(Self {
            sftp_addr,
            mock,
            limits_tx,
            registry,
            shutdown,
            _grpc_task: grpc_task,
            _sftp_task: sftp_task,
        })
    }

    /// [connect_client] テスト SFTP リスナーへ SSH クライアント接続を開きます。
    ///
    /// # 戻り値
    /// 接続済み `ClientHandle<TestSshClient>`
    ///
    /// # 注意点
    /// 特になし。
    async fn connect_client(&self) -> TestResult<ClientHandle<TestSshClient>> {
        let cfg = Arc::new(client::Config::default());
        let handle = client::connect(cfg, self.sftp_addr, TestSshClient).await?;
        Ok(handle)
    }
}

/// [default_sftp_limits] パスワード・公開鍵の双方を許可した既定 SFTP テスト設定を返します。
///
/// # 戻り値
/// 初期化された `RuntimeLimits`
///
/// # 注意点
/// 特になし。
fn default_sftp_limits() -> RuntimeLimits {
    RuntimeLimits {
        sftp_enabled: true,
        sftp_port: 2222,
        sftp_allow_password_auth: true,
        sftp_allow_public_key_auth: true,
        sftp_require_public_key: false,
        sftp_banner: String::from("JinraiFTPD SFTP Test"),
        show_hidden_files: true,
        idle_timeout_seconds: 30,
        max_connections: 64,
        ..Default::default()
    }
}

/// [test_sftp_auth_pubkey_ed25519_ecdsa_and_policy] Ed25519/ECDSA 公開鍵認証・未登録鍵拒否・パスワードポリシー制御を検証します。
#[tokio::test]
async fn test_sftp_auth_pubkey_ed25519_ecdsa_and_policy() -> TestResult {
    let harness = TestHarness::start(default_sftp_limits()).await?;

    let ed_key = PrivateKey::random(&mut rand::rng(), Algorithm::Ed25519)?;
    let ec_key = PrivateKey::random(
        &mut rand::rng(),
        Algorithm::Ecdsa {
            curve: russh::keys::EcdsaCurve::NistP256,
        },
    )?;
    let unknown_key = PrivateKey::random(&mut rand::rng(), Algorithm::Ed25519)?;

    {
        let mut st = harness.mock.state.lock().await;
        st.allowed_keys
            .insert(ed_key.public_key().public_key_bytes());
        st.allowed_keys
            .insert(ec_key.public_key().public_key_bytes());
    }

    // Ed25519 OK
    let mut c1 = harness.connect_client().await?;
    let res1 = c1
        .authenticate_publickey("alice", PrivateKeyWithHashAlg::new(Arc::new(ed_key), None))
        .await?;
    assert!(res1.success());

    // ECDSA P-256 OK
    let mut c2 = harness.connect_client().await?;
    let res2 = c2
        .authenticate_publickey("alice", PrivateKeyWithHashAlg::new(Arc::new(ec_key), None))
        .await?;
    assert!(res2.success());

    // Unregistered key rejected
    let mut c3 = harness.connect_client().await?;
    let res3 = c3
        .authenticate_publickey(
            "alice",
            PrivateKeyWithHashAlg::new(Arc::new(unknown_key), None),
        )
        .await?;
    assert!(!res3.success());

    // Password allowed
    let mut c4 = harness.connect_client().await?;
    let res4 = c4.authenticate_password("alice", "sftp-pass").await?;
    assert!(res4.success());

    // Require public key rejects password
    let mut req_pk = default_sftp_limits();
    req_pk.sftp_require_public_key = true;
    let _ = harness.limits_tx.send(req_pk);
    let mut c5 = harness.connect_client().await?;
    let res5 = c5.authenticate_password("alice", "sftp-pass").await?;
    assert!(!res5.success());

    // Password auth disabled rejects password
    let mut no_pw = default_sftp_limits();
    no_pw.sftp_allow_password_auth = false;
    let _ = harness.limits_tx.send(no_pw);
    let mut c6 = harness.connect_client().await?;
    let res6 = c6.authenticate_password("alice", "sftp-pass").await?;
    assert!(!res6.success());

    harness.shutdown.cancel();
    Ok(())
}

/// [test_sftp_hardening_rejects_exec_shell_and_non_sftp_subsystem] exec/shell/非 sftp サブシステム拒否を検証します。
#[tokio::test]
async fn test_sftp_hardening_rejects_exec_shell_and_non_sftp_subsystem() -> TestResult {
    let harness = TestHarness::start(default_sftp_limits()).await?;
    let mut client = harness.connect_client().await?;
    assert!(client
        .authenticate_password("alice", "sftp-pass")
        .await?
        .success());

    let mut ch_exec = client.channel_open_session().await?;
    ch_exec.exec(true, "id").await?;
    assert!(matches!(
        tokio::time::timeout(Duration::from_secs(2), ch_exec.wait()).await?,
        Some(russh::ChannelMsg::Failure)
    ));

    let mut ch_shell = client.channel_open_session().await?;
    ch_shell.request_shell(true).await?;
    assert!(matches!(
        tokio::time::timeout(Duration::from_secs(2), ch_shell.wait()).await?,
        Some(russh::ChannelMsg::Failure)
    ));

    let mut ch_sub = client.channel_open_session().await?;
    ch_sub.request_subsystem(true, "scp").await?;
    assert!(matches!(
        tokio::time::timeout(Duration::from_secs(2), ch_sub.wait()).await?,
        Some(russh::ChannelMsg::Failure)
    ));

    harness.shutdown.cancel();
    Ok(())
}

/// [test_sftp_v3_operations_full_lifecycle] SFTP v3 全基本操作・部分読み書き・エラーマッピングを検証します。
#[tokio::test]
async fn test_sftp_v3_operations_full_lifecycle() -> TestResult {
    let harness = TestHarness::start(default_sftp_limits()).await?;
    let mut client = harness.connect_client().await?;
    assert!(client
        .authenticate_password("alice", "sftp-pass")
        .await?
        .success());

    let channel = client.channel_open_session().await?;
    channel.request_subsystem(true, "sftp").await?;
    let sftp = SftpSession::new(channel.into_stream()).await?;

    // realpath escape clamp
    assert_eq!(sftp.canonicalize("/../../etc/passwd").await?, "/etc/passwd");

    // mkdir + stat/lstat
    sftp.create_dir("/work").await?;
    let dir_meta = sftp.metadata("/work").await?;
    assert!(dir_meta.is_dir());
    assert!(sftp.symlink_metadata("/work").await?.is_dir());

    // upload & download
    let mut wf = sftp.create("/work/hello.txt").await?;
    wf.write_all(b"Hello, JinraiSFTP!").await?;
    wf.shutdown().await?;

    let mut rf = sftp.open("/work/hello.txt").await?;
    let fmeta = rf.metadata().await?;
    assert_eq!(fmeta.len(), 18);
    let mut read_back = Vec::new();
    rf.read_to_end(&mut read_back).await?;
    rf.shutdown().await?;
    assert_eq!(read_back, b"Hello, JinraiSFTP!");

    // partial offset write & read
    let mut pf = sftp
        .open_with_flags("/work/hello.txt", OpenFlags::WRITE)
        .await?;
    pf.seek(std::io::SeekFrom::Start(7)).await?;
    pf.write_all(b"WORLD").await?;
    pf.shutdown().await?;

    let mut prf = sftp.open("/work/hello.txt").await?;
    prf.seek(std::io::SeekFrom::Start(7)).await?;
    let mut slice = [0u8; 5];
    let _ = prf.read_exact(&mut slice).await?;
    prf.shutdown().await?;
    assert_eq!(&slice, b"WORLD");

    // readdir
    let entries: Vec<_> = sftp.read_dir("/work").await?.collect();
    assert!(entries.iter().any(|e| e.file_name() == "hello.txt"));

    // setstat no-op Ok
    sftp.set_metadata("/work/hello.txt", FileAttributes::default())
        .await?;

    // symlink OpUnsupported
    let sym_err = sftp.symlink("/work/hello.txt", "/work/link").await;
    assert!(matches!(
        sym_err,
        Err(russh_sftp::client::error::Error::Status(s)) if s.status_code == StatusCode::OpUnsupported
    ));

    // NoSuchFile and no secret debug_message leakage
    let missing = sftp.metadata("/work/does-not-exist.txt").await;
    match missing {
        Err(russh_sftp::client::error::Error::Status(s)) => {
            assert_eq!(s.status_code, StatusCode::NoSuchFile);
            assert!(!s.error_message.contains("INTERNAL_SECRET_PATH"));
        }
        other => return Err(format!("expected NoSuchFile, got {other:?}").into()),
    }

    // rename, remove, rmdir
    sftp.rename("/work/hello.txt", "/work/renamed.txt").await?;
    sftp.remove_file("/work/renamed.txt").await?;
    sftp.remove_dir("/work").await?;

    harness.shutdown.cancel();
    Ok(())
}

/// [test_sftp_disconnect_cleans_unclosed_handles] 途中切断時に未クローズ書き込み・読み取りハンドルが解放されることを検証します。
#[tokio::test]
async fn test_sftp_disconnect_cleans_unclosed_handles() -> TestResult {
    let harness = TestHarness::start(default_sftp_limits()).await?;
    {
        let mut st = harness.mock.state.lock().await;
        st.files.insert(String::from("/read.bin"), vec![1u8; 64]);
    }

    let mut client = harness.connect_client().await?;
    assert!(client
        .authenticate_password("alice", "sftp-pass")
        .await?
        .success());
    let channel = client.channel_open_session().await?;
    channel.request_subsystem(true, "sftp").await?;
    let sftp = SftpSession::new(channel.into_stream()).await?;

    let mut wf = sftp.create("/leaked.bin").await?;
    wf.write_all(b"partial-data").await?;
    let _rf = sftp.open("/read.bin").await?;

    // Disconnect SSH abruptly BEFORE dropping file handles (otherwise File::drop sends SSH_FXP_CLOSE)
    client
        .disconnect(russh::Disconnect::ByApplication, "simulated crash", "en-US")
        .await?;
    tokio::time::sleep(Duration::from_millis(300)).await;
    drop(wf);
    drop(_rf);
    drop(sftp);
    drop(client);

    let st = harness.mock.state.lock().await;
    assert!(
        !st.aborted_writes.is_empty(),
        "expected AbortWrite to be called for unclosed write handle"
    );
    assert!(
        !st.aborted_reads.is_empty(),
        "expected CloseRead(completed=false) to be called for unclosed read handle"
    );

    harness.shutdown.cancel();
    Ok(())
}

/// [test_sftp_kick_and_graceful_shutdown] SessionRegistry::revoke_session による Kick 切断と停止処理を検証します。
#[tokio::test]
async fn test_sftp_kick_and_graceful_shutdown() -> TestResult {
    let harness = TestHarness::start(default_sftp_limits()).await?;
    let mut client = harness.connect_client().await?;
    assert!(client
        .authenticate_password("alice", "sftp-pass")
        .await?
        .success());

    // Revoke session token recorded in mock (sess-pw-1)
    assert!(harness.registry.revoke_session("sess-pw-1").await);
    tokio::time::sleep(Duration::from_millis(200)).await;

    let closed = harness.mock.state.lock().await.closed_sessions.clone();
    assert!(closed.iter().any(|t| t == "sess-pw-1"));

    harness.shutdown.cancel();
    Ok(())
}

/// [test_sftp_preferred_algorithms_are_hardened] SFTP サーバー設定から弱暗号・非 EtM MAC・圧縮・NIST ECDH・DH-GEX/DH-G14 が除外され、安全アルゴリズムと strict-kex が維持されることを検証します。
#[test]
fn test_sftp_preferred_algorithms_are_hardened() {
    use jinraiftpd_engine::sftp::build_ssh_server_config;

    for prefer_pqc in [true, false] {
        let mut limits = default_sftp_limits();
        limits.prefer_post_quantum_key_exchange = prefer_pqc;
        let cfg = build_ssh_server_config(&limits, Vec::new());
        let pref = &cfg.preferred;

        let kex_names: Vec<&str> = pref.kex.iter().map(|n| n.as_ref()).collect();
        let cipher_names: Vec<&str> = pref.cipher.iter().map(|n| n.as_ref()).collect();
        let mac_names: Vec<&str> = pref.mac.iter().map(|n| n.as_ref()).collect();
        let comp_names: Vec<&str> = pref.compression.iter().map(|n| n.as_ref()).collect();

        // KEX assertions
        assert_eq!(
            kex_names.contains(&"mlkem768x25519-sha256"),
            prefer_pqc,
            "PQC KEX must match prefer_post_quantum_key_exchange"
        );
        assert!(kex_names.contains(&"curve25519-sha256"));
        assert!(kex_names.contains(&"curve25519-sha256@libssh.org"));
        assert!(kex_names.contains(&"ext-info-s"));
        assert!(kex_names.contains(&"kex-strict-s-v00@openssh.com"));
        for weak in [
            "ecdh-sha2-nistp256",
            "ecdh-sha2-nistp384",
            "ecdh-sha2-nistp521",
            "diffie-hellman-group-exchange-sha256",
            "diffie-hellman-group14-sha256",
            "diffie-hellman-group14-sha1",
            "diffie-hellman-group1-sha1",
        ] {
            assert!(
                !kex_names.contains(&weak),
                "Weak or deprecated KEX '{weak}' must be excluded"
            );
        }

        // Cipher assertions (AEAD + CTR only, no CBC)
        assert_eq!(
            cipher_names,
            vec![
                "chacha20-poly1305@openssh.com",
                "aes256-gcm@openssh.com",
                "aes256-ctr",
                "aes192-ctr",
                "aes128-ctr",
            ]
        );
        for c in &cipher_names {
            assert!(!c.contains("cbc"), "CBC cipher '{c}' must be excluded");
        }

        // MAC assertions (EtM only)
        assert_eq!(
            mac_names,
            vec![
                "hmac-sha2-512-etm@openssh.com",
                "hmac-sha2-256-etm@openssh.com",
            ]
        );

        // Compression assertions (none only)
        assert_eq!(comp_names, vec!["none"]);
    }
}

/// [encode_pem_private_key] テスト用 PKCS#8 DER 秘密鍵を PEM ブロックへ変換します。
fn encode_pem_private_key(der: &[u8]) -> String {
    const TABLE: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut b64 = String::with_capacity(der.len().div_ceil(3) * 4);
    for chunk in der.chunks(3) {
        let b0 = chunk[0];
        let b1 = if chunk.len() > 1 { chunk[1] } else { 0 };
        let b2 = if chunk.len() > 2 { chunk[2] } else { 0 };
        b64.push(TABLE[(b0 >> 2) as usize] as char);
        b64.push(TABLE[(((b0 & 0x03) << 4) | (b1 >> 4)) as usize] as char);
        if chunk.len() > 1 {
            b64.push(TABLE[(((b1 & 0x0f) << 2) | (b2 >> 6)) as usize] as char);
        } else {
            b64.push('=');
        }
        if chunk.len() > 2 {
            b64.push(TABLE[(b2 & 0x3f) as usize] as char);
        } else {
            b64.push('=');
        }
    }
    let mut out = String::from("-----BEGIN PRIVATE KEY-----\n");
    for line in b64.as_bytes().chunks(64) {
        if let Ok(s) = std::str::from_utf8(line) {
            out.push_str(s);
            out.push('\n');
        }
    }
    out.push_str("-----END PRIVATE KEY-----\n");
    out
}

/// [test_sftp_ed25519_pkcs8_host_key_decode_and_handshake] BouncyCastle 互換の RFC 8410 PKCS#8 Ed25519 PEM ホスト鍵が decode_ssh_host_keys で復号でき、実 SFTP ハンドシェイク・認証が成立することを検証します。
#[tokio::test]
async fn test_sftp_ed25519_pkcs8_host_key_decode_and_handshake() -> TestResult {
    use jinraiftpd_engine::ipc::proto::v1::SshHostKeyData;
    use jinraiftpd_engine::sftp::decode_ssh_host_keys;

    // RFC 8410 Ed25519 PrivateKeyInfo DER prefix (BouncyCastle PrivateKeyInfoFactory と同一構造)
    const PKCS8_ED25519_PREFIX: [u8; 16] = [
        0x30, 0x2e, 0x02, 0x01, 0x00, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x04, 0x22, 0x04,
        0x20,
    ];
    let mut der = Vec::with_capacity(48);
    der.extend_from_slice(&PKCS8_ED25519_PREFIX);
    der.extend_from_slice(&[0x42u8; 32]);
    let pkcs8_pem = encode_pem_private_key(&der);

    let decoded = decode_ssh_host_keys(&[SshHostKeyData {
        algorithm: String::from("ssh-ed25519"),
        private_key_pem: pkcs8_pem,
        fingerprint_sha256: String::from("SHA256:test"),
    }]);
    assert_eq!(
        decoded.len(),
        1,
        "BouncyCastle-compatible PKCS#8 Ed25519 PEM must decode"
    );
    let host_key = decoded
        .into_iter()
        .next()
        .ok_or("Expected decoded Ed25519 host key")?;
    assert_eq!(host_key.algorithm(), Algorithm::Ed25519);

    let harness = TestHarness::start_with_host_key(default_sftp_limits(), host_key).await?;
    let mut client = harness.connect_client().await?;
    assert!(client
        .authenticate_password("alice", "sftp-pass")
        .await?
        .success());
    let channel = client.channel_open_session().await?;
    channel.request_subsystem(true, "sftp").await?;
    let _sftp = SftpSession::new(channel.into_stream()).await?;

    harness.shutdown.cancel();
    Ok(())
}
