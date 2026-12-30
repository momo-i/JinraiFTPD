//! ============================================================================
//! ファイル名 : transfer.rs
//! 機能概要   : TYPE/MODE/STRU/REST/RETR/STOR/APPE/STOU コマンド処理および帯域制限制御を担うモジュール
//! 作成者     : momo-i
//! 作成日     : 2026-12-21
//! 更新日     : 2026-12-30
//! ============================================================================

use std::sync::atomic::Ordering;
use std::time::Duration;
use tokio::io::WriteHalf;
use tracing::warn;

use crate::ipc::proto::v1::{CancelTransferRequest, WriteMode};
use crate::session::{SessionState, TransferType};
use crate::transfer::{
    execute_download, execute_upload, TransferError, TransferRequestContext,
    DEFAULT_DATA_IO_TIMEOUT,
};

use super::data_channel::{open_data_stream, PendingDataChannel};
use super::next_transfer_id;
use super::session::{send_reply, CommandFlow, ControlSession, ControlStream};

const DATA_CONNECT_TIMEOUT: Duration = Duration::from_secs(30);

impl ControlSession {
    /// [handle_type] TYPE コマンドを処理し、転送タイプを切り替えます。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - 転送タイプ引数（`I` / `L 8` / `L8` / `A` / `A N`）
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_type(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let t = arg.unwrap_or("").trim().to_ascii_uppercase();
        match t.as_str() {
            "I" | "L 8" | "L8" => {
                self.machine.transfer_type = TransferType::Image;
                let _ = send_reply(writer, 200, "Type set to I.").await;
            }
            "A" | "A N" => {
                self.machine.transfer_type = TransferType::Ascii;
                let _ = send_reply(writer, 200, "Type set to A.").await;
            }
            _ => {
                let _ = send_reply(writer, 504, "Unsupported TYPE parameter.").await;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_mode] MODE コマンドを処理します（ストリームモード `S` のみ対応）。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - 転送モード引数
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_mode(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let m = arg.unwrap_or("").trim().to_ascii_uppercase();
        if m == "S" {
            let _ = send_reply(writer, 200, "Mode S ok.").await;
        } else {
            let _ = send_reply(writer, 504, "Only MODE S is supported.").await;
        }
        CommandFlow::Completed
    }

    /// [handle_stru] STRU コマンドを処理します（ファイル構造 `F` のみ対応）。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - ファイル構造引数
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_stru(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let s = arg.unwrap_or("").trim().to_ascii_uppercase();
        if s == "F" {
            let _ = send_reply(writer, 200, "Structure F ok.").await;
        } else {
            let _ = send_reply(writer, 504, "Only STRU F is supported.").await;
        }
        CommandFlow::Completed
    }

    /// [handle_rest] REST コマンドを処理し、次回転送の再開オフセットを設定します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - バイトオフセット引数
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_rest(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let offset_res = arg.map(str::trim).unwrap_or("").parse::<u64>();
        match offset_res {
            Ok(off) => {
                self.machine.pending_rest_offset = Some(off);
                let _ = send_reply(writer, 350, &format!("Restarting at {off}.")).await;
            }
            Err(_) => {
                let _ = send_reply(writer, 501, "Invalid REST offset.").await;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_retr] RETR コマンドを処理し、IPC ストリーミング経由でファイルをダウンロード送信します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - ダウンロード対象の仮想ファイルパス引数
    ///
    /// # 戻り値
    /// 引数欠落時は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// キャンセル時は `cancel_transfer` RPC を呼び出して Host 側ハンドルを確実に解放します。
    pub(super) async fn handle_retr(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let Some(target) = arg.map(str::to_string) else {
            let _ = send_reply(writer, 501, "File path required.").await;
            return CommandFlow::SkipPostHook;
        };
        let channel = std::mem::replace(&mut self.pending_data, PendingDataChannel::None);
        if send_reply(writer, 150, "Opening data connection for file download.")
            .await
            .is_err()
        {
            return CommandFlow::Disconnect;
        }

        let cur_limits = self.ctx.limits_rx.borrow().clone();
        let control_broken = match open_data_stream(
            channel,
            self.ctx.peer_addr.ip(),
            cur_limits.check_data_connection_ip,
            self.active_tls_config.clone().or_else(|| {
                self.ctx
                    .tls_configs
                    .as_ref()
                    .map(|s| s.select(cur_limits.prefer_post_quantum_key_exchange))
            }),
            self.machine.is_prot_p,
            &self.ctx.session_cancel,
            DATA_CONNECT_TIMEOUT,
            &self.ctx.event_tx,
            &self.ctx.ipc.engine_id,
        )
        .await
        {
            Ok(data_stream) => {
                let transfer_id = next_transfer_id();
                let cancel = self.ctx.session_cancel.child_token();
                self.ctx
                    .registry
                    .register_transfer(transfer_id.clone(), cancel.clone())
                    .await;
                self.ctx
                    .metrics
                    .active_transfers
                    .fetch_add(1, Ordering::Relaxed);
                self.machine.state = SessionState::Transferring;

                let offset = self.machine.pending_rest_offset.take().unwrap_or(0) as i64;
                let dl_limit = effective_bandwidth_bps(
                    self.machine.user_bandwidth_limit_bps,
                    cur_limits.global_download_speed_limit_kbps,
                );
                let req_ctx = TransferRequestContext {
                    session_token: self.machine.session_token.clone().unwrap_or_default(),
                    transfer_id: transfer_id.clone(),
                    current_virtual_cwd: self.machine.current_virtual_cwd.clone(),
                    target_path: target,
                    chunk_size_bytes: (cur_limits.chunk_size_bytes.max(65_536)) as usize,
                    bandwidth_limit_bps: dl_limit,
                    data_io_timeout: DEFAULT_DATA_IO_TIMEOUT,
                };

                let res =
                    execute_download(&self.ctx.ipc, req_ctx, offset, data_stream, cancel).await;
                self.ctx.registry.unregister_transfer(&transfer_id).await;
                self.ctx
                    .metrics
                    .active_transfers
                    .fetch_sub(1, Ordering::Relaxed);

                match res {
                    Ok(bytes) => {
                        self.ctx
                            .metrics
                            .bytes_sent_total
                            .fetch_add(bytes, Ordering::Relaxed);
                        send_reply(writer, 226, "Transfer complete.").await.is_err()
                    }
                    Err(TransferError::Cancelled) => {
                        let mut c = self.ctx.ipc.client();
                        let _ = c
                            .cancel_transfer(CancelTransferRequest {
                                engine_id: self.ctx.ipc.engine_id.clone(),
                                session_token: self
                                    .machine
                                    .session_token
                                    .clone()
                                    .unwrap_or_default(),
                                transfer_id,
                                reason: String::from("ABOR"),
                            })
                            .await;
                        send_reply(writer, 426, "Connection closed; transfer aborted.")
                            .await
                            .is_err()
                    }
                    Err(TransferError::Timeout) => {
                        send_reply(writer, 426, "Data connection timed out.")
                            .await
                            .is_err()
                    }
                    Err(TransferError::FtpError(code, msg)) => {
                        send_reply(writer, code, msg).await.is_err()
                    }
                    Err(_) => send_reply(writer, 451, "Transfer failed.").await.is_err(),
                }
            }
            Err((code, msg)) => send_reply(writer, code, msg).await.is_err(),
        };
        self.machine.state = SessionState::Authenticated;
        if control_broken {
            CommandFlow::Disconnect
        } else {
            CommandFlow::Completed
        }
    }

    /// [handle_upload] STOR / APPE / STOU コマンドを処理し、IPC ストリーミング経由でファイルを受信・確定します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `verb` - 実行コマンド名（`"STOR"`, `"APPE"`, `"STOU"`）
    /// * `arg` - アップロード先の仮想ファイルパス引数（省略時は一意 ID を自動生成）
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// C# Host 側の確定前検証フック（ClamAV 等）エラーは `TransferError::FtpError` としてそのままクライアント応答へ返却します。
    pub(super) async fn handle_upload(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        verb: &str,
        arg: Option<&str>,
    ) -> CommandFlow {
        let target = arg.map(str::to_string).unwrap_or_else(next_transfer_id);
        let channel = std::mem::replace(&mut self.pending_data, PendingDataChannel::None);
        if send_reply(writer, 150, "Ok to send data.").await.is_err() {
            return CommandFlow::Disconnect;
        }

        let cur_limits = self.ctx.limits_rx.borrow().clone();
        let control_broken = match open_data_stream(
            channel,
            self.ctx.peer_addr.ip(),
            cur_limits.check_data_connection_ip,
            self.active_tls_config.clone().or_else(|| {
                self.ctx
                    .tls_configs
                    .as_ref()
                    .map(|s| s.select(cur_limits.prefer_post_quantum_key_exchange))
            }),
            self.machine.is_prot_p,
            &self.ctx.session_cancel,
            DATA_CONNECT_TIMEOUT,
            &self.ctx.event_tx,
            &self.ctx.ipc.engine_id,
        )
        .await
        {
            Ok(data_stream) => {
                let transfer_id = next_transfer_id();
                let cancel = self.ctx.session_cancel.child_token();
                self.ctx
                    .registry
                    .register_transfer(transfer_id.clone(), cancel.clone())
                    .await;
                self.ctx
                    .metrics
                    .active_transfers
                    .fetch_add(1, Ordering::Relaxed);
                self.machine.state = SessionState::Transferring;

                let rest = self.machine.pending_rest_offset.take();
                let mode = match verb {
                    "STOU" => WriteMode::CreateNew,
                    "APPE" => WriteMode::Append,
                    _ if rest.is_some() => WriteMode::Resume,
                    _ => WriteMode::Overwrite,
                };

                let ul_limit = effective_bandwidth_bps(
                    self.machine.user_bandwidth_limit_bps,
                    cur_limits.global_upload_speed_limit_kbps,
                );
                let req_ctx = TransferRequestContext {
                    session_token: self.machine.session_token.clone().unwrap_or_default(),
                    transfer_id: transfer_id.clone(),
                    current_virtual_cwd: self.machine.current_virtual_cwd.clone(),
                    target_path: target,
                    chunk_size_bytes: (cur_limits.chunk_size_bytes.max(65_536)) as usize,
                    bandwidth_limit_bps: ul_limit,
                    data_io_timeout: DEFAULT_DATA_IO_TIMEOUT,
                };

                let res = execute_upload(
                    &self.ctx.ipc,
                    req_ctx,
                    mode,
                    rest.unwrap_or(0) as i64,
                    data_stream,
                    cancel,
                )
                .await;
                self.ctx.registry.unregister_transfer(&transfer_id).await;
                self.ctx
                    .metrics
                    .active_transfers
                    .fetch_sub(1, Ordering::Relaxed);

                match res {
                    Ok(entry) => {
                        self.ctx
                            .metrics
                            .bytes_received_total
                            .fetch_add(entry.size_bytes.max(0) as u64, Ordering::Relaxed);
                        send_reply(writer, 226, "Transfer complete.").await.is_err()
                    }
                    Err(TransferError::Cancelled) => {
                        send_reply(writer, 426, "Connection closed; transfer aborted.")
                            .await
                            .is_err()
                    }
                    Err(TransferError::Timeout) => {
                        warn!("Upload data connection timed out");
                        send_reply(writer, 426, "Data connection timed out.")
                            .await
                            .is_err()
                    }
                    Err(TransferError::FtpError(code, msg)) => {
                        send_reply(writer, code, msg).await.is_err()
                    }
                    Err(e) => {
                        warn!(error = %e, "Upload failed");
                        send_reply(writer, 451, "Upload failed.").await.is_err()
                    }
                }
            }
            Err((code, msg)) => send_reply(writer, code, msg).await.is_err(),
        };
        self.machine.state = SessionState::Authenticated;
        if control_broken {
            CommandFlow::Disconnect
        } else {
            CommandFlow::Completed
        }
    }
}

/// [effective_bandwidth_bps] ユーザー別帯域制限とグローバル帯域制限から実効帯域上限（bytes/sec）を算出します。
///
/// # 引数
/// * `user_bps` - ユーザー個別の帯域制限（bytes/sec、0 は無制限）
/// * `global_kbps` - サーバー全体の帯域制限（KiB/sec、0 は無制限）
///
/// # 戻り値
/// 適用すべき実効帯域上限（bytes/sec）。双方が 0 の場合は無制限を表す `0`
///
/// # 注意点
/// 特になし。
fn effective_bandwidth_bps(user_bps: u64, global_kbps: u32) -> u64 {
    let global_bps = u64::from(global_kbps).saturating_mul(1024);
    match (user_bps, global_bps) {
        (0, 0) => 0,
        (u, 0) => u,
        (0, g) => g,
        (u, g) => u.min(g),
    }
}
