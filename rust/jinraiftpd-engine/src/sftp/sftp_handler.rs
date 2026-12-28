//! ============================================================================
//! ファイル名 : sftp_handler.rs
//! 機能概要   : russh-sftp v3 サーバーハンドラ実装（全ファイル操作を gRPC IPC へ委譲・切断時ハンドル自動解放）
//! 作成者     : momo-i
//! 作成日     : 2026-12-27
//! 更新日     : 2026-12-27
//! ============================================================================

use std::collections::{HashMap, VecDeque};
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::Arc;

use russh_sftp::protocol::{
    Attrs, Data, File, FileAttributes, Handle, Name, OpenFlags, Status, StatusCode, Version,
};
use russh_sftp::server::StatusReply;
use tokio::sync::{mpsc, oneshot, watch, Mutex};
use tokio_util::sync::CancellationToken;
use tracing::debug;

use crate::ipc::error_mapping::error_code_from_i32;
use crate::ipc::proto::v1::{EngineEvent, ErrorCode, RuntimeLimits, SessionCommandEvent};
use crate::ipc::IpcClient;
use crate::metrics::EngineMetrics;
use crate::server::{next_transfer_id, TRANSFER_SEQ};
use crate::transfer::TokenBucket;

use super::handles::{
    cleanup_unclosed_handles, effective_bandwidth_bps, map_open_flags_to_write_mode,
    OpenSftpHandle, SftpHandleTable, SftpSessionInfo,
};
use super::path::{
    ipc_error_to_sftp_status, normalize_sftp_path, vfs_entry_to_file_attributes,
    vfs_entry_to_sftp_file,
};

/// 1 SFTP セッションあたり同時に開ける最大ハンドル数。
pub const MAX_OPEN_HANDLES: usize = 64;

/// 1 回の `readdir` でクライアントへ返却する最大エントリ数。
const READDIR_CHUNK_SIZE: usize = 64;

/// `list_directory` RPC の 1 バッチ要求件数。
const LIST_BATCH_SIZE: u32 = 128;

/// SFTP v3 サブシステム要求を gRPC IPC へ委譲するハンドラ構造体です。
pub struct SftpSubsystemHandler {
    ipc: IpcClient,
    session: SftpSessionInfo,
    limits_rx: watch::Receiver<RuntimeLimits>,
    event_tx: mpsc::Sender<EngineEvent>,
    metrics: Arc<EngineMetrics>,
    session_cancel: CancellationToken,
    handles: SftpHandleTable,
    handle_seq: AtomicU64,
    initialized: bool,
    download_bps: u64,
    upload_bps: u64,
    download_bucket: TokenBucket,
    upload_bucket: TokenBucket,
    _cleanup_signal: oneshot::Sender<()>,
}

impl SftpSubsystemHandler {
    /// [new] 認証済み SFTP サブシステムハンドラを生成し、切断時の未クローズハンドル自動解放タスクを起動します。
    ///
    /// # 引数
    /// * `ipc` - gRPC IPC クライアント
    /// * `session` - 認証済み SFTP セッション情報
    /// * `limits_rx` - 最新のランタイム制限設定チャネル
    /// * `event_tx` - 管理画面・テレメトリ向けイベント送信チャネル
    /// * `metrics` - エンジンメトリクス集計器
    /// * `session_cancel` - セッション切断キャンセルトークン
    ///
    /// # 戻り値
    /// 初期化された `SftpSubsystemHandler` インスタンス
    ///
    /// # 注意点
    /// `SftpSubsystemHandler` がドロップされると自動的に未クローズの `Write` ハンドルへ `AbortWrite`、`Read` ハンドルへ `CloseRead` が送信されます。
    pub fn new(
        ipc: IpcClient,
        session: SftpSessionInfo,
        limits_rx: watch::Receiver<RuntimeLimits>,
        event_tx: mpsc::Sender<EngineEvent>,
        metrics: Arc<EngineMetrics>,
        session_cancel: CancellationToken,
    ) -> Self {
        let handles: SftpHandleTable = Arc::new(Mutex::new(HashMap::new()));
        let (cleanup_tx, cleanup_rx) = oneshot::channel::<()>();

        let cur_limits = limits_rx.borrow().clone();
        let (dl_bps, ul_bps) = effective_bandwidth_bps(&cur_limits, &session);

        // 切断・チャンネル終了時に必ず未クローズハンドルを解放する監視タスク
        let cleanup_handles = handles.clone();
        let cleanup_ipc = ipc.clone();
        let cleanup_token = session.session_token.clone();
        let cleanup_metrics = metrics.clone();
        tokio::spawn(async move {
            let _ = cleanup_rx.await;
            cleanup_unclosed_handles(
                &cleanup_handles,
                &cleanup_ipc,
                &cleanup_token,
                &cleanup_metrics,
            )
            .await;
        });

        Self {
            ipc,
            session,
            limits_rx,
            event_tx,
            metrics,
            session_cancel,
            handles,
            handle_seq: AtomicU64::new(1),
            initialized: false,
            download_bps: dl_bps,
            upload_bps: ul_bps,
            download_bucket: TokenBucket::new(dl_bps),
            upload_bucket: TokenBucket::new(ul_bps),
            _cleanup_signal: cleanup_tx,
        }
    }

