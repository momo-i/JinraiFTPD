//! ============================================================================
//! ファイル名 : error_mapping.rs
//! 機能概要   : gRPC IPC 共通エラーコード（ErrorCode）から FTP 応答コードへのマッピング定義
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-14
//! ============================================================================

use crate::ipc::proto::v1::ErrorCode;

/// [error_code_from_i32] 整数値（i32）から gRPC の `ErrorCode` 列挙値へ変換します。
///
/// # 引数
/// * `raw` - Protobuf から受信した生のエラーコード値
///
/// # 戻り値
/// 対応する `ErrorCode`。未知の値の場合は `ErrorCode::InternalError` を返します。
///
/// # 注意点
/// 特になし。
pub fn error_code_from_i32(raw: i32) -> ErrorCode {
    ErrorCode::try_from(raw).unwrap_or(ErrorCode::InternalError)
}

/// [error_code_to_ftp_reply] `ErrorCode` を対応する FTP 応答コードとメッセージのタプルに変換します。
///
/// # 引数
/// * `code` - 変換対象の IPC エラーコード
///
/// # 戻り値
/// `(FTP応答コード, 応答メッセージ)` のタプルを返します。
///
/// # 注意点
/// 特になし。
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
        ErrorCode::MaintenanceMode => (421, "Service not available, maintenance in progress."),
        ErrorCode::InternalError | ErrorCode::Unspecified => {
            (451, "Requested action aborted: local error in processing.")
        }
    }
}
