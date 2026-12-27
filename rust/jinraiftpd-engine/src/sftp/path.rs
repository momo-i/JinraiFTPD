//! ============================================================================
//! ファイル名 : path.rs
//! 機能概要   : SFTP 仮想パス正規化・VfsEntry 属性変換・IPC エラーコード変換ヘルパー
//! 作成者     : momo-i
//! 作成日     : 2026-12-27
//! 更新日     : 2026-12-27
//! ============================================================================

use russh_sftp::protocol::{File, FileAttributes, StatusCode};

use crate::ipc::proto::v1::{ErrorCode, VfsEntry};
use crate::server::listing::format_unix_list_entry;

const POSIX_DIR_MODE: u32 = 0o040_000;
const POSIX_REG_MODE: u32 = 0o100_000;

/// [normalize_sftp_path] SFTP クライアントから渡された仮想パスをホームディレクトリ基準で安全な絶対仮想パスへ正規化します。
///
/// # 引数
/// * `home_virtual_path` - 認証ユーザーの仮想ホームディレクトリ（例: `"/"` または `"/users/alice"`）
/// * `raw_path` - SFTP クライアント要求の仮想パス
///
/// # 戻り値
/// 先頭 `/` で始まり、`.` / `..` / `\` / 重複 `/` を除去した安全な仮想パス文字列
///
/// # 注意点
/// `..` による仮想ルート `/` からの脱出はクランプして防止します。
pub fn normalize_sftp_path(home_virtual_path: &str, raw_path: &str) -> String {
    let base = if home_virtual_path.trim().is_empty() {
        "/"
    } else {
        home_virtual_path.trim()
    };

    let normalized_raw = raw_path.replace('\\', "/");
    let trimmed = normalized_raw.trim();

    let combined = if trimmed.is_empty() || trimmed == "." {
        base.to_string()
    } else if trimmed.starts_with('/') {
        trimmed.to_string()
    } else if base.ends_with('/') {
        format!("{base}{trimmed}")
    } else {
        format!("{base}/{trimmed}")
    };

    let mut segments: Vec<&str> = Vec::new();
    for part in combined.split('/') {
        match part {
            "" | "." => continue,
            ".." => {
                let _ = segments.pop();
            }
            seg => segments.push(seg),
        }
    }

    if segments.is_empty() {
        String::from("/")
    } else {
        let mut out = String::with_capacity(combined.len() + 1);
        for seg in segments {
            out.push('/');
            out.push_str(seg);
        }
        out
    }
}

/// [resolve_posix_mode] `VfsEntry` の種別および権限ビットから SFTP POSIX `permissions` 値を算出します。
///
/// # 引数
/// * `entry` - VFS エントリ情報
///
/// # 戻り値
/// ディレクトリは `0o040755` / `0o040555`、通常ファイルは `0o100644` / `0o100444`
///
/// # 注意点
/// C# Host が上位ビット `0x8000_0000` に実効 `VfsPermission` ビットマスクを付与している場合はそれに従います。
pub fn resolve_posix_mode(entry: &VfsEntry) -> u32 {
    let dp = entry.display_permissions;
    let writable = if (dp & 0x8000_0000) != 0 {
        let mask = (dp >> 16) & 0x3F;
        let can_write = (mask & 4) != 0;
        let can_delete = (mask & 8) != 0;
        let can_create_dir = (mask & 32) != 0;
        if entry.is_directory {
            can_write || can_create_dir || can_delete
        } else {
            can_write || can_delete
        }
    } else {
        (dp & 0o200) != 0 || dp == 0
    };

    if entry.is_directory {
        let perms = if writable { 0o755 } else { 0o555 };
        POSIX_DIR_MODE | perms
    } else {
        let perms = if writable { 0o644 } else { 0o444 };
        POSIX_REG_MODE | perms
    }
}

/// [vfs_entry_to_file_attributes] gRPC の `VfsEntry` を SFTP の `FileAttributes` へ変換します。
///
/// # 引数
/// * `entry` - 変換元の `VfsEntry`
///
/// # 戻り値
/// SFTP v3 属性情報 `FileAttributes`
///
/// # 注意点
/// タイムスタンプは `u32` 秒精度に飽和変換します。
pub fn vfs_entry_to_file_attributes(entry: &VfsEntry) -> FileAttributes {
    let mtime = entry
        .modified_at
        .as_ref()
        .map(|ts| ts.seconds.clamp(0, i64::from(u32::MAX)) as u32);
    let size = if entry.is_directory {
        0
    } else {
        u64::try_from(entry.size_bytes.max(0)).unwrap_or(0)
    };

    FileAttributes {
        size: Some(size),
        uid: Some(0),
        user: if entry.owner_name.trim().is_empty() {
            None
        } else {
            Some(entry.owner_name.trim().to_string())
        },
        gid: Some(0),
        group: if entry.group_name.trim().is_empty() {
            None
        } else {
            Some(entry.group_name.trim().to_string())
        },
        permissions: Some(resolve_posix_mode(entry)),
        atime: mtime,
        mtime,
    }
}

/// [vfs_entry_to_sftp_file] gRPC の `VfsEntry` を OpenSSH 互換 `longname` 付きの SFTP `File` へ変換します。
///
/// # 引数
/// * `entry` - 変換元の `VfsEntry`
/// * `fallback_owner` - エントリ所有者名が空の場合に使用する既定ユーザー名
///
/// # 戻り値
/// `readdir` 応答用の `russh_sftp::protocol::File`
///
/// # 注意点
/// `longname` の整形には既存 FTP `LIST` の `format_unix_list_entry` を再利用します。
pub fn vfs_entry_to_sftp_file(entry: &VfsEntry, fallback_owner: Option<&str>) -> File {
    let attrs = vfs_entry_to_file_attributes(entry);
    let longname = format_unix_list_entry(entry, fallback_owner, None);
    File {
        filename: entry.name.clone(),
        longname,
        attrs,
    }
}