    /// [next_handle_id] この SFTP セッション内で一意な不透明ハンドル ID を生成します。
    ///
    /// # 戻り値
    /// `sftp-<連番>` 形式のハンドル ID 文字列
    ///
    /// # 注意点
    /// 特になし。
    fn next_handle_id(&self) -> String {
        let seq = self.handle_seq.fetch_add(1, Ordering::Relaxed);
        format!("sftp-{seq}")
    }

    /// [resolve_path] クライアント要求パスを認証ユーザーのホームディレクトリ基準で正規化します。
    ///
    /// # 引数
    /// * `raw_path` - クライアントから渡されたパス文字列
    ///
    /// # 戻り値
    /// ルート脱出を防止した絶対仮想パス文字列
    ///
    /// # 注意点
    /// 特になし。
    fn resolve_path(&self, raw_path: &str) -> String {
        normalize_sftp_path(&self.session.home_virtual_path, raw_path)
    }

    /// [emit_command_event] SFTP 操作イベント（`protocol = "SFTP"`）をホスト側へ非ブロッキング送信します。
    ///
    /// # 引数
    /// * `verb` - 操作名（例: `"OPEN"`, `"READ"`, `"MKDIR"`, `"REMOVE"`）
    /// * `arg` - 対象仮想パス等の引数
    ///
    /// # 注意点
    /// チャネル満杯時は送信エラーを無視して操作を継続します。
    fn emit_command_event(&self, verb: &str, arg: &str) {
        let _ = self.event_tx.try_send(EngineEvent {
            engine_id: self.ipc.engine_id.clone(),
            sequence: TRANSFER_SEQ.fetch_add(1, Ordering::Relaxed),
            occurred_at: None,
            payload: Some(
                crate::ipc::proto::v1::engine_event::Payload::SessionCommand(SessionCommandEvent {
                    session_token: self.session.session_token.clone(),
                    client_ip: self.session.peer_addr.ip().to_string(),
                    username: self.session.username.clone(),
                    verb: verb.to_string(),
                    arg_redacted: arg.to_string(),
                    client_type: String::from("SFTP"),
                    current_virtual_cwd: self.session.home_virtual_path.clone(),
                    protocol: String::from("SFTP"),
                    key_exchange_algorithm: self.session.key_exchange_algorithm.clone(),
                    is_post_quantum_kex: self.session.is_post_quantum_kex,
                }),
            ),
        });
    }

    /// [status_ok] SFTP 成功応答パケットを生成します。
    ///
    /// # 引数
    /// * `id` - SFTP リクエスト ID
    ///
    /// # 戻り値
    /// `StatusCode::Ok` を持つ `Status` パケット
    ///
    /// # 注意点
    /// 特になし。
    fn status_ok(id: u32) -> Status {
        Status {
            id,
            status_code: StatusCode::Ok,
            error_message: String::from("Ok"),
            language_tag: String::from("en-US"),
        }
    }

    /// [map_ipc_status] IPC の `OperationStatus` を検査し、失敗時は対応する `StatusReply` を返します。
    ///
    /// # 引数
    /// * `status` - gRPC 応答の `Option<OperationStatus>`
    ///
    /// # 戻り値
    /// 成功時は `Ok(())`、失敗時は安全な固定文言付きの `Err(StatusReply)`
    ///
    /// # 注意点
    /// `debug_message` の解析・クライアント公開は一切行いません。
    fn map_ipc_status(
        status: Option<&crate::ipc::proto::v1::OperationStatus>,
    ) -> Result<(), StatusReply> {
        let code = status
            .map(|s| error_code_from_i32(s.code))
            .unwrap_or(ErrorCode::InternalError);
        if code == ErrorCode::Ok {
            Ok(())
        } else {
            let (sc, msg) = ipc_error_to_sftp_status(code);
            Err(sc.with_message(msg))
        }
    }

    /// [refresh_bandwidth_rates] 最新のランタイム制限設定に基づいて帯域幅制限（TokenBucket）を動的更新します。
    ///
    /// # 戻り値
    /// 最新の `RuntimeLimits` スナップショット
    ///
    /// # 注意点
    /// 現在のダウンロード・アップロード制限値が変わっている場合のみ新しい `TokenBucket` へ差し替えます。
    fn refresh_bandwidth_rates(&mut self) -> RuntimeLimits {
        let limits = self.limits_rx.borrow().clone();
        let (dl_bps, ul_bps) = effective_bandwidth_bps(&limits, &self.session);
        if dl_bps != self.download_bps {
            self.download_bps = dl_bps;
            self.download_bucket = TokenBucket::new(dl_bps);
        }
        if ul_bps != self.upload_bps {
            self.upload_bps = ul_bps;
            self.upload_bucket = TokenBucket::new(ul_bps);
        }
        limits
    }

