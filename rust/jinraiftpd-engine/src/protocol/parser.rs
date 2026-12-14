//! ============================================================================
//! ファイル名 : parser.rs
//! 機能概要   : FTP 制御チャネルのコマンドライン読み取りおよび構文解析・インジェクション検証
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-11-21
//! ============================================================================

use thiserror::Error;
use tokio::io::{AsyncRead, AsyncReadExt};

pub const MAX_COMMAND_LINE_LEN: usize = 4096;

#[derive(Debug, Error, PartialEq, Eq)]
pub enum ProtocolError {
    #[error("command line exceeds maximum length of {MAX_COMMAND_LINE_LEN} bytes")]
    LineTooLong,
    #[error("control character injection detected")]
    ControlCharacterInjection,
    #[error("invalid UTF-8 in command line")]
    InvalidUtf8,
    #[error("empty command")]
    EmptyCommand,
    #[error("I/O error: {0}")]
    Io(String),
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct FtpCommand {
    pub verb: String,
    pub arg: Option<String>,
}

/// [parse_command_line] 生のバイト列から 1 行の FTP コマンドを検証・解析します。
///
/// # 引数
/// * `raw` - 改行（CRLF/LF）を含み得るコマンドラインのバイトスライス
///
/// # 戻り値
/// 解析に成功した場合は `Ok(FtpCommand)`、長さ超過・制御文字混入・不正な UTF-8・空行の場合は `Err(ProtocolError)` を返します。
///
/// # 注意点
/// タブ（`\t`）以外の制御文字および DEL（`0x7F`）を拒否し、動詞は大文字へ正規化します。
pub fn parse_command_line(raw: &[u8]) -> Result<FtpCommand, ProtocolError> {
    let trimmed = strip_crlf(raw);
    if trimmed.len() > MAX_COMMAND_LINE_LEN {
        return Err(ProtocolError::LineTooLong);
    }

    for &b in trimmed {
        if b == 0x00 || (b <= 0x1F && b != b'\t') || b == 0x7F {
            return Err(ProtocolError::ControlCharacterInjection);
        }
    }

    let line = std::str::from_utf8(trimmed).map_err(|_| ProtocolError::InvalidUtf8)?;
    let line = line.trim();
    if line.is_empty() {
        return Err(ProtocolError::EmptyCommand);
    }

    match line.split_once(' ') {
        Some((verb, rest)) => Ok(FtpCommand {
            verb: verb.to_ascii_uppercase(),
            arg: Some(rest.to_string()),
        }),
        None => Ok(FtpCommand {
            verb: line.to_ascii_uppercase(),
            arg: None,
        }),
    }
}

/// [read_command_line] 非同期ストリームから 1 行分の FTP コマンドを読み取って解析します。
///
/// # 引数
/// * `reader` - 制御チャネルの非同期読み込みストリーム
///
/// # 戻り値
/// EOF かつ未読データなしの場合は `Ok(None)`、読み取れた場合は `Ok(Some(FtpCommand))`、エラー時は `Err(ProtocolError)` を返します。
///
/// # 注意点
/// `MAX_COMMAND_LINE_LEN` を超える入力を検知した時点で読み込みを打ち切り `ProtocolError::LineTooLong` を返します。
pub async fn read_command_line<R: AsyncRead + Unpin>(
    reader: &mut R,
) -> Result<Option<FtpCommand>, ProtocolError> {
    let mut buf = Vec::with_capacity(256);
    let mut byte = [0u8; 1];

    loop {
        let n = reader
            .read(&mut byte)
            .await
            .map_err(|e| ProtocolError::Io(e.to_string()))?;

        if n == 0 {
            if buf.is_empty() {
                return Ok(None);
            }
            return parse_command_line(&buf).map(Some);
        }

        if byte[0] == b'\n' {
            return parse_command_line(&buf).map(Some);
        }

        if buf.len() > MAX_COMMAND_LINE_LEN {
            return Err(ProtocolError::LineTooLong);
        }

        buf.push(byte[0]);
    }
}

/// [strip_crlf] バイトスライス末尾の LF および CR を取り除きます。
///
/// # 引数
/// * `raw` - 処理対象のバイトスライス
///
/// # 戻り値
/// 末尾の改行コードが除去されたバイトスライスを返します。
///
/// # 注意点
/// 特になし。
fn strip_crlf(raw: &[u8]) -> &[u8] {
    let s = raw.strip_suffix(b"\n").unwrap_or(raw);
    s.strip_suffix(b"\r").unwrap_or(s)
}
