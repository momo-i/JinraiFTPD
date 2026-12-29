//! ============================================================================
//! ファイル名 : path_utils.rs
//! 機能概要   : Windows UNC / 拡張パス (\\?\UNC\...) の正規化・マウント境界判定・相対パス解決ヘルパー
//! 作成者     : momo-i
//! 作成日     : 2026-12-29
//! 更新日     : 2026-12-29
//! ============================================================================

use thiserror::Error;

/// Windows / UNC パス検証・正規化時に発生するエラー種別です。
#[derive(Debug, Error, PartialEq, Eq)]
pub enum PathValidationError {
    #[error("path is empty")]
    Empty,
    #[error("path contains control characters")]
    ControlCharacter,
    #[error("invalid UNC path format")]
    InvalidUnc,
    #[error("path traversal segment is prohibited")]
    Traversal,
    #[error("resolved path escapes mount root")]
    OutsideMountRoot,
}

/// [is_windows_unc_path] 文字列が Windows UNC 形式（`\\server\...`・`//server/...`・`\\?\UNC\...`）かを判定します。
///
/// # 引数
/// * `path` - 判定対象のパス文字列
///
/// # 戻り値
/// UNC 形式（拡張 UNC 形式を含む）であれば `true`
///
/// # 注意点
/// 特になし。
pub fn is_windows_unc_path(path: &str) -> bool {
    let unified = path.trim().replace('/', "\\");
    let lower = unified.to_ascii_lowercase();
    if lower.starts_with(r"\\?\unc\") {
        return true;
    }
    if lower.starts_with(r"\\?\") || lower.starts_with(r"\\.\") {
        return false;
    }
    unified.starts_with(r"\\") && unified.len() > 2 && !unified[2..].starts_with('\\')
}

/// [normalize_windows_path] Windows パス（`\\?\UNC\server\share\...` / `//server/share/...` / `\\?\C:\...` 等）を正規化します。
///
/// # 引数
/// * `path` - 正規化対象の Windows パス文字列
///
/// # 戻り値
/// 正規化済みパス（UNC は `\\server\share` または `\\server\share\sub`、ドライブは `C:\` または `C:\sub`）
///
/// # 注意点
/// 制御文字・NUL・`.` / `..` セグメント・共有名欠落の UNC パスは拒否します。
pub fn normalize_windows_path(path: &str) -> Result<String, PathValidationError> {
    let trimmed = path.trim();
    if trimmed.is_empty() {
        return Err(PathValidationError::Empty);
    }
    if trimmed.chars().any(char::is_control) {
        return Err(PathValidationError::ControlCharacter);
    }

    let unified = trimmed.replace('/', "\\");
    let lower = unified.to_ascii_lowercase();

    if let Some(rest) = strip_prefix_ignore_ascii_case(&unified, r"\\?\unc\") {
        return normalize_unc_remainder(rest);
    }
    if lower.starts_with(r"\\.\") {
        return Err(PathValidationError::InvalidUnc);
    }
    if let Some(rest) = strip_prefix_ignore_ascii_case(&unified, r"\\?\") {
        return normalize_drive_path(rest);
    }
    if let Some(rest) = unified.strip_prefix(r"\\") {
        return normalize_unc_remainder(rest);
    }

    normalize_drive_path(&unified)
}