    /// [stat_path] 指定仮想パスの属性を gRPC `Stat` RPC 経由で取得します。
    ///
    /// # 引数
    /// * `raw_path` - クライアントから渡された仮想パス
    ///
    /// # 戻り値
    /// 取得成功時は `Ok(FileAttributes)`、失敗時は `Err(StatusReply)`
    ///
    /// # 注意点
    /// 特になし。
    async fn stat_path(&self, raw_path: &str) -> Result<FileAttributes, StatusReply> {
        let vpath = self.resolve_path(raw_path);
        let resp = self
            .ipc
            .stat(
                self.session.session_token.clone(),
                self.session.home_virtual_path.clone(),
                vpath,
            )
            .await
            .map_err(|_| StatusCode::Failure.with_message("Storage request failed."))?;
        Self::map_ipc_status(resp.status.as_ref())?;
        let entry = resp
            .entry
            .ok_or_else(|| StatusCode::NoSuchFile.with_message("No such file or directory."))?;
        Ok(vfs_entry_to_file_attributes(&entry))
    }
}

impl russh_sftp::server::Handler for SftpSubsystemHandler {
    type Error = StatusReply;

    /// [unimplemented] 未実装の SFTP パケットに対して返す既定エラーを生成します。
    ///
    /// # 戻り値
    /// `StatusCode::OpUnsupported`
    ///
    /// # 注意点
    /// 特になし。
    fn unimplemented(&self) -> Self::Error {
        StatusCode::OpUnsupported.with_message("Operation not supported.")
    }

    /// [init] SFTP バージョンネゴシエーション（v3 固定）を処理します。
    ///
    /// # 引数
    /// * `version` - クライアント要求バージョン
    /// * `_extensions` - クライアント通知拡張マップ
    ///
    /// # 戻り値
    /// `Version`（バージョン 3）または重複初期化エラー
    ///
    /// # 注意点
    /// 重複 `SSH_FXP_INIT` は `ConnectionLost` を返します。
    async fn init(
        &mut self,
        version: u32,
        _extensions: HashMap<String, String>,
    ) -> Result<Version, Self::Error> {
        if self.initialized {
            return Err(StatusCode::ConnectionLost.with_message("Duplicate SFTP init."));
        }
        self.initialized = true;
        debug!(client_version = version, "SFTP subsystem initialized");
        Ok(Version::new())
    }

    /// [realpath] パスを仮想ルート内の絶対パスへ正規化して返却します。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `path` - 正規化対象パス
    ///
    /// # 戻り値
    /// 単一エントリを含む `Name` パケット
    ///
    /// # 注意点
    /// 特になし。
    async fn realpath(&mut self, id: u32, path: String) -> Result<Name, Self::Error> {
        let normalized = self.resolve_path(&path);
        Ok(Name {
            id,
            files: vec![File::dummy(normalized)],
        })
    }

    /// [stat] 仮想パスの属性を取得して返却します。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `path` - 対象パス
    ///
    /// # 戻り値
    /// `Attrs` パケット
    ///
    /// # 注意点
    /// 特になし。
    async fn stat(&mut self, id: u32, path: String) -> Result<Attrs, Self::Error> {
        let attrs = self.stat_path(&path).await?;
        Ok(Attrs { id, attrs })
    }

    /// [lstat] 仮想パスの属性を取得して返却します（VFS はシンボリックリンク非公開のため `stat` と同等）。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `path` - 対象パス
    ///
    /// # 戻り値
    /// `Attrs` パケット
    ///
    /// # 注意点
    /// 特になし。
    async fn lstat(&mut self, id: u32, path: String) -> Result<Attrs, Self::Error> {
        let attrs = self.stat_path(&path).await?;
        Ok(Attrs { id, attrs })
    }

    /// [fstat] オープン済みハンドルに紐づく仮想パスの属性を取得して返却します。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `handle` - オープン済み SFTP ハンドル
    ///
    /// # 戻り値
    /// `Attrs` パケット
    ///
    /// # 注意点
    /// 特になし。
    async fn fstat(
        &mut self,
        id: u32,
        handle: russh_sftp::protocol::SftpHandle,
    ) -> Result<Attrs, Self::Error> {
        let key = String::from_utf8_lossy(handle.as_bytes()).into_owned();
        let vpath = {
            let guard = self.handles.lock().await;
            match guard.get(&key) {
                Some(OpenSftpHandle::Dir { virtual_path, .. })
                | Some(OpenSftpHandle::Read { virtual_path, .. })
                | Some(OpenSftpHandle::Write { virtual_path, .. })
                | Some(OpenSftpHandle::ReadWrite { virtual_path, .. }) => virtual_path.clone(),
                None => return Err(StatusCode::Failure.with_message("Invalid handle.")),
            }
        };
        let attrs = self.stat_path(&vpath).await?;
        Ok(Attrs { id, attrs })
    }

