//! ============================================================================
//! ファイル名 : client.rs
//! 機能概要   : ホストプロセスとの gRPC IPC クライアント接続・エンジン登録・双方向イベント監視
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-27
//! ============================================================================

use hyper_util::rt::TokioIo;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::time::Duration;
use thiserror::Error;
use tokio::sync::mpsc;
use tokio_stream::wrappers::ReceiverStream;
use tokio_util::sync::CancellationToken;
use tonic::transport::{Channel, Endpoint};
use tower::service_fn;
use tracing::{error, info, warn};

use crate::ipc::error_mapping::error_code_from_i32;
use crate::ipc::proto::v1::engine_control_service_client::EngineControlServiceClient;
use crate::ipc::proto::v1::host_command_event::Command as HostCommand;
use crate::ipc::proto::v1::{
    AbortWriteRequest, AbortWriteResponse, AuthenticatePublicKeyRequest, AuthenticateRequest,
    AuthenticateResponse, CloseReadRequest, CloseReadResponse, CloseSessionRequest,
    CloseSessionResponse, CommitWriteRequest, CommitWriteResponse, CreateDirectoryRequest,
    CreateDirectoryResponse, DeleteEntryRequest, DeleteEntryResponse, EngineEvent, ErrorCode,
    ListDirectoryRequest, ListDirectoryResponse, MoveEntryRequest, MoveEntryResponse,
    OpenReadRequest, OpenReadResponse, OpenWriteRequest, OpenWriteResponse, ReadAtRequest,
    ReadAtResponse, RegisterEngineRequest, RemoveDirectoryRequest, RemoveDirectoryResponse,
    RuntimeLimits, StatRequest, StatResponse, WriteAtRequest, WriteAtResponse, WriteMode,
};
use crate::protocol::redact_sensitive;
use crate::session::SessionRegistry;

pub const PROTOCOL_MAJOR_VERSION: u32 = 1;

#[derive(Debug, Clone)]
pub enum IpcEndpoint {
    WindowsNamedPipe(String),
    UnixSocket(PathBuf),
}

impl Default for IpcEndpoint {
    /// [default] OS に応じた既定の IPC エンドポイント（Windows 名前付きパイプ / Unix ソケット）を生成します。
    ///
    /// # 戻り値
    /// プラットフォーム既定の `IpcEndpoint` を返します。
    ///
    /// # 注意点
    /// 特になし。
    fn default() -> Self {
        #[cfg(windows)]
        {
            Self::WindowsNamedPipe(String::from(r"\\.\pipe\JinraiFTPD.Engine.default"))
        }
        #[cfg(not(windows))]
        {
            Self::UnixSocket(PathBuf::from("/run/jinraiftpd/ipc.sock"))
        }
    }
}

#[derive(Debug, Error)]
pub enum IpcError {
    #[error("IPC transport connection failed: {0}")]
    Transport(String),
    #[error("gRPC RPC failed: {0}")]
    Rpc(#[source] Box<tonic::Status>),
    #[error("protocol version mismatch: expected {expected}, got {actual}")]
    ProtocolVersionMismatch { expected: u32, actual: u32 },
    #[error("engine registration rejected with error code {0:?}")]
    RegistrationRejected(ErrorCode),
}

impl From<tonic::Status> for IpcError {
    /// [from] `tonic::Status` をヒープ確保した `IpcError::Rpc` へ変換します。
    ///
    /// # 引数
    /// * `status` - gRPC 呼び出しから返却された `tonic::Status`
    ///
    /// # 戻り値
    /// `Box<tonic::Status>` を内包する `IpcError::Rpc` を返します。
    ///
    /// # 注意点
    /// `IpcError` のスタックサイズ肥大化（`clippy::result_large_err`）を防ぐため `Box` 化しています。
    fn from(status: tonic::Status) -> Self {
        Self::Rpc(Box::new(status))
    }
}

#[derive(Clone)]
pub struct IpcClient {
    inner: EngineControlServiceClient<Channel>,
    healthy: Arc<AtomicBool>,
    pub engine_id: String,
}

impl IpcClient {
    /// [from_channel] 既存の tonic `Channel` から `IpcClient` を生成します。
    ///
    /// # 引数
    /// * `channel` - 接続済みの gRPC `Channel`
    /// * `engine_id` - このエンジンインスタンスの識別子
    ///
    /// # 戻り値
    /// 初期化された `IpcClient` を返します。
    ///
    /// # 注意点
    /// 単体テスト・結合テストからインプロセス gRPC サーバーへ接続する用途でも使用されます。
    pub fn from_channel(channel: Channel, engine_id: String) -> Self {
        Self {
            inner: EngineControlServiceClient::new(channel),
            healthy: Arc::new(AtomicBool::new(true)),
            engine_id,
        }
    }