/// [is_within_mount_root] 候補パスがマウントルート配下（同一または子孫）に収まっているかを厳密な境界比較で判定します。
///
/// # 引数
/// * `mount_root` - マウントルートパス（`\\server\share\dir` 等）
/// * `candidate` - 検証対象パス（`\\?\UNC\server\share\dir\file` 等）
///
/// # 戻り値
/// マウントルート自身またはその配下である場合は `true`、脱出・不正形式の場合は `false`
///
/// # 注意点
/// Windows パスのため ASCII 大文字・小文字を区別せず、セグメント境界（`\`）で比較します。
pub fn is_within_mount_root(mount_root: &str, candidate: &str) -> bool {
    let (Ok(root_norm), Ok(cand_norm)) = (
        normalize_windows_path(mount_root),
        normalize_windows_path(candidate),
    ) else {
        return false;
    };

    let root_lower = root_norm.to_ascii_lowercase();
    let cand_lower = cand_norm.to_ascii_lowercase();
    if cand_lower == root_lower {
        return true;
    }

    let prefix = if root_lower.ends_with('\\') {
        root_lower
    } else {
        format!("{root_lower}\\")
    };
    cand_lower.starts_with(&prefix)
}

/// [resolve_within_mount_root] 相対パスをマウントルート配下へ安全に結合し、境界脱出を拒否します。
///
/// # 引数
/// * `mount_root` - マウントルートパス
/// * `relative` - マウントルートからの相対パス
///
/// # 戻り値
/// 検証済みの結合パス文字列
///
/// # 注意点
/// `..` セグメント・絶対パス指定・別共有指定は `Err` を返します。
pub fn resolve_within_mount_root(
    mount_root: &str,
    relative: &str,
) -> Result<String, PathValidationError> {
    let root_norm = normalize_windows_path(mount_root)?;
    let rel_trimmed = relative.trim();
    if rel_trimmed.is_empty() {
        return Ok(root_norm);
    }
    if rel_trimmed.chars().any(char::is_control) {
        return Err(PathValidationError::ControlCharacter);
    }

    let rel_unified = rel_trimmed.replace('/', "\\");
    if rel_unified.starts_with('\\') || is_drive_prefixed(&rel_unified) {
        return Err(PathValidationError::OutsideMountRoot);
    }

    let mut clean_segments = Vec::new();
    for seg in rel_unified.split('\\') {
        if seg.is_empty() {
            continue;
        }
        if seg == "." || seg == ".." {
            return Err(PathValidationError::Traversal);
        }
        clean_segments.push(seg);
    }

    if clean_segments.is_empty() {
        return Ok(root_norm);
    }

    let joined = if root_norm.ends_with('\\') {
        format!("{root_norm}{}", clean_segments.join("\\"))
    } else {
        format!("{root_norm}\\{}", clean_segments.join("\\"))
    };

    let candidate_norm = normalize_windows_path(&joined)?;
    if !is_within_mount_root(&root_norm, &candidate_norm) {
        return Err(PathValidationError::OutsideMountRoot);
    }

    Ok(candidate_norm)
}

/// [normalize_unc_remainder] 先頭の `\\` または `\\?\UNC\` を除いた UNC パス本体を正規化します。
fn normalize_unc_remainder(rest: &str) -> Result<String, PathValidationError> {
    let mut segments = Vec::new();
    for seg in rest.split('\\') {
        if seg.is_empty() {
            continue;
        }
        if seg == "." || seg == ".." {
            return Err(PathValidationError::Traversal);
        }
        segments.push(seg);
    }

    if segments.len() < 2 {
        return Err(PathValidationError::InvalidUnc);
    }

    Ok(format!(r"\\{}", segments.join("\\")))
}

/// [normalize_drive_path] ドライブレター付きパスを正規化します。
fn normalize_drive_path(path: &str) -> Result<String, PathValidationError> {
    if !is_drive_prefixed(path) {
        return Err(PathValidationError::InvalidUnc);
    }

    let bytes = path.as_bytes();
    let drive = char::from(bytes[0]).to_ascii_uppercase();
    let rest = path.get(2..).unwrap_or_default();

    let mut segments = Vec::new();
    for seg in rest.split('\\') {
        if seg.is_empty() {
            continue;
        }
        if seg == "." || seg == ".." {
            return Err(PathValidationError::Traversal);
        }
        segments.push(seg);
    }

    if segments.is_empty() {
        Ok(format!("{drive}:\\"))
    } else {
        Ok(format!("{drive}:\\{}", segments.join("\\")))
    }
}