    /// [opendir] 仮想ディレクトリを開き、`list_directory` ストリームの先頭バッチを検証・取得します。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `path` - ディレクトリパス
    ///
    /// # 戻り値
    /// 発行された不透明ハンドルを含む `Handle` パケット
    ///
    /// # 注意点
    /// 権限不足・存在しないディレクトリは `opendir` の時点で即座にエラー返却します。
    async fn opendir(&mut self, id: u32, path: String) -> Result<Handle, Self::Error> {
        {
            let guard = self.handles.lock().await;
            if guard.len() >= MAX_OPEN_HANDLES {
                return Err(StatusCode::Failure.with_message("Too many open handles."));
            }
        }

        let vpath = self.resolve_path(&path);
        let mut stream = self
            .ipc
            .list_directory(
                self.session.session_token.clone(),
                self.session.home_virtual_path.clone(),
                vpath.clone(),
                LIST_BATCH_SIZE,
            )
            .await
            .map_err(|_| StatusCode::Failure.with_message("Directory listing failed."))?;

        let mut buffered = VecDeque::new();
        let stream_finished = match stream.message().await {
            Ok(Some(batch)) => {
                Self::map_ipc_status(batch.status.as_ref())?;
                buffered.extend(batch.entries);
                batch.is_last
            }
            Ok(None) => true,
            Err(_) => {
                return Err(StatusCode::Failure.with_message("Directory listing failed."));
            }
        };

        let handle_id = self.next_handle_id();
        {
            let mut guard = self.handles.lock().await;
            guard.insert(
                handle_id.clone(),
                OpenSftpHandle::Dir {
                    virtual_path: vpath.clone(),
                    stream: Box::new(stream),
                    buffered,
                    stream_finished,
                },
            );
        }
        self.emit_command_event("LIST", &vpath);
        Ok(Handle {
            id,
            handle: handle_id.into(),
        })
    }

    /// [readdir] オープン済みディレクトリハンドルからチャンク単位でエントリ一覧を返却します。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `handle` - `opendir` で取得したハンドル
    ///
    /// # 戻り値
    /// OpenSSH 互換 `longname` を含む `Name` パケット、全件返却後は `StatusCode::Eof`
    ///
    /// # 注意点
    /// `show_hidden_files == false` の場合はドット始まりのエントリを除外します。
    async fn readdir(
        &mut self,
        id: u32,
        handle: russh_sftp::protocol::SftpHandle,
    ) -> Result<Name, Self::Error> {
        let key = String::from_utf8_lossy(handle.as_bytes()).into_owned();
        let show_hidden = self.limits_rx.borrow().show_hidden_files;
        let fallback_owner = self.session.username.clone();

        let mut guard = self.handles.lock().await;
        let Some(OpenSftpHandle::Dir {
            stream,
            buffered,
            stream_finished,
            ..
        }) = guard.get_mut(&key)
        else {
            return Err(StatusCode::Failure.with_message("Invalid directory handle."));
        };

        let mut files = Vec::with_capacity(READDIR_CHUNK_SIZE);
        while files.len() < READDIR_CHUNK_SIZE {
            if let Some(entry) = buffered.pop_front() {
                if !show_hidden && entry.name.starts_with('.') {
                    continue;
                }
                files.push(vfs_entry_to_sftp_file(&entry, Some(&fallback_owner)));
                continue;
            }

            if *stream_finished {
                break;
            }

            match stream.message().await {
                Ok(Some(batch)) => {
                    Self::map_ipc_status(batch.status.as_ref())?;
                    buffered.extend(batch.entries);
                    *stream_finished = batch.is_last;
                }
                Ok(None) => {
                    *stream_finished = true;
                    break;
                }
                Err(_) => {
                    return Err(StatusCode::Failure.with_message("Directory listing failed."));
                }
            }
        }

        if files.is_empty() {
            return Err(StatusCode::Eof.with_message("End of directory."));
        }

        Ok(Name { id, files })
    }

