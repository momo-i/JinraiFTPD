//! ============================================================================
//! ファイル名 : mask.rs
//! 機能概要   : FTP コマンドログ出力時のパスワード等機密情報のマスキング処理
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-11-21
//! ============================================================================

pub const REDACTED_VALUE: &str = "***REDACTED***";

/// [format_command_for_log] FTP コマンド動詞と引数をログ出力安全な文字列に整形します。
///
/// # 引数
/// * `verb` - FTP コマンド動詞
/// * `arg` - コマンド引数（省略可能）
///
/// # 戻り値
/// 整形されたログ用文字列を返します。`PASS` コマンドの引数は `REDACTED_VALUE` に置換されます。
///
/// # 注意点
/// コマンド動詞は大文字に正規化されます。
pub fn format_command_for_log(verb: &str, arg: Option<&str>) -> String {
    let upper = verb.to_ascii_uppercase();
    if upper == "PASS" {
        return format!("PASS {REDACTED_VALUE}");
    }

    match arg {
        Some(a) if !a.is_empty() => format!("{upper} {a}"),
        _ => upper,
    }
}

/// [redact_sensitive] セッショントークン等の機密文字列を固定のマスク文字列に置換します。
///
/// # 引数
/// * `_value` - マスク対象の機密文字列
///
/// # 戻り値
/// 固定のマスク文字列（`REDACTED_VALUE`）を返します。
///
/// # 注意点
/// 元の値は一切返却・保持しません。
pub fn redact_sensitive(_value: &str) -> &'static str {
    REDACTED_VALUE
}
