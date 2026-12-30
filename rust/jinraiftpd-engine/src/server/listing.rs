//! ============================================================================
//! ファイル名 : listing.rs
//! 機能概要   : PWD/CWD/CDUP/LIST/NLST/MLSD/MLST/SIZE/MDTM 処理および一覧フォーマット整形を担うモジュール
//! 作成者     : momo-i
//! 作成日     : 2026-12-21
//! 更新日     : 2026-12-30
//! ============================================================================

use std::time::Duration;
use std::time::{SystemTime, UNIX_EPOCH};
use tokio::io::{AsyncWriteExt, WriteHalf};

use crate::ipc::error_mapping::{error_code_from_i32, error_code_to_ftp_reply};
use crate::ipc::proto::v1::{
    AuthorizePathRequest, ErrorCode, GetEntryRequest, ListDirectoryRequest, PathOperation, VfsEntry,
};
use crate::session::SessionState;
use crate::tls::ensure_data_protection;

use super::data_channel::{open_data_stream, PendingDataChannel};
use super::session::{send_reply, CommandFlow, ControlSession, ControlStream};

impl ControlSession {
    /// [handle_pwd] PWD / XPWD コマンドを処理し、現在の仮想カレントディレクトリを返します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_pwd(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
    ) -> CommandFlow {
        let msg = format!(
            "\"{}\" is current directory.",
            self.machine.current_virtual_cwd
        );
        let _ = send_reply(writer, 257, &msg).await;
        CommandFlow::Completed
    }

    /// [handle_cwd] CWD/CDUP 系コマンドを IPC 経由で認可検証し、カレント仮想ディレクトリを更新して応答を返します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `target` - 移動先の仮想パス文字列
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_cwd(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        target: &str,
    ) -> CommandFlow {
        let token = self.machine.session_token.clone().unwrap_or_default();
        let mut c = self.ctx.ipc.client();
        match c
            .authorize_path(AuthorizePathRequest {
                engine_id: self.ctx.ipc.engine_id.clone(),
                session_token: token,
                current_virtual_cwd: self.machine.current_virtual_cwd.clone(),
                target_path: target.to_string(),
                operation: PathOperation::Stat as i32,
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
                    self.machine.current_virtual_cwd = inner.normalized_virtual_path;
                    let _ = send_reply(writer, 250, "Directory successfully changed.").await;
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

    /// [handle_entry_query] SIZE / MDTM / MLST コマンドを処理し、単一 VFS エントリのメタデータを返します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `verb` - 実行コマンド名（`"SIZE"`, `"MDTM"`, `"MLST"`）
    /// * `arg` - 対象仮想パス引数（省略時は `"."`）
    ///
    /// # 戻り値
    /// 正常完了を示す `CommandFlow::Completed`
    ///
    /// # 注意点
    /// 特になし。
    pub(super) async fn handle_entry_query(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        verb: &str,
        arg: Option<&str>,
    ) -> CommandFlow {
        let target = arg.unwrap_or(".").to_string();
        let token = self.machine.session_token.clone().unwrap_or_default();
        let mut c = self.ctx.ipc.client();
        match c
            .get_entry(GetEntryRequest {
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
                    if let Some(entry) = inner.entry {
                        match verb {
                            "SIZE" => {
                                let _ =
                                    send_reply(writer, 213, &entry.size_bytes.to_string()).await;
                            }
                            "MDTM" => {
                                let mdtm = format_rfc3659_modify(entry.modified_at.as_ref());
                                let _ = send_reply(writer, 213, &mdtm).await;
                            }
                            _ => {
                                let fact = format_mlsx_entry(
                                    &entry,
                                    self.machine.pending_username.as_deref(),
                                    None,
                                );
                                let msg = format!("250-Listing\r\n {fact}\r\n250 End\r\n");
                                let _ = writer.write_all(msg.as_bytes()).await;
                            }
                        }
                    } else {
                        let _ = send_reply(writer, 550, "File not found.").await;
                    }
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

    /// [handle_list_like] LIST / NLST / MLSD コマンドを処理し、ディレクトリ一覧をデータチャネルへストリーミング送信します。
    ///
    /// # 引数
    /// * `writer` - FTP 応答を書き込む制御ストリームの書き込み側
    /// * `verb` - 実行コマンド名（`"LIST"`, `"NLST"`, `"MLSD"`）
    /// * `arg` - 一覧対象仮想パス引数（省略時は `"."`）
    ///
    /// # 戻り値
    /// データチャネル保護レベル違反時は `CommandFlow::SkipPostHook`、それ以外は `CommandFlow::Completed`
    ///
    /// # 注意点
    /// `list_directory` RPC をチャンク受信し、メモリ上へ全件展開せずに順次送信します。
    pub(super) async fn handle_list_like(
        &mut self,
        writer: &mut WriteHalf<ControlStream>,
        verb: &str,
        arg: Option<&str>,
    ) -> CommandFlow {
        if let Err((code, msg)) =
            ensure_data_protection(self.machine.is_prot_p, self.machine.policy.require_prot_p)
        {
            let _ = send_reply(writer, code, msg).await;
            return CommandFlow::SkipPostHook;
        }
        let channel = std::mem::replace(&mut self.pending_data, PendingDataChannel::None);
        let target = arg.unwrap_or(".").to_string();
        let _ = send_reply(writer, 150, "Opening data connection for directory list.").await;

        let cur_limits = self.ctx.limits_rx.borrow().clone();
        match open_data_stream(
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
            Duration::from_secs(30),
            &self.ctx.event_tx,
            &self.ctx.ipc.engine_id,
        )
        .await
        {
            Ok(mut data_stream) => {
                let token = self.machine.session_token.clone().unwrap_or_default();
                let mut c = self.ctx.ipc.client();
                match c
                    .list_directory(ListDirectoryRequest {
                        engine_id: self.ctx.ipc.engine_id.clone(),
                        session_token: token,
                        current_virtual_cwd: self.machine.current_virtual_cwd.clone(),
                        target_path: target,
                        batch_size: 128,
                    })
                    .await
                {
                    Ok(resp) => {
                        let mut stream = resp.into_inner();
                        let mut failed = false;
                        while let Ok(Some(batch)) = stream.message().await {
                            let code = batch
                                .status
                                .as_ref()
                                .map(|s| error_code_from_i32(s.code))
                                .unwrap_or(ErrorCode::InternalError);
                            if code != ErrorCode::Ok {
                                let (fc, fm) = error_code_to_ftp_reply(code);
                                let _ = send_reply(writer, fc, fm).await;
                                failed = true;
                                break;
                            }
                            for entry in batch.entries {
                                if !cur_limits.show_hidden_files && entry.name.starts_with('.') {
                                    continue;
                                }
                                let line = match verb {
                                    "NLST" => format!("{}\r\n", entry.name),
                                    "MLSD" => format!(
                                        "{}\r\n",
                                        format_mlsx_entry(
                                            &entry,
                                            self.machine.pending_username.as_deref(),
                                            None,
                                        )
                                    ),
                                    _ => format!(
                                        "{}\r\n",
                                        format_unix_list_entry(
                                            &entry,
                                            self.machine.pending_username.as_deref(),
                                            None,
                                        )
                                    ),
                                };
                                if data_stream.write_all(line.as_bytes()).await.is_err() {
                                    failed = true;
                                    break;
                                }
                            }
                            if batch.is_last || failed {
                                break;
                            }
                        }
                        let _ = data_stream.flush().await;
                        let _ = data_stream.shutdown().await;
                        if !failed {
                            let _ = send_reply(writer, 226, "Directory send OK.").await;
                        }
                    }
                    Err(_) => {
                        let _ = send_reply(writer, 451, "Directory listing failed.").await;
                    }
                }
            }
            Err((code, msg)) => {
                let _ = send_reply(writer, code, msg).await;
            }
        }
        self.machine.state = SessionState::Authenticated;
        CommandFlow::Completed
    }
}

/// [build_feat_response] FTP FEAT コマンドに対するサポート機能および MLST ファクト一覧応答を生成します。
///
/// # 戻り値
/// `211-Features:` で始まり `211 End\r\n` で終わる CRLF 区切り応答文字列を返します。
///
/// # 注意点
/// `MLST` 行のファクト宣言は `format_mlsx_entry` が実際に出力するファクト群と厳密に一致させています。
pub(crate) fn build_feat_response() -> &'static str {
    "211-Features:\r\n UTF8\r\n MLST type*;size*;modify*;perm*;UNIX.mode*;UNIX.owner*;UNIX.group*;\r\n SIZE\r\n MDTM\r\n REST STREAM\r\n EPSV\r\n PASV\r\n AUTH TLS\r\n PBSZ\r\n PROT\r\n211 End\r\n"
}

/// [unix_seconds_to_utc_ymdhms] UNIX エポック秒（UTC）をグレゴリオ暦の (年, 月, 日, 時, 分, 秒) へ変換します。
///
/// # 引数
/// * `seconds` - 1970-01-01T00:00:00Z からの経過秒数
///
/// # 戻り値
/// 年が 1970〜9999 の範囲に収まる場合は `Some((year, month, day, hour, minute, second))`、範囲外は `None`。
///
/// # 注意点
/// 外部クレートへ依存せず純粋な整数演算のみで変換を行います。
fn unix_seconds_to_utc_ymdhms(seconds: i64) -> Option<(i32, u32, u32, u32, u32, u32)> {
    if seconds < 0 {
        return None;
    }

    let days = seconds.div_euclid(86_400);
    let rem = seconds.rem_euclid(86_400) as u32;
    let hour = rem / 3_600;
    let minute = (rem % 3_600) / 60;
    let second = rem % 60;

    let z = days + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = (z - era * 146_097) as u64;
    let yoe = (doe - doe / 1_460 + doe / 36_524 - doe / 146_096) / 365;
    let y = (yoe as i64) + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = (doy - (153 * mp + 2) / 5 + 1) as u32;
    let month = (if mp < 10 { mp + 3 } else { mp - 9 }) as u32;
    let year = (y + if month <= 2 { 1 } else { 0 }) as i32;

    if !(1970..=9999).contains(&year) {
        return None;
    }

    Some((year, month, day, hour, minute, second))
}

/// [format_rfc3659_modify] Protobuf Timestamp を RFC 3659 準拠の 14 桁 UTC 文字列 (`YYYYMMDDHHMMSS`) へ変換します。
///
/// # 引数
/// * `ts` - 変換元のタイムスタンプ（`None` または無効日時時はフォールバック使用）
///
/// # 戻り値
/// 14 桁数値の UTC 時刻文字列（取得不能時は `"19700101000000"`）。
///
/// # 注意点
/// RFC 3659 準拠のためハイフンやコロン等の区切り文字は一切含めません。
pub(crate) fn format_rfc3659_modify(ts: Option<&prost_types::Timestamp>) -> String {
    let Some(t) = ts else {
        return String::from("19700101000000");
    };
    if t.seconds <= 0 {
        return String::from("19700101000000");
    }

    match unix_seconds_to_utc_ymdhms(t.seconds) {
        Some((y, m, d, hh, mm, ss)) => format!("{y:04}{m:02}{d:02}{hh:02}{mm:02}{ss:02}"),
        None => String::from("19700101000000"),
    }
}

/// [sanitize_fact_token] MLSD/LIST で区切り文字崩れを防ぐため所有者名・グループ名を安全な文字列へ整形します。
///
/// # 引数
/// * `raw` - 元の文字列
///
/// # 戻り値
/// トリムおよび禁止文字置換済みの文字列。空の場合は `None`。
///
/// # 注意点
/// 空白・セミコロン・改行文字をアンダースコア `_` へ置換します。
fn sanitize_fact_token(raw: &str) -> Option<String> {
    let trimmed = raw.trim();
    if trimmed.is_empty() {
        return None;
    }

    let cleaned: String = trimmed
        .chars()
        .map(|c| match c {
            ' ' | '\t' | ';' | '\r' | '\n' => '_',
            other => other,
        })
        .collect();
    Some(cleaned)
}

/// [resolve_owner_group] VfsEntry およびログインセッション情報から `UNIX.owner` / `UNIX.group` 表示名を解決します。
///
/// # 引数
/// * `entry` - VFS エントリ情報
/// * `fallback_owner` - エントリ所有者空時のフォールバックユーザー名
/// * `fallback_group` - エントリグループ空時のフォールバックグループ名
///
/// # 戻り値
/// `(owner, group)` のタプルを返します（最終フォールバックは `("jinrai", "ftp")`）。
///
/// # 注意点
/// 特になし。
fn resolve_owner_group(
    entry: &VfsEntry,
    fallback_owner: Option<&str>,
    fallback_group: Option<&str>,
) -> (String, String) {
    let owner = sanitize_fact_token(&entry.owner_name)
        .or_else(|| fallback_owner.and_then(sanitize_fact_token))
        .unwrap_or_else(|| String::from("jinrai"));
    let group = sanitize_fact_token(&entry.group_name)
        .or_else(|| fallback_group.and_then(sanitize_fact_token))
        .unwrap_or_else(|| String::from("ftp"));
    (owner, group)
}

/// [resolve_entry_permissions] VfsEntry の権限情報から RFC 3659 `perm`・`UNIX.mode`・UNIX `ls -l` モード文字列を算出します。
///
/// # 引数
/// * `entry` - VFS エントリ情報
///
/// # 戻り値
/// `(perm_string, unix_mode_octal, ls_mode_string)` のタプルを返します。
///
/// # 注意点
/// C# Host が上位ビット (`0x8000_0000`) へ実効 `VfsPermission` ビットマスクを付与している場合は個別操作権限文字を精密生成し、未付与時は下位 POSIX モードの書き込みビットから生成します。
fn resolve_entry_permissions(entry: &VfsEntry) -> (String, &'static str, &'static str) {
    let dp = entry.display_permissions;
    if (dp & 0x8000_0000) != 0 {
        let mask = (dp >> 16) & 0x3F;
        let can_read = (mask & 1) != 0;
        let can_list = (mask & 2) != 0;
        let can_write = (mask & 4) != 0;
        let can_delete = (mask & 8) != 0;
        let can_rename = (mask & 16) != 0;
        let can_create_dir = (mask & 32) != 0;

        if entry.is_directory {
            let mut perm = String::with_capacity(7);
            if can_write {
                perm.push('c');
            }
            if can_delete {
                perm.push('d');
            }
            if can_list || can_read {
                perm.push('e');
            }
            if can_rename {
                perm.push('f');
            }
            if can_list {
                perm.push('l');
            }
            if can_create_dir {
                perm.push('m');
            }
            if can_delete {
                perm.push('p');
            }
            if perm.is_empty() {
                perm.push('e');
            }
            let writable = can_write || can_create_dir || can_delete;
            let (octal, ls_mode) = if writable {
                ("0755", "drwxr-xr-x")
            } else {
                ("0555", "dr-xr-xr-x")
            };
            (perm, octal, ls_mode)
        } else {
            let mut perm = String::with_capacity(5);
            if can_write {
                perm.push('a');
            }
            if can_delete {
                perm.push('d');
            }
            if can_rename {
                perm.push('f');
            }
            if can_read {
                perm.push('r');
            }
            if can_write {
                perm.push('w');
            }
            if perm.is_empty() {
                perm.push('r');
            }
            let writable = can_write || can_delete;
            let (octal, ls_mode) = if writable {
                ("0644", "-rw-r--r--")
            } else {
                ("0444", "-r--r--r--")
            };
            (perm, octal, ls_mode)
        }
    } else {
        let mode = dp & 0x0FFF;
        let writable = (mode & 0o200) != 0;
        if entry.is_directory {
            if writable {
                (String::from("cdeflmp"), "0755", "drwxr-xr-x")
            } else {
                (String::from("el"), "0555", "dr-xr-xr-x")
            }
        } else if writable {
            (String::from("adfrw"), "0644", "-rw-r--r--")
        } else {
            (String::from("r"), "0444", "-r--r--r--")
        }
    }
}

/// [format_unix_list_entry] VfsEntry を現在 UTC 時刻基準の LIST コマンド向け UNIX `ls -l` 形式1行文字列に整形します。
///
/// # 引数
/// * `entry` - 整形対象の仮想ファイルシステムエントリ情報
/// * `fallback_owner` - エントリ所有者空時のフォールバックユーザー名
/// * `fallback_group` - エントリグループ空時のフォールバックグループ名
///
/// # 戻り値
/// UNIX `ls -l` 互換形式のファイル一覧行文字列（末尾改行なし）。
///
/// # 注意点
/// システム時刻は `SystemTime::now()` を使用し、取得失敗時は 0 秒へフォールバックします。
pub(crate) fn format_unix_list_entry(
    entry: &VfsEntry,
    fallback_owner: Option<&str>,
    fallback_group: Option<&str>,
) -> String {
    let now_secs = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs() as i64)
        .unwrap_or(0);
    format_unix_list_entry_at(entry, fallback_owner, fallback_group, now_secs)
}

/// [format_unix_list_entry_at] 指定基準時刻（UTC 秒）を用いて VfsEntry を UNIX `ls -l` 形式文字列へ整形します。
///
/// # 引数
/// * `entry` - 整形対象の仮想ファイルシステムエントリ情報
/// * `fallback_owner` - エントリ所有者空時のフォールバックユーザー名
/// * `fallback_group` - エントリグループ空時のフォールバックグループ名
/// * `now_unix_secs` - 6 ヶ月判定の基準となる現在時刻（UTC エポック秒）
///
/// # 戻り値
/// UNIX `ls -l` 互換形式の1行文字列（例：`-rw-r--r-- 1 alice ftp 329836349 Dec 06 05:30 sample.rar`）。
///
/// # 注意点
/// 現在時刻から 6 ヶ月（180 日）以内は `MMM DD HH:MM`、6 ヶ月超は `MMM DD  YYYY` 形式で出力します。
pub(crate) fn format_unix_list_entry_at(
    entry: &VfsEntry,
    fallback_owner: Option<&str>,
    fallback_group: Option<&str>,
    now_unix_secs: i64,
) -> String {
    const MONTHS: [&str; 12] = [
        "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec",
    ];
    const SIX_MONTHS_SECS: i64 = 180 * 86_400;

    let (_, _, ls_mode) = resolve_entry_permissions(entry);
    let (owner, group) = resolve_owner_group(entry, fallback_owner, fallback_group);
    let size = if entry.is_directory {
        0
    } else {
        entry.size_bytes.max(0)
    };

    let ts_secs = entry.modified_at.as_ref().map(|t| t.seconds).unwrap_or(0);
    let date_str = match if ts_secs > 0 {
        unix_seconds_to_utc_ymdhms(ts_secs)
    } else {
        None
    } {
        Some((year, month, day, hour, minute, _)) => {
            let month_name = MONTHS
                .get((month.saturating_sub(1)) as usize)
                .copied()
                .unwrap_or("Jan");
            let diff = now_unix_secs.saturating_sub(ts_secs);
            if (0..=SIX_MONTHS_SECS).contains(&diff)
                || (ts_secs > now_unix_secs && ts_secs.saturating_sub(now_unix_secs) <= 3_600)
            {
                format!("{month_name} {day:02} {hour:02}:{minute:02}")
            } else {
                format!("{month_name} {day:02}  {year:04}")
            }
        }
        None => String::from("Jan 01  1970"),
    };

    format!(
        "{ls_mode} 1 {owner} {group} {size} {date_str} {}",
        entry.name
    )
}

/// [format_mlsx_entry] VfsEntry を MLST/MLSD コマンド向けの RFC 3659 ファクト形式文字列に整形します。
///
/// # 引数
/// * `entry` - 整形対象の仮想ファイルシステムエントリ情報
/// * `fallback_owner` - エントリ所有者空時のフォールバックユーザー名
/// * `fallback_group` - エントリグループ空時のフォールバックグループ名
///
/// # 戻り値
/// `type=...;modify=...;perm=...;UNIX.mode=...;UNIX.owner=...;UNIX.group=...; <名前>` 形式文字列（末尾改行なし）。
///
/// # 注意点
/// ファイルエントリは `size` ファクトを含み、ディレクトリは `dir`（`.` は `cdir`、`..` は `pdir`）として出力します。
pub(crate) fn format_mlsx_entry(
    entry: &VfsEntry,
    fallback_owner: Option<&str>,
    fallback_group: Option<&str>,
) -> String {
    let kind = if entry.is_directory {
        match entry.name.as_str() {
            "." => "cdir",
            ".." => "pdir",
            _ => "dir",
        }
    } else {
        "file"
    };
    let modify = format_rfc3659_modify(entry.modified_at.as_ref());
    let (perm, unix_mode, _) = resolve_entry_permissions(entry);
    let (owner, group) = resolve_owner_group(entry, fallback_owner, fallback_group);

    if entry.is_directory {
        format!(
            "type={kind};modify={modify};perm={perm};UNIX.mode={unix_mode};UNIX.owner={owner};UNIX.group={group}; {}",
            entry.name
        )
    } else {
        let size = entry.size_bytes.max(0);
        format!(
            "type={kind};size={size};modify={modify};perm={perm};UNIX.mode={unix_mode};UNIX.owner={owner};UNIX.group={group}; {}",
            entry.name
        )
    }
}
