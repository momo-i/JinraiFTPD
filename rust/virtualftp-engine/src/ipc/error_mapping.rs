use crate::ipc::proto::v1::ErrorCode;

pub fn error_code_from_i32(raw: i32) -> ErrorCode {
    ErrorCode::try_from(raw).unwrap_or(ErrorCode::InternalError)
}

pub fn error_code_to_ftp_reply(code: ErrorCode) -> (u16, &'static str) {
    match code {
        ErrorCode::Ok => (200, "Command okay."),
        ErrorCode::AuthInvalidCredentials => (530, "Login incorrect."),
        ErrorCode::SessionExpired => (530, "Session expired, please re-authenticate."),
        ErrorCode::AccessDenied => (550, "Permission denied."),
        ErrorCode::PathInvalid => (553, "Invalid path syntax or prohibited filename."),
        ErrorCode::PathNotFound => (550, "File or directory not found."),
        ErrorCode::PathConflict => (550, "File or directory already exists."),
        ErrorCode::QuotaExceeded => (
            552,
            "Requested file action aborted. Exceeded storage allocation.",
        ),
        ErrorCode::StorageUnavailable => (451, "Requested action aborted: storage unavailable."),
        ErrorCode::StorageTimeout => (451, "Requested action aborted: storage timeout."),
        ErrorCode::TransferCancelled => (426, "Connection closed; transfer aborted."),
        ErrorCode::HandleExpired => (451, "Transfer handle expired."),
        ErrorCode::EngineVersionUnsupported => (421, "Service not available."),
        ErrorCode::RateLimited => (450, "Too many concurrent requests, try again later."),
        ErrorCode::InternalError | ErrorCode::Unspecified => {
            (451, "Requested action aborted: local error in processing.")
        }
    }
}