    /// [connect] 指定された IPC エンドポイントへリトライ付きで接続し、`IpcClient` を生成します。
    ///
    /// # 引数
    /// * `endpoint` - 接続先の IPC エンドポイント
    /// * `engine_id` - このエンジンインスタンスの識別子
    ///
    /// # 戻り値
    /// 接続に成功した場合は `Ok(Self)`、最大リトライ回数（15 回）超過時は `Err(IpcError::Transport)` を返します。
    ///
    /// # 注意点
    /// 接続失敗時は 200ms 間隔で最大 15 回再試行します。
    pub async fn connect(endpoint: IpcEndpoint, engine_id: String) -> Result<Self, IpcError> {
        let mut last_err = String::new();
        for attempt in 0..15 {
            let target = endpoint.clone();
            let res = Endpoint::from_static("http://localhost")
                .connect_timeout(Duration::from_secs(5))
                .connect_with_connector(service_fn(move |_: tonic::transport::Uri| {
                    let t = target.clone();
                    async move { connect_platform_stream(t).await }
                }))
                .await;

            match res {
                Ok(channel) => {
                    return Ok(Self {
                        inner: EngineControlServiceClient::new(channel),
                        healthy: Arc::new(AtomicBool::new(true)),
                        engine_id,
                    });
                }
                Err(e) => {
                    last_err = e.to_string();
                    if attempt < 14 {
                        tokio::time::sleep(Duration::from_millis(200)).await;
                    }
                }
            }
        }

        Err(IpcError::Transport(last_err))
    }

    /// [client] 内部の tonic gRPC クライアントのクローンを取得します。
    ///
    /// # 戻り値
    /// `EngineControlServiceClient<Channel>` を返します。
    ///
    /// # 注意点
    /// `Channel` は内部で `Arc` 共有されており安価にクローンできます。
    pub fn client(&self) -> EngineControlServiceClient<Channel> {
        self.inner.clone()
    }

    /// [is_healthy] IPC 接続が現在健全（利用可能）とみなされているかを返します。
    ///
    /// # 戻り値
    /// 健全な場合は `true`、不健全とマークされている場合は `false` を返します。
    ///
    /// # 注意点
    /// `Ordering::Acquire` で状態をロードします。
    pub fn is_healthy(&self) -> bool {
        self.healthy.load(Ordering::Acquire)
    }

    /// [mark_unhealthy] IPC 接続状態を不健全（`false`）としてマークします。
    ///
    /// # 注意点
    /// `Ordering::Release` で状態をストアします。
    pub fn mark_unhealthy(&self) {
        self.healthy.store(false, Ordering::Release);
    }