    /// [open] 仮想ファイルを読み取り・書き込み・読み書きモードで開き、不透明ハンドルを発行します。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `filename` - 対象仮想ファイルパス
    /// * `pflags` - SFTP `OpenFlags`
    /// * `_attrs` - クライアント指定属性（VFS 側で管理するため未使用）
    ///
    /// # 戻り値
    /// 発行された不透明ハンドルを含む `Handle` パケット
    ///
    /// # 注意点
    /// `MAX_OPEN_HANDLES` 上限を超える場合は拒否します。
    async fn open(
        &mut self,
        id: u32,
        filename: String,
        pflags: OpenFlags,
        _attrs: FileAttributes,
    ) -> Result<Handle, Self::Error> {
        {
            let guard = self.handles.lock().await;
            if guard.len() >= MAX_OPEN_HANDLES {
                return Err(StatusCode::Failure.with_message("Too many open handles."));
            }
        }

        let vpath = self.resolve_path(&filename);
        let wants_read = pflags.contains(OpenFlags::READ);
        let wants_write = pflags.contains(OpenFlags::WRITE)
            || pflags.contains(OpenFlags::APPEND)
            || pflags.contains(OpenFlags::TRUNCATE)
            || pflags.contains(OpenFlags::CREATE);

        let transfer_id = next_transfer_id();
        let handle_id = self.next_handle_id();

        if wants_write {
            let (mode, require_existing) = map_open_flags_to_write_mode(pflags);
            let resp = self
                .ipc
                .open_write(
                    self.session.session_token.clone(),
                    transfer_id,
                    self.session.home_virtual_path.clone(),
                    vpath.clone(),
                    mode,
                    0,
                    require_existing,
                )
                .await
                .map_err(|_| StatusCode::Failure.with_message("Failed to open file for write."))?;
            Self::map_ipc_status(resp.status.as_ref())?;

            let norm = if resp.normalized_virtual_path.is_empty() {
                vpath
            } else {
                resp.normalized_virtual_path
            };
            let open_state = if wants_read {
                OpenSftpHandle::ReadWrite {
                    read_handle: None,
                    write_handle: resp.write_handle,
                    virtual_path: norm.clone(),
                    bytes_sent: 0,
                    bytes_written: 0,
                    max_end_offset: u64::try_from(resp.initial_offset.max(0)).unwrap_or(0),
                }
            } else {
                OpenSftpHandle::Write {
                    write_handle: resp.write_handle,
                    virtual_path: norm.clone(),
                    bytes_written: 0,
                    max_end_offset: u64::try_from(resp.initial_offset.max(0)).unwrap_or(0),
                }
            };
            self.handles
                .lock()
                .await
                .insert(handle_id.clone(), open_state);
            self.metrics
                .active_transfers
                .fetch_add(1, Ordering::Relaxed);
            self.emit_command_event("OPEN_WRITE", &norm);
            Ok(Handle {
                id,
                handle: handle_id.into(),
            })
        } else {
            let resp = self
                .ipc
                .open_read(
                    self.session.session_token.clone(),
                    transfer_id,
                    self.session.home_virtual_path.clone(),
                    vpath.clone(),
                    0,
                    0,
                )
                .await
                .map_err(|_| StatusCode::Failure.with_message("Failed to open file for read."))?;
            Self::map_ipc_status(resp.status.as_ref())?;

            let norm = if resp.normalized_virtual_path.is_empty() {
                vpath
            } else {
                resp.normalized_virtual_path
            };
            self.handles.lock().await.insert(
                handle_id.clone(),
                OpenSftpHandle::Read {
                    read_handle: resp.read_handle,
                    virtual_path: norm.clone(),
                    bytes_sent: 0,
                },
            );
            self.metrics
                .active_transfers
                .fetch_add(1, Ordering::Relaxed);
            self.emit_command_event("OPEN_READ", &norm);
            Ok(Handle {
                id,
                handle: handle_id.into(),
            })
        }
    }