/// [is_drive_prefixed] 文字列が `C:` 形式の Windows ドライブ接頭辞で始まるかを判定します。
fn is_drive_prefixed(path: &str) -> bool {
    let bytes = path.as_bytes();
    bytes.len() >= 2 && bytes[0].is_ascii_alphabetic() && bytes[1] == b':'
}

/// [strip_prefix_ignore_ascii_case] ASCII 大文字・小文字を区別せず接頭辞を取り除きます。
fn strip_prefix_ignore_ascii_case<'a>(value: &'a str, prefix: &str) -> Option<&'a str> {
    let head = value.get(..prefix.len())?;
    if head.eq_ignore_ascii_case(prefix) {
        value.get(prefix.len()..)
    } else {
        None
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// [normalizes_standard_and_extended_unc_paths] 通常 UNC・スラッシュ UNC・拡張 `\\?\UNC\` パスが同一正規形に揃うことを検証します。
    #[test]
    fn normalizes_standard_and_extended_unc_paths() -> Result<(), PathValidationError> {
        assert!(is_windows_unc_path(r"\\server\share\dir"));
        assert!(is_windows_unc_path(r"\\?\UNC\server\share\dir"));
        assert!(is_windows_unc_path("//server/share/dir"));
        assert!(!is_windows_unc_path(r"\\?\C:\data"));
        assert!(!is_windows_unc_path(r"\\.\pipe\JinraiFTPD"));

        assert_eq!(
            normalize_windows_path(r"\\server\share\dir\")?,
            r"\\server\share\dir"
        );
        assert_eq!(
            normalize_windows_path(r"\\?\UNC\server\share\dir\")?,
            r"\\server\share\dir"
        );
        assert_eq!(
            normalize_windows_path("//server/share//sub/file.txt")?,
            r"\\server\share\sub\file.txt"
        );
        assert_eq!(normalize_windows_path(r"\\?\C:\data\")?, r"C:\data");
        assert_eq!(normalize_windows_path(r"c:\")?, r"C:\");
        Ok(())
    }

    /// [verifies_mount_root_boundary_and_rejects_escape] 拡張 UNC と通常 UNC 間の境界判定および親脱出・別共有拒否を検証します。
    #[test]
    fn verifies_mount_root_boundary_and_rejects_escape() -> Result<(), PathValidationError> {
        let root = r"\\fileserver\ftp\team";
        assert!(is_within_mount_root(root, r"\\?\UNC\fileserver\ftp\team"));
        assert!(is_within_mount_root(
            root,
            r"\\?\UNC\FILESERVER\FTP\team\sub\file.bin"
        ));
        assert!(!is_within_mount_root(
            root,
            r"\\?\UNC\fileserver\ftp\team2\file.bin"
        ));
        assert!(!is_within_mount_root(
            root,
            r"\\?\UNC\fileserver\other\file.bin"
        ));
        assert!(!is_within_mount_root(root, r"\\fileserver\ftp"));
        assert!(!is_within_mount_root(
            root,
            r"\\fileserver\ftp\team\..\secret"
        ));

        assert_eq!(
            resolve_within_mount_root(root, "docs/report.pdf")?,
            r"\\fileserver\ftp\team\docs\report.pdf"
        );
        assert_eq!(
            resolve_within_mount_root(root, r"..\..\other\secret"),
            Err(PathValidationError::Traversal)
        );
        assert_eq!(
            resolve_within_mount_root(root, r"\\fileserver\other\secret"),
            Err(PathValidationError::OutsideMountRoot)
        );
        assert_eq!(
            normalize_windows_path(r"\\fileserver"),
            Err(PathValidationError::InvalidUnc)
        );
        assert_eq!(
            normalize_windows_path("\\\\fileserver\\share\0bad"),
            Err(PathValidationError::ControlCharacter)
        );
        Ok(())
    }
}
