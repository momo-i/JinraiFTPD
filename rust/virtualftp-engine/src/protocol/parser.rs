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

fn strip_crlf(raw: &[u8]) -> &[u8] {
    let s = raw.strip_suffix(b"\n").unwrap_or(raw);
    s.strip_suffix(b"\r").unwrap_or(s)
}