    /// [read] 指定オフセット・バイト長のデータを `ReadAt` RPC で読み取り、帯域制限適用後に返却します。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `handle` - オープン済みファイルハンドル
    /// * `offset` - 読み取り開始オフセット
    /// * `len` - 要求バイト長
    ///
    /// # 戻り値
    /// 読み取ったバイト列を含む `Data` パケット、終端時は `StatusCode::Eof`
    ///
    /// # 注意点
    /// `ReadWrite` ハンドルで初回読み取りが発生した場合は `OpenRead` を遅延オープンします。
    async fn read(
        &mut self,
        id: u32,
        handle: russh_sftp::protocol::SftpHandle,
        offset: u64,
        len: u32,
    ) -> Result<Data, Self::Error> {
        let key = String::from_utf8_lossy(handle.as_bytes()).into_owned();
        let req_offset = i64::try_from(offset)
            .map_err(|_| StatusCode::Failure.with_message("Invalid read offset."))?;
        let req_len = len.clamp(1, 262_144);

        let (read_handle, is_rw_lazy) = {
            let guard = self.handles.lock().await;
            match guard.get(&key) {
                Some(OpenSftpHandle::Read { read_handle, .. }) => (Some(read_handle.clone()), None),
                Some(OpenSftpHandle::ReadWrite {
                    read_handle,
                    virtual_path,
                    ..
                }) => (read_handle.clone(), Some(virtual_path.clone())),
                Some(OpenSftpHandle::Write { .. }) => {
                    return Err(StatusCode::PermissionDenied.with_message("Handle is write-only."));
                }
                Some(OpenSftpHandle::Dir { .. }) | None => {
                    return Err(StatusCode::Failure.with_message("Invalid file handle."));
                }
            }
        };

        let active_read_handle = match (read_handle, is_rw_lazy) {
            (Some(rh), _) => rh,
            (None, Some(vpath)) => {
                let resp = self
                    .ipc
                    .open_read(
                        self.session.session_token.clone(),
                        next_transfer_id(),
                        self.session.home_virtual_path.clone(),
                        vpath,
                        0,
                        0,
                    )
                    .await
                    .map_err(|_| {
                        StatusCode::Failure.with_message("Failed to open file for read.")
                    })?;
                Self::map_ipc_status(resp.status.as_ref())?;
                let rh = resp.read_handle;
                let mut guard = self.handles.lock().await;
                if let Some(OpenSftpHandle::ReadWrite { read_handle, .. }) = guard.get_mut(&key) {
                    *read_handle = Some(rh.clone());
                }
                rh
            }
            (None, None) => return Err(StatusCode::Failure.with_message("Invalid file handle.")),
        };

        let resp = self
            .ipc
            .read_at(
                self.session.session_token.clone(),
                active_read_handle,
                req_offset,
                req_len,
            )
            .await
            .map_err(|_| StatusCode::Failure.with_message("Read operation failed."))?;
        Self::map_ipc_status(resp.status.as_ref())?;

        if resp.data.is_empty() {
            return Err(StatusCode::Eof.with_message("End of file."));
        }

        let _ = self.refresh_bandwidth_rates();
        let data_len = resp.data.len();
        if self
            .download_bucket
            .consume(data_len, &self.session_cancel)
            .await
            .is_err()
        {
            return Err(StatusCode::ConnectionLost.with_message("Session terminated."));
        }

        self.metrics
            .bytes_sent_total
            .fetch_add(data_len as u64, Ordering::Relaxed);

        let mut guard = self.handles.lock().await;
        match guard.get_mut(&key) {
            Some(OpenSftpHandle::Read { bytes_sent, .. })
            | Some(OpenSftpHandle::ReadWrite { bytes_sent, .. }) => {
                *bytes_sent = bytes_sent.saturating_add(data_len as u64);
            }
            _ => {}
        }

        Ok(Data {
            id,
            data: resp.data,
        })
    }

    /// [write] 指定オフセットへデータを `WriteAt` RPC で書き込み、帯域制限および転送メトリクスを更新します。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `handle` - オープン済みファイルハンドル
    /// * `offset` - 書き込み開始オフセット
    /// * `data` - 書き込むバイト列
    ///
    /// # 戻り値
    /// 成功時は `Status::Ok`
    ///
    /// # 注意点
    /// 特になし。
    async fn write(
        &mut self,
        id: u32,
        handle: russh_sftp::protocol::SftpHandle,
        offset: u64,
        data: Vec<u8>,
    ) -> Result<Status, Self::Error> {
        let key = String::from_utf8_lossy(handle.as_bytes()).into_owned();
        let req_offset = i64::try_from(offset)
            .map_err(|_| StatusCode::Failure.with_message("Invalid write offset."))?;

        let write_handle = {
            let guard = self.handles.lock().await;
            match guard.get(&key) {
                Some(OpenSftpHandle::Write { write_handle, .. })
                | Some(OpenSftpHandle::ReadWrite { write_handle, .. }) => write_handle.clone(),
                Some(OpenSftpHandle::Read { .. }) => {
                    return Err(StatusCode::PermissionDenied.with_message("Handle is read-only."));
                }
                Some(OpenSftpHandle::Dir { .. }) | None => {
                    return Err(StatusCode::Failure.with_message("Invalid file handle."));
                }
            }
        };

        let _ = self.refresh_bandwidth_rates();
        let data_len = data.len();
        if self
            .upload_bucket
            .consume(data_len, &self.session_cancel)
            .await
            .is_err()
        {
            return Err(StatusCode::ConnectionLost.with_message("Session terminated."));
        }

        let resp = self
            .ipc
            .write_at(
                self.session.session_token.clone(),
                write_handle,
                req_offset,
                data,
            )
            .await
            .map_err(|_| StatusCode::Failure.with_message("Write operation failed."))?;
        Self::map_ipc_status(resp.status.as_ref())?;

        self.metrics
            .bytes_received_total
            .fetch_add(data_len as u64, Ordering::Relaxed);

        let end_offset = offset.saturating_add(data_len as u64);
        let reported_size = u64::try_from(resp.current_size_bytes.max(0)).unwrap_or(end_offset);
        let mut guard = self.handles.lock().await;
        match guard.get_mut(&key) {
            Some(OpenSftpHandle::Write {
                bytes_written,
                max_end_offset,
                ..
            })
            | Some(OpenSftpHandle::ReadWrite {
                bytes_written,
                max_end_offset,
                ..
            }) => {
                *bytes_written = bytes_written.saturating_add(data_len as u64);
                *max_end_offset = (*max_end_offset).max(end_offset).max(reported_size);
            }
            _ => {}
        }

        Ok(Self::status_ok(id))
    }