    /// [register_engine] ホストへエンジンを登録し、プロトコルバージョン検証後にランタイム制限設定を取得します。
    ///
    /// # 引数
    /// * `engine_version` - エンジンのバージョン文字列
    ///
    /// # 戻り値
    /// 登録成功時は `Ok(RuntimeLimits)`、バージョン不一致時は `Err(IpcError::ProtocolVersionMismatch)`、拒否時は `Err(IpcError::RegistrationRejected)` を返します。
    ///
    /// # 注意点
    /// 登録失敗時は接続状態を不健全にマークします。ホストから制限値が省略された場合はデフォルト値を返します。
    pub async fn register_engine(&self, engine_version: &str) -> Result<RuntimeLimits, IpcError> {
        let mut client = self.inner.clone();
        let req = RegisterEngineRequest {
            engine_id: self.engine_id.clone(),
            protocol_major_version: PROTOCOL_MAJOR_VERSION,
            engine_version: engine_version.to_string(),
            pid: std::process::id(),
        };

        let resp = client.register_engine(req).await?.into_inner();
        let code = resp
            .status
            .as_ref()
            .map(|s| error_code_from_i32(s.code))
            .unwrap_or(ErrorCode::InternalError);

        if code == ErrorCode::EngineVersionUnsupported
            || resp.protocol_major_version != PROTOCOL_MAJOR_VERSION
        {
            self.mark_unhealthy();
            return Err(IpcError::ProtocolVersionMismatch {
                expected: PROTOCOL_MAJOR_VERSION,
                actual: resp.protocol_major_version,
            });
        }

        if code != ErrorCode::Ok {
            self.mark_unhealthy();
            return Err(IpcError::RegistrationRejected(code));
        }

        self.healthy.store(true, Ordering::Release);
        Ok(resp.limits.unwrap_or(RuntimeLimits {
            chunk_size_bytes: 131_072,
            max_connections: 100,
            max_connections_per_ip: 10,
            unary_rpc_timeout_ms: 5_000,
            handle_idle_timeout_seconds: 300,
            max_handle_lifetime_seconds: 86_400,
            global_bandwidth_limit_bps: 0,
            check_data_connection_ip: true,
            prefer_post_quantum_key_exchange: true,
            ..Default::default()
        }))
    }

    /// [spawn_event_watcher] 双方向ストリーミング `WatchEngineEvents` を開始し、ホスト制御コマンドを処理するタスクを起動します。
    ///
    /// # 引数
    /// * `rx` - ホストへ送信する `EngineEvent` の受信チャネル
    /// * `registry` - セッションおよび転送キャンセル制御用のレジストリ
    /// * `limits_tx` - 設定更新コマンド受信時に新しい `RuntimeLimits` を通知するチャネル（省略可）
    /// * `shutdown_token` - 監視ループ停止用のキャンセルトークン
    ///
    /// # 戻り値
    /// 起動された監視タスクの `JoinHandle<()>` を返します。
    ///
    /// # 注意点
    /// ストリームが切断またはエラー終了した場合は接続を不健全にマークしてタスクを終了します。
    pub fn spawn_event_watcher(
        &self,
        rx: mpsc::Receiver<EngineEvent>,
        registry: SessionRegistry,
        limits_tx: Option<tokio::sync::watch::Sender<RuntimeLimits>>,
        shutdown_token: CancellationToken,
    ) -> tokio::task::JoinHandle<()> {
        let ipc = self.clone();
        tokio::spawn(async move {
            let mut client = ipc.client();
            let outbound = ReceiverStream::new(rx);
            let stream_result = tokio::select! {
                _ = shutdown_token.cancelled() => {
                    info!("Stopping WatchEngineEvents setup on shutdown");
                    return;
                }
                res = client.watch_engine_events(outbound) => res,
            };

            let mut inbound = match stream_result {
                Ok(resp) => resp.into_inner(),
                Err(status) => {
                    if !shutdown_token.is_cancelled() && status.code() != tonic::Code::Cancelled {
                        error!(code = ?status.code(), "Failed to open WatchEngineEvents stream");
                    }
                    ipc.mark_unhealthy();
                    return;
                }
            };

            loop {
                tokio::select! {
                    _ = shutdown_token.cancelled() => {
                        info!("Stopping WatchEngineEvents loop on shutdown");
                        break;
                    }
                    msg = inbound.message() => {
                        match msg {
                            Ok(Some(cmd_evt)) => {
                                handle_host_command(
                                    cmd_evt.command,
                                    &registry,
                                    limits_tx.as_ref(),
                                    &shutdown_token,
                                )
                                .await;
                            }
                            Ok(None) => {
                                if !shutdown_token.is_cancelled() {
                                    warn!("WatchEngineEvents stream closed by host");
                                }
                                ipc.mark_unhealthy();
                                break;
                            }
                            Err(status) => {
                                if !shutdown_token.is_cancelled() && status.code() != tonic::Code::Cancelled {
                                    error!(code = ?status.code(), "WatchEngineEvents stream error");
                                }
                                ipc.mark_unhealthy();
                                break;
                            }
                        }
                    }
                }
            }
        })
    }