/// [ipc_error_to_sftp_status] IPC の `ErrorCode` を SFTP の `StatusCode` と安全な固定メッセージへ変換します。
///
/// # 引数
/// * `code` - gRPC `OperationStatus.code` から変換された `ErrorCode`
///
/// # 戻り値
/// `(StatusCode, 安全な英語固定エラーメッセージ)` のタプル
///
/// # 注意点
/// `debug_message` や物理パス・スタックトレースは一切含めません。
pub fn ipc_error_to_sftp_status(code: ErrorCode) -> (StatusCode, &'static str) {
    match code {
        ErrorCode::Ok => (StatusCode::Ok, "Ok"),
        ErrorCode::PathNotFound => (StatusCode::NoSuchFile, "No such file or directory."),
        ErrorCode::AccessDenied => (StatusCode::PermissionDenied, "Permission denied."),
        ErrorCode::AuthInvalidCredentials => {
            (StatusCode::PermissionDenied, "Authentication failed.")
        }
        ErrorCode::SessionExpired => (
            StatusCode::PermissionDenied,
            "Session expired, please re-authenticate.",
        ),
        ErrorCode::PathInvalid => (StatusCode::Failure, "Invalid path."),
        ErrorCode::PathConflict => (StatusCode::Failure, "Path already exists."),
        ErrorCode::QuotaExceeded => (StatusCode::Failure, "Storage quota exceeded."),
        ErrorCode::StorageUnavailable | ErrorCode::StorageTimeout => {
            (StatusCode::Failure, "Storage temporarily unavailable.")
        }
        ErrorCode::TransferCancelled => (StatusCode::Failure, "Transfer cancelled."),
        ErrorCode::HandleExpired => (StatusCode::Failure, "Handle expired."),
        ErrorCode::RateLimited => (StatusCode::Failure, "Too many requests."),
        ErrorCode::MaintenanceMode => (
            StatusCode::Failure,
            "Service unavailable due to maintenance.",
        ),
        ErrorCode::EngineVersionUnsupported | ErrorCode::InternalError | ErrorCode::Unspecified => {
            (StatusCode::Failure, "Operation failed.")
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// [test_normalize_sftp_path_prevents_escape] 相対パス解決およびルート脱出防止を検証します。
    ///
    /// # 注意点
    /// 単体テスト専用です。
    #[test]
    fn test_normalize_sftp_path_prevents_escape() {
        assert_eq!(normalize_sftp_path("/", ""), "/");
        assert_eq!(normalize_sftp_path("/", "."), "/");
        assert_eq!(normalize_sftp_path("/", ".."), "/");
        assert_eq!(normalize_sftp_path("/", "../../etc/passwd"), "/etc/passwd");
        assert_eq!(
            normalize_sftp_path("/home/alice", "docs/report.txt"),
            "/home/alice/docs/report.txt"
        );
        assert_eq!(
            normalize_sftp_path("/home/alice", "..\\..\\secret.txt"),
            "/secret.txt"
        );
        assert_eq!(
            normalize_sftp_path("/home/alice", "/abs/dir//file.bin"),
            "/abs/dir/file.bin"
        );
    }

    /// [test_vfs_entry_attributes_and_error_mapping] 属性変換とエラーコード変換を検証します。
    ///
    /// # 注意点
    /// 単体テスト専用です。
    #[test]
    fn test_vfs_entry_attributes_and_error_mapping() {
        let dir_entry = VfsEntry {
            name: String::from("docs"),
            virtual_path: String::from("/docs"),
            is_directory: true,
            size_bytes: 0,
            modified_at: None,
            display_permissions: 0o755,
            owner_name: String::from("alice"),
            group_name: String::from("ftp"),
        };
        let attrs = vfs_entry_to_file_attributes(&dir_entry);
        assert_eq!(attrs.permissions, Some(0o040755));
        assert_eq!(attrs.size, Some(0));

        let file_entry = VfsEntry {
            name: String::from("a.txt"),
            virtual_path: String::from("/a.txt"),
            is_directory: false,
            size_bytes: 42,
            modified_at: None,
            display_permissions: 0o444,
            owner_name: String::from("alice"),
            group_name: String::from("ftp"),
        };
        let f_attrs = vfs_entry_to_file_attributes(&file_entry);
        assert_eq!(f_attrs.permissions, Some(0o100444));
        assert_eq!(f_attrs.size, Some(42));

        let sftp_file = vfs_entry_to_sftp_file(&file_entry, Some("alice"));
        assert_eq!(sftp_file.filename, "a.txt");
        assert!(sftp_file.longname.contains("a.txt"));

        assert_eq!(
            ipc_error_to_sftp_status(ErrorCode::PathNotFound).0,
            StatusCode::NoSuchFile
        );
        assert_eq!(
            ipc_error_to_sftp_status(ErrorCode::AccessDenied).0,
            StatusCode::PermissionDenied
        );
        assert_eq!(
            ipc_error_to_sftp_status(ErrorCode::SessionExpired).0,
            StatusCode::PermissionDenied
        );
        assert_eq!(
            ipc_error_to_sftp_status(ErrorCode::QuotaExceeded).0,
            StatusCode::Failure
        );
    }
}