    /// [close] オープン済みハンドルを解放します（書き込みハンドルは `CommitWrite` で ClamAV・クォータ検証を実行）。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `handle` - 解放対象の SFTP ハンドル
    ///
    /// # 戻り値
    /// 成功時は `Status::Ok`、ClamAV 検知やクォータ超過時はエラー `StatusReply`
    ///
    /// # 注意点
    /// ファイルハンドル解放時は必ず `metrics.active_transfers` を減算します。
    async fn close(
        &mut self,
        id: u32,
        handle: russh_sftp::protocol::SftpHandle,
    ) -> Result<Status, Self::Error> {
        let key = String::from_utf8_lossy(handle.as_bytes()).into_owned();
        let entry = self.handles.lock().await.remove(&key);
        let Some(open_handle) = entry else {
            return Err(StatusCode::Failure.with_message("Invalid handle."));
        };

        match open_handle {
            OpenSftpHandle::Dir { .. } => Ok(Self::status_ok(id)),
            OpenSftpHandle::Read {
                read_handle,
                bytes_sent,
                ..
            } => {
                self.metrics
                    .active_transfers
                    .fetch_sub(1, Ordering::Relaxed);
                let _ = self
                    .ipc
                    .close_read(
                        self.session.session_token.clone(),
                        read_handle,
                        true,
                        i64::try_from(bytes_sent).unwrap_or(i64::MAX),
                    )
                    .await;
                Ok(Self::status_ok(id))
            }
            OpenSftpHandle::Write {
                write_handle,
                virtual_path,
                max_end_offset,
                ..
            } => {
                self.metrics
                    .active_transfers
                    .fetch_sub(1, Ordering::Relaxed);
                let resp = self
                    .ipc
                    .commit_write(
                        self.session.session_token.clone(),
                        write_handle,
                        format!("sftp-commit-{id}-{key}"),
                        i64::try_from(max_end_offset).unwrap_or(-1),
                    )
                    .await
                    .map_err(|_| StatusCode::Failure.with_message("Failed to finalize upload."))?;
                Self::map_ipc_status(resp.status.as_ref())?;
                self.emit_command_event("UPLOAD_COMMIT", &virtual_path);
                Ok(Self::status_ok(id))
            }
            OpenSftpHandle::ReadWrite {
                read_handle,
                write_handle,
                virtual_path,
                bytes_sent,
                max_end_offset,
                ..
            } => {
                self.metrics
                    .active_transfers
                    .fetch_sub(1, Ordering::Relaxed);
                if let Some(rh) = read_handle {
                    let _ = self
                        .ipc
                        .close_read(
                            self.session.session_token.clone(),
                            rh,
                            true,
                            i64::try_from(bytes_sent).unwrap_or(i64::MAX),
                        )
                        .await;
                }
                let resp = self
                    .ipc
                    .commit_write(
                        self.session.session_token.clone(),
                        write_handle,
                        format!("sftp-commit-{id}-{key}"),
                        i64::try_from(max_end_offset).unwrap_or(-1),
                    )
                    .await
                    .map_err(|_| StatusCode::Failure.with_message("Failed to finalize upload."))?;
                Self::map_ipc_status(resp.status.as_ref())?;
                self.emit_command_event("UPLOAD_COMMIT", &virtual_path);
                Ok(Self::status_ok(id))
            }
        }
    }

    /// [remove] 仮想ファイルを削除します（`DeleteEntry(directory_only=false)`）。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `filename` - 削除対象ファイルパス
    ///
    /// # 戻り値
    /// 成功時は `Status::Ok`
    ///
    /// # 注意点
    /// 特になし。
    async fn remove(&mut self, id: u32, filename: String) -> Result<Status, Self::Error> {
        let vpath = self.resolve_path(&filename);
        let resp = self
            .ipc
            .delete_entry(
                self.session.session_token.clone(),
                self.session.home_virtual_path.clone(),
                vpath.clone(),
                false,
            )
            .await
            .map_err(|_| StatusCode::Failure.with_message("Delete operation failed."))?;
        Self::map_ipc_status(resp.status.as_ref())?;
        self.emit_command_event("REMOVE", &vpath);
        Ok(Self::status_ok(id))
    }

    /// [mkdir] 仮想ディレクトリを作成します（`CreateDirectory`）。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `path` - 作成するディレクトリパス
    /// * `_attrs` - 属性（VFS 既定権限を適用するため未使用）
    ///
    /// # 戻り値
    /// 成功時は `Status::Ok`
    ///
    /// # 注意点
    /// 特になし。
    async fn mkdir(
        &mut self,
        id: u32,
        path: String,
        _attrs: FileAttributes,
    ) -> Result<Status, Self::Error> {
        let vpath = self.resolve_path(&path);
        let resp = self
            .ipc
            .create_directory(
                self.session.session_token.clone(),
                self.session.home_virtual_path.clone(),
                vpath.clone(),
            )
            .await
            .map_err(|_| StatusCode::Failure.with_message("Create directory failed."))?;
        Self::map_ipc_status(resp.status.as_ref())?;
        self.emit_command_event("MKDIR", &vpath);
        Ok(Self::status_ok(id))
    }