    /// [authenticate_password] パスワード認証 RPC（`Authenticate`）を呼び出します。
    ///
    /// # 引数
    /// * `username` - 認証ユーザー名
    /// * `password` - 認証パスワード（ログ出力不可）
    /// * `client_ip` - 接続元クライアント IP アドレス文字列
    /// * `client_port` - 接続元クライアントポート番号
    /// * `is_tls` - 暗号化チャネル上の認証かどうか
    /// * `protocol` - 接続プロトコル名（`"SFTP"` / `"FTPS"` / `"FTP"`）
    ///
    /// # 戻り値
    /// 認証結果レスポンス `AuthenticateResponse`。
    ///
    /// # 注意点
    /// パスワードの生値はログへ絶対に出力しません。
    #[allow(clippy::too_many_arguments)]
    pub async fn authenticate_password(
        &self,
        username: String,
        password: String,
        client_ip: String,
        client_port: u32,
        is_tls: bool,
        protocol: &str,
        key_exchange_algorithm: String,
        is_post_quantum_kex: bool,
    ) -> Result<AuthenticateResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .authenticate(AuthenticateRequest {
                engine_id: self.engine_id.clone(),
                username,
                password,
                client_ip,
                client_port,
                is_tls,
                protocol: protocol.to_string(),
                key_exchange_algorithm,
                is_post_quantum_kex,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [authenticate_public_key] SSH 公開鍵認証 RPC（`AuthenticatePublicKey`）を呼び出します。
    ///
    /// # 引数
    /// * `username` - 認証ユーザー名
    /// * `public_key_blob` - OpenSSH wire 形式の公開鍵バイト列
    /// * `algorithm` - 検証済み署名アルゴリズム名（例: `"ssh-ed25519"`）
    /// * `client_ip` - 接続元クライアント IP アドレス文字列
    /// * `client_port` - 接続元クライアントポート番号
    /// * `session_id` - SSH セッション識別子
    /// * `protocol` - 接続プロトコル名（`"SFTP"`）
    ///
    /// # 戻り値
    /// 認証結果レスポンス `AuthenticateResponse`。
    ///
    /// # 注意点
    /// 必ず署名検証完了後のコールバックからのみ呼び出してください。
    #[allow(clippy::too_many_arguments)]
    pub async fn authenticate_public_key(
        &self,
        username: String,
        public_key_blob: Vec<u8>,
        algorithm: String,
        client_ip: String,
        client_port: u32,
        session_id: String,
        protocol: &str,
        key_exchange_algorithm: String,
        is_post_quantum_kex: bool,
    ) -> Result<AuthenticateResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .authenticate_public_key(AuthenticatePublicKeyRequest {
                engine_id: self.engine_id.clone(),
                username,
                public_key_blob,
                algorithm,
                client_ip,
                client_port,
                session_id,
                protocol: protocol.to_string(),
                key_exchange_algorithm,
                is_post_quantum_kex,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [close_session] セッション終了 RPC（`CloseSession`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 終了対象のセッショントークン
    /// * `reason` - 切断理由文字列
    ///
    /// # 戻り値
    /// `CloseSessionResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn close_session(
        &self,
        session_token: String,
        reason: &str,
    ) -> Result<CloseSessionResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .close_session(CloseSessionRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                reason: reason.to_string(),
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [stat] 仮想パスの属性取得 RPC（`Stat`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `current_virtual_cwd` - 基準仮想ディレクトリ
    /// * `target_path` - 属性取得対象の仮想パス
    ///
    /// # 戻り値
    /// `StatResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn stat(
        &self,
        session_token: String,
        current_virtual_cwd: String,
        target_path: String,
    ) -> Result<StatResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .stat(StatRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                current_virtual_cwd,
                target_path,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [list_directory] 仮想ディレクトリ一覧取得ストリーミング RPC（`ListDirectory`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `current_virtual_cwd` - 基準仮想ディレクトリ
    /// * `target_path` - 一覧取得対象の仮想パス
    /// * `batch_size` - 1 応答あたりの最大エントリ数
    ///
    /// # 戻り値
    /// `tonic::Streaming<ListDirectoryResponse>`。
    ///
    /// # 注意点
    /// メモリ圧迫防止のため呼び出し側でチャンク単位に消費してください。
    pub async fn list_directory(
        &self,
        session_token: String,
        current_virtual_cwd: String,
        target_path: String,
        batch_size: u32,
    ) -> Result<tonic::Streaming<ListDirectoryResponse>, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .list_directory(ListDirectoryRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                current_virtual_cwd,
                target_path,
                batch_size,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [create_directory] 仮想ディレクトリ作成 RPC（`CreateDirectory`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `current_virtual_cwd` - 基準仮想ディレクトリ
    /// * `target_path` - 作成対象の仮想パス
    ///
    /// # 戻り値
    /// `CreateDirectoryResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn create_directory(
        &self,
        session_token: String,
        current_virtual_cwd: String,
        target_path: String,
    ) -> Result<CreateDirectoryResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .create_directory(CreateDirectoryRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                current_virtual_cwd,
                target_path,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [delete_entry] 仮想ファイルまたはディレクトリ削除 RPC（`DeleteEntry`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `current_virtual_cwd` - 基準仮想ディレクトリ
    /// * `target_path` - 削除対象の仮想パス
    /// * `directory_only` - ディレクトリのみ対象とする場合は `true`
    ///
    /// # 戻り値
    /// `DeleteEntryResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn delete_entry(
        &self,
        session_token: String,
        current_virtual_cwd: String,
        target_path: String,
        directory_only: bool,
    ) -> Result<DeleteEntryResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .delete_entry(DeleteEntryRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                current_virtual_cwd,
                target_path,
                directory_only,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [remove_directory] 空の仮想ディレクトリ削除 RPC（`RemoveDirectory`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `current_virtual_cwd` - 基準仮想ディレクトリ
    /// * `target_path` - 削除対象の仮想ディレクトリパス
    ///
    /// # 戻り値
    /// `RemoveDirectoryResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn remove_directory(
        &self,
        session_token: String,
        current_virtual_cwd: String,
        target_path: String,
    ) -> Result<RemoveDirectoryResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .remove_directory(RemoveDirectoryRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                current_virtual_cwd,
                target_path,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [move_entry] 仮想エントリ移動・リネーム RPC（`MoveEntry`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `current_virtual_cwd` - 基準仮想ディレクトリ
    /// * `source_path` - 移動元の仮想パス
    /// * `destination_path` - 移動先の仮想パス
    ///
    /// # 戻り値
    /// `MoveEntryResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn move_entry(
        &self,
        session_token: String,
        current_virtual_cwd: String,
        source_path: String,
        destination_path: String,
    ) -> Result<MoveEntryResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .move_entry(MoveEntryRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                current_virtual_cwd,
                source_path,
                destination_path,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [open_read] 読み取りハンドル発行 RPC（`OpenRead`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `transfer_id` - 転送識別子
    /// * `current_virtual_cwd` - 基準仮想ディレクトリ
    /// * `target_path` - 対象仮想ファイルパス
    /// * `offset` - 初期オフセット
    /// * `length` - 読み取り予定長（0 は末尾まで）
    ///
    /// # 戻り値
    /// `OpenReadResponse`。
    ///
    /// # 注意点
    /// 取得したハンドルは必ず `close_read` で解放してください。
    pub async fn open_read(
        &self,
        session_token: String,
        transfer_id: String,
        current_virtual_cwd: String,
        target_path: String,
        offset: i64,
        length: i64,
    ) -> Result<OpenReadResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .open_read(OpenReadRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                transfer_id,
                current_virtual_cwd,
                target_path,
                offset,
                length,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [read_at] 任意オフセット読み取り RPC（`ReadAt`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `read_handle` - 発行済み読み取りハンドル
    /// * `offset` - 読み取り開始オフセット
    /// * `length` - 読み取り要求バイト長
    ///
    /// # 戻り値
    /// `ReadAtResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn read_at(
        &self,
        session_token: String,
        read_handle: String,
        offset: i64,
        length: u32,
    ) -> Result<ReadAtResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .read_at(ReadAtRequest {
                engine_id: self.engine_id.clone(),
                read_handle,
                offset,
                length,
                session_token,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [close_read] 読み取りハンドル解放 RPC（`CloseRead`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `read_handle` - 解放対象の読み取りハンドル
    /// * `completed` - 正常完了かどうか
    /// * `bytes_sent` - 送信済みバイト数
    ///
    /// # 戻り値
    /// `CloseReadResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn close_read(
        &self,
        session_token: String,
        read_handle: String,
        completed: bool,
        bytes_sent: i64,
    ) -> Result<CloseReadResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .close_read(CloseReadRequest {
                engine_id: self.engine_id.clone(),
                read_handle,
                completed,
                bytes_sent,
                session_token,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [open_write] 書き込みハンドル発行 RPC（`OpenWrite`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `transfer_id` - 転送識別子
    /// * `current_virtual_cwd` - 基準仮想ディレクトリ
    /// * `target_path` - 対象仮想ファイルパス
    /// * `mode` - 書き込みモード
    /// * `resume_offset` - 再開オフセット
    /// * `require_existing` - 既存ファイル必須かどうか（SFTP で `CREATE` フラグ未指定時）
    ///
    /// # 戻り値
    /// `OpenWriteResponse`。
    ///
    /// # 注意点
    /// 取得したハンドルは正常クローズ時に `commit_write`、異常・切断時に `abort_write` を必ず呼び出してください。
    #[allow(clippy::too_many_arguments)]
    pub async fn open_write(
        &self,
        session_token: String,
        transfer_id: String,
        current_virtual_cwd: String,
        target_path: String,
        mode: WriteMode,
        resume_offset: i64,
        require_existing: bool,
    ) -> Result<OpenWriteResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .open_write(OpenWriteRequest {
                engine_id: self.engine_id.clone(),
                session_token,
                transfer_id,
                current_virtual_cwd,
                target_path,
                mode: mode as i32,
                resume_offset,
                require_existing,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [write_at] 任意オフセット書き込み RPC（`WriteAt`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `write_handle` - 発行済み書き込みハンドル
    /// * `offset` - 書き込み開始オフセット
    /// * `data` - 書き込むデータバイト列
    ///
    /// # 戻り値
    /// `WriteAtResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn write_at(
        &self,
        session_token: String,
        write_handle: String,
        offset: i64,
        data: Vec<u8>,
    ) -> Result<WriteAtResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .write_at(WriteAtRequest {
                engine_id: self.engine_id.clone(),
                write_handle,
                offset,
                data,
                session_token,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [commit_write] 書き込みハンドル確定 RPC（`CommitWrite`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `write_handle` - 確定対象の書き込みハンドル
    /// * `idempotency_key` - 冪等性キー
    /// * `expected_total_bytes` - 期待される総サイズ（不明時は負数または実測値）
    ///
    /// # 戻り値
    /// `CommitWriteResponse`。
    ///
    /// # 注意点
    /// Host 側で ClamAV 検証フックおよびクォータ再計算が実行されます。
    pub async fn commit_write(
        &self,
        session_token: String,
        write_handle: String,
        idempotency_key: String,
        expected_total_bytes: i64,
    ) -> Result<CommitWriteResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .commit_write(CommitWriteRequest {
                engine_id: self.engine_id.clone(),
                write_handle,
                idempotency_key,
                expected_total_bytes,
                session_token,
            })
            .await?;
        Ok(resp.into_inner())
    }

    /// [abort_write] 書き込みハンドル中断・破棄 RPC（`AbortWrite`）を呼び出します。
    ///
    /// # 引数
    /// * `session_token` - 認証済みセッショントークン
    /// * `write_handle` - 中断対象の書き込みハンドル
    /// * `reason` - 中断理由文字列
    ///
    /// # 戻り値
    /// `AbortWriteResponse`。
    ///
    /// # 注意点
    /// 特になし。
    pub async fn abort_write(
        &self,
        session_token: String,
        write_handle: String,
        reason: &str,
    ) -> Result<AbortWriteResponse, IpcError> {
        let mut client = self.inner.clone();
        let resp = client
            .abort_write(AbortWriteRequest {
                engine_id: self.engine_id.clone(),
                write_handle,
                reason: reason.to_string(),
                session_token,
            })
            .await?;
        Ok(resp.into_inner())
    }
}

/// [handle_host_command] ホストから受信した制御コマンドを種別ごとにディスパッチして実行します。
///
/// # 引数
/// * `command` - ホストからの制御コマンド（`None` の場合は何もしない）
/// * `registry` - セッション切断・転送キャンセル対象のレジストリ
/// * `limits_tx` - `RuntimeLimits` 更新通知用チャネル
/// * `shutdown_token` - シャットダウンコマンド時にキャンセルするトークン
///
/// # 注意点
/// `ForceDisconnect` のログ出力時は `redact_sensitive` でセッショントークンをマスクします。
async fn handle_host_command(
    command: Option<HostCommand>,
    registry: &SessionRegistry,
    limits_tx: Option<&tokio::sync::watch::Sender<RuntimeLimits>>,
    shutdown_token: &CancellationToken,
) {
    match command {
        Some(HostCommand::ForceDisconnect(cmd)) => {
            info!(
                session_token = redact_sensitive(&cmd.session_token),
                reason = %cmd.reason,
                "Received ForceDisconnectSessionCommand"
            );
            registry.revoke_session(&cmd.session_token).await;
        }
        Some(HostCommand::CancelTransfer(cmd)) => {
            info!(
                transfer_id = %cmd.transfer_id,
                reason = %cmd.reason,
                "Received CancelTransferCommand"
            );
            registry.cancel_transfer(&cmd.transfer_id).await;
        }
        Some(HostCommand::ConfigUpdated(cmd)) => {
            info!(
                new_generation = cmd.new_config_generation,
                "Received ConfigGenerationUpdatedCommand"
            );
            if let (Some(tx), Some(new_limits)) = (limits_tx, cmd.limits) {
                let _ = tx.send(new_limits);
            }
        }
        Some(HostCommand::Shutdown(cmd)) => {
            info!(
                graceful = cmd.graceful,
                drain_timeout_seconds = cmd.drain_timeout_seconds,
                "Received ShutdownEngineCommand"
            );
            shutdown_token.cancel();
        }
        None => {}
    }
}

/// [connect_platform_stream] Windows 環境向けに名前付きパイプへ接続し、`TokioIo` ラッパーを返します。
///
/// # 引数
/// * `endpoint` - 接続先 `IpcEndpoint`（`WindowsNamedPipe` のみ対応）
///
/// # 戻り値
/// 接続された名前付きパイプストリームの `Ok(TokioIo<NamedPipeClient>)`、未対応種別や接続失敗時は `Err(std::io::Error)` を返します。
///
/// # 注意点
/// `UnixSocket` が指定された場合は `Unsupported` エラーを返します。
#[cfg(windows)]
async fn connect_platform_stream(
    endpoint: IpcEndpoint,
) -> Result<TokioIo<tokio::net::windows::named_pipe::NamedPipeClient>, std::io::Error> {
    match endpoint {
        IpcEndpoint::WindowsNamedPipe(pipe_name) => {
            let client = tokio::net::windows::named_pipe::ClientOptions::new().open(&pipe_name)?;
            Ok(TokioIo::new(client))
        }
        IpcEndpoint::UnixSocket(_) => Err(std::io::Error::new(
            std::io::ErrorKind::Unsupported,
            "Unix domain socket endpoint is not configured for Windows named pipe connector",
        )),
    }
}

/// [connect_platform_stream] 非 Windows 環境向けに Unix ドメインソケットへ接続し、`TokioIo` ラッパーを返します。
///
/// # 引数
/// * `endpoint` - 接続先 `IpcEndpoint`（`UnixSocket` のみ対応）
///
/// # 戻り値
/// 接続された Unix ソケットストリームの `Ok(TokioIo<UnixStream>)`、未対応種別や接続失敗時は `Err(std::io::Error)` を返します。
///
/// # 注意点
/// `WindowsNamedPipe` が指定された場合は `Unsupported` エラーを返します。
#[cfg(not(windows))]
async fn connect_platform_stream(
    endpoint: IpcEndpoint,
) -> Result<TokioIo<tokio::net::UnixStream>, std::io::Error> {
    match endpoint {
        IpcEndpoint::UnixSocket(path) => {
            let stream = tokio::net::UnixStream::connect(&path).await?;
            Ok(TokioIo::new(stream))
        }
        IpcEndpoint::WindowsNamedPipe(_) => Err(std::io::Error::new(
            std::io::ErrorKind::Unsupported,
            "Named pipe endpoint is only supported on Windows",
        )),
    }
}
