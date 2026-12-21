//! ============================================================================
//! ファイル名 : file_ops.rs
//! 機能概要   : MKD/RMD/DELE/RNFR/RNTO などの仮想ファイルシステム変更コマンド処理を担うモジュール
//! 作成者     : momo-i
//! 作成日     : 2026-12-21
//! 更新日     : 2026-12-21
//! ============================================================================

use tokio::io::WriteHalf;

use crate::ipc::error_mapping::{error_code_from_i32, error_code_to_ftp_reply};
use crate::ipc::proto::v1::{
    AuthorizePathRequest, CreateDirectoryRequest, DeleteEntryRequest, ErrorCode, MoveEntryRequest,
    PathOperation,
};

use super::session::{send_reply, CommandFlow, ControlSession, ControlStream};

impl ControlSession {
    /// [handle_mkd] MKD / XMKD コマンドを処理し、IPC 経由で仮想ディレクトリを作成します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - 作成するディレクトリパス引数
    ///
    /// # 戻り値
    /// 引数欠落時は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_mkd(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let Some(target) = arg.map(str::to_string) else {
            let _ = send_reply(writer, 501, "Directory name required.").await;
            return CommandFlow::SkipPostHook;
        };
        let token = self.machine.session_token.clone().unwrap_or_default();
        let mut c = self.ctx.ipc.client();
        match c
            .create_directory(CreateDirectoryRequest {
                engine_id: self.ctx.ipc.engine_id.clone(),
                session_token: token,
                current_virtual_cwd: self.machine.current_virtual_cwd.clone(),
                target_path: target,
            })
            .await
        {
            Ok(resp) => {
                let inner = resp.into_inner();
                let code = inner
                    .status
                    .as_ref()
                    .map(|s| error_code_from_i32(s.code))
                    .unwrap_or(ErrorCode::InternalError);
                if code == ErrorCode::Ok {
                    let path = inner
                        .entry
                        .map(|e| e.virtual_path)
                        .unwrap_or_else(|| String::from("/"));
                    let _ = send_reply(writer, 257, &format!("\"{path}\" created.")).await;
                } else {
                    let (fc, fm) = error_code_to_ftp_reply(code);
                    let _ = send_reply(writer, fc, fm).await;
                }
            }
            Err(_) => {
                let _ = send_reply(writer, 451, "Storage request failed.").await;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_delete] RMD / XRMD / DELE コマンドを処理し、IPC 経由でエントリを削除します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `verb` - 実行コマンド名（`RMD` / `XRMD` の場合はディレクトリ限定）
    /// * `arg` - 削除対象パス引数
    ///
    /// # 戻り値
    /// 引数欠落時は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_delete(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        verb: &str,
        arg: Option<&str>,
    ) -> CommandFlow {
        let Some(target) = arg.map(str::to_string) else {
            let _ = send_reply(writer, 501, "Path required.").await;
            return CommandFlow::SkipPostHook;
        };
        let directory_only = matches!(verb, "RMD" | "XRMD");
        let token = self.machine.session_token.clone().unwrap_or_default();
        let mut c = self.ctx.ipc.client();
        match c
            .delete_entry(DeleteEntryRequest {
                engine_id: self.ctx.ipc.engine_id.clone(),
                session_token: token,
                current_virtual_cwd: self.machine.current_virtual_cwd.clone(),
                target_path: target,
                directory_only,
            })
            .await
        {
            Ok(resp) => {
                let code = resp
                    .into_inner()
                    .status
                    .as_ref()
                    .map(|s| error_code_from_i32(s.code))
                    .unwrap_or(ErrorCode::InternalError);
                if code == ErrorCode::Ok {
                    let _ = send_reply(writer, 250, "Requested file action okay, completed.").await;
                } else {
                    let (fc, fm) = error_code_to_ftp_reply(code);
                    let _ = send_reply(writer, fc, fm).await;
                }
            }
            Err(_) => {
                let _ = send_reply(writer, 451, "Storage request failed.").await;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_rnfr] RNFR コマンドを処理し、リネーム元パスの認可検証と一時保持を行います。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - リネーム元パス引数
    ///
    /// # 戻り値
    /// 引数欠落時は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_rnfr(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let Some(target) = arg.map(str::to_string) else {
            let _ = send_reply(writer, 501, "Source path required.").await;
            return CommandFlow::SkipPostHook;
        };
        let token = self.machine.session_token.clone().unwrap_or_default();
        let mut c = self.ctx.ipc.client();
        match c
            .authorize_path(AuthorizePathRequest {
                engine_id: self.ctx.ipc.engine_id.clone(),
                session_token: token,
                current_virtual_cwd: self.machine.current_virtual_cwd.clone(),
                target_path: target,
                operation: PathOperation::Rename as i32,
            })
            .await
        {
            Ok(resp) => {
                let inner = resp.into_inner();
                let code = inner
                    .status
                    .as_ref()
                    .map(|s| error_code_from_i32(s.code))
                    .unwrap_or(ErrorCode::InternalError);
                if code == ErrorCode::Ok && inner.is_allowed {
                    self.machine.pending_rnfr_path = Some(inner.normalized_virtual_path);
                    let _ = send_reply(writer, 350, "Ready for RNTO.").await;
                } else {
                    let (fc, fm) = error_code_to_ftp_reply(code);
                    let _ = send_reply(writer, fc, fm).await;
                }
            }
            Err(_) => {
                let _ = send_reply(writer, 451, "Storage request failed.").await;
            }
        }
        CommandFlow::Completed
    }

    /// [handle_rnto] RNTO コマンドを処理し、IPC 経由でエントリを移動・リネームします。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `arg` - リネーム先パス引数
    ///
    /// # 戻り値
    /// 引数欠落時は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_rnto(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        arg: Option<&str>,
    ) -> CommandFlow {
        let Some(dest) = arg.map(str::to_string) else {
            let _ = send_reply(writer, 501, "Destination path required.").await;
            return CommandFlow::SkipPostHook;
        };
        let source = self.machine.pending_rnfr_path.clone().unwrap_or_default();
        let token = self.machine.session_token.clone().unwrap_or_default();
        let mut c = self.ctx.ipc.client();
        match c
            .move_entry(MoveEntryRequest {
                engine_id: self.ctx.ipc.engine_id.clone(),
                session_token: token,
                current_virtual_cwd: self.machine.current_virtual_cwd.clone(),
                source_path: source,
                destination_path: dest,
            })
            .await
        {
            Ok(resp) => {
                let code = resp
                    .into_inner()
                    .status
                    .as_ref()
                    .map(|s| error_code_from_i32(s.code))
                    .unwrap_or(ErrorCode::InternalError);
                if code == ErrorCode::Ok {
                    let _ = send_reply(writer, 250, "Rename successful.").await;
                } else {
                    let (fc, fm) = error_code_to_ftp_reply(code);
                    let _ = send_reply(writer, fc, fm).await;
                }
            }
            Err(_) => {
                let _ = send_reply(writer, 451, "Storage request failed.").await;
            }
        }
        CommandFlow::Completed
    }
}