    /// [rmdir] 空の仮想ディレクトリを削除します（`RemoveDirectory`）。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `path` - 削除対象ディレクトリパス
    ///
    /// # 戻り値
    /// 成功時は `Status::Ok`
    ///
    /// # 注意点
    /// 特になし。
    async fn rmdir(&mut self, id: u32, path: String) -> Result<Status, Self::Error> {
        let vpath = self.resolve_path(&path);
        let resp = self
            .ipc
            .remove_directory(
                self.session.session_token.clone(),
                self.session.home_virtual_path.clone(),
                vpath.clone(),
            )
            .await
            .map_err(|_| StatusCode::Failure.with_message("Remove directory failed."))?;
        Self::map_ipc_status(resp.status.as_ref())?;
        self.emit_command_event("RMDIR", &vpath);
        Ok(Self::status_ok(id))
    }

    /// [rename] 仮想ファイルまたはディレクトリを移動・リネームします（`MoveEntry`）。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `oldpath` - 移動元仮想パス
    /// * `newpath` - 移動先仮想パス
    ///
    /// # 戻り値
    /// 成功時は `Status::Ok`
    ///
    /// # 注意点
    /// 特になし。
    async fn rename(
        &mut self,
        id: u32,
        oldpath: String,
        newpath: String,
    ) -> Result<Status, Self::Error> {
        let src = self.resolve_path(&oldpath);
        let dst = self.resolve_path(&newpath);
        let resp = self
            .ipc
            .move_entry(
                self.session.session_token.clone(),
                self.session.home_virtual_path.clone(),
                src.clone(),
                dst.clone(),
            )
            .await
            .map_err(|_| StatusCode::Failure.with_message("Rename operation failed."))?;
        Self::map_ipc_status(resp.status.as_ref())?;
        self.emit_command_event("RENAME", &format!("{src} -> {dst}"));
        Ok(Self::status_ok(id))
    }

    /// [setstat] 属性変更要求を処理します（対象存在・権限確認後に互換 no-op として `Ok` を返却）。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `path` - 対象仮想パス
    /// * `_attrs` - 変更要求属性（仮想 ACL が正本のため無視）
    ///
    /// # 戻り値
    /// 対象確認成功時は `Status::Ok`
    ///
    /// # 注意点
    /// 権限や存在しないパスの場合は適切なエラーを返します。
    async fn setstat(
        &mut self,
        id: u32,
        path: String,
        _attrs: FileAttributes,
    ) -> Result<Status, Self::Error> {
        let _ = self.stat_path(&path).await?;
        Ok(Self::status_ok(id))
    }

    /// [fsetstat] オープン済みハンドルへの属性変更要求を処理します（ハンドル有効確認後に互換 no-op として `Ok` を返却）。
    ///
    /// # 引数
    /// * `id` - リクエスト ID
    /// * `handle` - 対象ハンドル
    /// * `_attrs` - 変更要求属性（無視）
    ///
    /// # 戻り値
    /// ハンドルが有効な場合は `Status::Ok`
    ///
    /// # 注意点
    /// 特になし。
    async fn fsetstat(
        &mut self,
        id: u32,
        handle: russh_sftp::protocol::SftpHandle,
        _attrs: FileAttributes,
    ) -> Result<Status, Self::Error> {
        let key = String::from_utf8_lossy(handle.as_bytes()).into_owned();
        if !self.handles.lock().await.contains_key(&key) {
            return Err(StatusCode::Failure.with_message("Invalid handle."));
        }
        Ok(Self::status_ok(id))
    }

    /// [symlink] シンボリックリンク作成はセキュリティポリシー上サポートしないため `OpUnsupported` を返します。
    ///
    /// # 戻り値
    /// `Err(StatusCode::OpUnsupported)`
    ///
    /// # 注意点
    /// 特になし。
    async fn symlink(
        &mut self,
        _id: u32,
        _linkpath: String,
        _targetpath: String,
    ) -> Result<Status, Self::Error> {
        Err(StatusCode::OpUnsupported.with_message("Symbolic links are not supported."))
    }

    /// [readlink] シンボリックリンク参照はセキュリティポリシー上サポートしないため `OpUnsupported` を返します。
    ///
    /// # 戻り値
    /// `Err(StatusCode::OpUnsupported)`
    ///
    /// # 注意点
    /// 特になし。
    async fn readlink(&mut self, _id: u32, _path: String) -> Result<Name, Self::Error> {
        Err(StatusCode::OpUnsupported.with_message("Symbolic links are not supported."))
    }
}
